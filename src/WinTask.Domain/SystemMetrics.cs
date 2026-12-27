using System;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>One logical processor's utilization sample; null utilization means the counter delta was unusable.</summary>
public readonly record struct CpuCoreSample(int Index, double? UtilizationPercent, double? CurrentFrequencyMhz = null);

/// <summary>Aggregated utilization for one NUMA node (average of its logical processors).</summary>
public readonly record struct CpuNumaNodeSample(int NodeIndex, double UtilizationPercent);

/// <summary>System-wide CPU statistics derived from kernel counters.</summary>
public sealed record CpuSystemMetrics
{
    public static CpuSystemMetrics Unavailable { get; } = new();

    public MetricValue<double> TotalPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.NtSnapshot);

    public MetricValue<double> KernelPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.NtSnapshot);

    public MetricValue<double> UserPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.NtSnapshot);

    public IReadOnlyList<CpuCoreSample> Cores { get; init; } = Array.Empty<CpuCoreSample>();

    public IReadOnlyList<CpuNumaNodeSample> NumaNodes { get; init; } = Array.Empty<CpuNumaNodeSample>();

    public MetricValue<double> CurrentFrequencyMhz { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> BaseFrequencyMhz { get; init; } = MetricValue<double>.Unavailable(MetricSource.Registry);

    public int LogicalProcessorCount { get; init; }

    public int PhysicalCoreCount { get; init; }

    public int ProcessCount { get; init; }

    public int ThreadCount { get; init; }

    public int HandleCount { get; init; }

    public long UptimeSeconds { get; init; }
}

/// <summary>System memory statistics (docs/wintask-metrics-spec.md §2.2).</summary>
public sealed record MemorySystemMetrics
{
    public static MemorySystemMetrics Unavailable { get; } = new();

    public MetricValue<long> TotalBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> AvailableBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> UsedBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> CompressedBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    /// <summary>Dirty physical pages waiting for writeback (Modified + ModifiedNoWrite).</summary>
    public MetricValue<long> ModifiedBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    /// <summary>Cached standby physical pages across all priorities.</summary>
    public MetricValue<long> StandbyBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    /// <summary>Zeroed + free physical pages available for immediate allocation.</summary>
    public MetricValue<long> FreeBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> CommitTotalBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> CommitLimitBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> CachedBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> PagedPoolBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> NonPagedPoolBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public MetricValue<long> HardwareReservedBytes { get; init; } = MetricValue<long>.Unavailable(MetricSource.Win32);

    public double? UsedPercent
    {
        get
        {
            if (!TotalBytes.HasValue || !AvailableBytes.HasValue || TotalBytes.Value <= 0)
            {
                return null;
            }

            double percent = (TotalBytes.Value - AvailableBytes.Value) / (double)TotalBytes.Value * 100d;
            return double.IsFinite(percent) ? Math.Clamp(percent, 0d, 100d) : null;
        }
    }
}

/// <summary>Per-device disk metrics (activity, latency, throughput, queue).</summary>
public sealed record DiskDeviceMetrics
{
    public string Name { get; init; } = string.Empty;

    public string? Model { get; init; }

    public string? MountPoint { get; init; }

    public MetricValue<double> ActivityPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> ReadBytesPerSecond { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> WriteBytesPerSecond { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> AverageResponseMs { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> QueueLength { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public long CapacityBytes { get; init; }

    public long FreeBytes { get; init; }

    public string? FileSystem { get; init; }

    public bool IsSystemDisk { get; init; }

    public bool HasPageFile { get; init; }

    public string? MediaType { get; init; }
}

/// <summary>Per-adapter network metrics and identity.</summary>
public sealed record NetworkAdapterMetrics
{
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public string? DnsName { get; init; }

    public MetricValue<double> SendMbps { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> ReceiveMbps { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public long SendBytesPerSecond { get; init; }

    public long ReceiveBytesPerSecond { get; init; }

    public long LinkSpeedBitsPerSecond { get; init; }

    public string? MacAddress { get; init; }

    public int Mtu { get; init; }

    public string? Ipv4 { get; init; }

    public string? Ipv6 { get; init; }

    public string? DriverVersion { get; init; }

    public string? DriverDate { get; init; }

    public string? AdapterType { get; init; }

    public bool IsUp { get; init; }

    /// <summary>True for software/VPN adapters (no hardware interface); the UI labels them instead of hiding them.</summary>
    public bool IsVirtual { get; init; }

    /// <summary>Current Wi-Fi SSID (strictly decoded); null when not Wi-Fi, disconnected or undecodable.</summary>
    public string? Ssid { get; init; }

    /// <summary>Wi-Fi signal quality 0–100%; null when not Wi-Fi/disconnected/unknown (0 is a real value).</summary>
    public int? SignalQualityPercent { get; init; }

    /// <summary>True when the cached static metadata was retained after a failed topology refresh.</summary>
    public bool IsMetadataStale { get; init; }

    /// <summary>True for IEEE 802.11 (Wi-Fi) interfaces; false for Ethernet/VPN/virtual adapters.</summary>
    public bool IsWireless { get; init; }

    /// <summary>True when the current Wi-Fi association/PHY status was read; false for non-Wi-Fi or unavailable status.</summary>
    public bool HasWirelessStatus { get; init; }
}

/// <summary>One GPU engine utilization reading.</summary>
public readonly record struct GpuEngineSample(string EngineType, double UtilizationPercent);

/// <summary>Per-adapter GPU metrics.</summary>
public sealed record GpuAdapterMetrics
{
    public int Index { get; init; }

    public string Name { get; init; } = string.Empty;

    public string? DriverVersion { get; init; }

    public long DedicatedMemoryBytes { get; init; }

    public long SharedMemoryBytes { get; init; }

    public MetricValue<double> UtilizationPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.Pdh);

    public string? BusiestEngine { get; init; }

    public IReadOnlyList<GpuEngineSample> Engines { get; init; } = Array.Empty<GpuEngineSample>();

    /// <summary>True for software rasterizers such as Microsoft Basic Render Driver (WARP).</summary>
    public bool IsSoftware { get; init; }

    public MetricValue<double> DedicatedMemoryUsedBytes { get; init; } = MetricValue<double>.Unavailable(MetricSource.Pdh);

    public MetricValue<double> SharedMemoryUsedBytes { get; init; } = MetricValue<double>.Unavailable(MetricSource.Pdh);

    public MetricValue<double> TemperatureCelsius { get; init; } = MetricValue<double>.Unavailable(MetricSource.D3dkmt);

    public MetricValue<double> CoreClockMhz { get; init; } = MetricValue<double>.Unavailable(MetricSource.D3dkmt);

    public MetricValue<double> MemoryClockMhz { get; init; } = MetricValue<double>.Unavailable(MetricSource.D3dkmt);
}

/// <summary>NPU metrics; unsupported platforms report Unavailable rather than zero.</summary>
public sealed record NpuMetrics
{
    public static NpuMetrics Unavailable { get; } = new();

    public bool IsPresent { get; init; }

    public string? Name { get; init; }

    public string? EngineName { get; init; }

    public MetricValue<double> UtilizationPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.Pdh);

    public MetricValue<double> MemoryUsedBytes { get; init; } = MetricValue<double>.Unavailable(MetricSource.Pdh);
}

/// <summary>Live battery metrics.</summary>
public sealed record BatteryMetrics
{
    public static BatteryMetrics Unavailable { get; } = new();

    public bool IsPresent { get; init; }

    public bool? OnAcPower { get; init; }

    public bool? IsCharging { get; init; }

    public MetricValue<double> ChargePercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> VoltageVolts { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> DischargePowerWatts { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> DesignCapacityMwh { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> FullChargeCapacityMwh { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> CurrentCapacityMwh { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<double> HealthPercent { get; init; } = MetricValue<double>.Unavailable(MetricSource.Win32);

    public MetricValue<int> CycleCount { get; init; } = MetricValue<int>.Unavailable(MetricSource.Win32);

    public MetricValue<int> EstimatedRemainingMinutes { get; init; } = MetricValue<int>.Unavailable(MetricSource.Win32);

    public string? Chemistry { get; init; }

    public string? Manufacturer { get; init; }

    public string? Model { get; init; }

    public string? SerialNumber { get; init; }

    public string? DevicePath { get; init; }
}

/// <summary>All system-wide metrics captured with one snapshot.</summary>
public sealed record SystemMetrics
{
    public static SystemMetrics Unavailable { get; } = new();

    public CpuSystemMetrics Cpu { get; init; } = CpuSystemMetrics.Unavailable;

    public MemorySystemMetrics Memory { get; init; } = MemorySystemMetrics.Unavailable;

    public IReadOnlyList<DiskDeviceMetrics> Disks { get; init; } = Array.Empty<DiskDeviceMetrics>();

    public IReadOnlyList<NetworkAdapterMetrics> NetworkAdapters { get; init; } = Array.Empty<NetworkAdapterMetrics>();

    public IReadOnlyList<GpuAdapterMetrics> Gpus { get; init; } = Array.Empty<GpuAdapterMetrics>();

    public NpuMetrics Npu { get; init; } = NpuMetrics.Unavailable;

    public BatteryMetrics Battery { get; init; } = BatteryMetrics.Unavailable;

    /// <summary>Read-only Bluetooth metrics (appended tail field; default Unavailable keeps old behavior).</summary>
    public BluetoothMetrics Bluetooth { get; init; } = BluetoothMetrics.Unavailable;
}
