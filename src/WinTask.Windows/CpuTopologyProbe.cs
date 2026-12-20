using System;
using System.Threading;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed record CpuTopology(
    int LogicalProcessors,
    int PhysicalCores,
    int? PerformanceCores,
    int? EfficiencyCores,
    long? L1CacheBytes,
    long? L2CacheBytes,
    long? L3CacheBytes,
    int? NumaNodes);

/// <summary>Reads processor topology and cache sizes through GetLogicalProcessorInformationEx.</summary>
internal static unsafe class CpuTopologyProbe
{
    private static readonly Lock s_gate = new();
    private static CpuTopology? s_cached;

    public static CpuTopology Get()
    {
        CpuTopology? cached = Volatile.Read(ref s_cached);
        if (cached is not null)
        {
            return cached;
        }

        lock (s_gate)
        {
            return s_cached ??= Query();
        }
    }

    private static CpuTopology Query()
    {
        int physicalCores = 0;
        int performanceCores = 0;
        int efficiencyCores = 0;
        int logical = Environment.ProcessorCount;
        long? l1 = null;
        long? l2 = null;
        long? l3 = null;

        ReadRelation(0, (byte* data, int length) =>
        {
            if (length < 2)
            {
                return;
            }

            physicalCores++;
            byte efficiencyClass = data[1];
            if (efficiencyClass == 0)
            {
                performanceCores++;
            }
            else
            {
                efficiencyCores++;
            }
        });

        if (physicalCores == 0)
        {
            physicalCores = logical;
        }

        bool hasHybrid = efficiencyCores > 0;

        ReadRelation(2, (byte* data, int length) =>
        {
            if (length < 12)
            {
                return;
            }

            byte level = data[0];
            uint cacheSize = *(uint*)(data + 4);
            long bytes = cacheSize;
            switch (level)
            {
                case 1:
                    l1 = (l1 ?? 0) + bytes;
                    break;
                case 2:
                    l2 = (l2 ?? 0) + bytes;
                    break;
                case 3:
                    l3 = (l3 ?? 0) + bytes;
                    break;
            }
        });

        int? numa = null;
        if (NativeMethods.GetNumaHighestNodeNumber(out uint highest) != 0 && highest < 64)
        {
            numa = (int)highest + 1;
        }

        return new CpuTopology(
            logical,
            physicalCores,
            hasHybrid ? performanceCores : null,
            hasHybrid ? efficiencyCores : null,
            l1,
            l2,
            l3,
            numa);
    }

    private delegate void RelationVisitor(byte* data, int length);

    private static void ReadRelation(int relationshipType, RelationVisitor visitor)
    {
        uint length = 0;
        NativeMethods.GetLogicalProcessorInformationEx(relationshipType, null, ref length);
        if (length == 0 || length > 16 * 1024 * 1024)
        {
            return;
        }

        byte[] buffer = new byte[length];
        fixed (byte* ptr = buffer)
        {
            if (NativeMethods.GetLogicalProcessorInformationEx(relationshipType, ptr, ref length) == 0)
            {
                return;
            }

            int offset = 0;
            while (offset + 8 <= length)
            {
                uint relationship = *(uint*)(ptr + offset);
                uint size = *(uint*)(ptr + offset + 4);
                if (relationship == (uint)relationshipType && size >= 8 && offset + (int)size <= length)
                {
                    visitor(ptr + offset + 8, (int)size - 8);
                }

                if (size < 8)
                {
                    break;
                }

                offset += (int)size;
            }
        }
    }
}
