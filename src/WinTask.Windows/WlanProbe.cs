using System;
using System.Buffers.Binary;
using System.Text;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Current Wi-Fi connection attributes read from one WlanQueryInterface call.</summary>
internal readonly record struct WlanConnectionInfo(uint PhyType, string? Ssid, int? SignalQualityPercent);

/// <summary>
/// Reads the current Wi-Fi PHY type, SSID and signal quality through a single Native Wifi
/// (wlanapi) WlanQueryInterface(wlan_intf_opcode_current_connection) call so PHY, SSID and signal
/// share the same query and never open a second handle per field.
/// </summary>
internal static unsafe class WlanProbe
{
    private const uint WlanClientVersion = 2;
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const uint WlanInterfaceStateConnected = 1;
    private const int MaxSsidBytes = 32;

    // WLAN_CONNECTION_ATTRIBUTES (wlanapi.h, 604 bytes on Windows 10/11):
    // isState at 0, wlanConnectionMode at 4, strProfileName[256] at 8, then
    // wlanAssociationAttributes at 520. DOT11_SSID is 36 bytes (uSSIDLength at 520, ucSSID[32]
    // at 524), DOT11_BSS_TYPE at +36, DOT11_BSSID[6] at +40, dot11PhyType at +48 (568),
    // uDot11PhyIndex at 572, wlanSignalQuality at +56 (576).
    private const int ConnectionStateOffset = 0;
    private const int SsidLengthOffset = 520;
    private const int SsidBytesOffset = 524;
    private const int PhyTypeOffset = 568;
    private const int SignalQualityOffset = 576;
    private const int ConnectionAttributesMinSize = SignalQualityOffset + sizeof(uint);
    private static readonly UTF8Encoding s_strictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static bool TryGetCurrentConnection(Guid interfaceGuid, out WlanConnectionInfo info)
    {
        info = default;
        if (NativeMethods.WlanOpenHandle(WlanClientVersion, 0, out _, out nint handle) != 0 || handle == 0)
        {
            return false;
        }

        try
        {
            if (NativeMethods.WlanQueryInterface(handle, ref interfaceGuid, WlanIntfOpcodeCurrentConnection, 0, out uint dataSize, out nint data, out _) != 0
                || data == 0
                || dataSize < ConnectionAttributesMinSize)
            {
                return false;
            }

            try
            {
                ReadOnlySpan<byte> attributes = new((void*)data, (int)Math.Min(dataSize, int.MaxValue));
                if (ParseCurrentConnection(attributes) is { } parsed)
                {
                    info = parsed;
                    return true;
                }

                return false;
            }
            finally
            {
                NativeMethods.WlanFreeMemory(data);
            }
        }
        finally
        {
            NativeMethods.WlanCloseHandle(handle, 0);
        }
    }

    public static bool TryGetCurrentPhyType(Guid interfaceGuid, out uint phyType)
    {
        phyType = 0;
        if (TryGetCurrentConnection(interfaceGuid, out WlanConnectionInfo info) && info.PhyType != 0)
        {
            phyType = info.PhyType;
            return true;
        }

        return false;
    }

    /// <summary>Parses dot11PhyType from raw WLAN_CONNECTION_ATTRIBUTES; null when disconnected or too short.</summary>
    internal static uint? ParseCurrentPhyType(ReadOnlySpan<byte> connectionAttributes)
    {
        if (connectionAttributes.Length < PhyTypeOffset + sizeof(uint)
            || BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[ConnectionStateOffset..]) != WlanInterfaceStateConnected)
        {
            return null;
        }

        uint phyType = BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[PhyTypeOffset..]);
        return phyType != 0 ? phyType : null;
    }

    /// <summary>
    /// Parses PHY type, bounded safe-decoded SSID and 0–100 signal quality from one
    /// WLAN_CONNECTION_ATTRIBUTES buffer. Returns null when disconnected, too short or PHY unknown;
    /// a missing/undecodable SSID stays null (never a fabricated or truncated name).
    /// </summary>
    internal static WlanConnectionInfo? ParseCurrentConnection(ReadOnlySpan<byte> connectionAttributes)
    {
        if (connectionAttributes.Length < ConnectionAttributesMinSize
            || BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[ConnectionStateOffset..]) != WlanInterfaceStateConnected)
        {
            return null;
        }

        uint phyType = BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[PhyTypeOffset..]);
        if (phyType == 0)
        {
            return null;
        }

        uint ssidLength = BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[SsidLengthOffset..]);
        string? ssid = null;
        if (ssidLength is > 0 and <= MaxSsidBytes && connectionAttributes.Length >= SsidBytesOffset + MaxSsidBytes)
        {
            ssid = DecodeSsid(connectionAttributes.Slice(SsidBytesOffset, (int)ssidLength));
        }

        uint signal = BinaryPrimitives.ReadUInt32LittleEndian(connectionAttributes[SignalQualityOffset..]);
        int? signalPercent = signal <= 100 ? (int)signal : null;
        return new WlanConnectionInfo(phyType, ssid, signalPercent);
    }

    /// <summary>
    /// Strict bounded SSID decoding: rejects control/NUL bytes (hidden SSID), invalid UTF-8,
    /// empty/whitespace-only names. Callers display "—" when null instead of guessing.
    /// </summary>
    internal static string? DecodeSsid(ReadOnlySpan<byte> raw)
    {
        if (raw.IsEmpty || raw.Length > MaxSsidBytes)
        {
            return null;
        }

        for (int i = 0; i < raw.Length; i++)
        {
            byte value = raw[i];
            if (value < 0x20 || value == 0x7F)
            {
                return null;
            }
        }

        try
        {
            string decoded = s_strictUtf8.GetString(raw);
            return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>Maps DOT11_PHY_TYPE values to the IEEE name Task Manager displays for connection type.</summary>
    internal static string? PhyTypeLabel(uint phyType) => phyType switch
    {
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "802.11n",
        8 => "802.11ac",
        9 => "802.11ad",
        10 => "802.11ax",
        11 => "802.11be",
        12 => "802.11bn",
        _ => null,
    };
}
