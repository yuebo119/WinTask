using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Per-process network throughput from the NT Kernel Logger network TCP/IP events.
/// Requires an elevated process; otherwise the source reports a structured unavailable result
/// so the UI shows N/A and a source-health hint instead of fabricated zeros.
/// </summary>
public sealed unsafe class EtwNetworkSource : IPerProcessNetworkSource, IDisposable
{
    private const string LoggerName = "NT Kernel Logger";
    private const uint EventTraceRealTimeMode = 0x00000100;
    private const uint EventTraceNetworkTcpIpFlag = 0x00000040;
    private const uint WnodeFlagTracedGuid = 0x00020000;
    private const uint ProcessTraceModeRealTime = 0x00000100;
    private const uint ProcessTraceModeEventRecord = 0x00001000;
    private const uint EventTraceControlStop = 1;
    private const int EventTracePropertiesSize = 120;
    private const int EventTraceLogfileSize = 448;
    private const int EventRecordEventIdOffset = 40;
    private const int EventRecordUserDataLengthOffset = 86;
    private const int EventRecordUserDataOffset = 96;

    private static EtwNetworkSource? s_active;
    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<uint, NetworkCounters> _counters = new();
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
            _lastTimestamp = nowTimestamp;

            var rates = new Dictionary<uint, NetworkRateSample>();
            double unknownSendMbps = 0;
            double unknownReceiveMbps = 0;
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
            else
            {
                _counters.Clear();
            }

            foreach (KeyValuePair<uint, NetworkCounters> pair in _counters)
            {
                _counters.TryRemove(pair.Key, out _);
            }

            return ValueTask.FromResult(Result<PerProcessNetworkBatch>.Success(
                new PerProcessNetworkBatch(rates, unknownSendMbps, unknownReceiveMbps)));
        }
    }

    private void TryStart()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            _failureReason = "ETW 每进程网络采集需要管理员权限；标准权限下显示 — 与源健康提示";
            return;
        }

        byte[] properties = new byte[4096];
        byte[] loggerName = System.Text.Encoding.Unicode.GetBytes(LoggerName + "\0");
        fixed (byte* propsPtr = properties)
        {
            // WNODE_HEADER.Flags = WNODE_FLAG_TRACED_GUID
            *(uint*)(propsPtr + 44) = WnodeFlagTracedGuid;
            // EVENT_TRACE_PROPERTIES fields
            *(uint*)(propsPtr + 48) = 64;          // BufferSize (KB)
            *(uint*)(propsPtr + 52) = 6;           // MinimumBuffers
            *(uint*)(propsPtr + 56) = 64;          // MaximumBuffers
            *(uint*)(propsPtr + 64) = EventTraceRealTimeMode;
            *(uint*)(propsPtr + 72) = EventTraceNetworkTcpIpFlag;
            *(uint*)(propsPtr + 112) = 0;          // LogFileNameOffset
            *(uint*)(propsPtr + 116) = EventTracePropertiesSize;
            for (int i = 0; i < loggerName.Length && EventTracePropertiesSize + i < properties.Length; i++)
            {
                properties[EventTracePropertiesSize + i] = loggerName[i];
            }

            uint status = NativeMethods.StartTraceW(out _sessionHandle, LoggerName, propsPtr);
            if (status != 0)
            {
                _failureReason = status == 5
                    ? "ETW 会话需要管理员权限"
                    : status == 183
                        ? "NT Kernel Logger 会话已被其他程序占用"
                        : $"无法启动 ETW 会话（Win32 {status}）";
                _sessionHandle = 0;
                return;
            }
        }

        byte[] logfile = new byte[EventTraceLogfileSize];
        byte[] nameBytes = System.Text.Encoding.Unicode.GetBytes(LoggerName + "\0");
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
            _failureReason = "无法打开 NT Kernel Logger 实时跟踪";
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

        // NT Kernel Logger network events: 10/12/14/16 send (v4/v6 TCP/UDP), 11/13/15/17 receive.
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
            case 12:
            case 14:
            case 16:
                isSend = true;
                return true;
            case 11:
            case 13:
            case 15:
            case 17:
                isSend = false;
                return true;
            default:
                isSend = false;
                return false;
        }
    }

    private void Add(uint pid, uint size, bool send)
    {
        _counters.AddOrUpdate(
            pid,
            _ => send ? new NetworkCounters(size, 0) : new NetworkCounters(0, size),
            (_, existing) => send
                ? new NetworkCounters(existing.SendBytes + size, existing.ReceiveBytes)
                : new NetworkCounters(existing.SendBytes, existing.ReceiveBytes + size));
    }

    private void StopSession()
    {
        if (_sessionHandle == 0)
        {
            return;
        }

        byte[] properties = new byte[4096];
        fixed (byte* ptr = properties)
        {
            *(uint*)(ptr + 116) = EventTracePropertiesSize;
            NativeMethods.ControlTraceW(0, LoggerName, ptr, EventTraceControlStop);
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
