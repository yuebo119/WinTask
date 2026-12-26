using System;
using System.Buffers.Binary;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Reads the current Wi-Fi PHY type through the Native Wifi API so the adapter type matches
/// Task Manager's connection label (for example "802.11ac" instead of the generic "Wi-Fi (802.11)").
/// </summary>
internal static unsafe class WlanProbe
{
    private const uint WlanClientVersion = 2;
    private const int WlanIntfOpcodeCurrentConnection = 7;
    private const uint WlanInterfaceStateConnected = 1;

    // WLAN_CONNECTION_ATTRIBUTES (wlanapi.h, 604 bytes on Windows 10/11):
    // isState at 0, wlanConnectionMode at 4, strProfileName[256] at 8, then
    // wlanAssociationAttributes at 520. DOT11_SSID is 36 bytes, DOT11_BSS_TYPE at +36,
    // DOT11_BSSID[6] at +40, dot11PhyType at +48 (568).
    private const int ConnectionStateOffset = 0;
    private const int PhyTypeOffset = 568;

    public static bool TryGetCurrentPhyType(Guid interfaceGuid, out uint phyType)
    {
        phyType = 0;
        if (NativeMethods.WlanOpenHandle(WlanClientVersion, 0, out _, out nint handle) != 0 || handle == 0)
        {
            return false;
        }

        try
        {
            if (NativeMethods.WlanQueryInterface(handle, ref interfaceGuid, WlanIntfOpcodeCurrentConnection, 0, out uint dataSize, out nint data, out _) != 0
                || data == 0
                || dataSize < PhyTypeOffset + sizeof(uint))
            {
                return false;
            }

            try
            {
                ReadOnlySpan<byte> attributes = new((void*)data, (int)Math.Min(dataSize, int.MaxValue));
                if (ParseCurrentPhyType(attributes) is { } parsed)
                {
                    phyType = parsed;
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
