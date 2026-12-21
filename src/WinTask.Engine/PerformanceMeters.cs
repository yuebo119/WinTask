using System;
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

    public double P95
    {
        get
        {
            double[] values = Snapshot();
            if (values.Length == 0)
            {
                return 0;
            }

            Array.Sort(values);
            int index = (int)Math.Ceiling(values.Length * 0.95) - 1;
            return values[Math.Clamp(index, 0, values.Length - 1)];
        }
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

/// <summary>Local-only performance counters. Nothing is ever uploaded (zero telemetry).</summary>
public sealed class PerformanceMeters
{
    public TimingRing UiTickMs { get; } = new(120);

    public TimingRing FrameMs { get; } = new(120);

    public TimingRing SnapshotMs { get; } = new(120);

    public TimingRing SourceMs { get; } = new(120);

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

    public int DroppedSamples { get; private set; }

    public int LeaseLeaks { get; private set; }

    public int QueueDropped { get; private set; }

    public void RecordDroppedSample() => DroppedSamples++;

    public void RecordLeaseLeak() => LeaseLeaks++;

    public void RecordQueueDrop() => QueueDropped++;

    /// <summary>Redacted diagnostics text for the About page "copy diagnostics" action.</summary>
    public string FormatDiagnostics()
    {
        var inv = CultureInfo.InvariantCulture;
        return string.Create(
            inv,
            $"WinTask diagnostics (redacted)\nUI tick P95: {UiTickMs.P95.ToString("0.00", inv)} ms\nFrame P95: {FrameMs.P95.ToString("0.00", inv)} ms\nSnapshot P95: {SnapshotMs.P95.ToString("0.00", inv)} ms\nDropped samples: {DroppedSamples}\nLease leaks: {LeaseLeaks}\nQueue dropped: {QueueDropped}");
    }
}
