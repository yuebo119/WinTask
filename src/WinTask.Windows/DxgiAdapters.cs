using System;
using System.Collections.Generic;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed record GpuAdapterDescriptor(
    int Index,
    string Name,
    uint VendorId,
    uint DeviceId,
    long DedicatedMemoryBytes,
    long SharedMemoryBytes,
    uint LuidLowPart,
    int LuidHighPart,
    bool IsSoftware,
    string? DirectXVersion = null,
    uint SubSysId = 0,
    uint Revision = 0);

/// <summary>Enumerates display adapters through DXGI 1.1 using raw vtable calls (AOT-safe, no COM marshalling).</summary>
internal static unsafe class DxgiAdapters
{
    public static IReadOnlyList<GpuAdapterDescriptor> Enumerate() => EnumerateCore(detectDirectX: false);

    /// <summary>Hardware-info path: also probes the Direct3D runtime/feature level for each adapter.</summary>
    public static IReadOnlyList<GpuAdapterDescriptor> EnumerateForHardware() => EnumerateCore(detectDirectX: true);

    private static IReadOnlyList<GpuAdapterDescriptor> EnumerateCore(bool detectDirectX)
    {
        var result = new List<GpuAdapterDescriptor>();
        Guid factoryIid = new("770aae78-f26f-4dba-a829-253c83d1b387");
        if (NativeMethods.CreateDXGIFactory1(&factoryIid, out nint factory) < 0 || factory == 0)
        {
            return result;
        }

        try
        {
            nint* factoryVtable = *(nint**)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)factoryVtable[12];
            for (uint i = 0; i < 32; i++)
            {
                nint adapter = 0;
                if (enumAdapters1(factory, i, &adapter) < 0 || adapter == 0)
                {
                    break;
                }

                try
                {
                    nint* adapterVtable = *(nint**)adapter;
                    var getDesc1 = (delegate* unmanaged[Stdcall]<nint, DxgiAdapterDesc1*, int>)adapterVtable[10];
                    DxgiAdapterDesc1 desc = default;
                    if (getDesc1(adapter, &desc) >= 0)
                    {
                        string name = new string(desc.Description);
                        bool software = IsSoftwareAdapter(desc.VendorId, name);
                        string? directX = detectDirectX && !software ? GpuFeatureLevelProbe.Detect(adapter) : null;
                        result.Add(new GpuAdapterDescriptor(
                            (int)i,
                            name,
                            desc.VendorId,
                            desc.DeviceId,
                            (long)desc.DedicatedVideoMemory,
                            (long)desc.SharedSystemMemory,
                            desc.LuidLowPart,
                            desc.LuidHighPart,
                            software,
                            directX,
                            desc.SubSysId,
                            desc.Revision));
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }

        return result;
    }

    /// <summary>Microsoft Basic Render Driver / WARP is a software rasterizer, not a physical GPU.</summary>
    internal static bool IsSoftwareAdapter(uint vendorId, string name) =>
        vendorId == 0x1414
        || name.Contains("Basic Render Driver", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Basic Display Adapter", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Hardware GPUs are shown by default; a software adapter is only kept as a fallback when no
    /// hardware GPU is present (e.g. headless VM / remote session), so the page is never blank.
    /// </summary>
    internal static IReadOnlyList<GpuAdapterDescriptor> SelectForDisplay(IReadOnlyList<GpuAdapterDescriptor> adapters)
    {
        var hardware = new List<GpuAdapterDescriptor>(adapters.Count);
        for (int i = 0; i < adapters.Count; i++)
        {
            if (!adapters[i].IsSoftware)
            {
                hardware.Add(adapters[i]);
            }
        }

        if (hardware.Count > 0)
        {
            return hardware;
        }

        return adapters;
    }

    private static void Release(nint comObject)
    {
        nint* vtable = *(nint**)comObject;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
        release(comObject);
    }
}
