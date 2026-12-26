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
    private Task? _prefetchDrain;
    private const int PrefetchQueueCapacity = 512;
    private const long PrefetchRetryMs = 30000;
    private const long PrefetchPurgeMs = 300000;

    public ProcessMetadataService(IProcessMetadataResolver resolver, int maxEntries = 1000, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _resolver = resolver;
        MaxEntries = maxEntries;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public int MaxEntries { get; }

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
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out ProcessMetadata? cached))
            {
                return Result<ProcessMetadata>.Success(cached);
            }

            if (!_inFlight.TryGetValue(key, out task!))
            {
                task = ResolveCoreAsync(key, processName);
                _inFlight[key] = task;
            }
        }

        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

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

                    if (_cache.ContainsKey(key) || _prefetchQueued.Contains(key))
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
}
