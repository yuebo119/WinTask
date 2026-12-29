using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Caches hardware details collected on a background thread. Opening the hardware sheet returns the
/// cached overview immediately (or empty) while a refresh runs; collection never blocks the UI thread.
/// </summary>
public sealed class HardwareService
{
    private readonly IHardwareInfoSource _source;
    private readonly Lock _gate = new();
    private HardwareOverview? _cached;
    private Task<HardwareOverview>? _inFlight;
    private bool _inFlightDetailed;

    public HardwareService(IHardwareInfoSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    public HardwareOverview Cached => Volatile.Read(ref _cached) ?? HardwareOverview.Empty;

    public bool HasCache => Volatile.Read(ref _cached) is not null;

    /// <summary>Detailed read (includes runtime-only fields such as Direct3D feature level).</summary>
    public ValueTask<HardwareOverview> GetAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        HardwareOverview? cached = Volatile.Read(ref _cached);
        if (!refresh)
        {
            if (cached is not null)
            {
                return ValueTask.FromResult(cached);
            }

            // First open shows the empty/skeleton state immediately and warms the cache in the background.
            _ = CollectAsync(detailed: true, CancellationToken.None);
            return ValueTask.FromResult(HardwareOverview.Empty);
        }

        return new ValueTask<HardwareOverview>(CollectAsync(detailed: true, cancellationToken));
    }

    /// <summary>Lightweight overview read used before hardware details are requested.</summary>
    public ValueTask<HardwareOverview> GetOverviewAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        HardwareOverview? cached = Volatile.Read(ref _cached);
        if (!refresh)
        {
            if (cached is not null)
            {
                return ValueTask.FromResult(cached);
            }

            _ = CollectAsync(detailed: false, CancellationToken.None);
            return ValueTask.FromResult(HardwareOverview.Empty);
        }

        return new ValueTask<HardwareOverview>(CollectAsync(detailed: false, cancellationToken));
    }

    private Task<HardwareOverview> CollectAsync(bool detailed, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_inFlight is { IsCompleted: false })
            {
                if (!detailed || _inFlightDetailed)
                {
                    return _inFlight.WaitAsync(cancellationToken);
                }

                // An overview collection is running; wait for it, then collect the detailed payload.
                Task<HardwareOverview> prior = _inFlight;
                return CollectAfterAsync(prior, cancellationToken);
            }

            Task<HardwareOverview> task = CollectCoreAsync(detailed);
            _inFlight = task;
            _inFlightDetailed = detailed;
            return task.WaitAsync(cancellationToken);
        }
    }

    private async Task<HardwareOverview> CollectAfterAsync(Task<HardwareOverview> prior, CancellationToken cancellationToken)
    {
        try
        {
            await prior.ConfigureAwait(false);
        }
        catch
        {
            // The follow-up collection still reports its own result.
        }

        return await CollectAsync(detailed: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<HardwareOverview> CollectCoreAsync(bool detailed)
    {
        try
        {
            Result<HardwareOverview> result = detailed
                ? await _source.ReadAsync(refresh: true, CancellationToken.None).ConfigureAwait(false)
                : await _source.ReadOverviewAsync(refresh: true, CancellationToken.None).ConfigureAwait(false);
            if (result.IsSuccess && result.Value is not null)
            {
                Volatile.Write(ref _cached, result.Value);
                return result.Value;
            }
        }
        catch
        {
            // Hardware collection failure degrades to cached/empty overview; never throws into UI.
        }

        return Volatile.Read(ref _cached) ?? HardwareOverview.Empty;
    }
}
