using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Static hardware overview collected on a background thread using standard-permission APIs only:
/// CPUID, registry, SMBIOS, DXGI, standard storage/battery IOCTLs, IP Helper and power APIs.
/// </summary>
public sealed class HardwareInfoSource : IHardwareInfoSource
{
    private HardwareOverview? _cachedOverview;
    private HardwareOverview? _cachedDetailed;

    public ValueTask<Result<HardwareOverview>> ReadAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        HardwareOverview? cached = Volatile.Read(ref _cachedDetailed);
        if (!refresh && cached is not null)
        {
            return ValueTask.FromResult(Result<HardwareOverview>.Success(cached));
        }

        return new ValueTask<Result<HardwareOverview>>(DedicatedAsync.RunResultAsync(WorkDomain.Management, () => Collect(includeDetails: true), "hardware", cancellationToken));
    }

    public ValueTask<Result<HardwareOverview>> ReadOverviewAsync(bool refresh, CancellationToken cancellationToken = default)
    {
        HardwareOverview? cached = Volatile.Read(ref _cachedOverview) ?? Volatile.Read(ref _cachedDetailed);
        if (!refresh && cached is not null)
        {
            return ValueTask.FromResult(Result<HardwareOverview>.Success(cached));
        }

        return new ValueTask<Result<HardwareOverview>>(DedicatedAsync.RunResultAsync(WorkDomain.Management, () => Collect(includeDetails: false), "hardware", cancellationToken));
    }

    private Result<HardwareOverview> Collect(bool includeDetails)
    {
        try
        {
            HardwareOverview overview = Build(includeDetails);
            if (includeDetails)
            {
                Volatile.Write(ref _cachedDetailed, overview);
            }
            else
            {
                Volatile.Write(ref _cachedOverview, overview);
            }

            return Result<HardwareOverview>.Success(overview);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<HardwareOverview>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "hardware");
        }
    }

    private static HardwareOverview Build(bool includeDetails)
    {
        long nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        List<SmbiosStructure> structures = SmbiosParser.ReadStructures() ?? [];

        CpuHardwareInfo cpu = BuildCpu();
        MemoryHardwareInfo memory = BuildMemory(structures);
        IReadOnlyList<GpuHardwareInfo> gpus = BuildGpus(includeDetails);
        IReadOnlyList<DiskHardwareInfo> disks = BuildDisks();
        IReadOnlyList<AdapterHardwareInfo> adapters = NetworkProbe.Enumerate()
            .Select(a => new AdapterHardwareInfo
            {
                Name = a.Name,
                Description = a.Description,
                LinkSpeedBitsPerSecond = a.LinkSpeedBitsPerSecond,
                Ipv4 = a.Ipv4,
                Ipv6 = a.Ipv6,
                MacAddress = a.MacAddress,
                Mtu = a.Mtu,
                DriverVersion = a.DriverVersion,
                DriverDate = a.DriverDate,
                AdapterType = a.AdapterType,
                IsVirtual = a.IsVirtual,
                TotalSentBytes = (long)Math.Min(a.OutOctets, long.MaxValue),
                TotalReceivedBytes = (long)Math.Min(a.InOctets, long.MaxValue),
                IsUp = a.IsUp,
            })
            .ToArray();
        BatteryHardwareInfo battery = BatteryProbe.Read(nowUnixMs).Hardware;
        SystemHardwareInfo system = BuildSystem(structures);

        return new HardwareOverview
        {
            Cpu = cpu,
            Memory = memory,
            Gpus = gpus,
            Disks = disks,
            NetworkAdapters = adapters,
            Battery = battery,
            System = system,
            CollectedAtUnixMs = nowUnixMs,
            Sources = ["CPUID", "Registry", "SMBIOS", "DXGI", "Storage IOCTL", "IP Helper", "Battery IOCTL", "Power API"],
        };
    }

    private static CpuHardwareInfo BuildCpu()
    {
        CpuidInfo cpuid = CpuidProbe.Read();
        CpuTopology topology = CpuTopologyProbe.Get();
        string? registryName = ReadRegistryString(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString");
        double? baseMhz = ReadRegistryBaseMhz();
        (double? c1, double? c2, double? c3) = ReadCStates();
        bool virtualizationEnabled = NativeMethods.IsProcessorFeaturePresent(21) != 0;

        return new CpuHardwareInfo
        {
            Name = string.IsNullOrWhiteSpace(registryName) ? cpuid.Brand : registryName.Trim(),
            Manufacturer = cpuid.Manufacturer,
            Family = cpuid.Family,
            Model = cpuid.Model,
            Stepping = cpuid.Stepping,
            Architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            PhysicalCores = topology.PhysicalCores,
            LogicalProcessors = topology.LogicalProcessors,
            PerformanceCores = topology.PerformanceCores,
            EfficiencyCores = topology.EfficiencyCores,
            BaseFrequencyMhz = baseMhz,
            L1CacheBytes = topology.L1CacheBytes,
            L2CacheBytes = topology.L2CacheBytes,
            L3CacheBytes = topology.L3CacheBytes,
            VirtualizationEnabled = virtualizationEnabled,
            NumaNodes = topology.NumaNodes,
            InstructionSets = cpuid.InstructionSets,
            C1IdlePercent = c1,
            C2IdlePercent = c2,
            C3IdlePercent = c3,
        };
    }

    private static MemoryHardwareInfo BuildMemory(List<SmbiosStructure> structures)
    {
        long? totalBytes = null;
        var status = new MemoryStatusEx { Length = (uint)sizeof(MemoryStatusEx) };
        if (NativeMethods.GlobalMemoryStatusEx(ref status) != 0)
        {
            totalBytes = (long)status.TotalPhys;
        }

        long? hardwareReserved = null;
        if (totalBytes is not null && NativeMethods.GetPhysicallyInstalledSystemMemory(out ulong installedKb) != 0 && installedKb > 0)
        {
            long installed = (long)installedKb * 1024;
            if (installed > totalBytes.Value)
            {
                hardwareReserved = installed - totalBytes.Value;
            }
        }

        int? totalSlots = null;
        var modules = new List<MemoryModuleInfo>();
        foreach (SmbiosStructure structure in structures)
        {
            if (structure.Type == 16)
            {
                int count = structure.Word(13);
                if (count > 0)
                {
                    totalSlots = count;
                }
            }
            else if (structure.Type == 17 && structure.Data.Length >= 0x15)
            {
                MemoryModuleInfo module = ParseMemoryModule(structure);
                if (module.CapacityBytes is > 0)
                {
                    modules.Add(module);
                }
            }
        }

        int? usedSlots = modules.Count > 0 ? modules.Count : null;
        MemoryModuleInfo? primary = modules.FirstOrDefault();
        return new MemoryHardwareInfo
        {
            TotalBytes = totalBytes,
            TotalSlots = totalSlots ?? (usedSlots),
            UsedSlots = usedSlots,
            SpeedMhz = primary?.ConfiguredSpeedMhz,
            FormFactor = primary?.FormFactor,
            HardwareReservedBytes = hardwareReserved,
            Modules = modules,
        };
    }

    private static MemoryModuleInfo ParseMemoryModule(SmbiosStructure s)
    {
        ushort sizeRaw = s.Word(12);
        long? capacityBytes = null;
        if (sizeRaw == 0)
        {
            capacityBytes = null;
        }
        else if (sizeRaw == 0xFFFF)
        {
            capacityBytes = null;
        }
        else if (sizeRaw == 0x7FFF && s.Data.Length >= 32)
        {
            uint extendedMb = s.Dword(28) & 0x7FFFFFFFu;
            capacityBytes = extendedMb > 0 ? extendedMb * 1024L * 1024L : null;
        }
        else if ((sizeRaw & 0x8000) != 0)
        {
            capacityBytes = (long)(sizeRaw & 0x7FFF) * 1024L;
        }
        else
        {
            capacityBytes = (long)sizeRaw * 1024L * 1024L;
        }

        int speedMhz = s.Word(21);
        int configuredSpeed = s.Data.Length >= 34 ? s.Word(32) : 0;
        int dataWidth = s.Word(10);
        int totalWidth = s.Word(8);
        byte formFactor = s.Byte(14);
        byte memoryType = s.Byte(18);
        byte attributes = s.Byte(27);
        int? rank = attributes != 0 || s.Data.Length > 27 ? (attributes & 0x0F) + 1 : null;
        int? voltageMv = s.Data.Length >= 40 ? s.Word(38) : null;
        if (voltageMv is null or 0)
        {
            int minV = s.Data.Length >= 36 ? s.Word(34) : 0;
            int maxV = s.Data.Length >= 38 ? s.Word(36) : 0;
            voltageMv = minV > 0 && maxV > 0 ? (minV + maxV) / 2 : null;
        }

        string? serial = s.String(s.Byte(24));
        return new MemoryModuleInfo
        {
            Slot = s.String(s.Byte(16)) ?? s.String(s.Byte(17)),
            CapacityBytes = capacityBytes,
            ConfiguredSpeedMhz = configuredSpeed > 0 ? configuredSpeed : speedMhz > 0 ? speedMhz : null,
            MaxSpeedMhz = speedMhz > 0 ? speedMhz : null,
            Rank = rank,
            DataWidthBits = dataWidth > 0 ? dataWidth : null,
            TotalWidthBits = totalWidth > 0 ? totalWidth : null,
            VoltageMillivolts = voltageMv,
            Manufacturer = s.String(s.Byte(23)),
            PartNumber = s.String(s.Byte(26)),
            SerialNumber = string.IsNullOrWhiteSpace(serial) ? null : serial.Trim(),
            FormFactor = FormFactorName(formFactor),
            MemoryType = MemoryTypeName(memoryType),
        };
    }

    private static string? FormFactorName(byte value) => value switch
    {
        0x01 => "其他",
        0x02 => "未知",
        0x09 => "DIMM",
        0x0D => "SODIMM",
        0x0F => "FB-DIMM",
        0x10 => "Die",
        _ => null,
    };

    private static string? MemoryTypeName(byte value) => value switch
    {
        0x14 => "DDR2",
        0x18 => "DDR3",
        0x1A => "DDR4",
        0x1B => "LPDDR",
        0x1C => "LPDDR2",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x1F => "LPDDR4X",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        0x24 => "HBM3",
        _ => null,
    };

    private sealed record GpuClassRegistryInfo(
        string? DriverVersion,
        string? DriverDate,
        long? ReportedMemoryBytes);

    private sealed record GpuPciDeviceInfo(
        string HardwareIdPrefix,
        string DriverKey,
        string? Location,
        int? PciBus,
        int? PciDevice,
        int? PciFunction,
        string PnpDeviceId);

    private static IReadOnlyList<GpuHardwareInfo> BuildGpus(bool includeDetails)
    {
        // The Direct3D runtime/feature-level probe initializes D3D12/DXCore and vendor modules only
        // needed by the hardware detail sheet; keep the performance overview on plain DXGI.
        IReadOnlyList<GpuAdapterDescriptor> adapters = includeDetails
            ? DxgiAdapters.EnumerateForHardware()
            : DxgiAdapters.Enumerate();
        Dictionary<string, GpuClassRegistryInfo> classes = ReadGpuClassRegistryInfo();
        List<GpuPciDeviceInfo> devices = ReadPciDeviceInfo();
        var result = new List<GpuHardwareInfo>(adapters.Count);
        foreach (GpuAdapterDescriptor adapter in adapters)
        {
            GpuPciDeviceInfo? device = FindPciDevice(devices, adapter);
            GpuClassRegistryInfo? info = null;
            if (device is not null)
            {
                classes.TryGetValue(device.DriverKey, out info);
            }

            if (info is null)
            {
                classes.TryGetValue("name:" + adapter.Name, out info);
            }

            long? reserved = ComputeHardwareReservedBytes(info?.ReportedMemoryBytes, adapter.DedicatedMemoryBytes);

            result.Add(new GpuHardwareInfo
            {
                Index = adapter.Index,
                Name = adapter.Name,
                VendorId = (int)adapter.VendorId,
                DeviceId = (int)adapter.DeviceId,
                IsSoftware = adapter.IsSoftware,
                DedicatedMemoryBytes = adapter.DedicatedMemoryBytes,
                SharedMemoryBytes = adapter.SharedMemoryBytes,
                LuidLow = (int)adapter.LuidLowPart,
                LuidHigh = adapter.LuidHighPart,
                DriverVersion = info?.DriverVersion,
                DriverDate = info?.DriverDate,
                DirectXVersion = adapter.DirectXVersion,
                PhysicalLocation = device?.Location,
                PciBus = device?.PciBus,
                PciDevice = device?.PciDevice,
                PciFunction = device?.PciFunction,
                HardwareReservedBytes = reserved,
                PnpDeviceId = device?.PnpDeviceId,
            });
        }

        return result;
    }

    private const long VramNominalAlignmentBytes = 128L * 1024 * 1024;

    /// <summary>
    /// Task Manager reports hardware-reserved GPU memory against the nominal VRAM capacity known
    /// to VidMm (8 GiB for an 8 GB card), which is not exposed by public APIs. Standard VRAM
    /// configurations use 128 MiB granularity, so aligning the driver-reported total up to the
    /// next 128 MiB boundary recovers that nominal size: NVIDIA 8151 MiB becomes 8192 MiB and
    /// yields Task Manager's 293 MiB, while AMD 512 MiB stays 512 MiB (26.2 MiB reserved).
    /// </summary>
    internal static long? ComputeHardwareReservedBytes(long? reportedBytes, long dedicatedVideoMemoryBytes)
    {
        if (reportedBytes is not { } reported || reported <= 0 || dedicatedVideoMemoryBytes < 0 || reported < dedicatedVideoMemoryBytes)
        {
            return null;
        }

        long nominal = reported;
        long remainder = reported % VramNominalAlignmentBytes;
        if (remainder != 0)
        {
            long add = VramNominalAlignmentBytes - remainder;
            if (reported > long.MaxValue - add)
            {
                return null;
            }

            nominal = reported + add;
        }

        return nominal - dedicatedVideoMemoryBytes;
    }

    private static Dictionary<string, GpuClassRegistryInfo> ReadGpuClassRegistryInfo()
    {
        var result = new Dictionary<string, GpuClassRegistryInfo>(StringComparer.OrdinalIgnoreCase);
        const string classPath = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        const string classGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
        try
        {
            using RegistryKey? classKey = Registry.LocalMachine.OpenSubKey(classPath);
            if (classKey is null)
            {
                return result;
            }

            foreach (string subName in classKey.GetSubKeyNames())
            {
                if (subName.Length != 4 || !subName.All(char.IsDigit))
                {
                    continue;
                }

                using RegistryKey? sub = classKey.OpenSubKey(subName);
                if (sub?.GetValue("DriverDesc") is not string desc || string.IsNullOrWhiteSpace(desc))
                {
                    continue;
                }

                string? version = sub.GetValue("DriverVersion") as string;
                string? rawDate = sub.GetValue("DriverDate") as string;
                var info = new GpuClassRegistryInfo(
                    version,
                    NormalizeDriverDate(rawDate),
                    ReadQword(sub, "HardwareInformation.qwMemorySize"));
                result[classGuid + "\\" + subName] = info;
                // Fallback for adapters without a matching PCI enum entry (e.g. software renderers).
                result.TryAdd("name:" + desc.Trim(), info);
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Driver metadata is optional.
        }

        return result;
    }

    private static List<GpuPciDeviceInfo> ReadPciDeviceInfo()
    {
        var result = new List<GpuPciDeviceInfo>();
        const string classGuid = "{4d36e968-e325-11ce-bfc1-08002be10318}";
        try
        {
            using RegistryKey? pciKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI");
            if (pciKey is null)
            {
                return result;
            }

            foreach (string venName in pciKey.GetSubKeyNames())
            {
                if (!venName.StartsWith("VEN_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using RegistryKey? venKey = pciKey.OpenSubKey(venName);
                if (venKey is null)
                {
                    continue;
                }

                foreach (string instanceName in venKey.GetSubKeyNames())
                {
                    using RegistryKey? instance = venKey.OpenSubKey(instanceName);
                    if (instance?.GetValue("Driver") is not string driverKey || !driverKey.StartsWith(classGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string? rawLocation = instance.GetValue("LocationInformation") as string;
                    (int? bus, int? device, int? function) = ParsePciLocation(rawLocation);
                    string? location = bus is { } b && device is { } d && function is { } f
                        ? string.Create(CultureInfo.InvariantCulture, $"PCI bus {b}, device {d}, function {f}")
                        : null;
                    result.Add(new GpuPciDeviceInfo(
                        venName,
                        driverKey,
                        location,
                        bus,
                        device,
                        function,
                        "PCI\\" + venName + "\\" + instanceName));
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Location metadata is optional.
        }

        return result;
    }

    private static GpuPciDeviceInfo? FindPciDevice(List<GpuPciDeviceInfo> devices, GpuAdapterDescriptor adapter)
    {
        string vendorDevice = string.Create(CultureInfo.InvariantCulture, $"VEN_{adapter.VendorId:X4}&DEV_{adapter.DeviceId:X4}");
        string exact = string.Create(CultureInfo.InvariantCulture, $"{vendorDevice}&SUBSYS_{adapter.SubSysId:X8}&REV_{adapter.Revision & 0xFF:X2}");
        GpuPciDeviceInfo? fallback = null;
        for (int i = 0; i < devices.Count; i++)
        {
            GpuPciDeviceInfo device = devices[i];
            if (string.Equals(device.HardwareIdPrefix, exact, StringComparison.OrdinalIgnoreCase))
            {
                return device;
            }

            if (fallback is null && device.HardwareIdPrefix.StartsWith(vendorDevice + "&", StringComparison.OrdinalIgnoreCase))
            {
                fallback = device;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Parses "PCI bus %1, device %2, function %3;(5,0,0)" into bus/device/function numbers.
    /// </summary>
    internal static (int? Bus, int? Device, int? Function) ParsePciLocation(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return (null, null, null);
        }

        int open = raw.LastIndexOf('(');
        int close = raw.LastIndexOf(')');
        if (open < 0 || close <= open)
        {
            return (null, null, null);
        }

        string[] parts = raw.Substring(open + 1, close - open - 1).Split(',');
        if (parts.Length < 3
            || !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bus)
            || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int device)
            || !int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int function))
        {
            return (null, null, null);
        }

        return (bus, device, function);
    }

    private static long? ReadQword(RegistryKey key, string valueName)
    {
        object? value = key.GetValue(valueName);
        if (value is long l)
        {
            return l > 0 ? l : null;
        }

        if (value is int i)
        {
            return i > 0 ? i : null;
        }

        if (value is byte[] { Length: 8 } bytes)
        {
            long parsed = BitConverter.ToInt64(bytes, 0);
            return parsed > 0 ? parsed : null;
        }

        return null;
    }

    private static string? NormalizeDriverDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsed)
            ? parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : raw;
    }

    private static IReadOnlyList<DiskHardwareInfo> BuildDisks()
    {
        Dictionary<int, List<VolumeRecord>> volumesByDisk = DiskProbe.EnumerateVolumes();
        var diskNumbers = new SortedSet<int>(volumesByDisk.Keys);
        for (int number = 0; number < 32; number++)
        {
            if (DiskProbe.QueryDevice(number) is not null)
            {
                diskNumbers.Add(number);
            }
        }

        var result = new List<DiskHardwareInfo>();
        foreach (int number in diskNumbers)
        {
            DiskDeviceInfo? device = DiskProbe.QueryDevice(number);
            if (device is null)
            {
                continue;
            }

            volumesByDisk.TryGetValue(number, out List<VolumeRecord>? volumes);
            volumes ??= [];
            SmartHealthInfo? smart = null;
            bool isNvme = device.BusType == "NVMe";
            if (isNvme)
            {
                smart = DiskProbe.TryReadNvmeHealth(number) ?? new SmartHealthInfo
                {
                    UnavailableReason = "NVMe Health Log 查询失败或设备未返回 512 字节健康日志",
                };
            }
            else
            {
                smart = new SmartHealthInfo
                {
                    UnavailableReason = "仅 NVMe Health Log 通过标准 IOCTL 可读；ATA SMART 需设备专用工具",
                };
            }

            result.Add(new DiskHardwareInfo
            {
                Index = number,
                Model = device.Model,
                Firmware = device.Firmware,
                SerialNumber = device.SerialNumber,
                BusType = device.BusType,
                CapacityBytes = device.TotalBytes ?? (volumes.Count > 0 ? volumes.Sum(v => v.TotalBytes) : null),
                Volumes = volumes.Select(v => v.Root).ToArray(),
                IsSystemDisk = volumes.Any(v => v.IsSystem),
                HasPageFile = volumes.Any(v => v.HasPageFile),
                HealthStatus = smart.Status ?? "不可用",
                Smart = smart,
            });
        }

        return result;
    }

    private static unsafe SystemHardwareInfo BuildSystem(List<SmbiosStructure> structures)
    {
        var version = default(OsVersionInfoW);
        version.Size = (uint)sizeof(OsVersionInfoW);
        NativeMethods.RtlGetVersion(ref version);
        int build = (int)version.BuildNumber;
        string versionName = build >= 22000 ? "Windows 11" : "Windows 10";
        string? displayVersion = ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "DisplayVersion")
            ?? ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ReleaseId");
        string? edition = ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID")
            ?? ReadRegistryString(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "ProductName");

        bool? uefi = null;
        int firmwareType = 0;
        if (NativeMethods.GetFirmwareType(&firmwareType) != 0)
        {
            uefi = firmwareType == 2;
        }

        bool? secureBoot = null;
        byte secureBootValue = 0;
        uint attributes = 0;
        if (NativeMethods.GetFirmwareEnvironmentVariableExW("SecureBoot", "{8be4df61-93ca-11d2-aa0d-00e098032b8c}", &secureBootValue, 1, &attributes) != 0)
        {
            secureBoot = secureBootValue != 0;
        }

        SmbiosStructure? bios = structures.FirstOrDefault(s => s.Type == 0 && s.Data.Length >= 9);
        SmbiosStructure? board = structures.FirstOrDefault(s => s.Type == 2 && s.Data.Length >= 6);
        string? biosDate = bios?.String(bios.Byte(8));
        if (biosDate is not null && DateTime.TryParse(biosDate, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime parsedDate))
        {
            biosDate = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return new SystemHardwareInfo
        {
            WindowsVersion = string.IsNullOrEmpty(displayVersion) ? versionName : $"{versionName} {displayVersion}",
            BuildNumber = build,
            Edition = edition,
            UefiFirmware = uefi,
            SecureBootEnabled = secureBoot,
            BiosVendor = bios?.String(bios.Byte(4)),
            BiosVersion = bios?.String(bios.Byte(5)),
            BiosDate = biosDate,
            BoardManufacturer = board?.String(board.Byte(4)),
            BoardProduct = board?.String(board.Byte(5)),
            LastBootTime = DateTimeOffset.Now - TimeSpan.FromMilliseconds(NativeMethods.GetTickCount64()),
        };
    }

    private static double? ReadRegistryBaseMhz()
    {
        try
        {
            object? value = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
            if (value is int mhz && mhz > 0)
            {
                return mhz;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Optional.
        }

        return null;
    }

    private static unsafe (double? C1, double? C2, double? C3) ReadCStates()
    {
        nint query = 0;
        if (NativeMethods.PdhOpenQueryW(null, 0, out query) != 0 || query == 0)
        {
            return (null, null, null);
        }

        try
        {
            nint c1 = AddCounter(query, @"\Processor Information(_Total)\% C1 Time");
            nint c2 = AddCounter(query, @"\Processor Information(_Total)\% C2 Time");
            nint c3 = AddCounter(query, @"\Processor Information(_Total)\% C3 Time");
            if (c1 == 0 && c2 == 0 && c3 == 0)
            {
                return (null, null, null);
            }

            NativeMethods.PdhCollectQueryData(query);
            Thread.Sleep(120);
            NativeMethods.PdhCollectQueryData(query);
            return (ReadSingle(c1), ReadSingle(c2), ReadSingle(c3));
        }
        finally
        {
            NativeMethods.PdhCloseQuery(query);
        }
    }

    private static nint AddCounter(nint query, string path) =>
        NativeMethods.PdhAddEnglishCounterW(query, path, 0, out nint counter) == 0 ? counter : 0;

    private static double? ReadSingle(nint counter)
    {
        if (counter == 0)
        {
            return null;
        }

        if (NativeMethods.PdhGetFormattedCounterValue(counter, PdhUtil.FormatDouble, out _, out PdhFmtCounterValue value) != 0 || value.CStatus != 0)
        {
            return null;
        }

        return double.IsFinite(value.DoubleValue) ? Math.Clamp(value.DoubleValue, 0d, 100d) : null;
    }

    private static string? ReadRegistryString(string keyPath, string valueName)
    {
        try
        {
            return Registry.GetValue(keyPath, valueName, null) as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }
}
