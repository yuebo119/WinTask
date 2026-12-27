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
}
