using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace WinTask.Engine;

/// <summary>Fixed-capacity ring of timing samples with P95/Average/Max summaries.</summary>
public sealed class TimingRing
{
    private readonly Lock _gate = new();
    private readonly double[] _samples;
    private int _next;
    private int _count;

    public TimingRing(int capacity = 120)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _samples = new double[capacity];
    }

    public int Capacity => _samples.Length;

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _count;
            }
        }
    }

    public void Add(double value)
    {
        lock (_gate)
        {
            _samples[_next] = value;
            _next = (_next + 1) % _samples.Length;
            if (_count < _samples.Length)
            {
                _count++;
            }
        }
    }

    public double Average
    {
        get
        {
            double[] values = Snapshot();
            if (values.Length == 0)
            {
                return 0;
            }

            double sum = 0;
            for (int i = 0; i < values.Length; i++)
            {
                sum += values[i];
            }

            return sum / values.Length;
        }
    }

    public double Max
    {
        get
        {
            double[] values = Snapshot();
            double max = 0;
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i] > max)
                {
                    max = values[i];
                }
            }

            return max;
        }
    }

    public double P95 => Percentile(0.95);

    public double P50 => Percentile(0.50);

    public double P99 => Percentile(0.99);

    private double Percentile(double percentile)
    {
        double[] values = Snapshot();
        if (values.Length == 0)
        {
            return 0;
        }

        Array.Sort(values);
        int index = (int)Math.Ceiling(values.Length * percentile) - 1;
        return values[Math.Clamp(index, 0, values.Length - 1)];
    }

    public double[] Snapshot()
    {
        lock (_gate)
        {
            if (_count == 0)
            {
                return [];
            }

            var copy = new double[_count];
            if (_count < _samples.Length)
            {
                Array.Copy(_samples, 0, copy, 0, _count);
            }
            else
            {
                Array.Copy(_samples, copy, _count);
            }

            return copy;
        }
    }
}

/// <summary>
/// Per-source fixed-capacity diagnostics (RT-01): duration percentiles, start lag, fresh age,
/// dropped/coalesced ticks, stale/rejected/restart counters. Locking is only on the metric write
/// path (once per source completion), never inside the process snapshot column loop.
/// </summary>
public sealed class SourceMeter
{
    private long _droppedTicks;
    private long _coalescedTriggers;
    private long _staleSamples;
    private long _workerRestarts;
    private long _rejectedResults;
    private long _baselineResets;
    private long _failures;

    public string SourceName { get; }

    public SourceMeter(string sourceName) => SourceName = sourceName;

    public TimingRing DurationMs { get; } = new(120);

    public TimingRing StartLagMs { get; } = new(120);

    public TimingRing FreshAgeMs { get; } = new(120);

    public long DroppedTicks => Interlocked.Read(ref _droppedTicks);

    public long CoalescedTriggers => Interlocked.Read(ref _coalescedTriggers);

    public long StaleSamples => Interlocked.Read(ref _staleSamples);

    public long WorkerRestarts => Interlocked.Read(ref _workerRestarts);

    public long RejectedResults => Interlocked.Read(ref _rejectedResults);

    public long BaselineResets => Interlocked.Read(ref _baselineResets);

    public long Failures => Interlocked.Read(ref _failures);

    public void RecordDuration(double milliseconds) => DurationMs.Add(milliseconds);

    public void RecordStartLag(double milliseconds) => StartLagMs.Add(milliseconds);

    public void RecordFreshAge(double milliseconds) => FreshAgeMs.Add(milliseconds);

    public void RecordDroppedTick() => Interlocked.Increment(ref _droppedTicks);

    public void RecordCoalescedTrigger() => Interlocked.Increment(ref _coalescedTriggers);

    public void RecordStaleSample() => Interlocked.Increment(ref _staleSamples);

    public void RecordWorkerRestart() => Interlocked.Increment(ref _workerRestarts);

    public void RecordRejectedResult() => Interlocked.Increment(ref _rejectedResults);

    public void RecordBaselineReset() => Interlocked.Increment(ref _baselineResets);

    public void RecordFailure() => Interlocked.Increment(ref _failures);
}

/// <summary>Local-only performance counters. Nothing is ever uploaded (zero telemetry).</summary>
public sealed class PerformanceMeters
{
    private readonly Lock _sourceGate = new();
    private readonly Dictionary<string, SourceMeter> _sourceMeters = new(StringComparer.Ordinal);
    private long _droppedTicks;
    private long _latePublishes;
    private long _supplementaryPublishes;
    private long _droppedSamples;
    private long _leaseLeaks;
    private long _queueDropped;

    public TimingRing UiTickMs { get; } = new(120);

    public TimingRing FrameMs { get; } = new(120);

    public TimingRing SnapshotMs { get; } = new(120);

    public TimingRing SourceMs { get; } = new(120);

    public TimingRing TickSlipMs { get; } = new(120);

    /// <summary>Segment: time spent waiting for per-tick sources to complete or reach cutoff.</summary>
    public TimingRing SourceWaitMs { get; } = new(120);

    /// <summary>Segment: ProcessMetricsTracker.BuildColumns (rates + column writes).</summary>
    public TimingRing BuildColumnsMs { get; } = new(120);

    /// <summary>Segment: column-buffer copies on publish (base cache / stale replay).</summary>
    public TimingRing ColumnCopyMs { get; } = new(120);

    /// <summary>Segment: snapshot store publish + observer notification.</summary>
    public TimingRing PublishMs { get; } = new(120);

    /// <summary>Segment: history capture + enqueue (must stay short; observation only).</summary>
    public TimingRing HistoryEnqueueMs { get; } = new(120);

    /// <summary>Segment: UI snapshot refresh (lease acquire, projection, grouping hookup).</summary>
    public TimingRing RefreshMs { get; } = new(120);

    /// <summary>Segment: UI column copy during refresh (removed once immutable projection lands).</summary>
    public TimingRing ColumnRefreshCopyMs { get; } = new(120);

    /// <summary>Segment: view building (filter/sort/group) for the active page.</summary>
    public TimingRing ViewBuildMs { get; } = new(120);

    /// <summary>Segment: SQLite read queries (frames/processes/events/lifecycle/status).</summary>
    public TimingRing SqliteQueryMs { get; } = new(120);

    /// <summary>Segment: SQLite write transactions and maintenance (retention/aggregate).</summary>
    public TimingRing SqliteWriteMs { get; } = new(120);

    /// <summary>Count of sampling allocation samples skipped because execution resumed on another thread.</summary>
    public long AllocationSamplesSkipped => Interlocked.Read(ref _allocationSamplesSkipped);

    private long _allocationSamplesSkipped;

    public long DroppedTicks => Interlocked.Read(ref _droppedTicks);

    public long LatePublishes => Interlocked.Read(ref _latePublishes);

    public long SupplementaryPublishes => Interlocked.Read(ref _supplementaryPublishes);

    public void RecordAllocationSampleSkipped() => Interlocked.Increment(ref _allocationSamplesSkipped);

    public void RecordDroppedTick() => Interlocked.Increment(ref _droppedTicks);

    public void RecordLatePublish() => Interlocked.Increment(ref _latePublishes);

    public void RecordSupplementaryPublish() => Interlocked.Increment(ref _supplementaryPublishes);

    /// <summary>Returns (creating lazily once) the fixed source meter for a named source.</summary>
    public SourceMeter GetSourceMeter(string sourceName)
    {
        lock (_sourceGate)
        {
            if (_sourceMeters.TryGetValue(sourceName, out SourceMeter? meter))
            {
                return meter;
            }

            meter = new SourceMeter(sourceName);
            _sourceMeters[sourceName] = meter;
            return meter;
        }
    }

    public IReadOnlyList<SourceMeter> GetSourceMeters()
    {
        lock (_sourceGate)
        {
            var result = new List<SourceMeter>(_sourceMeters.Count);
            foreach (SourceMeter meter in _sourceMeters.Values)
            {
                result.Add(meter);
            }

            result.Sort(static (a, b) => string.CompareOrdinal(a.SourceName, b.SourceName));
            return result;
        }
    }

    /// <summary>Formats per-source P50/P95/P99, lag, age, dropped/coalesced/stale counters for probe output.</summary>
    public string FormatSourceDiagnostics()
    {
        var inv = CultureInfo.InvariantCulture;
        var builder = new System.Text.StringBuilder(512);
        IReadOnlyList<SourceMeter> meters = GetSourceMeters();
        for (int i = 0; i < meters.Count; i++)
        {
            SourceMeter meter = meters[i];
            builder.Append(inv, $"source.{meter.SourceName}.durationP50Ms={meter.DurationMs.P50:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.durationP95Ms={meter.DurationMs.P95:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.durationP99Ms={meter.DurationMs.P99:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.durationMaxMs={meter.DurationMs.Max:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.startLagP95Ms={meter.StartLagMs.P95:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.freshAgeP95Ms={meter.FreshAgeMs.P95:0.00}\n");
            builder.Append(inv, $"source.{meter.SourceName}.droppedTicks={meter.DroppedTicks}\n");
            builder.Append(inv, $"source.{meter.SourceName}.coalescedTriggers={meter.CoalescedTriggers}\n");
            builder.Append(inv, $"source.{meter.SourceName}.staleSamples={meter.StaleSamples}\n");
            builder.Append(inv, $"source.{meter.SourceName}.failures={meter.Failures}\n");
            builder.Append(inv, $"source.{meter.SourceName}.baselineResets={meter.BaselineResets}\n");
            builder.Append(inv, $"source.{meter.SourceName}.workerRestarts={meter.WorkerRestarts}\n");
            builder.Append(inv, $"source.{meter.SourceName}.rejectedResults={meter.RejectedResults}\n");
        }

        builder.Append(inv, $"sampling.droppedTicks={DroppedTicks}\n");
        builder.Append(inv, $"sampling.tickSlipP95Ms={TickSlipMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.latePublishes={LatePublishes}\n");
        builder.Append(inv, $"sampling.supplementaryPublishes={SupplementaryPublishes}\n");
        builder.Append(inv, $"sampling.sourceMsP95Ms={SourceMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.sourceWaitP95Ms={SourceWaitMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.buildColumnsP95Ms={BuildColumnsMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.columnCopyP95Ms={ColumnCopyMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.publishP95Ms={PublishMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.historyEnqueueP95Ms={HistoryEnqueueMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.sqliteQueryP95Ms={SqliteQueryMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.sqliteWriteP95Ms={SqliteWriteMs.P95:0.00}\n");
        builder.Append(inv, $"sampling.allocationSamplesSkipped={AllocationSamplesSkipped}\n");
        return builder.ToString();
    }

    private long _uiBuildAllocatedBytes;
    private long _tableBuildAllocatedBytes;
    private long _tablePaintAllocatedBytes;
    private long _refreshAllocatedBytes;
    private long _samplingAllocatedBytes;

    public long UiBuildAllocatedBytes => Interlocked.Read(ref _uiBuildAllocatedBytes);

    public long TableBuildAllocatedBytes => Interlocked.Read(ref _tableBuildAllocatedBytes);

    public long TablePaintAllocatedBytes => Interlocked.Read(ref _tablePaintAllocatedBytes);

    public long RefreshAllocatedBytes => Interlocked.Read(ref _refreshAllocatedBytes);

    public long SamplingAllocatedBytes => Interlocked.Read(ref _samplingAllocatedBytes);

    public void AddUiBuildAllocated(long bytes) => Interlocked.Add(ref _uiBuildAllocatedBytes, bytes);

    public void AddTableBuildAllocated(long bytes) => Interlocked.Add(ref _tableBuildAllocatedBytes, bytes);

    public void AddTablePaintAllocated(long bytes) => Interlocked.Add(ref _tablePaintAllocatedBytes, bytes);

    public void AddRefreshAllocated(long bytes) => Interlocked.Add(ref _refreshAllocatedBytes, bytes);

    public void AddSamplingAllocated(long bytes) => Interlocked.Add(ref _samplingAllocatedBytes, bytes);

    public int DroppedSamples => (int)Interlocked.Read(ref _droppedSamples);

    public int LeaseLeaks => (int)Interlocked.Read(ref _leaseLeaks);

    public int QueueDropped => (int)Interlocked.Read(ref _queueDropped);

    public void RecordDroppedSample() => Interlocked.Increment(ref _droppedSamples);

    public void RecordLeaseLeak() => Interlocked.Increment(ref _leaseLeaks);

    public void RecordQueueDrop() => Interlocked.Increment(ref _queueDropped);

    /// <summary>Redacted diagnostics text for the About page "copy diagnostics" action.</summary>
    public string FormatDiagnostics()
    {
        var inv = CultureInfo.InvariantCulture;
        var builder = new System.Text.StringBuilder(1536);
        builder.Append(inv, $"WinTask diagnostics (redacted)\nUI tick P95: {UiTickMs.P95.ToString("0.00", inv)} ms\nFrame P95: {FrameMs.P95.ToString("0.00", inv)} ms\nSnapshot P95: {SnapshotMs.P95.ToString("0.00", inv)} ms\nDropped samples: {DroppedSamples}\nLease leaks: {LeaseLeaks}\nQueue dropped: {QueueDropped}\n");
        builder.Append(inv, $"Dropped ticks: {DroppedTicks}\nTick slip P95: {TickSlipMs.P95.ToString("0.00", inv)} ms\nLate publishes: {LatePublishes}\nSupplementary publishes: {SupplementaryPublishes}\n");
        builder.Append(inv, $"Build columns P95: {BuildColumnsMs.P95.ToString("0.00", inv)} ms\nColumn copy P95: {ColumnCopyMs.P95.ToString("0.00", inv)} ms\nRefresh P95: {RefreshMs.P95.ToString("0.00", inv)} ms\nHistory enqueue P95: {HistoryEnqueueMs.P95.ToString("0.00", inv)} ms\nSQLite query P95: {SqliteQueryMs.P95.ToString("0.00", inv)} ms\nSQLite write P95: {SqliteWriteMs.P95.ToString("0.00", inv)} ms\n");
        IReadOnlyList<SourceMeter> meters = GetSourceMeters();
        for (int i = 0; i < meters.Count; i++)
        {
            SourceMeter meter = meters[i];
            builder.Append(inv, $"Source {meter.SourceName}: P50 {meter.DurationMs.P50.ToString("0.00", inv)} ms, P95 {meter.DurationMs.P95.ToString("0.00", inv)} ms, P99 {meter.DurationMs.P99.ToString("0.00", inv)} ms, start lag P95 {meter.StartLagMs.P95.ToString("0.00", inv)} ms, stale {meter.StaleSamples}, coalesced {meter.CoalescedTriggers}, resets {meter.BaselineResets}, failures {meter.Failures}\n");
        }

        return builder.ToString();
    }
}
