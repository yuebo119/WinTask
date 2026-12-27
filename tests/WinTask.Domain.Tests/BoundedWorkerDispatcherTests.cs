using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain.Tests;

public sealed class BoundedWorkerDispatcherTests
{
    [Test]
    public async Task Dispatcher_reuses_fixed_worker_threads_and_rejects_when_queue_is_full()
    {
        using var dispatcher = new BoundedWorkerDispatcher("test", workerCount: 2, queueCapacity: 2);
        using var release = new ManualResetEventSlim(false);
        var started = new CountdownEvent(2);
        var threadIds = new HashSet<int>();
        var tasks = new List<Task<int>>();
        for (int i = 0; i < 2; i++)
        {
            tasks.Add(dispatcher.RunAsync(() =>
            {
                lock (threadIds)
                {
                    threadIds.Add(Environment.CurrentManagedThreadId);
                }

                started.Signal();
                release.Wait();
                return Environment.CurrentManagedThreadId;
            }));
        }

        await Assert.That(started.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        // Both workers are occupied; enqueue two more items so they stay queued within the bound.
        for (int i = 0; i < 2; i++)
        {
            tasks.Add(dispatcher.RunAsync(() => 0));
        }

        await Assert.That(dispatcher.StartedWorkers).IsEqualTo(2);
        await Assert.That(dispatcher.QueueDepth).IsEqualTo(2);

        Task<int> rejected = dispatcher.RunAsync(() => 1);
        await Assert.That(async () => await rejected).Throws<InvalidOperationException>();
        await Assert.That(dispatcher.RejectedTasks).IsEqualTo(1);

        release.Set();
        int[] results = await Task.WhenAll(tasks);
        await Assert.That(results.Distinct().Count()).IsLessThanOrEqualTo(3);
        await Assert.That(threadIds.Contains(Environment.CurrentManagedThreadId)).IsFalse();
        await Assert.That(dispatcher.CompletedTasks).IsEqualTo(4);
        await Assert.That(dispatcher.QueueDepth).IsEqualTo(0);
    }

    [Test]
    public async Task Cancelled_queued_task_does_not_execute_and_running_cancel_suppresses_result()
    {
        using var dispatcher = new BoundedWorkerDispatcher("cancel", workerCount: 1, queueCapacity: 4);
        using var release = new ManualResetEventSlim(false);
        var running = dispatcher.RunAsync(() =>
        {
            release.Wait();
            return 10;
        });

        using var queuedCts = new CancellationTokenSource();
        int queuedRuns = 0;
        Task<int> queued = dispatcher.RunAsync(() =>
        {
            Interlocked.Increment(ref queuedRuns);
            return 20;
        }, queuedCts.Token);
        await queuedCts.CancelAsync();

        using var runningCts = new CancellationTokenSource();
        using var startedCancelTask = new ManualResetEventSlim(false);
        using var runningGate = new ManualResetEventSlim(false);
        Task<int> cancelWhileRunning = dispatcher.RunAsync(() =>
        {
            startedCancelTask.Set();
            runningGate.Wait();
            return 30;
        }, runningCts.Token);

        release.Set();
        await Assert.That(startedCancelTask.Wait(TimeSpan.FromSeconds(5))).IsTrue();
        await runningCts.CancelAsync();
        runningGate.Set();
        await Assert.That(await running).IsEqualTo(10);
        await Assert.That(async () => await queued).Throws<OperationCanceledException>();
        await Assert.That(queuedRuns).IsEqualTo(0);
        await Assert.That(async () => await cancelWhileRunning).Throws<OperationCanceledException>();
        await Assert.That(dispatcher.CanceledBeforeStart).IsGreaterThanOrEqualTo(1);
        await Assert.That(dispatcher.CanceledAfterStart).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task Blocking_window_picker_domain_does_not_starve_management_queries()
    {
        using var release = new ManualResetEventSlim(false);
        Task<int> picker = DedicatedAsync.RunAsync(WorkDomain.WindowPicker, () =>
        {
            release.Wait();
            return 1;
        });
        Task<int> query = DedicatedAsync.RunAsync(WorkDomain.Management, () => 42);
        await Assert.That(await query.WaitAsync(TimeSpan.FromSeconds(5))).IsEqualTo(42);
        release.Set();
        await Assert.That(await picker.WaitAsync(TimeSpan.FromSeconds(5))).IsEqualTo(1);
    }

    [Test]
    public async Task Disposed_dispatcher_rejects_new_work_and_creates_no_additional_threads()
    {
        var dispatcher = new BoundedWorkerDispatcher("dispose", workerCount: 1, queueCapacity: 4);
        await Assert.That(await dispatcher.RunAsync(() => 7)).IsEqualTo(7);
        int workers = dispatcher.StartedWorkers;
        dispatcher.Dispose();
        await Assert.That(dispatcher.StartedWorkers).IsEqualTo(workers);
        Task<int> after = dispatcher.RunAsync(() => 1);
        await Assert.That(async () => await after).Throws<ObjectDisposedException>();
    }
}
