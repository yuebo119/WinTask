namespace WinTask.Domain;

/// <summary>Stable process identity: PID alone is never a key because Windows reuses PIDs.</summary>
public readonly record struct ProcessKey(uint Pid, long CreationTime100ns)
{
    public bool IsEmpty => Pid == 0 && CreationTime100ns == 0;

    public override string ToString() => $"{Pid}@{CreationTime100ns}";
}
