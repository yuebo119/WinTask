using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class DedicatedAsyncTests
{
    [Test]
    public async Task Dedicated_async_runs_off_the_calling_thread_and_propagates_results_and_errors()
    {
        int callingThread = Environment.CurrentManagedThreadId;
        int workerThread = await DedicatedAsync.RunAsync(() => Environment.CurrentManagedThreadId);
        await Assert.That(workerThread).IsNotEqualTo(callingThread);
        await Assert.That(await DedicatedAsync.RunAsync(() => 42)).IsEqualTo(42);

        await Assert.That(async () => await DedicatedAsync.RunAsync<int>(() => throw new InvalidOperationException("boom")))
            .Throws<InvalidOperationException>();

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.That(async () => await DedicatedAsync.RunAsync(() => 1, cts.Token))
            .Throws<OperationCanceledException>();
    }
}
