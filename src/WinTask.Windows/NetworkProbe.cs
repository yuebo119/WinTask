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
    bool IsVirtual,
    string? Ssid = null,
    int? SignalQualityPercent = null,
    bool IsMetadataStale = false,
    bool IsWireless = false,
    bool HasWirelessStatus = false);

internal readonly record struct NetworkInterfaceSignature(ulong InterfaceLuid, uint InterfaceIndex, uint OperStatus);

internal sealed class AdapterMetadata
{
    public AdapterMetadata(
        string? name,
        string? description,
        string? dnsName,
        string? macAddress,
        string? ipv4,
        string? ipv6,
        string? driverVersion,
        string? driverDate)
    {
        Name = name;
        Description = description;
        DnsName = dnsName;
        MacAddress = macAddress;
        Ipv4 = ipv4;
        Ipv6 = ipv6;
        DriverVersion = driverVersion;
        DriverDate = driverDate;
    }

    public string? Name { get; }

    public string? Description { get; }

    public string? DnsName { get; }

    public string? MacAddress { get; }

    public string? Ipv4 { get; }

    public string? Ipv6 { get; }

    public string? DriverVersion { get; }

    public string? DriverDate { get; }
}

/// <summary>
/// Bounded monotonic TTL cache for static network topology/address/driver metadata (RT-02).
/// The per-tick interface table LUID/IfIndex/OperStatus set is compared against the cached
/// signature so interface add/remove/up-down invalidates immediately without polling threads.
/// </summary>
internal sealed class NetworkProbeCache
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _ttl;
    private Dictionary<ulong, AdapterMetadata>? _metadata;
    private NetworkInterfaceSignature[]? _signature;
    private long _refreshedAtTimestamp;

    public NetworkProbeCache(TimeProvider time, TimeSpan? ttl = null)
    {
        _time = time ?? throw new ArgumentNullException(nameof(time));
        TimeSpan value = ttl ?? TimeSpan.FromSeconds(5);
        if (value < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl));
        }

        _ttl = value > TimeSpan.FromSeconds(10) ? TimeSpan.FromSeconds(10) : value;
    }

    public TimeSpan Ttl => _ttl;

    internal TimeProvider Time => _time;

    public int RefreshCount { get; private set; }

    public bool HasMetadata => _metadata is not null;

    public bool NeedsRefresh(long nowTimestamp, ReadOnlySpan<NetworkInterfaceSignature> signature)
    {
        if (_metadata is null || _signature is null || _ttl == TimeSpan.Zero)
        {
            return true;
        }

        if (_time.GetElapsedTime(_refreshedAtTimestamp, nowTimestamp) >= _ttl)
        {
            return true;
        }

        if (signature.Length != _signature.Length)
        {
            return true;
        }

        for (int i = 0; i < signature.Length; i++)
        {
            if (signature[i] != _signature[i] || !_metadata.ContainsKey(signature[i].InterfaceLuid))
            {
                return true;
            }
        }

        return false;
    }

    public void Commit(long nowTimestamp, NetworkInterfaceSignature[] signature, Dictionary<ulong, AdapterMetadata> metadata)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(metadata);
        _signature = signature;
        _metadata = metadata;
        _refreshedAtTimestamp = nowTimestamp;
        RefreshCount++;
    }

    public bool TryGetMetadata(ulong interfaceLuid, out AdapterMetadata metadata)
    {
        if (_metadata is not null && _metadata.TryGetValue(interfaceLuid, out AdapterMetadata? value))
        {
            metadata = value;
            return true;
        }

        metadata = null!;
        return false;
    }
}

internal sealed class NetworkProbeUnavailableException : InvalidOperationException
{
    public NetworkProbeUnavailableException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Adapter discovery through GetIfTable2 + GetAdaptersAddresses plus registry driver info.
/// Per-tick hot path only reads GetIfTable2 counters and WLAN dynamic connection attributes;
/// addresses, DNS suffix and driver metadata are served from a 5 s TTL topology cache that
/// invalidates immediately on interface set / oper-status changes (RT-02).
/// </summary>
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
    private static readonly NetworkProbeCache s_defaultCache = new(TimeProvider.System, TimeSpan.FromSeconds(5));

    /// <summary>Default real-time entry point kept for integration tests and legacy callers.</summary>
    public static List<AdapterSnapshot> Enumerate(bool includeHidden = false) =>
        Enumerate(s_defaultCache, includeHidden, out _);

    /// <summary>
    /// Enumerates operational adapters using the supplied topology cache. Throws
    /// <see cref="NetworkProbeUnavailableException"/> when the interface table cannot be read and
    /// no previous metadata exists, so callers report a source failure instead of an empty list.
    /// </summary>
    internal static List<AdapterSnapshot> Enumerate(NetworkProbeCache cache, bool includeHidden, out bool metadataStale)
    {
        ArgumentNullException.ThrowIfNull(cache);
        metadataStale = false;
        uint status = NativeMethods.GetIfTable2(out nint table);
        if (status != ErrorSuccess || table == 0)
        {
            throw new NetworkProbeUnavailableException("GetIfTable2 failed");
        }

        long nowTimestamp = cache.Time.GetTimestamp();
        try
        {
            var header = (MibIfTable2Header*)table;
            uint count = header->NumEntries;
            byte* rows = (byte*)table + 8;
            int rowSize = sizeof(MibIfRow2);
            var rawRows = new List<RawInterfaceRow>((int)Math.Min(count, 64));
            for (uint i = 0; i < count && i < 4096; i++)
            {
                var row = (MibIfRow2*)(rows + i * (uint)rowSize);
                if (!HasNonWhitespaceFixedString(row->Alias, 257))
                {
                    continue;
                }

                uint type = row->Type;
                byte flags = row->InterfaceAndOperStatusFlags;
                if (type is 24 or 131 || (flags & FlagFilterInterface) != 0)
                {
                    continue;
                }

                long linkSpeed = (long)Math.Max(row->TransmitLinkSpeed, row->ReceiveLinkSpeed);
                rawRows.Add(new RawInterfaceRow(
                    (int)i,
                    row->InterfaceLuid,
                    row->InterfaceIndex,
                    type,
                    flags,
                    row->OperStatus,
                    (int)row->Mtu,
                    row->InterfaceGuid,
                    linkSpeed,
                    row->InOctets,
                    row->OutOctets));
            }

            Span<NetworkInterfaceSignature> stackSignature = stackalloc NetworkInterfaceSignature[64];
            Span<NetworkInterfaceSignature> signature = rawRows.Count <= stackSignature.Length
                ? stackSignature[..rawRows.Count]
                : new NetworkInterfaceSignature[rawRows.Count];
            for (int i = 0; i < rawRows.Count; i++)
            {
                RawInterfaceRow row = rawRows[i];
                signature[i] = new NetworkInterfaceSignature(row.InterfaceLuid, row.InterfaceIndex, row.OperStatus);
            }

            bool refresh = cache.NeedsRefresh(nowTimestamp, signature);
            if (!refresh)
            {
                for (int i = 0; i < rawRows.Count; i++)
                {
                    if (!cache.TryGetMetadata(rawRows[i].InterfaceLuid, out _))
                    {
                        refresh = true;
                        break;
                    }
                }
            }

            if (refresh)
            {
                if (!TryReadAdapterAddresses(out Dictionary<uint, AddressInfo> addresses))
                {
                    if (!cache.HasMetadata)
                    {
                        throw new NetworkProbeUnavailableException("GetAdaptersAddresses failed");
                    }

                    // Keep last valid metadata and mark it stale; retry next tick because the cache
                    // signature/timestamp is not advanced on failure.
                    metadataStale = true;
                }
                else
                {
                    var metadata = new Dictionary<ulong, AdapterMetadata>(rawRows.Count);
                    for (int i = 0; i < rawRows.Count; i++)
                    {
                        RawInterfaceRow row = rawRows[i];
                        var nativeRow = (MibIfRow2*)(rows + (uint)row.RowIndex * (uint)rowSize);
                        string alias = ReadFixedString(nativeRow->Alias, 257);
                        string description = ReadFixedString(nativeRow->Description, 257);
                        string? mac = nativeRow->PhysicalAddressLength > 0 && nativeRow->PhysicalAddressLength <= 32
                            ? FormatMac(nativeRow->PhysicalAddress, (int)nativeRow->PhysicalAddressLength)
                            : null;
                        addresses.TryGetValue(row.InterfaceIndex, out AddressInfo? address);
                        (string? driverVersion, string? driverDate) = GetDriverInfo(row.InterfaceGuid);
                        string? resolvedDescription = string.IsNullOrWhiteSpace(description) ? address?.Description : description;
                        metadata[row.InterfaceLuid] = new AdapterMetadata(
                            alias,
                            resolvedDescription,
                            address?.DnsSuffix,
                            mac ?? address?.Mac,
                            address?.Ipv4,
                            address?.Ipv6,
                            driverVersion,
                            driverDate);
                    }

                    cache.Commit(nowTimestamp, signature.ToArray(), metadata);
                }
            }

            var result = new List<AdapterSnapshot>(rawRows.Count);
            for (int i = 0; i < rawRows.Count; i++)
            {
                RawInterfaceRow row = rawRows[i];
                if (row.OperStatus != 1)
                {
                    continue;
                }

                cache.TryGetMetadata(row.InterfaceLuid, out AdapterMetadata? meta);
                string alias;
                string? description;
                string? mac;
                if (meta is not null)
                {
                    alias = meta.Name ?? string.Empty;
                    description = meta.Description;
                    mac = meta.MacAddress;
                }
                else
                {
                    var nativeRow = (MibIfRow2*)(rows + (uint)row.RowIndex * (uint)rowSize);
                    alias = ReadFixedString(nativeRow->Alias, 257);
                    string rawDescription = ReadFixedString(nativeRow->Description, 257);
                    description = string.IsNullOrWhiteSpace(rawDescription) ? null : rawDescription;
                    mac = nativeRow->PhysicalAddressLength > 0 && nativeRow->PhysicalAddressLength <= 32
                        ? FormatMac(nativeRow->PhysicalAddress, (int)nativeRow->PhysicalAddressLength)
                        : null;
                }
                bool isWireless = row.Type == 71;
                bool hasWirelessStatus = false;
                string? adapterType = AdapterTypeName(row.Type);
                string? ssid = null;
                int? signalPercent = null;
                if (isWireless && WlanProbe.TryGetCurrentConnection(row.InterfaceGuid, out WlanConnectionInfo wlan))
                {
                    hasWirelessStatus = true;
                    if (WlanProbe.PhyTypeLabel(wlan.PhyType) is { } phyLabel)
                    {
                        adapterType = phyLabel;
                    }

                    ssid = wlan.Ssid;
                    signalPercent = wlan.SignalQualityPercent;
                }

                bool isHardware = (row.Flags & FlagHardwareInterface) != 0;
                if (!includeHidden)
                {
                    if (isHardware && (row.Flags & FlagNotMediaConnected) != 0)
                    {
                        continue;
                    }

                    if (!isHardware && !HasUsableAddress(meta?.Ipv4, meta?.Ipv6))
                    {
                        continue;
                    }
                }

                result.Add(new AdapterSnapshot(
                    alias,
                    description,
                    meta?.DnsName,
                    mac,
                    row.Mtu,
                    meta?.Ipv4,
                    meta?.Ipv6,
                    row.LinkSpeed,
                    true,
                    adapterType,
                    meta?.DriverVersion,
                    meta?.DriverDate,
                    row.InOctets,
                    row.OutOctets,
                    row.InterfaceLuid,
                    row.InterfaceIndex,
                    !isHardware,
                    ssid,
                    signalPercent,
                    metadataStale,
                    isWireless,
                    hasWirelessStatus));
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
        finally
        {
            NativeMethods.FreeMibTable(table);
        }
    }

    private static bool HasUsableAddress(string? ipv4, string? ipv6)
    {
        if (!string.IsNullOrEmpty(ipv4) && !ipv4.StartsWith("169.254.", StringComparison.Ordinal))
        {
            return true;
        }

        return !string.IsNullOrEmpty(ipv6)
            && !ipv6.StartsWith("fe80:", StringComparison.OrdinalIgnoreCase)
            && ipv6 is not "::1" and not "::";
    }

    private static bool TryReadAdapterAddresses(out Dictionary<uint, AddressInfo> result)
    {
        result = [];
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
                    return false;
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

                return true;
            }
        }

        return false;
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

    private static bool HasNonWhitespaceFixedString(char* buffer, int capacity)
    {
        for (int i = 0; i < capacity && buffer[i] != '\0'; i++)
        {
            if (!char.IsWhiteSpace(buffer[i]))
            {
                return true;
            }
        }

        return false;
    }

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

    private readonly record struct RawInterfaceRow(
        int RowIndex,
        ulong InterfaceLuid,
        uint InterfaceIndex,
        uint Type,
        byte Flags,
        uint OperStatus,
        int Mtu,
        Guid InterfaceGuid,
        long LinkSpeed,
        ulong InOctets,
        ulong OutOctets);

    private sealed record AddressInfo(string? FriendlyName, string? Description, string? DnsSuffix, string? Mac, string? Ipv4, string? Ipv6);
}
