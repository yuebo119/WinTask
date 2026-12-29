using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Resident per-source worker with a single-flight mailbox: one dedicated background thread per
/// per-tick dynamic source, triggers are coalesced to at most one pending sample, and each
/// completed attempt records its own start/completion monotonic timestamps. A blocking native
/// call can never spawn additional workers or block the publisher past its cutoff.
/// </summary>
internal sealed class SourceWorker<T> : ISourceWorker
    where T : class
{
    private readonly Func<CancellationToken, ValueTask<Result<T>>> _read;
    private readonly IRateBaselineSource? _baseline;
    private readonly TimeProvider _time;
    private readonly SourceMeter _meter;
    private readonly Action<ISourceWorker, SourceCompletion> _onCompleted;
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly CancellationTokenSource _stopCts = new();
    private readonly Thread _thread;
    private SourceSlot _latest;
    private long _sourceSequence;
    private long _pendingTick;
    private long _pendingTickStartMonotonicMs;
    private double _pendingBudgetMs;
    private double _pendingCutoffMs;
    private bool _resetRequested;
    private bool _started;
    private bool _stopped;
    private bool _disposed;
    private int _busy;

    public SourceWorker(
        int index,
        string name,
        Func<CancellationToken, ValueTask<Result<T>>> read,
        IRateBaselineSource? baseline,
        TimeProvider time,
        SourceMeter meter,
        Action<ISourceWorker, SourceCompletion> onCompleted)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(meter);
        ArgumentNullException.ThrowIfNull(onCompleted);
        Index = index;
        Name = name;
        _read = read;
        _baseline = baseline;
        _time = time;
        _meter = meter;
        _onCompleted = onCompleted;
        _latest = new SourceSlot { SourceName = name };
        _thread = new Thread(RunLoop)
        {
            IsBackground = true,
            Name = "WinTask-Source-" + name,
        };
    }

    public string Name { get; }

    public int Index { get; }

    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    public SourceSlot Latest => Volatile.Read(ref _latest);

    public void Start()
    {
        lock (_gate)
        {
            if (_started || _stopped)
            {
                return;
            }

            _started = true;
        }

        _thread.Start();
    }

    public void Trigger(long tickSequence, double budgetMs, long tickStartMonotonicMs, double cutoffMs = 0d)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            if (_pendingTick != 0)
            {
                _meter.RecordCoalescedTrigger();
            }

            _pendingTick = tickSequence;
            _pendingBudgetMs = budgetMs;
            _pendingCutoffMs = cutoffMs;
            _pendingTickStartMonotonicMs = tickStartMonotonicMs;
        }

        _signal.Set();
    }

    public void RequestBaselineReset()
    {
        lock (_gate)
        {
            _resetRequested = true;
        }
    }

    public void RequestStop()
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            _stopped = true;
            _pendingTick = 0;
        }

        try
        {
            _stopCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _signal.Set();
    }

    public bool WaitForExit(int milliseconds)
    {
        if (!_started || !_thread.IsAlive || ReferenceEquals(_thread, Thread.CurrentThread))
        {
            return true;
        }

        // Bounded wait: a blocked native call keeps its background thread; no replacement worker
        // is created and shutdown never waits indefinitely.
        return _thread.Join(Math.Max(0, milliseconds));
    }

    public void Stop()
    {
        RequestStop();
        WaitForExit(250);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        RequestStop();
        if (!_thread.IsAlive)
        {
            _signal.Dispose();
            _stopCts.Dispose();
        }
    }

    private void RunLoop()
    {
        try
        {
            while (true)
            {
                _signal.WaitOne();
                while (true)
                {
                    long tick;
                    double budgetMs;
                    double cutoffMs;
                    long tickStartMonotonicMs;
                    lock (_gate)
                    {
                        if (_stopped)
                        {
                            return;
                        }

                        if (_pendingTick == 0)
                        {
                            break;
                        }

                        tick = _pendingTick;
                        _pendingTick = 0;
                        budgetMs = _pendingBudgetMs;
                        cutoffMs = _pendingCutoffMs;
                        tickStartMonotonicMs = _pendingTickStartMonotonicMs;
                    }

                    try
                    {
                        Volatile.Write(ref _busy, 1);
                        Execute(tick, budgetMs, cutoffMs, tickStartMonotonicMs);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        // A source defect must never kill the resident worker thread.
                        _meter.RecordWorkerRestart();
                    }
                    finally
                    {
                        Volatile.Write(ref _busy, 0);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    private void Execute(long tick, double budgetMs, double cutoffMs, long tickStartMonotonicMs)
    {
        bool reset;
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            reset = _resetRequested;
            _resetRequested = false;
        }

        if (reset)
        {
            if (_baseline is not null)
            {
                _baseline.ResetBaseline();
            }

            _meter.RecordBaselineReset();
        }

        long startTimestamp = _time.GetTimestamp();
        double startMonotonicMs = ToMonotonicMs(startTimestamp);
        long startUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
        bool success = false;
        string? errorCode = null;
        string? errorDetail = null;
        T? value = null;

        using CancellationTokenSource budgetCts = CancellationTokenSource.CreateLinkedTokenSource(_stopCts.Token);
        try
        {
            // Start the absolute budget before calling the source so a synchronous prefix consumes
            // budget instead of only the awaited tail. The timer is therefore a true absolute
            // deadline measured from the attempt start, not from the first asynchronous await.
            double effectiveBudgetMs = Math.Max(1d, budgetMs);
            budgetCts.CancelAfter(TimeSpan.FromMilliseconds(effectiveBudgetMs));
            ValueTask<Result<T>> pending = _read(budgetCts.Token);
            Result<T> result;
            if (pending.IsCompletedSuccessfully)
            {
                result = pending.Result;
            }
            else
            {
                result = pending.AsTask().GetAwaiter().GetResult();
            }

            double completionElapsedMs = _time.GetElapsedTime(startTimestamp).TotalMilliseconds;
            double elapsedSinceTickStartMs = Math.Max(0d, startMonotonicMs - tickStartMonotonicMs) + completionElapsedMs;
            // A source that completes after its own budget but before the tick's publish cutoff must
            // not be published as a fresh success. The cutoff is measured from tick start, so include
            // worker start lag: on a loaded runner a source can start late and finish after the tick
            // already published stale while its own attempt elapsed is still below the cutoff. Such
            // completions are late recoveries handled by the supplementary-publish path (C02).
            bool exceededBeforeCutoff = completionElapsedMs > effectiveBudgetMs
                && (cutoffMs <= 0d || elapsedSinceTickStartMs < cutoffMs);
            if (exceededBeforeCutoff)
            {
                errorCode = "timeout";
                errorDetail = "timeout";
            }
            else if (result.IsSuccess && result.Value is not null)
            {
                success = true;
                value = result.Value;
            }
            else
            {
                errorCode = result.Error?.Code ?? WinTaskErrorCodes.SourceFailed;
                errorDetail = result.Error?.Message;
            }
        }
        catch (OperationCanceledException) when (_stopCts.IsCancellationRequested)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            errorCode = "timeout";
            errorDetail = "timeout";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            errorCode = ex is TimeoutException ? "timeout" : ex.GetType().Name;
            errorDetail = errorCode;
        }

        long endTimestamp = _time.GetTimestamp();
        double elapsedMs = _time.GetElapsedTime(startTimestamp, endTimestamp).TotalMilliseconds;
        double endMonotonicMs = ToMonotonicMs(endTimestamp);
        long endUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds();

        // Cancellable async sources are aborted by the budget token (failure "timeout"); a
        // synchronous native call that cannot be cancelled is isolated on this worker and its
        // late real result is accepted, refreshing the snapshot through the coalesced
        // supplementary publish instead of being discarded or faked.
        SourceSlot previous = Volatile.Read(ref _latest);
        SourceSlot slot;
        if (success && value is not null)
        {
            long sequence = Interlocked.Increment(ref _sourceSequence);
            slot = new SourceSlot
            {
                SourceName = Name,
                Value = value,
                HasValue = true,
                Sequence = sequence,
                FreshTickSequence = tick,
                LastAttemptTickSequence = tick,
                LastAttemptSucceeded = true,
                SampledStartedAtMonotonicMs = startMonotonicMs,
                SampledCompletedAtMonotonicMs = endMonotonicMs,
                SampledAtUnixMs = startUnixMs,
                CompletedUnixMs = endUnixMs,
                ErrorCode = null,
            };
        }
        else
        {
            slot = previous with
            {
                LastAttemptTickSequence = tick,
                LastAttemptSucceeded = false,
                CompletedUnixMs = endUnixMs,
                ErrorCode = errorCode ?? WinTaskErrorCodes.SourceFailed,
            };
        }

        Volatile.Write(ref _latest, slot);
        _meter.RecordDuration(elapsedMs);
        _meter.RecordStartLag((long)Math.Max(0d, startMonotonicMs - tickStartMonotonicMs));
        if (!success)
        {
            // Reset the source's rate baseline before its next attempt (worker thread only touches it).
            lock (_gate)
            {
                _resetRequested = true;
            }
        }

        _onCompleted(
            this,
            new SourceCompletion(
                tick,
                success,
                slot.ErrorCode,
                errorDetail,
                elapsedMs,
                Math.Max(0d, startMonotonicMs - tickStartMonotonicMs),
                endUnixMs,
                (long)Math.Round(endMonotonicMs),
                slot));
    }

    private double ToMonotonicMs(long timestamp)
    {
        long frequency = _time.TimestampFrequency;
        return frequency > 0 ? timestamp * 1000d / frequency : 0d;
    }
}
