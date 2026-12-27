using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

/// <summary>
/// Real Windows adapter integration tests (run on a Windows 10 22H2+ machine). Assertions are tolerant
/// of hardware differences (desktop vs laptop, GPU availability) but never allow fabricated values.
/// </summary>
public sealed unsafe class WindowsAdapterIntegrationTests
{
    [Test]
    public async Task Nt_snapshot_reads_processes_cpu_and_memory()
    {
        var source = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> first = await source.ReadAsync();
        await Assert.That(first.IsSuccess).IsTrue();
        RawProcessBatch batch = first.Value;
        RawProcessSample[] processes = batch.Processes.Take(batch.Count).ToArray();
        await Assert.That(batch.Count).IsGreaterThan(10);
        await Assert.That(batch.Count).IsLessThanOrEqualTo(batch.Processes.Length);

        uint selfPid = (uint)Environment.ProcessId;
        RawProcessSample self = processes.First(p => p.Key.Pid == selfPid);
        await Assert.That(self.Name).IsNotEmpty();
        await Assert.That(self.Key.CreationTime100ns).IsGreaterThan(0);
        await Assert.That(self.ThreadCount).IsGreaterThan(0);
        await Assert.That(self.PrivateWorkingSetBytes).IsGreaterThan(0);
        await Assert.That(processes.Any(p => p.Key.Pid == 0 && p.Name == "System Idle Process")).IsTrue();
        await Assert.That(batch.Cpu.ProcessCount).IsEqualTo(batch.Count - 1).Because("PID 0 idle is kept as a raw row but excluded from real process counts");

        await Assert.That(batch.Memory.TotalBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.TotalBytes.Value).IsGreaterThan(256L * 1024 * 1024);
        await Assert.That(batch.Memory.AvailableBytes.Value).IsLessThanOrEqualTo(batch.Memory.TotalBytes.Value);
        await Assert.That(batch.Memory.CommitTotalBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.CommitLimitBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.CachedBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.CompressedBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.CompressedBytes.Value).IsGreaterThanOrEqualTo(0);
        await Assert.That(batch.Memory.PagedPoolBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.NonPagedPoolBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.ModifiedBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.StandbyBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.FreeBytes.HasValue).IsTrue();
        await Assert.That(batch.Memory.ModifiedBytes.Value).IsGreaterThanOrEqualTo(0);
        await Assert.That(batch.Memory.StandbyBytes.Value).IsGreaterThanOrEqualTo(0);
        await Assert.That(batch.Memory.FreeBytes.Value).IsGreaterThanOrEqualTo(0);
        await Assert.That(batch.Cpu.LogicalProcessorCount).IsGreaterThan(0);
        await Assert.That(batch.Cpu.PhysicalCoreCount).IsGreaterThan(0);

        await Task.Delay(350);
        Result<RawProcessBatch> second = await source.ReadAsync();
        await Assert.That(second.IsSuccess).IsTrue();
        RawProcessBatch batch2 = second.Value;
        await Assert.That(batch2.Cpu.TotalPercent.HasValue).IsTrue();
        await Assert.That(batch2.Cpu.TotalPercent.Value).IsBetween(0.0, 100.0);
        await Assert.That(batch2.Cpu.Cores.Count).IsEqualTo(batch2.Cpu.LogicalProcessorCount);
        await Assert.That(batch2.Cpu.UptimeSeconds).IsGreaterThan(0);
        await Assert.That(batch2.Processes.Take(batch2.Count).Any(p => p.CycleTime > 0)).IsTrue();
        await Assert.That(batch2.Cpu.NumaNodes.Count).IsGreaterThanOrEqualTo(1);
        foreach (CpuNumaNodeSample node in batch2.Cpu.NumaNodes)
        {
            await Assert.That(node.UtilizationPercent).IsBetween(0.0, 100.0);
        }

        for (int attempt = 0; attempt < 20 && !batch2.Cpu.Cores.Any(core => core.CurrentFrequencyMhz is > 0); attempt++)
        {
            await Task.Delay(150);
            Result<RawProcessBatch> next = await source.ReadAsync();
            await Assert.That(next.IsSuccess).IsTrue();
            batch2 = next.Value;
        }

        await Assert.That(batch2.Cpu.Cores.Any(core => core.CurrentFrequencyMhz is > 0)).IsTrue().Because("per-logical-processor frequency comes from PDH % Processor Performance × Processor Frequency");
        source.Dispose();
    }

    [Test]
    public async Task Raw_batches_remain_immutable_across_consecutive_reads()
    {
        using var source = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> firstResult = await source.ReadAsync();
        await Assert.That(firstResult.IsSuccess).IsTrue();
        RawProcessBatch first = firstResult.Value;
        int firstCount = first.Count;
        RawProcessSample[] firstCopy = first.Processes.Take(firstCount).ToArray();

        Result<RawProcessBatch> secondResult = await source.ReadAsync();
        await Assert.That(secondResult.IsSuccess).IsTrue();
        RawProcessBatch second = secondResult.Value;
        await Task.Delay(50);
        Result<RawProcessBatch> thirdResult = await source.ReadAsync();
        await Assert.That(thirdResult.IsSuccess).IsTrue();
        RawProcessBatch third = thirdResult.Value;

        await Assert.That(ReferenceEquals(first.Processes, second.Processes)).IsFalse().Because("each raw batch must own its process array");
        await Assert.That(ReferenceEquals(second.Processes, third.Processes)).IsFalse();
        await Assert.That(first.Processes.Length).IsEqualTo(firstCount);
        await Assert.That(first.Count).IsEqualTo(firstCount);
        for (int i = 0; i < firstCopy.Length; i++)
        {
            await Assert.That(first.Processes[i].Key).IsEqualTo(firstCopy[i].Key);
            await Assert.That(first.Processes[i].Name).IsEqualTo(firstCopy[i].Name);
            await Assert.That(first.Processes[i].ParentPid).IsEqualTo(firstCopy[i].ParentPid);
        }
    }

    [Test]
    [NotInParallel]
    public async Task Nt_snapshot_latency_stays_within_ten_millisecond_budget()
    {
        var source = new NativeProcessSnapshotSource();
        for (int i = 0; i < 3; i++)
        {
            await source.ReadAsync();
        }

        var samples = new List<double>();
        var stopwatch = new System.Diagnostics.Stopwatch();
        for (int i = 0; i < 15; i++)
        {
            stopwatch.Restart();
            Result<RawProcessBatch> result = await source.ReadAsync();
            stopwatch.Stop();
            await Assert.That(result.IsSuccess).IsTrue();
            samples.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        samples.Sort();
        double p95 = samples[(int)Math.Ceiling(samples.Count * 0.95) - 1];
        await Assert.That(p95).IsLessThan(10.0).Because($"snapshot P95={p95:0.00} ms over {samples.Count} samples");
    }

    [Test]
    public async Task Etw_network_event_ids_classify_send_and_receive_directions()
    {
        bool isSend;
        foreach (ushort id in new ushort[] { 10, 26, 42, 58 })
        {
            await Assert.That(EtwNetworkSource.TryClassifyNetworkEvent(id, out isSend)).IsTrue();
            await Assert.That(isSend).IsTrue();
        }

        foreach (ushort id in new ushort[] { 11, 27, 43, 59 })
        {
            await Assert.That(EtwNetworkSource.TryClassifyNetworkEvent(id, out isSend)).IsTrue();
            await Assert.That(isSend).IsFalse();
        }

        foreach (ushort id in new ushort[] { 12, 13, 14, 15, 16, 17, 18, 28, 29, 30, 31, 32, 33, 34, 49 })
        {
            await Assert.That(EtwNetworkSource.TryClassifyNetworkEvent(id, out isSend)).IsFalse();
        }

        await Assert.That(EtwNetworkSource.TryClassifyNetworkEvent(99, out isSend)).IsFalse();
    }

    [Test]
    public async Task Process_metadata_resolves_self_identity_path_and_user()
    {
        var source = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> snapshot = await source.ReadAsync();
        uint selfPid = (uint)Environment.ProcessId;
        RawProcessSample self = snapshot.Value.Processes.First(p => p.Key.Pid == selfPid);

        var resolver = new WindowsProcessMetadataResolver();
        Result<ProcessMetadata> result = await resolver.ResolveAsync(self.Key);
        await Assert.That(result.IsSuccess).IsTrue();
        ProcessMetadata metadata = result.Value;
        await Assert.That(metadata.Path).IsNotNull();
        await Assert.That(File.Exists(metadata.Path!)).IsTrue();
        await Assert.That(metadata.UserName).IsNotNull();
        await Assert.That(metadata.UserSid).IsNotNull();
        await Assert.That(metadata.UserSid!.StartsWith("S-1-", StringComparison.Ordinal)).IsTrue();
        await Assert.That(metadata.IsElevated).IsNotNull();
        await Assert.That(metadata.Signature).IsNotNull();

        Result<ProcessMetadata> mismatch = await resolver.ResolveAsync(new ProcessKey(self.Key.Pid, self.Key.CreationTime100ns + 1));
        await Assert.That(mismatch.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Process_metadata_resolves_localized_descriptions_and_service_host_names()
    {
        var source = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> snapshot = await source.ReadAsync();
        RawProcessSample explorer = snapshot.Value.Processes.FirstOrDefault(p => p.Name.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase));
        RawProcessSample svchost = snapshot.Value.Processes.FirstOrDefault(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase));
        await Assert.That(explorer.Key.Pid != 0 || svchost.Key.Pid != 0).IsTrue();

        var resolver = new WindowsProcessMetadataResolver();
        bool verified = false;
        string? diagnostic = null;
        foreach (RawProcessSample raw in new[] { explorer, svchost })
        {
            if (raw.Key.Pid == 0)
            {
                continue;
            }

            Result<ProcessMetadata> result = await resolver.ResolveAsync(raw.Key, raw.Name);
            if (!result.IsSuccess)
            {
                diagnostic ??= $"{raw.Name}: {result.Error?.Code} {result.Error?.Message}";
                continue;
            }

            ProcessMetadata metadata = result.Value;
            await Assert.That(metadata.Path).IsNotNull();
            await Assert.That(metadata.DisplayName).IsNotNull();
            bool localized = metadata.DisplayName!.StartsWith("服务主机:", StringComparison.Ordinal)
                || metadata.DisplayName.StartsWith("Service Host:", StringComparison.Ordinal)
                || string.Equals(metadata.DisplayName, metadata.FileDescription, StringComparison.Ordinal)
                || (metadata.FileDescription is null && metadata.DisplayName.Equals(metadata.ProductName, StringComparison.Ordinal));
            await Assert.That(localized).IsTrue().Because($"unexpected display name for {raw.Name}: {metadata.DisplayName}");
            await Assert.That(metadata.ApplicationName).IsNotNull();
            verified = true;
            break;
        }

        await Assert.That(verified).IsTrue().Because(diagnostic ?? "explorer or svchost should resolve localized metadata");
    }

    [Test]
    public async Task Pe_image_inspector_and_flag_fallback_identify_32_bit_without_process_access()
    {
        string system32 = Environment.SystemDirectory;
        string sysWow64 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        string ping32 = Path.Combine(sysWow64, "ping.exe");
        string ping64 = Path.Combine(system32, "ping.exe");
        await Assert.That(File.Exists(ping32)).IsTrue();
        await Assert.That(File.Exists(ping64)).IsTrue();
        await Assert.That(PeImageInspector.TryReadIs32Bit(ping32)!.Value).IsTrue();
        await Assert.That(PeImageInspector.TryReadIs32Bit(ping64)!.Value).IsFalse();
        string missing = Path.Combine(Path.GetTempPath(), "wintask-missing-pe-" + Guid.NewGuid().ToString("N") + ".exe");
        await Assert.That(PeImageInspector.TryReadIs32Bit(missing)).IsNull();

        var paths = new ProcessImagePathResolver();
        bool fallback = ProcessFlagProbe.TryQuery(new ProcessKey(999_991, 0), "WmiPrvSE.exe", paths, out ProcessFlagState state);
        await Assert.That(fallback).IsTrue().Because("an inaccessible process resolves through the real PE image path");
        await Assert.That(state.Is32Bit).IsFalse().Because("System32\\wbem\\WmiPrvSE.exe is a 64-bit image");
    }

    [Test]
    public async Task Process_flag_probe_detects_32_bit_wow64_and_64_bit_processes()
    {
        string system32 = Environment.SystemDirectory;
        string sysWow64 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        string ping32 = Path.Combine(sysWow64, "ping.exe");
        string ping64 = Path.Combine(system32, "ping.exe");
        await Assert.That(File.Exists(ping32)).IsTrue();
        await Assert.That(File.Exists(ping64)).IsTrue();
        using Process child32 = Process.Start(new ProcessStartInfo { FileName = ping32, Arguments = "127.0.0.1 -n 20", UseShellExecute = false, CreateNoWindow = true })!;
        using Process child64 = Process.Start(new ProcessStartInfo { FileName = ping64, Arguments = "127.0.0.1 -n 20", UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            await Task.Delay(250);
            var source = new NativeProcessSnapshotSource();
            Result<RawProcessBatch> snapshot = await source.ReadAsync();
            RawProcessSample raw32 = snapshot.Value.Processes.First(p => p.Key.Pid == (uint)child32.Id);
            RawProcessSample raw64 = snapshot.Value.Processes.First(p => p.Key.Pid == (uint)child64.Id);
            await Assert.That(ProcessFlagProbe.TryQuery(raw32.Key, out ProcessFlagState state32)).IsTrue();
            await Assert.That(state32.Is32Bit).IsTrue();
            await Assert.That(ProcessFlagProbe.TryQuery(raw64.Key, out ProcessFlagState state64)).IsTrue();
            await Assert.That(state64.Is32Bit).IsFalse();
        }
        finally
        {
            if (!child32.HasExited)
            {
                child32.Kill();
            }

            if (!child64.HasExited)
            {
                child64.Kill();
            }
        }
    }

    [Test]
    public async Task Service_pid_name_index_and_metadata_fallback_resolve_svchost_service_host_names()
    {
        var source = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> snapshot = await source.ReadAsync();
        var index = new ServicePidNameIndex();
        var resolver = new WindowsProcessMetadataResolver();
        bool verified = false;
        foreach (RawProcessSample raw in snapshot.Value.Processes.Where(p => p.Name.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase)).Take(24))
        {
            (string? name, int count) = index.Lookup(raw.Key.Pid);
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            await Assert.That(count).IsGreaterThanOrEqualTo(1);
            Result<ProcessMetadata> result = await resolver.ResolveAsync(raw.Key, raw.Name);
            if (!result.IsSuccess)
            {
                continue;
            }

            ProcessMetadata metadata = result.Value;
            await Assert.That(metadata.Path).IsNotNull();
            await Assert.That(metadata.DisplayName).IsNotNull();
            bool serviceHost = metadata.DisplayName!.StartsWith("服务主机:", StringComparison.Ordinal)
                || metadata.DisplayName.StartsWith("Service Host:", StringComparison.Ordinal);
            await Assert.That(serviceHost).IsTrue().Because($"svchost display name was: {metadata.DisplayName}");
            verified = true;
            break;
        }

        await Assert.That(verified).IsTrue().Because("at least one svchost PID should map to a hosted service name");
    }

    [Test]
    public async Task Process_actions_verify_identity_and_control_a_spawned_child()
    {
        var source = new NativeProcessSnapshotSource();
        var actions = new WindowsProcessActionService(source);
        using Process child = Process.Start(new ProcessStartInfo
        {
            FileName = "ping.exe",
            Arguments = "127.0.0.1 -n 60",
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        try
        {
            await Task.Delay(250);
            Result<RawProcessBatch> snapshot = await source.ReadAsync();
            RawProcessSample raw = snapshot.Value.Processes.First(p => p.Key.Pid == (uint)child.Id);

            CommandOutcome mismatch = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.EndProcess,
                Target = new ProcessKey(raw.Key.Pid, raw.Key.CreationTime100ns + 1),
                TargetName = raw.Name,
            });
            await Assert.That(mismatch.Success).IsFalse();
            await Assert.That(mismatch.ErrorCode).IsEqualTo(WinTaskErrorCodes.IdentityMismatch);
            await Assert.That(child.HasExited).IsFalse();

            CommandOutcome priority = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.SetPriority,
                Target = raw.Key,
                TargetName = raw.Name,
                Priority = ProcessPriorityLevel.BelowNormal,
            });
            await Assert.That(priority.Success).IsTrue().Because($"priority outcome: {priority.ErrorCode} {priority.Message} {priority.NativeCode} {priority.Stage}");

            CommandOutcome suspend = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.Suspend,
                Target = raw.Key,
                TargetName = raw.Name,
            });
            await Assert.That(suspend.Success).IsTrue();

            CommandOutcome resume = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.Resume,
                Target = raw.Key,
                TargetName = raw.Name,
            });
            await Assert.That(resume.Success).IsTrue();

            CommandOutcome end = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.EndProcess,
                Target = raw.Key,
                TargetName = raw.Name,
            });
            await Assert.That(end.Success).IsTrue();
            await Assert.That(child.WaitForExit(3000)).IsTrue();
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    [Test]
    public async Task Process_flags_reflect_efficiency_mode_and_protection_on_a_spawned_child()
    {
        var source = new NativeProcessSnapshotSource();
        var actions = new WindowsProcessActionService(source);
        using Process child = Process.Start(new ProcessStartInfo
        {
            FileName = "ping.exe",
            Arguments = "127.0.0.1 -n 30",
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        try
        {
            await Task.Delay(250);
            Result<RawProcessBatch> before = await source.ReadAsync();
            RawProcessSample raw = before.Value.Processes.First(p => p.Key.Pid == (uint)child.Id);
            await Assert.That(raw.IsProtected).IsFalse();

            CommandOutcome enable = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.SetEfficiencyMode,
                Target = raw.Key,
                TargetName = raw.Name,
                EnableEfficiencyMode = true,
            });
            await Assert.That(enable.Success).IsTrue().Because($"efficiency enable: {enable.ErrorCode} {enable.Message} {enable.NativeCode}");

            Result<RawProcessBatch> after = await source.ReadAsync();
            RawProcessSample rawAfter = after.Value.Processes.First(p => p.Key.Pid == (uint)child.Id);
            await Assert.That(rawAfter.IsEfficiencyMode).IsTrue();
            await Assert.That(ProcessFlagProbe.TryQuery(raw.Key, out ProcessFlagState direct)).IsTrue();
            await Assert.That(direct.IsEfficiencyMode).IsTrue();
            await Assert.That(direct.IsProtected).IsFalse();

            CommandOutcome disable = await actions.ExecuteAsync(new ProcessCommand
            {
                Kind = ProcessCommandKind.SetEfficiencyMode,
                Target = raw.Key,
                TargetName = raw.Name,
                EnableEfficiencyMode = false,
            });
            await Assert.That(disable.Success).IsTrue();
            Result<RawProcessBatch> disabled = await source.ReadAsync();
            await Assert.That(disabled.Value.Processes.First(p => p.Key.Pid == (uint)child.Id).IsEfficiencyMode).IsFalse();
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
        }
    }

    [Test]
    public async Task Process_actions_reject_protected_and_invalid_targets()
    {
        var actions = new WindowsProcessActionService();
        CommandOutcome protectedTarget = await actions.ExecuteAsync(new ProcessCommand
        {
            Kind = ProcessCommandKind.EndProcess,
            Target = new ProcessKey(4, 1),
            TargetName = "System",
        });
        await Assert.That(protectedTarget.Success).IsFalse();
        await Assert.That(protectedTarget.ErrorCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        CommandOutcome emptyRun = await actions.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.RunNewTask, ExecutablePath = " " });
        await Assert.That(emptyRun.Success).IsFalse();
        await Assert.That(emptyRun.ErrorCode).IsEqualTo(WinTaskErrorCodes.InvalidArgument);

        CommandOutcome missingLocation = await actions.ExecuteAsync(new ProcessCommand { Kind = ProcessCommandKind.OpenFileLocation, ExecutablePath = @"C:\does-not-exist\app.exe" });
        await Assert.That(missingLocation.Success).IsFalse();
    }

    [Test]
    public async Task Hardware_overview_collects_standard_permission_details()
    {
        var source = new HardwareInfoSource();
        Result<HardwareOverview> result = await source.ReadAsync(refresh: true);
        await Assert.That(result.IsSuccess).IsTrue();
        HardwareOverview hardware = result.Value;

        await Assert.That(hardware.Cpu.Name).IsNotNull();
        await Assert.That(hardware.Cpu.Name!).IsNotEmpty();
        await Assert.That(hardware.Cpu.Manufacturer).IsNotNull();
        await Assert.That(hardware.Cpu.PhysicalCores).IsGreaterThan(0);
        await Assert.That(hardware.Cpu.LogicalProcessors).IsGreaterThan(0);
        await Assert.That(hardware.Cpu.InstructionSets.Count).IsGreaterThan(0);
        await Assert.That(hardware.Memory.TotalBytes).IsNotNull();
        await Assert.That(hardware.Memory.TotalBytes!.Value).IsGreaterThan(256L * 1024 * 1024);
        await Assert.That(hardware.Disks.Count).IsGreaterThan(0);
        await Assert.That(hardware.Disks.Any(d => d.Model is not null || d.BusType is not null)).IsTrue();
        await Assert.That(hardware.System.BuildNumber).IsGreaterThanOrEqualTo(19045);
        await Assert.That(hardware.System.WindowsVersion).IsNotNull();
        await Assert.That(hardware.CollectedAtUnixMs).IsGreaterThan(0);
        await Assert.That(hardware.Gpus.Count).IsGreaterThan(0);
        foreach (GpuHardwareInfo gpu in hardware.Gpus)
        {
            await Assert.That(gpu.Name).IsNotNull();
            if (!gpu.IsSoftware)
            {
                await Assert.That(gpu.DirectXVersion).IsNotNull();
                await Assert.That(gpu.DirectXVersion!).Contains("FL ");
                if (gpu.HardwareReservedBytes is { } reserved)
                {
                    await Assert.That(reserved).IsGreaterThanOrEqualTo(0L);
                }
            }
        }

        // Second cached read must not trigger a new collection result and stays consistent.
        Result<HardwareOverview> cached = await source.ReadAsync(refresh: false);
        await Assert.That(cached.IsSuccess).IsTrue();
        await Assert.That(cached.Value.CollectedAtUnixMs).IsEqualTo(hardware.CollectedAtUnixMs);
    }

    [Test]
    public async Task Disk_and_network_and_gpu_sources_return_honest_results()
    {
        using var diskSource = new DiskMetricsSource();
        Result<System.Collections.Generic.IReadOnlyList<DiskDeviceMetrics>> disks = await diskSource.ReadAsync();
        if (disks.IsSuccess)
        {
            await Assert.That(disks.Value.Count).IsGreaterThan(0);
            foreach (DiskDeviceMetrics disk in disks.Value)
            {
                await Assert.That(disk.Name).IsNotEmpty();
                if (disk.ActivityPercent.HasValue)
                {
                    await Assert.That(disk.ActivityPercent.Value).IsBetween(0.0, 100.0);
                }

                if (disk.AverageResponseMs.HasValue)
                {
                    await Assert.That(disk.AverageResponseMs.Value).IsGreaterThan(0.0);
                }
            }
        }
        else
        {
            await Assert.That(disks.Error!.Code).IsEqualTo(WinTaskErrorCodes.NotSupported);
        }

        var networkSource = new NetworkMetricsSource();
        Result<System.Collections.Generic.IReadOnlyList<NetworkAdapterMetrics>> firstNet = await networkSource.ReadAsync();
        await Task.Delay(250);
        Result<System.Collections.Generic.IReadOnlyList<NetworkAdapterMetrics>> secondNet = await networkSource.ReadAsync();
        await Assert.That(firstNet.IsSuccess).IsTrue();
        await Assert.That(secondNet.IsSuccess).IsTrue();
        foreach (NetworkAdapterMetrics adapter in secondNet.Value)
        {
            await Assert.That(adapter.Name).IsNotEmpty();
            await Assert.That(adapter.Description?.StartsWith("WAN Miniport", StringComparison.OrdinalIgnoreCase) == true).IsFalse();
            if (adapter.IsVirtual)
            {
                await Assert.That(!string.IsNullOrEmpty(adapter.Ipv4) || !string.IsNullOrEmpty(adapter.Ipv6)).IsTrue();
            }

            if (adapter.SendMbps.HasValue)
            {
                await Assert.That(adapter.SendMbps.Value).IsGreaterThanOrEqualTo(0.0);
                await Assert.That(adapter.ReceiveMbps!.Value).IsGreaterThanOrEqualTo(0.0);
            }
        }

        using var gpuSource = new PdhGpuSource();
        Result<GpuBatch> firstGpu = await gpuSource.ReadAsync();
        await Assert.That(firstGpu.IsSuccess).IsTrue();
        await Assert.That(firstGpu.Value.IsReady).IsFalse().Because("PDH GPU counters need the second collection before per-process utilization is valid");
        await Assert.That(firstGpu.Value.Processes).IsEmpty();
        await Task.Delay(300);
        Result<GpuBatch> secondGpu = await gpuSource.ReadAsync();
        await Assert.That(secondGpu.IsSuccess).IsTrue();
        if (!secondGpu.Value.IsReady)
        {
            await Assert.That(secondGpu.Value.Processes).IsEmpty();
        }
        bool hasHardwareGpu = secondGpu.Value.Adapters.Any(a => !a.IsSoftware);
        foreach (GpuAdapterMetrics adapter in secondGpu.Value.Adapters)
        {
            await Assert.That(adapter.Name).IsNotEmpty();
            if (hasHardwareGpu)
            {
                await Assert.That(adapter.IsSoftware).IsFalse();
            }

            if (adapter.UtilizationPercent.HasValue)
            {
                await Assert.That(adapter.UtilizationPercent.Value).IsBetween(0.0, 100.0);
            }

            if (adapter.DedicatedMemoryUsedBytes.HasValue)
            {
                await Assert.That(adapter.DedicatedMemoryUsedBytes.Value).IsGreaterThanOrEqualTo(0.0);
            }

            if (adapter.TemperatureCelsius.HasValue)
            {
                await Assert.That(adapter.TemperatureCelsius.Value).IsBetween(0.1, 200.0);
            }

            if (adapter.CoreClockMhz.HasValue)
            {
                await Assert.That(adapter.CoreClockMhz.Value).IsGreaterThan(0.0);
            }

            if (adapter.MemoryClockMhz.HasValue)
            {
                await Assert.That(adapter.MemoryClockMhz.Value).IsGreaterThan(0.0);
            }

            foreach (GpuEngineSample engine in adapter.Engines)
            {
                await Assert.That(engine.EngineType).IsNotEmpty();
                await Assert.That(engine.EngineType).IsNotEqualTo(engine.EngineType.ToLowerInvariant()).Because("engine labels keep Task Manager-style casing");
            }
        }

        if (!secondGpu.Value.Npu.IsPresent)
        {
            await Assert.That(secondGpu.Value.Npu.UtilizationPercent.HasValue).IsFalse();
        }
    }

    [Test]
    public async Task Display_filters_exclude_wan_miniports_and_software_renderer_when_hardware_exists()
    {
        await Assert.That(DxgiAdapters.IsSoftwareAdapter(0x1414, "Microsoft Basic Render Driver")).IsTrue();
        await Assert.That(DxgiAdapters.IsSoftwareAdapter(0x10DE, "NVIDIA GeForce RTX 5060 Laptop GPU")).IsFalse();
        var hardware = new GpuAdapterDescriptor(0, "Hardware GPU", 0x10DE, 0x2D59, 8L << 30, 0, 1, 0, IsSoftware: false);
        var software = new GpuAdapterDescriptor(1, "Microsoft Basic Render Driver", 0x1414, 0x008C, 0, 0, 2, 0, IsSoftware: true);
        IReadOnlyList<GpuAdapterDescriptor> filtered = DxgiAdapters.SelectForDisplay([hardware, software]);
        await Assert.That(filtered.Count).IsEqualTo(1);
        await Assert.That(filtered[0].Name).IsEqualTo("Hardware GPU");
        IReadOnlyList<GpuAdapterDescriptor> fallback = DxgiAdapters.SelectForDisplay([software]);
        await Assert.That(fallback.Count).IsEqualTo(1);
        await Assert.That(fallback[0].IsSoftware).IsTrue();

        List<AdapterSnapshot> visible = NetworkProbe.Enumerate();
        await Assert.That(visible.Any(a => a.Description?.StartsWith("WAN Miniport", StringComparison.OrdinalIgnoreCase) == true)).IsFalse();
        await Assert.That(visible.Any(a => a.IsVirtual && !HasUsableAddress(a))).IsFalse();
        bool seenVirtual = false;
        for (int i = 0; i < visible.Count; i++)
        {
            if (visible[i].IsVirtual)
            {
                seenVirtual = true;
            }
            else
            {
                await Assert.That(seenVirtual).IsFalse();
            }
        }
    }

    private static bool HasUsableAddress(AdapterSnapshot adapter)
    {
        bool ipv4 = !string.IsNullOrEmpty(adapter.Ipv4) && !adapter.Ipv4.StartsWith("169.254.", StringComparison.Ordinal);
        bool ipv6 = !string.IsNullOrEmpty(adapter.Ipv6)
            && !adapter.Ipv6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase)
            && adapter.Ipv6 is not "::1" and not "::";
        return ipv4 || ipv6;
    }

    [Test]
    public async Task Battery_source_never_fakes_zero_when_missing()
    {
        var source = new BatterySource();
        Result<BatteryMetrics> result = await source.ReadAsync();
        await Assert.That(result.IsSuccess).IsTrue();
        BatteryMetrics battery = result.Value;
        if (!battery.IsPresent)
        {
            await Assert.That(battery.ChargePercent.HasValue).IsFalse();
            await Assert.That(battery.DischargePowerWatts.HasValue).IsFalse();
        }
        else if (battery.ChargePercent.HasValue)
        {
            await Assert.That(battery.ChargePercent.Value).IsBetween(0.0, 100.0);
        }

        BatteryReading reading = BatteryProbe.Read(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        await Assert.That(reading.Hardware.IsPresent).IsEqualTo(battery.IsPresent);
        if (!reading.Hardware.IsPresent)
        {
            await Assert.That(reading.Hardware.UnavailableReason).IsNotNull();
        }
    }

    [Test]
    public async Task Cpuid_and_smbios_probes_return_platform_facts()
    {
        CpuidInfo cpuid = CpuidProbe.Read();
        if (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture is System.Runtime.InteropServices.Architecture.X64 or System.Runtime.InteropServices.Architecture.X86)
        {
            await Assert.That(cpuid.Manufacturer).IsNotNull();
            await Assert.That(cpuid.InstructionSets).Contains("SSE2");
            await Assert.That(cpuid.InstructionSets.Count).IsLessThanOrEqualTo(25);
            await Assert.That(cpuid.Family).IsNotNull();
        }

        System.Collections.Generic.List<SmbiosStructure>? structures = SmbiosParser.ReadStructures();
        await Assert.That(structures).IsNotNull();
        await Assert.That(structures!.Count).IsGreaterThan(0);
        await Assert.That(structures.Any(s => s.Type == 0 || s.Type == 1 || s.Type == 4)).IsTrue();
    }

    [Test]
    public async Task Work_unit_ownership_and_critical_flag_probes_return_valid_values()
    {
        using var source = new PdhWorkUnitSource();
        Result<WorkUnitOwnershipBatch> first = await source.ReadAsync();
        await Assert.That(first.IsSuccess).IsTrue();
        WorkUnitOwnershipBatch batch = first.Value;
        for (int attempt = 0; attempt < 40 && batch.Owners.Count == 0; attempt++)
        {
            await Task.Delay(100);
            Result<WorkUnitOwnershipBatch> next = await source.ReadAsync();
            await Assert.That(next.IsSuccess).IsTrue();
            batch = next.Value;
        }

        foreach ((uint hostPid, uint ownerPid) in batch.Owners)
        {
            await Assert.That(hostPid).IsGreaterThan(0U);
            await Assert.That(ownerPid).IsGreaterThan(0U);
            await Assert.That(ownerPid).IsNotEqualTo(hostPid);
        }

        var resolver = new WindowsProcessMetadataResolver();
        using Process self = Process.GetCurrentProcess();
        using var snapshotSource = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> selfBatch = await snapshotSource.ReadAsync();
        ProcessKey selfKey = selfBatch.Value.Processes.First(process => process.Key.Pid == (uint)self.Id).Key;
        Result<ProcessMetadata> metadata = await resolver.ResolveAsync(selfKey, self.ProcessName);
        await Assert.That(metadata.IsSuccess).IsTrue();
        await Assert.That(metadata.Value.IsCritical).IsNotNull();
        await Assert.That(metadata.Value.IsCritical!.Value).IsFalse();
        await Assert.That(metadata.Value.Path).IsNotNull();
        Result<ProcessMetadata> missingCreation = await resolver.ResolveAsync(new ProcessKey((uint)self.Id, 0), self.ProcessName);
        await Assert.That(missingCreation.IsSuccess).IsFalse().Because("missing creation time must fail closed");
    }
}
