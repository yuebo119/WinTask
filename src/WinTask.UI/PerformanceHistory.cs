using System;
using System.Collections.Generic;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

/// <summary>Fixed 300-sample ring of nullable values; gaps stay gaps (never interpolated).</summary>
public sealed class NullableRing
{
    private readonly double?[] _values;
    private int _next;
    private int _count;
    private int _nonNullCount;

    public NullableRing(int capacity = PerformanceHistory.Capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _values = new double?[capacity];
    }

    public int Capacity => _values.Length;

    public int Count => _count;

    internal bool HasValues => _nonNullCount > 0;

    public void Reset()
    {
        Array.Clear(_values);
        _next = 0;
        _count = 0;
        _nonNullCount = 0;
    }

    public void Add(double? value)
    {
        double? previous = _values[_next];
        if (previous.HasValue)
        {
            _nonNullCount--;
        }

        if (value.HasValue)
        {
            _nonNullCount++;
        }

        _values[_next] = value;
        _next = (_next + 1) % _values.Length;
        if (_count < _values.Length)
        {
            _count++;
        }
    }

    private RingOrderedView? _orderedView;

    /// <summary>Zero-copy live view of the ring in chronological order, padded to capacity with nulls.</summary>
    public IReadOnlyList<double?> Ordered => _orderedView ??= new RingOrderedView(this);

    public double? Latest => _count == 0 ? null : _values[(_next - 1 + _values.Length) % _values.Length];

    internal double? AtChronological(int index)
    {
        if (index < 0 || index >= _values.Length)
        {
            return null;
        }

        int padding = _values.Length - _count;
        if (index < padding)
        {
            return null;
        }

        int start = (_next - _count + _values.Length) % _values.Length;
        return _values[(start + (index - padding)) % _values.Length];
    }

    public double? Max
    {
        get
        {
            double? max = null;
            for (int i = 0; i < _count; i++)
            {
                double? v = Get(i);
                if (v is not null && (max is null || v.Value > max.Value))
                {
                    max = v;
                }
            }

            return max;
        }
    }

    /// <summary>Returns the samples oldest → newest, padded on the left with nulls to the ring capacity.</summary>
    public double?[] ToOrderedArray()
    {
        var result = new double?[_values.Length];
        int start = (_next - _count + _values.Length) % _values.Length;
        for (int i = 0; i < _count; i++)
        {
            result[result.Length - _count + i] = _values[(start + i) % _values.Length];
        }

        return result;
    }

    private double? Get(int chronologicalIndex)
    {
        int start = (_next - _count + _values.Length) % _values.Length;
        return _values[(start + chronologicalIndex) % _values.Length];
    }

    private sealed class RingOrderedView : IReadOnlyList<double?>
    {
        private readonly NullableRing _ring;

        public RingOrderedView(NullableRing ring) => _ring = ring;

        public int Count => _ring.Capacity;

        public double? this[int index]
        {
            get
            {
                if ((uint)index >= (uint)_ring.Capacity)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }

                return _ring.AtChronological(index);
            }
        }

        public IEnumerator<double?> GetEnumerator()
        {
            int count = Count;
            for (int i = 0; i < count; i++)
            {
                yield return this[i];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>Performance page chart series accumulated one sample per snapshot (up to 300 s at 1 s).</summary>
public sealed class PerformanceHistory
{
    public const int Capacity = 300;

    private readonly NullableRing _cpu = new();
    private readonly NullableRing _kernel = new();
    private readonly NullableRing _memory = new();
    private readonly Dictionary<int, NullableRing> _cpuCores = new();
    private readonly Dictionary<int, NullableRing> _numaNodes = new();
    private readonly Dictionary<int, NullableRing> _disks = new();
    private readonly Dictionary<int, (NullableRing Read, NullableRing Write)> _diskIo = new();
    private readonly Dictionary<int, NullableRing> _gpu = new();
    private readonly Dictionary<int, NullableRing> _gpuDedicatedUsed = new();
    private readonly Dictionary<int, NullableRing> _gpuSharedUsed = new();
    private readonly Dictionary<int, Dictionary<string, NullableRing>> _gpuEngines = new();
    private readonly HashSet<string> _seenGpuEngines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (NullableRing Send, NullableRing Receive)> _network = new(StringComparer.Ordinal);
    private readonly NullableRing _batteryCharge = new();
    private readonly NullableRing _batteryPower = new();
    private readonly HashSet<string> _seenAdapters = new(StringComparer.Ordinal);
    private readonly HashSet<int> _seenCpuCores = [];
    private readonly HashSet<int> _seenNumaNodes = [];
    private readonly List<int> _emptyIntKeys = [];
    private readonly List<int> _emptyDiskIoKeys = [];
    private readonly List<int> _emptyGpuAdapterKeys = [];
    private readonly List<int> _emptyGpuEngineAdapterKeys = [];
    private readonly List<string> _emptyGpuEngineNames = [];
    private readonly List<string> _emptyNetworkKeys = [];

    private static readonly IReadOnlyList<double?> s_emptySeries = new NullableRing().Ordered;

    internal int DeviceSeriesCount
    {
        get
        {
            int count = _cpuCores.Count + _numaNodes.Count + _disks.Count + _diskIo.Count
                + _gpu.Count + _gpuDedicatedUsed.Count + _gpuSharedUsed.Count + _network.Count;
            foreach (Dictionary<string, NullableRing> engines in _gpuEngines.Values)
            {
                count += engines.Count;
            }

            return count;
        }
    }

    public IReadOnlyList<double?> Cpu => _cpu.Ordered;

    public IReadOnlyList<double?> Kernel => _kernel.Ordered;

    public IReadOnlyList<double?> Memory => _memory.Ordered;

    public IReadOnlyList<double?> CpuCore(int index) => GetOrCreate(_cpuCores, index).Ordered;

    public IReadOnlyList<double?> NumaNode(int index) => GetOrCreate(_numaNodes, index).Ordered;

    public IReadOnlyList<double?> DiskRead(int index) => GetDiskIo(index).Read.Ordered;

    public IReadOnlyList<double?> DiskWrite(int index) => GetDiskIo(index).Write.Ordered;

    public IReadOnlyList<double?> BatteryCharge => _batteryCharge.Ordered;

    public IReadOnlyList<double?> BatteryPower => _batteryPower.Ordered;

    public IReadOnlyList<double?> Disk(int index) => GetOrCreate(_disks, index).Ordered;

    public IReadOnlyList<double?> Gpu(int index) => GetOrCreate(_gpu, index).Ordered;

    public IReadOnlyList<double?> GpuDedicatedUsed(int index) => GetOrCreate(_gpuDedicatedUsed, index).Ordered;

    public IReadOnlyList<double?> GpuSharedUsed(int index) => GetOrCreate(_gpuSharedUsed, index).Ordered;

    public IReadOnlyList<double?> GpuEngine(int index, string? engineType)
    {
        if (string.IsNullOrEmpty(engineType) || !_gpuEngines.TryGetValue(index, out Dictionary<string, NullableRing>? map))
        {
            return s_emptySeries;
        }

        if (!map.TryGetValue(engineType, out NullableRing? ring))
        {
            ring = new NullableRing();
            map.Add(engineType, ring);
        }

        return ring.Ordered;
    }

    public IReadOnlyList<double?> NetworkSend(string adapterKey) => GetNetwork(adapterKey).Send.Ordered;

    public IReadOnlyList<double?> NetworkReceive(string adapterKey) => GetNetwork(adapterKey).Receive.Ordered;

    /// <summary>
    /// Appends one chart sample per snapshot. When per-source freshness states are supplied, a
    /// sample is only plotted for series whose source is Fresh this tick: stale/unavailable sources
    /// append null gaps (never interpolated and never a copy of the previous tick's value).
    /// </summary>
    public void Append(SystemMetrics? system, BatteryHardwareInfo? batteryHardware = null, IReadOnlyList<SourceSnapshotState>? sourceStates = null)
    {
        if (system is null)
        {
            _cpu.Add(null);
            _kernel.Add(null);
            _memory.Add(null);
            _batteryCharge.Add(null);
            _batteryPower.Add(null);
            AddGapToAll(_cpuCores);
            AddGapToAll(_numaNodes);
            AddGapToAll(_disks);
            foreach ((NullableRing read, NullableRing write) in _diskIo.Values)
            {
                read.Add(null);
                write.Add(null);
            }

            AppendGpuGaps(0);
            foreach ((NullableRing send, NullableRing receive) in _network.Values)
            {
                send.Add(null);
                receive.Add(null);
            }

            PruneEmptyDeviceSeries();
            return;
        }

        bool ntFresh = IsFresh(sourceStates, SourceNames.NtSnapshot);
        bool diskFresh = IsFresh(sourceStates, SourceNames.Disk);
        bool gpuFresh = IsFresh(sourceStates, SourceNames.Gpu);
        bool networkFresh = IsFresh(sourceStates, SourceNames.Network);
        bool batteryFresh = IsFresh(sourceStates, SourceNames.Battery);

        if (ntFresh)
        {
            _cpu.Add(system.Cpu.TotalPercent.HasValue ? system.Cpu.TotalPercent.Value : null);
            _kernel.Add(system.Cpu.KernelPercent.HasValue ? system.Cpu.KernelPercent.Value : null);
            _memory.Add(system.Memory.UsedPercent);

            HashSet<int> seenCores = _seenCpuCores;
            seenCores.Clear();
            for (int i = 0; i < system.Cpu.Cores.Count; i++)
            {
                CpuCoreSample core = system.Cpu.Cores[i];
                seenCores.Add(core.Index);
                GetOrCreate(_cpuCores, core.Index).Add(core.UtilizationPercent);
            }

            foreach ((int index, NullableRing ring) in _cpuCores)
            {
                if (!seenCores.Contains(index))
                {
                    ring.Add(null);
                }
            }

            HashSet<int> seenNodes = _seenNumaNodes;
            seenNodes.Clear();
            for (int i = 0; i < system.Cpu.NumaNodes.Count; i++)
            {
                CpuNumaNodeSample node = system.Cpu.NumaNodes[i];
                seenNodes.Add(node.NodeIndex);
                GetOrCreate(_numaNodes, node.NodeIndex).Add(node.UtilizationPercent);
            }

            foreach ((int index, NullableRing ring) in _numaNodes)
            {
                if (!seenNodes.Contains(index))
                {
                    ring.Add(null);
                }
            }
        }
        else
        {
            _cpu.Add(null);
            _kernel.Add(null);
            _memory.Add(null);
            AddGapToAll(_cpuCores);
            AddGapToAll(_numaNodes);
        }

        if (diskFresh)
        {
            for (int i = 0; i < system.Disks.Count; i++)
            {
                NullableRing ring = GetOrCreate(_disks, i);
                DiskDeviceMetrics disk = system.Disks[i];
                ring.Add(disk.ActivityPercent.HasValue ? disk.ActivityPercent.Value : null);
                (NullableRing read, NullableRing write) = GetDiskIo(i);
                read.Add(disk.ReadBytesPerSecond.HasValue ? disk.ReadBytesPerSecond.Value : null);
                write.Add(disk.WriteBytesPerSecond.HasValue ? disk.WriteBytesPerSecond.Value : null);
            }

            AppendGapsFrom(_disks, system.Disks.Count);
            foreach ((int index, (NullableRing Read, NullableRing Write) rings) in _diskIo)
            {
                if (index >= system.Disks.Count)
                {
                    rings.Read.Add(null);
                    rings.Write.Add(null);
                }
            }
        }
        else
        {
            AddGapToAll(_disks);
            foreach ((NullableRing read, NullableRing write) in _diskIo.Values)
            {
                read.Add(null);
                write.Add(null);
            }
        }

        if (gpuFresh)
        {
            for (int i = 0; i < system.Gpus.Count; i++)
            {
                GpuAdapterMetrics gpu = system.Gpus[i];
                GetOrCreate(_gpu, i).Add(gpu.UtilizationPercent.HasValue ? gpu.UtilizationPercent.Value : null);
                GetOrCreate(_gpuDedicatedUsed, i).Add(gpu.DedicatedMemoryUsedBytes.HasValue ? gpu.DedicatedMemoryUsedBytes.Value : null);
                GetOrCreate(_gpuSharedUsed, i).Add(gpu.SharedMemoryUsedBytes.HasValue ? gpu.SharedMemoryUsedBytes.Value : null);
                AppendGpuEngines(i, gpu.Engines);
            }

            AppendGpuGaps(system.Gpus.Count);
        }
        else
        {
            AppendGpuGaps(0);
        }

        if (networkFresh)
        {
            HashSet<string> seenAdapters = _seenAdapters;
            seenAdapters.Clear();
            for (int i = 0; i < system.NetworkAdapters.Count; i++)
            {
                NetworkAdapterMetrics adapter = system.NetworkAdapters[i];
                string key = string.IsNullOrEmpty(adapter.Name) ? i.ToString(System.Globalization.CultureInfo.InvariantCulture) : adapter.Name;
                seenAdapters.Add(key);
                (NullableRing send, NullableRing receive) = GetNetwork(key);
                send.Add(adapter.SendMbps.HasValue ? adapter.SendMbps.Value : null);
                receive.Add(adapter.ReceiveMbps.HasValue ? adapter.ReceiveMbps.Value : null);
            }

            foreach (string key in _network.Keys)
            {
                if (!seenAdapters.Contains(key))
                {
                    (NullableRing send, NullableRing receive) = _network[key];
                    send.Add(null);
                    receive.Add(null);
                }
            }
        }
        else
        {
            foreach ((NullableRing send, NullableRing receive) in _network.Values)
            {
                send.Add(null);
                receive.Add(null);
            }
        }

        if (batteryFresh)
        {
            BatteryMetrics battery = system.Battery;
            _batteryCharge.Add(battery.ChargePercent.HasValue ? battery.ChargePercent.Value : null);
            double? power = battery.DischargePowerWatts.HasValue
                ? battery.DischargePowerWatts.Value
                : batteryHardware?.DischargePowerWatts;
            _batteryPower.Add(power);
        }
        else
        {
            _batteryCharge.Add(null);
            _batteryPower.Add(null);
        }

        PruneEmptyDeviceSeries();
    }

    /// <summary>
    /// Drops device rings once every sample they held has aged out of the fixed window. A device
    /// that reappears later starts a fresh all-gap ring, so no historical value is lost and
    /// device churn cannot retain ring buffers forever.
    /// </summary>
    private void PruneEmptyDeviceSeries()
    {
        PruneEmpty(_cpuCores);
        PruneEmpty(_numaNodes);
        PruneEmpty(_disks);
        PruneEmpty(_gpu);
        PruneEmpty(_gpuDedicatedUsed);
        PruneEmpty(_gpuSharedUsed);
        PruneEmpty(_diskIo);
        PruneEmpty(_network);

        foreach ((int index, Dictionary<string, NullableRing> engines) in _gpuEngines)
        {
            _emptyGpuEngineNames.Clear();
            foreach ((string name, NullableRing ring) in engines)
            {
                if (!ring.HasValues)
                {
                    _emptyGpuEngineNames.Add(name);
                }
            }

            for (int i = 0; i < _emptyGpuEngineNames.Count; i++)
            {
                engines.Remove(_emptyGpuEngineNames[i]);
            }

            if (engines.Count == 0)
            {
                _emptyGpuEngineAdapterKeys.Add(index);
            }
        }

        for (int i = 0; i < _emptyGpuEngineAdapterKeys.Count; i++)
        {
            _gpuEngines.Remove(_emptyGpuEngineAdapterKeys[i]);
        }

        _emptyGpuEngineAdapterKeys.Clear();
    }

    private void PruneEmpty(Dictionary<int, NullableRing> map)
    {
        if (map.Count == 0)
        {
            return;
        }

        _emptyIntKeys.Clear();
        foreach ((int index, NullableRing ring) in map)
        {
            if (!ring.HasValues)
            {
                _emptyIntKeys.Add(index);
            }
        }

        for (int i = 0; i < _emptyIntKeys.Count; i++)
        {
            map.Remove(_emptyIntKeys[i]);
        }
    }

    private void PruneEmpty(Dictionary<int, (NullableRing Read, NullableRing Write)> map)
    {
        if (map.Count == 0)
        {
            return;
        }

        _emptyDiskIoKeys.Clear();
        foreach ((int index, (NullableRing Read, NullableRing Write) rings) in map)
        {
            if (!rings.Read.HasValues && !rings.Write.HasValues)
            {
                _emptyDiskIoKeys.Add(index);
            }
        }

        for (int i = 0; i < _emptyDiskIoKeys.Count; i++)
        {
            map.Remove(_emptyDiskIoKeys[i]);
        }
    }

    private void PruneEmpty(Dictionary<string, (NullableRing Send, NullableRing Receive)> map)
    {
        if (map.Count == 0)
        {
            return;
        }

        _emptyNetworkKeys.Clear();
        foreach ((string key, (NullableRing Send, NullableRing Receive) rings) in map)
        {
            if (!rings.Send.HasValues && !rings.Receive.HasValues)
            {
                _emptyNetworkKeys.Add(key);
            }
        }

        for (int i = 0; i < _emptyNetworkKeys.Count; i++)
        {
            map.Remove(_emptyNetworkKeys[i]);
        }
    }

    private static bool IsFresh(IReadOnlyList<SourceSnapshotState>? sourceStates, string sourceName)
    {
        if (sourceStates is null || sourceStates.Count == 0)
        {
            return true;
        }

        for (int i = 0; i < sourceStates.Count; i++)
        {
            if (string.Equals(sourceStates[i].SourceName, sourceName, StringComparison.Ordinal))
            {
                return sourceStates[i].Status == SourceFreshness.Fresh;
            }
        }

        // Source not present in the snapshot: keep the legacy behavior of plotting whatever the
        // system metrics carry (for example a test snapshot without optional sources).
        return true;
    }

    private static void AddGapToAll(Dictionary<int, NullableRing> map)
    {
        foreach (NullableRing ring in map.Values)
        {
            ring.Add(null);
        }
    }

    private static NullableRing GetOrCreate(Dictionary<int, NullableRing> map, int index)
    {
        if (!map.TryGetValue(index, out NullableRing? ring))
        {
            ring = new NullableRing();
            map.Add(index, ring);
        }

        return ring;
    }

    private void AppendGpuEngines(int gpuIndex, IReadOnlyList<GpuEngineSample> engines)
    {
        if (!_gpuEngines.TryGetValue(gpuIndex, out Dictionary<string, NullableRing>? map))
        {
            map = new Dictionary<string, NullableRing>(StringComparer.OrdinalIgnoreCase);
            _gpuEngines.Add(gpuIndex, map);
        }

        HashSet<string> seen = _seenGpuEngines;
        seen.Clear();
        for (int i = 0; i < engines.Count; i++)
        {
            GpuEngineSample engine = engines[i];
            if (string.IsNullOrEmpty(engine.EngineType))
            {
                continue;
            }

            seen.Add(engine.EngineType);
            if (!map.TryGetValue(engine.EngineType, out NullableRing? ring))
            {
                ring = new NullableRing();
                map.Add(engine.EngineType, ring);
            }

            ring.Add(engine.UtilizationPercent);
        }

        foreach ((string name, NullableRing ring) in map)
        {
            if (!seen.Contains(name))
            {
                ring.Add(null);
            }
        }
    }

    private void AppendGpuGaps(int firstMissingIndex)
    {
        AppendGapsFrom(_gpu, firstMissingIndex);
        AppendGapsFrom(_gpuDedicatedUsed, firstMissingIndex);
        AppendGapsFrom(_gpuSharedUsed, firstMissingIndex);
        foreach ((int index, Dictionary<string, NullableRing> map) in _gpuEngines)
        {
            if (index < firstMissingIndex)
            {
                continue;
            }

            foreach (NullableRing ring in map.Values)
            {
                ring.Add(null);
            }
        }
    }

    private static void AppendGapsFrom(Dictionary<int, NullableRing> map, int firstMissingIndex)
    {
        foreach ((int index, NullableRing ring) in map)
        {
            if (index >= firstMissingIndex)
            {
                ring.Add(null);
            }
        }
    }

    private (NullableRing Read, NullableRing Write) GetDiskIo(int index)
    {
        if (!_diskIo.TryGetValue(index, out (NullableRing Read, NullableRing Write) rings))
        {
            rings = (new NullableRing(), new NullableRing());
            _diskIo.Add(index, rings);
        }

        return rings;
    }

    private (NullableRing Send, NullableRing Receive) GetNetwork(string adapterKey)
    {
        if (!_network.TryGetValue(adapterKey, out (NullableRing Send, NullableRing Receive) rings))
        {
            rings = (new NullableRing(), new NullableRing());
            _network.Add(adapterKey, rings);
        }

        return rings;
    }
}
