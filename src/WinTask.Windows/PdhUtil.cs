using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>Shared PDH formatted-array reader (English counter names, double values).</summary>
internal static unsafe class PdhUtil
{
    public const uint FormatDouble = 0x00000200;
    public const uint MoreData = 0x800007D2;

    public static List<(string Name, double Value)> ReadArray(nint counter)
    {
        var result = new List<(string, double)>();
        if (counter == 0)
        {
            return result;
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        uint status = NativeMethods.PdhGetFormattedCounterArrayW(counter, FormatDouble, ref bufferSize, ref itemCount, 0);
        if (status != MoreData || bufferSize == 0 || bufferSize > 8 * 1024 * 1024)
        {
            return result;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent((int)bufferSize);
        try
        {
            fixed (byte* ptr = buffer)
            {
                status = NativeMethods.PdhGetFormattedCounterArrayW(counter, FormatDouble, ref bufferSize, ref itemCount, (nint)ptr);
                if (status != 0)
                {
                    return result;
                }

                var items = (PdhFmtCounterValueItem*)ptr;
                for (uint i = 0; i < itemCount; i++)
                {
                    if (items[i].Value.CStatus != 0 || items[i].Name == 0)
                    {
                        continue;
                    }

                    string? name = Marshal.PtrToStringUni(items[i].Name);
                    if (!string.IsNullOrEmpty(name) && double.IsFinite(items[i].Value.DoubleValue))
                    {
                        result.Add((name, items[i].Value.DoubleValue));
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return result;
    }
}
