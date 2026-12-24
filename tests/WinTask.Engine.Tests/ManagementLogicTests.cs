using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TUnit.Assertions.Enums;
using WinTask.Domain;

namespace WinTask.Engine.Tests;

public sealed class ManagementLogicTests
{
    private static ServiceInfo Service(
        string name,
        string displayName,
        ServiceState state,
        ServiceStartType startType = ServiceStartType.Manual,
        uint? pid = null,
        bool delayed = false,
        bool canPause = true,
        string? group = null,
        string? description = null) =>
        new(name, displayName, description, state, startType, delayed, pid, "LocalSystem", @"C:\Windows\System32\svchost.exe -k netsvcs", group,
            Array.Empty<string>(), Array.Empty<string>(), canPause, ManagementProtection.IsProtectedService(name));

    [Test]
    public async Task Service_view_filters_by_search_and_state_and_sorts()
    {
        ServiceInfo[] services =
        [
            Service("Spooler", "Print Spooler", ServiceState.Running, ServiceStartType.Automatic, 120, group: "打印"),
            Service("wuauserv", "Windows Update", ServiceState.Stopped, ServiceStartType.Manual, group: "Windows 更新", description: "更新服务"),
            Service("SysMain", "SysMain", ServiceState.Paused, ServiceStartType.Automatic, 80, delayed: true, group: "性能"),
        ];

        await Assert.That(ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Name, false).Count).IsEqualTo(3);
        await Assert.That(ServiceViewLogic.Filter(services, "更新", ServiceStatusFilter.All, ServiceSortKey.Name, false)).HasSingleItem();
        await Assert.That(ServiceViewLogic.Filter(services, null, ServiceStatusFilter.Running, ServiceSortKey.Name, false)).HasSingleItem();
        await Assert.That(ServiceViewLogic.Filter(services, null, ServiceStatusFilter.Paused, ServiceSortKey.Name, false)[0].Name).IsEqualTo("SysMain");
        List<ServiceInfo> byPid = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Pid, false);
        await Assert.That(byPid[0].Name).IsEqualTo("SysMain");
        await Assert.That(byPid[^1].Name).IsEqualTo("wuauserv"); // missing PID always sorts last
        await Assert.That(ServiceViewLogic.StateText(ServiceState.Running)).IsEqualTo("运行中");
        await Assert.That(ServiceViewLogic.StartTypeText(services[2])).IsEqualTo("自动（延迟启动）");
        await Assert.That(ManagementProtection.CanStartService(services[1])).IsTrue();
        await Assert.That(ManagementProtection.CanStopService(services[0])).IsTrue();
        await Assert.That(ManagementProtection.CanPauseService(services[2])).IsFalse();
        await Assert.That(ManagementProtection.CanResumeService(services[2])).IsTrue();
    }

    [Test]
    public async Task Startup_view_filters_by_status_location_and_search()
    {
        StartupItem[] items =
        [
            new("1", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, "browser.exe", @"C:\browser.exe", false, false, "HKCU\\Run"),
            new("2", "GameHub", null, null, false, StartupLocationKind.RegistryLocalMachine, "gamehub.exe", @"C:\gamehub.exe", true, false, "HKLM\\Run"),
            new("3", "NoteBoard", "Vendor", "有效", true, StartupLocationKind.StartupFolderUser, "noteboard.exe", @"C:\noteboard.exe", false, true, "Startup"),
            new("4", "Task", null, null, true, StartupLocationKind.ScheduledTask, "task.exe", null, true, false, "\\MyTask"),
        ];

        await Assert.That(StartupViewLogic.Filter(items, null, StartupStatusFilter.Enabled, StartupLocationFilter.All).Count).IsEqualTo(3);
        await Assert.That(StartupViewLogic.Filter(items, null, StartupStatusFilter.Disabled, StartupLocationFilter.All)).HasSingleItem();
        await Assert.That(StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.Registry).Count).IsEqualTo(2);
        await Assert.That(StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.StartupFolder)).HasSingleItem();
        await Assert.That(StartupViewLogic.Filter(items, "gamehub", StartupStatusFilter.All, StartupLocationFilter.All)).HasSingleItem();
        await Assert.That(StartupViewLogic.LocationScopeText(items[0])).IsEqualTo("注册表（当前用户）");
        await Assert.That(StartupViewLogic.LocationScopeText(items[1])).IsEqualTo("注册表（所有用户）");
        await Assert.That(StartupViewLogic.StatusText(items[2])).Contains("已失效");
        await Assert.That(StartupViewLogic.LocationKindText(StartupLocationKind.ScheduledTask)).IsEqualTo("计划任务");
    }

    [Test]
    public async Task Connection_view_filters_groups_by_app_and_marks_unknown()
    {
        ConnectionInfo[] connections =
        [
            new("1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 10, "app.exe", @"C:\app.exe"),
            new("2", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "0.0.0.0", 8080, "*", 0, ConnectionState.Listen, 10, "app.exe", @"C:\app.exe"),
            new("3", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv6, "::1", 5353, "*", 0, ConnectionState.Unknown, 0, "未知"),
        ];

        await Assert.That(ConnectionViewLogic.Filter(connections, "8080", ConnectionFilter.All)).HasSingleItem();
        await Assert.That(ConnectionViewLogic.Filter(connections, null, ConnectionFilter.Tcp).Count).IsEqualTo(2);
        await Assert.That(ConnectionViewLogic.Filter(connections, null, ConnectionFilter.Udp)).HasSingleItem();
        await Assert.That(ConnectionViewLogic.Filter(connections, null, ConnectionFilter.Listen)).HasSingleItem();
        await Assert.That(ConnectionViewLogic.Filter(connections, null, ConnectionFilter.Established)).HasSingleItem();
        await Assert.That(connections[0].CanDisconnect).IsTrue();
        await Assert.That(connections[1].CanDisconnect).IsFalse();
        await Assert.That(connections[2].CanDisconnect).IsFalse();

        List<ConnectionGroup> groups = ConnectionViewLogic.GroupByApp(connections);
        await Assert.That(groups.Count).IsEqualTo(2);
        await Assert.That(groups[0].Title).IsEqualTo("app");
        await Assert.That(groups[0].Items.Count).IsEqualTo(2);
        await Assert.That(groups[1].IsUnknown).IsTrue();
        await Assert.That(ConnectionViewLogic.StateText(connections[0])).IsEqualTo("已建立");
        await Assert.That(ConnectionViewLogic.ProtocolText(connections[2])).IsEqualTo("UDP");
    }

    [Test]
    public async Task Connection_view_uses_friendly_application_names_for_title_search_and_grouping()
    {
        ConnectionInfo[] connections =
        [
            new("1", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5000, "127.0.0.1", 443, ConnectionState.Established, 10, "msedge.exe", @"C:\Edge\msedge.exe", ProcessDisplayName: "GPU 进程", ProcessApplicationName: "Microsoft Edge"),
            new("2", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5001, "127.0.0.1", 443, ConnectionState.Established, 11, "msedge.exe", @"C:\Edge\msedge.exe", ProcessDisplayName: "网络服务", ProcessApplicationName: "Microsoft Edge"),
            new("3", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5002, "*", 0, ConnectionState.Unknown, 12, "QQPCRTP.exe", @"C:\Tencent\QQPCRTP.exe", ProcessDisplayName: "腾讯电脑管家-实时防护服务", ProcessApplicationName: "腾讯电脑管家-实时防护服务"),
            new("4", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 5003, "127.0.0.1", 443, ConnectionState.Established, 13, "explorer.exe", @"C:\Windows\explorer.exe", ProcessDisplayName: "Windows 资源管理器", ProcessApplicationName: "Windows 资源管理器"),
        ];

        await Assert.That(ConnectionViewLogic.ApplicationTitle(connections[0])).IsEqualTo("Microsoft Edge");
        await Assert.That(ConnectionViewLogic.Filter(connections, "edge", ConnectionFilter.All).Count).IsEqualTo(2);
        await Assert.That(ConnectionViewLogic.Filter(connections, "资源管理器", ConnectionFilter.All)).HasSingleItem();
        await Assert.That(ConnectionViewLogic.Filter(connections, "实时防护", ConnectionFilter.All)).HasSingleItem();

        List<ConnectionGroup> groups = ConnectionViewLogic.GroupByApp(connections);
        await Assert.That(groups.Count).IsEqualTo(3);
        ConnectionGroup edge = groups.First(g => g.Title == "Microsoft Edge");
        await Assert.That(edge.Items.Count).IsEqualTo(2);
        await Assert.That(groups.Any(g => g.Title == "腾讯电脑管家-实时防护服务")).IsTrue();
        await Assert.That(groups.Any(g => g.Title == "Windows 资源管理器")).IsTrue();
    }

    [Test]
    public async Task Service_view_sorts_by_every_column_with_missing_values_last()
    {
        ServiceInfo[] services =
        [
            new("Alpha", "Zeta", null, ServiceState.Running, ServiceStartType.Automatic, false, 30, "LocalSystem", @"C:\a.exe", null,
                Array.Empty<string>(), Array.Empty<string>(), true, true),
            new("Beta", "Alpha", "说明", ServiceState.Stopped, ServiceStartType.Manual, false, 10, "LocalSystem", @"C:\b.exe", "组B",
                Array.Empty<string>(), Array.Empty<string>(), true, false),
            new("Gamma", "Middle", "", ServiceState.Paused, ServiceStartType.Disabled, false, null, "LocalSystem", @"C:\c.exe", "组A",
                Array.Empty<string>(), Array.Empty<string>(), true, true),
        ];

        List<ServiceInfo> pidAsc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Pid, false);
        await Assert.That(pidAsc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Beta", "Alpha", "Gamma"], CollectionOrdering.Matching);
        List<ServiceInfo> pidDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Pid, true);
        await Assert.That(pidDesc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Alpha", "Beta", "Gamma"], CollectionOrdering.Matching);

        List<ServiceInfo> descriptionAsc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Description, false);
        await Assert.That(descriptionAsc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Beta", "Alpha", "Gamma"], CollectionOrdering.Matching);
        List<ServiceInfo> descriptionDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Description, true);
        await Assert.That(descriptionDesc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Beta", "Alpha", "Gamma"], CollectionOrdering.Matching);

        List<ServiceInfo> groupAsc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Group, false);
        await Assert.That(groupAsc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Gamma", "Beta", "Alpha"], CollectionOrdering.Matching);
        List<ServiceInfo> groupDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Group, true);
        await Assert.That(groupDesc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Beta", "Gamma", "Alpha"], CollectionOrdering.Matching);

        List<ServiceInfo> protectedDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Protected, true);
        await Assert.That(protectedDesc.Select(s => s.Name).ToArray()).IsEquivalentTo(["Alpha", "Gamma", "Beta"], CollectionOrdering.Matching);
        List<ServiceInfo> statusAsc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Status, false);
        await Assert.That(statusAsc[0].Status).IsEqualTo(ServiceState.Stopped);
        await Assert.That(statusAsc[^1].Status).IsEqualTo(ServiceState.Paused);
        List<ServiceInfo> startupDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Startup, true);
        await Assert.That(startupDesc[0].StartType).IsEqualTo(ServiceStartType.Disabled);
        List<ServiceInfo> startupAsc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Startup, false);
        await Assert.That(startupAsc[0].StartType).IsEqualTo(ServiceStartType.Automatic);
        List<ServiceInfo> nameDesc = ServiceViewLogic.Filter(services, null, ServiceStatusFilter.All, ServiceSortKey.Name, true);
        await Assert.That(nameDesc[0].DisplayName).IsEqualTo("Zeta");
    }

    [Test]
    public async Task Startup_view_sorts_by_every_column_and_keeps_unknown_impact_last()
    {
        StartupItem[] items =
        [
            new("1", "Browser", "Vendor", "有效", true, StartupLocationKind.RegistryCurrentUser, @"C:\browser.exe", null, false, false, "HKCU\\Run"),
            new("2", "GameHub", null, null, false, StartupLocationKind.RegistryLocalMachine, @"C:\gamehub.exe", null, false, false, "HKLM\\Run"),
            new("3", "NoteBoard", "Vendor", "有效", true, StartupLocationKind.StartupFolderUser, @"C:\noteboard.exe", null, false, true, "Startup"),
            new("4", "Task", null, null, false, StartupLocationKind.ScheduledTask, "", null, false, true, "\\MyTask"),
        ];
        Dictionary<string, StartupImpactLevel> impacts = new()
        {
            ["1"] = StartupImpactLevel.High,
            ["2"] = StartupImpactLevel.Unknown,
            ["3"] = StartupImpactLevel.Low,
            ["4"] = StartupImpactLevel.Medium,
        };

        List<StartupItem> publisherAsc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Publisher, false);
        await Assert.That(publisherAsc.Select(i => i.Name).ToArray()).IsEquivalentTo(["Browser", "NoteBoard", "GameHub", "Task"], CollectionOrdering.Matching);
        List<StartupItem> publisherDesc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Publisher, true);
        await Assert.That(publisherDesc.Select(i => i.Name).ToArray()).IsEquivalentTo(["Browser", "NoteBoard", "GameHub", "Task"], CollectionOrdering.Matching);

        List<StartupItem> impactAsc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Impact, false, id => impacts[id]);
        await Assert.That(impactAsc.Select(i => i.Name).ToArray()).IsEquivalentTo(["NoteBoard", "Task", "Browser", "GameHub"], CollectionOrdering.Matching);
        List<StartupItem> impactDesc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Impact, true, id => impacts[id]);
        await Assert.That(impactDesc.Select(i => i.Name).ToArray()).IsEquivalentTo(["Browser", "Task", "NoteBoard", "GameHub"], CollectionOrdering.Matching);

        List<StartupItem> statusAsc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Status, false);
        await Assert.That(statusAsc[0].Name).IsEqualTo("GameHub");
        await Assert.That(statusAsc[^1].Name).IsEqualTo("NoteBoard");
        List<StartupItem> locationAsc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Location, false);
        await Assert.That(locationAsc.Select(i => i.Location).ToArray()).IsEquivalentTo(
            [StartupLocationKind.RegistryCurrentUser, StartupLocationKind.RegistryLocalMachine, StartupLocationKind.StartupFolderUser, StartupLocationKind.ScheduledTask],
            CollectionOrdering.Matching);
        List<StartupItem> locationDesc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Location, true);
        await Assert.That(locationDesc[0].Location).IsEqualTo(StartupLocationKind.ScheduledTask);
        List<StartupItem> commandDesc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Command, true);
        await Assert.That(commandDesc.Select(i => i.Name).ToArray()).IsEquivalentTo(["NoteBoard", "GameHub", "Browser", "Task"], CollectionOrdering.Matching); // missing command stays last descending
        List<StartupItem> nameDesc = StartupViewLogic.Filter(items, null, StartupStatusFilter.All, StartupLocationFilter.All, StartupSortKey.Name, true);
        await Assert.That(nameDesc[0].Name).IsEqualTo("Task");
    }

    [Test]
    public async Task Connection_view_sorts_by_every_column_and_preserves_group_order()
    {
        ConnectionInfo[] connections =
        [
            new("1", ConnectionProtocol.Udp, ConnectionAddressFamily.IPv4, "0.0.0.0", 5353, "*", 0, ConnectionState.Listen, 30, "edge.exe", @"C:\Edge\msedge.exe", ProcessDisplayName: "Edge", ProcessApplicationName: "Microsoft Edge"),
            new("2", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 8080, "127.0.0.1", 443, ConnectionState.Established, 10, "app.exe", @"C:\app.exe", ProcessDisplayName: "App"),
            new("3", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv6, "::", 9000, "::1", 8443, ConnectionState.Listen, 20, "svc.exe", @"C:\svc.exe", ProcessDisplayName: "Service"),
            new("4", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "10.0.0.2", 5000, "*", 0, ConnectionState.Unknown, 20, "svc.exe", @"C:\svc.exe", ProcessDisplayName: "Service"),
        ];

        List<ConnectionInfo> rows = [.. connections];
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.Process, false);
        await Assert.That(rows.Select(r => r.Id).ToArray()).IsEquivalentTo(["2", "1", "4", "3"], CollectionOrdering.Matching);

        ConnectionViewLogic.Sort(rows, ConnectionSortKey.Pid, true);
        await Assert.That(rows[0].Pid).IsEqualTo(30);
        await Assert.That(rows[^1].Pid).IsEqualTo(10);
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.Protocol, false);
        await Assert.That(rows[0].Protocol).IsEqualTo(ConnectionProtocol.Tcp);
        await Assert.That(rows[^1].Protocol).IsEqualTo(ConnectionProtocol.Udp);
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.LocalAddress, false);
        await Assert.That(rows[0].LocalAddress).IsEqualTo("0.0.0.0");
        await Assert.That(rows[^1].LocalAddress).IsEqualTo("::");
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.LocalPort, true);
        await Assert.That(rows[0].LocalPort).IsEqualTo(9000);
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.RemotePort, false);
        await Assert.That(rows[0].RemotePort).IsEqualTo(443);
        await Assert.That(rows[^2].RemotePort).IsEqualTo(0);
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.RemotePort, true);
        await Assert.That(rows[0].RemotePort).IsEqualTo(8443);
        await Assert.That(rows[^1].RemotePort).IsEqualTo(0); // missing remote port stays last descending
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.RemoteAddress, true);
        await Assert.That(rows[^1].RemoteAddress).IsEqualTo("*");
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.State, false);
        await Assert.That(rows.Select(r => r.State).ToArray()).IsEquivalentTo(
            [ConnectionState.Listen, ConnectionState.Listen, ConnectionState.Established, ConnectionState.Unknown],
            CollectionOrdering.Matching);
        ConnectionViewLogic.Sort(rows, ConnectionSortKey.State, true);
        await Assert.That(rows[0].State).IsEqualTo(ConnectionState.Established);
        await Assert.That(rows[^1].State).IsEqualTo(ConnectionState.Unknown);

        ConnectionInfo[] unknownPid =
        [
            new("10", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 1, "127.0.0.1", 2, ConnectionState.Established, 0, "未知"),
            new("11", ConnectionProtocol.Tcp, ConnectionAddressFamily.IPv4, "127.0.0.1", 2, "127.0.0.1", 2, ConnectionState.Established, 7, "known.exe"),
        ];
        List<ConnectionInfo> pidRows = [.. unknownPid];
        ConnectionViewLogic.Sort(pidRows, ConnectionSortKey.Pid, false);
        await Assert.That(pidRows[^1].Pid).IsEqualTo(0);
        ConnectionViewLogic.Sort(pidRows, ConnectionSortKey.Pid, true);
        await Assert.That(pidRows[^1].Pid).IsEqualTo(0);

        List<ConnectionGroup> groups = ConnectionViewLogic.GroupByApp(connections, preserveOrder: true);
        await Assert.That(groups.Select(g => g.Title).ToArray()).IsEquivalentTo(["Microsoft Edge", "app", "svc"], CollectionOrdering.Matching);
    }
}
