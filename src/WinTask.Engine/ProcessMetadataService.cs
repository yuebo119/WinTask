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

    public ProcessMetadataService(IProcessMetadataResolver resolver, int maxEntries = 1000)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        _resolver = resolver;
        MaxEntries = maxEntries;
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

    public async ValueTask<Result<ProcessMetadata>> GetOrResolveAsync(ProcessKey key, CancellationToken cancellationToken = default)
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
                task = ResolveCoreAsync(key);
                _inFlight[key] = task;
            }
        }

        return await task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<ProcessMetadata>> ResolveCoreAsync(ProcessKey key)
    {
        try
        {
            Result<ProcessMetadata> result = await _resolver.ResolveAsync(key, CancellationToken.None).ConfigureAwait(false);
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
