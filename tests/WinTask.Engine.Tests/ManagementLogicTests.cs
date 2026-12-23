using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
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
}
