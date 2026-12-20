using System;
using System.Collections.Generic;
using System.IO;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Computes per-process rates from raw counter deltas keyed by <see cref="ProcessKey"/>.
/// First samples always yield N/A for rate metrics (never zero). State is pruned when processes exit.
/// </summary>
public sealed class ProcessMetricsTracker
{
    private readonly Dictionary<ProcessKey, PreviousCounters> _previous = new();

    public int TrackedCount => _previous.Count;

    public ProcessRow[] BuildRows(
        RawProcessBatch batch,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata,
        double deltaSeconds)
    {
        ArgumentNullException.ThrowIfNull(batch);
        int logical = batch.Cpu.LogicalProcessorCount > 0 ? batch.Cpu.LogicalProcessorCount : Environment.ProcessorCount;
        double? baseHz = batch.Cpu.BaseFrequencyMhz.HasValue ? batch.Cpu.BaseFrequencyMhz.Value * 1_000_000d : null;
        double? currentHz = batch.Cpu.CurrentFrequencyMhz.HasValue ? batch.Cpu.CurrentFrequencyMhz.Value * 1_000_000d : null;
        bool hasDelta = deltaSeconds > 0;
        RawProcessSample[] processes = batch.Processes;
        var rows = new ProcessRow[processes.Length];
        var seen = new HashSet<ProcessKey>(processes.Length);

        for (int i = 0; i < processes.Length; i++)
        {
            RawProcessSample raw = processes[i];
            seen.Add(raw.Key);
            PreviousCounters prev = default;
            bool hasPrevious = hasDelta && _previous.TryGetValue(raw.Key, out prev);

            double? cpuPercent = hasPrevious
                ? MetricFormulas.StandardCpuPercent(prev.CpuTime100ns, raw.CpuTime100ns, deltaSeconds, logical)
                : null;

            MetricValue<double> cpuUtility = MetricFormulas.CpuUtilityApprox(
                hasPrevious ? prev.CycleTime : null,
                raw.CycleTime,
                hasPrevious ? prev.CpuTime100ns : null,
                raw.CpuTime100ns,
                hasDelta ? deltaSeconds : 0,
                logical,
                baseHz,
                currentHz);
            double? cpuUtilityPercent = cpuUtility.HasValue ? cpuUtility.Value : null;

            long? diskBytesPerSecond = null;
            long? readBytesPerSecond = null;
            long? writeBytesPerSecond = null;
            if (hasPrevious)
            {
                readBytesPerSecond = Math.Max(0, (long)((raw.ReadTransferBytes - prev.ReadBytes) / deltaSeconds));
                writeBytesPerSecond = Math.Max(0, (long)((raw.WriteTransferBytes - prev.WriteBytes) / deltaSeconds));
                diskBytesPerSecond = readBytesPerSecond + writeBytesPerSecond;
            }

            double? networkMbps = null;
            long? netSendBps = null;
            long? netReceiveBps = null;
            if (network is not null)
            {
                if (network.Processes.TryGetValue(raw.Key.Pid, out NetworkRateSample rate))
                {
                    networkMbps = rate.SendMbps + rate.ReceiveMbps;
                    netSendBps = rate.SendBytesPerSecond;
                    netReceiveBps = rate.ReceiveBytesPerSecond;
                }
                else
                {
                    networkMbps = 0d;
                    netSendBps = 0;
                    netReceiveBps = 0;
                }
            }

            double? gpuPercent = null;
            string? gpuEngine = null;
            long? gpuDedicated = null;
            if (gpu is not null)
            {
                if (gpu.Processes.TryGetValue(raw.Key.Pid, out ProcessGpuSample gpuSample))
                {
                    gpuPercent = gpuSample.UtilizationPercent;
                    gpuEngine = gpuSample.BusiestEngine;
                    gpuDedicated = gpuSample.DedicatedMemoryBytes;
                }
                else
                {
                    gpuPercent = 0d;
                    gpuDedicated = 0;
                }
            }

            ProcessPowerLevel? power = MetricFormulas.EstimatePowerLevel(cpuPercent, gpuPercent, diskBytesPerSecond);

            ProcessMetadata? meta = null;
            metadata?.TryGetValue(raw.Key, out meta);
            string? path = meta?.Path ?? raw.Path;
            string? userName = meta?.UserName ?? raw.UserName;
            string? userSid = meta?.UserSid ?? raw.UserSid;
            bool isElevated = meta?.IsElevated ?? raw.IsElevated;
            bool hasVisibleWindow = meta?.HasVisibleWindow ?? raw.HasVisibleWindow;

            ProcessFlags flags = ProcessFlags.None;
            if (hasVisibleWindow)
            {
                flags |= ProcessFlags.HasVisibleWindow;
            }

            if (raw.IsSuspended)
            {
                flags |= ProcessFlags.Suspended;
            }

            if (raw.IsEfficiencyMode)
            {
                flags |= ProcessFlags.EfficiencyMode;
            }

            if (raw.IsProtected)
            {
                flags |= ProcessFlags.Protected;
            }

            if (isElevated)
            {
                flags |= ProcessFlags.Elevated;
            }

            string status = raw.IsSuspended ? "已挂起" : raw.IsEfficiencyMode ? "效率模式" : "正在运行";

            rows[i] = new ProcessRow(
                raw.Key,
                raw.Name,
                status,
                cpuPercent,
                raw.PrivateWorkingSetBytes,
                diskBytesPerSecond,
                networkMbps,
                gpuPercent,
                power,
                path,
                Grouping.NameFor(raw.Name, path),
                cpuUtilityPercent,
                gpuEngine,
                raw.ParentPid,
                raw.ThreadCount,
                raw.HandleCount,
                userName,
                meta?.CommandLine,
                meta?.Publisher,
                meta?.Signature,
                raw.WorkingSetBytes,
                raw.PagefileBytes,
                readBytesPerSecond,
                writeBytesPerSecond,
                netSendBps,
                netReceiveBps,
                gpuDedicated,
                raw.BasePriority,
                raw.SessionId,
                raw.IsSuspended,
                raw.IsEfficiencyMode,
                raw.IsProtected,
                hasVisibleWindow,
                isElevated,
                flags,
                userSid);

            _previous[raw.Key] = new PreviousCounters(
                raw.CpuTime100ns,
                raw.ReadTransferBytes,
                raw.WriteTransferBytes,
                raw.OtherTransferBytes,
                raw.CycleTime);
        }

        if (_previous.Count > seen.Count)
        {
            var stale = new List<ProcessKey>();
            foreach (ProcessKey key in _previous.Keys)
            {
                if (!seen.Contains(key))
                {
                    stale.Add(key);
                }
            }

            for (int i = 0; i < stale.Count; i++)
            {
                _previous.Remove(stale[i]);
            }
        }

        return rows;
    }

    /// <summary>Clears the baseline so the next sample reports N/A rates (source recovered or resumed).</summary>
    public void ResetBaseline() => _previous.Clear();

    private readonly record struct PreviousCounters(
        long CpuTime100ns,
        long ReadBytes,
        long WriteBytes,
        long OtherBytes,
        long CycleTime);
}

/// <summary>Derives application group keys used by the Apps view and group headers.</summary>
public static class Grouping
{
    public static string NameFor(string processName, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            string fromPath = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrWhiteSpace(fromPath))
            {
                return fromPath;
            }
        }

        string name = processName;
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return string.IsNullOrWhiteSpace(name) ? processName : name;
    }
}
