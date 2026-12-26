using System.Runtime.InteropServices;

namespace WinTask.Windows.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct BluetoothFindRadioParams
{
    public uint Size;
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
}
