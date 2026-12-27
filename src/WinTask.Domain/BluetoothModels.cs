using System.Collections.Generic;

namespace WinTask.Domain;

/// <summary>Read-only state of the default Bluetooth radio (plan §3.3 / BT-03).</summary>
public enum BluetoothRadioState
{
    Unknown = 0,
    Off = 1,
    On = 2,
    Disabled = 3,
}

/// <summary>Device category derived from the public Bluetooth Class-of-Device major class.</summary>
public enum BluetoothDeviceCategory
{
    Audio = 0,
    Computer = 1,
    Phone = 2,
    Network = 3,
    Peripheral = 4,
    Wearable = 5,
    Other = 6,
    OtherLowEnergy = 7,
}

/// <summary>One paired or connected Bluetooth device (read-only; address is masked in UI).</summary>
public sealed record BluetoothDeviceMetrics(
    string Name,
    string Address,
    BluetoothDeviceCategory Category,
    bool IsLowEnergy,
    bool? IsConnected,
    int? BatteryPercent = null);

/// <summary>Read-only Bluetooth snapshot. Unavailable is the default for machines without a default adapter.</summary>
public sealed record BluetoothMetrics
{
    public static BluetoothMetrics Unavailable { get; } = new();

    /// <summary>True when a default Bluetooth adapter was detected; false hides the resource card.</summary>
    public bool IsPresent { get; init; }

    public BluetoothRadioState RadioState { get; init; } = BluetoothRadioState.Unknown;

    public string? AdapterName { get; init; }

    public string? Address { get; init; }

    public string? Manufacturer { get; init; }

    public bool? Connectable { get; init; }

    public bool? Discoverable { get; init; }

    public IReadOnlyList<BluetoothDeviceMetrics> Devices { get; init; } = [];

    /// <summary>True when the cached value is older than StaleAfter or the latest refresh failed.</summary>
    public bool IsStale { get; init; }

    /// <summary>Last refresh error code when degraded/unavailable data is reported; null for fresh success.</summary>
    public string? ErrorCode { get; init; }
}
