using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>
/// Bridges synchronous Win32, PDH and SQLite calls to async callers using an isolated background
/// thread. Naturally async operations (pipes, timers, delays,
/// streams) are awaited directly, while blocking native/database calls run on dedicated threads so
/// they never block the UI, sampling threads or the shared thread pool.
/// </summary>
public static class DedicatedAsync
{
    /// <summary>Runs a synchronous function on a dedicated background thread and exposes a Task.</summary>
    public static Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                completion.TrySetResult(action());
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                completion.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "WinTask-AsyncWork",
        };
        thread.Start();
        return completion.Task;
    }

    /// <summary>Runs a synchronous action on a dedicated background thread and exposes a Task.</summary>
    public static Task RunAsync(Action action, CancellationToken cancellationToken = default)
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
}
