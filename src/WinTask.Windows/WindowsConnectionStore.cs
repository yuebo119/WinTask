using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Windows.Interop;

namespace WinTask.Windows;

/// <summary>TCP/UDP endpoint enumeration via IP Helper and IPv4 TCP disconnect via SetTcpEntry.</summary>
public sealed unsafe class WindowsConnectionStore : IConnectionStore
{
    private const uint ErrorInsufficientBuffer = 122;
    private readonly IProcessSnapshotSource _processSource;
    private readonly ILatestSnapshotSource? _snapshots;

    public WindowsConnectionStore(IProcessSnapshotSource? processSource = null, ILatestSnapshotSource? snapshots = null)
    {
        _snapshots = snapshots;
        _processSource = processSource ?? new NativeProcessSnapshotSource();
    }

    public ValueTask<Result<IReadOnlyList<ConnectionInfo>>> QueryAsync(CancellationToken cancellationToken = default) =>
        new(DedicatedAsync.RunResultAsync(WorkDomain.Management, () => QueryWithSnapshotCore(cancellationToken), "connections", cancellationToken));

    private Result<IReadOnlyList<ConnectionInfo>> QueryWithSnapshotCore(CancellationToken cancellationToken)
    {
        var processes = new Dictionary<uint, ProcessIdentity>();
        var lease = _snapshots?.AcquireLatest();
        if (lease is not null)
        {
            using (lease)
            {
                ProcessSnapshot snapshot = lease.Snapshot;
                int count = Math.Min(snapshot.Count, snapshot.Columns.Count);
                for (int i = 0; i < count; i++)
                {
                    ProcessRowView row = snapshot.Columns.Row(i);
                    processes[row.Key.Pid] = new ProcessIdentity(row.Key, row.Name ?? string.Empty, row.Path);
                }
            }
        }
        else if (_processSource.ReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult() is { IsSuccess: true } snapshotResult)
        {
            int processCount = snapshotResult.Value.Count;
            for (int i = 0; i < processCount; i++)
            {
                RawProcessSample process = snapshotResult.Value.Processes[i];
                processes[process.Key.Pid] = new ProcessIdentity(process.Key, process.Name, process.Path);
            }
        }

        return QueryCore(processes, cancellationToken);
    }

    private readonly record struct ProcessIdentity(ProcessKey Key, string Name, string? Path);

    public ValueTask<CommandOutcome> DisconnectAsync(ConnectionInfo connection, CancellationToken cancellationToken = default)
    {
        if (!connection.CanDisconnect)
        {
            return ValueTask.FromResult(CommandOutcome.Fail(
                WinTaskErrorCodes.NotSupported,
                "仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开",
                "disconnect"));
        }

        if (!IPAddress.TryParse(connection.LocalAddress, out IPAddress? local) || local.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork
            || !IPAddress.TryParse(connection.RemoteAddress, out IPAddress? remote) || remote.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return ValueTask.FromResult(CommandOutcome.Fail(WinTaskErrorCodes.InvalidArgument, "连接地址无效", "disconnect"));
        }

        var row = new NativeMethods.MibTcpRow
        {
            State = 12, // MIB_TCP_STATE_DELETE_TCB
            LocalAddr = BitConverter.ToUInt32(local.GetAddressBytes(), 0),
            LocalPort = EncodePort(connection.LocalPort),
            RemoteAddr = BitConverter.ToUInt32(remote.GetAddressBytes(), 0),
            RemotePort = EncodePort(connection.RemotePort),
        };
        uint result = NativeMethods.SetTcpEntry(&row);
        if (result == 0)
        {
            return ValueTask.FromResult(CommandOutcome.Ok("已断开连接"));
        }

        return ValueTask.FromResult(result == 5
            ? CommandOutcome.Fail(WinTaskErrorCodes.NeedsElevation, "需要管理员权限才能断开该连接", "disconnect", (int)result)
            : CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "断开连接失败（" + result.ToString(CultureInfo.InvariantCulture) + "）", "disconnect", (int)result));
    }

    private static Result<IReadOnlyList<ConnectionInfo>> QueryCore(Dictionary<uint, ProcessIdentity> processes, CancellationToken cancellationToken)
    {
        var list = new List<ConnectionInfo>();
        try
        {
            ReadTcp4(list, processes, cancellationToken);
            ReadTcp6(list, processes, cancellationToken);
            ReadUdp4(list, processes, cancellationToken);
            ReadUdp6(list, processes, cancellationToken);
            list.Sort(static (a, b) =>
            {
                int cmp = string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.Protocol.CompareTo(b.Protocol);
                if (cmp != 0)
                {
                    return cmp;
                }

                cmp = a.LocalPort.CompareTo(b.LocalPort);
                return cmp != 0 ? cmp : string.Compare(a.RemoteAddress, b.RemoteAddress, StringComparison.Ordinal);
            });
            return Result<IReadOnlyList<ConnectionInfo>>.Success(list);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<IReadOnlyList<ConnectionInfo>>.Failure(WinTaskErrorCodes.SourceFailed, "读取连接失败", "connections");
        }
    }

    private static void ReadTcp4(List<ConnectionInfo> output, Dictionary<uint, ProcessIdentity> processes, CancellationToken cancellationToken)
    {
        if (!TryReadTable(ipv6: false, tcp: true, out byte[] buffer))
        {
            return;
        }

        fixed (byte* ptr = buffer)
        {
            uint count = *(uint*)ptr;
            int offset = sizeof(uint);
            int stride = sizeof(NativeMethods.MibTcpRowOwnerPid);
            for (int i = 0; i < count && offset + stride <= buffer.Length; i++, offset += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = (NativeMethods.MibTcpRowOwnerPid*)(ptr + offset);
                string local = new IPAddress(BitConverter.GetBytes(row->LocalAddr)).ToString();
                string remote = new IPAddress(BitConverter.GetBytes(row->RemoteAddr)).ToString();
                int localPort = DecodePort(row->LocalPort);
                int remotePort = DecodePort(row->RemotePort);
                ConnectionState state = MapTcpState(row->State);
                uint pid = row->OwningPid;
                AddConnection(output, processes, ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, local, localPort, remote, remotePort, state, pid);
            }
        }
    }

    private static void ReadTcp6(List<ConnectionInfo> output, Dictionary<uint, ProcessIdentity> processes, CancellationToken cancellationToken)
    {
        if (!TryReadTable(ipv6: true, tcp: true, out byte[] buffer))
        {
            return;
        }

        fixed (byte* ptr = buffer)
        {
            uint count = *(uint*)ptr;
            int offset = sizeof(uint);
            int stride = sizeof(NativeMethods.MibTcp6RowOwnerPid);
            for (int i = 0; i < count && offset + stride <= buffer.Length; i++, offset += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Tcp6Decoded decoded = DecodeTcp6Row(new ReadOnlySpan<byte>(ptr + offset, stride));
                AddConnection(
                    output,
                    processes,
                    ConnectionProtocol.Tcp,
                    ConnectionAddressFamily.IPv6,
                    decoded.Local,
                    decoded.LocalPort,
                    decoded.Remote,
                    decoded.RemotePort,
                    decoded.State,
                    decoded.Pid);
            }
        }
    }

    internal readonly record struct Tcp6Decoded(
        string Local,
        int LocalPort,
        string Remote,
        int RemotePort,
        ConnectionState State,
        uint Pid);

    /// <summary>
    /// Decodes one MIB_TCP6ROW_OWNER_PID record (56 bytes) using the Windows SDK field order.
    /// Kept internal so fixed-byte layout tests can assert every field and the SDK offsets.
    /// </summary>
    internal static unsafe Tcp6Decoded DecodeTcp6Row(ReadOnlySpan<byte> row)
    {
        if (row.Length < sizeof(NativeMethods.MibTcp6RowOwnerPid))
        {
            throw new ArgumentException("TCP6 row record is shorter than 56 bytes", nameof(row));
        }

        fixed (byte* ptr = row)
        {
            var value = (NativeMethods.MibTcp6RowOwnerPid*)ptr;
            string local = FormatIPv6Address(new ReadOnlySpan<byte>(value->LocalAddr, 16), value->LocalScopeId);
            string remote = FormatIPv6Address(new ReadOnlySpan<byte>(value->RemoteAddr, 16), value->RemoteScopeId);
            return new Tcp6Decoded(
                local,
                DecodePort(value->LocalPort),
                remote,
                DecodePort(value->RemotePort),
                MapTcpState(value->State),
                value->OwningPid);
        }
    }

    private static string FormatIPv6Address(ReadOnlySpan<byte> address, uint scopeId)
    {
        // Scope IDs are only rendered for link-local/multicast addresses; passing a nonzero scope
        // for a global address is rejected by IPAddress on some runtimes.
        bool scoped = scopeId != 0 && address.Length == 16
            && ((address[0] == 0xfe && (address[1] & 0xc0) == 0x80) || address[0] == 0xff);
        IPAddress parsed = scoped ? new IPAddress(address, scopeId) : new IPAddress(address);
        return parsed.ToString();
    }

    private static void ReadUdp4(List<ConnectionInfo> output, Dictionary<uint, ProcessIdentity> processes, CancellationToken cancellationToken)
    {
        if (!TryReadTable(ipv6: false, tcp: false, out byte[] buffer))
        {
            return;
        }

        fixed (byte* ptr = buffer)
        {
            uint count = *(uint*)ptr;
            int offset = sizeof(uint);
            int stride = sizeof(NativeMethods.MibUdpRowOwnerPid);
            for (int i = 0; i < count && offset + stride <= buffer.Length; i++, offset += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = (NativeMethods.MibUdpRowOwnerPid*)(ptr + offset);
                string local = new IPAddress(BitConverter.GetBytes(row->LocalAddr)).ToString();
                int localPort = DecodePort(row->LocalPort);
                AddConnection(output, processes, ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, local, localPort, "*", 0, ConnectionState.Unknown, row->OwningPid);
            }
        }
    }

    private static void ReadUdp6(List<ConnectionInfo> output, Dictionary<uint, ProcessIdentity> processes, CancellationToken cancellationToken)
    {
        if (!TryReadTable(ipv6: true, tcp: false, out byte[] buffer))
        {
            return;
        }

        fixed (byte* ptr = buffer)
        {
            uint count = *(uint*)ptr;
            int offset = sizeof(uint);
            int stride = sizeof(NativeMethods.MibUdp6RowOwnerPid);
            for (int i = 0; i < count && offset + stride <= buffer.Length; i++, offset += stride)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = (NativeMethods.MibUdp6RowOwnerPid*)(ptr + offset);
                string local = FormatIPv6Address(new ReadOnlySpan<byte>(row->LocalAddr, 16), row->LocalScopeId);
                int localPort = DecodePort(row->LocalPort);
                AddConnection(output, processes, ConnectionProtocol.Udp, ConnectionAddressFamily.IPv6, local, localPort, "*", 0, ConnectionState.Unknown, row->OwningPid);
            }
        }
    }

    private static void AddConnection(
        List<ConnectionInfo> output,
        Dictionary<uint, ProcessIdentity> processes,
        ConnectionProtocol protocol,
        ConnectionAddressFamily family,
        string localAddress,
        int localPort,
        string remoteAddress,
        int remotePort,
        ConnectionState state,
        uint pid)
    {
        string processName = "未知";
        string? processPath = null;
        ProcessKey? ownerKey = null;
        if (pid == 0)
        {
            processName = "System Idle Process";
        }
        else if (processes.TryGetValue(pid, out ProcessIdentity identity))
        {
            processName = identity.Name;
            processPath = identity.Path;
            ownerKey = identity.Key;
        }
        else if (pid == 4)
        {
            processName = "System";
        }

        string id = string.Create(CultureInfo.InvariantCulture, $"{protocol}|{family}|{localAddress}|{localPort}|{remoteAddress}|{remotePort}|{state}|{pid}");
        output.Add(new ConnectionInfo(
            id,
            protocol,
            family,
            localAddress,
            localPort,
            remoteAddress,
            remotePort,
            state,
            pid,
            processName,
            processPath,
            ownerKey));
    }

    private static bool TryReadTable(bool ipv6, bool tcp, out byte[] buffer)
    {
        buffer = [];
        uint family = ipv6 ? NativeMethods.AfInet6 : NativeMethods.AfInet;
        int tableClass = tcp ? NativeMethods.TcpTableOwnerPidAll : NativeMethods.UdpTableOwnerPid;
        int size = 0;
        uint first = tcp
            ? NativeMethods.GetExtendedTcpTable(0, ref size, 1, family, tableClass, 0)
            : NativeMethods.GetExtendedUdpTable(0, ref size, 1, family, tableClass, 0);
        if (first != ErrorInsufficientBuffer && first != 0)
        {
            return false;
        }

        size = Math.Max(size, 4096);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            buffer = new byte[size];
            uint result;
            fixed (byte* ptr = buffer)
            {
                result = tcp
                    ? NativeMethods.GetExtendedTcpTable((nint)ptr, ref size, 1, family, tableClass, 0)
                    : NativeMethods.GetExtendedUdpTable((nint)ptr, ref size, 1, family, tableClass, 0);
            }

            if (result == 0)
            {
                return true;
            }

            if (result != ErrorInsufficientBuffer)
            {
                return false;
            }

            size = Math.Max(size + 16 * 1024, 4096);
        }

        return false;
    }

    private static int DecodePort(uint encoded) => (int)(((encoded & 0xFF) << 8) | ((encoded >> 8) & 0xFF));

    private static uint EncodePort(int port) => (uint)(((port & 0xFF) << 8) | ((port >> 8) & 0xFF));

    private static ConnectionState MapTcpState(uint state) => state switch
    {
        1 => ConnectionState.Closed,
        2 => ConnectionState.Listen,
        3 => ConnectionState.SynSent,
        4 => ConnectionState.SynReceived,
        5 => ConnectionState.Established,
        6 => ConnectionState.FinWait1,
        7 => ConnectionState.FinWait2,
        8 => ConnectionState.CloseWait,
        9 => ConnectionState.Closing,
        10 => ConnectionState.LastAck,
        11 => ConnectionState.TimeWait,
        12 => ConnectionState.DeleteTcb,
        _ => ConnectionState.Unknown,
    };
}
