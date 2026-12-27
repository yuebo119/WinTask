using System.Threading;
using WinTask.Domain;

namespace WinTask.Engine;

/// <summary>
/// Holds the latest published immutable snapshot. The store owns one reference; consumers acquire
/// counted leases and must dispose them. Publishing releases the store's reference to the old snapshot.
/// </summary>
public sealed class SnapshotStore : ILatestSnapshotSource
{
    private ProcessSnapshot? _latest;
    private long _publishCount;

    public long PublishCount => Volatile.Read(ref _publishCount);

    public ProcessSnapshot? Latest => Volatile.Read(ref _latest);

    /// <summary>Publishes a snapshot and transfers the caller's reference to the store.</summary>
    public void Publish(ProcessSnapshot snapshot)
    {
        System.ArgumentNullException.ThrowIfNull(snapshot);
        ProcessSnapshot? old = Interlocked.Exchange(ref _latest, snapshot);
        Interlocked.Increment(ref _publishCount);
        old?.Release();
    }

    /// <summary>Acquires a lease on the latest snapshot, or null when nothing has been published.</summary>
    public SnapshotLease? AcquireLatest()
    {
        while (true)
        {
            ProcessSnapshot? snapshot = Volatile.Read(ref _latest);
            if (snapshot is null)
            {
                return null;
            }

            try
            {
                snapshot.AddRef();
            }
            catch (System.ObjectDisposedException)
            {
                continue;
            }

            if (ReferenceEquals(snapshot, Volatile.Read(ref _latest)))
            {
                return SnapshotLease.Attach(snapshot);
            }

            snapshot.Release();
        }
    }

    /// <summary>Drops the store's reference (used when the app shuts down).</summary>
    public void Clear()
    {
        ProcessSnapshot? old = Interlocked.Exchange(ref _latest, null);
        old?.Release();
    }
}
