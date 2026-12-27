using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Read-only battery level for connected Bluetooth devices from the Windows PnP device property
/// <c>{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2</c> (DEVPROP_TYPE_BYTE/UInt32 etc., 0–100).
/// Windows publishes it for devices exposing battery (for example the Hands-Free AG System device
/// associated with a paired headset); no GATT connection, FromIdAsync, pairing or device I/O is
/// performed. Missing/unsupported values stay null (UI shows —) instead of a fabricated 0.
/// </summary>
internal static unsafe class BluetoothBatteryProbe
{
    private const uint CrSuccess = 0;
    private const uint DevPropTypeByte = 0x3;
    private const uint DevPropTypeInt16 = 0x4;
    private const uint DevPropTypeUInt16 = 0x5;
    private const uint DevPropTypeInt32 = 0x6;
    private const uint DevPropTypeUInt32 = 0x7;
    private const uint DevPropTypeInt64 = 0x8;
    private const uint DevPropTypeUInt64 = 0x9;
    // BTHENUM filtering keeps the device list small; the buffer cap stays below the LOH
    // threshold and ArrayPool reuses the char buffer across refreshes.
    internal const int MaxDeviceIdBufferChars = 16 * 1024;
    private const int MaxDeviceIds = 16_384;
    private const string BluetoothEnumeratorFilter = "BTHENUM";
    private const string BatteryPropertyGuid = "104EA319-6EE2-4701-BD47-8DDBF425BBE5";
    private const uint BatteryPropertyPid = 2;

    /// <summary>Parses a PnP battery property value; only finite 0–100 integer values are accepted.</summary>
    internal static bool TryParseBattery(uint propertyType, ReadOnlySpan<byte> data, out int percent)
    {
        percent = 0;
        if (propertyType == DevPropTypeUInt64)
        {
            if (data.Length < 8)
            {
                return false;
            }

            ulong unsigned = BinaryPrimitives.ReadUInt64LittleEndian(data);
            if (unsigned > 100)
            {
                return false;
            }

            percent = (int)unsigned;
            return true;
        }

        long raw;
        switch (propertyType)
        {
            case DevPropTypeByte:
                if (data.Length < 1)
                {
                    return false;
                }

                raw = data[0];
                break;
            case DevPropTypeInt16:
                if (data.Length < 2)
                {
                    return false;
                }

                raw = BinaryPrimitives.ReadInt16LittleEndian(data);
                break;
            case DevPropTypeUInt16:
                if (data.Length < 2)
                {
                    return false;
                }

                raw = BinaryPrimitives.ReadUInt16LittleEndian(data);
                break;
            case DevPropTypeInt32:
                if (data.Length < 4)
                {
                    return false;
                }

                raw = BinaryPrimitives.ReadInt32LittleEndian(data);
                break;
            case DevPropTypeUInt32:
                if (data.Length < 4)
                {
                    return false;
                }

                raw = BinaryPrimitives.ReadUInt32LittleEndian(data);
                break;
            case DevPropTypeInt64:
                if (data.Length < 8)
                {
                    return false;
                }

                raw = BinaryPrimitives.ReadInt64LittleEndian(data);
                break;
            default:
                return false;
        }

        if (raw is < 0 or > 100)
        {
            return false;
        }

        percent = (int)raw;
        return true;
    }

    /// <summary>
    /// Matches a PnP device instance ID to a normalized Bluetooth address. Windows battery-bearing
    /// entries embed the 12-hex-digit remote address (for example <c>..._00BB431C7A7B_C00000000</c>).
    /// </summary>
    internal static bool MatchesDeviceAddress(string? instanceId, string normalizedAddress)
    {
        if (string.IsNullOrEmpty(instanceId) || !BluetoothFormat.TryNormalizeAddress(normalizedAddress, out string address))
        {
            return false;
        }

        string token = address.Replace(":", string.Empty, StringComparison.Ordinal);
        return token.Length == 12 && instanceId.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Reads battery percentages for the supplied normalized Bluetooth addresses. Bounded to the
    /// requested addresses; failures yield no entry (caller keeps null/—).
    /// </summary>
    internal static Dictionary<string, int> ReadBatteries(IReadOnlyCollection<string> normalizedAddresses)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (normalizedAddresses.Count == 0)
        {
            return result;
        }

        var pending = new Dictionary<string, (string Address, string Token)>(StringComparer.OrdinalIgnoreCase);
        foreach (string candidate in normalizedAddresses)
        {
            if (BluetoothFormat.TryNormalizeAddress(candidate, out string normalized))
            {
                pending[normalized] = (normalized, normalized.Replace(":", string.Empty, StringComparison.Ordinal));
            }
        }

        if (pending.Count == 0)
        {
            return result;
        }

        if (NativeMethods.CM_Get_Device_ID_List_SizeW(out uint length, BluetoothEnumeratorFilter, 0) != CrSuccess
            || length == 0
            || length > MaxDeviceIdBufferChars)
        {
            return result;
        }

        char[] buffer = ArrayPool<char>.Shared.Rent((int)length);
        try
        {
            fixed (char* bufferPointer = buffer)
            {
                if (NativeMethods.CM_Get_Device_ID_ListW(BluetoothEnumeratorFilter, bufferPointer, length, 0) != CrSuccess)
                {
                    return result;
                }

                int limit = (int)length;
                int index = 0;
                int parsed = 0;
                while (index < limit && parsed++ < MaxDeviceIds && pending.Count > 0)
                {
                    int start = index;
                    while (index < limit && buffer[index] != '\0')
                    {
                        index++;
                    }

                    if (index == start)
                    {
                        break;
                    }

                    int end = index;
                    index++;
                    ReadOnlySpan<char> deviceSpan = buffer.AsSpan(start, end - start);
                    string? matchedAddress = null;
                    foreach (KeyValuePair<string, (string Address, string Token)> pair in pending)
                    {
                        if (deviceSpan.IndexOf(pair.Value.Token.AsSpan(), StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            matchedAddress = pair.Value.Address;
                            break;
                        }
                    }

                    if (matchedAddress is null)
                    {
                        continue;
                    }

                    string deviceId = new(buffer, start, end - start);
                    if (TryReadDeviceBattery(deviceId, out int percent))
                    {
                        result[matchedAddress] = percent;
                        pending.Remove(matchedAddress);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }

        return result;
    }

    private static bool TryReadDeviceBattery(string deviceId, out int percent)
    {
        percent = 0;
        if (NativeMethods.CM_Locate_DevNodeW(out uint deviceInstance, deviceId, 0) != CrSuccess || deviceInstance == 0)
        {
            return false;
        }

        var key = new DevPropKey
        {
            FormatId = Guid.Parse(BatteryPropertyGuid),
            Pid = BatteryPropertyPid,
        };
        Span<byte> data = stackalloc byte[8];
        uint size = (uint)data.Length;
        fixed (byte* dataPointer = data)
        {
            uint status = NativeMethods.CM_Get_DevNode_PropertyW(deviceInstance, ref key, out uint propertyType, dataPointer, ref size, 0);
            if (status != CrSuccess || size == 0 || size > data.Length)
            {
                return false;
            }

            return TryParseBattery(propertyType, data[..(int)size], out percent);
        }
    }

    internal static string FormatBattery(int percent) => percent.ToString(CultureInfo.InvariantCulture) + "%";
}
