using System;
using System.Threading;
using System.Threading.Tasks;

namespace WinTask.Domain;

/// <summary>
/// Compatibility bridge for synchronous Win32, PDH and SQLite calls invoked from async callers.
/// Runs work on the bounded, reusable <see cref="WorkDomain.General"/> worker pool instead of
/// creating a new OS thread per call; domain-specific callers should use
/// <see cref="BoundedWorkers.Get"/> so blocking work never starves other domains.
/// </summary>
public static class DedicatedAsync
{
    /// <summary>Runs a synchronous function on the bounded general worker pool and exposes a Task.</summary>
    public static Task<T> RunAsync<T>(Func<T> action, CancellationToken cancellationToken = default) =>
        BoundedWorkers.Get(WorkDomain.General).RunAsync(action, cancellationToken);

    /// <summary>Runs a synchronous function on the bounded worker pool of one domain.</summary>
    public static Task<T> RunAsync<T>(WorkDomain domain, Func<T> action, CancellationToken cancellationToken = default) =>
        BoundedWorkers.Get(domain).RunAsync(action, cancellationToken);

    /// <summary>Runs a synchronous action on the bounded general worker pool and exposes a Task.</summary>
    public static Task RunAsync(Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return BoundedWorkers.Get(WorkDomain.General).RunAsync(action, cancellationToken);
    }

    /// <summary>Runs a synchronous action on the bounded worker pool of one domain.</summary>
    public static Task RunAsync(WorkDomain domain, Action action, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return BoundedWorkers.Get(domain).RunAsync(action, cancellationToken);
    }

    /// <summary>Runs a Result-returning worker action and converts scheduling failures to structured errors.</summary>
    public static async Task<Result<T>> RunResultAsync<T>(
        WorkDomain domain,
        Func<Result<T>> action,
        string stage,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await BoundedWorkers.Get(domain).RunAsync(action, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkQueueFullException)
        {
            return Result<T>.Failure(WinTaskErrorCodes.Busy, "后台任务队列繁忙，请稍后重试", stage);
        }
        catch (ObjectDisposedException)
        {
            return Result<T>.Failure(WinTaskErrorCodes.InvalidState, "后台工作域已释放", stage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return Result<T>.Failure(WinTaskErrorCodes.Cancelled, "操作已取消", stage);
        }
    }

    /// <summary>Runs a CommandOutcome-returning worker action and converts scheduling failures to structured errors.</summary>
    public static async Task<CommandOutcome> RunOutcomeAsync(
        WorkDomain domain,
        Func<CommandOutcome> action,
        string stage,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await BoundedWorkers.Get(domain).RunAsync(action, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkQueueFullException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.Busy, "后台任务队列繁忙，请稍后重试", stage);
        }
        catch (ObjectDisposedException)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.InvalidState, "后台工作域已释放", stage);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return CommandOutcome.Fail(WinTaskErrorCodes.Cancelled, "操作已取消", stage);
        }
    }

    /// <summary>Maps a scheduling failure from a worker domain to the shared structured error vocabulary.</summary>
    public static Result<T> MapFailure<T>(Exception exception, string stage)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            WorkQueueFullException => Result<T>.Failure(WinTaskErrorCodes.Busy, "后台任务队列繁忙，请稍后重试", stage),
            ObjectDisposedException => Result<T>.Failure(WinTaskErrorCodes.InvalidState, "后台工作域已释放", stage),
            OperationCanceledException => Result<T>.Failure(WinTaskErrorCodes.Cancelled, "操作已取消", stage),
            _ => Result<T>.Failure(WinTaskErrorCodes.SourceFailed, exception.GetType().Name, stage),
        };
    }
}
