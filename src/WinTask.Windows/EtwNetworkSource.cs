using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
    private const int EventRecordEventIdOffset = 40;
    private const int EventRecordUserDataLengthOffset = 86;
    private const int EventRecordUserDataOffset = 96;
    private static readonly Guid KernelNetworkProvider = new("7dd42a49-5329-4832-8dfd-43d979153a88");

    private static EtwNetworkSource? s_active;
    private readonly Lock _gate = new();
    private readonly Lock _counterGate = new();
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<uint, NetworkCounters> _counters = new();
    private ulong _sessionHandle;
    private ulong _traceHandle;
    private Thread? _thread;
    private long _lastTimestamp;
    private bool _started;
    private bool _disposed;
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

            if (!_started)
            {
                _started = true;
                TryStart();
            }

            if (_traceHandle == 0)
            {
                return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Failure(
                    WinTaskErrorCodes.AccessDenied,
                    _failureReason ?? "ETW 每进程网络采集需要管理员权限",
                    "etw-network"));
            }

            long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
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

    private void TryStart()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            _failureReason = "ETW 每进程网络采集需要管理员权限；标准权限下显示 — 与源健康提示";
            return;
        }

        byte[] properties = new byte[2048];
        byte[] loggerName = System.Text.Encoding.Unicode.GetBytes(SessionName + "\0");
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
                _failureReason = status == 5
                    ? "ETW 会话需要管理员权限"
                    : $"无法启动 ETW 会话（Win32 {status}）";
                _sessionHandle = 0;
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
                _failureReason = $"无法启用 Kernel-Network 提供程序（Win32 {enabled}）";
                StopSession();
                return;
            }
        }

        byte[] logfile = new byte[EventTraceLogfileSize];
        byte[] nameBytes = System.Text.Encoding.Unicode.GetBytes(SessionName + "\0");
        fixed (byte* logfilePtr = logfile)
        fixed (byte* namePtr = nameBytes)
        {
            *(nint*)(logfilePtr + 8) = (nint)namePtr;
            *(uint*)(logfilePtr + 28) = ProcessTraceModeRealTime | ProcessTraceModeEventRecord;
            *(nint*)(logfilePtr + 424) = (nint)(delegate* unmanaged[Stdcall]<nint, void>)&EventRecordCallback;
            _traceHandle = NativeMethods.OpenTraceW(logfilePtr);
        }

        if (_traceHandle == 0 || _traceHandle == ulong.MaxValue)
        {
            _failureReason = "无法打开 ETW 实时跟踪";
            _traceHandle = 0;
            StopSession();
            return;
        }

        s_active = this;
        _thread = new Thread(ProcessTraceThread)
        {
            IsBackground = true,
            Name = "WinTask-ETW-Network",
        };
        _thread.Start();
    }

    private void ProcessTraceThread()
    {
        ulong handle = _traceHandle;
        NativeMethods.ProcessTrace(&handle, 1, 0, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void EventRecordCallback(nint recordPointer)
    {
        EtwNetworkSource? source = Volatile.Read(ref s_active);
        if (source is null || recordPointer == 0)
        {
            return;
        }

        byte* record = (byte*)recordPointer;
        ushort eventId = *(ushort*)(record + EventRecordEventIdOffset);
        ushort userDataLength = *(ushort*)(record + EventRecordUserDataLengthOffset);
        nint userData = *(nint*)(record + EventRecordUserDataOffset);
        if (userDataLength < 8 || userData == 0)
        {
            return;
        }

        uint pid = *(uint*)userData;
        uint size = *(uint*)(userData + 4);
        if (size == 0)
        {
            return;
        }

        // Microsoft-Windows-Kernel-Network byte-count events, each starting with {uint pid, uint size}:
        // IPv4 TCP send/receive 10/11, IPv6 TCP 26/27, IPv4 UDP 42/43, IPv6 UDP 58/59.
        // Connect/retransmit/fail/TCPCOPY events carry no new user payload bytes and are not counted.
        if (!TryClassifyNetworkEvent(eventId, out bool isSend))
        {
            return;
        }

        source.Add(pid, size, isSend);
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

    private void StopSession()
    {
        if (_sessionHandle == 0)
        {
            return;
        }

        byte[] properties = new byte[2048];
        byte[] loggerName = System.Text.Encoding.Unicode.GetBytes(SessionName + "\0");
        fixed (byte* ptr = properties)
        {
            FillSessionProperties(ptr, loggerName);
            NativeMethods.ControlTraceW(_sessionHandle, SessionName, ptr, EventTraceControlStop);
        }

        _sessionHandle = 0;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_traceHandle != 0)
            {
                NativeMethods.CloseTrace(_traceHandle);
                _traceHandle = 0;
            }

            if (ReferenceEquals(Volatile.Read(ref s_active), this))
            {
                Volatile.Write(ref s_active, null);
            }

            StopSession();
        }
    }

    private readonly record struct NetworkCounters(ulong SendBytes, ulong ReceiveBytes);
}
