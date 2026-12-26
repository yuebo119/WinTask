using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

public static class SourceNames
{
    public const string NtSnapshot = "nt-snapshot";
    public const string Gpu = "pdh-gpu";
    public const string Disk = "disk";
    public const string Network = "network";
    public const string EtwNetwork = "etw-network";
    public const string Battery = "battery";
    public const string WorkUnit = "pdh-workunit";
}

public sealed record SamplingOptions
{
    public double ForegroundIntervalSeconds { get; init; } = 1;

    public double BackgroundIntervalSeconds { get; init; } = 5;

    public double SourceBudgetMs { get; init; } = 2000;

    public int PoolCapacity { get; init; } = 8;
}

public sealed record SamplingSources(
    IProcessSnapshotSource ProcessSnapshot,
    IGpuSource? Gpu = null,
    IDiskSource? Disk = null,
    INetworkSource? Network = null,
    IPerProcessNetworkSource? PerProcessNetwork = null,
    IBatterySource? Battery = null,
    IWorkUnitOwnershipSource? WorkUnit = null);

/// <summary>
/// Owns the dedicated sampling cadence (foreground 1 s / background 5 s), per-source budgets,
/// health/backoff and immutable snapshot publication. Never blocks UI or history threads.
/// </summary>
public sealed class SamplingCoordinator : IDisposable
{
    private const int MinIntervalMs = 250;
    private const int MaxIntervalMs = 60_000;
    private readonly SamplingSources _sources;
    private readonly SnapshotStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly SamplingOptions _options;
    private readonly SourceHealthTracker _health;
    private readonly ProcessMetricsTracker _tracker;
    private readonly PerformanceMeters _meters;
    private readonly ProcessMetadataService? _metadata;
    private readonly SnapshotPool _pool;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, byte> _synchronousSources = new(StringComparer.Ordinal);

    private int _foregroundIntervalMs;
    private int _backgroundIntervalMs;
    private int _paused;
    private int _foreground = 1;
    private long _sequence;
    private long _lastSuccessTimestamp;
    private bool _disposed;

    public SamplingCoordinator(
        SamplingSources sources,
        SnapshotStore store,
        TimeProvider? timeProvider = null,
        SamplingOptions? options = null,
        SourceHealthTracker? health = null,
        ProcessMetricsTracker? tracker = null,
        PerformanceMeters? meters = null,
        ProcessMetadataService? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(store);
        _sources = sources;
        _store = store;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options ?? new SamplingOptions();
        _health = health ?? new SourceHealthTracker();
        _tracker = tracker ?? new ProcessMetricsTracker();
        _meters = meters ?? new PerformanceMeters();
        _metadata = metadata;
        _pool = new SnapshotPool(_options.PoolCapacity);
        _foregroundIntervalMs = ClampIntervalMs(_options.ForegroundIntervalSeconds);
        _backgroundIntervalMs = ClampIntervalMs(_options.BackgroundIntervalSeconds);
    }

    public double ForegroundIntervalSeconds => Volatile.Read(ref _foregroundIntervalMs) / 1000d;

    public double BackgroundIntervalSeconds => Volatile.Read(ref _backgroundIntervalMs) / 1000d;

    public double IntervalSeconds => Volatile.Read(ref _foreground) == 1
        ? Volatile.Read(ref _foregroundIntervalMs) / 1000d
        : Volatile.Read(ref _backgroundIntervalMs) / 1000d;

    public int IntervalMilliseconds => Volatile.Read(ref _foreground) == 1
        ? Volatile.Read(ref _foregroundIntervalMs)
        : Volatile.Read(ref _backgroundIntervalMs);

    public bool IsPaused => Volatile.Read(ref _paused) == 1;

    public bool IsForeground => Volatile.Read(ref _foreground) == 1;

    public PerformanceMeters Meters => _meters;

    public SnapshotPool Pool => _pool;

    public SourceHealthTracker Health => _health;

    public void SetPaused(bool paused) => Volatile.Write(ref _paused, paused ? 1 : 0);

    /// <summary>
    /// Raised right after a snapshot is published. Handlers must return quickly and must not
    /// block or acquire leases; history/observer work is enqueued to background threads.
    /// </summary>
    public event Action<ProcessSnapshot>? SnapshotPublished;

    public void SetForeground(bool foreground) => Volatile.Write(ref _foreground, foreground ? 1 : 0);

    public void SetForegroundInterval(double seconds) =>
        Volatile.Write(ref _foregroundIntervalMs, ClampIntervalMs(seconds));

    public void SetBackgroundInterval(double seconds) =>
        Volatile.Write(ref _backgroundIntervalMs, ClampIntervalMs(seconds));

    public IReadOnlyList<SourceHealth> GetSourceHealth() => _health.SnapshotAll();

    /// <summary>
    /// Sampling loop with a wall-clock deadline: each sample starts on the interval boundary by
    /// subtracting the previous sample duration (no cumulative drift); an overrun resynchronizes
    /// immediately instead of adding another interval of idle delay.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        long nextDue = _timeProvider.GetTimestamp();
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!IsPaused)
            {
                try
                {
                    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                    await SampleOnceAsync(cancellationToken).ConfigureAwait(false);
                    _meters.AddSamplingAllocated((long)GC.GetAllocatedBytesForCurrentThread() - allocatedBefore);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }

            (nextDue, TimeSpan delay) = PlanNextTick(
                nextDue,
                _timeProvider.GetTimestamp(),
                IntervalMilliseconds,
                _timeProvider.TimestampFrequency);
            if (delay <= TimeSpan.Zero)
            {
                continue;
            }

            try
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Advances a fixed-rate deadline; returns zero delay when the tick overran the interval.</summary>
    internal static (long NextDueTicks, TimeSpan Delay) PlanNextTick(
        long nextDueTicks,
        long nowTicks,
        int intervalMilliseconds,
        long timestampFrequency)
    {
        if (intervalMilliseconds <= 0 || timestampFrequency <= 0)
        {
            return (nowTicks, TimeSpan.Zero);
        }

        double intervalTicks = intervalMilliseconds * ((double)timestampFrequency / 1000d);
        if (nowTicks - nextDueTicks >= intervalTicks)
        {
            nextDueTicks = nowTicks;
        }
        else
        {
            nextDueTicks += (long)intervalTicks;
        }

        double remainingMs = (nextDueTicks - nowTicks) * 1000d / timestampFrequency;
        return (nextDueTicks, remainingMs > 0d ? TimeSpan.FromMilliseconds(remainingMs) : TimeSpan.Zero);
    }

    /// <summary>Forces one full sampling cycle (also used by tests and manual refresh).</summary>
    public async Task<bool> SampleOnceAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long startTimestamp = _timeProvider.GetTimestamp();
            long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            long nowMonotonicMs = (long)(startTimestamp / (double)_timeProvider.TimestampFrequency * 1000d);

            Task<SourceRead<RawProcessBatch>> processTask = ReadAsync(
                SourceNames.NtSnapshot, _sources.ProcessSnapshot.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<GpuBatch>> gpuTask = _sources.Gpu is null
                ? Task.FromResult(new SourceRead<GpuBatch>(null, false))
                : ReadAsync(SourceNames.Gpu, _sources.Gpu.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<IReadOnlyList<DiskDeviceMetrics>>> diskTask = _sources.Disk is null
                ? Task.FromResult(new SourceRead<IReadOnlyList<DiskDeviceMetrics>>(null, false))
                : ReadAsync(SourceNames.Disk, _sources.Disk.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<IReadOnlyList<NetworkAdapterMetrics>>> networkTask = _sources.Network is null
                ? Task.FromResult(new SourceRead<IReadOnlyList<NetworkAdapterMetrics>>(null, false))
                : ReadAsync(SourceNames.Network, _sources.Network.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<PerProcessNetworkBatch>> etwTask = _sources.PerProcessNetwork is null
                ? Task.FromResult(new SourceRead<PerProcessNetworkBatch>(null, false))
                : ReadAsync(SourceNames.EtwNetwork, _sources.PerProcessNetwork.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<BatteryMetrics>> batteryTask = _sources.Battery is null
                ? Task.FromResult(new SourceRead<BatteryMetrics>(null, false))
                : ReadAsync(SourceNames.Battery, _sources.Battery.ReadAsync, nowUnixMs, cancellationToken);
            Task<SourceRead<WorkUnitOwnershipBatch>> workUnitTask = _sources.WorkUnit is null
                ? Task.FromResult(new SourceRead<WorkUnitOwnershipBatch>(null, false))
                : ReadAsync(SourceNames.WorkUnit, _sources.WorkUnit.ReadAsync, nowUnixMs, cancellationToken);

            await Task.WhenAll(processTask, gpuTask, diskTask, networkTask, etwTask, batteryTask, workUnitTask).ConfigureAwait(false);

            SourceRead<RawProcessBatch> process = await processTask.ConfigureAwait(false);
            if (!process.Success || process.Value is null)
            {
                // Keep the last published snapshot (UI marks it stale based on timestamp); rebuild baseline on recovery.
                _tracker.ResetBaseline();
                _lastSuccessTimestamp = 0;
                _meters.SnapshotMs.Add(ElapsedMs(startTimestamp));
                return false;
            }

            RawProcessBatch batch = process.Value;
            GpuBatch? gpu = (await gpuTask.ConfigureAwait(false)).Value;
            IReadOnlyList<DiskDeviceMetrics>? disks = (await diskTask.ConfigureAwait(false)).Value;
            IReadOnlyList<NetworkAdapterMetrics>? adapters = (await networkTask.ConfigureAwait(false)).Value;
            PerProcessNetworkBatch? network = (await etwTask.ConfigureAwait(false)).Value;
            BatteryMetrics? battery = (await batteryTask.ConfigureAwait(false)).Value;
            WorkUnitOwnershipBatch? workUnit = (await workUnitTask.ConfigureAwait(false)).Value;

            double deltaSeconds = 0;
            if (_lastSuccessTimestamp != 0)
            {
                double elapsed = _timeProvider.GetElapsedTime(_lastSuccessTimestamp, startTimestamp).TotalSeconds;
                double maxGap = Math.Max(10d, 4d * IntervalSeconds);
                deltaSeconds = elapsed > 0 && elapsed <= maxGap ? elapsed : 0;
            }

            long sequence = Interlocked.Increment(ref _sequence);
            ProcessSnapshot snapshot = _pool.Rent(sequence, nowUnixMs, nowMonotonicMs, Math.Max(batch.Processes.Length, 64));
            try
            {
                int rowCount = _tracker.BuildColumns(batch, gpu, network, _metadata?.Snapshot(), deltaSeconds, snapshot.Columns, workUnit);
                snapshot.SetCount(rowCount);
                _lastSuccessTimestamp = startTimestamp;

                CpuSystemMetrics cpu = batch.Cpu with
                {
                    ProcessCount = rowCount,
                    ThreadCount = SumThreads(snapshot.Columns, rowCount),
                    HandleCount = SumHandles(snapshot.Columns, rowCount),
                };

                var system = new SystemMetrics
                {
                    Cpu = cpu,
                    Memory = batch.Memory,
                    Disks = disks ?? Array.Empty<DiskDeviceMetrics>(),
                    NetworkAdapters = adapters ?? Array.Empty<NetworkAdapterMetrics>(),
                    Gpus = gpu?.Adapters ?? Array.Empty<GpuAdapterMetrics>(),
                    Npu = gpu?.Npu ?? NpuMetrics.Unavailable,
                    Battery = battery ?? BatteryMetrics.Unavailable,
                };

                snapshot.System = system;
                snapshot.Sources = _health.SnapshotAll();
                _metadata?.RequestPrefetch(snapshot.Columns, rowCount);
                _store.Publish(snapshot);
                try
                {
                    SnapshotPublished?.Invoke(snapshot);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Observers (history, diagnosis) must never break the sampling loop.
                }
            }
            catch
            {
                snapshot.Release();
                throw;
            }

            _meters.SnapshotMs.Add(ElapsedMs(startTimestamp));
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gate.Dispose();
    }

    private Task<SourceRead<T>> ReadAsync<T>(
        string sourceName,
        Func<CancellationToken, ValueTask<Result<T>>> read,
        long nowUnixMs,
        CancellationToken cancellationToken)
    {
        if (!_health.ShouldAttempt(sourceName, nowUnixMs))
        {
            return Task.FromResult(new SourceRead<T>(default, false));
        }

        // Sources are independent and several of the Windows adapters do synchronous
        // kernel/PDH work inside ReadAsync. Fan them out on dedicated threads so one slow
        // source does not add serially to the first-sample latency.
        return DedicatedAsync.RunAsync(() => ReadCoreAsync(sourceName, read, nowUnixMs, cancellationToken).GetAwaiter().GetResult());
    }

    private async Task<SourceRead<T>> ReadCoreAsync<T>(
        string sourceName,
        Func<CancellationToken, ValueTask<Result<T>>> read,
        long nowUnixMs,
        CancellationToken cancellationToken)
    {
        long sourceStart = _timeProvider.GetTimestamp();
        CancellationTokenSource? budgetCts = null;
        CancellationTokenSource? linkedCts = null;
        try
        {
            CancellationToken readToken = cancellationToken;
            if (!_synchronousSources.ContainsKey(sourceName))
            {
                // Most Windows adapters complete synchronously. Allocate the budget link only until
                // a source proves synchronous; async sources keep a cancellable budget token.
                budgetCts = new CancellationTokenSource();
                linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budgetCts.Token);
                readToken = linkedCts.Token;
            }

            ValueTask<Result<T>> pending = read(readToken);
            Result<T> result;
            if (pending.IsCompletedSuccessfully)
            {
                _synchronousSources.TryAdd(sourceName, 0);
                result = pending.Result;
            }
            else
            {
                _synchronousSources.TryRemove(sourceName, out _);
                try
                {
                    result = await pending.AsTask()
                        .WaitAsync(TimeSpan.FromMilliseconds(_options.SourceBudgetMs), _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    budgetCts?.Cancel();
                    throw;
                }
            }

            _meters.SourceMs.Add(ElapsedMs(sourceStart));
            if (result.IsSuccess)
            {
                _health.RecordSuccess(sourceName, nowUnixMs);
                return new SourceRead<T>(result.Value, true);
            }

            _health.RecordFailure(sourceName, nowUnixMs, result.Error?.Message);
            return new SourceRead<T>(default, false);
        }
        catch (Exception ex) when ((ex is TimeoutException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            _meters.SourceMs.Add(ElapsedMs(sourceStart));
            _health.RecordFailure(sourceName, nowUnixMs, "timeout");
            return new SourceRead<T>(default, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _meters.SourceMs.Add(ElapsedMs(sourceStart));
            _health.RecordFailure(sourceName, nowUnixMs, ex.GetType().Name);
            return new SourceRead<T>(default, false);
        }
        finally
        {
            linkedCts?.Dispose();
            budgetCts?.Dispose();
        }
    }

    private double ElapsedMs(long startTimestamp) =>
        _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;

    private static int SumThreads(ProcessColumns columns, int count)
    {
        int sum = 0;
        int[] values = columns.ThreadCounts;
        for (int i = 0; i < count; i++)
        {
            sum += values[i];
        }

        return sum;
    }

    private static int SumHandles(ProcessColumns columns, int count)
    {
        int sum = 0;
        int[] values = columns.HandleCounts;
        for (int i = 0; i < count; i++)
        {
            sum += values[i];
        }

        return sum;
    }

    private static int ClampIntervalMs(double seconds) =>
        (int)Math.Clamp(Math.Round(seconds * 1000d, MidpointRounding.AwayFromZero), MinIntervalMs, MaxIntervalMs);

    private readonly record struct SourceRead<T>(T? Value, bool Success);
}
