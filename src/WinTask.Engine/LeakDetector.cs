using System;
using System.Collections.Generic;
using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Sliding-window leak hints (0.3-042): compares baseline vs recent handle/child/memory levels
/// over a bounded sample window so normal short peaks do not trigger false positives.
/// </summary>
public sealed class LeakDetector
{
    public const int DefaultWindowSamples = 60;
    private const int MaxTrackedProcesses = 2000;

    private readonly Lock _gate = new();
    private readonly int _windowSamples;
    private readonly Dictionary<ProcessKey, Window> _windows = new();
    private readonly Dictionary<uint, int> _childCounts = new();
    private readonly HashSet<ProcessKey> _seen = new();
    private readonly List<ProcessKey> _stale = new();
    private List<LeakHint> _latest = [];

    public LeakDetector(int windowSamples = DefaultWindowSamples)
    {
        _windowSamples = Math.Clamp(windowSamples, 8, 600);
    }

    public IReadOnlyList<LeakHint> LatestHints
    {
        get
        {
            lock (_gate)
            {
                return _latest.ToArray();
            }
        }
    }

    internal int TrackedProcessCount
    {
        get
        {
            lock (_gate)
            {
                return _windows.Count;
            }
        }
    }

    /// <summary>Records one snapshot and returns current leak hints (newest evaluation).</summary>
    public IReadOnlyList<LeakHint> Observe(ProcessSnapshot snapshot, long timestampUnixMs, IReadOnlyCollection<string>? ignoredKeys = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate)
        {
            ProcessColumns columns = snapshot.Columns;
            int count = snapshot.Count;
            Dictionary<uint, int> childCounts = _childCounts;
            childCounts.Clear();
            HashSet<ProcessKey> seen = _seen;
            seen.Clear();
            for (int i = 0; i < count; i++)
            {
                ProcessRowView row = columns.Row(i);
                seen.Add(row.Key);
                uint parent = row.ParentPid;
                if (parent != 0 && parent != row.Pid)
                {
                    childCounts.TryGetValue(parent, out int existing);
                    childCounts[parent] = existing + 1;
                }
            }

            // Evict exited identities before enforcing the tracked-process cap so new processes
            // can always be admitted instead of being starved by stale windows.
            if (_windows.Count >= MaxTrackedProcesses)
            {
                List<ProcessKey> stale = _stale;
                stale.Clear();
                foreach (ProcessKey key in _windows.Keys)
                {
                    if (!seen.Contains(key))
                    {
                        stale.Add(key);
                    }
                }

                for (int i = 0; i < stale.Count; i++)
                {
                    _windows.Remove(stale[i]);
                }
            }

            var hints = new List<LeakHint>();
            for (int i = 0; i < count; i++)
            {
                ProcessRowView row = columns.Row(i);
                ProcessKey key = row.Key;
                seen.Add(key);
                if (!_windows.TryGetValue(key, out Window? window))
                {
                    if (_windows.Count >= MaxTrackedProcesses)
                    {
                        continue;
                    }

                    window = new Window(_windowSamples);
                    _windows[key] = window;
                }

                window.Add(timestampUnixMs, row.HandleCount, row.MemoryBytes.HasValue ? (long)row.MemoryBytes.Value : 0, childCounts.TryGetValue(row.Pid, out int children) ? children : 0);
                if (window.Count < Math.Min(_windowSamples, 12))
                {
                    continue;
                }

                if (ignoredKeys is not null && ContainsKey(ignoredKeys, key))
                {
                    continue;
                }

                Evaluate(window, key, row.Name, timestampUnixMs, hints);
            }

            if (_windows.Count > seen.Count)
            {
                List<ProcessKey> stale = _stale;
                stale.Clear();
                foreach (ProcessKey key in _windows.Keys)
                {
                    if (!seen.Contains(key))
                    {
                        stale.Add(key);
                    }
                }

                for (int i = 0; i < stale.Count; i++)
                {
                    _windows.Remove(stale[i]);
                }
            }

            hints.Sort(static (a, b) => b.Severity.CompareTo(a.Severity));
            _latest = hints;
            return hints;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _windows.Clear();
            _latest = [];
        }
    }

    private static bool ContainsKey(IReadOnlyCollection<string> keys, ProcessKey key)
    {
        string text = key.ToString();
        foreach (string candidate in keys)
        {
            if (string.Equals(candidate, text, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void Evaluate(Window window, ProcessKey key, string name, long timestampUnixMs, List<LeakHint> hints)
    {
        double handleGrowth = window.Growth(static s => s.Handles);
        if (handleGrowth >= DiagnosisThresholds.LeakHandleGrowth && window.Sustained(static s => s.Handles))
        {
            hints.Add(new LeakHint(
                key,
                name,
                LeakKind.Handles,
                handleGrowth,
                DiagnosisThresholds.LeakHandleGrowth,
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"句柄数在 {window.Count} 个采样内增长 {handleGrowth:0}，当前 {window.Latest.Handles}"),
                timestampUnixMs,
                handleGrowth >= DiagnosisThresholds.LeakHandleGrowth * 2 ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning));
        }

        double childGrowth = window.Growth(static s => s.Children);
        if (childGrowth >= DiagnosisThresholds.LeakChildProcessGrowth && window.Sustained(static s => s.Children))
        {
            hints.Add(new LeakHint(
                key,
                name,
                LeakKind.ChildProcesses,
                childGrowth,
                DiagnosisThresholds.LeakChildProcessGrowth,
                string.Create(System.Globalization.CultureInfo.InvariantCulture, $"子进程数量增长 {childGrowth:0}，当前 {window.Latest.Children} 个"),
                timestampUnixMs,
                DiagnosisSeverity.Warning));
        }

        double memoryGrowth = window.Growth(static s => s.MemoryBytes);
        if (memoryGrowth >= DiagnosisThresholds.LeakResidualMemoryGrowthBytes && window.Sustained(static s => s.MemoryBytes))
        {
            hints.Add(new LeakHint(
                key,
                name,
                LeakKind.ResidualMemory,
                memoryGrowth,
                DiagnosisThresholds.LeakResidualMemoryGrowthBytes,
                "私有工作集持续增长 " + MetricFormatter.FormatBytes(memoryGrowth) + "，当前 " + MetricFormatter.FormatProcessMemory(window.Latest.MemoryBytes),
                timestampUnixMs,
                memoryGrowth >= DiagnosisThresholds.LeakResidualMemoryGrowthBytes * 2 ? DiagnosisSeverity.Critical : DiagnosisSeverity.Warning));
        }
    }

    private readonly struct Sample
    {
        public Sample(long ts, int handles, long memoryBytes, int children)
        {
            TimestampUnixMs = ts;
            Handles = handles;
            MemoryBytes = memoryBytes;
            Children = children;
        }

        public long TimestampUnixMs { get; }

        public int Handles { get; }

        public long MemoryBytes { get; }

        public int Children { get; }
    }

    private sealed class Window
    {
        private readonly int _capacity;
        private Sample[] _samples;
        private int _start;
        private int _count;

        public Window(int capacity)
        {
            _capacity = capacity;
            _samples = new Sample[Math.Min(8, capacity)];
        }

        public int Count => _count;

        public Sample Latest => _count == 0 ? default : Get(_count - 1);

        public void Add(long ts, int handles, long memoryBytes, int children)
        {
            if (_count == _samples.Length && _count < _capacity)
            {
                var grown = new Sample[Math.Min(_capacity, _samples.Length * 2)];
                for (int i = 0; i < _count; i++)
                {
                    grown[i] = Get(i);
                }

                _samples = grown;
                _start = 0;
            }

            var sample = new Sample(ts, handles, memoryBytes, children);
            if (_count < _samples.Length)
            {
                _samples[(_start + _count) % _samples.Length] = sample;
                _count++;
            }
            else
            {
                _samples[_start] = sample;
                _start = (_start + 1) % _samples.Length;
            }
        }

        public double Growth(Func<Sample, double> selector)
        {
            if (_count < 2)
            {
                return 0;
            }

            double first = AverageQuarter(selector, firstQuarter: true);
            double last = AverageQuarter(selector, firstQuarter: false);
            return last - first;
        }

        /// <summary>Requires the last quarter's average to stay near the latest value so a single spike does not trigger.</summary>
        public bool Sustained(Func<Sample, double> selector)
        {
            if (_count < 4)
            {
                return false;
            }

            double last = AverageQuarter(selector, firstQuarter: false);
            double latest = selector(Latest);
            return latest >= last * 0.9 && latest >= selector(Get(0));
        }

        private double AverageQuarter(Func<Sample, double> selector, bool firstQuarter)
        {
            int quarter = Math.Max(1, _count / 4);
            int start = firstQuarter ? 0 : _count - quarter;
            double sum = 0;
            for (int i = 0; i < quarter; i++)
            {
                sum += selector(Get(start + i));
            }

            return sum / quarter;
        }

        private Sample Get(int chronologicalIndex) =>
            _samples[(_start + chronologicalIndex) % _samples.Length];
    }
}
