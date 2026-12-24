using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>
/// Reads WDDM adapter performance data through D3DKMTQueryAdapterInfo (temperature, memory clock,
/// engine node clock). Standard-permission API used by Task Manager; failures degrade to null.
/// </summary>
internal static unsafe class GpuPerfProbe
{
    private const int AdapterPerfData = 62;
    private const int NodePerfData = 61;

    public static uint OpenAdapter(uint luidLow, int luidHigh)
    {
        var open = new D3dkmtOpenAdapterFromLuid { LuidLowPart = luidLow, LuidHighPart = luidHigh };
        return NativeMethods.D3DKMTOpenAdapterFromLuid(ref open) >= 0 ? open.Adapter : 0;
    }

    public static void CloseAdapter(uint adapter)
    {
        if (adapter == 0)
        {
            return;
        }

        uint handle = adapter;
        NativeMethods.D3DKMTCloseAdapter(ref handle);
    }

    public static bool TryRead(uint adapter, out double? temperatureCelsius, out double? memoryClockMhz, out double? coreClockMhz)
    {
        temperatureCelsius = null;
        memoryClockMhz = null;
        coreClockMhz = null;
        if (adapter == 0)
        {
            return false;
        }

        bool any = false;
        var perf = default(D3dkmtAdapterPerfData);
        var query = new D3dkmtQueryAdapterInfo
        {
            Adapter = adapter,
            Type = AdapterPerfData,
            PrivateDriverData = (nint)(&perf),
            PrivateDriverDataSize = (uint)sizeof(D3dkmtAdapterPerfData),
        };
        if (NativeMethods.D3DKMTQueryAdapterInfo(ref query) >= 0)
        {
            // Deci-Celsius, 0 means the driver did not report a reading.
            if (perf.Temperature is > 0 and <= 2000)
            {
                temperatureCelsius = perf.Temperature / 10d;
                any = true;
            }

            if (perf.MemoryFrequency > 0)
            {
                memoryClockMhz = perf.MemoryFrequency / 1_000_000d;
                any = true;
            }
        }

        var node = default(D3dkmtNodePerfData);
        node.NodeOrdinal = 0;
        node.PhysicalAdapterIndex = 0;
        var nodeQuery = new D3dkmtQueryAdapterInfo
        {
            Adapter = adapter,
            Type = NodePerfData,
            PrivateDriverData = (nint)(&node),
            PrivateDriverDataSize = (uint)sizeof(D3dkmtNodePerfData),
        };
        if (NativeMethods.D3DKMTQueryAdapterInfo(ref nodeQuery) >= 0 && node.Frequency > 0)
        {
            coreClockMhz = node.Frequency / 1_000_000d;
            any = true;
        }

        return any;
    }
}
