using System;
using System.Collections.Generic;
using System.Globalization;
using WinTask.Domain;

namespace WinTask.Windows;

/// <summary>Raw device record from one selector before dedup/classification (BT-03).</summary>
internal readonly record struct RawBluetoothDevice(
    string? Address,
    string? Name,
    int? CodMajor,
    bool IsLowEnergy,
    bool? IsConnected);

/// <summary>
/// Pure Bluetooth parsing/dedup/classification/sort helpers kept free of WinRT so unit tests run
/// without hardware (BT-03/BT-06).
/// </summary>
internal static class BluetoothFormat
{
    /// <summary>Normalizes XX:XX:XX:XX:XX:XX or 12 hex digits to uppercase colon form.</summary>
    public static bool TryNormalizeAddress(string? value, out string address)
    {
        address = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        ReadOnlySpan<char> span = value.AsSpan().Trim();
        Span<char> hex = stackalloc char[12];
        int count = 0;
        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            if (c is ':' or '-')
            {
                continue;
            }

            if (!Uri.IsHexDigit(c) || count >= 12)
            {
                return false;
            }

            hex[count++] = char.ToUpperInvariant(c);
        }

        if (count != 12)
        {
            return false;
        }

        address = string.Create(
            CultureInfo.InvariantCulture,
            $"{hex[0]}{hex[1]}:{hex[2]}{hex[3]}:{hex[4]}{hex[5]}:{hex[6]}{hex[7]}:{hex[8]}{hex[9]}:{hex[10]}{hex[11]}");
        return true;
    }

    /// <summary>
    /// Derives the device address from a DeviceInformation.Id such as
    /// Bluetooth#Bluetooth&lt;local&gt;-&lt;device&gt; or BluetoothLE#BluetoothLE&lt;local&gt;-&lt;device&gt;.
    /// </summary>
    public static bool TryAddressFromDeviceId(string? id, out string address)
    {
        address = string.Empty;
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        string text = id.Trim();
        if (TryNormalizeAddress(text, out address))
        {
            return true;
        }

        int cut = Math.Max(text.LastIndexOf('-'), text.LastIndexOf('#'));
        if (cut >= 0 && cut + 1 < text.Length && TryNormalizeAddress(text[(cut + 1)..], out address))
        {
            return true;
        }

        if (text.Length >= 17 && TryNormalizeAddress(text[^17..], out address))
        {
            return true;
        }

        return text.Length >= 12 && TryNormalizeAddress(text[^12..], out address);
    }

    /// <summary>Formats a WinRT/Win32 Bluetooth address value (most significant byte first).</summary>
    public static string FormatAddress(ulong value)
    {
        string hex = value.ToString("X12", CultureInfo.InvariantCulture);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{hex[0]}{hex[1]}:{hex[2]}{hex[3]}:{hex[4]}{hex[5]}:{hex[6]}{hex[7]}:{hex[8]}{hex[9]}:{hex[10]}{hex[11]}");
    }

    /// <summary>Maps CoD Major: 4 Audio, 1 Computer, 2 Phone, 3 Network, 5 Peripheral, 7 Wearable, else Other/OtherLowEnergy.</summary>
    public static BluetoothDeviceCategory CategoryFromCodMajor(int? codMajor, bool isLowEnergy) => codMajor switch
    {
        4 => BluetoothDeviceCategory.Audio,
        1 => BluetoothDeviceCategory.Computer,
        2 => BluetoothDeviceCategory.Phone,
        3 => BluetoothDeviceCategory.Network,
        5 => BluetoothDeviceCategory.Peripheral,
        7 => BluetoothDeviceCategory.Wearable,
        _ => isLowEnergy ? BluetoothDeviceCategory.OtherLowEnergy : BluetoothDeviceCategory.Other,
    };

    /// <summary>
    /// Small BTH_MFG_* vendor map; unknown non-reserved ids stay a stable hex label and 0/0xFFFF
    /// (undefined) stays null so the UI shows "—" instead of guessing a vendor.
    /// </summary>
    public static string? ManufacturerLabel(ushort manufacturer)
    {
        if (manufacturer is 0 or 0xFFFF)
        {
            return null;
        }

        return manufacturer switch
        {
            1 => "Nokia",
            2 => "Intel",
            3 => "IBM",
            4 => "Toshiba",
            5 => "3Com",
            6 => "Microsoft",
            7 => "Lucent",
            8 => "Motorola",
            9 => "Infineon",
            10 => "CSR",
            11 => "Intersil",
            12 => "Marvell",
            13 => "Texas Instruments",
            15 => "Broadcom",
            29 => "Qualcomm",
            _ => "0x" + manufacturer.ToString("X4", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// Merges classic/LE selector records by normalized address: same address prefers a valid
    /// classic CoD major category and marks IsLowEnergy; invalid-address records stay weak
    /// identities and are never merged. Connected devices sort first, then name, then address.
    /// </summary>
    public static IReadOnlyList<BluetoothDeviceMetrics> MergeAndSort(IReadOnlyList<RawBluetoothDevice> raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var byKey = new Dictionary<string, DeviceAccumulator>(StringComparer.OrdinalIgnoreCase);
        var weak = new List<DeviceAccumulator>();
        for (int i = 0; i < raw.Count; i++)
        {
            RawBluetoothDevice device = raw[i];
            string? address = null;
            if (TryNormalizeAddress(device.Address, out string normalized))
            {
                address = normalized;
            }
            else if (TryAddressFromDeviceId(device.Address, out string fromId))
            {
                address = fromId;
            }

            if (address is null)
            {
                // Weak identity: never merged with any other device (even same name).
                var isolated = new DeviceAccumulator(null);
                isolated.Add(device);
                weak.Add(isolated);
                continue;
            }

            if (!byKey.TryGetValue(address, out DeviceAccumulator? accumulator))
            {
                accumulator = new DeviceAccumulator(address);
                byKey.Add(address, accumulator);
            }

            accumulator.Add(device);
        }

        var result = new List<BluetoothDeviceMetrics>(byKey.Count + weak.Count);
        foreach (DeviceAccumulator accumulator in byKey.Values)
        {
            result.Add(accumulator.Build());
        }

        for (int i = 0; i < weak.Count; i++)
        {
            result.Add(weak[i].Build());
        }

        result.Sort(static (a, b) =>
        {
            int connected = (b.IsConnected == true).CompareTo(a.IsConnected == true);
            if (connected != 0)
            {
                return connected;
            }

            int name = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return name != 0 ? name : string.CompareOrdinal(a.Address, b.Address);
        });
        return result;
    }

    private sealed class DeviceAccumulator
    {
        private readonly string? _address;
        private string? _name;
        private int? _codMajor;
        private bool _isLowEnergy;
        private bool _anyConnectedTrue;
        private bool _anyConnectedFalse;
        private bool _anyConnectedUnknown;

        public DeviceAccumulator(string? address)
        {
            _address = address;
        }

        public void Add(RawBluetoothDevice device)
        {
            if (string.IsNullOrWhiteSpace(_name) && !string.IsNullOrWhiteSpace(device.Name))
            {
                _name = device.Name.Trim();
            }

            if (device.CodMajor is > 0 && (_codMajor is null or <= 0 || !device.IsLowEnergy))
            {
                // Prefer a valid classic CoD major class over LE entries for the same address.
                _codMajor = device.CodMajor;
            }
            else
            {
                _codMajor ??= device.CodMajor;
            }

            if (device.IsLowEnergy)
            {
                _isLowEnergy = true;
            }

            switch (device.IsConnected)
            {
                case true:
                    _anyConnectedTrue = true;
                    break;
                case false:
                    _anyConnectedFalse = true;
                    break;
                default:
                    _anyConnectedUnknown = true;
                    break;
            }
        }

        public BluetoothDeviceMetrics Build()
        {
            string address = _address ?? string.Empty;
            string name = !string.IsNullOrWhiteSpace(_name)
                ? _name!
                : (!string.IsNullOrEmpty(address) ? address : "未知设备");
            bool? connected;
            if (_anyConnectedTrue)
            {
                connected = true;
            }
            else if (_anyConnectedUnknown)
            {
                connected = null;
            }
            else
            {
                connected = _anyConnectedFalse ? false : null;
            }

            return new BluetoothDeviceMetrics(
                name,
                address,
                CategoryFromCodMajor(_codMajor is > 0 ? _codMajor : null, _isLowEnergy),
                _isLowEnergy,
                connected);
        }
    }
}
