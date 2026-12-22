using System;
using AwAUI;
using AwAUI.Graphics;

namespace WinTask.UI;

/// <summary>
/// Renders the live W-Pulse tray icon (same artwork as the application icon). The activity dot
/// reflects CPU load; the blue tile keeps the mark legible and aligned on light and dark taskbars.
/// Uses straight alpha RGBA; the Win32 tray adapter converts it to an HICON.
/// </summary>
public static class TrayIconRenderer
{
    private const int SampleGrid = 4;
    private const int SampleCount = SampleGrid * SampleGrid;
    private const double HalfIcon = 512d;
    private const double HalfBody = 448d;
    private const double CornerRadius = 224d;
    private const double WaveHalfWidth = 46d;

    private static readonly (double X, double Y)[] s_wave =
    [
        (236d, 362d),
        (392d, 672d),
        (512d, 452d),
        (632d, 672d),
        (788d, 362d),
    ];

    public static Bitmap Render(int size, double? cpuPercent, bool dark, int warningThresholdPercent = 50, int criticalThresholdPercent = 80)
    {
        byte[] pixels = RenderPixels(size, cpuPercent, dark, warningThresholdPercent, criticalThresholdPercent);
        return Bitmap.FromRgbaUnpremultiplied(pixels, new PixelSize(size, size), PixelFormat.Rgba8888);
    }

    public static byte[] RenderPixels(int size, double? cpuPercent, bool dark, int warningThresholdPercent = 50, int criticalThresholdPercent = 80)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, 64);
        _ = dark; // The self-contained blue tile works on both light and dark taskbars.

        var pixels = new byte[size * size * 4];
        double cpu = Math.Clamp(cpuPercent ?? 0d, 0d, 100d);
        (byte R, byte G, byte B) dot = DotColor(cpuPercent is null ? double.NaN : cpu, warningThresholdPercent, criticalThresholdPercent);
        double scale = 1024d / size;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double sumR = 0d;
                double sumG = 0d;
                double sumB = 0d;
                int covered = 0;

                for (int sy = 0; sy < SampleGrid; sy++)
                {
                    double my = (y + ((sy + 0.5) / SampleGrid)) * scale;
                    for (int sx = 0; sx < SampleGrid; sx++)
                    {
                        double mx = (x + ((sx + 0.5) / SampleGrid)) * scale;
                        if (!InsideRoundedSquare(mx, my))
                        {
                            continue;
                        }

                        (byte R, byte G, byte B) sample = BackgroundColor(my);
                        if (NearWave(mx, my))
                        {
                            sample = (255, 255, 255);
                        }
                        else if (InsideActivityDot(mx, my))
                        {
                            sample = dot;
                        }

                        sumR += sample.R;
                        sumG += sample.G;
                        sumB += sample.B;
                        covered++;
                    }
                }

                if (covered == 0)
                {
                    continue;
                }

                int offset = (y * size + x) * 4;
                pixels[offset] = (byte)Math.Round(sumR / covered);
                pixels[offset + 1] = (byte)Math.Round(sumG / covered);
                pixels[offset + 2] = (byte)Math.Round(sumB / covered);
                pixels[offset + 3] = (byte)Math.Round(covered * 255d / SampleCount);
            }
        }

        return pixels;
    }

    private static (byte R, byte G, byte B) DotColor(double cpu, int warningThresholdPercent, int criticalThresholdPercent)
    {
        if (double.IsNaN(cpu) || cpu < warningThresholdPercent)
        {
            return (52, 211, 153); // #34D399
        }

        if (cpu < criticalThresholdPercent)
        {
            return (245, 158, 11); // #F59E0B
        }

        return (239, 68, 68); // #EF4444
    }

    private static (byte R, byte G, byte B) BackgroundColor(double y)
    {
        double t = Math.Clamp((y - 64d) / 896d, 0d, 1d);
        return (
            (byte)Math.Round(59d + (37d - 59d) * t),
            (byte)Math.Round(142d + (99d - 142d) * t),
            (byte)Math.Round(245d + (235d - 245d) * t));
    }

    private static bool InsideRoundedSquare(double x, double y)
    {
        double ax = Math.Abs(x - HalfIcon);
        double ay = Math.Abs(y - HalfIcon);
        if (ax > HalfBody || ay > HalfBody)
        {
            return false;
        }

        double dx = Math.Max(ax - (HalfBody - CornerRadius), 0d);
        double dy = Math.Max(ay - (HalfBody - CornerRadius), 0d);
        return (dx * dx) + (dy * dy) <= CornerRadius * CornerRadius;
    }

    private static bool InsideActivityDot(double x, double y)
    {
        double dx = x - 792d;
        double dy = y - 258d;
        return (dx * dx) + (dy * dy) <= 42d * 42d;
    }

    private static bool NearWave(double x, double y)
    {
        const double limit = WaveHalfWidth * WaveHalfWidth;
        for (int i = 1; i < s_wave.Length; i++)
        {
            (double ax, double ay) = s_wave[i - 1];
            (double bx, double by) = s_wave[i];
            double vx = bx - ax;
            double vy = by - ay;
            double wx = x - ax;
            double wy = y - ay;
            double lengthSquared = (vx * vx) + (vy * vy);
            double t = Math.Clamp(((wx * vx) + (wy * vy)) / lengthSquared, 0d, 1d);
            double cx = ax + (vx * t);
            double cy = ay + (vy * t);
            double dx = x - cx;
            double dy = y - cy;
            if ((dx * dx) + (dy * dy) <= limit)
            {
                return true;
            }
        }

        return false;
    }
}
