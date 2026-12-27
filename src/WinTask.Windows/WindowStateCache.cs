using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>One visible top-level application window mapped to its owning process.</summary>
internal readonly record struct VisibleWindowEntry(nint Hwnd, uint Pid);

/// <summary>
/// Caches the visible-window classification for <see cref="WindowsNative.FillWindowStates"/>.
/// Visible changes invalidate the cached scan through WinEvent hooks (plus a bounded freshness
/// fallback), while the cheap hung probe still runs for cached visible windows on every call.
/// </summary>
internal sealed class WindowStateCache
{
    private readonly Lock _gate = new();
    private readonly Action<List<VisibleWindowEntry>> _scan;
    private readonly Func<nint, bool> _isHung;
    private readonly Func<long> _clockMs;
    private readonly Func<bool> _eventsActive;
    private readonly long _maxVisibleAgeMs;
    private List<VisibleWindowEntry> _entries = [];
    private HashSet<uint> _visiblePids = [];
    private long _eventVersion;
    private long _scannedVersion = -1;
    private long _scannedAtMs;
    private bool _hasSnapshot;
    private int _scanCount;

    internal WindowStateCache(
        Action<List<VisibleWindowEntry>> scan,
        Func<nint, bool> isHung,
        Func<long> clockMs,
        Func<bool> eventsActive,
        long maxVisibleAgeMs)
    {
        _scan = scan;
        _isHung = isHung;
        _clockMs = clockMs;
        _eventsActive = eventsActive;
        _maxVisibleAgeMs = maxVisibleAgeMs;
    }

    internal int ScanCount
    {
        get
        {
            lock (_gate)
            {
                return _scanCount;
            }
        }
    }

    /// <summary>Marks the cached visible-window classification as stale.</summary>
    internal void Invalidate() => Interlocked.Increment(ref _eventVersion);

    internal void Fill(HashSet<uint> visiblePids, HashSet<uint> hungPids)
    {
        visiblePids.Clear();
        hungPids.Clear();

        List<VisibleWindowEntry> entries;
        HashSet<uint> visible;
        lock (_gate)
        {
            long version = Volatile.Read(ref _eventVersion);
            long now = _clockMs();
            bool eventsActive = _eventsActive();
            bool stale = !_hasSnapshot
                || !eventsActive
                || version != _scannedVersion
                || now - _scannedAtMs >= _maxVisibleAgeMs;
            if (stale)
            {
                var scanned = new List<VisibleWindowEntry>();
                _scan(scanned);
                var nextVisible = new HashSet<uint>(scanned.Count);
                for (int i = 0; i < scanned.Count; i++)
                {
                    nextVisible.Add(scanned[i].Pid);
                }

                _entries = scanned;
                _visiblePids = nextVisible;
                _scannedVersion = version;
                _scannedAtMs = now;
                _hasSnapshot = true;
                _scanCount++;
            }

            entries = _entries;
            visible = _visiblePids;
            foreach (uint pid in visible)
            {
                visiblePids.Add(pid);
            }
        }

        for (int i = 0; i < entries.Count; i++)
        {
            if (_isHung(entries[i].Hwnd))
            {
                hungPids.Add(entries[i].Pid);
            }
        }
    }
}

/// <summary>Out-of-context WinEvent monitor that invalidates the shared window-state cache.</summary>
internal static unsafe class WindowEventMonitor
{
    private const uint EventSystemMinimizeStart = 0x0016;
    private const uint EventSystemMinimizeEnd = 0x0017;
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectHide = 0x8003;
    private const uint EventObjectCloaked = 0x8017;
    private const uint EventObjectUncloaked = 0x8018;
    private const uint WineventOutOfContext = 0x0000;

    private static Action? s_invalidate;
    private static int s_started;
    private static int s_active;

    internal static bool IsActive => Volatile.Read(ref s_active) != 0;

    internal static void EnsureStarted(Action invalidate)
    {
        if (Interlocked.CompareExchange(ref s_started, 1, 0) != 0)
        {
            return;
        }

        s_invalidate = invalidate;
        var thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "WinTask.WindowEventMonitor",
        };
        thread.Start();
    }

    private static void Run()
    {
        var hooks = new nint[3];
        try
        {
            hooks[0] = NativeMethods.SetWinEventHook(
                EventObjectCreate,
                EventObjectHide,
                0,
                &OnWinEvent,
                0,
                0,
                WineventOutOfContext);
            hooks[1] = NativeMethods.SetWinEventHook(
                EventObjectCloaked,
                EventObjectUncloaked,
                0,
                &OnWinEvent,
                0,
                0,
                WineventOutOfContext);
            hooks[2] = NativeMethods.SetWinEventHook(
                EventSystemMinimizeStart,
                EventSystemMinimizeEnd,
                0,
                &OnWinEvent,
                0,
                0,
                WineventOutOfContext);
        }
        catch (Exception)
        {
            // Fall back to per-call scanning when hooks cannot be installed.
        }

        int installed = 0;
        for (int i = 0; i < hooks.Length; i++)
        {
            if (hooks[i] != 0)
            {
                installed++;
            }
        }

        Volatile.Write(ref s_active, installed > 0 ? 1 : 0);
        if (installed == 0)
        {
            return;
        }

        while (NativeMethods.GetMessageW(out NativeMethods.Msg msg, 0, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessageW(ref msg);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static void OnWinEvent(nint hook, uint eventId, nint hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
    {
        if (idObject != 0 || idChild != 0 || hwnd == 0)
        {
            return;
        }

        Volatile.Read(ref s_invalidate)?.Invoke();
    }
}
