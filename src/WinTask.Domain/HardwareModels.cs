using System;
using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>Static CPU details from CPUID, registry, GetLogicalProcessorInformationEx and power info.</summary>
public sealed record CpuHardwareInfo
{
    public string? Name { get; init; }

    public string? Manufacturer { get; init; }

    public int? Family { get; init; }

    public int? Model { get; init; }

    public int? Stepping { get; init; }

    public string? Architecture { get; init; }

    public int PhysicalCores { get; init; }

    public int LogicalProcessors { get; init; }

    public int? PerformanceCores { get; init; }

    public int? EfficiencyCores { get; init; }

    public double? BaseFrequencyMhz { get; init; }

    public double? CurrentFrequencyMhz { get; init; }

    public long? L1CacheBytes { get; init; }

    public long? L2CacheBytes { get; init; }

    public long? L3CacheBytes { get; init; }

    public bool? VirtualizationEnabled { get; init; }

    public int? NumaNodes { get; init; }

    public IReadOnlyList<string> InstructionSets { get; init; } = Array.Empty<string>();

    public double? C1IdlePercent { get; init; }

    public double? C2IdlePercent { get; init; }

    public double? C3IdlePercent { get; init; }
}

public sealed record MemoryModuleInfo
{
    public string? Slot { get; init; }

    public long? CapacityBytes { get; init; }

    public int? ConfiguredSpeedMhz { get; init; }

    public int? MaxSpeedMhz { get; init; }

    public int? Rank { get; init; }

    public int? DataWidthBits { get; init; }

    public int? TotalWidthBits { get; init; }

    public int? VoltageMillivolts { get; init; }

    public string? Manufacturer { get; init; }

    public string? PartNumber { get; init; }

    public string? SerialNumberMasked { get; init; }

    public string? FormFactor { get; init; }

    public string? MemoryType { get; init; }
}

public sealed record MemoryHardwareInfo
{
    public long? TotalBytes { get; init; }

    public int? TotalSlots { get; init; }

    public int? UsedSlots { get; init; }

    public int? SpeedMhz { get; init; }

    public string? FormFactor { get; init; }

    public long? HardwareReservedBytes { get; init; }

    public IReadOnlyList<MemoryModuleInfo> Modules { get; init; } = Array.Empty<MemoryModuleInfo>();
}

public sealed record GpuHardwareInfo
{
    public int Index { get; init; }

    public string? Name { get; init; }

    public int VendorId { get; init; }

    public int DeviceId { get; init; }

    public bool IsSoftware { get; init; }

    public long DedicatedMemoryBytes { get; init; }

    public long SharedMemoryBytes { get; init; }

    public int? LuidLow { get; init; }

    public int? LuidHigh { get; init; }

    public string? DriverVersion { get; init; }

    public string? DriverDate { get; init; }

    public string? DirectXVersion { get; init; }

    public string? PhysicalLocation { get; init; }

    public int? PciBus { get; init; }

    public int? PciDevice { get; init; }

    public int? PciFunction { get; init; }

    public long? HardwareReservedBytes { get; init; }

    public string? PnpDeviceId { get; init; }

    public double? TemperatureCelsius { get; init; }

    public double? CoreClockMhz { get; init; }

    public double? MemoryClockMhz { get; init; }
}

public sealed record SmartAttribute
{
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public long RawValue { get; init; }

    public int? Threshold { get; init; }

    public string? Status { get; init; }
}

public sealed record SmartHealthInfo
{
    public string? Status { get; init; }

    public double? RemainingLifePercent { get; init; }

    public double? TemperatureCelsius { get; init; }

    public double? AvailableSparePercent { get; init; }

    public long? DataReadBytes { get; init; }

    public long? DataWrittenBytes { get; init; }

    public int? PowerOnHours { get; init; }

    public int? UnsafeShutdowns { get; init; }

    public int? MediaErrors { get; init; }

    public string? UnavailableReason { get; init; }

    public IReadOnlyList<SmartAttribute> Attributes { get; init; } = Array.Empty<SmartAttribute>();
}

public sealed record DiskHardwareInfo
{
    public int Index { get; init; }

    public string? Model { get; init; }

    public string? Firmware { get; init; }

    public string? SerialNumber { get; init; }

    public string? BusType { get; init; }

    public long? CapacityBytes { get; init; }

    public IReadOnlyList<string> Volumes { get; init; } = Array.Empty<string>();

    public bool IsSystemDisk { get; init; }

    public bool HasPageFile { get; init; }

    public string? HealthStatus { get; init; }

    public SmartHealthInfo? Smart { get; init; }
}

public sealed record AdapterHardwareInfo
{
    public string Name { get; init; } = string.Empty;

    public string? Description { get; init; }

    public long LinkSpeedBitsPerSecond { get; init; }

    public string? Ipv4 { get; init; }

    public string? Ipv6 { get; init; }

    public string? MacAddress { get; init; }

    public int Mtu { get; init; }

    public string? DriverVersion { get; init; }

    public string? DriverDate { get; init; }

    public string? AdapterType { get; init; }

    public bool IsVirtual { get; init; }

    public long TotalSentBytes { get; init; }

    public long TotalReceivedBytes { get; init; }

    public bool IsUp { get; init; }
}

public sealed record BatteryHardwareInfo
{
    public bool IsPresent { get; init; }

    public string? Manufacturer { get; init; }

    public string? Model { get; init; }

    public string? SerialNumber { get; init; }

    public string? Chemistry { get; init; }

    public string? DevicePath { get; init; }

    public long? DesignCapacityMwh { get; init; }

    public long? FullChargeCapacityMwh { get; init; }

    public long? CurrentCapacityMwh { get; init; }

    public double? HealthPercent { get; init; }

    public int? CycleCount { get; init; }

    public double? VoltageVolts { get; init; }

    public double? DischargePowerWatts { get; init; }

    public int? EstimatedRemainingMinutes { get; init; }

    public bool? OnAcPower { get; init; }

    public bool? IsCharging { get; init; }

    public double? ChargePercent { get; init; }

    public string? UnavailableReason { get; init; }
}

public sealed record SystemHardwareInfo
{
    public string? WindowsVersion { get; init; }

    public int BuildNumber { get; init; }

    public string? Edition { get; init; }

    public bool? UefiFirmware { get; init; }

    public bool? SecureBootEnabled { get; init; }

    public string? BiosVendor { get; init; }

    public string? BiosVersion { get; init; }

    public string? BiosDate { get; init; }

    public string? BoardManufacturer { get; init; }

    public string? BoardProduct { get; init; }

    public DateTimeOffset? LastBootTime { get; init; }
}

/// <summary>Aggregated hardware overview collected on a background thread.</summary>
public sealed record HardwareOverview
{
    public static HardwareOverview Empty { get; } = new();

    public CpuHardwareInfo Cpu { get; init; } = new();

    public MemoryHardwareInfo Memory { get; init; } = new();

    public IReadOnlyList<GpuHardwareInfo> Gpus { get; init; } = Array.Empty<GpuHardwareInfo>();

    public IReadOnlyList<DiskHardwareInfo> Disks { get; init; } = Array.Empty<DiskHardwareInfo>();

    public IReadOnlyList<AdapterHardwareInfo> NetworkAdapters { get; init; } = Array.Empty<AdapterHardwareInfo>();

    public BatteryHardwareInfo Battery { get; init; } = new();

    public SystemHardwareInfo System { get; init; } = new();

    public long CollectedAtUnixMs { get; init; }

    public IReadOnlyList<string> Sources { get; init; } = Array.Empty<string>();
}
