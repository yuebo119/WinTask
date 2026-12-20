using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

internal sealed class SmbiosStructure
{
    public SmbiosStructure(byte type, int handle, byte[] data, List<string> strings)
    {
        Type = type;
        Handle = handle;
        Data = data;
        Strings = strings;
    }

    public byte Type { get; }

    public int Handle { get; }

    public byte[] Data { get; }

    public List<string> Strings { get; }

    public byte Byte(int offset) => offset >= 0 && offset < Data.Length ? Data[offset] : (byte)0;

    public ushort Word(int offset) => offset >= 0 && offset + 1 < Data.Length
        ? BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(offset, 2))
        : (ushort)0;

    public uint Dword(int offset) => offset >= 0 && offset + 3 < Data.Length
        ? BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(offset, 4))
        : 0u;

    public long Qword(int offset) => offset >= 0 && offset + 7 < Data.Length
        ? BinaryPrimitives.ReadInt64LittleEndian(Data.AsSpan(offset, 8))
        : 0L;

    public string? String(int fieldIndex) =>
        fieldIndex >= 1 && fieldIndex <= Strings.Count ? Strings[fieldIndex - 1] : null;
}

/// <summary>Raw SMBIOS table reader via GetSystemFirmwareTable('RSMB').</summary>
internal static unsafe class SmbiosParser
{
    private const uint RawSmbiosProvider = 0x52534D42; // 'RSMB'

    public static List<SmbiosStructure>? ReadStructures()
    {
        uint size = (uint)NativeMethods.GetSystemFirmwareTable(RawSmbiosProvider, 0, null, 0);
        if (size < 8 || size > 4 * 1024 * 1024)
        {
            return null;
        }

        byte[] raw = new byte[size];
        fixed (byte* ptr = raw)
        {
            if (NativeMethods.GetSystemFirmwareTable(RawSmbiosProvider, 0, ptr, size) != size)
            {
                return null;
            }
        }

        return Parse(raw);
    }

    internal static List<SmbiosStructure>? Parse(byte[] raw)
    {
        if (raw.Length < 8)
        {
            return null;
        }

        int tableLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4, 4));
        int start = 8;
        int end = Math.Min(raw.Length, start + tableLength);
        var result = new List<SmbiosStructure>();
        int position = start;
        while (position + 4 <= end)
        {
            byte type = raw[position];
            int length = raw[position + 1];
            if (length < 4 || position + length > end)
            {
                break;
            }

            byte[] data = new byte[length];
            Array.Copy(raw, position, data, 0, length);
            int handle = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2, 2));

            var strings = new List<string>();
            int cursor = position + length;
            if (cursor + 1 < end && raw[cursor] == 0 && raw[cursor + 1] == 0)
            {
                cursor += 2;
            }
            else
            {
                while (cursor < end)
                {
                    int stringStart = cursor;
                    while (cursor < end && raw[cursor] != 0)
                    {
                        cursor++;
                    }

                    if (cursor >= end)
                    {
                        break;
                    }

                    strings.Add(Encoding.UTF8.GetString(raw, stringStart, cursor - stringStart));
                    cursor++;
                    if (cursor < end && raw[cursor] == 0)
                    {
                        cursor++;
                        break;
                    }
                }
            }

            result.Add(new SmbiosStructure(type, handle, data, strings));
            if (cursor <= position)
            {
                break;
            }

            position = cursor;
        }

        return result;
    }
}
