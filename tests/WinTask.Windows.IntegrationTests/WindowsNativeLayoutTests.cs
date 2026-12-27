using System;
using System.Threading.Tasks;
using WinTask.Windows.Interop;

namespace WinTask.Windows.IntegrationTests;

/// <summary>
/// Byte-level layout tests against Windows SDK definitions for the native structures consumed
/// by connection and file-occupancy probes. Fixed samples catch field-order and padding drift.
/// </summary>
public sealed class WindowsNativeLayoutTests
{
    [Test]
    public async Task Tcp6_row_owner_pid_layout_is_56_bytes_and_decodes_sdk_fields()
    {
        await Assert.That(sizeof(NativeMethods.MibTcp6RowOwnerPid)).IsEqualTo(56);
        byte[] record = new byte[56];
        // LocalAddr fe80::1, LocalScopeId 12, LocalPort 443 (network order 0x01BB)
        record[0] = 0xfe;
        record[1] = 0x80;
        record[15] = 0x01;
        WriteUInt32(record, 16, 12);
        record[20] = 0x01;
        record[21] = 0xBB;
        // RemoteAddr 2001:db8::1, RemoteScopeId 0, RemotePort 8443 (0x20FB)
        record[24] = 0x20;
        record[25] = 0x01;
        record[26] = 0x0d;
        record[27] = 0xb8;
        record[39] = 0x01;
        WriteUInt32(record, 40, 0);
        record[44] = 0x20;
        record[45] = 0xFB;
        WriteUInt32(record, 48, 5); // MIB_TCP_STATE_ESTAB
        WriteUInt32(record, 52, 1234);

        WindowsConnectionStore.Tcp6Decoded decoded = WindowsConnectionStore.DecodeTcp6Row(record);
        await Assert.That(decoded.Local).IsEqualTo("fe80::1%12");
        await Assert.That(decoded.LocalPort).IsEqualTo(443);
        await Assert.That(decoded.Remote).IsEqualTo("2001:db8::1");
        await Assert.That(decoded.RemotePort).IsEqualTo(8443);
        await Assert.That(decoded.State).IsEqualTo(WinTask.Domain.ConnectionState.Established);
        await Assert.That(decoded.Pid).IsEqualTo(1234u);
    }

    [Test]
    public async Task Restart_manager_structures_match_sdk_sizes_and_field_offsets()
    {
        await Assert.That(sizeof(NativeMethods.RmUniqueProcess)).IsEqualTo(12);
        await Assert.That(sizeof(NativeMethods.RmProcessInfo)).IsEqualTo(668);

        byte[] raw = new byte[668 * 2];
        WriteUInt32(raw, 0, 111);
        WriteUInt32(raw, 4, 0xAABBCCDD); // FILETIME low
        WriteUInt32(raw, 8, 0x00000001); // FILETIME high
        WriteFixedUtf16(raw, 12, 256, "Alpha.exe");
        WriteFixedUtf16(raw, 524, 64, "svcAlpha");
        WriteUInt32(raw, 652, 3); // ApplicationType
        WriteUInt32(raw, 656, 4); // ApplicationStatus
        WriteUInt32(raw, 660, 5); // TsSessionId
        WriteUInt32(raw, 664, 1); // Restartable

        WriteUInt32(raw, 668, 222);
        WriteUInt32(raw, 672, 0x00000010);
        WriteUInt32(raw, 676, 0x00000002);
        WriteFixedUtf16(raw, 680, 256, "Beta.exe");
        WriteFixedUtf16(raw, 1192, 64, "svcBeta");

        ParsedRmRecords parsed = ParseRmRecords(raw);
        await Assert.That(parsed.Pid0).IsEqualTo(111u);
        await Assert.That(parsed.Start0).IsEqualTo(0x00000001AABBCCDDL);
        await Assert.That(parsed.App0).IsEqualTo("Alpha.exe");
        await Assert.That(parsed.Service0).IsEqualTo("svcAlpha");
        await Assert.That(parsed.Type0).IsEqualTo(3u);
        await Assert.That(parsed.Session0).IsEqualTo(5u);
        await Assert.That(parsed.Restartable0).IsEqualTo(1);
        await Assert.That(parsed.Pid1).IsEqualTo(222u);
        await Assert.That(parsed.Start1).IsEqualTo(0x0000000200000010L);
        await Assert.That(parsed.App1).IsEqualTo("Beta.exe");
        await Assert.That(parsed.Service1).IsEqualTo("svcBeta");
    }

    private readonly record struct ParsedRmRecords(
        uint Pid0,
        long Start0,
        string App0,
        string Service0,
        uint Type0,
        uint Session0,
        int Restartable0,
        uint Pid1,
        long Start1,
        string App1,
        string Service1);

    private static unsafe ParsedRmRecords ParseRmRecords(byte[] raw)
    {
        fixed (byte* ptr = raw)
        {
            var infos = (NativeMethods.RmProcessInfo*)ptr;
            return new ParsedRmRecords(
                infos[0].Process.ProcessId,
                infos[0].Process.ProcessStartTime.ToInt64(),
                ReadFixed(infos[0].ApplicationName, 256),
                ReadFixed(infos[0].ServiceShortName, 64),
                infos[0].ApplicationType,
                infos[0].TsSessionId,
                infos[0].Restartable,
                infos[1].Process.ProcessId,
                infos[1].Process.ProcessStartTime.ToInt64(),
                ReadFixed(infos[1].ApplicationName, 256),
                ReadFixed(infos[1].ServiceShortName, 64));
        }
    }

    private static unsafe string ReadFixed(char* buffer, int capacity)
    {
        int length = 0;
        while (length < capacity && buffer[length] != '\0')
        {
            length++;
        }

        return new string(buffer, 0, length);
    }

    private static void WriteUInt32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
        buffer[offset + 3] = (byte)(value >> 24);
    }

    private static void WriteFixedUtf16(byte[] buffer, int offset, int capacityChars, string value)
    {
        byte[] bytes = System.Text.Encoding.Unicode.GetBytes(value);
        Array.Copy(bytes, 0, buffer, offset, Math.Min(bytes.Length, capacityChars * 2 - 2));
    }
}
