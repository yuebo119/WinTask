using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal interface IPdhCounterVisitor
{
    void Visit(ReadOnlySpan<char> name, double value);
}

/// <summary>Shared PDH formatted-array reader (English counter names, double values).</summary>
internal static unsafe class PdhUtil
{
    public const uint FormatDouble = 0x00000200;
    public const uint MoreData = 0x800007D2;

    /// <summary>
    /// Streams valid formatted counter array items as UTF-16 spans without allocating per-item
    /// strings or an intermediate list; callers parse the instance name directly.
    /// </summary>
    public static bool VisitArray<TVisitor>(nint counter, ref byte[]? scratch, ref TVisitor visitor)
        where TVisitor : struct, IPdhCounterVisitor
    {
        if (counter == 0)
        {
            return false;
        }

        uint bufferSize = 0;
        uint itemCount = 0;
        uint status = NativeMethods.PdhGetFormattedCounterArrayW(counter, FormatDouble, ref bufferSize, ref itemCount, 0);
        if (status != MoreData || bufferSize == 0 || bufferSize > 8 * 1024 * 1024)
        {
            return false;
        }

        if (scratch is null || scratch.Length < bufferSize)
        {
            scratch = new byte[bufferSize];
        }

        fixed (byte* ptr = scratch)
        {
            status = NativeMethods.PdhGetFormattedCounterArrayW(counter, FormatDouble, ref bufferSize, ref itemCount, (nint)ptr);
            if (status != 0)
            {
                return false;
            }

            var items = (PdhFmtCounterValueItem*)ptr;
            for (uint i = 0; i < itemCount; i++)
            {
                if (items[i].Value.CStatus != 0 || items[i].Name == 0 || !double.IsFinite(items[i].Value.DoubleValue))
                {
                    continue;
                }

                ReadOnlySpan<char> name = NameSpan(items[i].Name);
                if (!name.IsEmpty)
                {
                    visitor.Visit(name, items[i].Value.DoubleValue);
                }
            }

            return true;
        }
    }

    private static ReadOnlySpan<char> NameSpan(nint name)
    {
        char* pointer = (char*)name;
        int length = 0;
        while (pointer[length] != '\0')
        {
            length++;
        }

        return new ReadOnlySpan<char>(pointer, length);
    }

    public static List<(string Name, double Value)> ReadArray(nint counter, ref byte[]? scratch)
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

        if (scratch is null || scratch.Length < bufferSize)
        {
            scratch = new byte[bufferSize];
        }

        fixed (byte* ptr = scratch)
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

        return result;
    }
}
