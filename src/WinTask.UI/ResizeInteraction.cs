using System;

namespace WinTask.UI;

/// <summary>
/// Tracks the single active pointer-resize gesture (panel splitters, column widths, header
/// reorder, drawer edges) so Escape can cancel it before page-level shortcuts close a sheet or
/// menu. Every resize surface registers on drag start and clears on commit/cancel.
/// </summary>
internal static class ResizeInteraction
{
    private static object? s_token;
    private static Action? s_cancel;

    public static object Begin(Action cancel)
    {
        ArgumentNullException.ThrowIfNull(cancel);
        var token = new object();
        s_token = token;
        s_cancel = cancel;
        return token;
    }

    public static void End(object token)
    {
        if (!ReferenceEquals(s_token, token))
        {
            return;
        }

        s_token = null;
        s_cancel = null;
    }

    public static bool TryCancelActive()
    {
        Action? cancel = s_cancel;
        if (cancel is null)
        {
            return false;
        }

        s_token = null;
        s_cancel = null;
        cancel();
        return true;
    }
}
