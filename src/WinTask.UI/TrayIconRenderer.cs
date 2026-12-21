using System;
using AwAUI;
using AwAUI.Graphics;

namespace WinTask.UI;

/// <summary>
/// Renders the live CPU tray icon (ring gauge + integer percentage) into a 32-bit RGBA bitmap.
/// Uses straight alpha RGBA; the Win32 tray adapter converts it to an HICON.
/// </summary>
public static class TrayIconRenderer
{
    private static readonly int[][] s_digits =
    [
        [0b111, 0b101, 0b101, 0b101, 0b111],
        [0b010, 0b110, 0b010, 0b010, 0b111],
        [0b111, 0b001, 0b111, 0b100, 0b111],
        [0b111, 0b001, 0b111, 0b001, 0b111],
        [0b101, 0b101, 0b111, 0b001, 0b001],
        [0b111, 0b100, 0b111, 0b001, 0b111],
        [0b111, 0b100, 0b111, 0b101, 0b111],
        [0b111, 0b001, 0b010, 0b010, 0b010],
        [0b111, 0b101, 0b111, 0b101, 0b111],
        [0b111, 0b101, 0b111, 0b001, 0b111],
    ];

    public static Bitmap Render(int size, double? cpuPercent, bool dark)
    {
        byte[] pixels = RenderPixels(size, cpuPercent, dark);
        return Bitmap.FromRgbaUnpremultiplied(pixels, new PixelSize(size, size), PixelFormat.Rgba8888);
    }

    public static byte[] RenderPixels(int size, double? cpuPercent, bool dark)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 16);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, 64);

        var pixels = new byte[size * size * 4];
        double cpu = Math.Clamp(cpuPercent ?? 0d, 0d, 100d);
        bool hasValue = cpuPercent is not null;
        double progress = hasValue ? cpu / 100d : 0d;

        double center = size / 2d;
        double outer = size * 0.47;
        double thickness = Math.Max(2.0, size * 0.08);
        double inner = outer - thickness;

        byte progressR = 113, progressG = 113, progressB = 122;
        if (hasValue)
        {
            if (cpu < 50d)
            {
                progressR = 34;
                progressG = 197;
                progressB = 94;
            }
            else if (cpu < 80d)
            {
                progressR = 245;
                progressG = 158;
                progressB = 11;
            }
            else
            {
                progressR = 239;
                progressG = 68;
                progressB = 68;
            }
        }

        double trackAlpha = dark ? 0.34 : 0.26;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - center;
                double dy = y + 0.5 - center;
                double distance = Math.Sqrt(dx * dx + dy * dy);
                double coverage = Math.Clamp(Math.Min(outer - distance, distance - inner) + 0.5, 0d, 1d);
                if (coverage <= 0d)
                {
                    continue;
                }

                double angle = Math.Atan2(dx, -dy);
                if (angle < 0d)
                {
                    angle += Math.PI * 2d;
                }

                bool filled = hasValue && progress > 0d && angle / (Math.PI * 2d) <= progress;
                int offset = (y * size + x) * 4;
                if (filled)
                {
                    pixels[offset] = progressR;
                    pixels[offset + 1] = progressG;
                    pixels[offset + 2] = progressB;
                    pixels[offset + 3] = (byte)Math.Round(coverage * 255d);
                }
                else if (dark)
                {
                    pixels[offset] = 244;
                    pixels[offset + 1] = 244;
                    pixels[offset + 2] = 245;
                    pixels[offset + 3] = (byte)Math.Round(coverage * trackAlpha * 255d);
                }
                else
                {
                    pixels[offset] = 24;
                    pixels[offset + 1] = 24;
                    pixels[offset + 2] = 27;
                    pixels[offset + 3] = (byte)Math.Round(coverage * trackAlpha * 255d);
                }
            }
        }

        if (hasValue)
        {
            DrawNumber(pixels, size, (int)Math.Round(cpu, MidpointRounding.AwayFromZero), inner, dark);
        }

        return pixels;
    }

    private static void DrawNumber(byte[] pixels, int size, int value, double innerRadius, bool dark)
    {
        string text = Math.Clamp(value, 0, 100).ToString(System.Globalization.CultureInfo.InvariantCulture);
        int count = text.Length;
        int scale = 2;
        while (scale > 1)
        {
            int width = count * 3 * scale + (count - 1) * scale;
            if (width <= innerRadius * 2d * 0.92)
            {
                break;
            }

            scale--;
        }

        int cell = 3 * scale;
        int gap = scale;
        int totalWidth = count * cell + (count - 1) * gap;
        int totalHeight = 5 * scale;
        int startX = (size - totalWidth) / 2;
        int startY = (size - totalHeight) / 2;
        byte textR = dark ? (byte)244 : (byte)24;
        byte textG = dark ? (byte)244 : (byte)24;
        byte textB = dark ? (byte)245 : (byte)27;

        for (int i = 0; i < count; i++)
        {
            int[] glyph = s_digits[text[i] - '0'];
            int originX = startX + i * (cell + gap);
            for (int row = 0; row < 5; row++)
            {
                int bits = glyph[row];
                for (int col = 0; col < 3; col++)
                {
                    if (((bits >> (2 - col)) & 1) == 0)
                    {
                        continue;
                    }

                    for (int sy = 0; sy < scale; sy++)
                    {
                        int py = startY + row * scale + sy;
                        if (py < 0 || py >= size)
                        {
                            continue;
                        }

                        for (int sx = 0; sx < scale; sx++)
                        {
                            int px = originX + col * scale + sx;
                            if (px < 0 || px >= size)
                            {
                                continue;
                            }

                            int offset = (py * size + px) * 4;
                            pixels[offset] = textR;
                            pixels[offset + 1] = textG;
                            pixels[offset + 2] = textB;
                            pixels[offset + 3] = 255;
                        }
                    }
                }
            }
        }
    }
}
