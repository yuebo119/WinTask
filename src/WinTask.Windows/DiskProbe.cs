using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed record VolumeRecord(string Root, string FileSystem, long TotalBytes, long FreeBytes, bool IsSystem, bool HasPageFile);

internal sealed record DiskDeviceInfo(
    int DiskNumber,
    string? Model,
    string? Firmware,
    string? SerialNumber,
    string? BusType,
    string? MediaType,
    long? TotalBytes);

/// <summary>Physical disk/volume discovery and NVMe Health Log / SMART queries through standard IOCTLs.</summary>
internal static unsafe class DiskProbe
{
    private const uint IoctlStorageQueryProperty = 0x2D1400;
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x560000;
    private const uint IoctlDiskGetDriveGeometryEx = 0x000700A0;
    private const uint StorageDeviceProperty = 0;
    private const uint StorageDeviceSeekPenaltyProperty = 7;
    private const uint StorageDeviceProtocolSpecificProperty = 49;
    private const uint ProtocolTypeNvme = 3;
    private const uint NvmeDataTypeLogPage = 2;
    private const uint NvmeLogPageHealthInfo = 2;
    private const long InvalidHandleValue = -1;
    private static string[]? s_pageFileRoots;

    public static nint OpenDevice(string path, uint desiredAccess = 0)
    {
        nint handle = NativeMethods.CreateFileW(path, desiredAccess, 3, 0, 3, 0x80, 0);
        return handle == 0 || handle == (nint)InvalidHandleValue ? 0 : handle;
    }

    public static Dictionary<int, List<VolumeRecord>> EnumerateVolumes()
    {
        var result = new Dictionary<int, List<VolumeRecord>>();
        string? systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
        string[] pageFileRoots = GetPageFileRoots();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                {
                    continue;
                }

                string root = drive.RootDirectory.FullName;
                string devicePath = @"\\.\" + root.TrimEnd('\\');
                nint handle = OpenDevice(devicePath);
                if (handle == 0)
                {
                    continue;
                }

                int diskNumber = -1;
                byte[] buffer = new byte[4096];
                fixed (byte* ptr = buffer)
                {
                    if (NativeMethods.DeviceIoControl(handle, IoctlVolumeGetVolumeDiskExtents, null, 0, ptr, (uint)buffer.Length, out uint returned, 0) != 0 && returned >= 8)
                    {
                        var header = (VolumeDiskExtentsHeader*)ptr;
                        if (header->NumberOfDiskExtents > 0 && returned >= sizeof(VolumeDiskExtentsHeader) + sizeof(DiskExtent))
                        {
                            var extents = (DiskExtent*)(ptr + sizeof(VolumeDiskExtentsHeader));
                            diskNumber = (int)extents[0].DiskNumber;
                        }
                    }
                }

                NativeMethods.CloseHandle(handle);
                if (diskNumber < 0)
                {
                    continue;
                }

                bool hasPageFile = false;
                for (int i = 0; i < pageFileRoots.Length; i++)
                {
                    if (pageFileRoots[i].Equals(root, StringComparison.OrdinalIgnoreCase))
                    {
                        hasPageFile = true;
                        break;
                    }
                }

                var record = new VolumeRecord(
                    root,
                    string.IsNullOrEmpty(drive.DriveFormat) ? "—" : drive.DriveFormat,
                    drive.TotalSize,
                    drive.AvailableFreeSpace,
                    string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase),
                    hasPageFile);
                if (!result.TryGetValue(diskNumber, out List<VolumeRecord>? list))
                {
                    list = [];
                    result.Add(diskNumber, list);
                }

                list.Add(record);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip volumes that are not ready or inaccessible.
            }
        }

        return result;
    }

    public static DiskDeviceInfo? QueryDevice(int diskNumber)
    {
        nint handle = OpenDevice(string.Create(CultureInfo.InvariantCulture, $@"\\.\PhysicalDrive{diskNumber}"));
        if (handle == 0)
        {
            return null;
        }

        try
        {
            string? model = null;
            string? firmware = null;
            string? serial = null;
            uint busType = 0;
            bool hasDevice = false;
            byte[] buffer = new byte[1024];
            var query = new StoragePropertyQuery { PropertyId = StorageDeviceProperty, QueryType = 0 };
            int querySize = sizeof(StoragePropertyQuery);
            fixed (byte* outPtr = buffer)
            {
                if (NativeMethods.DeviceIoControl(handle, IoctlStorageQueryProperty, &query, (uint)querySize, outPtr, (uint)buffer.Length, out uint returned, 0) != 0 && returned >= 36)
                {
                    var descriptor = (StorageDeviceDescriptor*)outPtr;
                    hasDevice = true;
                    busType = descriptor->BusType;
                    string? vendor = ReadAnsi(outPtr, (int)returned, descriptor->VendorIdOffset);
                    string? product = ReadAnsi(outPtr, (int)returned, descriptor->ProductIdOffset);
                    string? revision = ReadAnsi(outPtr, (int)returned, descriptor->ProductRevisionOffset);
                    model = string.Join(' ', new[] { vendor, product }.Where(s => !string.IsNullOrWhiteSpace(s))).Trim();
                    if (model.Length == 0)
                    {
                        model = null;
                    }

                    firmware = string.IsNullOrWhiteSpace(revision) ? null : revision;
                    serial = ReadAnsi(outPtr, (int)returned, descriptor->SerialNumberOffset);
                }
            }

            if (!hasDevice)
            {
                return null;
            }

            bool? incursSeekPenalty = null;
            byte[] seekBuffer = new byte[16];
            var seekQuery = new StoragePropertyQuery { PropertyId = StorageDeviceSeekPenaltyProperty, QueryType = 0 };
            fixed (byte* seekOut = seekBuffer)
            {
                if (NativeMethods.DeviceIoControl(handle, IoctlStorageQueryProperty, &seekQuery, (uint)querySize, seekOut, (uint)seekBuffer.Length, out uint returned, 0) != 0 && returned >= 12)
                {
                    incursSeekPenalty = seekOut[8] != 0;
                }
            }

            string busName = BusTypeName(busType);
            string? mediaType = (busType == 17 || incursSeekPenalty == false) ? "SSD" : incursSeekPenalty == true
                ? "HDD"
                : busType == 11 ? "SATA" : null;

            long? totalBytes = null;
            byte* geometry = stackalloc byte[256];
            if (NativeMethods.DeviceIoControl(handle, IoctlDiskGetDriveGeometryEx, null, 0, geometry, 256, out uint lengthReturned, 0) != 0
                && lengthReturned >= 32)
            {
                // DISK_GEOMETRY_EX.DiskSize sits at offset 24 (DISK_GEOMETRY is 24 bytes, pack 4).
                // Task Manager's capacity is this physical device size, including recovery/EFI/MSR
                // partitions that are not mounted as drive letters.
                long diskLength = *(long*)(geometry + 24);
                if (diskLength > 0)
                {
                    totalBytes = diskLength;
                }
            }

            return new DiskDeviceInfo(diskNumber, model, firmware, serial, busName, mediaType, totalBytes);
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    /// <summary>Reads NVMe Health Info Log (log page 0x02). Returns null when the device/IOCTL is unsupported.</summary>
    public static SmartHealthInfo? TryReadNvmeHealth(int diskNumber)
    {
        nint handle = OpenDevice(string.Create(CultureInfo.InvariantCulture, $@"\\.\PhysicalDrive{diskNumber}"));
        if (handle == 0)
        {
            return null;
        }

        try
        {
            var input = new StorageProtocolSpecificQuery();
            input.Query.PropertyId = StorageDeviceProtocolSpecificProperty;
            input.Query.QueryType = 0;
            input.ProtocolData.ProtocolType = ProtocolTypeNvme;
            input.ProtocolData.DataType = NvmeDataTypeLogPage;
            input.ProtocolData.ProtocolDataRequestValue = NvmeLogPageHealthInfo;
            input.ProtocolData.ProtocolDataRequestSubValue = 0;
            input.ProtocolData.ProtocolDataOffset = (uint)sizeof(StorageProtocolDataDescriptor);
            input.ProtocolData.ProtocolDataLength = 512;

            byte[] output = new byte[1024];
            fixed (byte* outPtr = output)
            {
                if (NativeMethods.DeviceIoControl(handle, IoctlStorageQueryProperty, &input, (uint)sizeof(StorageProtocolSpecificQuery), outPtr, (uint)output.Length, out uint returned, 0) == 0 || returned < sizeof(StorageProtocolDataDescriptor))
                {
                    return null;
                }

                var descriptor = (StorageProtocolDataDescriptor*)outPtr;
                uint offset = descriptor->ProtocolSpecificData.ProtocolDataOffset;
                uint length = descriptor->ProtocolSpecificData.ProtocolDataLength;
                if (length < 512 || offset < sizeof(StorageProtocolDataDescriptor) || offset + 512 > returned || offset > output.Length - 512)
                {
                    return null;
                }

                return ParseNvmeHealth(outPtr + offset);
            }
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }

    internal static SmartHealthInfo ParseNvmeHealth(byte* data)
    {
        byte criticalWarning = data[0];
        int kelvin = data[1] | (data[2] << 8);
        double? temperature = kelvin > 200 ? kelvin - 273.15 : null;
        byte availableSpare = data[3];
        byte percentageUsed = data[5];
        ulong dataReadUnits = ReadUInt128Clamped(data + 32);
        ulong dataWrittenUnits = ReadUInt128Clamped(data + 48);
        ulong powerOnHours = ReadUInt128Clamped(data + 128);
        ulong unsafeShutdowns = ReadUInt128Clamped(data + 144);
        ulong mediaErrors = ReadUInt128Clamped(data + 160);

        const ulong BytesPerUnit = 1000UL * 512UL;
        long? dataRead = dataReadUnits > (ulong)(long.MaxValue / BytesPerUnit) ? long.MaxValue : (long)(dataReadUnits * BytesPerUnit);
        long? dataWritten = dataWrittenUnits > (ulong)(long.MaxValue / BytesPerUnit) ? long.MaxValue : (long)(dataWrittenUnits * BytesPerUnit);
        int? hours = powerOnHours > int.MaxValue ? int.MaxValue : (int)powerOnHours;
        int? shutdowns = unsafeShutdowns > int.MaxValue ? int.MaxValue : (int)unsafeShutdowns;
        int? errors = mediaErrors > int.MaxValue ? int.MaxValue : (int)mediaErrors;
        double remainingLife = Math.Clamp(100 - percentageUsed, 0, 100);
        string status = criticalWarning != 0 ? "警告" : "正常";

        return new SmartHealthInfo
        {
            Status = status,
            RemainingLifePercent = remainingLife,
            TemperatureCelsius = temperature,
            AvailableSparePercent = availableSpare,
            DataReadBytes = dataRead,
            DataWrittenBytes = dataWritten,
            PowerOnHours = hours,
            UnsafeShutdowns = shutdowns,
            MediaErrors = errors,
            Attributes =
            [
                new SmartAttribute { Id = 1, Name = "Critical Warning", RawValue = criticalWarning, Status = criticalWarning == 0 ? "正常" : "警告" },
                new SmartAttribute { Id = 3, Name = "Available Spare", RawValue = availableSpare, Threshold = data[4], Status = availableSpare >= data[4] ? "正常" : "偏低" },
                new SmartAttribute { Id = 5, Name = "Percentage Used", RawValue = percentageUsed, Status = percentageUsed < 100 ? "正常" : "超出设计寿命" },
                new SmartAttribute { Id = 9, Name = "Power On Hours", RawValue = (long)powerOnHours, Status = "正常" },
                new SmartAttribute { Id = 12, Name = "Unsafe Shutdowns", RawValue = (long)unsafeShutdowns, Status = "—" },
                new SmartAttribute { Id = 13, Name = "Media Errors", RawValue = (long)mediaErrors, Status = mediaErrors == 0 ? "正常" : "发现介质错误" },
                new SmartAttribute { Id = 194, Name = "Temperature", RawValue = kelvin, Status = temperature is null ? "—" : temperature.Value < 80 ? "正常" : "偏高" },
            ],
        };
    }

    private static ulong ReadUInt128Clamped(byte* data)
    {
        ulong low = *(ulong*)data;
        ulong high = *(ulong*)(data + 8);
        return high != 0 ? ulong.MaxValue : low;
    }

    private static string? ReadAnsi(byte* buffer, int totalLength, uint offset)
    {
        if (offset == 0 || offset >= totalLength)
        {
            return null;
        }

        byte* start = buffer + offset;
        int max = totalLength - (int)offset;
        int length = 0;
        while (length < max && start[length] != 0)
        {
            length++;
        }

        if (length == 0)
        {
            return null;
        }

        string text = Encoding.ASCII.GetString(new ReadOnlySpan<byte>(start, length)).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string[] GetPageFileRoots()
    {
        string[]? cached = Volatile.Read(ref s_pageFileRoots);
        if (cached is not null)
        {
            return cached;
        }

        string systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        string[]? pagingFiles = ReadMemoryManagementMultiString("PagingFiles");
        string[]? existingPageFiles = ReadMemoryManagementMultiString("ExistingPageFiles");
        cached = ResolvePageFileRoots(pagingFiles, existingPageFiles, systemRoot);
        Volatile.Write(ref s_pageFileRoots, cached);
        return cached;
    }

    private static string[]? ReadMemoryManagementMultiString(string valueName)
    {
        try
        {
            object? value = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
                valueName,
                null);
            return value switch
            {
                string[] entries => entries,
                string entry when !string.IsNullOrWhiteSpace(entry) => [entry],
                _ => null,
            };
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Optional information.
            return null;
        }
    }

    /// <summary>
    /// Resolves pagefile locations to drive roots. ExistingPageFiles holds the active paging file
    /// (for example "\??\C:\Windows\pagefile.sys"); PagingFiles may store a relative entry such as
    /// "pagefile.sys 0 0" or "?:\pagefile.sys", which belongs to the system drive.
    /// </summary>
    internal static string[] ResolvePageFileRoots(string[]? pagingFiles, string[]? existingPageFiles, string systemRoot)
    {
        string root = string.IsNullOrWhiteSpace(systemRoot) ? @"C:\" : systemRoot;
        if (!root.EndsWith('\\'))
        {
            root += "\\";
        }

        var roots = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string[]? entries = existingPageFiles ?? pagingFiles;
        if (entries is null)
        {
            return [];
        }

        foreach (string entry in entries)
        {
            string? path = ExtractPageFilePath(entry);
            if (path is null)
            {
                continue;
            }

            string? driveRoot = ResolvePageFileDriveRoot(path, root);
            if (driveRoot is not null && seen.Add(driveRoot))
            {
                roots.Add(driveRoot);
            }
        }

        return roots.ToArray();
    }

    private static string? ExtractPageFilePath(string entry)
    {
        string text = entry.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text[0] == '"')
        {
            int closing = text.IndexOf('"', 1);
            text = closing > 1 ? text[1..closing] : text[1..].Trim();
        }
        else
        {
            int space = text.IndexOfAny([' ', '\t']);
            if (space > 0)
            {
                text = text[..space];
            }
        }

        if (text.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        return text.Length == 0 ? null : text;
    }

    private static string? ResolvePageFileDriveRoot(string path, string systemRoot)
    {
        if (path.Length >= 2 && path[1] == ':' && (char.IsLetter(path[0]) || path[0] == '?'))
        {
            return path[0] == '?' ? systemRoot : char.ToUpperInvariant(path[0]) + ":\\";
        }

        // Relative names (pagefile.sys, \pagefile.sys) live on the system drive.
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        return systemRoot;
    }

    internal static string BusTypeName(uint busType) => busType switch
    {
        1 => "SCSI",
        2 => "ATAPI",
        3 => "ATA",
        4 => "IEEE 1394",
        5 => "SSA",
        6 => "Fibre Channel",
        7 => "USB",
        8 => "RAID",
        9 => "iSCSI",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        13 => "MMC",
        14 => "Virtual",
        15 => "File Backed Virtual",
        16 => "Storage Spaces",
        17 => "NVMe",
        18 => "SCM",
        19 => "UFS",
        _ => "未知",
    };
}
