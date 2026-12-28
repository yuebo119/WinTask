using System;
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
    public const string Bluetooth = "bluetooth";
}

public sealed record SamplingOptions
{
    public double ForegroundIntervalSeconds { get; init; } = 1;

    public double BackgroundIntervalSeconds { get; init; } = 5;

    /// <summary>
    /// Legacy internal test/rollback field. New scheduling derives source budget and publish cutoff
    /// from the interval formula; this value can only tighten a source budget in tests, never raise
    /// it back to the old 2000 ms global timeout. Not exposed through UI settings.
    /// </summary>
    public double SourceBudgetMs { get; init; } = 2000;

    public int PoolCapacity { get; init; } = 8;

    /// <summary>Coalescing window for late-result supplementary publication (plan §3.1.4/RT-05).</summary>
    public int SupplementaryPublishDelayMs { get; init; } = 50;
}

public sealed record SamplingSources(
    IProcessSnapshotSource ProcessSnapshot,
    IGpuSource? Gpu = null,
    IDiskSource? Disk = null,
    INetworkSource? Network = null,
    IPerProcessNetworkSource? PerProcessNetwork = null,
    IBatterySource? Battery = null,
    IWorkUnitOwnershipSource? WorkUnit = null,
    IBluetoothSource? Bluetooth = null);

/// <summary>
/// Owns the fixed-cadence sampling loop (foreground 1 s / background 5 s), per-source budgets and
/// publish cutoff, resident per-source workers with a single-flight mailbox, and barrier-free
/// latest-value snapshot publication (optimization plan §3.1 / RT-01～RT-08).
/// </summary>
public sealed class SamplingCoordinator : IDisposable
{
    private const int MinIntervalMs = 250;
    private const int MaxIntervalMs = 60_000;
    private const double MaxSourceBudgetMs = 300;
    private const double MaxPublishCutoffMs = 400;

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
    private readonly SemaphoreSlim _publishGate = new(1, 1);
    private readonly Lock _sync = new();
    private TaskCompletionSource<bool> _scheduleSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<ISourceWorker> _workers = [];
    private readonly List<SourceMeter> _workerMeters = [];
    private readonly List<ISourceWorker> _triggerBuffer = [];
    private readonly List<ISourceWorker> _waitBuffer = [];
    private readonly long[] _timeoutRecordedTicks;
    private readonly SourceSlot[] _slotBuffer;
    private readonly Lock _notifyGate = new();
    private readonly Queue<NotifyItem> _notifyQueue = new();
    private readonly AutoResetEvent _notifySignal = new(false);
    private Thread? _notifyThread;
    private bool _notifyStopped;
    private const int NotifyQueueCapacity = 64;
    private readonly long[] _publishedSequences;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly SourceWorker<RawProcessBatch> _ntWorker;
    private readonly SourceWorker<GpuBatch>? _gpuWorker;
    private readonly SourceWorker<IReadOnlyList<DiskDeviceMetrics>>? _diskWorker;
    private readonly SourceWorker<IReadOnlyList<NetworkAdapterMetrics>>? _networkWorker;
    private readonly SourceWorker<PerProcessNetworkBatch>? _etwWorker;
    private readonly SourceWorker<BatteryMetrics>? _batteryWorker;
    private readonly SourceWorker<WorkUnitOwnershipBatch>? _workUnitWorker;

    // Reference to the latest real NT snapshot; stale replay and supplementary publishes share its
    // immutable NT-derived columns and own only overlay blocks instead of copying every column.
    private ProcessSnapshot? _baseSnapshot;
    private int _baseCount;
    private CpuSystemMetrics _baseCpu = CpuSystemMetrics.Unavailable;
    private MemorySystemMetrics _baseMemory = MemorySystemMetrics.Unavailable;
    private long _baseNtSequence;
    private long _baseNtSampledAtUnixMs;
    private double _baseNtCompletedMonotonicMs;
    private bool _hasBaseNt;
    private bool _ntWasFreshLastTick;
    private bool _resetNtBaseline = true;

    private readonly Lock _versionGate = new();
    private readonly AutoResetEvent _versionSignal = new(false);
    private readonly Queue<TaskCompletionSource> _versionBarriers = new();
    private Thread? _versionThread;
    private long _pendingVersionSequence;
    private bool _versionStopped;
    private long _versionDispatched;
    private long _versionCoalesced;

    private long _sequence;
    private long _tickSequence;
    private long _activeTick;
    private long _lastRegularTick;
    private long _supplementaryPublishedTick;
    private TickWaiter? _waiter;
    private bool _supplementaryScheduled;
    private bool _workersStarted;
    private int _foregroundIntervalMs;
    private int _backgroundIntervalMs;
    private int _paused;
    private int _foreground = 1;
    private int _resetOnResume;
    private volatile bool _disposed;
    private int _disposeRequested;
    private int _activeOperations;
    private readonly ManualResetEventSlim _operationsIdle = new(true);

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

        _ntWorker = Register(SourceNames.NtSnapshot, _sources.ProcessSnapshot.ReadAsync, _sources.ProcessSnapshot as IRateBaselineSource)!;
        _gpuWorker = _sources.Gpu is null ? null : Register(SourceNames.Gpu, _sources.Gpu.ReadAsync, _sources.Gpu as IRateBaselineSource);
        _diskWorker = _sources.Disk is null ? null : Register(SourceNames.Disk, _sources.Disk.ReadAsync, _sources.Disk as IRateBaselineSource);
        _networkWorker = _sources.Network is null ? null : Register(SourceNames.Network, _sources.Network.ReadAsync, _sources.Network as IRateBaselineSource);
        _etwWorker = _sources.PerProcessNetwork is null ? null : Register(SourceNames.EtwNetwork, _sources.PerProcessNetwork.ReadAsync, _sources.PerProcessNetwork as IRateBaselineSource);
        _batteryWorker = _sources.Battery is null ? null : Register(SourceNames.Battery, _sources.Battery.ReadAsync, null);
        _workUnitWorker = _sources.WorkUnit is null ? null : Register(SourceNames.WorkUnit, _sources.WorkUnit.ReadAsync, null);
        _slotBuffer = new SourceSlot[_workers.Count];
        _publishedSequences = new long[_workers.Count];
        _timeoutRecordedTicks = new long[_workers.Count];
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

    public ProcessMetricsTracker MetricsTracker => _tracker;

    /// <summary>Diagnostics-only view of sampling threads for real GUI memory attribution probes.</summary>
    public SamplingThreadDiagnostics GetThreadDiagnostics()
    {
        bool notifyAlive;
        lock (_notifyGate)
        {
            notifyAlive = _notifyThread is not null && _notifyThread.IsAlive;
        }

        string[] names = new string[_workers.Count];
        for (int i = 0; i < _workers.Count; i++)
        {
            names[i] = _workers[i].Name;
        }

        return new SamplingThreadDiagnostics(
            _workers.Count,
            _workersStarted ? _workers.Count : 0,
            notifyAlive,
            names);
    }

    /// <summary>Source budget formula: min(interval × 40%, 300 ms).</summary>
    public static double SourceBudgetMsForInterval(int intervalMilliseconds) =>
        Math.Min(Math.Max(0, intervalMilliseconds) * 0.4d, MaxSourceBudgetMs);

    /// <summary>Publish cutoff formula: min(interval × 50%, 400 ms).</summary>
    public static double PublishCutoffMsForInterval(int intervalMilliseconds) =>
        Math.Min(Math.Max(0, intervalMilliseconds) * 0.5d, MaxPublishCutoffMs);

    public void SetPaused(bool paused)
    {
        int previous = Interlocked.Exchange(ref _paused, paused ? 1 : 0);
        if (!paused && previous == 1)
        {
            // Resume aligns to the next deadline and resets rate baselines; missed pause ticks are
            // never replayed.
            Volatile.Write(ref _resetOnResume, 1);
            SignalScheduleChange();
        }
    }

    /// <summary>
    /// Raised right after a snapshot is published. Handlers must return quickly and must not
    /// block or acquire leases; history/observer work is enqueued to background threads.
    /// </summary>
    public event Action<ProcessSnapshot>? SnapshotPublished;

    /// <summary>
    /// UI-focused latest-version channel: carries only the snapshot sequence number, coalesces
    /// intermediate publishes to the newest pending sequence, and never retains a snapshot lease.
    /// </summary>
    public event Action<long>? SnapshotVersionPublished;

    /// <summary>Diagnostics: latest-version notifications actually dispatched on the UI channel.</summary>
    public long VersionNotificationDispatched => Interlocked.Read(ref _versionDispatched);

    /// <summary>Diagnostics: publishes coalesced away while a slow UI handler was busy.</summary>
    public long VersionNotificationCoalesced => Interlocked.Read(ref _versionCoalesced);

    public void SetForeground(bool foreground)
    {
        int previous = Interlocked.Exchange(ref _foreground, foreground ? 1 : 0);
        if (foreground && previous == 0)
        {
            // Becoming visible again wakes the loop so the next tick follows the realtime cadence
            // immediately instead of waiting out the remaining background interval.
            SignalScheduleChange();
        }
    }

    public void SetForegroundInterval(double seconds)
    {
        int next = ClampIntervalMs(seconds);
        if (Interlocked.Exchange(ref _foregroundIntervalMs, next) != next)
        {
            SignalScheduleChange();
        }
    }

    public void SetBackgroundInterval(double seconds)
    {
        int next = ClampIntervalMs(seconds);
        if (Interlocked.Exchange(ref _backgroundIntervalMs, next) != next && !IsForeground)
        {
            SignalScheduleChange();
        }
    }

    private void SignalScheduleChange()
    {
        TaskCompletionSource<bool> signal;
        lock (_sync)
        {
            signal = _scheduleSignal;
            _scheduleSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult(true);
    }

    public IReadOnlyList<SourceHealth> GetSourceHealth() => _health.SnapshotAll();

    /// <summary>
    /// Sampling loop with a fixed monotonic deadline grid: each tick starts on the interval
    /// boundary; missed ticks are skipped (never replayed or catch-up burst) and recorded in meters.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!TryEnterOperation())
        {
            throw new ObjectDisposedException(nameof(SamplingCoordinator));
        }

        try
        {
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
            CancellationToken loopToken = linkedCts.Token;
            long nextDue = _timeProvider.GetTimestamp();
            bool wasPaused = IsPaused;
            while (!loopToken.IsCancellationRequested)
            {
                bool paused = IsPaused;
                if (wasPaused && !paused)
                {
                    nextDue = _timeProvider.GetTimestamp();
                }

                wasPaused = paused;
                long dueBefore = nextDue;
                long frequency = _timeProvider.TimestampFrequency;
                bool sampledThisLoop = false;
                if (!paused)
                {
                    long sampleStart = _timeProvider.GetTimestamp();
                    double startSlipMs = frequency > 0 ? (sampleStart - dueBefore) * 1000d / frequency : 0d;
                    if (startSlipMs > 0.5d)
                    {
                        _meters.TickSlipMs.Add(startSlipMs);
                    }

                    try
                    {
                        await SampleOnceAsync(loopToken).ConfigureAwait(false);
                        sampledThisLoop = true;
                    }
                    catch (OperationCanceledException) when (loopToken.IsCancellationRequested)
                    {
                        break;
                    }
                }

                long now = _timeProvider.GetTimestamp();
                Task scheduleSignal;
                lock (_sync)
                {
                    // Capture the wake signal before reading the cadence that the wait is based on,
                    // so foreground/interval/pause changes can never be missed between the read and wait.
                    scheduleSignal = _scheduleSignal.Task;
                }

                int intervalMs = IntervalMilliseconds;
                (nextDue, TimeSpan delay) = PlanNextTick(nextDue, now, intervalMs, frequency);
                if (sampledThisLoop && frequency > 0)
                {
                    long intervalTicks = (long)(intervalMs * (frequency / 1000d));
                    if (intervalTicks > 0 && now - dueBefore >= intervalTicks)
                    {
                        // The tick overran its interval: record the missed global tick and resynchronize
                        // immediately without a catch-up burst of samples. Per-source dropped ticks are
                        // only recorded where a source is actually skipped at trigger selection, so an
                        // overrun tick is never double-counted as source drops.
                        _meters.RecordDroppedTick();
                    }
                }

                if (delay <= TimeSpan.Zero)
                {
                    continue;
                }

                try
                {
                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(loopToken);
                    Task delayTask = Task.Delay(delay, _timeProvider, delayCts.Token);
                    Task completed = await Task.WhenAny(delayTask, scheduleSignal).ConfigureAwait(false);
                    if (ReferenceEquals(completed, scheduleSignal))
                    {
                        // Foreground/interval/resume changed while sleeping: realign to now so the loop
                        // samples immediately on the new cadence instead of waiting out the old delay.
                        delayCts.Cancel();
                        nextDue = _timeProvider.GetTimestamp();
                        continue;
                    }

                    await delayTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        finally
        {
            ExitOperation();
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
        if (!TryEnterOperation())
        {
            throw new ObjectDisposedException(nameof(SamplingCoordinator));
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeCts.Token);
        CancellationToken operationToken = linkedCts.Token;
        try
        {
            await _gate.WaitAsync(operationToken).ConfigureAwait(false);
            try
            {
                return await SampleOnceCoreAsync(operationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            ExitOperation();
        }
    }

    private async Task<bool> SampleOnceCoreAsync(CancellationToken cancellationToken)
    {
        {
            long allocMark = GC.GetAllocatedBytesForCurrentThread();
            int allocThread = Environment.CurrentManagedThreadId;
            EnsureWorkersStarted();
            long nowUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
            long tickStartTs = _timeProvider.GetTimestamp();
            long tickStartMonotonicMs = (long)Math.Round(ToMonotonicMs(tickStartTs));
            long tick = Interlocked.Increment(ref _tickSequence);

            if (Interlocked.Exchange(ref _resetOnResume, 0) == 1)
            {
                ResetAllBaselines();
            }

            int intervalMs = IntervalMilliseconds;
            double budgetMs = EffectiveSourceBudgetMs(intervalMs);
            double cutoffMs = PublishCutoffMsForInterval(intervalMs);

            _triggerBuffer.Clear();
            _waitBuffer.Clear();
            for (int i = 0; i < _workers.Count; i++)
            {
                ISourceWorker worker = _workers[i];
                bool attemptDue = _health.ShouldAttempt(worker.Name, nowUnixMs, tickStartMonotonicMs);
                bool busy = worker.IsBusy;
                if (!attemptDue)
                {
                    _workerMeters[i].RecordDroppedTick();
                    if (busy)
                    {
                        // Keep the single-flight mailbox coalescing alive for an in-flight worker;
                        // triggering only updates its pending slot and never starts a parallel call.
                        _triggerBuffer.Add(worker);
                    }

                    continue;
                }

                _triggerBuffer.Add(worker);
                if (busy)
                {
                    // The source is still single-flight in a previous attempt: do not block this tick's
                    // wait set on it; record this tick as over-budget/timeout and keep its pending trigger.
                    RecordTimeoutForTick(worker, tick, nowUnixMs, tickStartMonotonicMs);
                }
                else
                {
                    _waitBuffer.Add(worker);
                }
            }

            var waiter = new TickWaiter();
            waiter.Remaining = _waitBuffer.Count;
            lock (_sync)
            {
                _activeTick = tick;
                _waiter = waiter;
                if (waiter.Remaining == 0)
                {
                    waiter.Completion.TrySetResult();
                }
            }

            for (int i = 0; i < _triggerBuffer.Count; i++)
            {
                _triggerBuffer[i].Trigger(tick, budgetMs, tickStartMonotonicMs, cutoffMs);
            }

            AddSameThreadAllocations(ref allocMark, ref allocThread);

            if (_waitBuffer.Count > 0)
            {
                long waitStart = _timeProvider.GetTimestamp();
                bool timedOut = false;
                try
                {
                    await waiter.Completion.Task
                        .WaitAsync(TimeSpan.FromMilliseconds(cutoffMs), _timeProvider, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // Cutoff reached: publish the latest real value of every source and mark
                    // unfinished sources timeout/stale; their workers keep running single-flight.
                    timedOut = true;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    lock (_sync)
                    {
                        if (ReferenceEquals(_waiter, waiter))
                        {
                            _waiter = null;
                            _activeTick = 0;
                        }
                    }

                    throw;
                }

                if (timedOut)
                {
                    long timeoutUnixMs = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                    long timeoutMonotonicMs = (long)Math.Round(ToMonotonicMs(_timeProvider.GetTimestamp()));
                    for (int i = 0; i < _waitBuffer.Count; i++)
                    {
                        ISourceWorker worker = _waitBuffer[i];
                        SourceSlot slot = worker.Latest;
                        if (slot.FreshTickSequence != tick && slot.LastAttemptTickSequence != tick)
                        {
                            RecordTimeoutForTick(worker, tick, timeoutUnixMs, timeoutMonotonicMs);
                        }
                    }
                }

                _meters.SourceWaitMs.Add(ElapsedMs(waitStart));
            }

            // Continuation may run on a different thread than the trigger phase; start a fresh
            // thread-local allocation measurement so bytes from another thread are never mixed in.
            allocMark = GC.GetAllocatedBytesForCurrentThread();
            allocThread = Environment.CurrentManagedThreadId;

            lock (_sync)
            {
                if (ReferenceEquals(_waiter, waiter))
                {
                    _waiter = null;
                    _activeTick = 0;
                }
            }

            // Sources that did not finish this tick reset their rate baseline before the next attempt.
            for (int i = 0; i < _triggerBuffer.Count; i++)
            {
                ISourceWorker worker = _triggerBuffer[i];
                SourceSlot slot = worker.Latest;
                if (slot.FreshTickSequence != tick && slot.LastAttemptTickSequence != tick)
                {
                    worker.RequestBaselineReset();
                }
            }

            // Serialize snapshot composition with late-result supplementary publishes.
            await _publishGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            ProcessSnapshot? publishedSnapshot = null;
            bool notifyOwned = false;
            try
            {
                publishedSnapshot = PublishSnapshot(tick, supplementary: false, freshTick: tick);
                if (publishedSnapshot is not null && HasSnapshotSubscribers)
                {
                    // AddRef while the publish gate still protects the snapshot from pool reuse;
                    // the notification pump takes ownership of this reference.
                    publishedSnapshot.AddRef();
                    notifyOwned = true;
                }
            }
            finally
            {
                _publishGate.Release();
            }

            AddSameThreadAllocations(ref allocMark, ref allocThread);
            _meters.SnapshotMs.Add(ElapsedMs(tickStartTs));
            if (publishedSnapshot is not null)
            {
                NotifyVersionPublished(publishedSnapshot.Sequence);
                if (notifyOwned)
                {
                    NotifySnapshotPublished(publishedSnapshot);
                }

                return true;
            }

            return false;
        }
    }

    private void AddSameThreadAllocations(ref long mark, ref int threadId)
    {
        long current = GC.GetAllocatedBytesForCurrentThread();
        if (Environment.CurrentManagedThreadId != threadId)
        {
            _meters.RecordAllocationSampleSkipped();
            mark = current;
            threadId = Environment.CurrentManagedThreadId;
            return;
        }

        long delta = current - mark;
        if (delta < 0)
        {
            _meters.RecordAllocationSampleSkipped();
        }
        else if (delta > 0)
        {
            _meters.AddSamplingAllocated(delta);
        }

        mark = current;
    }

    private bool TryEnterOperation()
    {
        if (_disposed)
        {
            return false;
        }

        Interlocked.Increment(ref _activeOperations);
        if (_disposed)
        {
            ExitOperation();
            return false;
        }

        _operationsIdle.Reset();
        return true;
    }

    private void ExitOperation()
    {
        if (Interlocked.Decrement(ref _activeOperations) == 0)
        {
            _operationsIdle.Set();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeRequested, 1) != 0)
        {
            return;
        }

        _disposed = true;
        try
        {
            _disposeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        Thread? versionThread;
        List<TaskCompletionSource> versionBarriers;
        lock (_versionGate)
        {
            _versionStopped = true;
            versionThread = _versionThread;
            versionBarriers = new List<TaskCompletionSource>(_versionBarriers);
            _versionBarriers.Clear();
        }

        _versionSignal.Set();
        for (int i = 0; i < versionBarriers.Count; i++)
        {
            versionBarriers[i].TrySetResult();
        }

        if (versionThread is not null && versionThread.IsAlive && versionThread != Thread.CurrentThread)
        {
            versionThread.Join(500);
        }

        Thread? notifyThread;
        var pendingNotifications = new List<NotifyItem>();
        lock (_notifyGate)
        {
            _notifyStopped = true;
            while (_notifyQueue.Count > 0)
            {
                pendingNotifications.Add(_notifyQueue.Dequeue());
            }

            notifyThread = _notifyThread;
        }

        _notifySignal.Set();
        for (int i = 0; i < pendingNotifications.Count; i++)
        {
            NotifyItem item = pendingNotifications[i];
            item.Snapshot?.Release();
            item.Barrier?.TrySetResult();
        }

        if (notifyThread is not null && notifyThread.IsAlive && notifyThread != Thread.CurrentThread)
        {
            notifyThread.Join(500);
        }

        // Stop every source worker in parallel: a blocked native call in one source must not delay
        // signalling the others, and the total shutdown wait stays bounded.
        for (int i = 0; i < _workers.Count; i++)
        {
            _workers[i].RequestStop();
        }

        long shutdownStart = System.Diagnostics.Stopwatch.GetTimestamp();
        const double MaxWorkerShutdownMs = 500d;
        for (int i = 0; i < _workers.Count; i++)
        {
            double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(shutdownStart).TotalMilliseconds;
            int remaining = (int)Math.Max(0d, MaxWorkerShutdownMs - elapsed);
            _workers[i].WaitForExit(remaining);
            _workers[i].Dispose();
        }

        if (notifyThread is null || !notifyThread.IsAlive)
        {
            _notifySignal.Dispose();
        }

        if (versionThread is null || !versionThread.IsAlive)
        {
            _versionSignal.Dispose();
        }

        // Cancellation above lets active RunAsync/SampleOnce calls leave their waits. Wait for
        // them before disposing gates/CTS so no in-flight continuation can observe an
        // ObjectDisposedException; if a malicious source still holds an operation, leave the
        // synchronization objects alive rather than tearing them down underneath it.
        bool operationsIdle = _operationsIdle.Wait(TimeSpan.FromSeconds(1));
        ReleaseBaseSnapshot();
        if (operationsIdle)
        {
            _disposeCts.Dispose();
            _publishGate.Dispose();
            _gate.Dispose();
        }
    }

    private double EffectiveSourceBudgetMs(int intervalMs)
    {
        double formula = SourceBudgetMsForInterval(intervalMs);
        double legacy = _options.SourceBudgetMs;
        // Legacy test/rollback value may only tighten the budget; it can never restore a global
        // 2000 ms wait that exceeds the tick interval.
        return legacy > 0 && legacy < formula ? legacy : formula;
    }

    private SourceWorker<T>? Register<T>(
        string name,
        Func<CancellationToken, ValueTask<Result<T>>> read,
        IRateBaselineSource? baseline)
        where T : class
    {
        int index = _workers.Count;
        SourceMeter meter = _meters.GetSourceMeter(name);
        var worker = new SourceWorker<T>(index, name, read, baseline, _timeProvider, meter, OnSourceCompleted);
        _workers.Add(worker);
        _workerMeters.Add(meter);
        return worker;
    }

    private void EnsureWorkersStarted()
    {
        if (_workersStarted)
        {
            return;
        }

        _workersStarted = true;
        for (int i = 0; i < _workers.Count; i++)
        {
            _workers[i].Start();
        }
    }

    private void ResetAllBaselines()
    {
        _tracker.ResetBaseline();
        _resetNtBaseline = true;
        _ntWasFreshLastTick = false;
        for (int i = 0; i < _workers.Count; i++)
        {
            _workers[i].RequestBaselineReset();
        }
    }

    private void OnSourceCompleted(ISourceWorker worker, SourceCompletion completion)
    {
        SourceMeter meter = _workerMeters[worker.Index];
        _meters.SourceMs.Add(completion.ElapsedMs);
        _meters.SourceQueueLagMs.Add(completion.StartLagMs);
        if (!completion.Success)
        {
            meter.RecordFailure();
        }

        if (completion.Success)
        {
            _health.RecordSuccess(worker.Name, completion.CompletedUnixMs, completion.CompletedMonotonicMs);
        }
        else if (Interlocked.Read(ref _timeoutRecordedTicks[worker.Index]) != completion.TickSequence)
        {
            // A cutoff/busy timeout already updated health for this tick; avoid double-counting the
            // completion failure while still recording the source failure below.
            _health.RecordFailure(
                worker.Name,
                completion.CompletedUnixMs,
                completion.ErrorDetail ?? completion.ErrorCode ?? "failed",
                completion.CompletedMonotonicMs);
        }

        bool scheduleSupplementary = false;
        lock (_sync)
        {
            if (_waiter is not null && completion.TickSequence == _activeTick)
            {
                _waiter.Remaining--;
                if (_waiter.Remaining <= 0)
                {
                    _waiter.Completion.TrySetResult();
                }
            }

            if (completion.Success
                && completion.TickSequence <= _lastRegularTick
                && completion.Slot.Sequence > _publishedSequences[worker.Index])
            {
                scheduleSupplementary = true;
            }
        }

        if (scheduleSupplementary)
        {
            ScheduleSupplementary();
        }
    }

    private bool HasNewerSourceSequencesLocked()
    {
        for (int i = 0; i < _workers.Count; i++)
        {
            if (_workers[i].Latest.Sequence > _publishedSequences[i])
            {
                return true;
            }
        }

        return false;
    }

    private void RecordTimeoutForTick(ISourceWorker worker, long tick, long nowUnixMs, long nowMonotonicMs)
    {
        if (Interlocked.Read(ref _timeoutRecordedTicks[worker.Index]) == tick)
        {
            return;
        }

        Interlocked.Exchange(ref _timeoutRecordedTicks[worker.Index], tick);
        _health.RecordFailure(worker.Name, nowUnixMs, "timeout", nowMonotonicMs);
    }

    private void ScheduleSupplementary()
    {
        lock (_sync)
        {
            if (_supplementaryScheduled || _disposed)
            {
                return;
            }

            _supplementaryScheduled = true;
            _supplementaryPublishedTick = _lastRegularTick;
        }

        _meters.RecordLatePublish();
        _ = RunSupplementaryAsync();
    }

    private async Task RunSupplementaryAsync()
    {
        bool publishedAny = false;
        try
        {
            int delayMs = Math.Max(0, _options.SupplementaryPublishDelayMs);
            if (delayMs > 0)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delayMs), _timeProvider, _disposeCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            await _publishGate.WaitAsync(_disposeCts.Token).ConfigureAwait(false);
            ProcessSnapshot? publishedSnapshot = null;
            bool notifyOwned = false;
            try
            {
                long tick;
                lock (_sync)
                {
                    tick = _supplementaryPublishedTick;
                    if (_lastRegularTick != tick || _disposed)
                    {
                        // A newer regular tick already captured the latest slots.
                        return;
                    }
                }

                _meters.RecordSupplementaryPublish();
                publishedSnapshot = PublishSnapshot(tick, supplementary: true, freshTick: tick);
                publishedAny = publishedSnapshot is not null;
                if (publishedSnapshot is not null && HasSnapshotSubscribers)
                {
                    publishedSnapshot.AddRef();
                    notifyOwned = true;
                }
            }
            finally
            {
                _publishGate.Release();
            }

            if (publishedSnapshot is not null)
            {
                NotifyVersionPublished(publishedSnapshot.Sequence);
                if (notifyOwned)
                {
                    NotifySnapshotPublished(publishedSnapshot);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Supplementary publish failures must never break sampling.
        }
        finally
        {
            bool reschedule = false;
            lock (_sync)
            {
                _supplementaryScheduled = false;
                // Only reschedule when this attempt actually published newer data; otherwise a
                // missing base NT snapshot or rejected capture would spin a supplementary loop.
                if (publishedAny && !_disposed && HasNewerSourceSequencesLocked())
                {
                    reschedule = true;
                }
            }

            if (reschedule)
            {
                ScheduleSupplementary();
            }
        }
    }

    private ProcessSnapshot? PublishSnapshot(long tick, bool supplementary, long freshTick)
    {
        double nowMonotonicMs = ToMonotonicMs(_timeProvider.GetTimestamp());
        SourceRefreshPolicy policy = SourceRefreshPolicy.ForInterval(IntervalMilliseconds);
        int workerCount = _workers.Count;
        // Capture every worker's latest slot exactly once into an immutable bundle: states, values,
        // sequence bookkeeping and the snapshot must all describe the same sampling instant even
        // when a worker completes concurrently.
        for (int i = 0; i < workerCount; i++)
        {
            _slotBuffer[i] = _workers[i].Latest;
        }

        var states = new SourceSnapshotState[workerCount];
        for (int i = 0; i < workerCount; i++)
        {
            states[i] = BuildState(_workers[i].Name, _slotBuffer[i], freshTick, supplementary, _publishedSequences[i], nowMonotonicMs, policy);
        }

        if (!supplementary)
        {
            for (int i = 0; i < workerCount; i++)
            {
                SourceMeter meter = _workerMeters[i];
                meter.RecordFreshAge(states[i].AgeMs);
                if (states[i].Status == SourceFreshness.Stale)
                {
                    meter.RecordStaleSample();
                }
            }
        }

        SourceSlot ntSlot = _slotBuffer[_ntWorker.Index];
        SourceSnapshotState ntState = states[_ntWorker.Index];
        bool ntFresh = ntState.Status == SourceFreshness.Fresh;
        bool ntFailed = !ntSlot.HasValue || !ntSlot.LastAttemptSucceeded;
        bool canReplayBase = !ntFresh && !ntFailed && _hasBaseNt && ntState.Status != SourceFreshness.Unavailable;

        if (!ntFresh && !canReplayBase)
        {
            // Process skeleton failed or exceeded its unavailable window: keep the last published
            // snapshot and reset the tracker baseline for the recovery sample.
            _tracker.ResetBaseline();
            _resetNtBaseline = true;
            _ntWasFreshLastTick = false;
            return null;
        }

        SourceSlot gpuSlot = _gpuWorker is null ? EmptySlot(SourceNames.Gpu) : _slotBuffer[_gpuWorker.Index];
        SourceSlot diskSlot = _diskWorker is null ? EmptySlot(SourceNames.Disk) : _slotBuffer[_diskWorker.Index];
        SourceSlot networkSlot = _networkWorker is null ? EmptySlot(SourceNames.Network) : _slotBuffer[_networkWorker.Index];
        SourceSlot etwSlot = _etwWorker is null ? EmptySlot(SourceNames.EtwNetwork) : _slotBuffer[_etwWorker.Index];
        SourceSlot batterySlot = _batteryWorker is null ? EmptySlot(SourceNames.Battery) : _slotBuffer[_batteryWorker.Index];
        SourceSlot workUnitSlot = _workUnitWorker is null ? EmptySlot(SourceNames.WorkUnit) : _slotBuffer[_workUnitWorker.Index];

        GpuBatch? gpu = UsableValue<GpuBatch>(gpuSlot, StateOf(states, _gpuWorker));
        IReadOnlyList<DiskDeviceMetrics>? disks = UsableValue<IReadOnlyList<DiskDeviceMetrics>>(diskSlot, StateOf(states, _diskWorker));
        IReadOnlyList<NetworkAdapterMetrics>? adapters = UsableValue<IReadOnlyList<NetworkAdapterMetrics>>(networkSlot, StateOf(states, _networkWorker));
        PerProcessNetworkBatch? etw = UsableValue<PerProcessNetworkBatch>(etwSlot, StateOf(states, _etwWorker));
        BatteryMetrics? battery = UsableValue<BatteryMetrics>(batterySlot, StateOf(states, _batteryWorker));
        // Ownership is identity-critical: a failed/unavailable attempt falls back to each host's
        // own identity instead of replaying a stale mapping (ADR-0050 / WorkUnit fallback contract).
        // Ownership is identity-critical: only a Fresh slot from this sampling instant may map
        // processes to hosts; stale/in-flight/failed slots fall back to each host's own identity.
        SourceFreshness workUnitFreshness = StateOf(states, _workUnitWorker)?.Status ?? SourceFreshness.Unavailable;
        WorkUnitOwnershipBatch? workUnit = workUnitSlot.HasValue
            && workUnitSlot.LastAttemptSucceeded
            && workUnitFreshness == SourceFreshness.Fresh
            ? workUnitSlot.GetValue<WorkUnitOwnershipBatch>()
            : null;

        // Bluetooth is an on-demand TTL source outside the per-tick worker set: ReadAsync returns
        // the cached value or Unavailable immediately and never blocks the publish cutoff.
        BluetoothMetrics bluetooth = ReadBluetoothSnapshot();

        bool rebuildFromNt = ntFresh && (!supplementary || !_hasBaseNt || ntSlot.Sequence != _baseNtSequence);
        long sequence = Interlocked.Increment(ref _sequence);
        ProcessSnapshot snapshot;
        int rowCount;
        CpuSystemMetrics cpu;
        MemorySystemMetrics memory;
        if (rebuildFromNt)
        {
            RawProcessBatch ntBatch = ntSlot.GetValue<RawProcessBatch>()!;
            snapshot = _pool.Rent(
                sequence,
                ntSlot.SampledAtUnixMs,
                (long)Math.Round(ntSlot.SampledCompletedAtMonotonicMs),
                Math.Max(ntBatch.Count, 64));
            try
            {
                double deltaSeconds = ComputeNtDelta(ntSlot);
                long buildStart = _timeProvider.GetTimestamp();
                rowCount = _tracker.BuildColumns(
                    ntBatch,
                    gpu,
                    etw,
                    _metadata?.Snapshot(),
                    deltaSeconds,
                    snapshot.Columns,
                    workUnit,
                    gpuSlot.SampledAtUnixMs,
                    etwSlot.SampledAtUnixMs);
                _meters.BuildColumnsMs.Add(ElapsedMs(buildStart));
                snapshot.SetCount(rowCount);
                cpu = ntBatch.Cpu with
                {
                    // PID 0 is excluded at the column-build boundary, so rowCount is the real process count.
                    ProcessCount = rowCount,
                    ThreadCount = SumThreads(snapshot.Columns, rowCount),
                    HandleCount = SumHandles(snapshot.Columns, rowCount),
                };
                memory = ntBatch.Memory;
                snapshot.System = BuildSystemTimed(cpu, memory, gpu, disks, adapters, battery, bluetooth);
                snapshot.Sources = SnapshotHealthTimed();
                snapshot.SourceStates = states;

                ReplaceBaseSnapshot(snapshot);
                _baseCount = rowCount;
                _baseCpu = ntBatch.Cpu;
                _baseMemory = ntBatch.Memory;
                _baseNtSequence = ntSlot.Sequence;
                _baseNtSampledAtUnixMs = ntSlot.SampledAtUnixMs;
                _baseNtCompletedMonotonicMs = ntSlot.SampledCompletedAtMonotonicMs;
                _hasBaseNt = true;
                _ntWasFreshLastTick = true;
                _resetNtBaseline = false;
            }
            catch
            {
                snapshot.Release();
                throw;
            }
        }
        else
        {
            // Stale replay or late optional-source merge: share the immutable NT base columns and
            // rewrite only the overlay blocks (GPU/network/power/WorkUnit) without copying the whole table.
            ProcessSnapshot? baseSnapshot = AcquireBaseSnapshot();
            if (baseSnapshot is null)
            {
                return null;
            }

            try
            {
                snapshot = _pool.RentSharedOverlay(
                    sequence,
                    _baseNtSampledAtUnixMs,
                    (long)Math.Round(_baseNtCompletedMonotonicMs),
                    baseSnapshot,
                    _baseCount);
                _meters.RecordSharedOverlayPublish();
            }
            finally
            {
                baseSnapshot.Release();
            }

            try
            {
                snapshot.SetCount(_baseCount);
                long overlaysStart = _timeProvider.GetTimestamp();
                _tracker.ApplyOverlays(
                    snapshot.Columns,
                    _baseCount,
                    gpu,
                    etw,
                    workUnit,
                    gpuSlot.SampledAtUnixMs,
                    etwSlot.SampledAtUnixMs);
                _meters.ApplyOverlaysMs.Add(ElapsedMs(overlaysStart));
                rowCount = _baseCount;
                cpu = _baseCpu with
                {
                    ProcessCount = rowCount,
                    ThreadCount = SumThreads(snapshot.Columns, rowCount),
                    HandleCount = SumHandles(snapshot.Columns, rowCount),
                };
                memory = _baseMemory;
                snapshot.System = BuildSystemTimed(cpu, memory, gpu, disks, adapters, battery, bluetooth);
                snapshot.Sources = SnapshotHealthTimed();
                snapshot.SourceStates = states;
                if (!ntFresh)
                {
                    _tracker.ResetBaseline();
                    _resetNtBaseline = true;
                    _ntWasFreshLastTick = false;
                }
            }
            catch
            {
                snapshot.Release();
                throw;
            }
        }

        long publishStart = _timeProvider.GetTimestamp();
        double publishMonotonicMs = ToMonotonicMs(publishStart);
        snapshot.PublishMonotonicMs = (long)Math.Round(publishMonotonicMs);
        _meters.SampleToPublishMs.Add(Math.Max(0d, publishMonotonicMs - snapshot.TimestampMonotonicMs));
        _store.Publish(snapshot);
        _meters.PublishMs.Add(ElapsedMs(publishStart));

        // Sequence bookkeeping, the published marker and the late-arrival check commit together so
        // a completion in the capture→commit window cannot be missed or rescheduled infinitely.
        bool scheduleLate = false;
        lock (_sync)
        {
            for (int i = 0; i < workerCount; i++)
            {
                _publishedSequences[i] = _slotBuffer[i].Sequence;
            }

            if (!supplementary)
            {
                _lastRegularTick = tick;
            }

            if (!_disposed && !_supplementaryScheduled && HasNewerSourceSequencesLocked())
            {
                _supplementaryScheduled = true;
                _supplementaryPublishedTick = _lastRegularTick;
                scheduleLate = true;
            }
        }

        if (scheduleLate)
        {
            _meters.RecordLatePublish();
            _ = RunSupplementaryAsync();
        }

        if (_metadata is not null)
        {
            long prefetchStart = _timeProvider.GetTimestamp();
            _metadata.RequestPrefetch(snapshot.Columns, rowCount);
            _meters.MetadataPrefetchMs.Add(ElapsedMs(prefetchStart));
        }

        return snapshot;
    }

    private void ReplaceBaseSnapshot(ProcessSnapshot snapshot)
    {
        ProcessSnapshot? old = null;
        lock (_sync)
        {
            if (!_disposed)
            {
                snapshot.AddRef();
                old = _baseSnapshot;
                _baseSnapshot = snapshot;
            }
        }

        old?.Release();
    }

    private ProcessSnapshot? AcquireBaseSnapshot()
    {
        lock (_sync)
        {
            if (_disposed || _baseSnapshot is null)
            {
                return null;
            }

            _baseSnapshot.AddRef();
            return _baseSnapshot;
        }
    }

    private void ReleaseBaseSnapshot()
    {
        ProcessSnapshot? old;
        lock (_sync)
        {
            old = _baseSnapshot;
            _baseSnapshot = null;
        }

        old?.Release();
    }

    private SystemMetrics BuildSystemTimed(
        CpuSystemMetrics cpu,
        MemorySystemMetrics memory,
        GpuBatch? gpu,
        IReadOnlyList<DiskDeviceMetrics>? disks,
        IReadOnlyList<NetworkAdapterMetrics>? adapters,
        BatteryMetrics? battery,
        BluetoothMetrics bluetooth)
    {
        long start = _timeProvider.GetTimestamp();
        SystemMetrics system = BuildSystem(cpu, memory, gpu, disks, adapters, battery, bluetooth);
        _meters.BuildSystemMs.Add(ElapsedMs(start));
        return system;
    }

    private IReadOnlyList<SourceHealth> SnapshotHealthTimed()
    {
        long start = _timeProvider.GetTimestamp();
        IReadOnlyList<SourceHealth> health = _health.SnapshotAll();
        _meters.HealthSnapshotMs.Add(ElapsedMs(start));
        return health;
    }

    /// <summary>
    /// Hands the snapshot notification to a single ordered background pump so a slow observer can
    /// never delay the next sampling tick or hold the publish gate. Takes ownership of one
    /// snapshot reference which is released after the handlers return.
    /// </summary>
    private void NotifySnapshotPublished(ProcessSnapshot snapshot)
    {
        bool discarded = false;
        lock (_notifyGate)
        {
            if (_notifyStopped)
            {
                discarded = true;
            }
            else
            {
                while (_notifyQueue.Count >= NotifyQueueCapacity)
                {
                    NotifyItem dropped = _notifyQueue.Dequeue();
                    if (dropped.Snapshot is not null)
                    {
                        dropped.Snapshot.Release();
                        _meters.RecordQueueDrop();
                    }
                    else
                    {
                        dropped.Barrier?.TrySetResult();
                    }
                }

                _notifyQueue.Enqueue(new NotifyItem(snapshot, null));
                if (_notifyThread is null)
                {
                    _notifyThread = new Thread(NotificationPumpLoop)
                    {
                        IsBackground = true,
                        Name = "WinTask-SnapshotNotify",
                    };
                    _notifyThread.Start();
                }
            }
        }

        if (discarded)
        {
            snapshot.Release();
            return;
        }

        _notifySignal.Set();
    }

    private bool HasSnapshotSubscribers => SnapshotPublished is not null;

    /// <summary>
    /// Waits until all snapshot notifications enqueued before this call have been dispatched.
    /// Intended for deterministic tests and shutdown checks; never called on the sampling loop.
    /// </summary>
    public Task FlushNotificationsAsync()
    {
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_notifyGate)
        {
            if (_notifyStopped || _notifyThread is null || !_notifyThread.IsAlive)
            {
                return Task.CompletedTask;
            }

            _notifyQueue.Enqueue(new NotifyItem(null, barrier));
        }

        _notifySignal.Set();
        return barrier.Task;
    }

    private void NotificationPumpLoop()
    {
        while (true)
        {
            NotifyItem item = default;
            bool hasItem = false;
            lock (_notifyGate)
            {
                if (_notifyQueue.Count > 0)
                {
                    item = _notifyQueue.Dequeue();
                    hasItem = true;
                }
                else if (_notifyStopped)
                {
                    return;
                }
            }

            if (!hasItem)
            {
                try
                {
                    _notifySignal.WaitOne();
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                continue;
            }

            if (item.Snapshot is { } snapshot)
            {
                try
                {
                    InvokeSnapshotHandlers(snapshot);
                }
                finally
                {
                    snapshot.Release();
                }
            }
            else
            {
                item.Barrier?.TrySetResult();
            }
        }
    }

    private void NotifyVersionPublished(long sequence)
    {
        if (SnapshotVersionPublished is null)
        {
            return;
        }

        lock (_versionGate)
        {
            if (_versionStopped)
            {
                return;
            }

            if (_pendingVersionSequence != 0)
            {
                Interlocked.Increment(ref _versionCoalesced);
            }

            _pendingVersionSequence = sequence;
            if (_versionThread is null)
            {
                _versionThread = new Thread(VersionNotificationLoop)
                {
                    IsBackground = true,
                    Name = "WinTask-SnapshotUiNotify",
                };
                _versionThread.Start();
            }
        }

        _versionSignal.Set();
    }

    private void VersionNotificationLoop()
    {
        while (true)
        {
            long sequence = 0;
            List<TaskCompletionSource>? barriers = null;
            lock (_versionGate)
            {
                if (_pendingVersionSequence != 0)
                {
                    sequence = _pendingVersionSequence;
                    _pendingVersionSequence = 0;
                }
                else if (_versionBarriers.Count > 0)
                {
                    barriers = new List<TaskCompletionSource>(_versionBarriers);
                    _versionBarriers.Clear();
                }
                else if (_versionStopped)
                {
                    return;
                }
            }

            if (sequence != 0)
            {
                try
                {
                    Action<long>? handlers = SnapshotVersionPublished;
                    if (handlers is not null)
                    {
                        Delegate[] invocationList = handlers.GetInvocationList();
                        for (int i = 0; i < invocationList.Length; i++)
                        {
                            try
                            {
                                ((Action<long>)invocationList[i])(sequence);
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                                // A subscriber failure must never break the latest-version channel.
                            }
                        }
                    }

                    Interlocked.Increment(ref _versionDispatched);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                }

                continue;
            }

            if (barriers is not null)
            {
                for (int i = 0; i < barriers.Count; i++)
                {
                    barriers[i].TrySetResult();
                }

                continue;
            }

            try
            {
                _versionSignal.WaitOne();
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    public Task FlushUiNotificationsAsync()
    {
        lock (_versionGate)
        {
            if (_versionStopped || _versionThread is null || !_versionThread.IsAlive)
            {
                return Task.CompletedTask;
            }

            var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _versionBarriers.Enqueue(barrier);
            _versionSignal.Set();
            return barrier.Task;
        }
    }

    private void InvokeSnapshotHandlers(ProcessSnapshot snapshot)
    {
        Action<ProcessSnapshot>? handlers = SnapshotPublished;
        if (handlers is null)
        {
            return;
        }

        Delegate[] invocationList = handlers.GetInvocationList();
        for (int i = 0; i < invocationList.Length; i++)
        {
            try
            {
                ((Action<ProcessSnapshot>)invocationList[i])(snapshot);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Observers (history, diagnosis) must never break sampling or the notify pump.
            }
        }
    }

    private readonly record struct NotifyItem(ProcessSnapshot? Snapshot, TaskCompletionSource? Barrier);

    private double ComputeNtDelta(SourceSlot ntSlot)
    {
        if (_resetNtBaseline || !_ntWasFreshLastTick || !_hasBaseNt || ntSlot.Sequence == _baseNtSequence)
        {
            return 0d;
        }

        double elapsed = (ntSlot.SampledCompletedAtMonotonicMs - _baseNtCompletedMonotonicMs) / 1000d;
        double maxGap = Math.Max(10d, 4d * IntervalSeconds);
        return elapsed > 0d && elapsed <= maxGap ? elapsed : 0d;
    }

    private static SourceSnapshotState BuildState(
        string sourceName,
        SourceSlot slot,
        long freshTick,
        bool supplementary,
        long publishedSequence,
        double nowMonotonicMs,
        SourceRefreshPolicy policy)
    {
        double ageMs = slot.HasValue ? Math.Max(0d, nowMonotonicMs - slot.SampledCompletedAtMonotonicMs) : 0d;
        bool fresh = slot.HasValue
            && slot.LastAttemptSucceeded
            && (slot.FreshTickSequence == freshTick || (supplementary && slot.Sequence > publishedSequence));
        SourceFreshness status;
        if (!slot.HasValue)
        {
            status = SourceFreshness.Unavailable;
        }
        else if (fresh)
        {
            status = SourceFreshness.Fresh;
        }
        else if (ageMs > policy.UnavailableAfterMs)
        {
            status = SourceFreshness.Unavailable;
        }
        else
        {
            status = SourceFreshness.Stale;
        }

        return new SourceSnapshotState(
            sourceName,
            status,
            slot.Sequence,
            (long)Math.Round(slot.SampledStartedAtMonotonicMs),
            (long)Math.Round(slot.SampledCompletedAtMonotonicMs),
            slot.SampledAtUnixMs,
            (long)Math.Round(ageMs),
            (long)Math.Round(policy.ExpectedIntervalMs),
            (long)Math.Round(policy.StaleAfterMs),
            (long)Math.Round(policy.UnavailableAfterMs),
            slot.ErrorCode);
    }

    private static SourceSnapshotState? StateOf(SourceSnapshotState[] states, ISourceWorker? worker) =>
        worker is null ? null : states[worker.Index];

    private static T? UsableValue<T>(SourceSlot slot, SourceSnapshotState? state)
        where T : class
    {
        if (state is not null && state.Status == SourceFreshness.Unavailable)
        {
            return null;
        }

        return slot.HasValue ? slot.GetValue<T>() : null;
    }

    private BluetoothMetrics ReadBluetoothSnapshot()
    {
        IBluetoothSource? source = _sources.Bluetooth;
        if (source is null)
        {
            return BluetoothMetrics.Unavailable;
        }

        try
        {
            ValueTask<Result<BluetoothMetrics>> pending = source.ReadAsync(CancellationToken.None);
            if (pending.IsCompletedSuccessfully)
            {
                Result<BluetoothMetrics> result = pending.Result;
                return result.IsSuccess && result.Value is not null ? result.Value : BluetoothMetrics.Unavailable;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        return BluetoothMetrics.Unavailable;
    }

    private static SystemMetrics BuildSystem(
        CpuSystemMetrics cpu,
        MemorySystemMetrics memory,
        GpuBatch? gpu,
        IReadOnlyList<DiskDeviceMetrics>? disks,
        IReadOnlyList<NetworkAdapterMetrics>? adapters,
        BatteryMetrics? battery,
        BluetoothMetrics bluetooth) => new()
        {
            Cpu = cpu,
            Memory = memory,
            Disks = disks ?? Array.Empty<DiskDeviceMetrics>(),
            NetworkAdapters = adapters ?? Array.Empty<NetworkAdapterMetrics>(),
            Gpus = gpu?.Adapters ?? Array.Empty<GpuAdapterMetrics>(),
            Npu = gpu?.Npu ?? NpuMetrics.Unavailable,
            Battery = battery ?? BatteryMetrics.Unavailable,
            Bluetooth = bluetooth,
        };

    private static SourceSlot EmptySlot(string name) => new() { SourceName = name };

    private double ElapsedMs(long startTimestamp) =>
        _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds;

    private double ToMonotonicMs(long timestamp)
    {
        long frequency = _timeProvider.TimestampFrequency;
        return frequency > 0 ? timestamp * 1000d / frequency : 0d;
    }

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

    private sealed class TickWaiter
    {
        public TaskCompletionSource Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Remaining { get; set; }
    }
}

/// <summary>Sampling thread counts exposed to probes without touching sampling internals.</summary>
public readonly record struct SamplingThreadDiagnostics(
    int SourceWorkersConfigured,
    int SourceWorkersStarted,
    bool NotificationThreadAlive,
    IReadOnlyList<string> SourceNames);
