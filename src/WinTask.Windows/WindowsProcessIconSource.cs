using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Resolves executable shell icons by process image path. Icons are extracted at 48 px via the shell
/// system image list (falling back to 32 px SHGetFileInfo/ExtractIconEx) and cached by path so repeated
/// processes and scrolling reuse one decoded bitmap. All work stays off the sampling and UI hot paths.
/// </summary>
public sealed class WindowsProcessIconSource : IProcessIconSource
{
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiSysIconIndex = 0x4000;
    private const int ShilExtraLarge = 2;
    private const uint IldTransparent = 0x1;
    private static readonly Guid IidImageList = new("46EB5926-582E-4017-9FDF-E8998DAA0950");

    private readonly Lock _gate = new();
    private readonly Dictionary<string, ProcessIconData?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _order = new();
    private readonly int _maxEntries;

    public WindowsProcessIconSource(int maxEntries = 192)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _maxEntries = maxEntries;
    }

    public int CachedCount
    {
        get
        {
            lock (_gate)
            {
                return _cache.Count;
            }
        }
    }

    public ValueTask<Result<ProcessIconData?>> ResolveAsync(
        ProcessKey key,
        string processName,
        string? knownPath = null,
        CancellationToken cancellationToken = default)
    {
        _ = processName;
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(Result<ProcessIconData?>.Success(ResolveCore(key, knownPath)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<ProcessIconData?>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "icon"));
        }
    }

    private ProcessIconData? ResolveCore(ProcessKey key, string? knownPath)
    {
        string? path = string.IsNullOrWhiteSpace(knownPath) || !File.Exists(knownPath) ? ResolvePath(key) : knownPath;
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        lock (_gate)
        {
            if (_cache.TryGetValue(path, out ProcessIconData? cached))
            {
                return cached;
            }
        }

        ProcessIconData? icon = ExtractIcon(path);
        lock (_gate)
        {
            if (!_cache.ContainsKey(path))
            {
                if (_cache.Count >= _maxEntries && _order.Count > 0)
                {
                    _cache.Remove(_order.Dequeue());
                }

                _order.Enqueue(path);
            }

            _cache[path] = icon;
        }

        return icon;
    }

    private static string? ResolvePath(ProcessKey key)
    {
        if (key.Pid is 0 or 4)
        {
            return null;
        }

        nint handle = NativeMethods.OpenProcess(WindowsNative.ProcessQueryLimitedInformation, 0, key.Pid);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            long creation = WindowsNative.QueryCreationTime(handle);
            if (key.CreationTime100ns != 0 && creation != 0 && creation != key.CreationTime100ns)
            {
                return null;
            }

            return WindowsNative.GetImagePathFromHandle(handle);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    private static unsafe ProcessIconData? ExtractIcon(string path)
    {
        nint hIcon = 0;
        try
        {
            var indexInfo = default(ShFileInfo);
            nint result = NativeMethods.SHGetFileInfoW(
                path,
                0,
                ref indexInfo,
                (uint)sizeof(ShFileInfo),
                ShgfiSysIconIndex);
            if (result != 0)
            {
                Guid iid = IidImageList;
                if (NativeMethods.SHGetImageList(ShilExtraLarge, &iid, out nint imageList) >= 0 && imageList != 0)
                {
                    hIcon = NativeMethods.ImageList_GetIcon(imageList, indexInfo.IconIndex, IldTransparent);
                }
            }

            if (hIcon == 0)
            {
                var iconInfo = default(ShFileInfo);
                result = NativeMethods.SHGetFileInfoW(
                    path,
                    0,
                    ref iconInfo,
                    (uint)sizeof(ShFileInfo),
                    ShgfiIcon);
                if (result != 0 && iconInfo.HIcon != 0)
                {
                    hIcon = iconInfo.HIcon;
                }
            }

            if (hIcon == 0)
            {
                NativeMethods.ExtractIconExW(path, 0, out nint large, out nint small, 1);
                if (large != 0)
                {
                    hIcon = large;
                    if (small != 0)
                    {
                        NativeMethods.DestroyIcon(small);
                    }
                }
                else if (small != 0)
                {
                    hIcon = small;
                }
            }

            return hIcon == 0 ? null : DecodeIcon(hIcon, path);
        }
        finally
        {
            if (hIcon != 0)
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }
    }

    private static unsafe ProcessIconData? DecodeIcon(nint hIcon, string path)
    {
        if (NativeMethods.GetIconInfo(hIcon, out IconInfo iconInfo) == 0)
        {
            return null;
        }

        try
        {
            if (iconInfo.ColorBitmap == 0)
            {
                return null;
            }

            var bitmap = default(Bitmap);
            if (NativeMethods.GetObject(iconInfo.ColorBitmap, sizeof(Bitmap), &bitmap) == 0)
            {
                return null;
            }

            int width = bitmap.Width;
            int height = Math.Abs(bitmap.Height);
            if (width <= 0 || height <= 0 || width > 256 || height > 256)
            {
                return null;
            }

            nint screenDc = NativeMethods.GetDC(0);
            nint memoryDc = NativeMethods.CreateCompatibleDC(screenDc);
            try
            {
                int stride = width * 4;
                byte[] bgra = new byte[stride * height];
                var info = new BitmapInfo
                {
                    Header = new BitmapInfoHeader
                    {
                        Size = (uint)sizeof(BitmapInfoHeader),
                        Width = width,
                        Height = -height,
                        Planes = 1,
                        BitCount = 32,
                        Compression = 0,
                        SizeImage = (uint)(stride * height),
                    },
                };
                fixed (byte* pixels = bgra)
                {
                    if (NativeMethods.GetDIBits(memoryDc, iconInfo.ColorBitmap, 0, (uint)height, pixels, ref info, 0) == 0)
                    {
                        return null;
                    }
                }

                bool hasAlpha = false;
                for (int i = 3; i < bgra.Length; i += 4)
                {
                    if (bgra[i] != 0)
                    {
                        hasAlpha = true;
                        break;
                    }
                }

                byte[] maskBits = Array.Empty<byte>();
                int maskStride = 0;
                if (!hasAlpha && iconInfo.MaskBitmap != 0)
                {
                    var maskInfo = default(Bitmap);
                    if (NativeMethods.GetObject(iconInfo.MaskBitmap, sizeof(Bitmap), &maskInfo) != 0)
                    {
                        int maskWidth = maskInfo.Width;
                        int maskHeight = Math.Abs(maskInfo.Height);
                        maskStride = ((maskWidth + 31) / 32) * 4;
                        if (maskWidth == width && maskHeight == height)
                        {
                            maskBits = new byte[maskStride * maskHeight];
                            var mono = new BitmapInfo1Bpp
                            {
                                Header = new BitmapInfoHeader
                                {
                                    Size = (uint)sizeof(BitmapInfoHeader),
                                    Width = maskWidth,
                                    Height = -maskHeight,
                                    Planes = 1,
                                    BitCount = 1,
                                    Compression = 0,
                                    SizeImage = (uint)maskBits.Length,
                                },
                            };
                            fixed (byte* maskPtr = maskBits)
                            {
                                if (NativeMethods.GetDIBitsMono(memoryDc, iconInfo.MaskBitmap, 0, (uint)maskHeight, maskPtr, ref mono, 0) == 0)
                                {
                                    maskBits = Array.Empty<byte>();
                                }
                            }
                        }
                    }
                }

                bool premultiplied = hasAlpha && HasPremultipliedAlpha(bgra);
                byte[] rgba = new byte[width * height * 4];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int source = (y * width + x) * 4;
                        int target = source;
                        byte blue = bgra[source];
                        byte green = bgra[source + 1];
                        byte red = bgra[source + 2];
                        byte alpha = bgra[source + 3];
                        if (!hasAlpha)
                        {
                            if (maskBits.Length > 0)
                            {
                                int bit = (maskBits[(y * maskStride) + (x >> 3)] >> (7 - (x & 7))) & 1;
                                alpha = bit == 0 ? (byte)255 : (byte)0;
                            }
                            else
                            {
                                alpha = 255;
                            }
                        }
                        else if (premultiplied && alpha is > 0 and < 255)
                        {
                            red = (byte)Math.Min(255, (red * 255 + alpha / 2) / alpha);
                            green = (byte)Math.Min(255, (green * 255 + alpha / 2) / alpha);
                            blue = (byte)Math.Min(255, (blue * 255 + alpha / 2) / alpha);
                        }

                        rgba[target] = red;
                        rgba[target + 1] = green;
                        rgba[target + 2] = blue;
                        rgba[target + 3] = alpha;
                    }
                }

                return new ProcessIconData(rgba, width, height, path);
            }
            finally
            {
                if (memoryDc != 0)
                {
                    NativeMethods.DeleteDC(memoryDc);
                }

                if (screenDc != 0)
                {
                    NativeMethods.ReleaseDC(0, screenDc);
                }
            }
        }
        finally
        {
            if (iconInfo.ColorBitmap != 0)
            {
                NativeMethods.DeleteObject(iconInfo.ColorBitmap);
            }

            if (iconInfo.MaskBitmap != 0)
            {
                NativeMethods.DeleteObject(iconInfo.MaskBitmap);
            }
        }
    }

    private static bool HasPremultipliedAlpha(byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            byte alpha = bgra[i + 3];
            if (alpha is > 0 and < 255)
            {
                if (bgra[i] > alpha || bgra[i + 1] > alpha || bgra[i + 2] > alpha)
                {
                    return false;
                }
            }
        }

        return true;
    }
}
