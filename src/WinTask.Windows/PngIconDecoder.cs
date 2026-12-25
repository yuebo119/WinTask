using System;
using System.IO;
using System.IO.Compression;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>
/// Minimal bounded PNG decoder for package logo assets (8-bit grayscale/RGB/palette/RGBA,
/// non-interlaced, up to 256x256). Unsupported or malformed files return null so callers fall
/// back to the existing executable/shell icon path.
/// </summary>
internal static class PngIconDecoder
{
    private const int MaxDimension = 256;
    private const int MaxCompressedBytes = 4 * 1024 * 1024;
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    internal static ProcessIconData? DecodeFile(string path, long maxBytes = 2 * 1024 * 1024)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= 8 || info.Length > maxBytes)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(path);
            return Decode(bytes, path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    internal static ProcessIconData? Decode(byte[] png, string? imagePath)
    {
        if (png.Length < Signature.Length + 12)
        {
            return null;
        }

        for (int i = 0; i < Signature.Length; i++)
        {
            if (png[i] != Signature[i])
            {
                return null;
            }
        }

        int offset = Signature.Length;
        int width = 0;
        int height = 0;
        int colorType = -1;
        byte[]? palette = null;
        byte[]? paletteAlpha = null;
        using var idat = new MemoryStream();
        bool sawHeader = false;
        bool sawEnd = false;
        int compressedBytes = 0;

        while (offset + 12 <= png.Length)
        {
            uint length = ReadUInt32(png, offset);
            offset += 4;
            if (length > int.MaxValue || length > (uint)(png.Length - offset - 8))
            {
                return null;
            }

            string type = System.Text.Encoding.ASCII.GetString(png, offset, 4);
            offset += 4;
            int dataStart = offset;
            offset += (int)length;
            offset += 4; // CRC (shape/security bound is enforced by length checks above)
            if (type == "IHDR")
            {
                if (length != 13 || sawHeader)
                {
                    return null;
                }

                width = (int)ReadUInt32(png, dataStart);
                height = (int)ReadUInt32(png, dataStart + 4);
                int bitDepth = png[dataStart + 8];
                colorType = png[dataStart + 9];
                int compression = png[dataStart + 10];
                int filter = png[dataStart + 11];
                int interlace = png[dataStart + 12];
                if (width <= 0 || height <= 0 || width > MaxDimension || height > MaxDimension
                    || bitDepth != 8 || compression != 0 || filter != 0 || interlace != 0)
                {
                    return null;
                }

                if (colorType is not (0 or 2 or 3 or 4 or 6))
                {
                    return null;
                }

                sawHeader = true;
            }
            else if (type == "PLTE")
            {
                if (length <= 0 || length > 768 || length % 3 != 0)
                {
                    return null;
                }

                palette = new byte[length];
                Array.Copy(png, dataStart, palette, 0, (int)length);
            }
            else if (type == "tRNS")
            {
                if (length > 256)
                {
                    return null;
                }

                paletteAlpha = new byte[length];
                Array.Copy(png, dataStart, paletteAlpha, 0, (int)length);
            }
            else if (type == "IDAT")
            {
                if (!sawHeader || compressedBytes + (int)length > MaxCompressedBytes)
                {
                    return null;
                }

                idat.Write(png, dataStart, (int)length);
                compressedBytes += (int)length;
            }
            else if (type == "IEND")
            {
                sawEnd = true;
                break;
            }
        }

        if (!sawHeader || !sawEnd || idat.Length == 0)
        {
            return null;
        }

        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            3 => 1,
            4 => 2,
            _ => 4,
        };
        int stride = width * channels;
        int expected = (stride + 1) * height;
        byte[] raw = new byte[expected];
        idat.Position = 0;
        try
        {
            using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: false);
            int total = 0;
            while (total < expected)
            {
                int read = zlib.Read(raw, total, expected - total);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            if (total != expected)
            {
                return null;
            }

            if (zlib.ReadByte() != -1)
            {
                return null;
            }
        }
        catch (InvalidDataException)
        {
            return null;
        }

        if (!Unfilter(raw, width, height, channels))
        {
            return null;
        }

        byte[] rgba = new byte[width * height * 4];
        int paletteEntries = palette is null ? 0 : palette.Length / 3;
        for (int y = 0; y < height; y++)
        {
            int row = y * (stride + 1) + 1;
            int target = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int source = row + x * channels;
                int dest = target + x * 4;
                switch (colorType)
                {
                    case 0:
                        rgba[dest] = raw[source];
                        rgba[dest + 1] = raw[source];
                        rgba[dest + 2] = raw[source];
                        rgba[dest + 3] = 255;
                        break;
                    case 2:
                        rgba[dest] = raw[source];
                        rgba[dest + 1] = raw[source + 1];
                        rgba[dest + 2] = raw[source + 2];
                        rgba[dest + 3] = 255;
                        break;
                    case 3:
                        {
                            int index = raw[source];
                            if (index >= paletteEntries || palette is null)
                            {
                                return null;
                            }

                            rgba[dest] = palette[index * 3];
                            rgba[dest + 1] = palette[(index * 3) + 1];
                            rgba[dest + 2] = palette[(index * 3) + 2];
                            rgba[dest + 3] = paletteAlpha is not null && index < paletteAlpha.Length ? paletteAlpha[index] : (byte)255;
                            break;
                        }
                    case 4:
                        rgba[dest] = raw[source];
                        rgba[dest + 1] = raw[source];
                        rgba[dest + 2] = raw[source];
                        rgba[dest + 3] = raw[source + 1];
                        break;
                    default:
                        rgba[dest] = raw[source];
                        rgba[dest + 1] = raw[source + 1];
                        rgba[dest + 2] = raw[source + 2];
                        rgba[dest + 3] = raw[source + 3];
                        break;
                }
            }
        }

        return new ProcessIconData(rgba, width, height, imagePath);
    }

    private static bool Unfilter(byte[] raw, int width, int height, int bpp)
    {
        int stride = width * bpp;
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (stride + 1);
            int filter = raw[rowStart];
            int row = rowStart + 1;
            int previous = rowStart - (stride + 1);
            if (filter is < 0 or > 4)
            {
                return false;
            }

            for (int i = 0; i < stride; i++)
            {
                int left = i >= bpp ? raw[row + i - bpp] : 0;
                int up = y > 0 ? raw[previous + i] : 0;
                int upLeft = y > 0 && i >= bpp ? raw[previous + i - bpp] : 0;
                int predictor = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) >> 1,
                    4 => Paeth(left, up, upLeft),
                    _ => 0,
                };
                raw[row + i] = (byte)(raw[row + i] + predictor);
            }
        }

        return true;
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc)
        {
            return a;
        }

        return pb <= pc ? b : c;
    }

    private static uint ReadUInt32(byte[] bytes, int offset) =>
        ((uint)bytes[offset] << 24)
        | ((uint)bytes[offset + 1] << 16)
        | ((uint)bytes[offset + 2] << 8)
        | bytes[offset + 3];
}
