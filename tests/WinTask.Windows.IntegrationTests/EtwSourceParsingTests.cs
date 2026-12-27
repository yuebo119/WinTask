using System;
using System.Buffers.Binary;
using System.Text;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class EtwSourceParsingTests
{
    [Test]
    public async Task Event_header_reads_version_as_single_byte_and_preserves_timestamp_and_length()
    {
        byte[] record = new byte[112];
        BinaryPrimitives.WriteInt64LittleEndian(record.AsSpan(16, 8), 123_456_789L);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(40, 2), 2);
        record[42] = 3;      // EVENT_DESCRIPTOR.Version
        record[43] = 0xAB;   // Channel must not bleed into the version
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(86, 2), 96);

        await Assert.That(EtwProcessLifecycleSource.TryReadEventHeader(record, out ushort lifecycleId, out byte lifecycleVersion, out ushort lifecycleLength, out long timestamp)).IsTrue();
        await Assert.That(lifecycleId).IsEqualTo((ushort)2);
        await Assert.That(lifecycleVersion).IsEqualTo((byte)3);
        await Assert.That(lifecycleLength).IsEqualTo((ushort)96);
        await Assert.That(timestamp).IsEqualTo(123_456_789L);

        await Assert.That(EtwNetworkSource.TryReadEventHeader(record, out ushort networkId, out byte networkVersion, out ushort networkLength)).IsTrue();
        await Assert.That(networkId).IsEqualTo((ushort)2);
        await Assert.That(networkVersion).IsEqualTo((byte)3);
        await Assert.That(networkLength).IsEqualTo((ushort)96);
    }

    [Test]
    public async Task Process_start_v0_v1_v2_payloads_parse_prefix_and_unicode_image()
    {
        string image = @"C:\Windows\System32\notepad.exe";
        byte[] v0 = new byte[20 + Encoding.Unicode.GetByteCount(image) + 2];
        WriteStartPrefix(v0, pid: 1234, createTime: 133_000_000_000_000_000L, parentPid: 42);
        WriteUnicodeNullTerminated(v0, 20, image);
        await AssertStartParsed(v0, version: 0, pid: 1234, createTime: 133_000_000_000_000_000L, parentPid: 42, image);

        byte[] v1 = new byte[24 + Encoding.Unicode.GetByteCount(image) + 2];
        WriteStartPrefix(v1, 1234, 133_000_000_000_000_000L, 42);
        BinaryPrimitives.WriteUInt32LittleEndian(v1.AsSpan(20, 4), 7);
        WriteUnicodeNullTerminated(v1, 24, image);
        await AssertStartParsed(v1, version: 1, pid: 1234, createTime: 133_000_000_000_000_000L, parentPid: 42, image);

        byte[] v2 = new byte[24 + Encoding.Unicode.GetByteCount(image) + 2 + 16];
        WriteStartPrefix(v2, 1234, 133_000_000_000_000_000L, 42);
        WriteUnicodeNullTerminated(v2, 24, image);
        // v2 appends ImageChecksum/TimeDateStamp and package strings after ImageName.
        int trailing = 24 + Encoding.Unicode.GetByteCount(image) + 2;
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(trailing, 4), 0x11223344);
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(trailing + 4, 4), 0x55667788);
        await AssertStartParsed(v2, version: 2, pid: 1234, createTime: 133_000_000_000_000_000L, parentPid: 42, image);
    }

    [Test]
    public async Task Process_start_v3_and_v4_payloads_use_sequence_fields_and_sid_then_image()
    {
        string image = @"C:\Program Files\App\app.exe";
        for (byte version = 3; version <= 4; version++)
        {
            byte[] payload = new byte[60 + Encoding.Unicode.GetByteCount(image) + 2];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 4321);
            BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(4, 8), 99);
            BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(12, 8), 133_111_222_333_444_555L);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 777);
            BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(24, 8), 88);
            payload[48] = 1; // SID revision
            payload[49] = 1; // one sub-authority -> 8 + 4 bytes
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(56, 4), 0x1000);
            WriteUnicodeNullTerminated(payload, 60, image);

            await AssertStartParsed(
                payload,
                version,
                pid: 4321,
                createTime: 133_111_222_333_444_555L,
                parentPid: 777,
                image);
        }
    }

    [Test]
    public async Task Process_start_short_or_malformed_payloads_are_rejected()
    {
        foreach (byte version in new byte[] { 0, 1, 2 })
        {
            await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(1, version, new byte[19], out _, out _, out _, out _, out _)).IsFalse();
        }

        foreach (byte version in new byte[] { 3, 4 })
        {
            byte[] truncated = new byte[55];
            await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(1, version, truncated, out _, out _, out _, out _, out _)).IsFalse();

            byte[] hugeSid = new byte[80];
            hugeSid[48] = 1;
            hugeSid[49] = 200;
            await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(1, version, hugeSid, out _, out _, out _, out _, out _)).IsFalse();
        }

        byte[] missingTerminator = new byte[24];
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(1, 1, missingTerminator, out _, out _, out _, out _, out _)).IsFalse();

        byte[] unknownVersion = new byte[64];
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(1, 5, unknownVersion, out _, out _, out _, out _, out _)).IsFalse();
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(2, 3, new byte[96], out _, out _, out _, out _, out _)).IsFalse();
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(9, 0, new byte[96], out _, out _, out _, out _, out _)).IsFalse();
    }

    [Test]
    public async Task Process_stop_v0_v1_v2_payloads_use_version_specific_offsets()
    {
        string image = "app.exe";
        byte[] v0 = new byte[48 + image.Length + 1];
        BinaryPrimitives.WriteUInt32LittleEndian(v0.AsSpan(0, 4), 100);
        BinaryPrimitives.WriteInt64LittleEndian(v0.AsSpan(4, 8), 111);
        WriteAnsiNullTerminated(v0, 48, image);
        await AssertStopParsed(v0, version: 0, pid: 100, createTime: 111, image);

        byte[] v1 = new byte[76 + image.Length + 1];
        BinaryPrimitives.WriteUInt32LittleEndian(v1.AsSpan(0, 4), 200);
        BinaryPrimitives.WriteInt64LittleEndian(v1.AsSpan(4, 8), 222);
        // v1 inserts CPUCycleCount and IO counters between CommitPeak and ImageName.
        Array.Fill(v1, (byte)0xFF, 48, 28);
        WriteAnsiNullTerminated(v1, 76, image);
        await AssertStopParsed(v1, version: 1, pid: 200, createTime: 222, image);

        byte[] v2 = new byte[84 + image.Length + 1];
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(0, 4), 300);
        BinaryPrimitives.WriteInt64LittleEndian(v2.AsSpan(4, 8), 999_999);
        BinaryPrimitives.WriteInt64LittleEndian(v2.AsSpan(12, 8), 333);
        WriteAnsiNullTerminated(v2, 84, image);
        await AssertStopParsed(v2, version: 2, pid: 300, createTime: 333, image);
    }

    [Test]
    public async Task Process_stop_short_payloads_are_rejected()
    {
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(2, 0, new byte[47], out _, out _, out _, out _, out _)).IsFalse();
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(2, 1, new byte[75], out _, out _, out _, out _, out _)).IsFalse();
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(2, 2, new byte[83], out _, out _, out _, out _, out _)).IsFalse();

        byte[] noTerminator = new byte[48 + 4];
        Array.Fill(noTerminator, (byte)'A', 48, 4);
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(2, 0, noTerminator, out _, out _, out _, out _, out _)).IsFalse();
    }

    [Test]
    public async Task Qpc_timestamp_conversion_is_relative_to_calibrated_base_and_falls_back_on_implausible_values()
    {
        const long frequency = 10_000_000;
        const long qpcBase = 1_000_000;
        const long unixBase = 1_700_000_000_000;
        long eventQpc = qpcBase + (2 * frequency) + (frequency / 2);

        long converted = EtwProcessLifecycleSource.ConvertQpcTimestamp(
            eventQpc,
            qpcBase,
            unixBase,
            frequency,
            nowQpc: eventQpc + (frequency / 100),
            fallbackUnixMs: 42);
        await Assert.That(converted).IsEqualTo(unixBase + 2_500);

        long farFuture = eventQpc + (2 * 86_400 * frequency);
        await Assert.That(EtwProcessLifecycleSource.ConvertQpcTimestamp(
            farFuture,
            qpcBase,
            unixBase,
            frequency,
            nowQpc: eventQpc,
            fallbackUnixMs: 42)).IsEqualTo(42);

        await Assert.That(EtwProcessLifecycleSource.ConvertQpcTimestamp(0, qpcBase, unixBase, frequency, eventQpc, 42)).IsEqualTo(42);
        await Assert.That(EtwProcessLifecycleSource.ConvertQpcTimestamp(eventQpc, qpcBase, unixBase, 0, eventQpc, 42)).IsEqualTo(42);
    }

    [Test]
    public async Task Network_payload_decoder_requires_complete_pid_size_and_direction_events()
    {
        byte[] payload = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 1234);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), 4096);

        await Assert.That(EtwNetworkSource.TryDecodeNetworkEvent(10, payload, out uint pid, out uint size, out bool isSend)).IsTrue();
        await Assert.That(pid).IsEqualTo(1234u);
        await Assert.That(size).IsEqualTo(4096u);
        await Assert.That(isSend).IsTrue();

        await Assert.That(EtwNetworkSource.TryDecodeNetworkEvent(11, payload, out _, out _, out bool receiveSend)).IsTrue();
        await Assert.That(receiveSend).IsFalse();
        await Assert.That(EtwNetworkSource.TryDecodeNetworkEvent(10, payload.AsSpan(0, 7), out _, out _, out _)).IsFalse();
        await Assert.That(EtwNetworkSource.TryDecodeNetworkEvent(12, payload, out _, out _, out _)).IsFalse();

        byte[] zeroSize = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(zeroSize.AsSpan(0, 4), 1234);
        await Assert.That(EtwNetworkSource.TryDecodeNetworkEvent(10, zeroSize, out _, out _, out _)).IsFalse();
    }

    [Test]
    [NotInParallel("EtwSession")]
    public async Task Etw_sources_fail_honestly_and_dispose_cleanly_without_elevation()
    {
        if (WindowsNative.IsProcessElevated())
        {
            return;
        }

        using var lifecycleA = new EtwProcessLifecycleSource();
        using var lifecycleB = new EtwProcessLifecycleSource();
        await Assert.That(lifecycleA.IsAvailable).IsFalse();
        await Assert.That(lifecycleB.IsAvailable).IsFalse();
        await Assert.That(lifecycleA.UnavailableReason).Contains("管理员");
        await Assert.That(lifecycleB.UnavailableReason).Contains("管理员");

        var networkA = new EtwNetworkSource();
        var networkB = new EtwNetworkSource();
        Result<PerProcessNetworkBatch> resultA = await networkA.ReadAsync();
        Result<PerProcessNetworkBatch> resultB = await networkB.ReadAsync();
        await Assert.That(resultA.IsSuccess).IsFalse();
        await Assert.That(resultB.IsSuccess).IsFalse();
        await Assert.That(resultA.Error!.Code).IsEqualTo(WinTaskErrorCodes.AccessDenied);
        await Assert.That(resultB.Error!.Code).IsEqualTo(WinTaskErrorCodes.AccessDenied);

        networkA.Dispose();
        networkA.Dispose();
        networkB.Dispose();
        resultA = await networkA.ReadAsync();
        await Assert.That(resultA.Error!.Code).IsEqualTo(WinTaskErrorCodes.InvalidState);
        lifecycleA.Dispose();
    }

    private static void WriteStartPrefix(byte[] payload, uint pid, long createTime, uint parentPid)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), pid);
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(4, 8), createTime);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12, 4), parentPid);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(16, 4), 1);
    }

    private static async Task AssertStartParsed(
        byte[] payload,
        byte version,
        uint pid,
        long createTime,
        uint parentPid,
        string image)
    {
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(
            1,
            version,
            payload,
            out bool isStart,
            out uint parsedPid,
            out long parsedCreate,
            out uint parsedParent,
            out string? parsedImage)).IsTrue();
        await Assert.That(isStart).IsTrue();
        await Assert.That(parsedPid).IsEqualTo(pid);
        await Assert.That(parsedCreate).IsEqualTo(createTime);
        await Assert.That(parsedParent).IsEqualTo(parentPid);
        await Assert.That(parsedImage).IsEqualTo(image);
    }

    private static async Task AssertStopParsed(
        byte[] payload,
        byte version,
        uint pid,
        long createTime,
        string image)
    {
        await Assert.That(EtwProcessLifecycleSource.TryParseLifecyclePayload(
            2,
            version,
            payload,
            out bool isStart,
            out uint parsedPid,
            out long parsedCreate,
            out uint parsedParent,
            out string? parsedImage)).IsTrue();
        await Assert.That(isStart).IsFalse();
        await Assert.That(parsedPid).IsEqualTo(pid);
        await Assert.That(parsedCreate).IsEqualTo(createTime);
        await Assert.That(parsedParent).IsEqualTo(0u);
        await Assert.That(parsedImage).IsEqualTo(image);
    }

    private static void WriteUnicodeNullTerminated(byte[] payload, int offset, string value)
    {
        int written = Encoding.Unicode.GetBytes(value, payload.AsSpan(offset));
        payload[offset + written] = 0;
        payload[offset + written + 1] = 0;
    }

    private static void WriteAnsiNullTerminated(byte[] payload, int offset, string value)
    {
        int written = Encoding.ASCII.GetBytes(value, payload.AsSpan(offset));
        payload[offset + written] = 0;
    }
}
