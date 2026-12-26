using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class WindowVisibilityFilterTests
{
    private const uint WsPopup = 0x80000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsOverlappedWindow = 0x00CF0000;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExAppWindow = 0x00040000;

    [Test]
    [NotInParallel]
    public async Task IsVisibleAppWindow_filters_tool_owned_and_zero_size_windows_but_keeps_minimized()
    {
        bool visibleNormal = false;
        bool hiddenNormal = false;
        bool toolWindow = false;
        bool toolWithAppWindow = false;
        bool ownedWindow = false;
        bool ownedRawVisible = false;
        bool zeroSizeWindow = false;
        bool zeroSizeRawVisible = false;
        bool minimizedWindow = false;
        bool minimizedRawIconic = false;
        Exception? failure = null;
        var done = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var handles = new List<nint>();
            try
            {
                nint owner = Create(0, WsOverlappedWindow | WsVisible, 200, 120, 0);
                handles.Add(owner);
                visibleNormal = WindowsNative.IsVisibleAppWindow(owner);

                nint hidden = Create(0, WsOverlappedWindow, 200, 120, 0);
                handles.Add(hidden);
                hiddenNormal = WindowsNative.IsVisibleAppWindow(hidden);

                nint tool = Create(WsExToolWindow, WsPopup | WsVisible, 200, 120, 0);
                handles.Add(tool);
                toolWindow = WindowsNative.IsVisibleAppWindow(tool);

                nint toolApp = Create(WsExToolWindow | WsExAppWindow, WsPopup | WsVisible, 200, 120, 0);
                handles.Add(toolApp);
                toolWithAppWindow = WindowsNative.IsVisibleAppWindow(toolApp);

                nint owned = Create(0, WsPopup | WsVisible, 200, 120, owner);
                handles.Add(owned);
                ownedRawVisible = NativeMethods.IsWindowVisible(owned) != 0;
                ownedWindow = WindowsNative.IsVisibleAppWindow(owned);

                nint zero = Create(0, WsPopup | WsVisible, 0, 0, 0);
                handles.Add(zero);
                zeroSizeRawVisible = NativeMethods.IsWindowVisible(zero) != 0;
                zeroSizeWindow = WindowsNative.IsVisibleAppWindow(zero);

                nint minimized = Create(0, WsOverlappedWindow | WsVisible, 200, 120, 0);
                handles.Add(minimized);
                TrayNative.ShowWindow(minimized, 6);
                minimizedRawIconic = NativeMethods.IsIconic(minimized) != 0;
                minimizedWindow = WindowsNative.IsVisibleAppWindow(minimized);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                for (int i = 0; i < handles.Count; i++)
                {
                    TrayNative.DestroyWindow(handles[i]);
                }

                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await Assert.That(done.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await Assert.That(failure).IsNull();

        await Assert.That(visibleNormal).IsTrue();
        await Assert.That(hiddenNormal).IsFalse();
        await Assert.That(toolWindow).IsFalse();
        await Assert.That(toolWithAppWindow).IsTrue();
        await Assert.That(ownedRawVisible).IsTrue().Because("precondition: the owned popup is raw-visible");
        await Assert.That(ownedWindow).IsFalse();
        await Assert.That(zeroSizeRawVisible).IsTrue().Because("precondition: the zero-size popup is raw-visible");
        await Assert.That(zeroSizeWindow).IsFalse();
        await Assert.That(minimizedRawIconic).IsTrue().Because("precondition: the window is minimized");
        await Assert.That(minimizedWindow).IsTrue();
    }

    private static nint Create(uint exStyle, uint style, int width, int height, nint owner)
    {
        nint hwnd = TrayNative.CreateWindowExW(
            exStyle,
            "STATIC",
            "WinTaskVisibilityFilterTest",
            style,
            0,
            0,
            width,
            height,
            owner,
            0,
            0,
            0);
        if (hwnd == 0)
        {
            throw new InvalidOperationException("test window creation failed");
        }

        return hwnd;
    }
}
