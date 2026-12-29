using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace WinTask.Windows;

internal interface IBluetoothCollector : IDisposable
{
    ValueTask<Result<BluetoothMetrics>> CollectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Read-only Bluetooth collection (BT-03): WinRT adapter/Radio/双 selector AEP attributes and
/// Win32 bthprops radio info/connectable/discoverable. Only lives under WinTask.Windows/Bluetooth/
/// (ADR-0053); every result is converted to Domain DTOs immediately, no WinRT object escapes.
/// Never calls FromIdAsync, RequestAccessAsync, SetStateAsync or subscribes to events.
/// </summary>
internal sealed class WinRtBluetoothCollector : IBluetoothCollector
{
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";
    private const string ConnectedProperty = "System.Devices.Aep.IsConnected";
    private const string CodMajorProperty = "System.Devices.Aep.Bluetooth.Cod.Major";
    private const string LeAppearanceProperty = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private const string BluetoothRadioRegistryPath = @"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Radios";
    private static readonly string[] s_aepProperties = [AddressProperty, ConnectedProperty, CodMajorProperty, LeAppearanceProperty];
    private static readonly TimeSpan WinRtCallTimeout = TimeSpan.FromMilliseconds(2500);
    private string? _lastAdapterName;
    private string? _lastManufacturer;

    public ValueTask<Result<BluetoothMetrics>> CollectAsync(CancellationToken cancellationToken = default) =>
        CollectCoreAsync(cancellationToken);

    private async ValueTask<Result<BluetoothMetrics>> CollectCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasBluetoothRadioRegistryHint())
        {
            // No local radio is registered: WinRT enumeration would load the whole Bluetooth/
            // Networking WinRT stack only to report no adapter. Keep the same Unavailable result
            // without touching WinRT (AOT-M-07).
            return Result<BluetoothMetrics>.Success(BluetoothMetrics.Unavailable);
        }

        try
        {
            // Enumerate devices before any adapter/radio/Win32 call: on Windows 10 19045 calling
            // BluetoothAdapter.GetDefaultAsync(), BluetoothAdapter.GetRadioAsync() or
            // BluetoothFindFirstRadio first makes the classic FindAllAsync(selector, properties)
            // call hang until timeout; computing the LE selector before the classic query likewise
            // leaves it pending. Keep this exact order (BT-03/B0/ADR-0054).
            var raw = new List<RawBluetoothDevice>(8);
            bool classicOk = await CollectSelectorAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), isLowEnergy: false, raw, cancellationToken).ConfigureAwait(false);
            bool lowEnergyOk = await CollectSelectorAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), isLowEnergy: true, raw, cancellationToken).ConfigureAwait(false);
            if (!classicOk && !lowEnergyOk)
            {
                return Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, "bluetooth-enumeration-unavailable", "bluetooth");
            }

            BluetoothAdapter? adapter;
            try
            {
                adapter = await BluetoothAdapter.GetDefaultAsync().AsTask().WaitAsync(WinRtCallTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                // Timeouts and WinRT failures are real failures, not "no adapter": returning
                // Success(Unavailable) here would clear the source's failure backoff and hide the error.
                return Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "bluetooth");
            }

            if (adapter is null)
            {
                return Result<BluetoothMetrics>.Success(BluetoothMetrics.Unavailable);
            }

            BluetoothRadioState radioState = BluetoothRadioState.Unknown;
            Radio? radio = null;
            bool radioLookupFailed = false;
            try
            {
                radio = await adapter.GetRadioAsync().AsTask().WaitAsync(WinRtCallTimeout, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsRecoverable(ex))
            {
                radio = null;
                radioLookupFailed = true;
            }

            if (radio is null)
            {
                try
                {
                    IReadOnlyList<Radio> radios = await Radio.GetRadiosAsync().AsTask().WaitAsync(WinRtCallTimeout, cancellationToken).ConfigureAwait(false);
                    for (int i = 0; i < radios.Count; i++)
                    {
                        if (radios[i].Kind == RadioKind.Bluetooth)
                        {
                            radio = radios[i];
                            break;
                        }
                    }
                }
                catch (Exception ex) when (IsRecoverable(ex))
                {
                    radio = null;
                    radioLookupFailed = true;
                }
            }

            if (radio is null && radioLookupFailed)
            {
                return Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, "bluetooth-radio-unavailable", "bluetooth");
            }

            if (radio is not null)
            {
                radioState = radio.State switch
                {
                    RadioState.On => BluetoothRadioState.On,
                    RadioState.Off => BluetoothRadioState.Off,
                    RadioState.Disabled => BluetoothRadioState.Disabled,
                    _ => BluetoothRadioState.Unknown,
                };
            }

            // Win32 handles are closed deterministically in ReadWin32Radio; WinRT projected
            // instances are reference-dropped (explicit IWinRTObject.NativeObject.Dispose before
            // DeviceInformation.FindAllAsync was observed to hang WinRT on Windows 10).
            Win32RadioInfo win32 = ReadWin32Radio();
            string? adapterName = win32.Found ? Clean(win32.Name) : null;
            string? manufacturer = win32.Found ? BluetoothFormat.ManufacturerLabel(win32.Manufacturer) : null;
            string? address = win32.Found && win32.Address != 0
                ? BluetoothFormat.FormatAddress(win32.Address)
                : null;
            if (address is null && adapter.BluetoothAddress != 0)
            {
                address = BluetoothFormat.FormatAddress(adapter.BluetoothAddress);
            }

            if (adapterName is not null)
            {
                _lastAdapterName = adapterName;
            }
            else
            {
                adapterName = _lastAdapterName;
            }

            if (manufacturer is not null)
            {
                _lastManufacturer = manufacturer;
            }
            else
            {
                manufacturer = _lastManufacturer;
            }

            bool? connectable = null;
            bool? discoverable = null;
            if (win32.Found && radioState == BluetoothRadioState.On)
            {
                connectable = win32.Connectable;
                discoverable = win32.Discoverable;
            }

            IReadOnlyList<BluetoothDeviceMetrics> devices = AttachBatteries(BluetoothFormat.MergeAndSort(raw), radioState);

            return Result<BluetoothMetrics>.Success(new BluetoothMetrics
            {
                IsPresent = true,
                RadioState = radioState,
                AdapterName = adapterName,
                Address = address,
                Manufacturer = manufacturer,
                Connectable = connectable,
                Discoverable = discoverable,
                Devices = devices,
            });
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return Result<BluetoothMetrics>.Failure(WinTaskErrorCodes.SourceFailed, ex.GetType().Name, "bluetooth");
        }
    }

    private static bool HasBluetoothRadioRegistryHint()
    {
        try
        {
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(BluetoothRadioRegistryPath);
            return key is not null && (key.SubKeyCount > 0 || key.ValueCount > 0);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Cannot determine presence: fall through to the WinRT path instead of hiding a radio.
            return true;
        }
    }

    private static IReadOnlyList<BluetoothDeviceMetrics> AttachBatteries(
        IReadOnlyList<BluetoothDeviceMetrics> devices,
        BluetoothRadioState radioState)
    {
        if (radioState != BluetoothRadioState.On || devices.Count == 0)
        {
            return devices;
        }

        var addresses = new List<string>(devices.Count);
        for (int i = 0; i < devices.Count; i++)
        {
            BluetoothDeviceMetrics device = devices[i];
            if (device.IsConnected == true && !string.IsNullOrEmpty(device.Address))
            {
                addresses.Add(device.Address);
            }
        }

        if (addresses.Count == 0)
        {
            return devices;
        }

        Dictionary<string, int> batteries;
        try
        {
            batteries = BluetoothBatteryProbe.ReadBatteries(addresses);
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            return devices;
        }

        if (batteries.Count == 0)
        {
            return devices;
        }

        var updated = new List<BluetoothDeviceMetrics>(devices.Count);
        bool changed = false;
        for (int i = 0; i < devices.Count; i++)
        {
            BluetoothDeviceMetrics device = devices[i];
            if (device.IsConnected == true
                && !string.IsNullOrEmpty(device.Address)
                && batteries.TryGetValue(device.Address, out int percent))
            {
                updated.Add(device with { BatteryPercent = percent });
                changed = true;
            }
            else
            {
                updated.Add(device);
            }
        }

        return changed ? updated : devices;
    }

    private static async Task<bool> CollectSelectorAsync(
        string selector,
        bool isLowEnergy,
        List<RawBluetoothDevice> output,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            DeviceInformationCollection devices = await DeviceInformation.FindAllAsync(selector, s_aepProperties).AsTask().WaitAsync(WinRtCallTimeout, cancellationToken).ConfigureAwait(false);
            foreach (DeviceInformation device in devices)
            {
                string? rawAddress = Clean(ToText(GetProperty(device, AddressProperty)));
                string? address = rawAddress;
                if (rawAddress is null || (!BluetoothFormat.TryNormalizeAddress(rawAddress, out _)
                    && !BluetoothFormat.TryAddressFromDeviceId(rawAddress, out _)))
                {
                    address = device.Id;
                }

                output.Add(new RawBluetoothDevice(
                    address,
                    Clean(device.Name),
                    ToInt(GetProperty(device, CodMajorProperty)),
                    isLowEnergy,
                    ToBool(GetProperty(device, ConnectedProperty))));
            }

            return true;
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            // Property query failed or timed out: fall back to the name/address-only list below.
        }

        try
        {
            DeviceInformationCollection devices = await DeviceInformation.FindAllAsync(selector).AsTask().WaitAsync(WinRtCallTimeout, cancellationToken).ConfigureAwait(false);
            foreach (DeviceInformation device in devices)
            {
                output.Add(new RawBluetoothDevice(device.Id, Clean(device.Name), null, isLowEnergy, null));
            }

            return true;
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
            // This selector failed; caller decides whether the other selector succeeded.
            return false;
        }
    }

    private static object? GetProperty(DeviceInformation device, string key)
    {
        try
        {
            IReadOnlyDictionary<string, object>? properties = device.Properties as IReadOnlyDictionary<string, object>;
            if (properties is not null && properties.TryGetValue(key, out object? value))
            {
                return value;
            }
        }
        catch (Exception ex) when (IsRecoverable(ex))
        {
        }

        return null;
    }

    private static string? ToText(object? value) => value as string;

    private static int? ToInt(object? value) => value switch
    {
        null => null,
        int i => i,
        uint u when u <= int.MaxValue => (int)u,
        ushort us => us,
        byte b => b,
        short s => s,
        long l when l is >= int.MinValue and <= int.MaxValue => (int)l,
        string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) => parsed,
        _ => null,
    };

    private static bool? ToBool(object? value) => value switch
    {
        bool b => b,
        string text when bool.TryParse(text, out bool parsed) => parsed,
        _ => null,
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsRecoverable(Exception ex) => ex is not OutOfMemoryException and not OperationCanceledException;

    private static unsafe Win32RadioInfo ReadWin32Radio()
    {
        var search = new BluetoothFindRadioParams { Size = (uint)sizeof(BluetoothFindRadioParams) };
        nint findHandle = NativeMethods.BluetoothFindFirstRadio(ref search, out nint radioHandle);
        if (findHandle == 0)
        {
            if (radioHandle != 0)
            {
                NativeMethods.CloseHandle(radioHandle);
            }

            return default;
        }

        try
        {
            if (radioHandle == 0)
            {
                return default;
            }

            var info = new BluetoothRadioInfo { Size = (uint)sizeof(BluetoothRadioInfo) };
            if (NativeMethods.BluetoothGetRadioInfo(radioHandle, ref info) != 0)
            {
                return default;
            }

            string name = ReadFixedUnicode(info.Name, 248);
            bool connectable = NativeMethods.BluetoothIsConnectable(radioHandle) != 0;
            bool discoverable = NativeMethods.BluetoothIsDiscoverable(radioHandle) != 0;
            return new Win32RadioInfo(true, name, info.Address, info.Manufacturer, connectable, discoverable);
        }
        finally
        {
            if (radioHandle != 0)
            {
                NativeMethods.CloseHandle(radioHandle);
            }

            NativeMethods.BluetoothFindRadioClose(findHandle);
        }
    }

    private static unsafe string ReadFixedUnicode(char* buffer, int capacity)
    {
        int length = 0;
        while (length < capacity && buffer[length] != '\0')
        {
            length++;
        }

        return length == 0 ? string.Empty : new string(buffer, 0, length);
    }

    public void Dispose()
    {
    }

    private readonly record struct Win32RadioInfo(
        bool Found,
        string? Name,
        ulong Address,
        ushort Manufacturer,
        bool Connectable,
        bool Discoverable);
}
