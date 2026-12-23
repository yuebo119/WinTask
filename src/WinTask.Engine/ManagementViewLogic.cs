using System;
using System.Collections.Generic;
using WinTask.Domain;

namespace WinTask.Engine;

public enum ServiceStatusFilter
{
    All = 0,
    Running = 1,
    Stopped = 2,
    Paused = 3,
}

public static class ServiceViewLogic
{
    public static List<ServiceInfo> Filter(IReadOnlyList<ServiceInfo> services, string? search, ServiceStatusFilter status, ServiceSortKey sortKey, bool descending)
    {
        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var result = new List<ServiceInfo>(services.Count);
        for (int i = 0; i < services.Count; i++)
        {
            ServiceInfo service = services[i];
            bool statusMatch = status switch
            {
                ServiceStatusFilter.Running => service.Status == ServiceState.Running,
                ServiceStatusFilter.Stopped => service.Status == ServiceState.Stopped,
                ServiceStatusFilter.Paused => service.Status == ServiceState.Paused,
                _ => true,
            };
            if (!statusMatch)
            {
                continue;
            }

            if (query is null
                || service.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || service.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (service.Description?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || (service.Group?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                result.Add(service);
            }
        }

        result.Sort((a, b) =>
        {
            if (sortKey == ServiceSortKey.Pid)
            {
                int pidCmp = CompareNullableLast(a.Pid, b.Pid, descending);
                return pidCmp != 0 ? pidCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            }

            int cmp = sortKey switch
            {
                ServiceSortKey.Status => ((int)a.Status).CompareTo((int)b.Status),
                ServiceSortKey.Startup => ((int)a.StartType).CompareTo((int)b.StartType),
                ServiceSortKey.Group => string.Compare(a.Group ?? string.Empty, b.Group ?? string.Empty, StringComparison.OrdinalIgnoreCase),
                _ => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase),
            };
            if (descending)
            {
                cmp = -cmp;
            }

            return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    /// <summary>Missing values always sort last, matching process table N/A ordering.</summary>
    private static int CompareNullableLast(uint? a, uint? b, bool descending)
    {
        if (a is null && b is null)
        {
            return 0;
        }

        if (a is null)
        {
            return 1;
        }

        if (b is null)
        {
            return -1;
        }

        int cmp = a.Value.CompareTo(b.Value);
        return descending ? -cmp : cmp;
    }

    public static string StateText(ServiceState state) => state switch
    {
        ServiceState.Running => "运行中",
        ServiceState.Stopped => "已停止",
        ServiceState.Paused => "已暂停",
        ServiceState.StartPending => "正在启动",
        ServiceState.StopPending => "正在停止",
        ServiceState.PausePending => "正在暂停",
        ServiceState.ContinuePending => "正在恢复",
        _ => "未知",
    };

    public static string StartTypeText(ServiceInfo service) => service.StartType switch
    {
        ServiceStartType.Automatic when service.DelayedAutoStart => "自动（延迟启动）",
        ServiceStartType.Automatic => "自动",
        ServiceStartType.Manual => "手动",
        ServiceStartType.Disabled => "禁用",
        ServiceStartType.Boot => "引导",
        ServiceStartType.System => "系统",
        _ => "—",
    };
}

public enum ServiceSortKey
{
    Name = 0,
    Pid = 1,
    Status = 2,
    Startup = 3,
    Group = 4,
}

public enum StartupStatusFilter
{
    All = 0,
    Enabled = 1,
    Disabled = 2,
}

public enum StartupLocationFilter
{
    All = 0,
    Registry = 1,
    StartupFolder = 2,
    AppPackage = 3,
    ScheduledTask = 4,
}

public static class StartupViewLogic
{
    public static List<StartupItem> Filter(
        IReadOnlyList<StartupItem> items,
        string? search,
        StartupStatusFilter status,
        StartupLocationFilter location)
    {
        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var result = new List<StartupItem>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            StartupItem item = items[i];
            if (status == StartupStatusFilter.Enabled && !item.IsEnabled)
            {
                continue;
            }

            if (status == StartupStatusFilter.Disabled && item.IsEnabled)
            {
                continue;
            }

            bool locationMatch = location switch
            {
                StartupLocationFilter.Registry => item.Location is StartupLocationKind.RegistryCurrentUser or StartupLocationKind.RegistryLocalMachine,
                StartupLocationFilter.StartupFolder => item.Location is StartupLocationKind.StartupFolderUser or StartupLocationKind.StartupFolderCommon,
                StartupLocationFilter.AppPackage => item.Location == StartupLocationKind.AppPackage,
                StartupLocationFilter.ScheduledTask => item.Location == StartupLocationKind.ScheduledTask,
                _ => true,
            };
            if (!locationMatch)
            {
                continue;
            }

            if (query is null
                || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (item.Publisher?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                || item.Command.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (item.LocationDetail?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                result.Add(item);
            }
        }

        result.Sort((a, b) =>
        {
            int cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
        });
        return result;
    }

    public static string LocationScopeText(StartupItem item) => item.Location switch
    {
        StartupLocationKind.RegistryCurrentUser => "注册表（当前用户）",
        StartupLocationKind.RegistryLocalMachine => "注册表（所有用户）",
        StartupLocationKind.StartupFolderUser => "启动文件夹（当前用户）",
        StartupLocationKind.StartupFolderCommon => "启动文件夹（所有用户）",
        StartupLocationKind.AppPackage => "应用包",
        StartupLocationKind.ScheduledTask => "计划任务",
        _ => "—",
    };

    public static string LocationKindText(StartupLocationKind kind) => kind switch
    {
        StartupLocationKind.RegistryCurrentUser or StartupLocationKind.RegistryLocalMachine => "注册表",
        StartupLocationKind.StartupFolderUser or StartupLocationKind.StartupFolderCommon => "启动文件夹",
        StartupLocationKind.AppPackage => "应用包",
        StartupLocationKind.ScheduledTask => "计划任务",
        _ => "—",
    };

    public static string StatusText(StartupItem item)
    {
        if (item.IsInvalid)
        {
            return item.IsEnabled ? "已启用（已失效）" : "已禁用（已失效）";
        }

        return item.IsEnabled ? "已启用" : "已禁用";
    }
}

public enum ConnectionFilter
{
    All = 0,
    Tcp = 1,
    Udp = 2,
    Listen = 3,
    Established = 4,
}

public sealed record ConnectionGroup(string Key, string Title, string? ProcessPath, bool IsUnknown, IReadOnlyList<ConnectionInfo> Items);

public static class ConnectionViewLogic
{
    public static List<ConnectionInfo> Filter(IReadOnlyList<ConnectionInfo> connections, string? search, ConnectionFilter filter)
    {
        string? query = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var result = new List<ConnectionInfo>(connections.Count);
        for (int i = 0; i < connections.Count; i++)
        {
            ConnectionInfo item = connections[i];
            bool filterMatch = filter switch
            {
                ConnectionFilter.Tcp => item.Protocol == ConnectionProtocol.Tcp,
                ConnectionFilter.Udp => item.Protocol == ConnectionProtocol.Udp,
                ConnectionFilter.Listen => item.State == ConnectionState.Listen,
                ConnectionFilter.Established => item.State == ConnectionState.Established,
                _ => true,
            };
            if (!filterMatch)
            {
                continue;
            }

            if (query is null
                || item.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (item.ProcessDisplayName is not null && item.ProcessDisplayName.Contains(query, StringComparison.OrdinalIgnoreCase))
                || (item.ProcessApplicationName is not null && item.ProcessApplicationName.Contains(query, StringComparison.OrdinalIgnoreCase))
                || (item.ProcessPath is not null && item.ProcessPath.Contains(query, StringComparison.OrdinalIgnoreCase))
                || item.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.LocalAddress.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.RemoteAddress.Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.LocalPort.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase)
                || item.RemotePort.ToString(System.Globalization.CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase)
                || ProtocolText(item).Contains(query, StringComparison.OrdinalIgnoreCase)
                || StateText(item).Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(item);
            }
        }

        result.Sort(static (a, b) =>
        {
            int cmp = string.Compare(ApplicationTitle(a), ApplicationTitle(b), StringComparison.OrdinalIgnoreCase);
            if (cmp == 0)
            {
                cmp = string.Compare(a.ProcessName, b.ProcessName, StringComparison.OrdinalIgnoreCase);
            }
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
        return result;
    }

    public static List<ConnectionGroup> GroupByApp(IReadOnlyList<ConnectionInfo> connections)
    {
        var groups = new Dictionary<string, List<ConnectionInfo>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var metadata = new Dictionary<string, (string Title, string? Path, bool Unknown)>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < connections.Count; i++)
        {
            ConnectionInfo item = connections[i];
            bool unknown = item.Pid == 0 || item.ProcessName is "未知" or "";
            string baseKey = !string.IsNullOrWhiteSpace(item.ProcessPath) ? item.ProcessPath! : item.ProcessName;
            string appTitle = ApplicationTitle(item);
            string key = unknown
                ? "unknown"
                : string.IsNullOrWhiteSpace(item.ProcessApplicationName) ? baseKey : baseKey + "|" + item.ProcessApplicationName;
            if (!groups.TryGetValue(key, out List<ConnectionInfo>? list))
            {
                list = [];
                groups.Add(key, list);
                order.Add(key);
                metadata.Add(key, unknown
                    ? ("未知/无所属", null, true)
                    : (!string.IsNullOrWhiteSpace(item.ProcessApplicationName) ? appTitle : baseKey, item.ProcessPath, false));
            }

            list.Add(item);
        }

        var result = new List<ConnectionGroup>(order.Count);
        order.Sort(static (a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
        foreach (string key in order)
        {
            (string title, string? path, bool unknown) = metadata[key];
            if (unknown && key == "unknown")
            {
                result.Add(new ConnectionGroup(key, title, path, true, groups[key]));
            }
            else
            {
                string display = title;
                if (string.IsNullOrWhiteSpace(groups[key][0].ProcessApplicationName))
                {
                    display = System.IO.Path.GetFileNameWithoutExtension(title);
                    if (string.IsNullOrWhiteSpace(display))
                    {
                        display = title;
                    }
                }

                result.Add(new ConnectionGroup(key, display, path, false, groups[key]));
            }
        }

        return result;
    }

    public static string ApplicationTitle(ConnectionInfo item) =>
        !string.IsNullOrWhiteSpace(item.ProcessApplicationName)
            ? item.ProcessApplicationName!
            : !string.IsNullOrWhiteSpace(item.ProcessDisplayName)
                ? item.ProcessDisplayName!
                : item.ProcessName;

    public static string ProtocolText(ConnectionInfo item) => item.Protocol == ConnectionProtocol.Tcp ? "TCP" : "UDP";

    public static string StateText(ConnectionInfo item) => item.State switch
    {
        ConnectionState.Listen => "监听",
        ConnectionState.Established => "已建立",
        ConnectionState.TimeWait => "TIME_WAIT",
        ConnectionState.CloseWait => "CLOSE_WAIT",
        ConnectionState.SynSent => "SYN_SENT",
        ConnectionState.SynReceived => "SYN_RECEIVED",
        ConnectionState.FinWait1 => "FIN_WAIT_1",
        ConnectionState.FinWait2 => "FIN_WAIT_2",
        ConnectionState.LastAck => "LAST_ACK",
        ConnectionState.Closing => "CLOSING",
        ConnectionState.Closed => "已关闭",
        ConnectionState.DeleteTcb => "DELETE_TCB",
        ConnectionState.Bound => "已绑定",
        _ => "—",
    };
}
