using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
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
    private readonly Dictionary<uint, int> _rowIndexByPid = new();
    private readonly Dictionary<uint, PidOwnerEntry> _lastPidOwners = new();
    private readonly List<(uint Pid, PidOwnerEntry Entry)> _pidOwnerTrimCandidates = new();
    private readonly HashSet<uint> _ownerChain = new();
    private const int MaxPidOwners = 4096;
    private const int PidOwnerRetentionGenerations = 300;
    private const long PidOwnerRetentionMs = 300_000;
    private const int RejectOwnerAfterHost = 0;
    private const int RejectUnknownCreation = 1;
    private const int RejectMissingOrInvalid = 2;
    private const int RejectSystemHost = 3;
    private const int RejectCycle = 4;
    private const int OverlayRejectPidReused = 0;
    private const int OverlayRejectLateBeforeProcess = 1;
    private const long OverlayGenerationToleranceMs = 2_000;
    private const long FileTimeEpochOffsetMs = 11_644_473_600_000L;
    private string?[] _baseKeys = [];
    private ProcessIdentitySource[] _baseSources = [];
    private readonly long[] _workUnitRejections = new long[5];
    private readonly long[] _overlayRejections = new long[2];
    private long _pidOwnerGeneration;

    public int TrackedCount => _previous.Count;

    internal int TrackedPidOwnerCount => _lastPidOwners.Count;

    /// <summary>GR-04 diagnostics: owner creation time later than host (PID reuse / invalid mapping).</summary>
    public long WorkUnitRejectedOwnerAfterHost => Interlocked.Read(ref _workUnitRejections[RejectOwnerAfterHost]);

    /// <summary>GR-04 diagnostics: creation time missing/unknown; conservatively fell back to own identity.</summary>
    public long WorkUnitRejectedUnknownCreation => Interlocked.Read(ref _workUnitRejections[RejectUnknownCreation]);

    /// <summary>Diagnostics: host/owner missing from snapshot or invalid/self mapping.</summary>
    public long WorkUnitRejectedMissingOrInvalid => Interlocked.Read(ref _workUnitRejections[RejectMissingOrInvalid]);

    /// <summary>Diagnostics: system-host boundary refused ownership.</summary>
    public long WorkUnitRejectedSystemHost => Interlocked.Read(ref _workUnitRejections[RejectSystemHost]);

    /// <summary>Diagnostics: owner chain cycle or depth limit exceeded.</summary>
    public long WorkUnitRejectedCycle => Interlocked.Read(ref _workUnitRejections[RejectCycle]);

    /// <summary>Overlay assignments dropped because the PID now belongs to a newer ProcessKey.</summary>
    public long OverlayRejectedPidReused => Interlocked.Read(ref _overlayRejections[OverlayRejectPidReused]);

    /// <summary>Overlay assignments dropped because the sample predates the current process creation time.</summary>
    public long OverlayRejectedLateBeforeProcess => Interlocked.Read(ref _overlayRejections[OverlayRejectLateBeforeProcess]);

    /// <summary>Computes rates and writes directly into the target column buffer (no per-row objects).</summary>
    public int BuildColumns(
        RawProcessBatch batch,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata,
        double deltaSeconds,
        ProcessColumns columns,
        WorkUnitOwnershipBatch? workUnit = null,
        long gpuSampledAtUnixMs = 0,
        long networkSampledAtUnixMs = 0)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(columns);
        int logical = batch.Cpu.LogicalProcessorCount > 0 ? batch.Cpu.LogicalProcessorCount : Environment.ProcessorCount;
        double? baseHz = batch.Cpu.BaseFrequencyMhz.HasValue ? batch.Cpu.BaseFrequencyMhz.Value * 1_000_000d : null;
        double? currentHz = batch.Cpu.CurrentFrequencyMhz.HasValue ? batch.Cpu.CurrentFrequencyMhz.Value * 1_000_000d : null;
        bool hasDelta = deltaSeconds > 0;
        long ownerGeneration = ++_pidOwnerGeneration;
        RawProcessSample[] processes = batch.Processes;
        int count = batch.Count;
        HashSet<string>? inferredMultiAppFamilies = FindInferredMultiAppFamilies(processes, metadata);
        columns.EnsureCapacity(count);
        HashSet<ProcessKey> seen = _seen;
        seen.Clear();
        _rowIndexByPid.Clear();
        if (_baseKeys.Length < count)
        {
            _baseKeys = new string?[count];
            _baseSources = new ProcessIdentitySource[count];
        }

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
        string?[] groupKeys = columns.GroupKeys;
        ProcessIdentitySource[] identitySources = columns.IdentitySources;
        uint[] workUnitOwnerPids = columns.WorkUnitOwnerPids;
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

        int row = 0;
        for (int i = 0; i < count; i++)
        {
            RawProcessSample raw = processes[i];
            if (raw.Key.Pid == 0)
            {
                // PID 0 (System Idle Process) represents kernel idle time, not a process workload.
                // It is excluded at the capture boundary so no display/history/diagnostic consumer
                // ever sees a pseudo row (system CPU comes from the system counters).
                continue;
            }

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

            // PID-keyed source overlays (ETW network, PDH GPU) cannot be matched to a recycled PID
            // with certainty: when a PID now belongs to a different ProcessKey (creation time),
            // drop the attribution instead of charging the old process's sample to the new one.
            bool pidReused = _lastPidOwners.TryGetValue(raw.Key.Pid, out PidOwnerEntry owner) && !owner.Key.Equals(raw.Key);
            bool networkAllowed = network is { IsReady: true } && !pidReused
                && ProcessExistedAt(raw.Key, networkSampledAtUnixMs);
            bool gpuAllowed = gpu is { IsReady: true } && !pidReused
                && ProcessExistedAt(raw.Key, gpuSampledAtUnixMs);
            RecordOverlayRejection(network is { IsReady: true }, networkAllowed, pidReused, raw.Key, networkSampledAtUnixMs);
            RecordOverlayRejection(gpu is { IsReady: true }, gpuAllowed, pidReused, raw.Key, gpuSampledAtUnixMs);

            double? netMbps = null;
            long? netSendBps = null;
            long? netReceiveBps = null;
            if (networkAllowed)
            {
                if (network!.Processes.TryGetValue(raw.Key.Pid, out NetworkRateSample rate))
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
            if (gpuAllowed)
            {
                if (gpu!.Processes.TryGetValue(raw.Key.Pid, out ProcessGpuSample gpuSample))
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

            if (meta?.IsCritical == true)
            {
                flags |= ProcessFlags.Critical;
            }

            if (isElevated)
            {
                flags |= ProcessFlags.Elevated;
            }

            bool hasPackageKey = Grouping.TryPackageKey(
                meta,
                meta?.PackageIsMultiApp == true || IsInferredMultiApp(meta, inferredMultiAppFamilies),
                out string? packageKey,
                out ProcessIdentitySource packageSource);
            string? baseKey = null;
            ProcessIdentitySource baseSource = ProcessIdentitySource.None;
            if (hasPackageKey)
            {
                baseKey = packageKey;
                baseSource = packageSource;
            }
            else if (!string.IsNullOrWhiteSpace(path))
            {
                baseKey = Grouping.PathKeyFor(path, raw.SessionId);
                baseSource = ProcessIdentitySource.ExecutablePath;
            }

            _baseKeys[row] = baseKey;
            _baseSources[row] = baseSource;
            _rowIndexByPid[raw.Key.Pid] = row;

            keys[row] = raw.Key;
            names[row] = raw.Name;
            statuses[row] = raw.IsSuspended ? "已挂起" : raw.IsHung ? "无响应" : raw.IsEfficiencyMode ? "效率模式" : "正在运行";
            paths[row] = path;
            groupNames[row] = Grouping.NameFor(raw.Name, path);
            packageGroupKeys[row] = packageKey;
            packageLogoPaths[row] = meta?.PackageLogoPath;
            groupKeys[row] = baseKey;
            identitySources[row] = baseSource;
            workUnitOwnerPids[row] = 0;
            gpuEngines[row] = gpuEngine;
            userNames[row] = meta?.UserName ?? raw.UserName;
            commandLines[row] = meta?.CommandLine;
            publishers[row] = meta?.Publisher;
            signatures[row] = meta?.Signature;
            userSids[row] = meta?.UserSid ?? raw.UserSid;
            string? packageDisplayName = string.IsNullOrWhiteSpace(meta?.PackageDisplayName) ? null : meta!.PackageDisplayName;
            displayNames[row] = packageDisplayName ?? meta?.DisplayName;
            applicationNames[row] = packageDisplayName ?? meta?.ApplicationName;
            cpuPercents[row] = cpuPercent;
            memoryBytes[row] = raw.PrivateWorkingSetBytes;
            diskBytesPerSecond[row] = diskBytes;
            networkMbps[row] = netMbps;
            gpuPercents[row] = gpuPercent;
            cpuUtilityPercents[row] = cpuUtilityPercent;
            powers[row] = power;
            parentPids[row] = raw.ParentPid;
            threadCounts[row] = raw.ThreadCount;
            handleCounts[row] = raw.HandleCount;
            sessionIds[row] = raw.SessionId;
            workingSetBytes[row] = raw.WorkingSetBytes;
            commitBytes[row] = raw.PagefileBytes;
            readRates[row] = readBytes;
            writeRates[row] = writeBytes;
            otherRates[row] = otherBytes;
            readIops[row] = readOps;
            writeIops[row] = writeOps;
            otherIops[row] = otherOps;
            netSendRates[row] = netSendBps;
            netReceiveRates[row] = netReceiveBps;
            gpuDedicatedBytes[row] = gpuDedicated;
            // PriorityClass is the real Win32 priority class resolved on demand by metadata; raw
            // BasePriority is an NT scheduling value and must not be shown as the UI priority.
            priorityClasses[row] = meta?.PriorityClass;
            flagsBuffer[row] = flags;
            _lastPidOwners[raw.Key.Pid] = new PidOwnerEntry(raw.Key, ownerGeneration, batch.TimestampUnixMs);
            row++;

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

        int outputCount = row;
        ApplyWorkUnitOwnership(workUnit, outputCount, names, paths, keys, sessionIds, groupKeys, identitySources, workUnitOwnerPids);
        columns.Count = outputCount;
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

        TrimPidOwners(ownerGeneration, batch.TimestampUnixMs);
        return outputCount;
    }

    private void TrimPidOwners(long generation, long nowUnixMs)
    {
        int count = _lastPidOwners.Count;
        if (count == 0)
        {
            return;
        }

        // Periodically sweep owners that have been gone beyond the reuse guard window, and
        // always trim when over capacity. Exited identities are evicted oldest-first before
        // live ones so recent PIDs keep their reuse guard as long as the budget allows.
        bool sweepExpired = (generation & 31) == 0;
        if (count <= MaxPidOwners && !sweepExpired)
        {
            return;
        }

        List<(uint Pid, PidOwnerEntry Entry)> candidates = _pidOwnerTrimCandidates;
        candidates.Clear();
        foreach (KeyValuePair<uint, PidOwnerEntry> pair in _lastPidOwners)
        {
            candidates.Add((pair.Key, pair.Value));
        }

        candidates.Sort((left, right) =>
        {
            int cmp = OwnerEvictionPriority(left.Entry, generation, nowUnixMs)
                .CompareTo(OwnerEvictionPriority(right.Entry, generation, nowUnixMs));
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = left.Entry.Generation.CompareTo(right.Entry.Generation);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = left.Entry.LastSeenUnixMs.CompareTo(right.Entry.LastSeenUnixMs);
            if (cmp != 0)
            {
                return cmp;
            }

            return left.Pid.CompareTo(right.Pid);
        });

        int removeCount = Math.Max(0, candidates.Count - MaxPidOwners);
        for (int i = 0; i < candidates.Count; i++)
        {
            PidOwnerEntry entry = candidates[i].Entry;
            bool expired = IsExpiredOwner(entry, generation, nowUnixMs);
            if (i < removeCount || (expired && (sweepExpired || entry.Generation != generation)))
            {
                _lastPidOwners.Remove(candidates[i].Pid);
            }
            else if (i >= removeCount && OwnerEvictionPriority(entry, generation, nowUnixMs) != 0)
            {
                break;
            }
        }
    }

    private static int OwnerEvictionPriority(in PidOwnerEntry entry, long generation, long nowUnixMs)
    {
        if (entry.Generation == generation)
        {
            return 2;
        }

        return IsExpiredOwner(entry, generation, nowUnixMs) ? 0 : 1;
    }

    private static bool IsExpiredOwner(in PidOwnerEntry entry, long generation, long nowUnixMs)
    {
        if (generation - entry.Generation > PidOwnerRetentionGenerations)
        {
            return true;
        }

        return nowUnixMs > 0
            && entry.LastSeenUnixMs > 0
            && nowUnixMs >= entry.LastSeenUnixMs
            && nowUnixMs - entry.LastSeenUnixMs >= PidOwnerRetentionMs;
    }

    private void ApplyWorkUnitOwnership(
        WorkUnitOwnershipBatch? workUnit,
        int count,
        string[] names,
        string?[] paths,
        ProcessKey[] keys,
        int[] sessionIds,
        string?[] groupKeys,
        ProcessIdentitySource[] identitySources,
        uint[] workUnitOwnerPids)
    {
        if (workUnit is null || workUnit.Owners.Count == 0 || count == 0)
        {
            return;
        }

        foreach ((uint hostPid, uint ownerPid) in workUnit.Owners)
        {
            if (hostPid == 0 || ownerPid == 0 || hostPid == ownerPid
                || !_rowIndexByPid.TryGetValue(hostPid, out int hostIndex)
                || !_rowIndexByPid.TryGetValue(ownerPid, out int ownerIndex))
            {
                Interlocked.Increment(ref _workUnitRejections[RejectMissingOrInvalid]);
                continue;
            }

            if (Grouping.IsSystemHostProcess(names[hostIndex], paths[hostIndex])
                || Grouping.IsSystemHostProcess(names[ownerIndex], paths[ownerIndex]))
            {
                Interlocked.Increment(ref _workUnitRejections[RejectSystemHost]);
                continue;
            }

            _ownerChain.Clear();
            _ownerChain.Add(hostPid);
            uint current = ownerPid;
            bool valid = true;
            while (workUnit.Owners.TryGetValue(current, out uint next)
                && next != 0
                && next != current
                && _rowIndexByPid.TryGetValue(next, out ownerIndex))
            {
                if (!_ownerChain.Add(current) || _ownerChain.Count > 8)
                {
                    valid = false;
                    break;
                }

                current = next;
            }

            if (!valid || !_ownerChain.Add(current))
            {
                Interlocked.Increment(ref _workUnitRejections[RejectCycle]);
                continue;
            }

            ownerIndex = _rowIndexByPid[current];
            if (Grouping.IsSystemHostProcess(names[ownerIndex], paths[ownerIndex]))
            {
                Interlocked.Increment(ref _workUnitRejections[RejectSystemHost]);
                continue;
            }

            // GR-04: PDH and the process snapshot are not atomic. A recycled PID can point at a
            // process created after the host; reject that mapping and fall back to the host's own
            // identity. Missing/unknown creation times are handled conservatively the same way.
            long ownerCreated = keys[ownerIndex].CreationTime100ns;
            long hostCreated = keys[hostIndex].CreationTime100ns;
            if (ownerCreated <= 0 || hostCreated <= 0)
            {
                Interlocked.Increment(ref _workUnitRejections[RejectUnknownCreation]);
                continue;
            }

            if (ownerCreated > hostCreated)
            {
                Interlocked.Increment(ref _workUnitRejections[RejectOwnerAfterHost]);
                continue;
            }

            string? resolved = _baseKeys[ownerIndex];
            if (string.IsNullOrEmpty(resolved))
            {
                resolved = Grouping.ProcessFallbackKey(sessionIds[ownerIndex], current, keys[ownerIndex].CreationTime100ns);
            }

            groupKeys[hostIndex] = resolved;
            identitySources[hostIndex] = ProcessIdentitySource.WorkUnitOwner;
            workUnitOwnerPids[hostIndex] = ownerPid;
        }
    }

    /// <summary>
    /// Re-applies late non-NT source overlays onto a copy of the cached base columns without
    /// re-running the NT rate baseline. Used for stale replay and supplementary publishes (RT-05).
    /// </summary>
    public void ApplyOverlays(
        ProcessColumns columns,
        int count,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        WorkUnitOwnershipBatch? workUnit,
        long gpuSampledAtUnixMs = 0,
        long networkSampledAtUnixMs = 0)
    {
        ArgumentNullException.ThrowIfNull(columns);
        int limit = Math.Min(Math.Min(Math.Max(count, 0), columns.Count), _baseKeys.Length);
        if (limit == 0)
        {
            return;
        }

        _rowIndexByPid.Clear();
        double?[] cpuPercents = columns.CpuPercents;
        ProcessPowerLevel?[] powers = columns.Powers;
        double?[] gpuPercents = columns.GpuPercents;
        double?[] diskRates = columns.DiskBytesPerSecond;
        ProcessKey[] keys = columns.Keys;
        long?[] gpuDedicatedBytes = columns.GpuDedicatedMemoryBytes;
        string?[] gpuEngines = columns.GpuEngines;
        double?[] networkMbps = columns.NetworkMbps;
        long?[] netSendRates = columns.NetworkSendBytesPerSecond;
        long?[] netReceiveRates = columns.NetworkReceiveBytesPerSecond;
        string?[] groupKeys = columns.GroupKeys;
        ProcessIdentitySource[] identitySources = columns.IdentitySources;
        uint[] workUnitOwnerPids = columns.WorkUnitOwnerPids;
        for (int i = 0; i < limit; i++)
        {
            uint pid = keys[i].Pid;
            _rowIndexByPid[pid] = i;
            bool pidReused = _lastPidOwners.TryGetValue(pid, out PidOwnerEntry owner) && !owner.Key.Equals(keys[i]);
            bool networkAllowed = network is { IsReady: true } && !pidReused
                && ProcessExistedAt(keys[i], networkSampledAtUnixMs);
            bool gpuAllowed = gpu is { IsReady: true } && !pidReused
                && ProcessExistedAt(keys[i], gpuSampledAtUnixMs);
            RecordOverlayRejection(network is { IsReady: true }, networkAllowed, pidReused, keys[i], networkSampledAtUnixMs);
            RecordOverlayRejection(gpu is { IsReady: true }, gpuAllowed, pidReused, keys[i], gpuSampledAtUnixMs);

            double? netMbps = null;
            long? netSend = null;
            long? netReceive = null;
            if (networkAllowed)
            {
                if (network!.Processes.TryGetValue(pid, out NetworkRateSample rate))
                {
                    netMbps = rate.SendMbps + rate.ReceiveMbps;
                    netSend = rate.SendBytesPerSecond;
                    netReceive = rate.ReceiveBytesPerSecond;
                }
                else
                {
                    netMbps = 0d;
                    netSend = 0;
                    netReceive = 0;
                }
            }

            networkMbps[i] = netMbps;
            netSendRates[i] = netSend;
            netReceiveRates[i] = netReceive;

            double? gpuPercent = null;
            string? gpuEngine = null;
            long? gpuDedicated = null;
            if (gpuAllowed)
            {
                if (gpu!.Processes.TryGetValue(pid, out ProcessGpuSample sample))
                {
                    gpuPercent = sample.UtilizationPercent;
                    gpuEngine = sample.BusiestEngine;
                    gpuDedicated = sample.DedicatedMemoryBytes;
                }
                else
                {
                    gpuPercent = 0d;
                    gpuDedicated = 0;
                }
            }

            gpuPercents[i] = gpuPercent;
            gpuEngines[i] = gpuEngine;
            gpuDedicatedBytes[i] = gpuDedicated;
            powers[i] = MetricFormulas.EstimatePowerLevel(cpuPercents[i], gpuPercent, diskRates[i]);
            groupKeys[i] = _baseKeys[i];
            identitySources[i] = _baseSources[i];
            workUnitOwnerPids[i] = 0;
        }

        if (workUnit is { Owners.Count: > 0 })
        {
            ApplyWorkUnitOwnership(workUnit, limit, columns.Names, columns.Paths, keys, columns.SessionIds, groupKeys, identitySources, workUnitOwnerPids);
        }
    }

    private readonly record struct PidOwnerEntry(ProcessKey Key, long Generation, long LastSeenUnixMs);

    private static bool ProcessExistedAt(ProcessKey key, long sampledAtUnixMs)
    {
        if (sampledAtUnixMs <= 0)
        {
            return true;
        }

        // Synthetic/legacy keys created in tests use small relative values that are not FILETIME
        // wall-clock timestamps; only real process keys (post-1970 FILETIME) are comparable with
        // overlay sample timestamps.
        if (key.CreationTime100ns < FileTimeEpochOffsetMs * 10_000L)
        {
            return true;
        }

        long creationUnixMs = (key.CreationTime100ns / 10_000L) - FileTimeEpochOffsetMs;
        return creationUnixMs > 0 && creationUnixMs <= sampledAtUnixMs + OverlayGenerationToleranceMs;
    }

    private void RecordOverlayRejection(
        bool overlayUsable,
        bool allowed,
        bool pidReused,
        ProcessKey key,
        long sampledAtUnixMs)
    {
        if (!overlayUsable || allowed)
        {
            return;
        }

        int reason = pidReused
            ? OverlayRejectPidReused
            : sampledAtUnixMs > 0 && !ProcessExistedAt(key, sampledAtUnixMs)
                ? OverlayRejectLateBeforeProcess
                : OverlayRejectPidReused;
        Interlocked.Increment(ref _overlayRejections[reason]);
    }

    private static HashSet<string>? FindInferredMultiAppFamilies(
        RawProcessSample[] processes,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata)
    {
        if (metadata is null || metadata.Count == 0 || processes.Length == 0)
        {
            return null;
        }

        Dictionary<string, string>? firstAumidByFamily = null;
        HashSet<string>? multiFamilies = null;
        for (int i = 0; i < processes.Length; i++)
        {
            if (!metadata.TryGetValue(processes[i].Key, out ProcessMetadata? meta)
                || meta is null
                || meta.PackageIsMultiApp
                || meta.PackageManifestKnown
                || !Grouping.TryGetPackageIdentity(meta, out string? family, out string? aumid)
                || family is null
                || aumid is null)
            {
                continue;
            }

            firstAumidByFamily ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!firstAumidByFamily.TryGetValue(family, out string? first))
            {
                firstAumidByFamily.Add(family, aumid);
            }
            else if (!string.Equals(first, aumid, StringComparison.OrdinalIgnoreCase))
            {
                multiFamilies ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                multiFamilies.Add(family);
            }
        }

        return multiFamilies;
    }

    private static bool IsInferredMultiApp(ProcessMetadata? metadata, HashSet<string>? inferredFamilies)
    {
        if (metadata is null
            || inferredFamilies is null
            || inferredFamilies.Count == 0
            || metadata.PackageIsMultiApp
            || metadata.PackageManifestKnown)
        {
            return false;
        }

        return Grouping.TryGetPackageIdentity(metadata, out string? family, out _)
            && family is not null
            && inferredFamilies.Contains(family);
    }

    /// <summary>Compatibility helper for unit tests/synthetic callers; production sampling uses <see cref="BuildColumns"/>.</summary>
    public ProcessRow[] BuildRows(
        RawProcessBatch batch,
        GpuBatch? gpu,
        PerProcessNetworkBatch? network,
        IReadOnlyDictionary<ProcessKey, ProcessMetadata>? metadata,
        double deltaSeconds,
        WorkUnitOwnershipBatch? workUnit = null)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var columns = new ProcessColumns(batch.Count);
        int count = BuildColumns(batch, gpu, network, metadata, deltaSeconds, columns, workUnit);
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

/// <summary>Derives stable internal application group keys and display fallbacks.</summary>
public static class Grouping
{
    public const string PackageFamilyPrefix = "pkg:";
    public const string LegacyPackageFamilyPrefix = "pfn:";
    public const string AppUserModelPrefix = "aumid:";
    public const string ExecutablePrefix = "exe:";
    public const string ProcessPrefix = "proc:";
    private const int KeyCacheLimit = 4096;
    private const int PathCacheLimit = 1024;
    private const int NameCacheLimit = 1024;

    private static readonly object s_cacheGate = new();
    private static readonly Dictionary<(string Path, int Session), string> s_pathKeys = new();
    private static readonly Dictionary<string, string> s_keyPool = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> s_nameByPath = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> s_stemByName = new(StringComparer.Ordinal);

    private static readonly HashSet<string> s_systemHostNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "System Idle Process", "Registry", "Memory Compression", "Secure System", "System Interrupts",
        "smss.exe", "smss", "csrss.exe", "csrss", "wininit.exe", "wininit", "services.exe", "services",
        "lsass.exe", "lsass", "winlogon.exe", "winlogon", "fontdrvhost.exe", "dwm.exe", "svchost.exe",
        "WUDFHost.exe", "LsaIso.exe", "conhost.exe", "dllhost.exe", "RuntimeBroker.exe", "sihost.exe",
        "taskhostw.exe", "ctfmon.exe", "SearchIndexer.exe", "SearchProtocolHost.exe", "SearchFilterHost.exe",
        "spoolsv.exe", "audiodg.exe", "WmiPrvSE.exe",
    };

    public static string NameFor(string processName, string? path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            lock (s_cacheGate)
            {
                if (s_nameByPath.TryGetValue(path!, out string? cached))
                {
                    return cached;
                }
            }

            string fromPath = Path.GetFileNameWithoutExtension(path);
            if (!string.IsNullOrWhiteSpace(fromPath))
            {
                lock (s_cacheGate)
                {
                    if (s_nameByPath.Count >= NameCacheLimit)
                    {
                        s_nameByPath.Clear();
                    }

                    s_nameByPath[path!] = fromPath;
                }

                return fromPath;
            }
        }

        lock (s_cacheGate)
        {
            if (s_stemByName.TryGetValue(processName, out string? cached))
            {
                return cached;
            }
        }

        string name = processName;
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        string result = string.IsNullOrWhiteSpace(name) ? processName : name;
        lock (s_cacheGate)
        {
            if (s_stemByName.Count >= NameCacheLimit)
            {
                s_stemByName.Clear();
            }

            s_stemByName[processName] = result;
        }

        return result;
    }

    /// <summary>Returns the stable package or explicit AUMID group key, never exposing it as display text.</summary>
    public static string? PackageKeyFor(ProcessMetadata? metadata) =>
        TryPackageKey(metadata, out string? key, out _) ? key : null;

    public static bool TryGetPackageIdentity(
        ProcessMetadata? metadata,
        out string? familyName,
        out string? appUserModelId)
    {
        familyName = null;
        appUserModelId = null;
        if (metadata is null)
        {
            return false;
        }

        appUserModelId = Clean(metadata.ApplicationUserModelId);
        familyName = Clean(metadata.PackageFamilyName) ?? DeriveFamilyName(metadata.PackageFullName);
        return familyName is not null || appUserModelId is not null;
    }

    public static bool TryPackageKey(ProcessMetadata? metadata, out string? key, out ProcessIdentitySource source) =>
        TryPackageKey(metadata, metadata?.PackageIsMultiApp == true, out key, out source);

    public static bool TryPackageKey(
        ProcessMetadata? metadata,
        bool isMultiApp,
        out string? key,
        out ProcessIdentitySource source)
    {
        key = null;
        source = ProcessIdentitySource.None;
        if (!TryGetPackageIdentity(metadata, out string? family, out string? aumid))
        {
            return false;
        }

        if (family is not null)
        {
            source = ProcessIdentitySource.PackageIdentity;
            if (isMultiApp && aumid is not null)
            {
                key = Intern(AppUserModelPrefix + aumid);
                source = ProcessIdentitySource.AppUserModelId;
                return true;
            }

            key = Intern(PackageFamilyPrefix + family);
            return true;
        }

        if (aumid is not null)
        {
            key = Intern(AppUserModelPrefix + aumid);
            source = ProcessIdentitySource.AppUserModelId;
            return true;
        }

        return false;
    }

    public static bool IsPackageKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && (key.StartsWith(PackageFamilyPrefix, StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(LegacyPackageFamilyPrefix, StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(AppUserModelPrefix, StringComparison.OrdinalIgnoreCase));

    public static bool IsInternalKey(string? key) =>
        !string.IsNullOrEmpty(key)
        && (IsPackageKey(key)
            || key.StartsWith(ExecutablePrefix, StringComparison.OrdinalIgnoreCase)
            || key.StartsWith(ProcessPrefix, StringComparison.OrdinalIgnoreCase));

    public static ProcessIdentitySource IdentitySourceForPackageKey(string key) =>
        key.StartsWith(AppUserModelPrefix, StringComparison.OrdinalIgnoreCase)
            ? ProcessIdentitySource.AppUserModelId
            : ProcessIdentitySource.PackageIdentity;

    /// <summary>Normalized full executable path plus session, used only as the lower-priority fallback key.</summary>
    public static string PathKeyFor(string path, int sessionId)
    {
        string raw = string.IsNullOrWhiteSpace(path) ? string.Empty : path.Trim();
        if (raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"')
        {
            raw = raw[1..^1].Trim();
        }

        string cacheKey = raw;
        lock (s_cacheGate)
        {
            if (s_pathKeys.TryGetValue((cacheKey, sessionId), out string? cached))
            {
                return cached;
            }
        }

        string normalized;
        try
        {
            normalized = Path.GetFullPath(raw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or System.Security.SecurityException)
        {
            normalized = raw.Replace('/', '\\');
        }

        if (normalized.Length > 3)
        {
            normalized = normalized.TrimEnd('\\');
        }

        string key = Intern(ExecutablePrefix + sessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + normalized);
        lock (s_cacheGate)
        {
            if (s_pathKeys.Count >= PathCacheLimit)
            {
                s_pathKeys.Clear();
            }

            s_pathKeys[(cacheKey, sessionId)] = key;
        }

        return key;
    }

    public static string ProcessFallbackKey(int sessionId, uint pid, long creationTime100ns) =>
        Intern(ProcessPrefix
            + sessionId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":"
            + pid.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":"
            + creationTime100ns.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static bool IsSystemHostName(string name)
    {
        if (s_systemHostNames.Contains(name))
        {
            return true;
        }

        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return s_systemHostNames.Contains(name[..^4]);
        }

        return s_systemHostNames.Contains(name + ".exe");
    }

    /// <summary>
    /// System-host boundary requires both a known host executable name and a Windows installation path.
    /// Missing paths keep the conservative name boundary; third-party same-name binaries stay ordinary.
    /// </summary>
    public static bool IsSystemHostProcess(string name, string? path)
    {
        if (!IsSystemHostName(name))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(path) || IsUnderWindowsDirectory(path);
    }

    public static bool IsUnderWindowsDirectory(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        string windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (!string.IsNullOrEmpty(windowsDirectory))
        {
            string prefix = windowsDirectory.TrimEnd('\\') + "\\";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        int index = path.IndexOf(@"\Windows\", StringComparison.OrdinalIgnoreCase);
        return index == 2 && path.Length > index + 9 && char.IsLetter(path[0]) && path[1] == ':';
    }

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

    private static string Intern(string key)
    {
        lock (s_cacheGate)
        {
            if (s_keyPool.TryGetValue(key, out string? existing))
            {
                return existing;
            }

            if (s_keyPool.Count >= KeyCacheLimit)
            {
                s_keyPool.Clear();
            }

            s_keyPool[key] = key;
            return key;
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
