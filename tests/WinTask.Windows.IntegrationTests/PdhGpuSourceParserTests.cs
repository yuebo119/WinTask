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
            out int engineStart,
            out int engineLength);

        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(1234u);
        await Assert.That(luidHigh).IsEqualTo(0u);
        await Assert.That(luidLow).IsEqualTo(0xBEEFu);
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
            out int engineStart,
            out int engineLength);

        await Assert.That(parsed).IsTrue();
        await Assert.That(pid).IsEqualTo(0u);
        await Assert.That(luidHigh).IsEqualTo(1u);
        await Assert.That(luidLow).IsEqualTo(0x00012345u);
        await Assert.That(name.AsSpan(engineStart, engineLength).ToString()).IsEqualTo("VideoDecode");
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
            out _)).IsFalse();
        await Assert.That(PdhGpuSource.TryParsePidAndLuid("_Total", out _, out _, out _)).IsFalse();
        await Assert.That(PdhGpuSource.TryParseLuidInstance("luid_nothex_0x1", out _, out _)).IsFalse();
    }
}
