using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

public sealed class DiagnosticsAdapterTests
{
    private static ProcessKey CurrentProcessKey() => KeyForPid(Environment.ProcessId);

    private static ProcessKey KeyForPid(int pid)
    {
        uint processId = (uint)pid;
        nint handle = NativeMethods.OpenProcess(0x1000, 0, processId);
        if (handle == 0)
        {
            return new ProcessKey(processId, 0);
        }

        try
        {
            return new ProcessKey(processId, NativeMethods.GetProcessTimes(handle, out long creation, out _, out _, out _) != 0 ? creation : 0);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    [Test]
    public async Task Signature_service_hashes_current_process_and_returns_structured_result()
    {
        var service = new WindowsSignatureService();
        Result<SignatureInfo> result = await service.GetAsync(CurrentProcessKey());
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value.Path).IsNotNull();
        await Assert.That(result.Value.HashComputed).IsTrue();
        await Assert.That(result.Value.HashSha256!.Length).IsEqualTo(64);
        if (result.Value.IsSigned == true && result.Value.IsValid)
        {
            // A valid Authenticode signature should expose a signer name; if extraction fails the field stays null.
            await Assert.That(result.Value.Signer).IsNotNull().Because("valid signed executable should expose signer display name");
        }
        else
        {
            await Assert.That(result.Value.Reason is not null || result.Value.IsSigned == false).IsTrue();
        }
    }

    [Test]
    public async Task Wait_chain_probe_returns_nodes_for_current_process_and_structured_errors()
    {
        var probe = new WindowsWaitChainProbe();
        Result<WaitChainResult> self = await probe.QueryAsync(CurrentProcessKey());
        await Assert.That(self.IsSuccess).IsTrue();
        await Assert.That(self.Value.Nodes.Count).IsGreaterThanOrEqualTo(1);
        await Assert.That(self.Value.Nodes[0].Kind).IsEqualTo(WaitChainNodeKind.Thread);

        Result<WaitChainResult> system = await probe.QueryAsync(new ProcessKey(4, 0));
        await Assert.That(system.IsSuccess).IsFalse();
        await Assert.That(system.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        Result<WaitChainResult> missing = await probe.QueryAsync(new ProcessKey(999_999, 0));
        await Assert.That(missing.IsSuccess).IsFalse();
        string? missingCode = missing.Error?.Code;
        await Assert.That(missingCode == WinTaskErrorCodes.ProcessGone || missingCode == WinTaskErrorCodes.WaitChainAccessDenied || missingCode == WinTaskErrorCodes.SourceFailed).IsTrue();

        using var cts = new System.Threading.CancellationTokenSource();
        cts.Cancel();
        Result<WaitChainResult> cancelled = await probe.QueryAsync(CurrentProcessKey(), cancellationToken: cts.Token);
        await Assert.That(cancelled.IsSuccess).IsFalse();
    }

    [Test]
    public async Task Process_diagnostics_queries_virtualization_and_creates_validated_dump()
    {
        var service = new WindowsProcessDiagnosticsService();
        ProcessKey selfKey = CurrentProcessKey();
        Result<UacVirtualizationInfo> virtualization = await service.QueryVirtualizationAsync(selfKey);
        await Assert.That(virtualization.IsSuccess).IsTrue();
        await Assert.That(virtualization.Value.Key).IsEqualTo(selfKey);
        if (virtualization.Value.Supported)
        {
            await Assert.That(virtualization.Value.Enabled).IsNotNull();
        }

        // Dump a spawned target instead of the test host itself: MiniDumpWriteDump of the current
        // process can deadlock under dotnet test on CI runners. The product dumps other processes.
        using Process child = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "ping.exe"),
            Arguments = "127.0.0.1 -n 30",
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        ProcessKey key = KeyForPid(child.Id);
        string directory = Path.Combine(Path.GetTempPath(), "WinTaskDumpTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string dumpPath = Path.Combine(directory, "target.dmp");
        try
        {
            await Task.Delay(250);
            Result<ProcessDumpResult> dump = await service.CreateDumpAsync(new ProcessDumpRequest(key, dumpPath));
            await Assert.That(dump.IsSuccess).IsTrue();
            await Assert.That(dump.Value.Success).IsTrue();
            await Assert.That(File.Exists(dumpPath)).IsTrue();
            await Assert.That(new FileInfo(dumpPath).Length).IsGreaterThan(0);

            Result<ProcessDumpResult> duplicate = await service.CreateDumpAsync(new ProcessDumpRequest(key, dumpPath));
            await Assert.That(duplicate.IsSuccess).IsFalse();
            await Assert.That(duplicate.Error!.Code).IsEqualTo(WinTaskErrorCodes.FileExists);

            Result<ProcessDumpResult> missingDir = await service.CreateDumpAsync(new ProcessDumpRequest(key, Path.Combine(directory, "missing", "x.dmp")));
            await Assert.That(missingDir.IsSuccess).IsFalse();

            Result<ProcessDumpResult> system = await service.CreateDumpAsync(new ProcessDumpRequest(new ProcessKey(4, 0), Path.Combine(directory, "system.dmp")));
            await Assert.That(system.IsSuccess).IsFalse();
        }
        finally
        {
            try
            {
                if (!child.HasExited)
                {
                    child.Kill();
                }
            }
            catch (InvalidOperationException)
            {
            }

            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best-effort cleanup.
            }
        }
    }

    [Test]
    public async Task Platform_services_dispose_is_idempotent()
    {
        var services = new WindowsPlatformServices();
        services.Dispose();
        services.Dispose();
        await Assert.That(services.BluetoothSource.IsRefreshing).IsFalse();
    }

    [Test]
    [NotInParallel]
    public async Task Platform_services_repeated_create_dispose_cycles_do_not_accumulate_threads()
    {
        using Process process = Process.GetCurrentProcess();
        int baselineThreads = process.Threads.Count;
        for (int cycle = 0; cycle < 3; cycle++)
        {
            var services = new WindowsPlatformServices();
            services.Dispose();
            services.Dispose();
        }

        await Task.Delay(50);
        process.Refresh();
        await Assert.That(process.Threads.Count).IsLessThanOrEqualTo(baselineThreads + 4)
            .Because("repeat create/dispose cycles must not leave worker threads behind");
    }

    [Test]
    [NotInParallel]
    public async Task Platform_services_dispose_isolates_slow_and_failing_steps_and_retries_only_failed()
    {
        var order = new List<string>();
        int flakyAttempts = 0;
        var services = new WindowsPlatformServices
        {
            LeadingDisposeSteps =
            [
                ("slow", () =>
                {
                    Thread.Sleep(60);
                    order.Add("slow");
                }),
                ("flaky", () =>
                {
                    order.Add("flaky");
                    if (Interlocked.Increment(ref flakyAttempts) == 1)
                    {
                        throw new InvalidOperationException("injected dispose failure");
                    }
                }),
                ("tail", () => order.Add("tail")),
            ],
        };

        var stopwatch = Stopwatch.StartNew();
        services.Dispose();
        stopwatch.Stop();
        await Assert.That(stopwatch.ElapsedMilliseconds).IsGreaterThanOrEqualTo(50);
        await Assert.That(string.Join(',', order)).IsEqualTo("slow,flaky,tail");
        await Assert.That(services.DisposeErrors.Count).IsEqualTo(1);
        await Assert.That(services.DisposeErrors[0]).Contains("flaky");

        services.Dispose();
        await Assert.That(string.Join(',', order)).IsEqualTo("slow,flaky,tail,flaky");
        await Assert.That(services.DisposeErrors.Count).IsEqualTo(0);
        services.Dispose();
        await Assert.That(string.Join(',', order)).IsEqualTo("slow,flaky,tail,flaky");
    }

    [Test]
    [NotInParallel]
    public async Task Platform_services_cycles_return_gdi_handles_threads_and_etw_to_baseline()
    {
        using Process process = Process.GetCurrentProcess();
        var warmup = new WindowsPlatformServices();
        Result<IReadOnlyList<ServiceInfo>> warmServices = await warmup.ServiceStore.QueryAllAsync();
        await Assert.That(warmServices.IsSuccess).IsTrue();
        warmup.Dispose();
        await Task.Delay(100);

        int baselineDomains = BoundedWorkers.SnapshotCreated().Count;
        await Assert.That(WindowsProcessResourceProbe.TryGetResourceCounters(process, out WindowsProcessResourceProbe.ProcessResourceCounters baseline)).IsTrue();
        await Assert.That(baseline.HasGuiResources).IsTrue();
        int baselineEtwNetwork = EtwNetworkSource.ActiveSessionCount;
        int baselineEtwProcess = EtwProcessLifecycleSource.ActiveSessionCount;

        for (int cycle = 0; cycle < 3; cycle++)
        {
            var services = new WindowsPlatformServices();
            Result<IReadOnlyList<ServiceInfo>> servicesResult = await services.ServiceStore.QueryAllAsync();
            await Assert.That(servicesResult.IsSuccess).IsTrue();
            services.Dispose();
            services.Dispose();
            await Assert.That(services.DisposeErrors.Count).IsEqualTo(0);
        }

        await Task.Delay(200);
        process.Refresh();
        await Assert.That(WindowsProcessResourceProbe.TryGetResourceCounters(process, out WindowsProcessResourceProbe.ProcessResourceCounters after)).IsTrue();
        await Assert.That(after.ThreadCount).IsLessThanOrEqualTo(baseline.ThreadCount + 4);
        await Assert.That(after.HandleCount).IsLessThanOrEqualTo(baseline.HandleCount + 24);
        await Assert.That(after.GdiHandles).IsLessThanOrEqualTo(baseline.GdiHandles + 2);
        await Assert.That(after.UserHandles).IsLessThanOrEqualTo(baseline.UserHandles + 2);
        await Assert.That(EtwNetworkSource.ActiveSessionCount).IsEqualTo(baselineEtwNetwork);
        await Assert.That(EtwProcessLifecycleSource.ActiveSessionCount).IsEqualTo(baselineEtwProcess);
        await Assert.That(BoundedWorkers.SnapshotCreated().Count).IsLessThanOrEqualTo(baselineDomains);
    }

    [Test]
    public async Task Etw_lifecycle_source_reports_availability_without_throwing()
    {
        using var source = new EtwProcessLifecycleSource();
        bool available = source.IsAvailable;
        string? reason = source.UnavailableReason;
        if (!available)
        {
            await Assert.That(reason).IsNotNull();
        }

        IReadOnlyList<ProcessLifecycleEvent>? drained = source.Drain();
        await Assert.That(drained is null || drained.Count >= 0).IsTrue();
    }
}
