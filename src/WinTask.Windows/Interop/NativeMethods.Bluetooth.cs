using System;
using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct BluetoothFindRadioParams
{
    public uint Size;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DevPropKey
{
    public Guid FormatId;

    public uint Pid;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct BluetoothRadioInfo
{
    public uint Size;

    public ulong Address;

    public fixed char Name[248];

    public uint ClassOfDevice;

    public ushort LmpSubversion;

    public ushort Manufacturer;
}

internal static unsafe partial class NativeMethods
{
    [LibraryImport("bthprops.cpl", SetLastError = true)]
    public static partial nint BluetoothFindFirstRadio(ref BluetoothFindRadioParams parameters, out nint radio);

    [LibraryImport("bthprops.cpl", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool BluetoothFindRadioClose(nint findHandle);

    [LibraryImport("bthprops.cpl", SetLastError = true)]
    public static partial uint BluetoothGetRadioInfo(nint radio, ref BluetoothRadioInfo info);

    [LibraryImport("bthprops.cpl", SetLastError = true)]
    public static partial int BluetoothIsConnectable(nint radio);

    [LibraryImport("bthprops.cpl", SetLastError = true)]
    public static partial int BluetoothIsDiscoverable(nint radio);

    // ---- cfgmgr32: read-only Bluetooth battery device property (ADR-0054) ----
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint CM_Get_Device_ID_List_SizeW(out uint length, string? filter, uint flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint CM_Get_Device_ID_ListW(string? filter, char* buffer, uint bufferLength, uint flags);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial uint CM_Locate_DevNodeW(out uint deviceInstance, string deviceId, uint flags);

    [LibraryImport("cfgmgr32.dll")]
    public static partial uint CM_Get_DevNode_PropertyW(
        uint deviceInstance,
        ref DevPropKey propertyKey,
        out uint propertyType,
        byte* buffer,
        ref uint size,
        uint flags);
}
