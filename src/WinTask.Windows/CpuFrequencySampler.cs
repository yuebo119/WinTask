using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Reads per-logical-processor live frequency through PDH:
/// current MHz = Processor Frequency × % Processor Performance / 100.
/// Sampling runs on a timer off the snapshot path; snapshot readers receive the latest published array.
/// </summary>
internal sealed class CpuFrequencySampler : IDisposable
{
    private const string PerformanceCounterPath = @"\Processor Information(*)\% Processor Performance";
    private const string FrequencyCounterPath = @"\Processor Information(*)\Processor Frequency";

    private readonly Lock _gate = new();
    private readonly int _logicalCores;
    private readonly Dictionary<int, int> _groupOffsets = [];
    private bool _started;
    private bool _disposed;
    private bool _initialized;
    private PdhSession? _session;
    private Timer? _timer;
    private double _fallbackBaseMhz;
    private double?[]? _latest;
    private byte[]? _performanceScratch;
    private byte[]? _frequencyScratch;

    public CpuFrequencySampler(int logicalCores)
    {
        _logicalCores = Math.Max(1, logicalCores);
    }

    public void EnsureStarted(double? fallbackBaseMhz)
    {
        if (fallbackBaseMhz is > 0)
        {
            Volatile.Write(ref _fallbackBaseMhz, fallbackBaseMhz.Value);
        }

        if (Volatile.Read(ref _started) || Volatile.Read(ref _disposed))
        {
            return;
        }

        lock (_gate)
        {
            if (_started || _disposed)
            {
                return;
            }

            Volatile.Write(ref _started, true);
            _timer = new Timer(static state => ((CpuFrequencySampler)state!).OnTick(), this, 0, Timeout.Infinite);
        }
    }

    /// <summary>Returns the latest published current MHz per logical processor, or null before first sample.</summary>
    public double?[]? GetLatest() => Volatile.Read(ref _latest);

    private void OnTick()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (!_initialized)
            {
                _initialized = true;
                InitializeLocked();
                if (_session is { Query: not 0 })
                {
                    // Establish the baseline collection first, then read the first live sample shortly after.
                    _timer?.Change(300, Timeout.Infinite);
                }

                return;
            }

            SampleLocked();
            _timer?.Change(700, Timeout.Infinite);
        }
    }

    private void InitializeLocked()
    {
        PdhSession? session = null;
        try
        {
            if (NativeMethods.PdhOpenQueryW(null, 0, out nint query) == 0 && query != 0)
            {
                nint performance = AddCounter(query, PerformanceCounterPath);
                nint frequency = AddCounter(query, FrequencyCounterPath);
                if (performance != 0 || frequency != 0)
                {
                    // Establish the baseline collection before the first sample reads the counters.
                    NativeMethods.PdhCollectQueryData(query);
                    session = new PdhSession(query, performance, frequency);
                }
                else
                {
                    NativeMethods.PdhCloseQuery(query);
                }
            }
        }
        catch (Exception)
        {
            session?.Dispose();
            session = null;
        }

        _session = session;
    }

    private void SampleLocked()
    {
        if (_disposed || _session is not { } session || session.Query == 0)
        {
            return;
        }

        if (NativeMethods.PdhCollectQueryData(session.Query) != 0)
        {
            return;
        }

        List<(string Name, double Value)> performance = session.Performance != 0
            ? PdhUtil.ReadArray(session.Performance, ref _performanceScratch)
            : [];
        List<(string Name, double Value)> frequency = session.Frequency != 0
            ? PdhUtil.ReadArray(session.Frequency, ref _frequencyScratch)
            : [];
        if (performance.Count == 0 && frequency.Count == 0)
        {
            return;
        }

        var baseByInstance = new Dictionary<string, double>(StringComparer.Ordinal);
        for (int i = 0; i < frequency.Count; i++)
        {
            if (frequency[i].Value > 0)
            {
                baseByInstance[frequency[i].Name] = frequency[i].Value;
            }
        }

        double?[]? result = null;
        for (int i = 0; i < performance.Count; i++)
        {
            (string name, double performanceValue) = performance[i];
            if (performanceValue <= 0 || !TryParseInstance(name, out int group, out int cpu))
            {
                continue;
            }

            int index = FlatIndex(group, cpu);
            if (index < 0 || index >= _logicalCores)
            {
                continue;
            }

            double fallbackMhz = Volatile.Read(ref _fallbackBaseMhz);
            double baseMhz = baseByInstance.TryGetValue(name, out double measuredBase) && measuredBase > 0
                ? measuredBase
                : fallbackMhz;
            if (baseMhz <= 0)
            {
                continue;
            }

            double currentMhz = baseMhz * performanceValue / 100d;
            if (!double.IsFinite(currentMhz) || currentMhz <= 0)
            {
                continue;
            }

            result ??= new double?[_logicalCores];
            result[index] = currentMhz;
        }

        if (result is not null)
        {
            Volatile.Write(ref _latest, result);
        }
    }

    private static nint AddCounter(nint query, string path) =>
        NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) == 0 ? counter : 0;

    private static bool TryParseInstance(string name, out int group, out int cpu)
    {
        group = 0;
        cpu = 0;
        int comma = name.IndexOf(',');
        if (comma <= 0 || comma >= name.Length - 1)
        {
            return false;
        }

        return int.TryParse(name.AsSpan(0, comma), NumberStyles.None, CultureInfo.InvariantCulture, out group)
            && int.TryParse(name.AsSpan(comma + 1), NumberStyles.None, CultureInfo.InvariantCulture, out cpu)
            && group >= 0
            && cpu >= 0;
    }

    private int FlatIndex(int group, int cpu)
    {
        int offset;
        if (group == 0)
        {
            offset = 0;
        }
        else if (!_groupOffsets.TryGetValue(group, out offset))
        {
            offset = 0;
            for (int g = 0; g < group; g++)
            {
                uint count = NativeMethods.GetActiveProcessorCount((ushort)g);
                if (count == 0)
                {
                    return -1;
                }

                offset += (int)count;
            }

            _groupOffsets[group] = offset;
        }

        return offset + cpu;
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
            Volatile.Write(ref _started, false);
            _timer?.Dispose();
            _timer = null;
            _session?.Dispose();
            _session = null;
        }
    }

    private sealed class PdhSession : IDisposable
    {
        public PdhSession(nint query, nint performance, nint frequency)
        {
            Query = query;
            Performance = performance;
            Frequency = frequency;
        }

        public nint Query { get; private set; }

        public nint Performance { get; }

        public nint Frequency { get; }

        public void Dispose()
        {
            if (Query != 0)
            {
                NativeMethods.PdhCloseQuery(Query);
                Query = 0;
            }
        }
    }
}
