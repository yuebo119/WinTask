using System;
using System.Threading;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Per-user/per-session single instance guard plus activation of the existing WinTask window.</summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private Mutex? _mutex;

    private SingleInstanceGuard(Mutex? mutex, bool isPrimary)
    {
        _mutex = mutex;
        IsPrimary = isPrimary;
    }

    public bool IsPrimary { get; }

    /// <param name="instanceName">Optional mutex name override, used by tests to isolate from a running instance.</param>
    public static SingleInstanceGuard Acquire(string? instanceName = null)
    {
        string name;
        if (instanceName is null)
        {
            string sid = WindowsNative.GetCurrentUserSidString() ?? "default";
            uint session = WindowsNative.GetCurrentSessionId();
            name = $"Local\\WinTask.SingleInstance.{session}.{sid}";
        }
        else
        {
            name = instanceName;
        }

        var mutex = new Mutex(false, name);
        bool owned;
        try
        {
            owned = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        if (!owned)
        {
            mutex.Dispose();
            return new SingleInstanceGuard(null, isPrimary: false);
        }

        return new SingleInstanceGuard(mutex, isPrimary: true);
    }

    /// <summary>Wakes the existing main window; returns false when no matching visible window exists yet.</summary>
    public static bool ActivateExistingWindow(string title = "WinTask")
    {
        nint window = NativeMethods.FindWindowW(null, title);
        if (window == 0)
        {
            return false;
        }

        if (NativeMethods.IsIconic(window) != 0)
        {
            NativeMethods.ShowWindow(window, 9);
            NativeMethods.SetForegroundWindow(window);
        }
        else if (NativeMethods.GetForegroundWindow() == window)
        {
            NativeMethods.ShowWindow(window, 6);
        }
        else
        {
            NativeMethods.ShowWindow(window, 5);
            NativeMethods.SetForegroundWindow(window);
        }

        return true;
    }

    public void Dispose()
    {
        Mutex? mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex is null)
        {
            return;
        }

        if (IsPrimary)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned by this thread; dispose is still safe.
            }
        }

        mutex.Dispose();
    }
}
