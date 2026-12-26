using System;
using System.Threading.Tasks;

namespace WinTask.Windows.IntegrationTests;

public sealed class PdhGpuSourceParserTests
{
    [Test]
    public async Task Engine_instance_names_parse_without_allocating_tokens()
    {
        const string name = "pid_1234_luid_0x00000000_0x0000BEEF_phys_0_eng_0_engtype_3D";

        bool parsed = PdhGpuSource.TryParseEngineInstance(
            name,
            out uint pid,
            out uint luidHigh,
            out uint luidLow,
            out uint engineOrdinal,
            out int engineStart,
            out int engineLength);

        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(1234u);
        await Assert.That(luidHigh).IsEqualTo(0u);
        await Assert.That(luidLow).IsEqualTo(0xBEEFu);
        await Assert.That(engineOrdinal).IsEqualTo(0u);
        await Assert.That(name.AsSpan(engineStart, engineLength).ToString()).IsEqualTo("3D");
    }

    [Test]
    public async Task Engine_instance_names_parse_hex_luid_and_video_engine()
    {
        const string name = "pid_0_luid_0x00000001_0x00012345_phys_1_eng_2_engtype_VideoDecode";

        bool parsed = PdhGpuSource.TryParseEngineInstance(
            name,
            out uint pid,
            out uint luidHigh,
            out uint luidLow,
            out uint engineOrdinal,
            out int engineStart,
            out int engineLength);

        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(0u);
        await Assert.That(luidHigh).IsEqualTo(1u);
        await Assert.That(luidLow).IsEqualTo(0x00012345u);
        await Assert.That(engineOrdinal).IsEqualTo(2u);
        await Assert.That(name.AsSpan(engineStart, engineLength).ToString()).IsEqualTo("VideoDecode");
    }

    [Test]
    public async Task Engine_instance_names_parse_phys_ordinal_and_default_missing_phys()
    {
        const string withPhys = "pid_7_luid_0x00000001_0x00012345_phys_1_eng_2_engtype_Copy";
        bool parsed = PdhGpuSource.TryParseEngineInstance(
            withPhys,
            out uint pid,
            out uint high,
            out uint low,
            out uint physOrdinal,
            out uint engineOrdinal,
            out int engineStart,
            out int engineLength);
        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(7u);
        await Assert.That(high).IsEqualTo(1u);
        await Assert.That(low).IsEqualTo(0x00012345u);
        await Assert.That(physOrdinal).IsEqualTo(1u);
        await Assert.That(engineOrdinal).IsEqualTo(2u);
        await Assert.That(withPhys.AsSpan(engineStart, engineLength).ToString()).IsEqualTo("Copy");

        const string withoutPhys = "pid_8_luid_0x00000000_0x0000BEEF_eng_0_engtype_3D";
        bool parsedWithoutPhys = PdhGpuSource.TryParseEngineInstance(
            withoutPhys,
            out _,
            out _,
            out _,
            out uint defaultPhys,
            out _,
            out _,
            out _);
        await Assert.That(parsedWithoutPhys).IsTrue();
        await Assert.That(defaultPhys).IsEqualTo(0u);

        const string malformedPhys = "pid_9_luid_0x00000000_0x0000BEEF_phys_x_eng_0_engtype_3D";
        bool parsedMalformed = PdhGpuSource.TryParseEngineInstance(
            malformedPhys,
            out _,
            out _,
            out _,
            out _,
            out _,
            out _,
            out _);
        await Assert.That(parsedMalformed).IsFalse().Because("invalid phys ordinal must reject the instance rather than silently defaulting");
    }

    [Test]
    public async Task Engine_type_tokens_keep_embedded_underscores()
    {
        const string name = "pid_42_luid_0x00000000_0x0000ff33_phys_0_eng_7_engtype_jpeg_decode_0";

        bool parsed = PdhGpuSource.TryParseEngineInstance(
            name,
            out uint pid,
            out uint luidHigh,
            out uint luidLow,
            out uint engineOrdinal,
            out int engineStart,
            out int engineLength);

        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(42u);
        await Assert.That(luidHigh).IsEqualTo(0u);
        await Assert.That(luidLow).IsEqualTo(0xFF33u);
        await Assert.That(engineOrdinal).IsEqualTo(7u);
        await Assert.That(name.AsSpan(engineStart, engineLength).ToString()).IsEqualTo("jpeg_decode_0");
    }

    [Test]
    public async Task Process_and_adapter_memory_instance_names_parse()
    {
        bool processParsed = PdhGpuSource.TryParsePidAndLuid(
            "pid_4321_luid_0x00000000_0x00001234_phys_0",
            out uint pid,
            out uint processHigh,
            out uint processLow);
        await Assert.That(processParsed).IsTrue();
        await Assert.That(pid).IsEqualTo(4321u);
        await Assert.That(processHigh).IsEqualTo(0u);
        await Assert.That(processLow).IsEqualTo(0x1234u);

        bool adapterParsed = PdhGpuSource.TryParseLuidInstance(
            "luid_0x00000002_0x0000ABCD_phys_0",
            out uint adapterHigh,
            out uint adapterLow);
        await Assert.That(adapterParsed).IsTrue();
        await Assert.That(adapterHigh).IsEqualTo(2u);
        await Assert.That(adapterLow).IsEqualTo(0xABCDu);
    }

    [Test]
    public async Task Malformed_instance_names_are_rejected()
    {
        await Assert.That(PdhGpuSource.TryParseEngineInstance(
            "pid_1234_luid_0x00000000_0x0000BEEF_engtype_",
            out _,
            out _,
            out _,
            out _,
            out _,
            out _)).IsFalse();
        await Assert.That(PdhGpuSource.TryParsePidAndLuid("_Total", out _, out _, out _)).IsFalse();
        await Assert.That(PdhGpuSource.TryParseLuidInstance("luid_nothex_0x1", out _, out _)).IsFalse();
    }

    [Test]
    public async Task Engine_type_names_are_normalized_to_task_manager_labels()
    {
        await Assert.That(PdhGpuSource.NormalizeEngineType("compute 0")).IsEqualTo("Compute 0");
        await Assert.That(PdhGpuSource.NormalizeEngineType("compute 1")).IsEqualTo("Compute 1");
        await Assert.That(PdhGpuSource.NormalizeEngineType("timer 0")).IsEqualTo("Timer 0");
        await Assert.That(PdhGpuSource.NormalizeEngineType("security_1")).IsEqualTo("Security 1");
        await Assert.That(PdhGpuSource.NormalizeEngineType("high priority compute")).IsEqualTo("High Priority Compute");
        await Assert.That(PdhGpuSource.NormalizeEngineType("high priority 3d")).IsEqualTo("High Priority 3D");
        await Assert.That(PdhGpuSource.NormalizeEngineType("video jpeg 0")).IsEqualTo("Video JPEG 0");
        await Assert.That(PdhGpuSource.NormalizeEngineType("video decode 1")).IsEqualTo("Video Decode 1");
        await Assert.That(PdhGpuSource.NormalizeEngineType("video codec 0")).IsEqualTo("Video Codec 0");
        await Assert.That(PdhGpuSource.NormalizeEngineType("videodecode")).IsEqualTo("Video Decode");
        await Assert.That(PdhGpuSource.NormalizeEngineType("ofa_0")).IsEqualTo("OFA 0");
        await Assert.That(PdhGpuSource.NormalizeEngineType("vr")).IsEqualTo("VR");
    }

    [Test]
    public async Task Pci_location_strings_parse_bus_device_function()
    {
        (int? bus, int? device, int? function) = HardwareInfoSource.ParsePciLocation(
            "@System32\\drivers\\pci.sys,#65536;PCI bus %1, device %2, function %3;(5,0,0)");
        await Assert.That(bus).IsEqualTo(5);
        await Assert.That(device).IsEqualTo(0);
        await Assert.That(function).IsEqualTo(0);
        (bus, device, function) = HardwareInfoSource.ParsePciLocation("PCI bus 1, device 2, function 3");
        await Assert.That(bus).IsNull();
        await Assert.That(device).IsNull();
        await Assert.That(function).IsNull();
    }
}
