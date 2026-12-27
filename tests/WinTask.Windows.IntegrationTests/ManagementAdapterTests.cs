using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;

namespace WinTask.Windows.IntegrationTests;

public sealed class ManagementAdapterTests
{
    [Test]
    public async Task Service_store_enumerates_local_services()
    {
        var store = new WindowsServiceStore();
        Result<System.Collections.Generic.IReadOnlyList<ServiceInfo>> result = await store.QueryAllAsync();
        await Assert.That(result.IsSuccess).IsTrue();
        System.Collections.Generic.IReadOnlyList<ServiceInfo> services = result.Value;
        await Assert.That(services.Count).IsGreaterThan(10);
        await Assert.That(services.All(service => service.Name.Length > 0 && service.DisplayName.Length > 0)).IsTrue();
        ServiceInfo? eventLog = services.FirstOrDefault(service => string.Equals(service.Name, "EventLog", StringComparison.OrdinalIgnoreCase));
        if (eventLog is not null)
        {
            await Assert.That(eventLog.StartType).IsNotEqualTo(ServiceStartType.Unknown);
        }
    }

    [Test]
    public async Task Startup_store_enumerates_without_throwing()
    {
        var store = new WindowsStartupStore();
        Result<System.Collections.Generic.IReadOnlyList<StartupItem>> result = await store.QueryAsync();
        await Assert.That(result.IsSuccess).IsTrue();
        foreach (StartupItem item in result.Value)
        {
            await Assert.That(item.Name.Length).IsGreaterThan(0);
            await Assert.That(Enum.IsDefined(item.Location)).IsTrue();
        }
    }

    [Test]
    public async Task Connection_store_enumerates_endpoints_and_rejects_ipv6_udp_disconnect()
    {
        var store = new WindowsConnectionStore();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            Result<System.Collections.Generic.IReadOnlyList<ConnectionInfo>> result = await store.QueryAsync();
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value.Count).IsGreaterThan(0);
            await Assert.That(result.Value.Any(item => item.Protocol == ConnectionProtocol.Tcp
                && item.State == ConnectionState.Listen
                && item.LocalPort == port
                && item.LocalAddress == "127.0.0.1")).IsTrue();
        }
        finally
        {
            listener.Stop();
        }

        var udp = new ConnectionInfo("x", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv6, "::1", 53, "*", 0, ConnectionState.Unknown, 4, "System");
        CommandOutcome outcome = await store.DisconnectAsync(udp);
        await Assert.That(outcome.Success).IsFalse();
        await Assert.That(outcome.ErrorCode).IsEqualTo(WinTaskErrorCodes.NotSupported);
    }

    [Test]
    public async Task Advanced_process_service_rejects_self_and_stale_identity()
    {
        var snapshot = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> batch = await snapshot.ReadAsync();
        uint selfPid = (uint)Environment.ProcessId;
        ProcessKey self = batch.Value.Processes.First(process => process.Key.Pid == selfPid).Key;

        var service = new WindowsProcessAdvancedService();
        Result<ProcessAdvancedOptions> query = await service.QueryAsync(self);
        await Assert.That(query.IsSuccess).IsFalse();
        await Assert.That(query.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        CommandOutcome same = await service.SetAffinityAsync(self, 1);
        await Assert.That(same.Success).IsFalse();
        await Assert.That(same.ErrorCode).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);

        var stale = new ProcessKey(self.Pid, self.CreationTime100ns + 1);
        Result<ProcessAdvancedOptions> mismatch = await service.QueryAsync(stale);
        await Assert.That(mismatch.IsSuccess).IsFalse();
        await Assert.That(mismatch.Error!.Code).IsEqualTo(WinTaskErrorCodes.ProtectedProcess);
    }

    [Test]
    public async Task Window_service_queries_process_windows_and_rejects_stale_key()
    {
        var snapshot = new NativeProcessSnapshotSource();
        Result<RawProcessBatch> batch = await snapshot.ReadAsync();
        uint selfPid = (uint)Environment.ProcessId;
        ProcessKey self = batch.Value.Processes.First(process => process.Key.Pid == selfPid).Key;
        var service = new WindowsWindowService();
        Result<System.Collections.Generic.IReadOnlyList<WindowInfo>> result = await service.QueryForProcessAsync(self);
        await Assert.That(result.IsSuccess).IsTrue();
        await Assert.That(result.Value.All(window => window.Pid == selfPid)).IsTrue();

        var stale = new ProcessKey(self.Pid, self.CreationTime100ns + 1);
        Result<System.Collections.Generic.IReadOnlyList<WindowInfo>> staleResult = await service.QueryForProcessAsync(stale);
        await Assert.That(staleResult.IsSuccess).IsTrue();
        await Assert.That(staleResult.Value.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Window_picker_cancellation_closes_overlay_and_can_restart()
    {
        var service = new WindowsWindowService();
        for (int i = 0; i < 2; i++)
        {
            using var source = new CancellationTokenSource();
            Task<Result<WindowInfo?>> pending = service.PickWindowAsync(source.Token).AsTask();
            await Task.Delay(120);
            source.Cancel();
            Result<WindowInfo?> result = await pending.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.That(result.IsSuccess).IsFalse().Because($"attempt {i} must cancel instead of hanging");
            await Assert.That(result.Error!.Code).IsEqualTo(WinTaskErrorCodes.Cancelled);
        }
    }

    [Test]
    public async Task File_occupancy_probe_handles_existing_and_missing_paths()
    {
        string path = Path.Combine(Path.GetTempPath(), "wintask-occupancy-" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllTextAsync(path, "test");
        try
        {
            var probe = new WindowsFileOccupancyProbe(helperExecutablePath: null);
            Result<FileOccupancyResult> result = await probe.QueryAsync(path, includeChildren: false, allowHandleScan: true);
            await Assert.That(result.IsSuccess).IsTrue();
            await Assert.That(result.Value.Path).IsEqualTo(Path.GetFullPath(path));
            await Assert.That(result.Value.Occupants.All(occupant => occupant.Pid != (uint)Environment.ProcessId)).IsTrue();

            Result<FileOccupancyResult> missing = await probe.QueryAsync(path + ".missing", false, true);
            await Assert.That(missing.IsSuccess).IsFalse();
        }
        finally
        {
            File.Delete(path);
        }
    }
}
