using System;

namespace WinTask.UI;

/// <summary>Shared timing for row hover cards: short show delay, subtle fade in/out and cancelable ticks.</summary>
internal static class HoverCardTiming
{
    public const int ShowDelayMs = 180;
    public const int FadeInMs = 120;
    public const int FadeOutMs = 100;
    public const int TickMs = 16;

    public static float FadeInAlpha(double elapsedMs)
    {
        double t = Math.Clamp(elapsedMs / FadeInMs, 0d, 1d);
        double eased = 1d - Math.Pow(1d - t, 3d);
        return (float)eased;
    }

    public static float FadeOutAlpha(double elapsedMs)
    {
        double t = Math.Clamp(elapsedMs / FadeOutMs, 0d, 1d);
        double eased = t * t;
        return (float)(1d - eased);
    }
}
