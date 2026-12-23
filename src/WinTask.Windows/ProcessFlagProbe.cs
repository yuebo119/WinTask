using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

[StructLayout(LayoutKind.Sequential)]
internal struct ProcessPowerThrottlingState
{
    public uint Version;
    public uint ControlMask;
    public uint StateMask;
}

internal readonly record struct ProcessFlagState(bool IsProtected, bool IsEfficiencyMode, bool Is32Bit = false);

/// <summary>
/// Reads real per-process protection and efficiency-mode flags off the sampling hot path.
/// Results are cached by ProcessKey and refreshed by a bounded, prioritized background drain;
/// the NT snapshot only reads the latest cached values and never blocks on OpenProcess calls.
/// </summary>
internal sealed class ProcessFlagCache
{
    private const int MaxQueue = 1024;
    private const int MaxCacheEntries = 2048;
    private const long PriorityTtlMs = 2500;
    private const long NormalTtlMs = 8000;
    private const long RetryBackoffMs = 15000;

    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<ProcessKey, CacheEntry> _cache = new();
    private readonly Dictionary<ProcessKey, long> _retryAfterMs = new();
    private readonly Queue<ProcessKey> _priorityQueue = new();
    private readonly Queue<ProcessKey> _normalQueue = new();
    private readonly HashSet<ProcessKey> _queued = new();
    private Task? _drain;

    public ProcessFlagCache(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ProcessFlagState Get(ProcessKey key, bool priority, long nowUnixMs)
    {
        lock (_gate)
        {
            ProcessFlagState state = default;
            if (_cache.TryGetValue(key, out CacheEntry entry))
            {
                state = entry.State;
                long ttl = priority ? PriorityTtlMs : NormalTtlMs;
                if (nowUnixMs - entry.RefreshedAtMs < ttl)
                {
                    return state;
                }
            }

            if (CanQueue(key, nowUnixMs))
            {
                Enqueue(key, priority);
                StartDrainIfIdle();
            }

            return state;
        }
    }

    public void SetEfficiencyMode(ProcessKey key, bool enabled)
    {
        long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_gate)
        {
            ProcessFlagState current = _cache.TryGetValue(key, out CacheEntry entry) ? entry.State : default;
            // Optimistic readback: the kernel applies throttling asynchronously, so querying the
            // target immediately after SetProcessInformation can still return the previous state.
            // Keep the confirmed command result for this cache TTL, then refresh from the OS.
            _cache[key] = new CacheEntry(current with { IsEfficiencyMode = enabled }, now);
            _retryAfterMs.Remove(key);
        }
    }

    private bool CanQueue(ProcessKey key, long nowUnixMs) =>
        !_queued.Contains(key)
        && _queued.Count < MaxQueue
        && (!_retryAfterMs.TryGetValue(key, out long retryAt) || nowUnixMs >= retryAt);

    private void Enqueue(ProcessKey key, bool priority)
    {
        _queued.Add(key);
        if (priority)
        {
            _priorityQueue.Enqueue(key);
        }
        else
        {
            _normalQueue.Enqueue(key);
        }
    }

    private void StartDrainIfIdle()
    {
        if (_drain is null || _drain.IsCompleted)
        {
            _drain = Task.Run(DrainAsync);
        }
    }

    private async Task DrainAsync()
    {
        while (true)
        {
            ProcessKey key;
            lock (_gate)
            {
                if (!_priorityQueue.TryDequeue(out key) && !_normalQueue.TryDequeue(out key))
                {
                    _drain = null;
                    return;
                }
            }

            bool success;
            ProcessFlagState state = default;
            try
            {
                success = ProcessFlagProbe.TryQuery(key, out state);
            }
            catch (Exception)
            {
                success = false;
            }

            long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            lock (_gate)
            {
                _queued.Remove(key);
                if (success)
                {
                    _cache[key] = new CacheEntry(state, now);
                    _retryAfterMs.Remove(key);
                }
                else
                {
                    _retryAfterMs[key] = now + RetryBackoffMs;
                }

                if (_cache.Count > MaxCacheEntries || _retryAfterMs.Count > MaxCacheEntries)
                {
                    _cache.Clear();
                    _retryAfterMs.Clear();
                }
            }

            await Task.Yield();
        }
    }

    private readonly record struct CacheEntry(ProcessFlagState State, long RefreshedAtMs);
}

internal static unsafe class ProcessFlagProbe
{
    public static bool TryQuery(ProcessKey key, out ProcessFlagState state)
    {
        state = default;
        if (key.Pid is 0 or 4)
        {
            state = new ProcessFlagState(IsProtected: true, IsEfficiencyMode: false);
            return true;
        }

        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            return false;
        }

        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (creation != 0 && key.CreationTime100ns != 0 && creation != key.CreationTime100ns)
            {
                return false;
            }

            bool isProtected = WindowsNative.IsHandleProtected(handle);
            bool isEfficiencyMode = false;
            var throttling = new ProcessPowerThrottlingState { Version = 1 };
            if (NativeMethods.GetProcessInformation(
                    handle,
                    WindowsNative.ProcessPowerThrottlingClass,
                    &throttling,
                    (uint)sizeof(ProcessPowerThrottlingState)) == 0)
            {
                // Windows 10 rejects GetProcessInformation(ProcessPowerThrottling) with
                // ERROR_INVALID_PARAMETER even though SetProcessInformation works; the same
                // PROCESS_POWER_THROTTLING_STATE is available through the native query class 77.
                var nativeState = new ProcessPowerThrottlingState { Version = 1 };
                if (NativeMethods.NtQueryInformationProcess(
                        handle,
                        WindowsNative.ProcessPowerThrottlingStateClass,
                        &nativeState,
                        sizeof(ProcessPowerThrottlingState),
                        out _) == 0)
                {
                    throttling = nativeState;
                }
            }

            isEfficiencyMode = (throttling.StateMask & 1u) != 0;
            bool is32Bit = false;
            if (NativeMethods.IsWow64Process2(handle, out ushort processMachine, out _) != 0)
            {
                // IMAGE_FILE_MACHINE_I386 (0x014c) / ARMNT (0x01c4): 32-bit WOW64 guest process.
                is32Bit = processMachine is 0x014c or 0x01c4;
            }

            state = new ProcessFlagState(isProtected, isEfficiencyMode, is32Bit);
            return true;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
