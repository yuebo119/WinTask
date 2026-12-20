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

    public HardwareService(IHardwareInfoSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _source = source;
    }

    public HardwareOverview Cached => Volatile.Read(ref _cached) ?? HardwareOverview.Empty;

    public bool HasCache => Volatile.Read(ref _cached) is not null;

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
            _ = CollectAsync(CancellationToken.None);
            return ValueTask.FromResult(HardwareOverview.Empty);
        }

        return new ValueTask<HardwareOverview>(CollectAsync(cancellationToken));
    }

    private Task<HardwareOverview> CollectAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_inFlight is { IsCompleted: false })
            {
                return _inFlight.WaitAsync(cancellationToken);
            }

            Task<HardwareOverview> task = CollectCoreAsync();
            _inFlight = task;
            return task.WaitAsync(cancellationToken);
        }
    }

    private async Task<HardwareOverview> CollectCoreAsync()
    {
        try
        {
            Result<HardwareOverview> result = await _source.ReadAsync(refresh: true, CancellationToken.None).ConfigureAwait(false);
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
