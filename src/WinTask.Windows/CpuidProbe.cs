using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace WinTask.Windows;

internal sealed record CpuidInfo(
    string? Manufacturer,
    int? Family,
    int? Model,
    int? Stepping,
    string? Brand,
    IReadOnlyList<string> InstructionSets,
    bool VirtualizationSupported,
    bool HypervisorPresent);

/// <summary>CPUID feature detection (no registry/WMI) for the 25 documented instruction-set chips.</summary>
internal static class CpuidProbe
{
    public static CpuidInfo Read()
    {
        Architecture architecture = RuntimeInformation.ProcessArchitecture;
        if (architecture is not (Architecture.X64 or Architecture.X86) || !X86Base.IsSupported)
        {
            return new CpuidInfo(null, null, null, null, null, Array.Empty<string>(), false, false);
        }

        (int maxBasic, int ebx0, int ecx0, int edx0) = X86Base.CpuId(0, 0);
        string vendor = BuildVendor(ebx0, edx0, ecx0);
        string manufacturer = vendor switch
        {
            "GenuineIntel" => "Intel",
            "AuthenticAMD" => "AMD",
            "HygonGenuine" => "Hygon",
            _ => string.IsNullOrEmpty(vendor) ? "未知" : vendor,
        };

        int? family = null;
        int? model = null;
        int? stepping = null;
        bool vmxSupported = false;
        bool hypervisor = false;
        int maxLeaf = maxBasic;
        if (maxLeaf >= 1)
        {
            (int eax1, _, int ecx1, int edx1) = X86Base.CpuId(1, 0);
            stepping = eax1 & 0xF;
            int baseFamily = (eax1 >> 8) & 0xF;
            int baseModel = (eax1 >> 4) & 0xF;
            int extFamily = (eax1 >> 20) & 0xFF;
            int extModel = (eax1 >> 16) & 0xF;
            family = baseFamily == 0xF ? baseFamily + extFamily : baseFamily;
            model = baseFamily is 0x6 or 0xF ? (extModel << 4) + baseModel : baseModel;
            vmxSupported = (ecx1 & (1 << 5)) != 0;
            hypervisor = (ecx1 & (1 << 31)) != 0;
        }

        string? brand = null;
        (int maxExtLeaf, _, _, _) = X86Base.CpuId(unchecked((int)0x80000000), 0);
        if (unchecked((uint)maxExtLeaf) >= 0x80000004)
        {
            var bytes = new byte[48];
            for (int i = 0; i < 3; i++)
            {
                (int eax, int ebx, int ecx, int edx) = X86Base.CpuId(unchecked((int)(0x80000002 + (uint)i)), 0);
                WriteInt(bytes, i * 16, eax);
                WriteInt(bytes, i * 16 + 4, ebx);
                WriteInt(bytes, i * 16 + 8, ecx);
                WriteInt(bytes, i * 16 + 12, edx);
            }

            string text = Encoding.ASCII.GetString(bytes).TrimEnd('\0').Trim();
            brand = string.IsNullOrWhiteSpace(text) ? null : text;
        }

        var features = new List<string>(25);
        if (maxLeaf >= 1)
        {
            (_, _, int ecx1, int edx1) = X86Base.CpuId(1, 0);
            if ((edx1 & (1 << 25)) != 0)
            {
                features.Add("SSE");
            }

            if ((edx1 & (1 << 26)) != 0)
            {
                features.Add("SSE2");
            }

            if ((ecx1 & (1 << 0)) != 0)
            {
                features.Add("SSE3");
            }

            if ((ecx1 & (1 << 9)) != 0)
            {
                features.Add("SSSE3");
            }

            if ((ecx1 & (1 << 19)) != 0)
            {
                features.Add("SSE4.1");
            }

            if ((ecx1 & (1 << 20)) != 0)
            {
                features.Add("SSE4.2");
            }

            if ((ecx1 & (1 << 28)) != 0)
            {
                features.Add("AVX");
            }

            if ((ecx1 & (1 << 12)) != 0)
            {
                features.Add("FMA3");
            }

            if ((ecx1 & (1 << 25)) != 0)
            {
                features.Add("AES-NI");
            }

            if ((ecx1 & (1 << 22)) != 0)
            {
                features.Add("MOVBE");
            }

            if ((ecx1 & (1 << 23)) != 0)
            {
                features.Add("POPCNT");
            }

            if ((ecx1 & (1 << 30)) != 0)
            {
                features.Add("RDRAND");
            }

            if ((ecx1 & (1 << 29)) != 0)
            {
                features.Add("F16C");
            }
        }

        if (maxLeaf >= 7)
        {
            (_, int ebx7, _, _) = X86Base.CpuId(7, 0);
            if ((ebx7 & (1 << 5)) != 0)
            {
                features.Add("AVX2");
            }

            if ((ebx7 & (1 << 3)) != 0)
            {
                features.Add("BMI1");
            }

            if ((ebx7 & (1 << 8)) != 0)
            {
                features.Add("BMI2");
            }

            if ((ebx7 & (1 << 16)) != 0)
            {
                features.Add("AVX-512F");
            }

            if ((ebx7 & (1 << 17)) != 0)
            {
                features.Add("AVX-512DQ");
            }

            if ((ebx7 & (1 << 30)) != 0)
            {
                features.Add("AVX-512BW");
            }

            if ((ebx7 & (1 << 31)) != 0)
            {
                features.Add("AVX-512VL");
            }

            if ((ebx7 & (1 << 29)) != 0)
            {
                features.Add("SHA");
            }

            if ((ebx7 & (1 << 19)) != 0)
            {
                features.Add("ADX");
            }

            if ((ebx7 & (1 << 18)) != 0)
            {
                features.Add("RDSEED");
            }
        }

        if (unchecked((uint)maxExtLeaf) >= 0x80000001)
        {
            (_, _, int ecxExt, _) = X86Base.CpuId(unchecked((int)0x80000001), 0);
            if ((ecxExt & (1 << 6)) != 0)
            {
                features.Add("SSE4A");
            }

            if ((ecxExt & (1 << 5)) != 0)
            {
                features.Add("LZCNT");
            }
        }

        // Keep the documented 25-chip order stable.
        string[] canonical =
        [
            "SSE", "SSE2", "SSE3", "SSSE3", "SSE4.1", "SSE4.2", "SSE4A", "AVX", "AVX2",
            "AVX-512F", "AVX-512DQ", "AVX-512BW", "AVX-512VL", "FMA3", "AES-NI", "SHA",
            "BMI1", "BMI2", "POPCNT", "LZCNT", "MOVBE", "RDRAND", "RDSEED", "ADX", "F16C",
        ];
        var ordered = new List<string>(canonical.Length);
        foreach (string name in canonical)
        {
            if (features.Contains(name))
            {
                ordered.Add(name);
            }
        }

        return new CpuidInfo(manufacturer, family, model, stepping, brand, ordered, vmxSupported, hypervisor);
    }

    private static string BuildVendor(int ebx, int edx, int ecx)
    {
        Span<byte> bytes = stackalloc byte[12];
        WriteInt(bytes, 0, ebx);
        WriteInt(bytes, 4, edx);
        WriteInt(bytes, 8, ecx);
        return Encoding.ASCII.GetString(bytes).TrimEnd('\0');
    }

    private static void WriteInt(Span<byte> buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }
}
