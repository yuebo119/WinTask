using System.Collections.Generic;

namespace WinTask.Domain;

public enum ProcessColumnKey
{
    Name,
    Status,
    Cpu,
    Memory,
    Disk,
    Network,
    Gpu,
    Power,
}

public enum ProcessPowerLevel
{
    VeryLow = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    VeryHigh = 4,
}

public readonly record struct ProcessSort(ProcessColumnKey Key, bool Descending)
{
    public static ProcessSort Default => new(ProcessColumnKey.Cpu, Descending: true);
}

/// <summary>Immutable row consumed by the process table. Null numeric values mean N/A, never zero.</summary>
public sealed record ProcessRow(
    ProcessKey Key,
    string Name,
    string Status,
    double? CpuPercent,
    double? MemoryBytes,
    double? DiskBytesPerSecond,
    double? NetworkMbps,
    double? GpuPercent,
    ProcessPowerLevel? Power,
    string? Path = null,
    string? GroupName = null)
{
    public static IReadOnlyList<ProcessColumnKey> DefaultColumns { get; } =
    [
        ProcessColumnKey.Name,
        ProcessColumnKey.Status,
        ProcessColumnKey.Cpu,
        ProcessColumnKey.Memory,
        ProcessColumnKey.Disk,
        ProcessColumnKey.Network,
        ProcessColumnKey.Gpu,
        ProcessColumnKey.Power,
    ];
}
