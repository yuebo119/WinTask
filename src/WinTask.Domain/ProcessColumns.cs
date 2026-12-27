using System;
using System.Collections;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>
/// Columnar (SoA) storage for process snapshot rows. One contiguous array per field keeps sampling
/// writes cache-friendly, removes per-row object allocation, and lets views/sorters read columns
/// directly. Producers own writes; readers receive a <see cref="ProcessRowCollection"/> view.
/// </summary>
public sealed class ProcessColumns
{
    private int _capacity;

    public ProcessColumns(int capacity = 0)
    {
        if (capacity > 0)
        {
            EnsureCapacity(capacity);
        }
    }

    public int Count { get; set; }

    public int Capacity => _capacity;

    public ProcessKey[] Keys { get; private set; } = [];

    public string[] Names { get; private set; } = [];

    public string[] Statuses { get; private set; } = [];

    public string?[] Paths { get; private set; } = [];

    public string?[] GroupNames { get; private set; } = [];

    public string?[] GpuEngines { get; private set; } = [];

    public string?[] UserNames { get; private set; } = [];

    public string?[] CommandLines { get; private set; } = [];

    public string?[] Publishers { get; private set; } = [];

    public string?[] Signatures { get; private set; } = [];

    public string?[] UserSids { get; private set; } = [];

    public string?[] DisplayNames { get; private set; } = [];

    public string?[] ApplicationNames { get; private set; } = [];

    public string?[] PackageGroupKeys { get; private set; } = [];

    public string?[] PackageLogoPaths { get; private set; } = [];

    public string?[] GroupKeys { get; private set; } = [];

    public ProcessIdentitySource[] IdentitySources { get; private set; } = [];

    public uint[] WorkUnitOwnerPids { get; private set; } = [];

    public double?[] CpuPercents { get; private set; } = [];

    public double?[] MemoryBytes { get; private set; } = [];

    public double?[] DiskBytesPerSecond { get; private set; } = [];

    public double?[] NetworkMbps { get; private set; } = [];

    public double?[] GpuPercents { get; private set; } = [];

    public double?[] CpuUtilityPercents { get; private set; } = [];

    public ProcessPowerLevel?[] Powers { get; private set; } = [];

    public uint[] ParentPids { get; private set; } = [];

    public int[] ThreadCounts { get; private set; } = [];

    public int[] HandleCounts { get; private set; } = [];

    public int[] SessionIds { get; private set; } = [];

    public long?[] WorkingSetBytes { get; private set; } = [];

    public long?[] CommitBytes { get; private set; } = [];

    public long?[] ReadBytesPerSecond { get; private set; } = [];

    public long?[] WriteBytesPerSecond { get; private set; } = [];

    public long?[] OtherBytesPerSecond { get; private set; } = [];

    public double?[] ReadOperationsPerSecond { get; private set; } = [];

    public double?[] WriteOperationsPerSecond { get; private set; } = [];

    public double?[] OtherOperationsPerSecond { get; private set; } = [];

    public long?[] NetworkSendBytesPerSecond { get; private set; } = [];

    public long?[] NetworkReceiveBytesPerSecond { get; private set; } = [];

    public long?[] GpuDedicatedMemoryBytes { get; private set; } = [];

    public int?[] PriorityClasses { get; private set; } = [];

    public ProcessFlags[] Flags { get; private set; } = [];

    public ProcessRowView Row(int index) => new(this, index);

    public void EnsureCapacity(int capacity)
    {
        if (capacity <= _capacity)
        {
            return;
        }

        int next = _capacity == 0 ? 16 : _capacity;
        while (next < capacity)
        {
            next = checked(next * 2);
        }

        int count = Count;
        Keys = Grow(Keys, next, count);
        Names = Grow(Names, next, count);
        Statuses = Grow(Statuses, next, count);
        Paths = Grow(Paths, next, count);
        GroupNames = Grow(GroupNames, next, count);
        GpuEngines = Grow(GpuEngines, next, count);
        UserNames = Grow(UserNames, next, count);
        CommandLines = Grow(CommandLines, next, count);
        Publishers = Grow(Publishers, next, count);
        Signatures = Grow(Signatures, next, count);
        UserSids = Grow(UserSids, next, count);
        DisplayNames = Grow(DisplayNames, next, count);
        ApplicationNames = Grow(ApplicationNames, next, count);
        PackageGroupKeys = Grow(PackageGroupKeys, next, count);
        PackageLogoPaths = Grow(PackageLogoPaths, next, count);
        GroupKeys = Grow(GroupKeys, next, count);
        IdentitySources = Grow(IdentitySources, next, count);
        WorkUnitOwnerPids = Grow(WorkUnitOwnerPids, next, count);
        CpuPercents = Grow(CpuPercents, next, count);
        MemoryBytes = Grow(MemoryBytes, next, count);
        DiskBytesPerSecond = Grow(DiskBytesPerSecond, next, count);
        NetworkMbps = Grow(NetworkMbps, next, count);
        GpuPercents = Grow(GpuPercents, next, count);
        CpuUtilityPercents = Grow(CpuUtilityPercents, next, count);
        Powers = Grow(Powers, next, count);
        ParentPids = Grow(ParentPids, next, count);
        ThreadCounts = Grow(ThreadCounts, next, count);
        HandleCounts = Grow(HandleCounts, next, count);
        SessionIds = Grow(SessionIds, next, count);
        WorkingSetBytes = Grow(WorkingSetBytes, next, count);
        CommitBytes = Grow(CommitBytes, next, count);
        ReadBytesPerSecond = Grow(ReadBytesPerSecond, next, count);
        WriteBytesPerSecond = Grow(WriteBytesPerSecond, next, count);
        OtherBytesPerSecond = Grow(OtherBytesPerSecond, next, count);
        ReadOperationsPerSecond = Grow(ReadOperationsPerSecond, next, count);
        WriteOperationsPerSecond = Grow(WriteOperationsPerSecond, next, count);
        OtherOperationsPerSecond = Grow(OtherOperationsPerSecond, next, count);
        NetworkSendBytesPerSecond = Grow(NetworkSendBytesPerSecond, next, count);
        NetworkReceiveBytesPerSecond = Grow(NetworkReceiveBytesPerSecond, next, count);
        GpuDedicatedMemoryBytes = Grow(GpuDedicatedMemoryBytes, next, count);
        PriorityClasses = Grow(PriorityClasses, next, count);
        Flags = Grow(Flags, next, count);
        _capacity = next;
    }

    /// <summary>Copies another column buffer into this one; used by the UI double-buffered snapshot view.</summary>
    public void CopyFrom(ProcessColumns source, int count)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (count < 0 || count > source.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        EnsureCapacity(count);
        if (count > 0)
        {
            Array.Copy(source.Keys, Keys, count);
            Array.Copy(source.Names, Names, count);
            Array.Copy(source.Statuses, Statuses, count);
            Array.Copy(source.Paths, Paths, count);
            Array.Copy(source.GroupNames, GroupNames, count);
            Array.Copy(source.GpuEngines, GpuEngines, count);
            Array.Copy(source.UserNames, UserNames, count);
            Array.Copy(source.CommandLines, CommandLines, count);
            Array.Copy(source.Publishers, Publishers, count);
            Array.Copy(source.Signatures, Signatures, count);
            Array.Copy(source.UserSids, UserSids, count);
            Array.Copy(source.DisplayNames, DisplayNames, count);
            Array.Copy(source.ApplicationNames, ApplicationNames, count);
            Array.Copy(source.PackageGroupKeys, PackageGroupKeys, count);
            Array.Copy(source.PackageLogoPaths, PackageLogoPaths, count);
            Array.Copy(source.GroupKeys, GroupKeys, count);
            Array.Copy(source.IdentitySources, IdentitySources, count);
            Array.Copy(source.WorkUnitOwnerPids, WorkUnitOwnerPids, count);
            Array.Copy(source.CpuPercents, CpuPercents, count);
            Array.Copy(source.MemoryBytes, MemoryBytes, count);
            Array.Copy(source.DiskBytesPerSecond, DiskBytesPerSecond, count);
            Array.Copy(source.NetworkMbps, NetworkMbps, count);
            Array.Copy(source.GpuPercents, GpuPercents, count);
            Array.Copy(source.CpuUtilityPercents, CpuUtilityPercents, count);
            Array.Copy(source.Powers, Powers, count);
            Array.Copy(source.ParentPids, ParentPids, count);
            Array.Copy(source.ThreadCounts, ThreadCounts, count);
            Array.Copy(source.HandleCounts, HandleCounts, count);
            Array.Copy(source.SessionIds, SessionIds, count);
            Array.Copy(source.WorkingSetBytes, WorkingSetBytes, count);
            Array.Copy(source.CommitBytes, CommitBytes, count);
            Array.Copy(source.ReadBytesPerSecond, ReadBytesPerSecond, count);
            Array.Copy(source.WriteBytesPerSecond, WriteBytesPerSecond, count);
            Array.Copy(source.OtherBytesPerSecond, OtherBytesPerSecond, count);
            Array.Copy(source.ReadOperationsPerSecond, ReadOperationsPerSecond, count);
            Array.Copy(source.WriteOperationsPerSecond, WriteOperationsPerSecond, count);
            Array.Copy(source.OtherOperationsPerSecond, OtherOperationsPerSecond, count);
            Array.Copy(source.NetworkSendBytesPerSecond, NetworkSendBytesPerSecond, count);
            Array.Copy(source.NetworkReceiveBytesPerSecond, NetworkReceiveBytesPerSecond, count);
            Array.Copy(source.GpuDedicatedMemoryBytes, GpuDedicatedMemoryBytes, count);
            Array.Copy(source.PriorityClasses, PriorityClasses, count);
            Array.Copy(source.Flags, Flags, count);
        }

        Count = count;
    }

    /// <summary>
    /// Copies another column buffer while removing the first row whose PID matches
    /// <paramref name="excludedPid"/>. Presentation uses this to omit the Windows PID 0
    /// System Idle Process pseudo-row from process lists without mutating the raw snapshot.
    /// Returns the copied row count.
    /// </summary>
    public int CopyFromExcludingPid(ProcessColumns source, int count, uint excludedPid)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (count < 0 || count > source.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        int skip = -1;
        for (int i = 0; i < count; i++)
        {
            if (source.Keys[i].Pid == excludedPid)
            {
                skip = i;
                break;
            }
        }

        CopyFrom(source, count);
        if (skip < 0)
        {
            return count;
        }

        int tail = count - skip - 1;
        if (tail > 0)
        {
            ShiftLeft(skip, tail);
        }

        Count = count - 1;
        return Count;
    }

    private void ShiftLeft(int index, int length)
    {
        int source = index + 1;
        Array.Copy(Keys, source, Keys, index, length);
        Array.Copy(Names, source, Names, index, length);
        Array.Copy(Statuses, source, Statuses, index, length);
        Array.Copy(Paths, source, Paths, index, length);
        Array.Copy(GroupNames, source, GroupNames, index, length);
        Array.Copy(GpuEngines, source, GpuEngines, index, length);
        Array.Copy(UserNames, source, UserNames, index, length);
        Array.Copy(CommandLines, source, CommandLines, index, length);
        Array.Copy(Publishers, source, Publishers, index, length);
        Array.Copy(Signatures, source, Signatures, index, length);
        Array.Copy(UserSids, source, UserSids, index, length);
        Array.Copy(DisplayNames, source, DisplayNames, index, length);
        Array.Copy(ApplicationNames, source, ApplicationNames, index, length);
        Array.Copy(PackageGroupKeys, source, PackageGroupKeys, index, length);
        Array.Copy(PackageLogoPaths, source, PackageLogoPaths, index, length);
        Array.Copy(GroupKeys, source, GroupKeys, index, length);
        Array.Copy(IdentitySources, source, IdentitySources, index, length);
        Array.Copy(WorkUnitOwnerPids, source, WorkUnitOwnerPids, index, length);
        Array.Copy(CpuPercents, source, CpuPercents, index, length);
        Array.Copy(MemoryBytes, source, MemoryBytes, index, length);
        Array.Copy(DiskBytesPerSecond, source, DiskBytesPerSecond, index, length);
        Array.Copy(NetworkMbps, source, NetworkMbps, index, length);
        Array.Copy(GpuPercents, source, GpuPercents, index, length);
        Array.Copy(CpuUtilityPercents, source, CpuUtilityPercents, index, length);
        Array.Copy(Powers, source, Powers, index, length);
        Array.Copy(ParentPids, source, ParentPids, index, length);
        Array.Copy(ThreadCounts, source, ThreadCounts, index, length);
        Array.Copy(HandleCounts, source, HandleCounts, index, length);
        Array.Copy(SessionIds, source, SessionIds, index, length);
        Array.Copy(WorkingSetBytes, source, WorkingSetBytes, index, length);
        Array.Copy(CommitBytes, source, CommitBytes, index, length);
        Array.Copy(ReadBytesPerSecond, source, ReadBytesPerSecond, index, length);
        Array.Copy(WriteBytesPerSecond, source, WriteBytesPerSecond, index, length);
        Array.Copy(OtherBytesPerSecond, source, OtherBytesPerSecond, index, length);
        Array.Copy(ReadOperationsPerSecond, source, ReadOperationsPerSecond, index, length);
        Array.Copy(WriteOperationsPerSecond, source, WriteOperationsPerSecond, index, length);
        Array.Copy(OtherOperationsPerSecond, source, OtherOperationsPerSecond, index, length);
        Array.Copy(NetworkSendBytesPerSecond, source, NetworkSendBytesPerSecond, index, length);
        Array.Copy(NetworkReceiveBytesPerSecond, source, NetworkReceiveBytesPerSecond, index, length);
        Array.Copy(GpuDedicatedMemoryBytes, source, GpuDedicatedMemoryBytes, index, length);
        Array.Copy(PriorityClasses, source, PriorityClasses, index, length);
        Array.Copy(Flags, source, Flags, index, length);
    }

    /// <summary>Clears string references in the used range so pooled buffers do not retain exited process data.</summary>
    public void ClearReferences()
    {
        int count = Math.Min(Count, _capacity);
        if (count <= 0)
        {
            return;
        }

        Array.Clear(Names, 0, count);
        Array.Clear(Statuses, 0, count);
        Array.Clear(Paths, 0, count);
        Array.Clear(GroupNames, 0, count);
        Array.Clear(GpuEngines, 0, count);
        Array.Clear(UserNames, 0, count);
        Array.Clear(CommandLines, 0, count);
        Array.Clear(Publishers, 0, count);
        Array.Clear(Signatures, 0, count);
        Array.Clear(UserSids, 0, count);
        Array.Clear(DisplayNames, 0, count);
        Array.Clear(ApplicationNames, 0, count);
        Array.Clear(PackageGroupKeys, 0, count);
        Array.Clear(PackageLogoPaths, 0, count);
        Array.Clear(GroupKeys, 0, count);
    }

    public void Clear()
    {
        ClearReferences();
        Count = 0;
    }

    private static T[] Grow<T>(T[] source, int capacity, int count)
    {
        var next = new T[capacity];
        if (count > 0)
        {
            Array.Copy(source, next, count);
        }

        return next;
    }
}

/// <summary>
/// Lightweight read-only view of one row. Backed either by a <see cref="ProcessColumns"/> buffer
/// (zero allocation in hot paths) or by a standalone <see cref="ProcessRow"/> (aggregates/tests/commands).
/// </summary>
public readonly struct ProcessRowView
{
    private readonly ProcessColumns? _columns;
    private readonly int _index;
    private readonly ProcessRow? _row;

    public ProcessRowView(ProcessRow row)
    {
        _row = row ?? throw new ArgumentNullException(nameof(row));
        _columns = null;
        _index = 0;
    }

    internal ProcessRowView(ProcessColumns columns, int index)
    {
        _columns = columns;
        _index = index;
        _row = null;
    }

    public bool IsValid => _row is not null || _columns is not null;

    public ProcessKey Key => _row is not null ? _row.Key : _columns!.Keys[_index];

    public string Name => _row is not null ? _row.Name : _columns!.Names[_index];

    public string Status => _row is not null ? _row.Status : _columns!.Statuses[_index];

    public double? CpuPercent => _row is not null ? _row.CpuPercent : _columns!.CpuPercents[_index];

    public double? MemoryBytes => _row is not null ? _row.MemoryBytes : _columns!.MemoryBytes[_index];

    public double? DiskBytesPerSecond => _row is not null ? _row.DiskBytesPerSecond : _columns!.DiskBytesPerSecond[_index];

    public double? NetworkMbps => _row is not null ? _row.NetworkMbps : _columns!.NetworkMbps[_index];

    public double? GpuPercent => _row is not null ? _row.GpuPercent : _columns!.GpuPercents[_index];

    public ProcessPowerLevel? Power => _row is not null ? _row.Power : _columns!.Powers[_index];

    public string? Path => _row is not null ? _row.Path : _columns!.Paths[_index];

    public string? GroupName => _row is not null ? _row.GroupName : _columns!.GroupNames[_index];

    public double? CpuUtilityPercent => _row is not null ? _row.CpuUtilityPercent : _columns!.CpuUtilityPercents[_index];

    public string? GpuEngine => _row is not null ? _row.GpuEngine : _columns!.GpuEngines[_index];

    public uint ParentPid => _row is not null ? _row.ParentPid : _columns!.ParentPids[_index];

    public int ThreadCount => _row is not null ? _row.ThreadCount : _columns!.ThreadCounts[_index];

    public int HandleCount => _row is not null ? _row.HandleCount : _columns!.HandleCounts[_index];

    public string? UserName => _row is not null ? _row.UserName : _columns!.UserNames[_index];

    public string? CommandLine => _row is not null ? _row.CommandLine : _columns!.CommandLines[_index];

    public string? Publisher => _row is not null ? _row.Publisher : _columns!.Publishers[_index];

    public string? Signature => _row is not null ? _row.Signature : _columns!.Signatures[_index];

    public long? WorkingSetBytes => _row is not null ? _row.WorkingSetBytes : _columns!.WorkingSetBytes[_index];

    public long? CommitBytes => _row is not null ? _row.CommitBytes : _columns!.CommitBytes[_index];

    public long? ReadBytesPerSecond => _row is not null ? _row.ReadBytesPerSecond : _columns!.ReadBytesPerSecond[_index];

    public long? WriteBytesPerSecond => _row is not null ? _row.WriteBytesPerSecond : _columns!.WriteBytesPerSecond[_index];

    public long? OtherBytesPerSecond => _row is not null ? _row.OtherBytesPerSecond : _columns!.OtherBytesPerSecond[_index];

    public double? ReadOperationsPerSecond => _row is not null ? _row.ReadOperationsPerSecond : _columns!.ReadOperationsPerSecond[_index];

    public double? WriteOperationsPerSecond => _row is not null ? _row.WriteOperationsPerSecond : _columns!.WriteOperationsPerSecond[_index];

    public double? OtherOperationsPerSecond => _row is not null ? _row.OtherOperationsPerSecond : _columns!.OtherOperationsPerSecond[_index];

    public long? NetworkSendBytesPerSecond => _row is not null ? _row.NetworkSendBytesPerSecond : _columns!.NetworkSendBytesPerSecond[_index];

    public long? NetworkReceiveBytesPerSecond => _row is not null ? _row.NetworkReceiveBytesPerSecond : _columns!.NetworkReceiveBytesPerSecond[_index];

    public long? GpuDedicatedMemoryBytes => _row is not null ? _row.GpuDedicatedMemoryBytes : _columns!.GpuDedicatedMemoryBytes[_index];

    public int? PriorityClass => _row is not null ? _row.PriorityClass : _columns!.PriorityClasses[_index];

    public int SessionId => _row is not null ? _row.SessionId : _columns!.SessionIds[_index];

    public ProcessFlags Flags => _row is not null ? _row.Flags : _columns!.Flags[_index];

    public bool IsSuspended => _row is not null ? _row.IsSuspended : Flags.HasFlag(ProcessFlags.Suspended);

    public bool IsEfficiencyMode => _row is not null ? _row.IsEfficiencyMode : Flags.HasFlag(ProcessFlags.EfficiencyMode);

    public bool IsProtected => _row is not null ? _row.IsProtected : Flags.HasFlag(ProcessFlags.Protected);

    public bool HasVisibleWindow => _row is not null ? _row.HasVisibleWindow : Flags.HasFlag(ProcessFlags.HasVisibleWindow);

    public bool IsElevated => _row is not null ? _row.IsElevated : Flags.HasFlag(ProcessFlags.Elevated);

    public bool Is32Bit => _row is not null ? _row.Is32Bit : Flags.HasFlag(ProcessFlags.Is32Bit);

    public string? UserSid => _row is not null ? _row.UserSid : _columns!.UserSids[_index];

    public string? DisplayName => _row is not null ? _row.DisplayName : _columns!.DisplayNames[_index];

    public string? ApplicationName => _row is not null ? _row.ApplicationName : _columns!.ApplicationNames[_index];

    public string? PackageGroupKey => _row is not null ? _row.PackageGroupKey : _columns!.PackageGroupKeys[_index];

    public string? PackageLogoPath => _row is not null ? _row.PackageLogoPath : _columns!.PackageLogoPaths[_index];

    public string? GroupKey => _row is not null ? _row.GroupKey : _columns!.GroupKeys[_index];

    public ProcessIdentitySource IdentitySource => _row is not null ? _row.IdentitySource : _columns!.IdentitySources[_index];

    public uint WorkUnitOwnerPid => _row is not null ? _row.WorkUnitOwnerPid : _columns!.WorkUnitOwnerPids[_index];

    public bool IsCritical => _row is not null ? _row.IsCritical : Flags.HasFlag(ProcessFlags.Critical);

    public uint Pid => Key.Pid;

    public DateTimeOffset? StartTimeUtc => Key.CreationTimeUtc;

    public ProcessPriorityLevel Priority => PriorityClass switch
    {
        0 => ProcessPriorityLevel.Idle,
        1 => ProcessPriorityLevel.BelowNormal,
        2 => ProcessPriorityLevel.Normal,
        3 => ProcessPriorityLevel.AboveNormal,
        4 => ProcessPriorityLevel.High,
        5 => ProcessPriorityLevel.Realtime,
        _ => ProcessPriorityLevel.Normal,
    };

    /// <summary>Materializes a standalone immutable row; use only at boundaries that outlive the snapshot view.</summary>
    public ProcessRow ToRow() => _row ?? new ProcessRow(
        Key,
        Name,
        Status,
        CpuPercent,
        MemoryBytes,
        DiskBytesPerSecond,
        NetworkMbps,
        GpuPercent,
        Power,
        Path,
        GroupName,
        CpuUtilityPercent,
        GpuEngine,
        ParentPid,
        ThreadCount,
        HandleCount,
        UserName,
        CommandLine,
        Publisher,
        Signature,
        WorkingSetBytes,
        CommitBytes,
        ReadBytesPerSecond,
        WriteBytesPerSecond,
        NetworkSendBytesPerSecond,
        NetworkReceiveBytesPerSecond,
        GpuDedicatedMemoryBytes,
        PriorityClass,
        SessionId,
        IsSuspended,
        IsEfficiencyMode,
        IsProtected,
        HasVisibleWindow,
        IsElevated,
        Flags,
        UserSid,
        OtherBytesPerSecond,
        ReadOperationsPerSecond,
        WriteOperationsPerSecond,
        OtherOperationsPerSecond,
        DisplayName,
        ApplicationName,
        PackageGroupKey,
        PackageLogoPath,
        GroupKey,
        IdentitySource,
        WorkUnitOwnerPid);

    public static implicit operator ProcessRowView(ProcessRow row) => new(row);
}

/// <summary>Read-only list of row views over a column buffer with a fixed count.</summary>
public readonly struct ProcessRowCollection : IReadOnlyList<ProcessRowView>
{
    private readonly ProcessColumns? _columns;
    private readonly int _count;

    public ProcessRowCollection(ProcessColumns columns, int count)
    {
        ArgumentNullException.ThrowIfNull(columns);
        _columns = columns;
        _count = Math.Clamp(count, 0, columns.Count);
    }

    public int Count => _count;

    public int Length => _count;

    public ProcessRowView this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _columns!.Row(index);
        }
    }

    public Enumerator GetEnumerator() => new(_columns!, _count);

    IEnumerator<ProcessRowView> IEnumerable<ProcessRowView>.GetEnumerator() => new Enumerator(_columns!, _count);

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public struct Enumerator : IEnumerator<ProcessRowView>
    {
        private readonly ProcessColumns _columns;
        private readonly int _count;
        private int _index;

        internal Enumerator(ProcessColumns columns, int count)
        {
            _columns = columns;
            _count = count;
            _index = -1;
        }

        public ProcessRowView Current => _columns.Row(_index);

        object IEnumerator.Current => Current;

        public bool MoveNext()
        {
            int next = _index + 1;
            if (next >= _count)
            {
                _index = _count;
                return false;
            }

            _index = next;
            return true;
        }

        public void Reset() => _index = -1;

        public void Dispose()
        {
        }
    }
}
