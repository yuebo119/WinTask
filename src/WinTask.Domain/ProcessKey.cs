using System;

namespace WinTask.Domain;

/// <summary>Stable process identity: PID alone is never a key because Windows reuses PIDs.</summary>
public readonly record struct ProcessKey(uint Pid, long CreationTime100ns)
{
    private static readonly DateTimeOffset s_fileTimeEpoch = new(1601, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public bool IsEmpty => Pid == 0 && CreationTime100ns == 0;

    /// <summary>Creation time decoded from the Windows FILETIME stored in <see cref="CreationTime100ns"/>.</summary>
    public DateTimeOffset? CreationTimeUtc =>
        CreationTime100ns > 0 && CreationTime100ns < DateTimeOffset.MaxValue.Ticks - s_fileTimeEpoch.Ticks
            ? s_fileTimeEpoch.AddTicks(CreationTime100ns)
            : null;

    public override string ToString() => $"{Pid}@{CreationTime100ns}";
}
