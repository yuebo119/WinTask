using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class WorkDomainAdapterTests
{
    private static async Task WithSaturatedDomainAsync(WorkDomain domain, Func<Task> body)
    {
        BoundedWorkerDispatcher dispatcher = BoundedWorkers.Get(domain);
        using var release = new ManualResetEventSlim(false);
        using var started = new CountdownEvent(dispatcher.WorkerCount);
        var blockers = new List<Task<int>>();
        for (int i = 0; i < dispatcher.WorkerCount; i++)
        {
            blockers.Add(dispatcher.RunAsync(() =>
            {
                started.Signal();
                release.Wait(TimeSpan.FromSeconds(10));
                return 1;
            }));
        }

        await Assert.That(started.Wait(TimeSpan.FromSeconds(5))).IsTrue().Because("the target domain workers must be occupied");
        var queued = new List<Task<int>>();
        for (int i = 0; i < dispatcher.QueueCapacity; i++)
        {
            queued.Add(dispatcher.RunAsync(() => 2));
        }

        try
        {
            await body();
        }
        finally
        {
            release.Set();
            await Task.WhenAll(blockers.Concat(queued)).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static async Task AssertFastBusyAsync(Func<Task<Result<string>>> call, string stage)
    {
        var stopwatch = Stopwatch.StartNew();
        Result<string> result = await call();
        stopwatch.Stop();
        await Assert.That(result.IsSuccess).IsFalse().Because(stage);
        await Assert.That(result.Error?.Code).IsEqualTo(WinTaskErrorCodes.Busy).Because(stage);
        await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(1500).Because("queue-full rejection must be immediate");
    }

    [Test]
    [NotInParallel]
    public async Task Window_picker_and_dump_report_busy_when_their_domains_are_full()
    {
        await WithSaturatedDomainAsync(WorkDomain.WindowPicker, async () =>
        {
            var service = new WindowsWindowService();
            Result<WindowInfo?> result = await service.PickWindowAsync();
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.Busy);
        });

        await WithSaturatedDomainAsync(WorkDomain.ProcessDump, async () =>
        {
            var service = new WindowsProcessDiagnosticsService();
            Result<ProcessDumpResult> result = await service.CreateDumpAsync(
                new ProcessDumpRequest(new ProcessKey(4, 0), Path.Combine(Path.GetTempPath(), "wintask-never-" + Guid.NewGuid().ToString("N") + ".dmp")));
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.Busy);
        });
    }

    [Test]
    [NotInParallel]
    public async Task File_occupancy_and_service_control_report_busy_when_domains_are_full()
    {
        await WithSaturatedDomainAsync(WorkDomain.FileOccupancy, async () =>
        {
            var probe = new WindowsFileOccupancyProbe(Environment.ProcessPath);
            Result<FileOccupancyResult> result = await probe.QueryAsync(Path.GetTempPath(), includeChildren: false, allowHandleScan: false);
            await Assert.That(result.IsSuccess).IsFalse();
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.Busy);
        });

        await WithSaturatedDomainAsync(WorkDomain.SystemControl, async () =>
        {
            var store = new WindowsServiceStore();
            CommandOutcome outcome = await store.StartAsync("WinTaskNoSuchService-" + Guid.NewGuid().ToString("N"));
            await Assert.That(outcome.Success).IsFalse();
            await Assert.That(outcome.ErrorCode).IsEqualTo(WinTaskErrorCodes.Busy);
        });
    }

    [Test]
    [NotInParallel]
    public async Task Management_queries_report_busy_when_management_domain_is_full()
    {
        await WithSaturatedDomainAsync(WorkDomain.Management, async () =>
        {
            await AssertFastBusyAsync(async () =>
            {
                Result<IReadOnlyList<ServiceInfo>> result = await new WindowsServiceStore().QueryAllAsync();
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "service-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<IReadOnlyList<StartupItem>> result = await new WindowsStartupStore().QueryAsync();
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "startup-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<IReadOnlyList<ConnectionInfo>> result = await new WindowsConnectionStore().QueryAsync();
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "connection-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<IReadOnlyList<WindowInfo>> result = await new WindowsWindowService().QueryForProcessAsync(new ProcessKey(4, 0));
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "window-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<SignatureInfo> result = await new WindowsSignatureService().GetAsync(new ProcessKey(4, 0));
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "signature-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<HardwareOverview> result = await new HardwareInfoSource().ReadAsync(refresh: true);
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "hardware-query");
            await AssertFastBusyAsync(async () =>
            {
                Result<WaitChainResult> result = await new WindowsWaitChainProbe().QueryAsync(new ProcessKey(999_999, 0));
                return result.IsSuccess ? Result<string>.Success("ok") : Result<string>.Failure(result.Error!);
            }, "wait-chain-query");
            Result<ProcessAdvancedOptions> advanced = await new WindowsProcessAdvancedService().QueryAsync(new ProcessKey(999_999, 0));
            await Assert.That(advanced.IsSuccess).IsFalse();
            await Assert.That(advanced.Error!.Code).IsEqualTo(WinTaskErrorCodes.Busy);
            Result<UacVirtualizationInfo> virtualization = await new WindowsProcessDiagnosticsService().QueryVirtualizationAsync(new ProcessKey(999_999, 0));
            await Assert.That(virtualization.IsSuccess).IsFalse();
            await Assert.That(virtualization.Error!.Code).IsEqualTo(WinTaskErrorCodes.Busy);
        });
    }

    [Test]
    [NotInParallel]
    public async Task Slow_picker_dump_and_occupancy_workers_do_not_starve_management_queries()
    {
        var blocked = new List<(BoundedWorkerDispatcher Dispatcher, ManualResetEventSlim Release, Task<int> Task)>();
        try
        {
            foreach (WorkDomain domain in new[] { WorkDomain.WindowPicker, WorkDomain.ProcessDump, WorkDomain.FileOccupancy })
            {
                BoundedWorkerDispatcher dispatcher = BoundedWorkers.Get(domain);
                using var started = new CountdownEvent(dispatcher.WorkerCount);
                var release = new ManualResetEventSlim(false);
                var task = dispatcher.RunAsync(() =>
                {
                    started.Signal();
                    release.Wait(TimeSpan.FromSeconds(10));
                    return 1;
                });
                await Assert.That(started.Wait(TimeSpan.FromSeconds(5))).IsTrue();
                blocked.Add((dispatcher, release, task));
            }

            var stopwatch = Stopwatch.StartNew();
            Result<IReadOnlyList<ServiceInfo>> services = await new WindowsServiceStore().QueryAllAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            stopwatch.Stop();
            await Assert.That(services.IsSuccess).IsTrue();
            await Assert.That(services.Value.Count).IsGreaterThan(10);
            await Assert.That(stopwatch.ElapsedMilliseconds).IsLessThan(4000);

            // A directory with real files must complete through the occupancy worker without re-entering
            // its own bounded queue and without leaving a hung inspection behind.
            string directory = Path.Combine(Path.GetTempPath(), "WinTaskOccupancy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                for (int i = 0; i < 16; i++)
                {
                    await File.WriteAllTextAsync(Path.Combine(directory, $"file-{i}.txt"), "x");
                }

                // Release only the occupancy block before exercising the real directory query.
                (_, ManualResetEventSlim occupancyRelease, Task<int> occupancyTask) = blocked[2];
                occupancyRelease.Set();
                await occupancyTask.WaitAsync(TimeSpan.FromSeconds(2));
                blocked.RemoveAt(2);

                var probe = new WindowsFileOccupancyProbe(Environment.ProcessPath);
                Result<FileOccupancyResult> occupancy = await probe.QueryAsync(
                    directory,
                    includeChildren: true,
                    allowHandleScan: false,
                    cancellationToken: default).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
                await Assert.That(occupancy.IsSuccess).IsTrue();
                await Assert.That(occupancy.Value.Path).IsEqualTo(Path.GetFullPath(directory));
            }
            finally
            {
                try
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
                catch (IOException)
                {
                }
            }
        }
        finally
        {
            foreach ((BoundedWorkerDispatcher _, ManualResetEventSlim release, Task<int> task) in blocked)
            {
                release.Set();
                try
                {
                    await task.WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
                {
                }
            }
        }
    }
}
