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
    private readonly HashSet<ProcessKey> _seen = new();
    private readonly List<ProcessKey> _stale = new();

    public int TrackedCount => _previous.Count;

    /// <summary>Computes rates and writes directly into the target column buffer (no per-row objects).</summary>
    public int BuildColumns(
        RawProcessBatch batch,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata,
        double deltaSeconds,
        ProcessColumns columns)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(columns);
        int logical = batch.Cpu.LogicalProcessorCount > 0 ? batch.Cpu.LogicalProcessorCount : Environment.ProcessorCount;
        double? baseHz = batch.Cpu.BaseFrequencyMhz.HasValue ? batch.Cpu.BaseFrequencyMhz.Value * 1_000_000d : null;
        double? currentHz = batch.Cpu.CurrentFrequencyMhz.HasValue ? batch.Cpu.CurrentFrequencyMhz.Value * 1_000_000d : null;
        bool hasDelta = deltaSeconds > 0;
        RawProcessSample[] processes = batch.Processes;
        int count = processes.Length;
        columns.EnsureCapacity(count);
        HashSet<ProcessKey> seen = _seen;
        seen.Clear();

        ProcessKey[] keys = columns.Keys;
        string[] names = columns.Names;
        string[] statuses = columns.Statuses;
        string?[] paths = columns.Paths;
        string?[] groupNames = columns.GroupNames;
        string?[] gpuEngines = columns.GpuEngines;
        string?[] userNames = columns.UserNames;
        string?[] commandLines = columns.CommandLines;
        string?[] publishers = columns.Publishers;
        string?[] signatures = columns.Signatures;
        string?[] userSids = columns.UserSids;
        string?[] displayNames = columns.DisplayNames;
        string?[] applicationNames = columns.ApplicationNames;
        string?[] packageGroupKeys = columns.PackageGroupKeys;
        string?[] packageLogoPaths = columns.PackageLogoPaths;
        double?[] cpuPercents = columns.CpuPercents;
        double?[] memoryBytes = columns.MemoryBytes;
        double?[] diskBytesPerSecond = columns.DiskBytesPerSecond;
        double?[] networkMbps = columns.NetworkMbps;
        double?[] gpuPercents = columns.GpuPercents;
        double?[] cpuUtilityPercents = columns.CpuUtilityPercents;
        ProcessPowerLevel?[] powers = columns.Powers;
        uint[] parentPids = columns.ParentPids;
        int[] threadCounts = columns.ThreadCounts;
        int[] handleCounts = columns.HandleCounts;
        int[] sessionIds = columns.SessionIds;
        long?[] workingSetBytes = columns.WorkingSetBytes;
        long?[] commitBytes = columns.CommitBytes;
        long?[] readRates = columns.ReadBytesPerSecond;
        long?[] writeRates = columns.WriteBytesPerSecond;
        long?[] otherRates = columns.OtherBytesPerSecond;
        double?[] readIops = columns.ReadOperationsPerSecond;
        double?[] writeIops = columns.WriteOperationsPerSecond;
        double?[] otherIops = columns.OtherOperationsPerSecond;
        long?[] netSendRates = columns.NetworkSendBytesPerSecond;
        long?[] netReceiveRates = columns.NetworkReceiveBytesPerSecond;
        long?[] gpuDedicatedBytes = columns.GpuDedicatedMemoryBytes;
        int?[] priorityClasses = columns.PriorityClasses;
        ProcessFlags[] flagsBuffer = columns.Flags;

        for (int i = 0; i < count; i++)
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

            long? diskBytes = null;
            long? readBytes = null;
            long? writeBytes = null;
            long? otherBytes = null;
            double? readOps = null;
            double? writeOps = null;
            double? otherOps = null;
            if (hasPrevious)
            {
                readBytes = Math.Max(0, (long)((raw.ReadTransferBytes - prev.ReadBytes) / deltaSeconds));
                writeBytes = Math.Max(0, (long)((raw.WriteTransferBytes - prev.WriteBytes) / deltaSeconds));
                otherBytes = Math.Max(0, (long)((raw.OtherTransferBytes - prev.OtherBytes) / deltaSeconds));
                // Default "Disk" column keeps the Task Manager-comparable read+write throughput;
                // other I/O and IOPS are exposed separately in details (docs/wintask-metrics-spec.md §3.1).
                diskBytes = readBytes + writeBytes;
                readOps = Math.Max(0d, (raw.ReadOperationCount - prev.ReadOps) / deltaSeconds);
                writeOps = Math.Max(0d, (raw.WriteOperationCount - prev.WriteOps) / deltaSeconds);
                otherOps = Math.Max(0d, (raw.OtherOperationCount - prev.OtherOps) / deltaSeconds);
            }

            double? netMbps = null;
            long? netSendBps = null;
            long? netReceiveBps = null;
            if (network is not null)
            {
                if (network.Processes.TryGetValue(raw.Key.Pid, out NetworkRateSample rate))
                {
                    netMbps = rate.SendMbps + rate.ReceiveMbps;
                    netSendBps = rate.SendBytesPerSecond;
                    netReceiveBps = rate.ReceiveBytesPerSecond;
                }
                else
                {
                    netMbps = 0d;
                    netSendBps = 0;
                    netReceiveBps = 0;
                }
            }

            double? gpuPercent = null;
            string? gpuEngine = null;
            long? gpuDedicated = null;
            if (gpu is { IsReady: true })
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

            ProcessPowerLevel? power = MetricFormulas.EstimatePowerLevel(cpuPercent, gpuPercent, diskBytes);

            ProcessMetadata? meta = null;
            metadata?.TryGetValue(raw.Key, out meta);
            string? path = meta?.Path ?? raw.Path;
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

            if (raw.IsHung)
            {
                flags |= ProcessFlags.Hung;
            }

            if (raw.Is32Bit)
            {
                flags |= ProcessFlags.Is32Bit;
            }

            if (isElevated)
            {
                flags |= ProcessFlags.Elevated;
            }

            keys[i] = raw.Key;
            names[i] = raw.Name;
            statuses[i] = raw.IsSuspended ? "已挂起" : raw.IsHung ? "无响应" : raw.IsEfficiencyMode ? "效率模式" : "正在运行";
            paths[i] = path;
            groupNames[i] = Grouping.NameFor(raw.Name, path);
            packageGroupKeys[i] = Grouping.PackageKeyFor(meta);
            packageLogoPaths[i] = meta?.PackageLogoPath;
            gpuEngines[i] = gpuEngine;
            userNames[i] = meta?.UserName ?? raw.UserName;
            commandLines[i] = meta?.CommandLine;
            publishers[i] = meta?.Publisher;
            signatures[i] = meta?.Signature;
            userSids[i] = meta?.UserSid ?? raw.UserSid;
            string? packageDisplayName = string.IsNullOrWhiteSpace(meta?.PackageDisplayName) ? null : meta!.PackageDisplayName;
            displayNames[i] = packageDisplayName ?? meta?.DisplayName;
            applicationNames[i] = packageDisplayName ?? meta?.ApplicationName;
            cpuPercents[i] = cpuPercent;
            memoryBytes[i] = raw.PrivateWorkingSetBytes;
            diskBytesPerSecond[i] = diskBytes;
            networkMbps[i] = netMbps;
            gpuPercents[i] = gpuPercent;
            cpuUtilityPercents[i] = cpuUtilityPercent;
            powers[i] = power;
            parentPids[i] = raw.ParentPid;
            threadCounts[i] = raw.ThreadCount;
            handleCounts[i] = raw.HandleCount;
            sessionIds[i] = raw.SessionId;
            workingSetBytes[i] = raw.WorkingSetBytes;
            commitBytes[i] = raw.PagefileBytes;
            readRates[i] = readBytes;
            writeRates[i] = writeBytes;
            otherRates[i] = otherBytes;
            readIops[i] = readOps;
            writeIops[i] = writeOps;
            otherIops[i] = otherOps;
            netSendRates[i] = netSendBps;
            netReceiveRates[i] = netReceiveBps;
            gpuDedicatedBytes[i] = gpuDedicated;
            priorityClasses[i] = raw.BasePriority;
            flagsBuffer[i] = flags;

            _previous[raw.Key] = new PreviousCounters(
                raw.CpuTime100ns,
                raw.ReadTransferBytes,
                raw.WriteTransferBytes,
                raw.OtherTransferBytes,
                raw.ReadOperationCount,
                raw.WriteOperationCount,
                raw.OtherOperationCount,
                raw.CycleTime);
        }

        columns.Count = count;
        if (_previous.Count > seen.Count)
        {
            List<ProcessKey> stale = _stale;
            stale.Clear();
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

        return count;
    }

    /// <summary>Compatibility helper for unit tests/synthetic callers; production sampling uses <see cref="BuildColumns"/>.</summary>
    public ProcessRow[] BuildRows(
        RawProcessBatch batch,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata,
        double deltaSeconds)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var columns = new ProcessColumns(batch.Processes.Length);
        int count = BuildColumns(batch, gpu, network, metadata, deltaSeconds, columns);
        var rows = new ProcessRow[count];
        for (int i = 0; i < count; i++)
        {
            rows[i] = columns.Row(i).ToRow();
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
        long ReadOps,
        long WriteOps,
        long OtherOps,
        long CycleTime);
}

/// <summary>Derives application group keys used by the Apps view and group headers.</summary>
public static class Grouping
{
    public const string PackageFamilyPrefix = "pfn:";
    public const string AppUserModelPrefix = "aumid:";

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

    /// <summary>Returns the stable package group key for a packaged process, or null for unpackaged processes.</summary>
    public static string? PackageKeyFor(ProcessMetadata? metadata)
    {
        if (metadata is null)
        {
            return null;
        }

        string? aumid = Clean(metadata.ApplicationUserModelId);
        string? family = Clean(metadata.PackageFamilyName)
            ?? DeriveFamilyName(metadata.PackageFullName)
            ?? DeriveFamilyFromAumid(aumid);
        if (family is null)
        {
            return null;
        }

        if (metadata.PackageIsMultiApp && aumid is not null)
        {
            return AppUserModelPrefix + aumid;
        }

        return PackageFamilyPrefix + family;
    }

    public static bool IsPackageKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && (key.StartsWith(PackageFamilyPrefix, StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(AppUserModelPrefix, StringComparison.OrdinalIgnoreCase));

    public static string? DeriveFamilyName(string? packageFullName)
    {
        string? full = Clean(packageFullName);
        if (full is null)
        {
            return null;
        }

        int first = full.IndexOf('_');
        int last = full.LastIndexOf('_');
        if (first <= 0 || last <= first || last >= full.Length - 1)
        {
            return null;
        }

        return full[..first] + "_" + full[(last + 1)..];
    }

    public static string? DeriveFamilyFromAumid(string? aumid)
    {
        string? value = Clean(aumid);
        if (value is null)
        {
            return null;
        }

        int separator = value.IndexOf('!');
        if (separator <= 0 || separator >= value.Length - 1)
        {
            return null;
        }

        return value[..separator];
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
