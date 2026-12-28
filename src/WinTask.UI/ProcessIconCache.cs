using System;
using System.Collections.Generic;
using System.IO;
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
public sealed class ProcessIconCache : IDisposable
{
    private const int DefaultEmptyRetryMs = 15_000;
    private readonly IProcessIconSource? _source;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private bool _disposed;
    private readonly Dictionary<ProcessKey, ProcessIconEntry> _byProcess = [];
    private readonly Queue<ProcessKey> _processOrder = [];
    private readonly HashSet<ProcessKey> _pending = [];
    private readonly Queue<IconRequest> _requests = [];
    private readonly Dictionary<string, ImageSource> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _pathOrder = [];
    private readonly Dictionary<string, string> _normalizedPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxProcessEntries;
    private readonly int _maxPathEntries;
    private readonly int _maxRequests;
    private readonly long _emptyRetryMs;
    private readonly long _notifyIntervalMs;
    private long _lastNotifyMs;
    private bool _workerRunning;
    private long _generation;

    internal BoundedWorkerDispatcher? Dispatcher { get; init; }

    public ProcessIconCache(
        IProcessIconSource? source,
        int maxProcessEntries = 1024,
        int maxPathEntries = 160,
        TimeSpan? emptyRetryInterval = null,
        int maxRequests = 1024,
        TimeSpan? notifyInterval = null)
    {
        _source = source;
        _maxProcessEntries = maxProcessEntries;
        _maxPathEntries = maxPathEntries;
        _maxRequests = Math.Max(1, maxRequests);
        _emptyRetryMs = (long)Math.Max(1d, (emptyRetryInterval ?? TimeSpan.FromMilliseconds(DefaultEmptyRetryMs)).TotalMilliseconds);
        _notifyIntervalMs = (long)Math.Max(0d, (notifyInterval ?? TimeSpan.FromMilliseconds(50)).TotalMilliseconds);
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

    public int PendingRequestCount
    {
        get
        {
            lock (_gate)
            {
                return _requests.Count;
            }
        }
    }

    public int MaxProcessEntries => _maxProcessEntries;

    public int MaxPathEntries => _maxPathEntries;

    public int RequestQueueCapacity => _maxRequests;

    /// <summary>Returns the cached icon, or queues a resolve and returns null while the row shows its glyph fallback.</summary>
    public ImageSource? GetOrRequest(ProcessKey key, string displayName, string? knownPath = null)
    {
        if (_source is null)
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            string? normalizedPath = NormalizePathLocked(knownPath);
            long now = Environment.TickCount64;
            if (_byProcess.TryGetValue(key, out ProcessIconEntry cached))
            {
                bool refreshForPath = normalizedPath is not null
                    && !string.Equals(cached.AttemptedPath, normalizedPath, StringComparison.OrdinalIgnoreCase);
                if (!refreshForPath)
                {
                    if (cached.Icon is null && now >= cached.RetryAtMs)
                    {
                        EnqueueRequestLocked(key, displayName, normalizedPath);
                    }

                    return cached.Icon;
                }

                // Metadata can replace an executable path with a package logo path after the
                // executable icon was already cached; keep showing it until the new icon resolves.
                if (normalizedPath is not null && _byPath.TryGetValue(normalizedPath, out ImageSource? shared))
                {
                    StoreProcess(key, shared, normalizedPath);
                    return shared;
                }

                EnqueueRequestLocked(key, displayName, normalizedPath);
                return cached.Icon;
            }

            if (normalizedPath is not null && _byPath.TryGetValue(normalizedPath, out ImageSource? existing))
            {
                StoreProcess(key, existing, normalizedPath);
                return existing;
            }

            EnqueueRequestLocked(key, displayName, normalizedPath);
            return null;
        }
    }

    private string? NormalizePathLocked(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string text = path.Trim();
        if (_normalizedPaths.TryGetValue(text, out string? cached))
        {
            return cached;
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            normalized = text;
        }

        if (_normalizedPaths.Count >= 1024)
        {
            _normalizedPaths.Clear();
        }

        _normalizedPaths[text] = normalized;
        return normalized;
    }

    private void EnqueueRequestLocked(ProcessKey key, string displayName, string? knownPath)
    {
        if (_disposed || !_pending.Add(key))
        {
            return;
        }

        if (_requests.Count >= _maxRequests)
        {
            // Bound the pending queue under rapid scrolling; the visible row retries on a later frame.
            _pending.Remove(key);
            return;
        }

        _requests.Enqueue(new IconRequest(key, displayName, knownPath));
        if (!_workerRunning)
        {
            _workerRunning = true;
            Task worker;
            try
            {
                BoundedWorkerDispatcher dispatcher = Dispatcher ?? BoundedWorkers.Get(WorkDomain.Icons);
                worker = dispatcher.RunAsync(() => ProcessQueueAsync().GetAwaiter().GetResult());
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ResetWorkerAfterDispatchFailureLocked();
                return;
            }

            _ = ObserveWorkerAsync(worker);
        }
    }

    private void ResetWorkerAfterDispatchFailureLocked()
    {
        _workerRunning = false;
        // Drop queued/pending keys so the next visible-row request can enqueue and restart a worker.
        _pending.Clear();
        _requests.Clear();
    }

    private async Task ObserveWorkerAsync(Task worker)
    {
        try
        {
            await worker.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    _workerRunning = false;
                    return;
                }

                ResetWorkerAfterDispatchFailureLocked();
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
            ImageSource? icon = null;
            bool resolvedFromPath = false;
            long generation;
            lock (_gate)
            {
                if (_disposed || _requests.Count == 0)
                {
                    _workerRunning = false;
                    return;
                }

                request = _requests.Dequeue();
                generation = _generation;
                if (request.Path is not null && _byPath.TryGetValue(request.Path, out ImageSource? cachedPath))
                {
                    icon = cachedPath;
                    resolvedFromPath = true;
                }
            }

            if (!resolvedFromPath)
            {
                try
                {
                    Result<ProcessIconData?> resolved = await _source!.ResolveAsync(request.Key, request.DisplayName, request.Path, _disposeCts.Token).ConfigureAwait(false);
                    if (!_disposed && resolved.IsSuccess && resolved.Value is { } data)
                    {
                        icon = GetOrCreateImage(data, generation);
                    }
                }
                catch (Exception)
                {
                    icon = null;
                }
            }

            bool shouldNotify;
            lock (_gate)
            {
                if (_disposed)
                {
                    _workerRunning = false;
                    return;
                }

                _pending.Remove(request.Key);
                if (generation != _generation)
                {
                    // Clear() ran while this request was in flight: its late result must not
                    // repopulate the cache or notify stale rows.
                    shouldNotify = false;
                }
                else
                {
                    StoreProcess(request.Key, icon, request.Path);
                    long now = Environment.TickCount64;
                    shouldNotify = _requests.Count == 0 || now - _lastNotifyMs >= _notifyIntervalMs;
                    if (shouldNotify)
                    {
                        _lastNotifyMs = now;
                    }
                }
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

    private ImageSource? GetOrCreateImage(ProcessIconData data, long generation)
    {
        string pathKey = data.ImagePath ?? string.Empty;
        lock (_gate)
        {
            if (_disposed || generation != _generation)
            {
                return null;
            }

            if (pathKey.Length > 0 && _byPath.TryGetValue(pathKey, out ImageSource? existing))
            {
                return existing;
            }

            Bitmap bitmap = Bitmap.FromRgbaUnpremultiplied(data.Rgba, new PixelSize(data.Width, data.Height), PixelFormat.Rgba8888);
            ImageSource source = ImageSource.FromBitmap(bitmap);
            if (pathKey.Length == 0)
            {
                return source;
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

        _byProcess[key] = new ProcessIconEntry(
            icon,
            attemptedPath,
            icon is null ? Environment.TickCount64 + _emptyRetryMs : 0);
    }

    private readonly record struct ProcessIconEntry(ImageSource? Icon, string? AttemptedPath, long RetryAtMs);

    private readonly record struct IconRequest(ProcessKey Key, string DisplayName, string? Path);

    /// <summary>Drops cached and pending entries; used by memory-pressure recovery without disposing shared UI images.</summary>
    public int Clear()
    {
        lock (_gate)
        {
            int removed = _byProcess.Count;
            _generation++;
            _byProcess.Clear();
            _processOrder.Clear();
            _pending.Clear();
            _requests.Clear();
            _byPath.Clear();
            _pathOrder.Clear();
            _normalizedPaths.Clear();
            return removed;
        }
    }

    /// <summary>Stops pending work and releases bitmap cache ownership at application shutdown.</summary>
    public void Dispose()
    {
        List<ImageSource> images = [];
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var seen = new HashSet<Bitmap>();
            foreach (ImageSource image in _byPath.Values)
            {
                if (image.Key is Bitmap bitmap && seen.Add(bitmap))
                {
                    images.Add(image);
                }
            }

            foreach (ProcessIconEntry entry in _byProcess.Values)
            {
                if (entry.Icon is { } image && image.Key is Bitmap bitmap && seen.Add(bitmap))
                {
                    images.Add(image);
                }
            }

            _byProcess.Clear();
            _processOrder.Clear();
            _pending.Clear();
            _requests.Clear();
            _byPath.Clear();
            _pathOrder.Clear();
            _normalizedPaths.Clear();
            _workerRunning = false;
        }

        _disposeCts.Cancel();
        for (int i = 0; i < images.Count; i++)
        {
            if (images[i].Key is Bitmap bitmap && !bitmap.IsDisposed)
            {
                bitmap.Dispose();
            }
        }

        _disposeCts.Dispose();
    }
}
