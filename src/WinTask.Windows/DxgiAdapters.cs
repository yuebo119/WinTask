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
    int LuidHighPart);

/// <summary>Enumerates display adapters through DXGI 1.1 using raw vtable calls (AOT-safe, no COM marshalling).</summary>
internal static unsafe class DxgiAdapters
{
    public static IReadOnlyList<GpuAdapterDescriptor> Enumerate()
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
                        result.Add(new GpuAdapterDescriptor(
                            (int)i,
                            name,
                            desc.VendorId,
                            desc.DeviceId,
                            (long)desc.DedicatedVideoMemory,
                            (long)desc.SharedSystemMemory,
                            desc.LuidLowPart,
                            desc.LuidHighPart));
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

    private static void Release(nint comObject)
    {
        nint* vtable = *(nint**)comObject;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
        release(comObject);
    }
}
