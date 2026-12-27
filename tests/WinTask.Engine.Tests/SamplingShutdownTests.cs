using System;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class SamplingShutdownTests
{
    private static RawProcessSample Raw(uint pid) => new(
        new ProcessKey(pid, 50_000 + pid),
        0,
        "app.exe",
        null,
        0,
        2,
        10,
        8,
        1,
        1024,
        2048,
        4096,
        0,
        0,
        0,
        0,
        0,
        0,
        false,
        false,
        false,
        false);

    [Test]
    public async Task Concurrent_dispose_run_and_sample_finish_without_object_disposed_escape()
    {
        for (int round = 0; round < 8; round++)
        {
            var process = new FakeProcessSource { Delay = TimeSpan.FromMilliseconds(2) };
            process.Processes.Add(Raw(10));
            var store = new SnapshotStore();
            var coordinator = new SamplingCoordinator(
                new SamplingSources(process),
                store,
                TimeProvider.System,
                new SamplingOptions { SupplementaryPublishDelayMs = 5 });
            using var cts = new CancellationTokenSource();
            Task loop = coordinator.RunAsync(cts.Token);
            Task<bool> sample1 = coordinator.SampleOnceAsync();
            Task<bool> sample2 = coordinator.SampleOnceAsync();
            await Task.Delay(3);

            Task dispose = Task.Factory.StartNew(
                static state => ((SamplingCoordinator)state!).Dispose(),
                coordinator,
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            await Task.WhenAll(
                dispose,
                IgnoreCancellationAsync(loop),
                IgnoreCancellationAsync(sample1),
                IgnoreCancellationAsync(sample2));
            coordinator.Dispose();
        }
    }

    private static async Task IgnoreCancellationAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task IgnoreCancellationAsync<T>(Task<T> task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
    }
}
