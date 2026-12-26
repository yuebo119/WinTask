using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Bounded, asynchronous process icon cache. Visible rows request icons while building; misses are
/// resolved on one background worker (never on the UI or sampling thread) and a single
/// <see cref="IconsUpdated"/> notification triggers the next frame after a batch completes.
/// Icons are shared by executable path so scrolling and multiple instances of an app reuse one bitmap.
/// </summary>
public sealed class ProcessIconCache
{
    private readonly IProcessIconSource? _source;
    private readonly Lock _gate = new();
    private readonly Dictionary<ProcessKey, ProcessIconEntry> _byProcess = [];
    private readonly Queue<ProcessKey> _processOrder = [];
    private readonly HashSet<ProcessKey> _pending = [];
    private readonly Queue<IconRequest> _requests = [];
    private readonly Dictionary<string, ImageSource> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _pathOrder = [];
    private readonly int _maxProcessEntries;
    private readonly int _maxPathEntries;
    private bool _workerRunning;

    public ProcessIconCache(IProcessIconSource? source, int maxProcessEntries = 1024, int maxPathEntries = 160)
    {
        _source = source;
        _maxProcessEntries = maxProcessEntries;
        _maxPathEntries = maxPathEntries;
    }

    public event Action? IconsUpdated;

    public bool HasSource => _source is not null;

    public int CachedProcessCount
    {
        get
        {
            lock (_gate)
            {
                return _byProcess.Count;
            }
        }
    }

    public int CachedPathCount
    {
        get
        {
            lock (_gate)
            {
                return _byPath.Count;
            }
        }
    }

    /// <summary>Returns the cached icon, or queues a resolve and returns null while the row shows its glyph fallback.</summary>
    public ImageSource? GetOrRequest(ProcessKey key, string displayName, string? knownPath = null)
    {
        if (_source is null || key.IsEmpty)
        {
            return null;
        }

        knownPath = string.IsNullOrWhiteSpace(knownPath) ? null : knownPath;
        lock (_gate)
        {
            bool refreshForPath = false;
            if (_byProcess.TryGetValue(key, out ProcessIconEntry cached))
            {
                refreshForPath = knownPath is not null
                    && !string.Equals(cached.AttemptedPath, knownPath, StringComparison.OrdinalIgnoreCase);
                if (!refreshForPath)
                {
                    return cached.Icon;
                }

                // Metadata can replace an executable path with a package logo path after the
                // executable icon was already cached; keep showing it until the new icon resolves.
                if (cached.Icon is not null)
                {
                    EnqueueRequestLocked(key, displayName, knownPath);
                    return cached.Icon;
                }
            }

            EnqueueRequestLocked(key, displayName, knownPath);
            return null;
        }
    }

    private void EnqueueRequestLocked(ProcessKey key, string displayName, string? knownPath)
    {
        if (_pending.Add(key))
        {
            _requests.Enqueue(new IconRequest(key, displayName, knownPath));
            if (!_workerRunning)
            {
                _workerRunning = true;
                _ = DedicatedAsync.RunAsync(() => ProcessQueueAsync().GetAwaiter().GetResult());
            }
        }
    }

    /// <summary>
    /// Returns an icon for a non-process list row (services, startup entries) identified by a stable string key.
    /// The resolve path is supplied explicitly so the background worker can extract the executable icon.
    /// </summary>
    public ImageSource? GetOrRequestByPath(string key, string displayName, string? knownPath)
    {
        if (_source is null || string.IsNullOrEmpty(key) || string.IsNullOrWhiteSpace(knownPath))
        {
            return null;
        }

        return GetOrRequest(SyntheticKey(key), displayName, knownPath);
    }

    /// <summary>Direct bitmap access for DrawingSurface painting (bitmap-backed icons only).</summary>
    public Bitmap? GetBitmap(ProcessKey key, string displayName, string? knownPath = null) =>
        GetOrRequest(key, displayName, knownPath)?.Key as Bitmap;

    private static ProcessKey SyntheticKey(string key)
    {
        ulong hash = 14695981039346656037UL;
        for (int i = 0; i < key.Length; i++)
        {
            hash ^= key[i];
            hash *= 1099511628211UL;
        }

        long creation = (long)(hash & 0x7FFFFFFFFFFFFFFFUL);
        return new ProcessKey(0, creation == 0 ? 1 : creation);
    }

    private async Task ProcessQueueAsync()
    {
        while (true)
        {
            IconRequest request;
            lock (_gate)
            {
                if (_requests.Count == 0)
                {
                    _workerRunning = false;
                    return;
                }

                request = _requests.Dequeue();
            }

            ImageSource? icon = null;
            try
            {
                Result<ProcessIconData?> resolved = await _source!.ResolveAsync(request.Key, request.DisplayName, request.Path).ConfigureAwait(false);
                if (resolved.IsSuccess && resolved.Value is { } data)
                {
                    icon = GetOrCreateImage(data);
                }
            }
            catch (Exception)
            {
                icon = null;
            }

            bool shouldNotify;
            lock (_gate)
            {
                _pending.Remove(request.Key);
                StoreProcess(request.Key, icon, request.Path);
                shouldNotify = _requests.Count == 0;
            }

            if (shouldNotify)
            {
                try
                {
                    IconsUpdated?.Invoke();
                }
                catch (Exception)
                {
                    // Icon notifications are best-effort.
                }
            }
        }
    }

    private ImageSource GetOrCreateImage(ProcessIconData data)
    {
        string pathKey = data.ImagePath ?? string.Empty;
        if (pathKey.Length > 0)
        {
            lock (_gate)
            {
                if (_byPath.TryGetValue(pathKey, out ImageSource? existing))
                {
                    return existing;
                }
            }
        }

        Bitmap bitmap = Bitmap.FromRgbaUnpremultiplied(data.Rgba, new PixelSize(data.Width, data.Height), PixelFormat.Rgba8888);
        ImageSource source = ImageSource.FromBitmap(bitmap);
        if (pathKey.Length == 0)
        {
            return source;
        }

        lock (_gate)
        {
            if (_byPath.TryGetValue(pathKey, out ImageSource? existing))
            {
                bitmap.Dispose();
                return existing;
            }

            if (_byPath.Count >= _maxPathEntries && _pathOrder.Count > 0)
            {
                _byPath.Remove(_pathOrder.Dequeue());
            }

            _byPath[pathKey] = source;
            _pathOrder.Enqueue(pathKey);
            return source;
        }
    }

    private void StoreProcess(ProcessKey key, ImageSource? icon, string? attemptedPath)
    {
        if (!_byProcess.ContainsKey(key))
        {
            if (_byProcess.Count >= _maxProcessEntries && _processOrder.Count > 0)
            {
                _byProcess.Remove(_processOrder.Dequeue());
            }

            _processOrder.Enqueue(key);
        }

        _byProcess[key] = new ProcessIconEntry(icon, attemptedPath);
    }

    private readonly record struct ProcessIconEntry(ImageSource? Icon, string? AttemptedPath);

    private readonly record struct IconRequest(ProcessKey Key, string DisplayName, string? Path);
}
