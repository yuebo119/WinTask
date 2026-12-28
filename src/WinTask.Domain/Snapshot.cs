using System;
using System.Collections.Generic;
using System.Threading;

namespace WinTask.Domain;

/// <summary>
/// Immutable, reference-counted process snapshot. A snapshot is filled by the sampler, published once,
/// then shared through <see cref="SnapshotLease"/>; the last lease returns it to its pool.
/// </summary>
public sealed class ProcessSnapshot
{
    private int _refCount = 1;
    private SnapshotPool? _pool;
    private ProcessSnapshot? _sharedBase;

    internal ProcessSnapshot(int capacity)
    {
        Columns = new ProcessColumns(capacity);
        System = SystemMetrics.Unavailable;
        Sources = Array.Empty<SourceHealth>();
    }

    internal ProcessSnapshot(ProcessColumns columns)
    {
        Columns = columns;
        System = SystemMetrics.Unavailable;
        Sources = Array.Empty<SourceHealth>();
    }

    public long Sequence { get; internal set; }

    public long TimestampUnixMs { get; internal set; }

    public long TimestampMonotonicMs { get; internal set; }

    /// <summary>Monotonic timestamp when this snapshot was published to the store (0 before publish).</summary>
    public long PublishMonotonicMs { get; internal set; }

    /// <summary>Columnar storage for process rows; valid indices are [0, Count).</summary>
    public ProcessColumns Columns { get; }

    /// <summary>Read-only row views over the columns (no per-row objects).</summary>
    public ProcessRowCollection Rows => new(Columns, Count);

    public int Count { get; internal set; }

    /// <summary>
    /// Number of real processes. PID 0 (System Idle Process) is excluded when the column buffer is
    /// built, so the snapshot row count is already the displayed/accounted process count.
    /// </summary>
    public int ProcessCountExcludingIdle => Count;

    public SystemMetrics System { get; internal set; }

    public IReadOnlyList<SourceHealth> Sources { get; internal set; }

    /// <summary>Per-source freshness/timestamps for this snapshot; local side-car, never part of CLI JSON.</summary>
    public IReadOnlyList<SourceSnapshotState> SourceStates { get; internal set; } = global::System.Array.Empty<SourceSnapshotState>();

    public int RefCount => Volatile.Read(ref _refCount);

    /// <summary>True when this snapshot borrows immutable base columns and owns only overlay blocks.</summary>
    public bool IsSharedOverlay => _sharedBase is not null;

    /// <summary>Sequence number of the NT base snapshot whose columns this overlay shares.</summary>
    public long? SharedBaseSequence { get; private set; }

    /// <summary>Returns the freshness state of a source by name, or null when the source is absent.</summary>
    public SourceSnapshotState? FindSourceState(string sourceName)
    {
        IReadOnlyList<SourceSnapshotState> states = SourceStates;
        for (int i = 0; i < states.Count; i++)
        {
            if (string.Equals(states[i].SourceName, sourceName, global::System.StringComparison.Ordinal))
            {
                return states[i];
            }
        }

        return null;
    }

    internal SnapshotPool? Pool => _pool;

    /// <summary>Acquires a counted lease; dispose it when the consumer is done reading.</summary>
    public SnapshotLease Acquire()
    {
        AddRef();
        return new SnapshotLease(this);
    }

    public void AddRef()
    {
        int count = Interlocked.Increment(ref _refCount);
        if (count <= 1)
        {
            Interlocked.Decrement(ref _refCount);
            throw new ObjectDisposedException(nameof(ProcessSnapshot));
        }
    }

    public void Release()
    {
        int count = Interlocked.Decrement(ref _refCount);
        if (count == 0)
        {
            _pool?.Return(this);
        }
        else if (count < 0)
        {
            Interlocked.Increment(ref _refCount);
            throw new InvalidOperationException("Snapshot was released more times than acquired.");
        }
    }

    internal void PrepareForReuse(long sequence, long timestampUnixMs, long timestampMonotonicMs)
    {
        if (_sharedBase is not null)
        {
            throw new InvalidOperationException("Shared overlay snapshots are not returned to the reusable snapshot pool.");
        }

        Sequence = sequence;
        TimestampUnixMs = timestampUnixMs;
        TimestampMonotonicMs = timestampMonotonicMs;
        PublishMonotonicMs = 0;
        Count = 0;
        Columns.Count = 0;
        System = SystemMetrics.Unavailable;
        Sources = Array.Empty<SourceHealth>();
        SourceStates = Array.Empty<SourceSnapshotState>();
        _refCount = 1;
    }

    internal void AttachSharedBase(ProcessSnapshot baseSnapshot)
    {
        _sharedBase = baseSnapshot;
        SharedBaseSequence = baseSnapshot.Sequence;
    }

    internal ProcessSnapshot? DetachSharedBase()
    {
        ProcessSnapshot? sharedBase = _sharedBase;
        _sharedBase = null;
        return sharedBase;
    }

    internal void AttachPool(SnapshotPool pool) => _pool = pool;

    internal void DetachPool() => _pool = null;

    internal void SetCount(int count)
    {
        Count = count;
        Columns.Count = count;
    }
}

/// <summary>Owned reference to a published snapshot. Must be disposed exactly once.</summary>
public sealed class SnapshotLease : IDisposable
{
    private ProcessSnapshot? _snapshot;

    internal SnapshotLease(ProcessSnapshot snapshot) => _snapshot = snapshot;

    /// <summary>Creates a lease for a reference the caller already acquired via <see cref="ProcessSnapshot.AddRef"/>.</summary>
    public static SnapshotLease Attach(ProcessSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new SnapshotLease(snapshot);
    }

    public ProcessSnapshot Snapshot => _snapshot ?? throw new ObjectDisposedException(nameof(SnapshotLease));

    public bool IsDisposed => Volatile.Read(ref _snapshot) is null;

    public void Dispose()
    {
        ProcessSnapshot? snapshot = Interlocked.Exchange(ref _snapshot, null);
        snapshot?.Release();
    }
}

/// <summary>
/// Fixed-capacity pool for <see cref="ProcessSnapshot"/> buffers. Counters are exposed for diagnostics
/// and Headless tests (no lease leaks, hits vs misses).
/// </summary>
public sealed class SnapshotPool
{
    private readonly int _maxCapacity;
    private readonly Lock _gate = new();
    private readonly Stack<ProcessSnapshot> _free = new();

    public SnapshotPool(int maxCapacity = 8)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxCapacity, 1);
        _maxCapacity = maxCapacity;
    }

    public int MaxCapacity => _maxCapacity;

    public int PoolHits { get; private set; }

    public int PoolMisses { get; private set; }

    public int SharedRentals { get; private set; }

    public int Outstanding { get; private set; }

    public int Available
    {
        get
        {
            lock (_gate)
            {
                return _free.Count;
            }
        }
    }

    /// <summary>Rents a snapshot initialized with a single reference owned by the caller.</summary>
    public ProcessSnapshot Rent(long sequence, long timestampUnixMs, long timestampMonotonicMs, int preferredCapacity = 512)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(preferredCapacity, 1);
        ProcessSnapshot? snapshot = null;
        lock (_gate)
        {
            if (_free.Count > 0)
            {
                snapshot = _free.Pop();
                PoolHits++;
            }
            else
            {
                PoolMisses++;
            }

            Outstanding++;
        }

        if (snapshot is null)
        {
            snapshot = new ProcessSnapshot(preferredCapacity);
            snapshot.AttachPool(this);
        }
        else if (snapshot.Columns.Capacity < preferredCapacity)
        {
            snapshot.Columns.EnsureCapacity(preferredCapacity);
        }

        snapshot.PrepareForReuse(sequence, timestampUnixMs, timestampMonotonicMs);
        return snapshot;
    }

    /// <summary>
    /// Rents an overlay snapshot that borrows immutable base columns and owns only overlay blocks.
    /// The returned snapshot holds a reference to <paramref name="baseSnapshot"/> and is not stored in
    /// the reusable snapshot pool when released (only its pooled overlay arrays return to ArrayPool).
    /// </summary>
    public ProcessSnapshot RentSharedOverlay(
        long sequence,
        long timestampUnixMs,
        long timestampMonotonicMs,
        ProcessSnapshot baseSnapshot,
        int count,
        ProcessColumnsOverlay overlayColumns = ProcessColumnsOverlay.All)
    {
        ArgumentNullException.ThrowIfNull(baseSnapshot);
        if (baseSnapshot.IsSharedOverlay)
        {
            throw new InvalidOperationException("Shared overlay snapshots must be based on an owning NT snapshot.");
        }

        if ((uint)count > (uint)baseSnapshot.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        baseSnapshot.AddRef();
        ProcessColumns columns;
        try
        {
            columns = ProcessColumns.CreateSharedOverlay(baseSnapshot.Columns, count, overlayColumns);
        }
        catch
        {
            baseSnapshot.Release();
            throw;
        }

        var snapshot = new ProcessSnapshot(columns)
        {
            Sequence = sequence,
            TimestampUnixMs = timestampUnixMs,
            TimestampMonotonicMs = timestampMonotonicMs,
        };
        snapshot.AttachSharedBase(baseSnapshot);
        snapshot.SetCount(count);
        snapshot.AttachPool(this);
        lock (_gate)
        {
            Outstanding++;
            SharedRentals++;
        }

        return snapshot;
    }

    internal void Return(ProcessSnapshot snapshot)
    {
        if (!ReferenceEquals(snapshot.Pool, this))
        {
            throw new InvalidOperationException("Snapshot does not belong to this pool.");
        }

        if (snapshot.IsSharedOverlay)
        {
            ProcessSnapshot? sharedBase = snapshot.DetachSharedBase();
            snapshot.Columns.ReleaseSharedOverlay();
            snapshot.DetachPool();
            snapshot.Count = 0;
            snapshot.System = SystemMetrics.Unavailable;
            snapshot.Sources = Array.Empty<SourceHealth>();
            snapshot.SourceStates = Array.Empty<SourceSnapshotState>();
            lock (_gate)
            {
                Outstanding--;
            }

            sharedBase?.Release();
            return;
        }

        int lastCount = snapshot.Count;
        int capacity = snapshot.Columns.Capacity;
        snapshot.DetachPool();
        snapshot.Columns.ClearReferences();
        snapshot.Columns.Count = 0;
        snapshot.Count = 0;
        snapshot.System = SystemMetrics.Unavailable;
        snapshot.Sources = Array.Empty<SourceHealth>();
        snapshot.SourceStates = Array.Empty<SourceSnapshotState>();
        // A peak process count must not pin enlarged column arrays forever: trim oversized buffers
        // back to a small working size once the row count has dropped.
        if (capacity > 2048 && lastCount < capacity / 4)
        {
            int target = 256;
            while (target < lastCount * 2 && target < 2048)
            {
                target *= 2;
            }

            snapshot.Columns.ResetCapacity(target);
        }

        bool stored = false;
        lock (_gate)
        {
            Outstanding--;
            if (_free.Count < _maxCapacity)
            {
                snapshot.AttachPool(this);
                _free.Push(snapshot);
                stored = true;
            }
        }

        if (!stored)
        {
            snapshot.AttachPool(this);
        }
    }
}
