using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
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
    private const int EventRecordEventIdOffset = 40;
    private const int EventRecordVersionOffset = 42;
    private const int EventRecordUserDataLengthOffset = 86;
    private const int EventRecordUserDataOffset = 96;
    private const ulong ProcessKeyword = 0x10;
    private const int MaxQueuedEvents = 2048;
    private static readonly Guid KernelProcessProvider = new("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");

    private static EtwProcessLifecycleSource? s_active;
    private readonly Lock _gate = new();
    private readonly ConcurrentQueue<ProcessLifecycleEvent> _events = new();
    private readonly ConcurrentDictionary<uint, ProcessKey> _activeKeys = new();
    private readonly long _startUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private ulong _sessionHandle;
    private ulong _traceHandle;
    private Thread? _thread;
    private bool _started;
    private bool _disposed;
    private string? _failureReason;
    private int _queuedCount;

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                EnsureStarted();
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
                EnsureStarted();
                return _failureReason;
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

    private void EnsureStarted()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        TryStart();
    }

    private void TryStart()
    {
        if (!WindowsNative.IsProcessElevated())
        {
            _failureReason = "ETW 进程生命周期采集需要管理员权限；标准权限下退回快照差分";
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
                _failureReason = status == 5
                    ? "ETW 会话需要管理员权限"
                    : $"无法启动进程 ETW 会话（Win32 {status}）";
                _sessionHandle = 0;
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
                _failureReason = $"无法启用 Kernel-Process 提供程序（Win32 {enabled}）";
                StopSession();
                return;
            }
        }

        byte[] logfile = new byte[EventTraceLogfileSize];
        byte[] nameBytes = Encoding.Unicode.GetBytes(SessionName + "\0");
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
            _failureReason = "无法打开进程 ETW 实时跟踪";
            _traceHandle = 0;
            StopSession();
            return;
        }

        s_active = this;
        _thread = new Thread(ProcessTraceThread)
        {
            IsBackground = true,
            Name = "WinTask-ETW-Process",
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
        EtwProcessLifecycleSource? source = Volatile.Read(ref s_active);
        if (source is null || recordPointer == 0)
        {
            return;
        }

        byte* record = (byte*)recordPointer;
        ushort eventId = *(ushort*)(record + EventRecordEventIdOffset);
        ushort version = *(ushort*)(record + EventRecordVersionOffset);
        ushort userDataLength = *(ushort*)(record + EventRecordUserDataLengthOffset);
        nint userData = *(nint*)(record + EventRecordUserDataOffset);
        if (userData == 0 || userDataLength < 12 || (eventId != 1 && eventId != 2))
        {
            return;
        }

        byte* data = (byte*)userData;
        try
        {
            if (eventId == 1)
            {
                source.HandleStart(data, userDataLength, version);
            }
            else
            {
                source.HandleStop(data, userDataLength, version);
            }
        }
        catch (AccessViolationException)
        {
            // Malformed payload from an unexpected provider version; ignore the event.
        }
    }

    private void HandleStart(byte* data, int length, ushort version)
    {
        uint pid = *(uint*)data;
        if (pid <= 4)
        {
            return;
        }

        long createFileTime = 0;
        uint parentPid = 0;
        int imageOffset = -1;
        if (version <= 2)
        {
            createFileTime = *(long*)(data + 4);
            parentPid = *(uint*)(data + 12);
            imageOffset = version == 0 ? 20 : 24;
        }
        else
        {
            // V3/V4: ProcessID, ProcessSequenceNumber (8-byte aligned), CreateTime,
            // ParentProcessID, ParentProcessSequenceNumber, SessionID, Flags, elevation fields, SID, ImageName.
            if (length >= 64)
            {
                createFileTime = *(long*)(data + 16);
                parentPid = *(uint*)(data + 24);
                int sidOffset = 56;
                if (sidOffset + 8 <= length)
                {
                    byte subAuthorityCount = data[sidOffset + 1];
                    int sidSize = 8 + (4 * subAuthorityCount);
                    int candidate = sidOffset + sidSize;
                    candidate = (candidate + 1) & ~1;
                    if (candidate < length)
                    {
                        imageOffset = candidate;
                    }
                }
            }
        }

        string imageName = imageOffset >= 0 ? ReadUnicodeString(data, length, imageOffset) : string.Empty;
        string processName = string.IsNullOrEmpty(imageName) ? "PID " + pid.ToString(System.Globalization.CultureInfo.InvariantCulture) : Path.GetFileName(imageName);
        var key = new ProcessKey(pid, createFileTime);
        _activeKeys[pid] = key;
        Enqueue(new ProcessLifecycleEvent(key, processName, parentPid, NowUnixMs(), IsStart: true, string.IsNullOrEmpty(imageName) ? null : imageName));
    }

    private void HandleStop(byte* data, int length, ushort version)
    {
        uint pid = *(uint*)data;
        if (pid <= 4)
        {
            return;
        }

        long createFileTime = length >= 12 ? *(long*)(data + 4) : 0;
        ProcessKey key = _activeKeys.TryRemove(pid, out ProcessKey active)
            ? active
            : new ProcessKey(pid, createFileTime);
        string imageName = string.Empty;
        if (version <= 1 && length > 48)
        {
            imageName = ReadAnsiString(data, length, 48);
        }

        string processName = string.IsNullOrEmpty(imageName) ? "PID " + pid.ToString(System.Globalization.CultureInfo.InvariantCulture) : Path.GetFileName(imageName);
        Enqueue(new ProcessLifecycleEvent(key, processName, 0, NowUnixMs(), IsStart: false, string.IsNullOrEmpty(imageName) ? null : imageName));
    }

    private long NowUnixMs() =>
        _startUnixMs + (long)Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds;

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

    private static string ReadUnicodeString(byte* data, int length, int offset)
    {
        if (offset < 0 || offset + 2 > length)
        {
            return string.Empty;
        }

        int chars = 0;
        int max = (length - offset) / 2;
        while (chars < max)
        {
            char c = *(char*)(data + offset + (chars * 2));
            if (c == '\0')
            {
                break;
            }

            if (c < 0x20 && c != '\t')
            {
                return string.Empty;
            }

            chars++;
        }

        if (chars == 0 || chars > 1024)
        {
            return string.Empty;
        }

        return new string((char*)(data + offset), 0, chars);
    }

    private static string ReadAnsiString(byte* data, int length, int offset)
    {
        if (offset < 0 || offset >= length)
        {
            return string.Empty;
        }

        int count = 0;
        int max = Math.Min(length - offset, 1024);
        while (count < max && data[offset + count] != 0)
        {
            count++;
        }

        return count == 0 ? string.Empty : Encoding.ASCII.GetString(data + offset, count);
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

    private void StopSession()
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
}
