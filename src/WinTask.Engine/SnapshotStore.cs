using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Holds the latest published immutable snapshot. The store owns one reference; consumers acquire
/// counted leases and must dispose them. Publishing releases the store's reference to the old snapshot.
/// Exchange/AddRef happen under one lock so a snapshot cannot be returned to its pool between
/// loading the latest pointer and taking the reference (reference-count ABA window).
/// </summary>
public sealed class SnapshotStore : ILatestSnapshotSource
{
    private readonly Lock _gate = new();
    private ProcessSnapshot? _latest;
    private long _publishCount;

    public long PublishCount => Volatile.Read(ref _publishCount);

    public ProcessSnapshot? Latest => Volatile.Read(ref _latest);

    /// <summary>Publishes a snapshot and transfers the caller's reference to the store.</summary>
    public void Publish(ProcessSnapshot snapshot)
    {
        System.ArgumentNullException.ThrowIfNull(snapshot);
        ProcessSnapshot? old;
        lock (_gate)
        {
            old = _latest;
            _latest = snapshot;
            Interlocked.Increment(ref _publishCount);
        }

        old?.Release();
    }

    /// <summary>Acquires a lease on the latest snapshot, or null when nothing has been published.</summary>
    public SnapshotLease? AcquireLatest()
    {
        lock (_gate)
        {
            ProcessSnapshot? snapshot = _latest;
            if (snapshot is null)
            {
                return null;
            }

            snapshot.AddRef();
            return SnapshotLease.Attach(snapshot);
        }
    }

    /// <summary>Drops the store's reference (used when the app shuts down).</summary>
    public void Clear()
    {
        ProcessSnapshot? old;
        lock (_gate)
        {
            old = _latest;
            _latest = null;
        }

        old?.Release();
    }
}
