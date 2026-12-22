using System;

namespace WinTask.Engine;

/// <summary>Pure pointer logic that separates a title-bar drag start from a deliberate double-click.</summary>
public static class TitleBarClickLogic
{
    public const double DragThreshold = 4;

    public static bool IsDragStart(double dx, double dy, double threshold = DragThreshold)
    {
        double limit = Math.Max(0.5, threshold);
        return dx * dx + dy * dy >= limit * limit;
    }

    public static bool IsDoubleClick(
        long lastClickTimeMs,
        double lastX,
        double lastY,
        long nowMs,
        double x,
        double y,
        double doubleClickMs,
        double doubleClickDistance)
    {
        if (lastClickTimeMs <= 0 || nowMs < lastClickTimeMs || nowMs - lastClickTimeMs > doubleClickMs)
        {
            return false;
        }

        double limit = Math.Max(0.5, doubleClickDistance);
        double dx = x - lastX;
        double dy = y - lastY;
        return dx * dx + dy * dy <= limit * limit;
    }
}
