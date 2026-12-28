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
public sealed class ProcessMetadataService : IDisposable
{
    private readonly IProcessMetadataResolver _resolver;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly TimeSpan _resolveTimeout;
    private bool _disposed;
    private readonly Lock _gate = new();
    private readonly Dictionary<ProcessKey, ProcessMetadata> _cache = new();
    private readonly LinkedList<ProcessKey> _lru = new();
    private readonly Dictionary<ProcessKey, LinkedListNode<ProcessKey>> _lruNodes = new();
    private Dictionary<ProcessKey, ProcessMetadata>? _snapshot;
    private readonly Dictionary<ProcessKey, Task<Result<ProcessMetadata>>> _inFlight = new();
    private readonly TimeProvider _timeProvider;
    private readonly Queue<ProcessKey> _prefetchPriority = new();
    private readonly Queue<ProcessKey> _prefetchNormal = new();
    private readonly List<(ProcessKey Key, string? Name)> _priorityCandidates = new();
    private readonly List<(ProcessKey Key, string? Name)> _normalCandidates = new();
    private readonly HashSet<ProcessKey> _prefetchQueued = new();
    private readonly HashSet<ProcessKey> _activePrefetchKeys = new();
    private readonly Dictionary<ProcessKey, string?> _prefetchNames = new();
    private readonly Dictionary<ProcessKey, long> _retryAfterMs = new();
    private readonly Dictionary<ProcessKey, ManifestRetryState> _manifestRetries = new();
    private readonly long[] _manifestCounters = new long[2];
    private Task? _prefetchDrain;
    private const int PrefetchQueueCapacity = 512;
    private const long PrefetchRetryMs = 30000;
    private const int ManifestCounterEvictions = 0;
    private const int ManifestCounterGaveUps = 1;
    private readonly long _manifestRetryMs;
    private readonly int _maxManifestRetries;

    public ProcessMetadataService(
        IProcessMetadataResolver resolver,
        int maxEntries = 1000,
        TimeProvider? timeProvider = null,
        TimeSpan? manifestRetryInterval = null,
        int maxManifestRetries = 5,
        TimeSpan? resolveTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _resolver = resolver;
        MaxEntries = maxEntries;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _manifestRetryMs = (long)Math.Max(0d, (manifestRetryInterval ?? TimeSpan.FromSeconds(30)).TotalMilliseconds);
        _maxManifestRetries = Math.Max(1, maxManifestRetries);
        _resolveTimeout = resolveTimeout is { } timeout && timeout > TimeSpan.Zero
            ? timeout
            : TimeSpan.FromSeconds(2);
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

    /// <summary>Diagnostics: registered prefetch candidates waiting to be enqueued or resolved.</summary>
    public int PrefetchQueuedCount
    {
        get
        {
            lock (_gate)
            {
                return _prefetchPriority.Count + _prefetchNormal.Count;
            }
        }
    }

    /// <summary>Diagnostics: process keys in the latest prefetch candidate scope.</summary>
    public int ActiveCandidateCount
    {
        get
        {
            lock (_gate)
            {
                return _activePrefetchKeys.Count;
            }
        }
    }

    /// <summary>Diagnostics: resolver calls currently in flight (including direct metadata requests).</summary>
    public int InFlightCount
    {
        get
        {
            lock (_gate)
            {
                return _inFlight.Count;
            }
        }
    }

    public int PrefetchCapacity => PrefetchQueueCapacity;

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

    public ValueTask<Result<ProcessMetadata>> GetOrResolveAsync(ProcessKey key, string? processName, CancellationToken cancellationToken = default)
    {
        Task<Result<ProcessMetadata>> task;
        TaskCompletionSource<Result<ProcessMetadata>>? starter = null;
        long nowMonotonic = NowMonotonicMs();
        lock (_gate)
        {
            if (_disposed)
            {
                return ValueTask.FromResult(Result<ProcessMetadata>.Failure(
                    WinTaskErrorCodes.InvalidState,
                    "元数据服务已关闭",
                    "metadata"));
            }

            if (_cache.TryGetValue(key, out ProcessMetadata? cached)
                && !ShouldEvictForManifestRetryLocked(key, cached, nowMonotonic))
            {
                TouchLruLocked(key);
                return ValueTask.FromResult(Result<ProcessMetadata>.Success(cached));
            }

            if (!_inFlight.TryGetValue(key, out task!) || task.IsCompleted)
            {
                starter = new TaskCompletionSource<Result<ProcessMetadata>>(TaskCreationOptions.RunContinuationsAsynchronously);
                task = starter.Task;
                _inFlight[key] = task;
            }
        }

        if (starter is not null)
        {
            // Resolution is enqueued onto the bounded metadata worker; the caller thread never
            // runs resolver I/O and cache hits never touch the worker at all.
            _ = ResolveAndCompleteAsync(key, processName, starter);
        }

        return AwaitWithCancellationAsync(task, cancellationToken);
    }

    private static async ValueTask<Result<ProcessMetadata>> AwaitWithCancellationAsync(
        Task<Result<ProcessMetadata>> task,
        CancellationToken cancellationToken)
    {
        try
        {
            return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Cancelled, "元数据解析已取消", "metadata");
        }
    }

    private async Task ResolveAndCompleteAsync(
        ProcessKey key,
        string? processName,
        TaskCompletionSource<Result<ProcessMetadata>> completion)
    {
        Result<ProcessMetadata> result;
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        timeoutCts.CancelAfter(_resolveTimeout);
        try
        {
            result = await DedicatedAsync.RunAsync(
                WorkDomain.Metadata,
                () => ResolveCoreAsync(key, processName, timeoutCts.Token).GetAwaiter().GetResult(),
                timeoutCts.Token).ConfigureAwait(false);
        }
        catch (WorkQueueFullException)
        {
            result = Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Busy, "元数据解析队列繁忙", "metadata");
        }
        catch (OperationCanceledException) when (_disposeCts.IsCancellationRequested)
        {
            result = Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Cancelled, "元数据解析已取消", "metadata");
        }
        catch (OperationCanceledException)
        {
            result = Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Timeout, "元数据解析超时", "metadata");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result = Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "metadata");
        }

        long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_gate)
        {
            if (_disposed)
            {
                _prefetchQueued.Remove(key);
                _prefetchNames.Remove(key);
                _inFlight.Remove(key);
                completion.TrySetResult(Result<ProcessMetadata>.Failure(WinTaskErrorCodes.Cancelled, "元数据解析已取消", "metadata"));
                return;
            }

            // Store and prefetch bookkeeping happen atomically under one lock so a caller that
            // observes the new cache entry can immediately queue a retry/prefetch for the same key.
            if (result.IsSuccess)
            {
                StoreLocked(key, result.Value);
                _retryAfterMs.Remove(key);
            }
            else
            {
                _retryAfterMs[key] = nowUnixMs + PrefetchRetryMs;
            }

            _prefetchQueued.Remove(key);
            _prefetchNames.Remove(key);
            if (_inFlight.TryGetValue(key, out Task<Result<ProcessMetadata>>? current)
                && ReferenceEquals(current, completion.Task))
            {
                _inFlight.Remove(key);
            }
        }

        completion.TrySetResult(result);
    }

    private void TouchLruLocked(ProcessKey key)
    {
        if (_lruNodes.Remove(key, out LinkedListNode<ProcessKey>? node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
        }
    }

    private long NowMonotonicMs()
    {
        long frequency = _timeProvider.TimestampFrequency;
        return frequency > 0 ? _timeProvider.GetTimestamp() * 1000L / frequency : 0L;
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
        long nowMonotonic = NowMonotonicMs();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _priorityCandidates.Clear();
            _normalCandidates.Clear();
            _activePrefetchKeys.Clear();
            for (int i = 0; i < limit; i++)
            {
                _activePrefetchKeys.Add(columns.Keys[i]);
            }

            for (int i = 0; i < limit; i++)
            {
                ProcessKey key = columns.Keys[i];
                if (_prefetchQueued.Contains(key))
                {
                    continue;
                }

                if (_cache.TryGetValue(key, out ProcessMetadata? cachedMetadata)
                    && !ShouldEvictForManifestRetryLocked(key, cachedMetadata, nowMonotonic))
                {
                    continue;
                }

                if (_retryAfterMs.TryGetValue(key, out long retryAt) && now < retryAt)
                {
                    continue;
                }

                string name = columns.Names[i];
                bool priority = columns.Flags[i].HasFlag(ProcessFlags.HasVisibleWindow)
                    || columns.CpuPercents[i] is >= 1d;
                if (priority)
                {
                    _priorityCandidates.Add((key, name));
                }
                else
                {
                    _normalCandidates.Add((key, name));
                }
            }

            // The cap covers queued + in-flight prefetch keys globally; a per-call counter reset
            // previously let repeated RequestPrefetch calls grow the set without bound.
            int queued = 0;
            for (int i = 0; i < _priorityCandidates.Count; i++)
            {
                if (_prefetchQueued.Count >= PrefetchQueueCapacity
                    && !TryEvictQueuedNormalLocked(out _))
                {
                    break;
                }

                (ProcessKey key, string? name) = _priorityCandidates[i];
                _prefetchQueued.Add(key);
                _prefetchNames[key] = name;
                _prefetchPriority.Enqueue(key);
                queued++;
            }

            for (int i = 0; i < _normalCandidates.Count && _prefetchQueued.Count < PrefetchQueueCapacity; i++)
            {
                (ProcessKey key, string? name) = _normalCandidates[i];
                _prefetchQueued.Add(key);
                _prefetchNames[key] = name;
                _prefetchNormal.Enqueue(key);
                queued++;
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
                // Drain runs as an async continuation; each resolver call still executes on the
                // bounded metadata worker, so the drain itself never blocks a worker thread.
                _prefetchDrain = DrainPrefetchAsync();
            }
        }
    }

    private bool TryEvictQueuedNormalLocked(out ProcessKey evicted)
    {
        while (_prefetchNormal.TryDequeue(out evicted))
        {
            if (_prefetchQueued.Remove(evicted))
            {
                _prefetchNames.Remove(evicted);
                return true;
            }
        }

        evicted = default;
        return false;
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
            bool stillActive;
            lock (_gate)
            {
                stillActive = _activePrefetchKeys.Contains(key);
                if (!stillActive)
                {
                    // The process identity left the latest snapshot before its prefetch started.
                    _prefetchQueued.Remove(key);
                    _prefetchNames.Remove(key);
                }

                _prefetchNames.TryGetValue(key, out processName);
            }

            if (!stillActive)
            {
                continue;
            }

            try
            {
                await GetOrResolveAsync(key, processName).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Prefetch failures are retried by the retry map updated in ResolveAndCompleteAsync.
            }
        }
    }

    private async Task<Result<ProcessMetadata>> ResolveCoreAsync(ProcessKey key, string? processName, CancellationToken cancellationToken)
    {
        try
        {
            return await _resolver.ResolveAsync(key, processName, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Result<ProcessMetadata>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "metadata");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _prefetchPriority.Clear();
            _prefetchNormal.Clear();
            _prefetchQueued.Clear();
            _prefetchNames.Clear();
        }

        _disposeCts.Cancel();
        if (_inFlight.Count == 0)
        {
            _disposeCts.Dispose();
        }
    }

    private void StoreLocked(ProcessKey key, ProcessMetadata metadata)
    {
        if (_cache.ContainsKey(key) && _lruNodes.Remove(key, out LinkedListNode<ProcessKey>? existingNode))
        {
            _lru.Remove(existingNode);
        }

        var node = new LinkedListNode<ProcessKey>(key);
        _lru.AddFirst(node);
        _lruNodes[key] = node;
        _cache[key] = metadata;
        _snapshot = null;
        if (!string.IsNullOrEmpty(metadata.PackageFullName) && !metadata.PackageManifestKnown)
        {
            if (!_manifestRetries.ContainsKey(key))
            {
                long now = NowMonotonicMs();
                _manifestRetries[key] = new ManifestRetryState(0, now + _manifestRetryMs, false);
            }
        }
        else
        {
            _manifestRetries.Remove(key);
        }

        while (_cache.Count > MaxEntries && _lru.Last is { } oldest)
        {
            ProcessKey oldestKey = oldest.Value;
            _lru.RemoveLast();
            _lruNodes.Remove(oldestKey);
            if (!oldestKey.Equals(key))
            {
                _cache.Remove(oldestKey);
                _manifestRetries.Remove(oldestKey);
                _snapshot = null;
            }
        }
    }

    /// <summary>
    /// GR-05: bounded background retry for cached metadata whose package manifest read failed.
    /// The entry is evicted only after the negative TTL and at most <c>_maxManifestRetries</c>
    /// times; the next prefetch re-resolves it in the background and the following snapshot sees
    /// the authoritative IsKnown/IsMultiApp values. Returns true when the cached entry was evicted.
    /// </summary>
    private bool ShouldEvictForManifestRetryLocked(ProcessKey key, ProcessMetadata metadata, long nowMonotonicMs)
    {
        if (string.IsNullOrEmpty(metadata.PackageFullName) || metadata.PackageManifestKnown)
        {
            _manifestRetries.Remove(key);
            return false;
        }

        if (!_manifestRetries.TryGetValue(key, out ManifestRetryState state))
        {
            _manifestRetries[key] = new ManifestRetryState(0, nowMonotonicMs + _manifestRetryMs, false);
            return false;
        }

        if (nowMonotonicMs < state.NextRetryMonotonicMs)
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
        if (_lruNodes.Remove(key, out LinkedListNode<ProcessKey>? node))
        {
            _lru.Remove(node);
        }

        _snapshot = null;
        _manifestRetries[key] = new ManifestRetryState(state.Attempts + 1, nowMonotonicMs + _manifestRetryMs, false);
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

    private readonly record struct ManifestRetryState(int Attempts, long NextRetryMonotonicMs, bool GaveUp);
}
