using System;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Detects the Direct3D runtime version and highest feature level supported by one DXGI adapter.
/// Runs only on the background hardware-info collection path.
/// </summary>
internal static unsafe class GpuFeatureLevelProbe
{
    private static readonly Guid s_d3d12DeviceIid = new("189819f1-1db6-4b57-be54-1821339b85f7");

    public static string? Detect(nint adapter)
    {
        if (adapter == 0)
        {
            return null;
        }

        ReadOnlySpan<int> d3d12Levels = [0xC200, 0xC100, 0xC000, 0xB100, 0xB000];
        try
        {
            for (int i = 0; i < d3d12Levels.Length; i++)
            {
                int level = d3d12Levels[i];
                Guid iid = s_d3d12DeviceIid;
                if (NativeMethods.D3D12CreateDevice(adapter, level, &iid, out nint device) >= 0)
                {
                    Release(device);
                    return "12 (FL " + FeatureLevelName(level) + ")";
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Fall through to Direct3D 11 detection.
        }

        try
        {
            int* levels = stackalloc int[] { 0xB100, 0xB000, 0xA100, 0xA000, 0x9300, 0x9200, 0x9100 };
            if (NativeMethods.D3D11CreateDevice(adapter, 0, 0, 0, levels, 7, 7, out nint device, out int featureLevel, out nint context) >= 0)
            {
                Release(context);
                Release(device);
                return "11 (FL " + FeatureLevelName(featureLevel) + ")";
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Feature level unavailable on this system.
        }

        return null;
    }

    private static string FeatureLevelName(int featureLevel) => featureLevel switch
    {
        0xC200 => "12.2",
        0xC100 => "12.1",
        0xC000 => "12.0",
        0xB100 => "11.1",
        0xB000 => "11.0",
        0xA100 => "10.1",
        0xA000 => "10.0",
        0x9300 => "9.3",
        0x9200 => "9.2",
        0x9100 => "9.1",
        _ => "0.0",
    };

    private static void Release(nint comObject)
    {
        if (comObject == 0)
        {
            return;
        }

        nint* vtable = *(nint**)comObject;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
        release(comObject);
    }
}
