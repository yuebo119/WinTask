using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>Logical work domains with isolated bounded executors so blocking native/SQLite calls never starve each other.</summary>
public enum WorkDomain
{
    General = 0,
    HistoryRead = 1,
    HistoryWrite = 2,
    Metadata = 3,
    Management = 4,
    Actions = 5,
    FileOccupancy = 6,
    HistoryRequest = 7,
    WindowPicker = 8,
    ProcessDump = 9,
    Icons = 10,
    Bluetooth = 11,
    SystemControl = 12,
    Diagnosis = 13,
    Rules = 14,
}

/// <summary>Raised when a bounded work domain has no free queue slot; callers map it to E_BUSY.</summary>
public sealed class WorkQueueFullException : InvalidOperationException
{
    public WorkQueueFullException(string domain, int queueDepth, int queueCapacity)
        : base("有界后台任务队列已满：" + domain)
    {
        Domain = domain;
        QueueDepth = queueDepth;
        QueueCapacity = queueCapacity;
    }

    public string Domain { get; }

    public int QueueDepth { get; }

    public int QueueCapacity { get; }
}

/// <summary>
/// Fixed-size worker pool with a bounded queue, explicit rejection on overflow, cancellation before
/// start, and result suppression when the caller cancels while a blocking call is still running.
/// Worker threads are created once per dispatcher and reused for every task.
/// </summary>
public sealed class BoundedWorkerDispatcher : IDisposable
{
    private readonly string _name;
    private readonly int _workerCount;
    private readonly int _queueCapacity;
    private readonly Lock _gate = new();
    private readonly Queue<WorkItem> _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly ManualResetEventSlim _stopSignal = new(false);
    private readonly WaitHandle[] _waitHandles;
    private readonly Thread[] _workers;
    private long _completed;
    private long _rejected;
    private long _canceledBeforeStart;
    private long _canceledAfterStart;
    private int _started;
    private bool _stopped;
    private bool _disposed;

    public BoundedWorkerDispatcher(string name, int workerCount = 1, int queueCapacity = 256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(queueCapacity, 1);
        _name = name;
        _workerCount = workerCount;
        _queueCapacity = queueCapacity;
        _waitHandles = [_signal, _stopSignal.WaitHandle];
        _workers = new Thread[workerCount];
    }

    public string Name => _name;

    public int WorkerCount => _workerCount;

    public int QueueCapacity => _queueCapacity;

    public int QueueDepth
    {
        get
        {
            lock (_gate)
            {
                return _queue.Count;
            }
        }
    }

    public int StartedWorkers => Volatile.Read(ref _started);

    public long CompletedTasks => Interlocked.Read(ref _completed);

    public long RejectedTasks => Interlocked.Read(ref _rejected);

    public long CanceledBeforeStart => Interlocked.Read(ref _canceledBeforeStart);

    public long CanceledAfterStart => Interlocked.Read(ref _canceledAfterStart);

    /// <summary>Runs a synchronous action on a worker thread; returns a failed task immediately when the bounded queue is full.</summary>
    public Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (_stopped || _disposed)
            {
                return Task.FromException<T>(new ObjectDisposedException(nameof(BoundedWorkerDispatcher)));
            }

            if (_queue.Count >= _queueCapacity)
            {
                Interlocked.Increment(ref _rejected);
                return Task.FromException<T>(new WorkQueueFullException(_name, _queue.Count, _queueCapacity));
            }

            _queue.Enqueue(new WorkItem(
                () =>
                {
                    if (_disposed)
                    {
                        completion.TrySetException(new ObjectDisposedException(nameof(BoundedWorkerDispatcher)));
                        return;
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        Interlocked.Increment(ref _canceledBeforeStart);
                        completion.TrySetCanceled(cancellationToken);
                        return;
                    }

                    try
                    {
                        T result = action();
                        if (cancellationToken.IsCancellationRequested)
                        {
                            // A blocking call that already started cannot be interrupted; its late result
                            // is discarded instead of being committed after the request was canceled.
                            Interlocked.Increment(ref _canceledAfterStart);
                            completion.TrySetCanceled(cancellationToken);
                        }
                        else
                        {
                            completion.TrySetResult(result);
                        }
                    }
                    catch (OperationCanceledException ex)
                    {
                        completion.TrySetCanceled(ex.CancellationToken);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        completion.TrySetException(ex);
                    }
                    finally
                    {
                        Interlocked.Increment(ref _completed);
                    }
                },
                cancellationToken));

            EnsureWorkersLocked();
        }

        _signal.Set();
        return completion.Task;
    }

    /// <summary>Runs a synchronous action on a worker thread; returns a failed task immediately when the bounded queue is full.</summary>
    public Task RunAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunAsync<object?>(
            () =>
            {
                action();
                return null;
            },
            cancellationToken);
    }

    private void EnsureWorkersLocked()
    {
        for (int i = 0; i < _workers.Length; i++)
        {
            if (_workers[i] is not null)
            {
                continue;
            }

            int index = i;
            var thread = new Thread(() => WorkerLoop(index))
            {
                IsBackground = true,
                Name = $"WinTask-Worker-{_name}-{index}",
            };
            _workers[i] = thread;
            Interlocked.Increment(ref _started);
            thread.Start();
        }
    }

    private void WorkerLoop(int index)
    {
        while (true)
        {
            WorkItem item = default;
            bool hasItem = false;
            lock (_gate)
            {
                if (_queue.Count > 0)
                {
                    item = _queue.Dequeue();
                    hasItem = true;
                }
                else if (_stopped)
                {
                    return;
                }
            }

            if (!hasItem)
            {
                try
                {
                    // Broadcast stop wakes every idle worker; the AutoReset work signal still wakes
                    // one worker per enqueued item.
                    WaitHandle.WaitAny(_waitHandles);
                }
                catch (ObjectDisposedException)
                {
                    return;
                }

                continue;
            }

            item.Action();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var pending = new List<WorkItem>();
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            _stopped = true;
            while (_queue.Count > 0)
            {
                pending.Add(_queue.Dequeue());
            }
        }

        _stopSignal.Set();
        _signal.Set();
        for (int i = 0; i < pending.Count; i++)
        {
            Interlocked.Increment(ref _rejected);
            // Pending work items fail through their own continuations when invoked after stop.
            pending[i].Action();
        }

        for (int i = 0; i < _workers.Length; i++)
        {
            Thread? thread = _workers[i];
            if (thread is not null && thread.IsAlive && thread != Thread.CurrentThread)
            {
                thread.Join(200);
            }
        }
    }

    private readonly record struct WorkItem(Action Action, CancellationToken CancellationToken);
}

/// <summary>Process-wide lazily created domain dispatchers shared by adapters and services.</summary>
public static class BoundedWorkers
{
    private static readonly Lazy<BoundedWorkerDispatcher>[] s_dispatchers = CreateDispatchers();

    private static Lazy<BoundedWorkerDispatcher>[] CreateDispatchers()
    {
        int count = Enum.GetValues<WorkDomain>().Length;
        var result = new Lazy<BoundedWorkerDispatcher>[count];
        for (int i = 0; i < count; i++)
        {
            WorkDomain domain = (WorkDomain)i;
            result[i] = new Lazy<BoundedWorkerDispatcher>(() => Create(domain));
        }

        return result;
    }

    private static BoundedWorkerDispatcher Create(WorkDomain domain) => domain switch
    {
        WorkDomain.General => new BoundedWorkerDispatcher("general", workerCount: 2, queueCapacity: 256),
        WorkDomain.HistoryRead => new BoundedWorkerDispatcher("history-read", workerCount: 2, queueCapacity: 128),
        WorkDomain.HistoryWrite => new BoundedWorkerDispatcher("history-write", workerCount: 1, queueCapacity: 32),
        WorkDomain.Metadata => new BoundedWorkerDispatcher("metadata", workerCount: 1, queueCapacity: 512),
        WorkDomain.Management => new BoundedWorkerDispatcher("management", workerCount: 1, queueCapacity: 32),
        WorkDomain.Actions => new BoundedWorkerDispatcher("actions", workerCount: 1, queueCapacity: 32),
        WorkDomain.FileOccupancy => new BoundedWorkerDispatcher("file-occupancy", workerCount: 1, queueCapacity: 8),
        WorkDomain.HistoryRequest => new BoundedWorkerDispatcher("history-request", workerCount: 2, queueCapacity: 64),
        WorkDomain.WindowPicker => new BoundedWorkerDispatcher("window-picker", workerCount: 1, queueCapacity: 4),
        WorkDomain.ProcessDump => new BoundedWorkerDispatcher("process-dump", workerCount: 1, queueCapacity: 8),
        WorkDomain.Icons => new BoundedWorkerDispatcher("icons", workerCount: 1, queueCapacity: 256),
        WorkDomain.Bluetooth => new BoundedWorkerDispatcher("bluetooth", workerCount: 1, queueCapacity: 8),
        WorkDomain.SystemControl => new BoundedWorkerDispatcher("system-control", workerCount: 1, queueCapacity: 16),
        WorkDomain.Diagnosis => new BoundedWorkerDispatcher("diagnosis", workerCount: 1, queueCapacity: 4),
        WorkDomain.Rules => new BoundedWorkerDispatcher("rules", workerCount: 1, queueCapacity: 64),
        _ => new BoundedWorkerDispatcher("general", workerCount: 1, queueCapacity: 64),
    };

    public static BoundedWorkerDispatcher Get(WorkDomain domain) => s_dispatchers[(int)domain].Value;

    /// <summary>
    /// Diagnostics snapshot of dispatchers that have actually been created. Reading this never
    /// initializes lazy domains, so it is safe for memory/thread probes.
    /// </summary>
    public static IReadOnlyList<WorkerDomainDiagnostics> SnapshotCreated()
    {
        var result = new List<WorkerDomainDiagnostics>();
        for (int i = 0; i < s_dispatchers.Length; i++)
        {
            if (!s_dispatchers[i].IsValueCreated)
            {
                continue;
            }

            BoundedWorkerDispatcher dispatcher = s_dispatchers[i].Value;
            result.Add(new WorkerDomainDiagnostics(
                (WorkDomain)i,
                dispatcher.Name,
                dispatcher.WorkerCount,
                dispatcher.StartedWorkers,
                dispatcher.QueueDepth,
                dispatcher.QueueCapacity,
                dispatcher.CompletedTasks,
                dispatcher.RejectedTasks));
        }

        return result;
    }
}

/// <summary>Bounded worker domain state used by diagnostics and lifecycle tests.</summary>
public readonly record struct WorkerDomainDiagnostics(
    WorkDomain Domain,
    string Name,
    int WorkerBudget,
    int StartedWorkers,
    int QueueDepth,
    int QueueCapacity,
    long CompletedTasks,
    long RejectedTasks);
