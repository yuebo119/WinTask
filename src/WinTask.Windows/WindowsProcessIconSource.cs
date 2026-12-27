using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Resolves application icons by process image path. Icons are extracted directly from PE resources
/// at 48 px via PrivateExtractIconsW (falling back to ExtractIconExW) without loading the shell
/// extension stack, decoded to straight RGBA and cached by path. All work stays off the UI/sampling hot paths.
/// </summary>
public sealed class WindowsProcessIconSource : IProcessIconSource
{
    private const long NegativeCacheTtlMs = 10_000;
    private static readonly Lock s_shellIconGate = new();
    private readonly ProcessImagePathResolver _paths;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, CachedIcon> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _order = new();
    private readonly int _maxEntries;

    public WindowsProcessIconSource(int maxEntries = 160)
        : this(new ProcessImagePathResolver(), maxEntries)
    {
    }

    internal WindowsProcessIconSource(ProcessImagePathResolver paths, int maxEntries = 160)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _paths = paths;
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
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return ValueTask.FromResult(Result<ProcessIconData?>.Success(ResolveCore(key, processName, knownPath)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ValueTask.FromResult(Result<ProcessIconData?>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "icon"));
        }
    }

    private ProcessIconData? ResolveCore(ProcessKey key, string? processName, string? knownPath)
    {
        string? path = _paths.Resolve(key, processName, knownPath);
        if (string.IsNullOrWhiteSpace(path))
        {
            path = _paths.ResolveVirtualIconPath(processName);
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }
        }

        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            if (TryGetCached(path, out ProcessIconData? cachedLogo))
            {
                return cachedLogo;
            }

            ProcessIconData? logo = PngIconDecoder.DecodeFile(path);
            if (logo is not null)
            {
                StoreIcon(path, logo);
                return logo;
            }

            // A broken/unreadable package logo falls back to the executable/shell icon.
            string? executable = _paths.Resolve(key, processName, null);
            if (string.IsNullOrWhiteSpace(executable))
            {
                executable = _paths.ResolveVirtualIconPath(processName);
            }

            if (string.IsNullOrWhiteSpace(executable) || string.Equals(executable, path, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            path = executable;
        }

        if (TryGetCached(path, out ProcessIconData? cached))
        {
            return cached;
        }

        ProcessIconData? icon = ExtractIcon(path);
        StoreIcon(path, icon);
        return icon;
    }

    private bool TryGetCached(string path, out ProcessIconData? icon)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(path, out CachedIcon entry)
                && (entry.Icon is not null || Environment.TickCount64 < entry.ExpiresAtMs))
            {
                icon = entry.Icon;
                return true;
            }
        }

        icon = null;
        return false;
    }

    private void StoreIcon(string path, ProcessIconData? icon)
    {
        lock (_gate)
        {
            if (!_cache.ContainsKey(path))
            {
                if (_cache.Count >= _maxEntries && _order.TryDequeue(out string? oldest))
                {
                    _cache.Remove(oldest);
                }

                _order.Enqueue(path);
            }

            _cache[path] = new CachedIcon(icon, icon is null ? Environment.TickCount64 + NegativeCacheTtlMs : 0);
        }
    }

    private readonly record struct CachedIcon(ProcessIconData? Icon, long ExpiresAtMs);

    private static unsafe ProcessIconData? ExtractIcon(string path)
    {
        nint hIcon = 0;
        try
        {
            nint extracted = 0;
            uint iconId = 0;
            uint count = NativeMethods.PrivateExtractIconsW(path, 0, 48, 48, &extracted, &iconId, 1, 0);
            if (count > 0 && extracted != 0)
            {
                hIcon = extracted;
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

            if (hIcon == 0)
            {
                // Some system binaries and service hosts have no embedded icon; fall back to the
                // shell's file-type icon so lists show a real icon instead of a generated letter.
                // SHGetFileInfo's first image-list initialization is not safe to race across threads.
                lock (s_shellIconGate)
                {
                    var info = default(ShFileInfo);
                    if (NativeMethods.SHGetFileInfoW(path, 0, ref info, (uint)sizeof(ShFileInfo), 0x100) != 0 && info.Icon != 0)
                    {
                        hIcon = info.Icon;
                    }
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
