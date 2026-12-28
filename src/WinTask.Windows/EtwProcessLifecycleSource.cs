using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Process start/exit events from the Microsoft-Windows-Kernel-Process provider in a dedicated
/// real-time ETW session. Requires elevation; when unavailable, <see cref="IsAvailable"/> is false
/// and the history recorder falls back to snapshot diffing for lifecycle records.
/// </summary>
public sealed unsafe class EtwProcessLifecycleSource : IProcessLifecycleSource
{
    private const string SessionName = "WinTask-Process";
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
    private const int EventRecordTimeOffset = 16;
    private const int EventRecordEventIdOffset = 40;
    private const int EventRecordVersionOffset = 42;
    private const int EventRecordUserDataLengthOffset = 86;
    private const int EventRecordUserDataOffset = 96;
    private const int EventRecordUserContextOffset = 104;
    private const int EventRecordHeaderSize = 112;
    private const ulong ProcessKeyword = 0x10;
    private const int MaxQueuedEvents = 2048;
    private const long RetryDelayMs = 5_000;
    private const long FileTimeEpochOffsetMs = 11_644_473_600_000L;
    private static readonly Guid KernelProcessProvider = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");

    // The ETW session name is process-wide; a second local instance must not stop the first
    // instance's live session. Cross-process stale sessions are still cleaned up on StartTrace.
    private static EtwProcessLifecycleSource? s_sessionOwner;

    internal static int ActiveSessionCount => Volatile.Read(ref s_sessionOwner) is null ? 0 : 1;
    private readonly Lock _gate = new();
    private readonly ConcurrentQueue<ProcessLifecycleEvent> _events = new();
    private readonly ConcurrentDictionary<uint, ProcessKey> _activeKeys = new();
    private readonly TimeProvider _timeProvider;
    private readonly long _qpcBase;
    private readonly long _qpcFrequency;
    private readonly long _unixBaseMs;
    private ulong _sessionHandle;
    private ulong _traceHandle;
    private GCHandle _contextHandle;
    private Thread? _thread;
    private bool _disposed;
    private long _nextStartAttemptAtMs;
    private string? _failureReason;
    private int _queuedCount;

    public EtwProcessLifecycleSource(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;

        long frequency = Stopwatch.Frequency;
        if (NativeMethods.QueryPerformanceFrequency(out long nativeFrequency) != 0 && nativeFrequency > 0)
        {
            frequency = nativeFrequency;
        }

        long qpc = 0;
        long fileTime = 0;
        bool calibrated = NativeMethods.QueryPerformanceCounter(out qpc) != 0
            && qpc > 0
            && frequency > 0;
        if (calibrated)
        {
            NativeMethods.GetSystemTimePreciseAsFileTime(out fileTime);
            calibrated = fileTime > 0;
        }

        if (calibrated)
        {
            _qpcBase = qpc;
            _qpcFrequency = frequency;
            _unixBaseMs = (fileTime / 10_000L) - FileTimeEpochOffsetMs;
        }
        else
        {
            _qpcBase = Stopwatch.GetTimestamp();
            _qpcFrequency = frequency > 0 ? frequency : 1;
            _unixBaseMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        }
    }

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                EnsureStartedLocked();
                return _traceHandle != 0;
            }
        }
    }

    public string? UnavailableReason
    {
        get
        {
            lock (_gate)
            {
                EnsureStartedLocked();
                return _traceHandle != 0 ? null : _failureReason;
            }
        }
    }

    public IReadOnlyList<ProcessLifecycleEvent>? Drain()
    {
        if (_events.IsEmpty)
        {
            return null;
        }

        var drained = new List<ProcessLifecycleEvent>();
        while (_events.TryDequeue(out ProcessLifecycleEvent? item))
        {
            drained.Add(item);
            Interlocked.Decrement(ref _queuedCount);
        }

        return drained;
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
            FailStartLocked("ETW 进程生命周期采集需要管理员权限；标准权限下退回快照差分");
            return;
        }

        if (Interlocked.CompareExchange(ref s_sessionOwner, this, null) is not null)
        {
            FailStartLocked("ETW 进程生命周期会话已被另一个实例占用");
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
                FillSessionProperties(propsPtr, loggerName);
                NativeMethods.ControlTraceW(0, SessionName, propsPtr, EventTraceControlStop);
                Array.Clear(properties, 0, properties.Length);
                FillSessionProperties(propsPtr, loggerName);
                status = NativeMethods.StartTraceW(out _sessionHandle, SessionName, propsPtr);
            }

            if (status != 0)
            {
                _sessionHandle = 0;
                FailStartLocked(status == 5
                    ? "ETW 会话需要管理员权限"
                    : $"无法启动进程 ETW 会话（Win32 {status}）");
                return;
            }

            Guid provider = KernelProcessProvider;
            uint enabled = NativeMethods.EnableTraceEx2(
                _sessionHandle,
                &provider,
                EventControlCodeEnableProvider,
                TraceLevelVerbose,
                ProcessKeyword,
                0,
                0,
                0);
            if (enabled != 0)
            {
                FailStartLocked($"无法启用 Kernel-Process 提供程序（Win32 {enabled}）");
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
            FailStartLocked("无法打开进程 ETW 实时跟踪");
            return;
        }

        _contextHandle = contextHandle;
        _traceHandle = traceHandle;
        _failureReason = null;
        _nextStartAttemptAtMs = 0;
        _thread = new Thread(() => ProcessTraceThread(traceHandle))
        {
            IsBackground = true,
            Name = "WinTask-ETW-Process",
        };
        _thread.Start();
    }

    private void FailStartLocked(string reason)
    {
        StopSessionLocked();
        ReleaseSessionOwner(this);
        _failureReason = reason;
        _nextStartAttemptAtMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds() + RetryDelayMs;
    }

    private void ProcessTraceThread(ulong handle)
    {
        // With Wnode.ClientContext = QueryPerformanceCounter, ProcessTrace returns once the
        // session is stopped or the trace handle is closed. A normal return (0) is still a
        // terminal state for this consumer: mark the source unavailable and allow a later retry.
        uint status = NativeMethods.ProcessTrace(&handle, 1, 0, 0);
        lock (_gate)
        {
            if (_disposed || _traceHandle != handle)
            {
                return;
            }

            _traceHandle = 0;
            _failureReason = status == 0
                ? "ETW 进程跟踪已停止"
                : $"ETW 进程跟踪异常退出（Win32 {status}）";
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

    private static void ReleaseSessionOwner(EtwProcessLifecycleSource owner) =>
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

        EtwProcessLifecycleSource? source;
        try
        {
            source = GCHandle.FromIntPtr(contextPointer).Target as EtwProcessLifecycleSource;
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
        if (!TryReadEventHeader(header, out ushort eventId, out byte version, out ushort userDataLength, out long timestamp))
        {
            return;
        }

        if (userDataLength == 0)
        {
            return;
        }

        nint userData = *(nint*)(record + EventRecordUserDataOffset);
        if (userData == 0)
        {
            return;
        }

        ReadOnlySpan<byte> payload = new((void*)userData, userDataLength);
        if (!TryParseLifecyclePayload(
                eventId,
                version,
                payload,
                out bool isStart,
                out uint pid,
                out long createFileTime,
                out uint parentPid,
                out string? imageName))
        {
            return;
        }

        if (pid <= 4)
        {
            return;
        }

        long eventUnixMs = source.ConvertEventTimestampToUnixMs(timestamp);
        var key = new ProcessKey(pid, createFileTime);
        if (isStart)
        {
            source._activeKeys[pid] = key;
        }
        else if (source._activeKeys.TryRemove(pid, out ProcessKey active))
        {
            key = active;
        }

        string processName = string.IsNullOrEmpty(imageName)
            ? "PID " + pid.ToString(CultureInfo.InvariantCulture)
            : Path.GetFileName(imageName);
        source.Enqueue(new ProcessLifecycleEvent(key, processName, parentPid, eventUnixMs, isStart, imageName));
    }

    internal static bool TryReadEventHeader(
        ReadOnlySpan<byte> record,
        out ushort eventId,
        out byte version,
        out ushort userDataLength,
        out long timestamp)
    {
        eventId = 0;
        version = 0;
        userDataLength = 0;
        timestamp = 0;
        if (record.Length < EventRecordHeaderSize)
        {
            return false;
        }

        timestamp = BinaryPrimitives.ReadInt64LittleEndian(record.Slice(EventRecordTimeOffset, 8));
        eventId = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(EventRecordEventIdOffset, 2));
        // EVENT_DESCRIPTOR.Version is a UCHAR immediately after EventId; reading a USHORT would
        // include Channel and mis-select the payload layout.
        version = record[EventRecordVersionOffset];
        userDataLength = BinaryPrimitives.ReadUInt16LittleEndian(record.Slice(EventRecordUserDataLengthOffset, 2));
        return true;
    }

    internal static bool TryParseLifecyclePayload(
        ushort eventId,
        byte version,
        ReadOnlySpan<byte> data,
        out bool isStart,
        out uint pid,
        out long createFileTime,
        out uint parentPid,
        out string? imageName)
    {
        isStart = eventId == 1;
        pid = 0;
        createFileTime = 0;
        parentPid = 0;
        imageName = null;
        if (eventId is not (1 or 2))
        {
            return false;
        }

        if (eventId == 1)
        {
            int imageOffset;
            switch (version)
            {
                case 0:
                    if (data.Length < 20)
                    {
                        return false;
                    }

                    pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                    createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(4, 8));
                    parentPid = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12, 4));
                    imageOffset = 20;
                    break;
                case 1:
                case 2:
                    if (data.Length < 24)
                    {
                        return false;
                    }

                    pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                    createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(4, 8));
                    parentPid = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12, 4));
                    imageOffset = 24;
                    break;
                case 3:
                case 4:
                    // ProcessID, ProcessSequenceNumber, CreateTime, ParentProcessID,
                    // ParentProcessSequenceNumber, SessionID, Flags, TokenElevationType,
                    // TokenIsElevated, MandatoryLabel (SID), ImageName, ...
                    if (data.Length < 56)
                    {
                        return false;
                    }

                    pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                    createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(12, 8));
                    parentPid = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(20, 4));
                    const int sidOffset = 48;
                    int subAuthorityCount = data[sidOffset + 1];
                    int sidSize = 8 + (4 * subAuthorityCount);
                    long candidate = (long)sidOffset + sidSize;
                    if (candidate > data.Length)
                    {
                        return false;
                    }

                    imageOffset = (int)candidate;
                    break;
                default:
                    return false;
            }

            if (!TryReadUnicodeString(data, imageOffset, out imageName))
            {
                return false;
            }

            return true;
        }

        int stopImageOffset;
        switch (version)
        {
            case 0:
                if (data.Length < 48)
                {
                    return false;
                }

                pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(4, 8));
                stopImageOffset = 48;
                break;
            case 1:
                if (data.Length < 76)
                {
                    return false;
                }

                pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(4, 8));
                stopImageOffset = 76;
                break;
            case 2:
                if (data.Length < 84)
                {
                    return false;
                }

                pid = BinaryPrimitives.ReadUInt32LittleEndian(data);
                createFileTime = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(12, 8));
                stopImageOffset = 84;
                break;
            default:
                return false;
        }

        return TryReadAnsiString(data, stopImageOffset, out imageName);
    }

    private static bool TryReadUnicodeString(ReadOnlySpan<byte> data, int offset, out string? value)
    {
        value = null;
        if (offset < 0 || offset + 2 > data.Length)
        {
            return false;
        }

        int count = 0;
        int max = Math.Min((data.Length - offset) / 2, 1025);
        while (count < max)
        {
            int pos = offset + (count * 2);
            if (pos + 1 >= data.Length)
            {
                return false;
            }

            char c = (char)(data[pos] | (data[pos + 1] << 8));
            if (c == '\0')
            {
                if (count > 0)
                {
                    value = Encoding.Unicode.GetString(data.Slice(offset, count * 2));
                }

                return true;
            }

            if (c < 0x20 && c != '\t')
            {
                return false;
            }

            if (count >= 1024)
            {
                return false;
            }

            count++;
        }

        return false;
    }

    private static bool TryReadAnsiString(ReadOnlySpan<byte> data, int offset, out string? value)
    {
        value = null;
        if (offset < 0 || offset >= data.Length)
        {
            return false;
        }

        int max = Math.Min(data.Length - offset, 1024);
        for (int count = 0; count < max; count++)
        {
            byte b = data[offset + count];
            if (b == 0)
            {
                if (count > 0)
                {
                    value = Encoding.ASCII.GetString(data.Slice(offset, count));
                }

                return true;
            }
        }

        return false;
    }

    internal static long ConvertQpcTimestamp(
        long qpcTimestamp,
        long qpcBase,
        long unixBaseMs,
        long qpcFrequency,
        long nowQpc,
        long fallbackUnixMs)
    {
        if (qpcTimestamp <= 0 || qpcBase <= 0 || qpcFrequency <= 0)
        {
            return fallbackUnixMs;
        }

        long drift = qpcTimestamp - nowQpc;
        long maxDrift = qpcFrequency * 86_400L;
        if (drift > maxDrift || drift < -maxDrift)
        {
            return fallbackUnixMs;
        }

        double elapsedMs = (qpcTimestamp - qpcBase) * 1000.0 / qpcFrequency;
        if (!double.IsFinite(elapsedMs))
        {
            return fallbackUnixMs;
        }

        return unixBaseMs + (long)Math.Round(elapsedMs);
    }

    private long ConvertEventTimestampToUnixMs(long qpcTimestamp) =>
        ConvertQpcTimestamp(
            qpcTimestamp,
            _qpcBase,
            _unixBaseMs,
            _qpcFrequency,
            Stopwatch.GetTimestamp(),
            NowUnixMs());

    private long NowUnixMs() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    private void Enqueue(ProcessLifecycleEvent item)
    {
        if (Interlocked.Increment(ref _queuedCount) > MaxQueuedEvents)
        {
            if (_events.TryDequeue(out _))
            {
                Interlocked.Decrement(ref _queuedCount);
            }
        }

        _events.Enqueue(item);
    }

    private static void FillSessionProperties(byte* properties, byte[] loggerName)
    {
        *(uint*)(properties + 0) = (uint)(EventTracePropertiesSize + loggerName.Length);
        *(uint*)(properties + 40) = 1;
        *(uint*)(properties + 44) = WnodeFlagTracedGuid;
        uint minimumBuffers = (uint)Math.Max(2, Environment.ProcessorCount * 2);
        *(uint*)(properties + 48) = 64;
        *(uint*)(properties + 52) = minimumBuffers;
        *(uint*)(properties + 56) = minimumBuffers * 2;
        *(uint*)(properties + 64) = EventTraceRealTimeMode;
        *(uint*)(properties + 68) = 1;
        *(uint*)(properties + 112) = 0;
        *(uint*)(properties + 116) = EventTracePropertiesSize;
        for (int i = 0; i < loggerName.Length; i++)
        {
            properties[EventTracePropertiesSize + i] = loggerName[i];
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
            // context instead of freeing it underneath a live callback. CloseTrace above should
            // unblock normal ETW shutdown, so this path is only a last-resort safeguard.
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
}
