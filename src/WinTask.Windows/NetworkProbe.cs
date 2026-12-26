using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed record AdapterSnapshot(
    string Name,
    string? Description,
    string? DnsName,
    string? MacAddress,
    int Mtu,
    string? Ipv4,
    string? Ipv6,
    long LinkSpeedBitsPerSecond,
    bool IsUp,
    string? AdapterType,
    string? DriverVersion,
    string? DriverDate,
    ulong InOctets,
    ulong OutOctets,
    ulong InterfaceLuid,
    uint InterfaceIndex,
    bool IsVirtual);

/// <summary>Adapter discovery through GetIfTable2 + GetAdaptersAddresses plus registry driver info.</summary>
internal static unsafe class NetworkProbe
{
    private const uint AfUnspec = 0;
    private const uint GaaFlagSkipAnycast = 0x0002;
    private const uint GaaFlagSkipMulticast = 0x0004;
    private const uint GaaFlagSkipDnsServer = 0x0008;
    private const int ErrorBufferOverflow = 111;
    private const uint ErrorSuccess = 0;
    private const byte FlagHardwareInterface = 0x01;
    private const byte FlagFilterInterface = 0x02;
    private const byte FlagNotMediaConnected = 0x10;
    private static readonly Lock s_cacheGate = new();
    private static readonly Dictionary<string, (string? Version, string? Date)> s_driverCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Enumerates operational adapters. By default, WAN Miniport/Teredo/IP-HTTPS pseudo adapters and
    /// media-disconnected hardware are excluded, matching Task Manager's Performance list. Virtual
    /// adapters (VPN/vEthernet) remain when they carry a usable unicast address and are labelled by IsVirtual.
    /// </summary>
    public static List<AdapterSnapshot> Enumerate(bool includeHidden = false)
    {
        var result = new List<AdapterSnapshot>();
        uint status = NativeMethods.GetIfTable2(out nint table);
        if (status != ErrorSuccess || table == 0)
        {
            return result;
        }

        Dictionary<uint, AddressInfo> addresses = ReadAdapterAddresses();
        try
        {
            var header = (MibIfTable2Header*)table;
            uint count = header->NumEntries;
            byte* rows = (byte*)table + 8;
            int rowSize = sizeof(MibIfRow2);
            for (uint i = 0; i < count && i < 4096; i++)
            {
                var row = (MibIfRow2*)(rows + i * (uint)rowSize);
                string alias = ReadFixedString(row->Alias, 257);
                if (string.IsNullOrWhiteSpace(alias))
                {
                    continue;
                }

                uint type = row->Type;
                byte flags = row->InterfaceAndOperStatusFlags;
                bool isHardware = (flags & FlagHardwareInterface) != 0;
                bool isFilter = (flags & FlagFilterInterface) != 0;
                if (type is 24 or 131 || isFilter)
                {
                    continue;
                }

                if (row->OperStatus != 1)
                {
                    continue;
                }

                addresses.TryGetValue(row->InterfaceIndex, out AddressInfo? address);
                if (!includeHidden)
                {
                    if (isHardware && (flags & FlagNotMediaConnected) != 0)
                    {
                        continue;
                    }

                    if (!isHardware && !HasUsableAddress(address))
                    {
                        continue;
                    }
                }

                string description = ReadFixedString(row->Description, 257);
                string? mac = row->PhysicalAddressLength > 0 && row->PhysicalAddressLength <= 32
                    ? FormatMac(row->PhysicalAddress, (int)row->PhysicalAddressLength)
                    : address?.Mac;
                (string? driverVersion, string? driverDate) = GetDriverInfo(row->InterfaceGuid);
                long linkSpeed = (long)Math.Max(row->TransmitLinkSpeed, row->ReceiveLinkSpeed);
                string adapterType = type == 71
                    && WlanProbe.TryGetCurrentPhyType(row->InterfaceGuid, out uint phyType)
                    && WlanProbe.PhyTypeLabel(phyType) is { } phyLabel
                        ? phyLabel
                        : AdapterTypeName(type);

                result.Add(new AdapterSnapshot(
                    alias,
                    string.IsNullOrWhiteSpace(description) ? address?.Description : description,
                    address?.DnsSuffix,
                    mac,
                    (int)row->Mtu,
                    address?.Ipv4,
                    address?.Ipv6,
                    linkSpeed,
                    true,
                    adapterType,
                    driverVersion,
                    driverDate,
                    row->InOctets,
                    row->OutOctets,
                    row->InterfaceLuid,
                    row->InterfaceIndex,
                    !isHardware));
            }
        }
        finally
        {
            NativeMethods.FreeMibTable(table);
        }

        result.Sort((a, b) =>
        {
            int hardwareOrder = a.IsVirtual.CompareTo(b.IsVirtual);
            return hardwareOrder != 0
                ? hardwareOrder
                : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    private static bool HasUsableAddress(AddressInfo? address)
    {
        if (address is null)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(address.Ipv4) && !address.Ipv4.StartsWith("169.254.", StringComparison.Ordinal))
        {
            return true;
        }

        return !string.IsNullOrEmpty(address.Ipv6)
            && !address.Ipv6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase)
            && address.Ipv6 is not "::1" and not "::";
    }

    private static Dictionary<uint, AddressInfo> ReadAdapterAddresses()
    {
        var result = new Dictionary<uint, AddressInfo>();
        uint size = 16 * 1024;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            byte[] buffer = new byte[size];
            fixed (byte* ptr = buffer)
            {
                uint status = NativeMethods.GetAdaptersAddresses(AfUnspec, GaaFlagSkipAnycast | GaaFlagSkipMulticast | GaaFlagSkipDnsServer, 0, (nint)ptr, ref size);
                if (status == ErrorBufferOverflow)
                {
                    continue;
                }

                if (status != ErrorSuccess)
                {
                    return result;
                }

                byte* current = ptr;
                Span<byte> addressBytes = stackalloc byte[16];
                int guard = 0;
                while (current != null && guard++ < 512)
                {
                    var header = (IpAdapterAddressesHeader*)current;
                    uint ifIndex = header->IfIndex;
                    string? ipv4 = null;
                    string? ipv6 = null;
                    byte* unicast = (byte*)header->FirstUnicastAddress;
                    int unicastGuard = 0;
                    while (unicast != null && unicastGuard++ < 256)
                    {
                        var node = (IpAdapterUnicastAddressHeader*)unicast;
                        if (node->Sockaddr != 0 && node->SockaddrLength >= 8)
                        {
                            byte* sockaddr = (byte*)node->Sockaddr;
                            ushort family = *(ushort*)sockaddr;
                            if (family == 2 && node->SockaddrLength >= 8 && ipv4 is null)
                            {
                                for (int b = 0; b < 4; b++)
                                {
                                    addressBytes[b] = sockaddr[4 + b];
                                }

                                ipv4 = new IPAddress(addressBytes[..4]).ToString();
                            }
                            else if (family == 23 && node->SockaddrLength >= 24 && ipv6 is null)
                            {
                                for (int b = 0; b < 16; b++)
                                {
                                    addressBytes[b] = sockaddr[8 + b];
                                }

                                ipv6 = new IPAddress(addressBytes[..16]).ToString();
                            }
                        }

                        unicast = (byte*)node->Next;
                    }

                    string? mac = header->PhysicalAddressLength is > 0 and <= 8
                        ? FormatMac(header->PhysicalAddress, (int)header->PhysicalAddressLength)
                        : null;

                    result[ifIndex] = new AddressInfo(
                        PtrToString(header->FriendlyName),
                        PtrToString(header->Description),
                        PtrToString(header->DnsSuffix),
                        mac,
                        ipv4,
                        ipv6);

                    current = (byte*)header->Next;
                }

                break;
            }
        }

        return result;
    }

    private static (string? Version, string? Date) GetDriverInfo(Guid interfaceGuid)
    {
        string key = interfaceGuid.ToString("B");
        lock (s_cacheGate)
        {
            if (s_driverCache.TryGetValue(key, out (string?, string?) cached))
            {
                return cached;
            }
        }

        string? version = null;
        string? date = null;
        try
        {
            using RegistryKey? classKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}");
            if (classKey is not null)
            {
                foreach (string subName in classKey.GetSubKeyNames())
                {
                    if (subName.Length != 4)
                    {
                        continue;
                    }

                    using RegistryKey? sub = classKey.OpenSubKey(subName);
                    if (sub is null)
                    {
                        continue;
                    }

                    if (string.Equals(sub.GetValue("NetCfgInstanceId") as string, key, StringComparison.OrdinalIgnoreCase))
                    {
                        version = sub.GetValue("DriverVersion") as string;
                        date = sub.GetValue("DriverDate") as string;
                        break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Driver metadata is optional.
        }

        lock (s_cacheGate)
        {
            s_driverCache[key] = (version, date);
        }

        return (version, date);
    }

    private static string? PtrToString(nint pointer) =>
        pointer == 0 ? null : Marshal.PtrToStringUni(pointer);

    private static string ReadFixedString(char* buffer, int capacity)
    {
        int length = 0;
        while (length < capacity && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? string.Empty : new string(buffer, 0, length);
    }

    private static string FormatMac(byte* bytes, int length)
    {
        var builder = new StringBuilder(length * 3);
        for (int i = 0; i < length; i++)
        {
            if (i > 0)
            {
                builder.Append('-');
            }

            builder.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString();
    }

    internal static string AdapterTypeName(uint ifType) => ifType switch
    {
        6 => "以太网",
        71 => "Wi-Fi (802.11)",
        131 => "隧道",
        243 or 244 => "移动宽带",
        24 => "回环",
        _ => string.Create(CultureInfo.InvariantCulture, $"类型 {ifType}"),
    };

    private sealed record AddressInfo(string? FriendlyName, string? Description, string? DnsSuffix, string? Mac, string? Ipv4, string? Ipv6);
}
