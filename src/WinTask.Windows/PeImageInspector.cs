using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace WinTask.Windows;

/// <summary>
/// Reads the PE machine type and .NET CorFlags from an executable file. Used only as a
/// background fallback for access-protected processes when the live IsWow64Process2 probe
/// cannot open a handle; the live process query remains authoritative when available.
/// </summary>
internal static class PeImageInspector
{
    private const int MaxCacheEntries = 512;
    private const ushort MachineI386 = 0x014c;
    private const ushort MachineArmNt = 0x01c4;
    private const ushort MachineIa64 = 0x0200;
    private const ushort MachineAmd64 = 0x8664;
    private const ushort MachineArm64 = 0xaa64;
    private const ushort OptionalHeaderPe32 = 0x010b;
    private const uint CorIlOnly = 0x00000001;
    private const uint Cor32BitRequired = 0x00000002;
    private const uint Cor32BitPreferred = 0x00020000;
    private const int CliDirectoryIndex = 14;
    private const int MaxOptionalHeaderSize = 1024;
    private const int MaxSectionCount = 96;
    private static readonly Lock s_gate = new();
    private static readonly Dictionary<string, bool?> s_cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns true for a 32-bit PE image, false for a definitively 64-bit image, or null when unknown.</summary>
    internal static bool? TryReadIs32Bit(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string key = path.Trim();
        lock (s_gate)
        {
            if (s_cache.TryGetValue(key, out bool? cached))
            {
                return cached;
            }
        }

        bool? result = ReadIs32Bit(key);
        lock (s_gate)
        {
            if (s_cache.Count >= MaxCacheEntries && !s_cache.ContainsKey(key))
            {
                s_cache.Clear();
            }

            s_cache[key] = result;
        }

        return result;
    }

    private static bool? ReadIs32Bit(string path)
    {
        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                FileOptions.RandomAccess);

            Span<byte> dosHeader = stackalloc byte[64];
            if (!TryReadAt(stream, 0, dosHeader) || dosHeader[0] != (byte)'M' || dosHeader[1] != (byte)'Z')
            {
                return null;
            }

            int peOffset = BinaryPrimitives.ReadInt32LittleEndian(dosHeader[0x3c..]);
            if (peOffset < 64)
            {
                return null;
            }

            Span<byte> peHeader = stackalloc byte[24];
            if (!TryReadAt(stream, peOffset, peHeader)
                || peHeader[0] != (byte)'P' || peHeader[1] != (byte)'E' || peHeader[2] != 0 || peHeader[3] != 0)
            {
                return null;
            }

            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(peHeader[4..]);
            if (machine is MachineAmd64 or MachineArm64 or MachineIa64)
            {
                return false;
            }

            if (machine is not (MachineI386 or MachineArmNt))
            {
                return null;
            }

            ushort sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(peHeader[6..]);
            ushort optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(peHeader[20..]);
            if (sectionCount == 0 || sectionCount > MaxSectionCount || optionalSize < 2 || optionalSize > MaxOptionalHeaderSize)
            {
                return null;
            }

            long optionalOffset = (long)peOffset + 24;
            Span<byte> optionalHeader = stackalloc byte[optionalSize];
            if (!TryReadAt(stream, optionalOffset, optionalHeader))
            {
                return null;
            }

            ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(optionalHeader);
            if (magic != OptionalHeaderPe32)
            {
                return null;
            }

            const int directoryCountOffset = 92;
            if (optionalSize < directoryCountOffset + 4)
            {
                return null;
            }

            uint directoryCount = BinaryPrimitives.ReadUInt32LittleEndian(optionalHeader[directoryCountOffset..]);
            const int dataDirectoryStart = 96;
            int cliDirectoryOffset = dataDirectoryStart + (CliDirectoryIndex * 8);
            if (directoryCount <= CliDirectoryIndex)
            {
                return true;
            }

            if (optionalSize < cliDirectoryOffset + 8)
            {
                return null;
            }

            uint cliRva = BinaryPrimitives.ReadUInt32LittleEndian(optionalHeader[cliDirectoryOffset..]);
            uint cliSize = BinaryPrimitives.ReadUInt32LittleEndian(optionalHeader[(cliDirectoryOffset + 4)..]);
            if (cliRva == 0 || cliSize == 0)
            {
                return true;
            }

            long sectionTableOffset = optionalOffset + optionalSize;
            Span<byte> section = stackalloc byte[40];
            Span<byte> cliHeader = stackalloc byte[24];
            for (int i = 0; i < sectionCount; i++)
            {
                if (!TryReadAt(stream, sectionTableOffset + ((long)i * 40), section))
                {
                    return null;
                }

                uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(section[8..]);
                uint virtualAddress = BinaryPrimitives.ReadUInt32LittleEndian(section[12..]);
                uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(section[16..]);
                uint rawPointer = BinaryPrimitives.ReadUInt32LittleEndian(section[20..]);
                uint extent = Math.Max(virtualSize, rawSize);
                if (cliRva < virtualAddress || (ulong)cliRva >= (ulong)virtualAddress + extent)
                {
                    continue;
                }

                uint delta = cliRva - virtualAddress;
                if (delta > rawSize || rawSize - delta < 24)
                {
                    return null;
                }

                if (!TryReadAt(stream, (long)rawPointer + delta, cliHeader))
                {
                    return null;
                }

                uint corFlags = BinaryPrimitives.ReadUInt32LittleEndian(cliHeader[16..]);
                if ((corFlags & CorIlOnly) == 0)
                {
                    return true;
                }

                if ((corFlags & (Cor32BitRequired | Cor32BitPreferred)) != 0)
                {
                    return true;
                }

                // IL-only AnyCPU chooses its architecture at runtime; do not guess.
                return null;
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static bool TryReadAt(FileStream stream, long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset > stream.Length || buffer.Length > stream.Length - offset)
        {
            return false;
        }

        stream.Position = offset;
        int total = 0;
        while (total < buffer.Length)
        {
            int read = stream.Read(buffer[total..]);
            if (read <= 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
