using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Per-process network throughput from the Microsoft-Windows-Kernel-Network provider in a
/// dedicated real-time ETW session (does not require the shared NT Kernel Logger session,
/// which is often already owned by a boot autologger or third-party PC manager).
/// Requires an elevated process; otherwise the source reports a structured unavailable result
/// so the UI shows N/A and a source-health hint instead of fabricated zeros.
/// </summary>
public sealed unsafe class EtwNetworkSource : IPerProcessNetworkSource, IRateBaselineSource, IDisposable
{
    private const string SessionName = "WinTask-Network";
    private const uint EventTraceRealTimeMode = 0x00000100;
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const uint ProcessTraceModeRealTime = 0x00000100;
    private const uint ProcessTraceModeEventRecord = 0x10000000;
    private const uint EventTraceControlStop = 1;
    private const uint EventControlCodeEnableProvider = 1;
    private const byte TraceLevelVerbose = 5;
    private const int EventTracePropertiesSize = 120;
    private const int EventTraceLogfileSize = 448;
    private const int EventTraceLogfileContextOffset = 440;
    private const int EventRecordEventIdOffset = 40;
    private const int EventRecordVersionOffset = 42;
    private const int EventRecordUserDataLengthOffset = 86;
    private const int EventRecordUserDataOffset = 96;
    private const int EventRecordUserContextOffset = 104;
    private const int EventRecordHeaderSize = 112;
    private const long RetryDelayMs = 5_000;
    private static readonly Guid KernelNetworkProvider = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    // The ETW session name is process-wide; a second local instance must not stop the first
    // instance's live session. Cross-process stale sessions are still cleaned up on StartTrace.
    private static EtwNetworkSource? s_sessionOwner;

    internal static int ActiveSessionCount => Volatile.Read(ref s_sessionOwner) is null ? 0 : 1;
    private readonly Lock _gate = new();
    private readonly Lock _counterGate = new();
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<uint, NetworkCounters> _counters = new();
    private ulong _sessionHandle;
    private ulong _traceHandle;
    private GCHandle _contextHandle;
    private Thread? _thread;
    private long _lastTimestamp;
    private long _nextStartAttemptAtMs;
    private bool _disposed;
    private string? _failureCode;
    private string? _failureReason;

    public EtwNetworkSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Drops accumulated byte counters and the timestamp baseline; the next read yields N/A rates.</summary>
    public void ResetBaseline()
    {
        lock (_gate)
        {
            lock (_counterGate)
            {
                _counters.Clear();
            }

            _lastTimestamp = 0;
        }
    }

    public ValueTask<Result<PerProcessNetworkBatch>> ReadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Failure(WinTaskErrorCodes.InvalidState, "ETW source disposed", "etw-network"));
            }

            EnsureStartedLocked();
            if (_traceHandle == 0)
            {
                return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Failure(
                    _failureCode ?? WinTaskErrorCodes.SourceFailed,
                    _failureReason ?? "ETW 每进程网络采集不可用",
                    "etw-network"));
            }

            long nowTimestamp = _timeProvider.GetTimestamp();
            double deltaSeconds = _lastTimestamp == 0 ? 0 : _timeProvider.GetElapsedTime(_lastTimestamp, nowTimestamp).TotalSeconds;
            if (!double.IsFinite(deltaSeconds) || deltaSeconds > 10d)
            {
                deltaSeconds = 0;
            }

            _lastTimestamp = nowTimestamp;

            var rates = new Dictionary<uint, NetworkRateSample>();
            double unknownSendMbps = 0;
            double unknownReceiveMbps = 0;
            lock (_counterGate)
            {
                if (deltaSeconds > 0)
                {
                    foreach (KeyValuePair<uint, NetworkCounters> pair in _counters)
                    {
                        NetworkCounters counters = pair.Value;
                        ulong sent = counters.SendBytes;
                        ulong received = counters.ReceiveBytes;
                        double sendMbps = sent * 8d / deltaSeconds / 1_000_000d;
                        double receiveMbps = received * 8d / deltaSeconds / 1_000_000d;
                        if (pair.Key == 0)
                        {
                            unknownSendMbps = sendMbps;
                            unknownReceiveMbps = receiveMbps;
                        }
                        else
                        {
                            rates[pair.Key] = new NetworkRateSample(
                                sendMbps,
                                receiveMbps,
                                (long)(sent / deltaSeconds),
                                (long)(received / deltaSeconds));
                        }
                    }
                }

                _counters.Clear();
            }

            // The first read (or a reset / long gap) establishes a baseline only: no rate can be
            // computed yet, so readiness stays false and consumers keep process network as N/A.
            return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Success(
                new PerProcessNetworkBatch(rates, unknownSendMbps, unknownReceiveMbps, IsReady: deltaSeconds > 0)));
        }
    }

    private void EnsureStartedLocked()
    {
        if (_disposed || _traceHandle != 0)
        {
            return;
        }

        long nowMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        if (_nextStartAttemptAtMs > nowMs)
        {
            return;
        }

        TryStartLocked();
    }

    private void TryStartLocked()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            FailStartLocked(
                WinTaskErrorCodes.AccessDenied,
                "ETW 每进程网络采集需要管理员权限；标准权限下显示 — 与源健康提示");
            return;
        }

        if (Interlocked.CompareExchange(ref s_sessionOwner, this, null) is not null)
        {
            FailStartLocked(
                WinTaskErrorCodes.SourceFailed,
                "ETW 网络会话已被另一个实例占用");
            return;
        }

        byte[] properties = new byte[2048];
        byte[] loggerName = Encoding.Unicode.GetBytes(SessionName + "\0");
        fixed (byte* propsPtr = properties)
        {
            FillSessionProperties(propsPtr, loggerName);
            uint status = NativeMethods.StartTraceW(out _sessionHandle, SessionName, propsPtr);
            if (status == 183)
            {
                // A stale WinTask-Network session from an earlier crashed run: stop it and retry.
                FillSessionProperties(propsPtr, loggerName);
                NativeMethods.ControlTraceW(0, SessionName, propsPtr, EventTraceControlStop);
                Array.Clear(properties, 0, properties.Length);
                FillSessionProperties(propsPtr, loggerName);
                status = NativeMethods.StartTraceW(out _sessionHandle, SessionName, propsPtr);
            }

            if (status != 0)
            {
                _sessionHandle = 0;
                FailStartLocked(
                    status == 5 ? WinTaskErrorCodes.AccessDenied : WinTaskErrorCodes.SourceFailed,
                    status == 5 ? "ETW 会话需要管理员权限" : $"无法启动 ETW 会话（Win32 {status}）");
                return;
            }

            Guid provider = KernelNetworkProvider;
            uint enabled = NativeMethods.EnableTraceEx2(
                _sessionHandle,
                &provider,
                EventControlCodeEnableProvider,
                TraceLevelVerbose,
                ulong.MaxValue,
                0,
                0,
                0);
            if (enabled != 0)
            {
                FailStartLocked(
                    WinTaskErrorCodes.SourceFailed,
                    $"无法启用 Kernel-Network 提供程序（Win32 {enabled}）");
                return;
            }
        }

        GCHandle contextHandle = GCHandle.Alloc(this, GCHandleType.Normal);
        byte[] logfile = new byte[EventTraceLogfileSize];
        byte[] nameBytes = Encoding.Unicode.GetBytes(SessionName + "\0");
        ulong traceHandle;
        fixed (byte* logfilePtr = logfile)
        fixed (byte* namePtr = nameBytes)
        {
            *(nint*)(logfilePtr + 8) = (nint)namePtr;
            *(uint*)(logfilePtr + 28) = ProcessTraceModeRealTime | ProcessTraceModeEventRecord;
            *(nint*)(logfilePtr + 424) = (nint)(delegate* unmanaged[Stdcall]<nint, void>)&EventRecordCallback;
            *(nint*)(logfilePtr + EventTraceLogfileContextOffset) = GCHandle.ToIntPtr(contextHandle);
            traceHandle = NativeMethods.OpenTraceW(logfilePtr);
        }

        if (traceHandle == 0 || traceHandle == ulong.MaxValue)
        {
            contextHandle.Free();
            FailStartLocked(WinTaskErrorCodes.SourceFailed, "无法打开 ETW 实时跟踪");
            return;
        }

        _contextHandle = contextHandle;
        _traceHandle = traceHandle;
        _failureCode = null;
        _failureReason = null;
        _nextStartAttemptAtMs = 0;
        _thread = new Thread(() => ProcessTraceThread(traceHandle))
        {
            IsBackground = true,
            Name = "WinTask-ETW-Network",
        };
        _thread.Start();
    }

    private void FailStartLocked(string code, string reason)
    {
        StopSessionLocked();
        ReleaseSessionOwner(this);
        _failureCode = code;
        _failureReason = reason;
        _nextStartAttemptAtMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() + RetryDelayMs;
    }

    private void ProcessTraceThread(ulong handle)
    {
        uint status = NativeMethods.ProcessTrace(&handle, 1, 0, 0);
        lock (_gate)
        {
            if (_disposed || _traceHandle != handle)
            {
                return;
            }

            _traceHandle = 0;
            _failureCode = WinTaskErrorCodes.SourceFailed;
            _failureReason = status == 0
                ? "ETW 网络跟踪已停止"
                : $"ETW 网络跟踪异常退出（Win32 {status}）";
            _nextStartAttemptAtMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() + RetryDelayMs;
            if (_contextHandle.IsAllocated)
            {
                _contextHandle.Free();
                _contextHandle = default;
            }

            NativeMethods.CloseTrace(handle);
            StopSessionLocked();
            ReleaseSessionOwner(this);
        }
    }

    private static void ReleaseSessionOwner(EtwNetworkSource owner) =>
        Interlocked.CompareExchange(ref s_sessionOwner, null, owner);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void EventRecordCallback(nint recordPointer)
    {
        if (recordPointer == 0)
        {
            return;
        }

        byte* record = (byte*)recordPointer;
        nint contextPointer = *(nint*)(record + EventRecordUserContextOffset);
        if (contextPointer == 0)
        {
            return;
        }

        EtwNetworkSource? source;
        try
        {
            source = GCHandle.FromIntPtr(contextPointer).Target as EtwNetworkSource;
        }
        catch (InvalidOperationException)
        {
            return;
        }

        if (source is null)
        {
            return;
        }

        ReadOnlySpan<byte> header = new(record, EventRecordHeaderSize);
        if (!TryReadEventHeader(header, out ushort eventId, out _, out ushort userDataLength))
        {
            return;
        }

        if (userDataLength < 8)
        {
            return;
        }

        nint userData = *(nint*)(record + EventRecordUserDataOffset);
        if (userData == 0)
        {
            return;
        }

        ReadOnlySpan<byte> payload = new((void*)userData, userDataLength);
        if (!TryDecodeNetworkEvent(eventId, payload, out uint pid, out uint size, out bool isSend))
        {
            return;
        }

        source.Add(pid, size, isSend);
    }

    internal static bool TryReadEventHeader(
        ReadOnlySpan<byte> record,
        out ushort eventId,
        out byte version,
        out ushort userDataLength)
    {
        eventId = 0;
        version = 0;
        userDataLength = 0;
        if (record.Length < EventRecordHeaderSize)
        {
            return false;
        }

        eventId = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(EventRecordEventIdOffset, 2));
        version = record[EventRecordVersionOffset];
        userDataLength = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(EventRecordUserDataLengthOffset, 2));
        return true;
    }

    internal static bool TryDecodeNetworkEvent(
        ushort eventId,
        ReadOnlySpan<byte> payload,
        out uint pid,
        out uint size,
        out bool isSend)
    {
        pid = 0;
        size = 0;
        isSend = false;
        if (payload.Length < 8 || !TryClassifyNetworkEvent(eventId, out isSend))
        {
            return false;
        }

        pid = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        size = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4));
        return size != 0;
    }

    internal static bool TryClassifyNetworkEvent(ushort eventId, out bool isSend)
    {
        switch (eventId)
        {
            case 10:
            case 26:
            case 42:
            case 58:
                isSend = true;
                return true;
            case 11:
            case 27:
            case 43:
            case 59:
                isSend = false;
                return true;
            default:
                isSend = false;
                return false;
        }
    }

    private static void FillSessionProperties(byte* properties, byte[] loggerName)
    {
        *(uint*)(properties + 0) = (uint)(EventTracePropertiesSize + loggerName.Length);
        *(uint*)(properties + 40) = 1; // Wnode.ClientContext = QueryPerformanceCounter
        *(uint*)(properties + 44) = WnodeFlagTracedGuid;
        uint minimumBuffers = (uint)Math.Max(2, Environment.ProcessorCount * 2);
        *(uint*)(properties + 48) = 64; // BufferSize (KB)
        *(uint*)(properties + 52) = minimumBuffers;
        *(uint*)(properties + 56) = minimumBuffers * 2;
        *(uint*)(properties + 64) = EventTraceRealTimeMode;
        *(uint*)(properties + 68) = 1;  // FlushTimer (seconds)
        *(uint*)(properties + 112) = 0; // LogFileNameOffset
        *(uint*)(properties + 116) = EventTracePropertiesSize;
        for (int i = 0; i < loggerName.Length; i++)
        {
            properties[EventTracePropertiesSize + i] = loggerName[i];
        }
    }

    private void Add(uint pid, uint size, bool send)
    {
        lock (_counterGate)
        {
            if (_counters.TryGetValue(pid, out NetworkCounters existing))
            {
                _counters[pid] = send
                    ? new NetworkCounters(existing.SendBytes + size, existing.ReceiveBytes)
                    : new NetworkCounters(existing.SendBytes, existing.ReceiveBytes + size);
            }
            else
            {
                _counters[pid] = send ? new NetworkCounters(size, 0) : new NetworkCounters(0, size);
            }
        }
    }

    private void StopSessionLocked()
    {
        if (_sessionHandle == 0)
        {
            return;
        }

        byte[] properties = new byte[2048];
        byte[] loggerName = Encoding.Unicode.GetBytes(SessionName + "\0");
        fixed (byte* ptr = properties)
        {
            FillSessionProperties(ptr, loggerName);
            NativeMethods.ControlTraceW(_sessionHandle, SessionName, ptr, EventTraceControlStop);
        }

        _sessionHandle = 0;
    }

    public void Dispose()
    {
        Thread? thread;
        ulong handle;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            handle = _traceHandle;
            _traceHandle = 0;
            thread = _thread;
            _thread = null;
        }

        if (handle != 0)
        {
            NativeMethods.CloseTrace(handle);
        }

        bool exited = true;
        if (thread is not null && !ReferenceEquals(thread, Thread.CurrentThread))
        {
            exited = thread.Join(TimeSpan.FromSeconds(5));
        }

        if (!exited)
        {
            // The consumer thread still might call back into the GCHandle context; leak the
            // context instead of freeing it underneath a live callback.
            return;
        }

        lock (_gate)
        {
            if (_contextHandle.IsAllocated)
            {
                _contextHandle.Free();
                _contextHandle = default;
            }

            StopSessionLocked();
            ReleaseSessionOwner(this);
        }
    }

    private readonly record struct NetworkCounters(ulong SendBytes, ulong ReceiveBytes);
}
