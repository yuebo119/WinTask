using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Per-process GPU utilization slice kept from the busiest GPU Engine instance.</summary>
internal readonly record struct GpuProcessObservation(double UtilizationPercent, string EngineType, uint LuidHigh, uint LuidLow);

/// <summary>Aggregated engine list and busiest engine for one adapter.</summary>
internal readonly record struct GpuAdapterAggregation(string? BusiestEngine, double? UtilizationPercent, IReadOnlyList<GpuEngineSample> Engines);

/// <summary>
/// Aggregates parsed PDH "GPU Engine" counter instances by physical engine identity
/// (LUID + phys ordinal + engine ordinal). DirectX/Task Manager semantics:
/// each process instance is a share of one physical engine, so sibling process shares on the
/// same engine are summed (clamped 0–100) before the busiest engine determines adapter GPU%.
/// Per-process GPU% keeps its own busiest-instance max. Pure state + accumulation so fixed
/// fixtures can regression-test aggregation without a GPU.
/// </summary>
internal sealed class GpuEngineAccumulator
{
    private static readonly GpuAdapterAggregation s_empty = new(null, null, Array.Empty<GpuEngineSample>());
    private readonly Dictionary<(uint High, uint Low), Dictionary<(uint Phys, uint Ordinal), EngineSlot>> _enginesByLuid = new();
    private readonly Dictionary<uint, GpuProcessObservation> _processes = new();
    private readonly HashSet<(uint High, uint Low)> _activeLuids = new();
    private readonly List<(uint Phys, uint Ordinal, string EngineType, double Utilization)> _ordered = new();

    public IReadOnlyDictionary<uint, GpuProcessObservation> Processes => _processes;

    public void Reset()
    {
        _enginesByLuid.Clear();
        _processes.Clear();
        _activeLuids.Clear();
    }

    public void AddActiveLuid(uint high, uint low) => _activeLuids.Add((high, low));

    public bool IsActiveLuid(uint high, uint low) => _activeLuids.Contains((high, low));

    /// <summary>
    /// Adds one parsed instance. Non-finite/negative values and unknown LUIDs are ignored.
    /// Engine identity is (LUID, phys ordinal, engine ordinal); engtype is only a display label.
    /// </summary>
    public void Add(uint pid, uint high, uint low, uint physOrdinal, uint engineOrdinal, string engineType, double utilization)
    {
        if (!double.IsFinite(utilization) || utilization < 0 || !_activeLuids.Contains((high, low)))
        {
            return;
        }

        if (!_enginesByLuid.TryGetValue((high, low), out Dictionary<(uint Phys, uint Ordinal), EngineSlot>? engines))
        {
            engines = new Dictionary<(uint Phys, uint Ordinal), EngineSlot>();
            _enginesByLuid.Add((high, low), engines);
        }

        var engineKey = (physOrdinal, engineOrdinal);
        if (engines.TryGetValue(engineKey, out EngineSlot existing))
        {
            string display = string.CompareOrdinal(existing.EngineType, engineType) <= 0 ? existing.EngineType : engineType;
            engines[engineKey] = new EngineSlot(existing.Utilization + utilization, display);
        }
        else
        {
            engines[engineKey] = new EngineSlot(utilization, engineType);
        }

        if (pid != 0 && (!_processes.TryGetValue(pid, out GpuProcessObservation current) || utilization > current.UtilizationPercent))
        {
            _processes[pid] = new GpuProcessObservation(utilization, engineType, high, low);
        }
    }

    /// <summary>Returns summed physical engine utilization (0–100) and the busiest engine for one LUID.</summary>
    public GpuAdapterAggregation Summarize(uint high, uint low)
    {
        if (!_enginesByLuid.TryGetValue((high, low), out Dictionary<(uint Phys, uint Ordinal), EngineSlot>? engines) || engines.Count == 0)
        {
            return s_empty;
        }

        List<(uint Phys, uint Ordinal, string EngineType, double Utilization)> ordered = _ordered;
        ordered.Clear();
        foreach (KeyValuePair<(uint Phys, uint Ordinal), EngineSlot> pair in engines)
        {
            ordered.Add((pair.Key.Phys, pair.Key.Ordinal, pair.Value.EngineType, Math.Clamp(pair.Value.Utilization, 0d, 100d)));
        }

        ordered.Sort(static (a, b) =>
        {
            int byOrdinal = a.Ordinal.CompareTo(b.Ordinal);
            if (byOrdinal != 0)
            {
                return byOrdinal;
            }

            int byLabel = StringComparer.OrdinalIgnoreCase.Compare(a.EngineType, b.EngineType);
            return byLabel != 0 ? byLabel : a.Phys.CompareTo(b.Phys);
        });

        var samples = new GpuEngineSample[ordered.Count];
        double busiestValue = -1d;
        string? busiest = null;
        for (int i = 0; i < ordered.Count; i++)
        {
            samples[i] = new GpuEngineSample(ordered[i].EngineType, ordered[i].Utilization);
            if (ordered[i].Utilization > busiestValue)
            {
                busiestValue = ordered[i].Utilization;
                busiest = ordered[i].EngineType;
            }
        }

        return new GpuAdapterAggregation(busiest, busiestValue, samples);
    }

    private readonly record struct EngineSlot(double Utilization, string EngineType);
}

/// <summary>
/// Aggregates per-process GPU memory counters. Contract: a process value is the total across its
/// distinct physical adapters (LUIDs); duplicate instances for the same (pid, LUID) represent the
/// same allocation and are deduplicated by taking the maximum instead of being summed again.
/// </summary>
internal sealed class GpuProcessMemoryAccumulator
{
    private readonly Dictionary<(uint Pid, uint High, uint Low), long> _byProcessAdapter = new();
    private readonly Dictionary<uint, long> _totals = new();

    public IReadOnlyDictionary<uint, long> Totals => _totals;

    public void Reset()
    {
        _byProcessAdapter.Clear();
        _totals.Clear();
    }

    public void Add(uint pid, uint high, uint low, long bytes)
    {
        if (pid == 0)
        {
            return;
        }

        long value = Math.Max(0, bytes);
        var key = (pid, high, low);
        if (_byProcessAdapter.TryGetValue(key, out long existing))
        {
            long next = Math.Max(existing, value);
            if (next == existing)
            {
                return;
            }

            _byProcessAdapter[key] = next;
            _totals[pid] = _totals.GetValueOrDefault(pid) + (next - existing);
            return;
        }

        _byProcessAdapter[key] = value;
        _totals[pid] = _totals.GetValueOrDefault(pid) + value;
    }
}
