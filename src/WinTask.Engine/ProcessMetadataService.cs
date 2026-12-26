using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Bounded, in-flight-deduplicated metadata cache keyed by <see cref="ProcessKey"/>.
/// Resolution never happens on the sampling hot path.
/// </summary>
public sealed class ProcessMetadataService
{
    private readonly IProcessMetadataResolver _resolver;
    private readonly Lock _gate = new();
    private readonly Dictionary<ProcessKey, ProcessMetadata> _cache = new();
    private readonly Queue<ProcessKey> _insertionOrder = new();
    private Dictionary<ProcessKey, ProcessMetadata>? _snapshot;
    private readonly Dictionary<ProcessKey, Task<Result<ProcessMetadata>>> _inFlight = new();
    private readonly TimeProvider _timeProvider;
    private readonly Queue<ProcessKey> _prefetchPriority = new();
    private readonly Queue<ProcessKey> _prefetchNormal = new();
    private readonly HashSet<ProcessKey> _prefetchQueued = new();
    private readonly Dictionary<ProcessKey, string?> _prefetchNames = new();
    private readonly Dictionary<ProcessKey, long> _retryAfterMs = new();
    private readonly Dictionary<ProcessKey, ManifestRetryState> _manifestRetries = new();
    private readonly long[] _manifestCounters = new long[2];
    private Task? _prefetchDrain;
    private const int PrefetchQueueCapacity = 512;
    private const long PrefetchRetryMs = 30000;
    private const long PrefetchPurgeMs = 300000;
    private const int ManifestCounterEvictions = 0;
    private const int ManifestCounterGaveUps = 1;
    private readonly long _manifestRetryMs;
    private readonly int _maxManifestRetries;

    public ProcessMetadataService(
        IProcessMetadataResolver resolver,
        int maxEntries = 1000,
        TimeProvider? timeProvider = null,
        TimeSpan? manifestRetryInterval = null,
        int maxManifestRetries = 5)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _resolver = resolver;
        MaxEntries = maxEntries;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _manifestRetryMs = (long)Math.Max(0d, (manifestRetryInterval ?? TimeSpan.FromSeconds(30)).TotalMilliseconds);
        _maxManifestRetries = Math.Max(1, maxManifestRetries);
    }

    public int MaxEntries { get; }

    /// <summary>GR-05 diagnostics: cached metadata entries evicted to retry an unknown package manifest.</summary>
    public long ManifestRetryEvictions => Interlocked.Read(ref _manifestCounters[ManifestCounterEvictions]);

    /// <summary>GR-05 diagnostics: entries that hit the bounded retry limit and stay conservatively unknown.</summary>
    public long ManifestRetriesGaveUp => Interlocked.Read(ref _manifestCounters[ManifestCounterGaveUps]);

    /// <summary>GR-05 diagnostics count of process keys currently tracked for manifest retry.</summary>
    public int ManifestRetryTrackedCount
    {
        get
        {
            lock (_gate)
            {
                return _manifestRetries.Count;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _cache.Count;
            }
        }
    }

    public IReadOnlyDictionary<ProcessKey, ProcessMetadata> Snapshot()
    {
        lock (_gate)
        {
            // Sampling calls Snapshot every tick; reuse the last immutable copy until metadata changes.
            return _snapshot ??= new Dictionary<ProcessKey, ProcessMetadata>(_cache);
        }
    }

    public ProcessMetadata? TryGet(ProcessKey key)
    {
        lock (_gate)
        {
            return _cache.TryGetValue(key, out ProcessMetadata? value) ? value : null;
        }
    }

    public ValueTask<Result<ProcessMetadata>> GetOrResolveAsync(ProcessKey key, CancellationToken cancellationToken = default) =>
        GetOrResolveAsync(key, null, cancellationToken);

    public async ValueTask<Result<ProcessMetadata>> GetOrResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
    {
        Task<Result<ProcessMetadata>> task;
        long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out ProcessMetadata? cached)
                && !ShouldEvictForManifestRetryLocked(key, cached, now))
            {
                return Result<ProcessMetadata>.Success(cached);
            }

            if (!_inFlight.TryGetValue(key, out task!) || task.IsCompleted)
            {
                task = ResolveCoreAsync(key, processName);
                if (!task.IsCompleted)
                {
                    _inFlight[key] = task;
                }
            }
        }

        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>GR-05 redacted retry counters for local probe/diagnostics.</summary>
    public string FormatManifestRetryDiagnostics() =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"manifestRetry.evictions={ManifestRetryEvictions},gaveUp={ManifestRetriesGaveUp},tracked={ManifestRetryTrackedCount}");

    /// <summary>
    /// Queues bounded background prefetch for active processes. Visible-window and hot rows are resolved
    /// first; the sampling thread only enqueues keys and never performs OpenProcess/metadata I/O itself.
    /// </summary>
    public void RequestPrefetch(ProcessColumns columns, int count)
    {
        ArgumentNullException.ThrowIfNull(columns);
        int limit = Math.Min(Math.Max(count, 0), columns.Count);
        if (limit == 0)
        {
            return;
        }

        long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_gate)
        {
            int queued = 0;
            for (int pass = 0; pass < 2 && queued < PrefetchQueueCapacity; pass++)
            {
                bool priorityPass = pass == 0;
                for (int i = 0; i < limit && queued < PrefetchQueueCapacity; i++)
                {
                    ProcessKey key = columns.Keys[i];
                    bool priority = columns.Flags[i].HasFlag(ProcessFlags.HasVisibleWindow)
                        || columns.CpuPercents[i] is >= 1d;
                    if (priority != priorityPass)
                    {
                        continue;
                    }

                    if (_prefetchQueued.Contains(key))
                    {
                        continue;
                    }

                    if (_cache.TryGetValue(key, out ProcessMetadata? cachedMetadata)
                        && !ShouldEvictForManifestRetryLocked(key, cachedMetadata, now))
                    {
                        continue;
                    }

                    if (_retryAfterMs.TryGetValue(key, out long retryAt) && now < retryAt)
                    {
                        continue;
                    }

                    _prefetchQueued.Add(key);
                    _prefetchNames[key] = columns.Names[i];
                    if (priority)
                    {
                        _prefetchPriority.Enqueue(key);
                    }
                    else
                    {
                        _prefetchNormal.Enqueue(key);
                    }

                    queued++;
                }
            }

            if (_retryAfterMs.Count > MaxEntries * 2)
            {
                PruneRetryMap(now);
            }

            if (_manifestRetries.Count > MaxEntries)
            {
                PruneManifestRetriesLocked();
            }

            if (queued > 0 && (_prefetchDrain is null || _prefetchDrain.IsCompleted))
            {
                _prefetchDrain = DedicatedAsync.RunAsync(() => DrainPrefetchAsync().GetAwaiter().GetResult());
            }
        }
    }

    private void PruneRetryMap(long now)
    {
        var expired = new List<ProcessKey>();
        foreach (KeyValuePair<ProcessKey, long> pair in _retryAfterMs)
        {
            if (pair.Value <= now || _retryAfterMs.Count - expired.Count > MaxEntries * 2)
            {
                expired.Add(pair.Key);
            }
        }

        for (int i = 0; i < expired.Count; i++)
        {
            _retryAfterMs.Remove(expired[i]);
        }
    }

    private async Task DrainPrefetchAsync()
    {
        while (true)
        {
            ProcessKey key;
            lock (_gate)
            {
                if (!_prefetchPriority.TryDequeue(out key) && !_prefetchNormal.TryDequeue(out key))
                {
                    _prefetchDrain = null;
                    return;
                }
            }

            string? processName;
            lock (_gate)
            {
                _prefetchNames.TryGetValue(key, out processName);
            }

            Result<ProcessMetadata> result;
            try
            {
                result = await GetOrResolveAsync(key, processName).ConfigureAwait(false);
            }
            catch (Exception)
            {
                result = Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, "metadata", "prefetch");
            }

            long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            lock (_gate)
            {
                _prefetchQueued.Remove(key);
                _prefetchNames.Remove(key);
                if (result.IsSuccess)
                {
                    _retryAfterMs.Remove(key);
                }
                else
                {
                    _retryAfterMs[key] = now + PrefetchRetryMs;
                }
            }
        }
    }

    private async Task<Result<ProcessMetadata>> ResolveCoreAsync(ProcessKey key, string? processName)
    {
        try
        {
            Result<ProcessMetadata> result = await _resolver.ResolveAsync(key, processName, CancellationToken.None).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                Store(key, result.Value);
            }

            return result;
        }
        catch (Exception ex)
        {
            return Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "metadata");
        }
        finally
        {
            lock (_gate)
            {
                _inFlight.Remove(key);
            }
        }
    }

    private void Store(ProcessKey key, ProcessMetadata metadata)
    {
        lock (_gate)
        {
            if (!_cache.ContainsKey(key))
            {
                _insertionOrder.Enqueue(key);
            }

            _cache[key] = metadata;
            _snapshot = null;
            if (!string.IsNullOrEmpty(metadata.PackageFullName) && !metadata.PackageManifestKnown)
            {
                if (!_manifestRetries.ContainsKey(key))
                {
                    long now = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                    _manifestRetries[key] = new ManifestRetryState(0, now + _manifestRetryMs, false);
                }
            }
            else
            {
                _manifestRetries.Remove(key);
            }

            while (_cache.Count > MaxEntries && _insertionOrder.TryDequeue(out ProcessKey oldest))
            {
                if (!oldest.Equals(key))
                {
                    _cache.Remove(oldest);
                    _snapshot = null;
                }
            }
        }
    }

    /// <summary>
    /// GR-05: bounded background retry for cached metadata whose package manifest read failed.
    /// The entry is evicted only after the negative TTL and at most <c>_maxManifestRetries</c>
    /// times; the next prefetch re-resolves it in the background and the following snapshot sees
    /// the authoritative IsKnown/IsMultiApp values. Returns true when the cached entry was evicted.
    /// </summary>
    private bool ShouldEvictForManifestRetryLocked(ProcessKey key, ProcessMetadata metadata, long nowUnixMs)
    {
        if (string.IsNullOrEmpty(metadata.PackageFullName) || metadata.PackageManifestKnown)
        {
            _manifestRetries.Remove(key);
            return false;
        }

        if (!_manifestRetries.TryGetValue(key, out ManifestRetryState state))
        {
            _manifestRetries[key] = new ManifestRetryState(0, nowUnixMs + _manifestRetryMs, false);
            return false;
        }

        if (nowUnixMs < state.NextRetryUnixMs)
        {
            return false;
        }

        if (state.Attempts >= _maxManifestRetries)
        {
            if (!state.GaveUp)
            {
                _manifestRetries[key] = state with { GaveUp = true };
                Interlocked.Increment(ref _manifestCounters[ManifestCounterGaveUps]);
            }

            return false;
        }

        _cache.Remove(key);
        _snapshot = null;
        _manifestRetries[key] = new ManifestRetryState(state.Attempts + 1, nowUnixMs + _manifestRetryMs, false);
        Interlocked.Increment(ref _manifestCounters[ManifestCounterEvictions]);
        return true;
    }

    private void PruneManifestRetriesLocked()
    {
        if (_manifestRetries.Count == 0)
        {
            return;
        }

        var expired = new List<ProcessKey>();
        foreach (KeyValuePair<ProcessKey, ManifestRetryState> pair in _manifestRetries)
        {
            if ((!_cache.ContainsKey(pair.Key) && !_inFlight.ContainsKey(pair.Key))
                || _manifestRetries.Count - expired.Count > MaxEntries * 2)
            {
                expired.Add(pair.Key);
            }
        }

        for (int i = 0; i < expired.Count; i++)
        {
            _manifestRetries.Remove(expired[i]);
        }
    }

    private readonly record struct ManifestRetryState(int Attempts, long NextRetryUnixMs, bool GaveUp);
}
