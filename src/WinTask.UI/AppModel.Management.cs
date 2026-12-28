using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

public enum ServiceActionKind
{
    Start = 0,
    Stop = 1,
    Restart = 2,
    Pause = 3,
    Resume = 4,
    Delete = 5,
}

public sealed partial class AppModel
{
    // ---- page refresh timers ----

    public void TickPages(long nowMs)
    {
        UiState ui = Ui.Peek();
        if (ui.Page == AppPage.Services && nowMs - Volatile.Read(ref _lastServicesRefreshMs) >= 10_000)
        {
            _ = LoadServicesAsync();
        }
        else if (ui.Page == AppPage.Connections && nowMs - Volatile.Read(ref _lastConnectionsRefreshMs) >= 2_000)
        {
            _ = LoadConnectionsAsync();
        }

        if (ui.Page == AppPage.History && _importedHistory is null && nowMs - Volatile.Read(ref _lastHistoryRefreshMs) >= 10_000)
        {
            // Imported copies are immutable and loaded once when opened; only live history polls.
            _ = LoadHistoryAsync();
        }

        if (ui.Page is AppPage.Processes or AppPage.History or AppPage.Performance)
        {
            _ = LoadDiagnosisAsync();
        }
    }

    public Task OnPageActivatedAsync(AppPage page) => page switch
    {
        AppPage.Services => LoadServicesAsync(),
        AppPage.Startup => LoadStartupAndImpactAsync(),
        AppPage.Connections => LoadConnectionsAsync(),
        AppPage.History => LoadHistoryOnActivateAsync(),
        _ => Task.CompletedTask,
    };

    public Task RefreshCurrentPageAsync()
    {
        return Ui.Peek().Page switch
        {
            AppPage.Services => LoadServicesAsync(),
            AppPage.Startup => LoadStartupAndImpactAsync(),
            AppPage.Connections => LoadConnectionsAsync(),
            AppPage.History => LoadHistoryAsync(),
            _ => Task.CompletedTask,
        };
    }

    // ---- services ----

    public async Task LoadServicesAsync()
    {
        if (Interlocked.Exchange(ref _servicesLoadInFlight, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _lastServicesRefreshMs, Environment.TickCount64);
        try
        {
            if (Runtime.Services is null)
            {
                ServicesError.Value = "当前环境不支持服务枚举";
                return;
            }

            ServicesLoading.Value = true;
            Result<IReadOnlyList<ServiceInfo>> result = await Runtime.Services.QueryAllAsync().ConfigureAwait(false);
            if (result.IsSuccess)
            {
                Services.Value = result.Value;
                ServicesError.Value = null;
                PruneServiceSelection(result.Value);
            }
            else
            {
                ServicesError.Value = result.Error?.Message ?? "读取服务失败";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ServicesError.Value = "读取服务失败";
        }
        finally
        {
            ServicesLoading.Value = false;
            Interlocked.Exchange(ref _servicesLoadInFlight, 0);
        }
    }

    private void PruneServiceSelection(IReadOnlyList<ServiceInfo> services)
    {
        UiState ui = Ui.Peek();
        if (ui.SelectedServices.Count == 0)
        {
            return;
        }

        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < services.Count; i++)
        {
            live.Add(services[i].Name);
        }

        bool removed = false;
        foreach (string name in ui.SelectedServices)
        {
            if (!live.Contains(name))
            {
                removed = true;
                break;
            }
        }

        if (removed)
        {
            var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in ui.SelectedServices)
            {
                if (live.Contains(name))
                {
                    next.Add(name);
                }
            }

            Ui.Update(s => s with { SelectedServices = next });
        }
    }

    public void SetServiceSearch(string search) => UpdateUi(s => s with { ServiceSearch = search ?? string.Empty });

    public void SetServiceFilter(ServiceStatusFilter filter) => UpdateUi(s => s with { ServiceFilter = filter, ContextMenu = null });

    public void SetServiceSort(ServiceSortKey key)
    {
        UiState ui = Ui.Peek();
        bool descending = ui.ServiceSortKey == key && !ui.ServiceSortDescending;
        UpdateUi(s => s with { ServiceSortKey = key, ServiceSortDescending = descending });
    }

    public void ToggleServiceSelection(string name, bool additive)
    {
        UiState ui = Ui.Peek();
        var selected = additive
            ? new HashSet<string>(ui.SelectedServices, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!selected.Remove(name))
        {
            selected.Add(name);
        }

        UpdateUi(s => s with { SelectedServices = selected });
    }

    public void SelectOnlyService(string name, bool ensureVisible = false) =>
        UpdateUi(s => s with
        {
            SelectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { name },
            ContextMenu = null,
            ManagementScrollKey = ensureVisible ? name : s.ManagementScrollKey,
            ManagementScrollRevision = ensureVisible ? s.ManagementScrollRevision + 1 : s.ManagementScrollRevision,
        });

    public void SelectAllServices(IReadOnlyList<ServiceInfo> visible)
    {
        var selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < visible.Count; i++)
        {
            selected.Add(visible[i].Name);
        }

        UpdateUi(s => s with { SelectedServices = selected });
    }

    public void OpenServiceDetail(ServiceInfo service) =>
        UpdateUi(s => s with { ServiceDetailName = service.Name, ContextMenu = null });

    public void CloseServiceDetail() => UpdateUi(s => s with { ServiceDetailName = null });

    public void RequestServiceAction(ServiceInfo service, ServiceActionKind action, ServiceStartTypeOption? startType = null)
    {
        if (Runtime.Services is null)
        {
            ShowToast("当前环境不支持服务操作", NoticeKind.Warning);
            return;
        }

        bool isProtected = ManagementProtection.IsProtectedService(service);
        switch (action)
        {
            case ServiceActionKind.Start:
                _ = RunServiceOperationAsync(service.Name, store => store.StartAsync(service.Name), "已发送启动请求");
                break;
            case ServiceActionKind.Pause:
                _ = RunServiceOperationAsync(service.Name, store => store.PauseAsync(service.Name), "已发送暂停请求");
                break;
            case ServiceActionKind.Resume:
                _ = RunServiceOperationAsync(service.Name, store => store.ResumeAsync(service.Name), "已发送恢复请求");
                break;
            case ServiceActionKind.Stop:
                ConfirmAction(
                    "停止服务",
                    "将停止服务“" + service.DisplayName + "”" + (isProtected ? "。该服务属于受保护的系统服务，停止后可能影响系统网络、音频或安全功能。" : "。依赖此服务的其他服务可能一并受影响。"),
                    "停止服务",
                    destructive: true,
                    () => RunServiceOperationAsync(service.Name, store => store.StopAsync(service.Name), "已发送停止请求"));
                break;
            case ServiceActionKind.Restart:
                ConfirmAction(
                    "重启服务",
                    "将重启服务“" + service.DisplayName + "”" + (isProtected ? "。该服务属于受保护的系统服务，重启期间相关系统功能会短暂不可用。" : "。"),
                    "重启服务",
                    destructive: false,
                    () => RunServiceOperationAsync(service.Name, store => store.RestartAsync(service.Name), "已发送重启请求"));
                break;
            case ServiceActionKind.Delete:
                ConfirmAction(
                    "删除服务",
                    "将删除服务“" + service.DisplayName + "”（" + service.Name + "）。删除后需要重新安装对应软件才能恢复，不会删除程序文件。",
                    "继续",
                    destructive: true,
                    () =>
                    {
                        ConfirmAction(
                            "再次确认删除服务",
                            "请再次确认删除“" + service.DisplayName + "”。此操作不可撤销。",
                            "删除服务",
                            destructive: true,
                            () => RunServiceOperationAsync(service.Name, store => store.DeleteAsync(service.Name), "服务已删除"));
                        return Task.CompletedTask;
                    });
                break;
        }

        _ = startType;
    }

    public void RequestServiceStartType(ServiceInfo service, ServiceStartTypeOption option)
    {
        if (Runtime.Services is null)
        {
            ShowToast("当前环境不支持服务操作", NoticeKind.Warning);
            return;
        }

        _ = SetServiceStartTypeAsync(service.Name, option);
    }

    public void RequestServiceBatchAction(ServiceActionKind action, IReadOnlyList<ServiceInfo> services)
    {
        if (services.Count == 0)
        {
            ShowToast("请先选择服务", NoticeKind.Info);
            return;
        }

        if (Runtime.Services is null)
        {
            ShowToast("当前环境不支持服务操作", NoticeKind.Warning);
            return;
        }

        if (services.Count == 1 || action is ServiceActionKind.Start or ServiceActionKind.Pause or ServiceActionKind.Resume)
        {
            for (int i = 0; i < services.Count; i++)
            {
                RequestServiceAction(services[i], action);
            }

            return;
        }

        string title = action switch
        {
            ServiceActionKind.Stop => "停止服务",
            ServiceActionKind.Restart => "重启服务",
            _ => "服务操作",
        };
        bool protectedAny = false;
        for (int i = 0; i < services.Count; i++)
        {
            protectedAny |= ManagementProtection.IsProtectedService(services[i]);
        }

        string message = "将对 " + services.Count.ToString(CultureInfo.InvariantCulture) + " 个服务执行“" + title + "”"
            + (protectedAny ? "，其中包含受保护的系统服务，可能影响系统功能。" : "。");
        ConfirmAction(title, message, title, action == ServiceActionKind.Stop, async () =>
        {
            int success = 0;
            CommandOutcome? firstFailure = null;
            for (int i = 0; i < services.Count; i++)
            {
                ServiceInfo service = services[i];
                CommandOutcome outcome = action switch
                {
                    ServiceActionKind.Stop => await Runtime.Services.StopAsync(service.Name).ConfigureAwait(false),
                    ServiceActionKind.Restart => await Runtime.Services.RestartAsync(service.Name).ConfigureAwait(false),
                    _ => CommandOutcome.Ok(),
                };
                if (outcome.Success)
                {
                    success++;
                }
                else
                {
                    firstFailure ??= outcome;
                }
            }

            if (firstFailure is not null)
            {
                HandleOutcome(firstFailure, string.Empty);
            }
            else
            {
                ShowToast("已完成 " + success.ToString(CultureInfo.InvariantCulture) + " 个服务操作", NoticeKind.Success);
            }

            await LoadServicesAsync().ConfigureAwait(false);
        });
    }

    public async Task OpenFileLocationAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowToast("缺少文件路径", NoticeKind.Warning);
            return;
        }

        CommandOutcome outcome = await Runtime.Actions.ExecuteAsync(new ProcessCommand
        {
            Kind = ProcessCommandKind.OpenFileLocation,
            ExecutablePath = path,
        }).ConfigureAwait(false);
        HandleOutcome(outcome, "已在资源管理器中定位文件");
    }

    private async Task SetServiceStartTypeAsync(string name, ServiceStartTypeOption option)
    {
        if (Runtime.Services is null)
        {
            return;
        }

        CommandOutcome outcome = await Runtime.Services.SetStartTypeAsync(name, option).ConfigureAwait(false);
        HandleOutcome(outcome, "已更新启动类型");
        if (outcome.Success)
        {
            await LoadServicesAsync().ConfigureAwait(false);
        }
    }

    private async Task RunServiceOperationAsync(string name, Func<IServiceStore, ValueTask<CommandOutcome>> operation, string successMessage)
    {
        if (Runtime.Services is null)
        {
            return;
        }

        try
        {
            CommandOutcome outcome = await operation(Runtime.Services).ConfigureAwait(false);
            HandleOutcome(outcome, successMessage);
            if (outcome.Success)
            {
                await LoadServicesAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("服务操作失败", NoticeKind.Error);
        }
    }

    public void OpenServicesConsole()
    {
        if (OpenServicesConsoleAsync is null)
        {
            ShowToast("当前环境无法打开服务管理器", NoticeKind.Warning);
            return;
        }

        _ = OpenServicesConsoleAsync();
    }

    // ---- startup ----

    public async Task LoadStartupAsync()
    {
        if (Interlocked.Exchange(ref _startupLoadInFlight, 1) == 1)
        {
            return;
        }

        try
        {
            if (Runtime.Startup is null)
            {
                StartupError.Value = "当前环境不支持启动项枚举";
                return;
            }

            StartupLoading.Value = true;
            Result<IReadOnlyList<StartupItem>> result = await Runtime.Startup.QueryAsync().ConfigureAwait(false);
            if (result.IsSuccess)
            {
                StartupItems.Value = result.Value;
                StartupError.Value = null;
                PruneStartupSelection(result.Value);
            }
            else
            {
                StartupError.Value = result.Error?.Message ?? "读取启动项失败";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            StartupError.Value = "读取启动项失败";
        }
        finally
        {
            StartupLoading.Value = false;
            Interlocked.Exchange(ref _startupLoadInFlight, 0);
        }
    }

    private void PruneStartupSelection(IReadOnlyList<StartupItem> items)
    {
        UiState ui = Ui.Peek();
        if (ui.SelectedStartup.Count == 0)
        {
            return;
        }

        var live = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < items.Count; i++)
        {
            live.Add(items[i].Id);
        }

        bool removed = false;
        foreach (string id in ui.SelectedStartup)
        {
            if (!live.Contains(id))
            {
                removed = true;
                break;
            }
        }

        if (removed)
        {
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ui.SelectedStartup)
            {
                if (live.Contains(id))
                {
                    next.Add(id);
                }
            }

            Ui.Update(s => s with { SelectedStartup = next });
        }
    }

    public void SetStartupSearch(string search) => UpdateUi(s => s with { StartupSearch = search ?? string.Empty });

    public void SetStartupStatusFilter(StartupStatusFilter filter) => UpdateUi(s => s with { StartupStatusFilter = filter, ContextMenu = null });

    public void SetStartupLocationFilter(StartupLocationFilter filter) => UpdateUi(s => s with { StartupLocationFilter = filter, ContextMenu = null });

    public void SetStartupSort(StartupSortKey key)
    {
        UiState ui = Ui.Peek();
        bool descending = ui.StartupSortKey == key && !ui.StartupSortDescending;
        UpdateUi(s => s with { StartupSortKey = key, StartupSortDescending = descending });
    }

    public void ToggleStartupSelection(string id, bool additive)
    {
        UiState ui = Ui.Peek();
        var selected = additive ? new HashSet<string>(ui.SelectedStartup, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        if (!selected.Remove(id))
        {
            selected.Add(id);
        }

        UpdateUi(s => s with { SelectedStartup = selected });
    }

    public void SelectOnlyStartup(string id, bool ensureVisible = false) =>
        UpdateUi(s => s with
        {
            SelectedStartup = new HashSet<string>(StringComparer.Ordinal) { id },
            ContextMenu = null,
            ManagementScrollKey = ensureVisible ? id : s.ManagementScrollKey,
            ManagementScrollRevision = ensureVisible ? s.ManagementScrollRevision + 1 : s.ManagementScrollRevision,
        });

    public void SelectAllStartup(IReadOnlyList<StartupItem> visible)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < visible.Count; i++)
        {
            selected.Add(visible[i].Id);
        }

        UpdateUi(s => s with { SelectedStartup = selected });
    }

    public void OpenStartupDetail(StartupItem item) =>
        UpdateUi(s => s with { StartupDetailId = item.Id, ContextMenu = null });

    public void CloseStartupDetail() => UpdateUi(s => s with { StartupDetailId = null });

    public void RequestToggleStartup(StartupItem item)
    {
        if (Runtime.Startup is null)
        {
            ShowToast("当前环境不支持启动项操作", NoticeKind.Warning);
            return;
        }

        bool enable = !item.IsEnabled;
        if (enable)
        {
            _ = SetStartupEnabledAsync(item, true);
            return;
        }

        ConfirmAction(
            "禁用启动项",
            "将禁用启动项“" + item.Name + "”。禁用后下次登录 Windows 时不会自动运行，可随时重新启用。",
            "禁用",
            destructive: true,
            () => SetStartupEnabledAsync(item, false));
    }

    private async Task SetStartupEnabledAsync(StartupItem item, bool enabled)
    {
        if (Runtime.Startup is null)
        {
            return;
        }

        try
        {
            CommandOutcome outcome = await Runtime.Startup.SetEnabledAsync(item, enabled).ConfigureAwait(false);
            HandleOutcome(outcome, enabled ? "已启用启动项" : "已禁用启动项");
            if (outcome.Success)
            {
                await LoadStartupAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("启动项操作失败", NoticeKind.Error);
        }
    }

    public void RequestStartupBatchToggle(bool enable, IReadOnlyList<StartupItem> items)
    {
        if (items.Count == 0)
        {
            ShowToast("请先选择启动项", NoticeKind.Info);
            return;
        }

        if (Runtime.Startup is null)
        {
            ShowToast("当前环境不支持启动项操作", NoticeKind.Warning);
            return;
        }

        if (enable)
        {
            _ = SetStartupBatchEnabledAsync(items, true);
            return;
        }

        ConfirmAction(
            "禁用启动项",
            "将禁用 " + items.Count.ToString(CultureInfo.InvariantCulture) + " 个启动项。禁用后下次登录 Windows 时不会自动运行，可随时重新启用。",
            "禁用",
            destructive: true,
            () => SetStartupBatchEnabledAsync(items, false));
    }

    private async Task SetStartupBatchEnabledAsync(IReadOnlyList<StartupItem> items, bool enabled)
    {
        if (Runtime.Startup is null)
        {
            return;
        }

        int success = 0;
        CommandOutcome? firstFailure = null;
        for (int i = 0; i < items.Count; i++)
        {
            try
            {
                CommandOutcome outcome = await Runtime.Startup.SetEnabledAsync(items[i], enabled).ConfigureAwait(false);
                if (outcome.Success)
                {
                    success++;
                }
                else
                {
                    firstFailure ??= outcome;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                firstFailure ??= CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "启动项操作失败", "startup");
            }
        }

        if (firstFailure is not null)
        {
            HandleOutcome(firstFailure, string.Empty);
        }
        else
        {
            ShowToast((enabled ? "已启用 " : "已禁用 ") + success.ToString(CultureInfo.InvariantCulture) + " 个启动项", NoticeKind.Success);
        }

        await LoadStartupAsync().ConfigureAwait(false);
    }

    public void RequestDeleteStartup(StartupItem item)
    {
        if (Runtime.Startup is null)
        {
            ShowToast("当前环境不支持启动项操作", NoticeKind.Warning);
            return;
        }

        if (item.Location == StartupLocationKind.AppPackage)
        {
            ShowToast("应用包启动项只能禁用，不能删除", NoticeKind.Info);
            return;
        }

        ConfirmAction(
            "删除启动项",
            "将删除启动项“" + item.Name + "”。" + (item.Location == StartupLocationKind.StartupFolderUser || item.Location == StartupLocationKind.StartupFolderCommon
                ? "快捷方式会移至回收站，不会删除程序文件。"
                : "不会删除程序文件。"),
            "继续",
            destructive: true,
            () =>
            {
                ConfirmAction(
                    "再次确认删除启动项",
                    "请再次确认删除“" + item.Name + "”。",
                    "删除启动项",
                    destructive: true,
                    () => DeleteStartupAsync(item));
                return Task.CompletedTask;
            });
    }

    private async Task DeleteStartupAsync(StartupItem item)
    {
        if (Runtime.Startup is null)
        {
            return;
        }

        try
        {
            CommandOutcome outcome = await Runtime.Startup.DeleteAsync(item).ConfigureAwait(false);
            HandleOutcome(outcome, "已删除启动项");
            if (outcome.Success)
            {
                Ui.Update(s =>
                {
                    var selected = new HashSet<string>(s.SelectedStartup, StringComparer.Ordinal);
                    selected.Remove(item.Id);
                    return s with { SelectedStartup = selected, StartupDetailId = s.StartupDetailId == item.Id ? null : s.StartupDetailId };
                });
                await LoadStartupAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("删除启动项失败", NoticeKind.Error);
        }
    }

    // ---- connections ----

    public async Task LoadConnectionsAsync()
    {
        if (Interlocked.Exchange(ref _connectionsLoadInFlight, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _lastConnectionsRefreshMs, Environment.TickCount64);
        try
        {
            if (Runtime.Connections is null)
            {
                ConnectionsError.Value = "当前环境不支持连接枚举";
                return;
            }

            ConnectionsLoading.Value = true;
            Result<IReadOnlyList<ConnectionInfo>> result = await Runtime.Connections.QueryAsync().ConfigureAwait(false);
            if (result.IsSuccess)
            {
                IReadOnlyList<ConnectionInfo> enriched = EnrichConnections(result.Value);
                Connections.Value = enriched;
                ConnectionsError.Value = null;
                PruneConnectionSelection(enriched);
            }
            else
            {
                ConnectionsError.Value = result.Error?.Message ?? "读取连接失败";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ConnectionsError.Value = "读取连接失败";
        }
        finally
        {
            ConnectionsLoading.Value = false;
            Interlocked.Exchange(ref _connectionsLoadInFlight, 0);
        }
    }

    private IReadOnlyList<ConnectionInfo> EnrichConnections(IReadOnlyList<ConnectionInfo> connections)
    {
        if (connections.Count == 0)
        {
            return connections;
        }

        IReadOnlyDictionary<ProcessKey, ProcessMetadata> metadata = Runtime.Metadata.Snapshot();
        var result = new ConnectionInfo[connections.Count];
        for (int i = 0; i < connections.Count; i++)
        {
            ConnectionInfo item = connections[i];
            ProcessMetadata? meta = null;
            if (item.OwnerKey is { } key)
            {
                metadata.TryGetValue(key, out meta);
            }

            string? path = !string.IsNullOrWhiteSpace(item.ProcessPath) ? item.ProcessPath : meta?.Path;
            string? displayName = !string.IsNullOrWhiteSpace(item.ProcessDisplayName) ? item.ProcessDisplayName : meta?.DisplayName;
            string? applicationName = !string.IsNullOrWhiteSpace(item.ProcessApplicationName)
                ? item.ProcessApplicationName
                : meta?.ApplicationName ?? displayName;
            if (path == item.ProcessPath && displayName == item.ProcessDisplayName && applicationName == item.ProcessApplicationName)
            {
                result[i] = item;
            }
            else
            {
                result[i] = item with
                {
                    ProcessPath = path,
                    ProcessDisplayName = displayName,
                    ProcessApplicationName = applicationName,
                };
            }
        }

        return result;
    }

    private void PruneConnectionSelection(IReadOnlyList<ConnectionInfo> connections)
    {
        UiState ui = Ui.Peek();
        if (ui.SelectedConnections.Count == 0)
        {
            return;
        }

        var live = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < connections.Count; i++)
        {
            live.Add(connections[i].Id);
        }

        bool removed = false;
        foreach (string id in ui.SelectedConnections)
        {
            if (!live.Contains(id))
            {
                removed = true;
                break;
            }
        }

        if (removed)
        {
            var next = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ui.SelectedConnections)
            {
                if (live.Contains(id))
                {
                    next.Add(id);
                }
            }

            Ui.Update(s => s with { SelectedConnections = next, ConnectionDetailId = s.ConnectionDetailId is not null && !live.Contains(s.ConnectionDetailId) ? null : s.ConnectionDetailId });
        }
    }

    public void SetConnectionSearch(string search) => UpdateUi(s => s with { ConnectionSearch = search ?? string.Empty });

    public void SetConnectionFilter(ConnectionFilter filter) => UpdateUi(s => s with { ConnectionFilter = filter, ContextMenu = null });

    public void SetConnectionSort(ConnectionSortKey key)
    {
        UiState ui = Ui.Peek();
        bool descending = ui.ConnectionSortKey == key && !ui.ConnectionSortDescending;
        UpdateUi(s => s with { ConnectionSortKey = key, ConnectionSortDescending = descending });
    }

    public void SetConnectionGrouped(bool grouped)
    {
        UpdateUi(s => s with { ConnectionGrouped = grouped, ContextMenu = null });
        Settings.Connections.Grouped = grouped;
        _ = SaveSettingsAsync();
    }

    public void SetConnectionHideSystem(bool hide)
    {
        UpdateUi(s => s with { ConnectionHideSystem = hide, ContextMenu = null });
        Settings.Connections.HideSystem = hide;
        _ = SaveSettingsAsync();
    }

    public void ToggleConnectionGroupCollapsed(string key)
    {
        UiState ui = Ui.Peek();
        var collapsed = new HashSet<string>(ui.CollapsedConnectionGroups, StringComparer.OrdinalIgnoreCase);
        if (!collapsed.Remove(key))
        {
            collapsed.Add(key);
        }

        UpdateUi(s => s with { CollapsedConnectionGroups = collapsed });
        Settings.Connections.CollapsedGroups = new List<string>(collapsed);
        _ = SaveSettingsAsync();
    }

    public async Task LoadDetailServicesAsync(ProcessKey key, string processName)
    {
        if (!string.Equals(processName, "svchost.exe", StringComparison.OrdinalIgnoreCase) || Runtime.Services is null)
        {
            DetailHostedServices.Value = Array.Empty<ServiceInfo>();
            return;
        }

        _detailServicesKey = key;
        long requestId = Interlocked.Increment(ref _detailServicesQueryId);
        try
        {
            Result<IReadOnlyList<ServiceInfo>> result = await Runtime.Services.QueryAllAsync().ConfigureAwait(false);
            if (Volatile.Read(ref _detailServicesQueryId) == requestId
                && _detailServicesKey is { } current && current.Equals(key))
            {
                var hosted = new List<ServiceInfo>();
                if (result.IsSuccess)
                {
                    for (int i = 0; i < result.Value.Count; i++)
                    {
                        ServiceInfo service = result.Value[i];
                        if (service.Pid == key.Pid)
                        {
                            hosted.Add(service);
                        }
                    }
                }

                DetailHostedServices.Value = hosted;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Volatile.Read(ref _detailServicesQueryId) == requestId)
            {
                DetailHostedServices.Value = Array.Empty<ServiceInfo>();
            }
        }
    }

    public void ToggleConnectionSelection(string id, bool additive)
    {
        UiState ui = Ui.Peek();
        var selected = additive ? new HashSet<string>(ui.SelectedConnections, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        if (!selected.Remove(id))
        {
            selected.Add(id);
        }

        UpdateUi(s => s with { SelectedConnections = selected });
    }

    public void SelectOnlyConnection(string id, bool ensureVisible = false) =>
        UpdateUi(s => s with
        {
            SelectedConnections = new HashSet<string>(StringComparer.Ordinal) { id },
            ContextMenu = null,
            ManagementScrollKey = ensureVisible ? id : s.ManagementScrollKey,
            ManagementScrollRevision = ensureVisible ? s.ManagementScrollRevision + 1 : s.ManagementScrollRevision,
        });

    public void SelectAllConnections(IReadOnlyList<ConnectionInfo> visible)
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < visible.Count; i++)
        {
            selected.Add(visible[i].Id);
        }

        UpdateUi(s => s with { SelectedConnections = selected });
    }

    public void OpenConnectionDetail(ConnectionInfo connection) =>
        UpdateUi(s => s with { ConnectionDetailId = connection.Id, ContextMenu = null });

    public void CloseConnectionDetail() => UpdateUi(s => s with { ConnectionDetailId = null });

    public void RequestDisconnectConnections(IReadOnlyList<ConnectionInfo> connections)
    {
        if (connections.Count == 0)
        {
            ShowToast("请先选择连接", NoticeKind.Info);
            return;
        }

        for (int i = 0; i < connections.Count; i++)
        {
            if (!connections[i].CanDisconnect)
            {
                ShowToast("仅支持断开 IPv4 TCP 连接；IPv6/UDP 不提供强制断开", NoticeKind.Warning);
                return;
            }
        }

        if (Runtime.Connections is null)
        {
            ShowToast("当前环境不支持断开连接", NoticeKind.Warning);
            return;
        }

        ConfirmAction(
            "断开连接",
            "将断开 " + connections.Count.ToString(CultureInfo.InvariantCulture) + " 个 IPv4 TCP 连接，相关应用可能会自动重连。",
            connections.Count > 1 ? "断开 " + connections.Count.ToString(CultureInfo.InvariantCulture) + " 个连接" : "断开连接",
            destructive: true,
            () => DisconnectConnectionsAsync(connections));
    }

    private async Task DisconnectConnectionsAsync(IReadOnlyList<ConnectionInfo> connections)
    {
        if (Runtime.Connections is null)
        {
            return;
        }

        int success = 0;
        CommandOutcome? firstFailure = null;
        for (int i = 0; i < connections.Count; i++)
        {
            try
            {
                CommandOutcome outcome = await Runtime.Connections.DisconnectAsync(connections[i]).ConfigureAwait(false);
                if (outcome.Success)
                {
                    success++;
                }
                else
                {
                    firstFailure ??= outcome;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                firstFailure ??= CommandOutcome.Fail(WinTaskErrorCodes.SourceFailed, "断开连接失败", "disconnect");
            }
        }

        if (firstFailure is not null)
        {
            HandleOutcome(firstFailure, string.Empty);
        }
        else
        {
            ShowToast("已断开 " + success.ToString(CultureInfo.InvariantCulture) + " 个连接", NoticeKind.Success);
        }

        await LoadConnectionsAsync().ConfigureAwait(false);
    }

    public ProcessRowView? NavigateToProcess(ProcessKey? key, uint pid, string? label = null)
    {
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        ProcessRowView? match = null;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView row = rows[i];
            if (key is { } expected && row.Key.Equals(expected))
            {
                match = row;
                break;
            }

            if (key is null && pid != 0 && row.Pid == pid)
            {
                match = row;
                break;
            }
        }

        if (match is null)
        {
            ShowToast("进程已退出或不在当前快照中", NoticeKind.Info);
            return null;
        }

        ProcessRowView target = match.Value;
        ProcessKey targetKey = target.Key;
        SnapshotView currentSnapshot = Snapshot.Peek();
        ProcessGroupingMode groupingMode = Settings.ProcessTable.GroupingMode;
        string groupKey = groupingMode == ProcessGroupingMode.AppIdentityTree
            ? EnsureGroupingModel(currentSnapshot, groupingMode).TryGetRowGroupKey(targetKey, out string modelKey)
                ? modelKey
                : ProcessViewLogic.GroupKeyOf(target, groupingMode)
            : ProcessViewLogic.GroupKeyOf(target, groupingMode);
        UiState ui = Ui.Peek();
        var collapsedGroups = new HashSet<string>(ui.CollapsedGroups, StringComparer.OrdinalIgnoreCase);
        collapsedGroups.Remove(groupKey);
        Ui.Update(s => s with
        {
            Page = AppPage.Processes,
            Search = string.Empty,
            Selected = [targetKey],
            Anchor = targetKey,
            CollapsedGroups = collapsedGroups,
            ContextMenu = null,
            AppMenuOpen = false,
            ClassicMenu = null,
            ServiceDetailName = null,
            StartupDetailId = null,
            ConnectionDetailId = null,
        });
        Settings.ProcessTable.SelectedPage = AppPage.Processes;
        _ = SaveSettingsAsync();

        ProcessViewRow[] viewRows = BuildViewRows();
        for (int i = 0; i < viewRows.Length; i++)
        {
            if (viewRows[i].IsProcess && viewRows[i].Key.Equals(targetKey))
            {
                int index = i;
                Ui.Update(s => s with { ScrollToIndex = index, ScrollRevision = s.ScrollRevision + 1 });
                break;
            }
        }

        ShowToast(label is null ? "已定位到进程" : "已定位到进程：" + label, NoticeKind.Success);
        return target;
    }

    /// <summary>Navigates to and opens the current row for a palette hit, rejecting exited or reused keys.</summary>
    public void OpenProcessFromPalette(ProcessKey key, uint pid, string? label = null)
    {
        if (NavigateToProcess(key, pid, label) is { } current)
        {
            OpenDetail(current);
        }
    }

    public void RequestEndConnectionProcess(ConnectionInfo connection)
    {
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        ProcessRowView? match = null;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView row = rows[i];
            if (connection.OwnerKey is { } owner && row.Key.Equals(owner))
            {
                match = row;
                break;
            }

            if (connection.OwnerKey is null && row.Pid == connection.Pid)
            {
                match = row;
                break;
            }
        }

        if (match is null)
        {
            ShowToast("进程已退出或不在当前快照中", NoticeKind.Info);
            return;
        }

        ProcessRowView target = match.Value;
        _ = RequestCommandAsync(CreateCommand(ProcessCommandKind.EndProcess, target), target.ToRow());
    }

    // ---- file occupancy ----

    public void OpenFileOccupancy(string? path = null)
    {
        string nextPath = path ?? string.Empty;
        Ui.Update(s => ClearModals(s) with
        {
            FileOccupancyOpen = true,
            FileOccupancyPath = string.IsNullOrWhiteSpace(nextPath) ? s.FileOccupancyPath : nextPath,
            FileOccupancyResult = null,
            FileOccupancyError = null,
            FileOccupancyBusy = false,
            FileOccupancyPercent = 0,
            FileOccupancyStage = string.Empty,
        });
        if (!string.IsNullOrWhiteSpace(nextPath))
        {
            _ = QueryFileOccupancyAsync(nextPath);
        }
    }

    public void CloseFileOccupancyDialog()
    {
        _occupancyQueryId++;
        _occupancyCancellation?.Cancel();
        Ui.Update(s => s with { FileOccupancyOpen = false, FileOccupancyBusy = false, FileOccupancyResult = null, FileOccupancyError = null });
    }

    public void SetFileOccupancyPath(string path) => UpdateUi(s => s with { FileOccupancyPath = path ?? string.Empty });

    public void SetFileOccupancyRecursive(bool recursive) => UpdateUi(s => s with { FileOccupancyRecursive = recursive });

    public async Task BrowseFileOccupancyAsync(bool folder)
    {
        if (PickPathAsync is null)
        {
            ShowToast("当前环境不支持文件选择，请直接输入或拖入路径", NoticeKind.Info);
            return;
        }

        try
        {
            string? path = await PickPathAsync(folder).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(path))
            {
                UpdateUi(s => s with { FileOccupancyPath = path! });
                await QueryFileOccupancyAsync(path!).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("选择文件失败", NoticeKind.Warning);
        }
    }

    public async Task QueryFileOccupancyAsync(string? explicitPath = null)
    {
        string path = (explicitPath ?? Ui.Peek().FileOccupancyPath).Trim().Trim('"');
        if (path.Length == 0)
        {
            UpdateUi(s => s with { FileOccupancyError = "请输入或拖入文件/文件夹路径" });
            return;
        }

        if (Runtime.FileOccupancy is null)
        {
            UpdateUi(s => s with { FileOccupancyError = "当前环境不支持文件占用查询" });
            return;
        }

        long queryId = Interlocked.Increment(ref _occupancyQueryId);
        _occupancyCancellation?.Cancel();
        _occupancyCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _occupancyCancellation = cts;
        CancellationToken token = cts.Token;
        var context = new RequestContext(queryId, 0, null, token);
        bool recursive = Ui.Peek().FileOccupancyRecursive;
        UpdateUi(s => s with
        {
            FileOccupancyPath = path,
            FileOccupancyBusy = true,
            FileOccupancyError = null,
            FileOccupancyResult = null,
            FileOccupancyPercent = 0,
            FileOccupancyStage = "restart-manager",
        });

        var progress = new InlineOccupancyProgress(update =>
        {
            if (!context.IsCurrent(Volatile.Read(ref _occupancyQueryId), 0))
            {
                return;
            }

            Ui.Update(s => s with
            {
                FileOccupancyPercent = update.Percent,
                FileOccupancyStage = update.Stage,
                FileOccupancyResult = update.PartialOccupants is { Count: > 0 } partial
                    ? new FileOccupancyResult(path, partial, IsPartial: true, TimedOut: false, Array.Empty<string>(), null)
                    : s.FileOccupancyResult,
            });
        });

        try
        {
            Result<FileOccupancyResult> result = await Runtime.FileOccupancy.QueryAsync(path, recursive, allowHandleScan: true, progress, token).ConfigureAwait(false);
            if (!context.IsCurrent(Volatile.Read(ref _occupancyQueryId), 0))
            {
                return;
            }

            if (result.IsSuccess)
            {
                FileOccupancyResult value = result.Value;
                Ui.Update(s => s with
                {
                    FileOccupancyBusy = false,
                    FileOccupancyPercent = 100,
                    FileOccupancyStage = "done",
                    FileOccupancyResult = value,
                    FileOccupancyError = null,
                });
            }
            else
            {
                string message = result.Error?.Message ?? "文件占用查询失败";
                Ui.Update(s => s with { FileOccupancyBusy = false, FileOccupancyError = message });
                ShowToast(message, NoticeKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            if (Volatile.Read(ref _occupancyQueryId) == queryId)
            {
                Ui.Update(s => s with { FileOccupancyBusy = false });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Volatile.Read(ref _occupancyQueryId) == queryId)
            {
                Ui.Update(s => s with { FileOccupancyBusy = false, FileOccupancyError = "文件占用查询失败" });
            }
        }
        finally
        {
            if (ReferenceEquals(_occupancyCancellation, cts))
            {
                _occupancyCancellation = null;
            }

            cts.Dispose();
        }
    }

    public void FileOccupancyGoToProcess(FileOccupant occupant) => NavigateToProcess(occupant.Key, occupant.Pid, occupant.Name);

    public void FileOccupancyEndProcess(FileOccupant occupant)
    {
        ProcessRowCollection rows = Snapshot.Peek().Rows;
        ProcessRowView? match = null;
        for (int i = 0; i < rows.Length; i++)
        {
            ProcessRowView row = rows[i];
            if (occupant.Key is { } key && row.Key.Equals(key))
            {
                match = row;
                break;
            }

            if (occupant.Key is null && row.Pid == occupant.Pid)
            {
                match = row;
                break;
            }
        }

        if (match is null)
        {
            ShowToast("进程已退出或不在当前快照中", NoticeKind.Info);
            return;
        }

        ProcessRowView target = match.Value;
        _ = RequestCommandAsync(CreateCommand(ProcessCommandKind.EndProcess, target), target.ToRow());
    }

    // ---- column chooser / resource display / sheet size ----

    public void OpenColumnDialog() => UpdateUi(s => ClearModals(s) with { ColumnDialogOpen = true, ColumnDialogSearch = string.Empty, ColumnDialogCategory = "all" });

    public void CloseColumnDialog() => UpdateUi(s => s with { ColumnDialogOpen = false });

    public void SetColumnDialogSearch(string search) => UpdateUi(s => s with { ColumnDialogSearch = search ?? string.Empty });

    public void SetColumnDialogCategory(string category) => UpdateUi(s => s with { ColumnDialogCategory = category ?? "all" });

    public void ShowAllColumns()
    {
        UiState ui = Ui.Peek();
        var hidden = new HashSet<ProcessColumnKey>();
        UpdateUi(s => s with { HiddenColumns = hidden });
        PersistColumns(ui.ColumnOrder, hidden, ui.ColumnWidths);
    }

    public void ClearOptionalColumns()
    {
        UiState ui = Ui.Peek();
        var hidden = new HashSet<ProcessColumnKey>();
        for (int i = 0; i < ProcessRow.AllColumns.Count; i++)
        {
            ProcessColumnKey key = ProcessRow.AllColumns[i];
            if (key != ProcessColumnKey.Name)
            {
                hidden.Add(key);
            }
        }

        UpdateUi(s => s with { HiddenColumns = hidden });
        PersistColumns(ui.ColumnOrder, hidden, ui.ColumnWidths);
    }

    public void SetResourceDisplayMode(ResourceDisplayMode mode)
    {
        UpdateUi(s => s with { ResourceMode = mode, ContextMenu = null });
        Settings.ProcessTable.ResourceDisplayMode = mode;
        _ = SaveSettingsAsync();
    }

    /// <summary>Moves a visible column to a visible index (header drag); hidden columns keep their full-order slots.</summary>
    public void MoveColumnTo(ProcessColumnKey key, int targetVisibleIndex)
    {
        UiState ui = Ui.Peek();
        List<ProcessColumnKey> order = ProcessColumnLayout.NormalizeOrder(ui.ColumnOrder);
        var visible = new List<ProcessColumnKey>(order.Count);
        for (int i = 0; i < order.Count; i++)
        {
            if (!ui.HiddenColumns.Contains(order[i]))
            {
                visible.Add(order[i]);
            }
        }

        int current = visible.IndexOf(key);
        if (current < 0 || visible.Count <= 1)
        {
            return;
        }

        int target = Math.Clamp(targetVisibleIndex, 0, visible.Count - 1);
        if (target == current)
        {
            return;
        }

        visible.RemoveAt(current);
        visible.Insert(target, key);
        int visibleIndex = 0;
        for (int i = 0; i < order.Count; i++)
        {
            if (!ui.HiddenColumns.Contains(order[i]))
            {
                order[i] = visible[visibleIndex++];
            }
        }

        UpdateUi(s => s with { ColumnOrder = order, ContextMenu = null });
        PersistColumns(order, ui.HiddenColumns, ui.ColumnWidths);
    }

    public void AutoFitColumn(ProcessColumnKey key)
    {
        if (key == ProcessColumnKey.Name)
        {
            // The name column is the elastic column: auto-fit returns it to flexible fill
            // instead of locking it to a content estimate and leaving blank space on the right.
            ResetColumnWidth(key);
            if (Ui.Peek().ContextMenu is not null)
            {
                UpdateUi(s => s with { ContextMenu = null });
            }

            return;
        }

        SnapshotView snapshot = Snapshot.Peek();
        double width = EstimateColumnWidth(key, snapshot.Rows);
        SetColumnWidth(key, width);
    }

    public void AutoFitAllColumns()
    {
        SnapshotView snapshot = Snapshot.Peek();
        UiState ui = Ui.Peek();
        var widths = new Dictionary<ProcessColumnKey, double>(ui.ColumnWidths);
        widths.Remove(ProcessColumnKey.Name);
        foreach (ProcessColumnKey key in VisibleColumns())
        {
            if (key != ProcessColumnKey.Name)
            {
                widths[key] = EstimateColumnWidth(key, snapshot.Rows);
            }
        }

        Ui.Update(s => s with { ColumnWidths = widths, ContextMenu = null });
        PersistColumns(ui.ColumnOrder, ui.HiddenColumns, widths);
    }

    private static double EstimateColumnWidth(ProcessColumnKey key, ProcessRowCollection rows)
    {
        double maxTextWidth = EstimateTextWidth(ProcessColumnLayout.ShortTitle(key));
        int step = rows.Length > 800 ? rows.Length / 800 : 1;
        for (int i = 0; i < rows.Length; i += step)
        {
            ProcessRowView row = rows[i];
            string text = key switch
            {
                ProcessColumnKey.Name => row.Name,
                ProcessColumnKey.Status => row.Status,
                ProcessColumnKey.Cpu => MetricFormatter.FormatPercent(row.CpuPercent),
                ProcessColumnKey.CpuUtility => MetricFormatter.FormatPercent(row.CpuUtilityPercent),
                ProcessColumnKey.Memory => MetricFormatter.FormatProcessMemory(row.MemoryBytes),
                ProcessColumnKey.Disk => MetricFormatter.FormatBytesPerSecond(row.DiskBytesPerSecond),
                ProcessColumnKey.Network => MetricFormatter.FormatNetworkRate(row.NetworkMbps),
                ProcessColumnKey.Gpu => MetricFormatter.FormatPercent(row.GpuPercent),
                ProcessColumnKey.Power => MetricFormatter.FormatPowerLevel(row.Power),
                ProcessColumnKey.Pid => row.Pid.ToString(CultureInfo.InvariantCulture),
                ProcessColumnKey.UserName => row.UserName ?? "—",
                ProcessColumnKey.SessionId => row.SessionId.ToString(CultureInfo.InvariantCulture),
                ProcessColumnKey.Priority => row.Priority.ToString(),
                ProcessColumnKey.Threads => row.ThreadCount.ToString(CultureInfo.InvariantCulture),
                ProcessColumnKey.Handles => row.HandleCount.ToString(CultureInfo.InvariantCulture),
                ProcessColumnKey.WorkingSet => MetricFormatter.FormatBytes(row.WorkingSetBytes),
                ProcessColumnKey.Commit => MetricFormatter.FormatBytes(row.CommitBytes),
                ProcessColumnKey.DiskRead => MetricFormatter.FormatBytesPerSecond(row.ReadBytesPerSecond),
                ProcessColumnKey.DiskWrite => MetricFormatter.FormatBytesPerSecond(row.WriteBytesPerSecond),
                ProcessColumnKey.NetworkSend => MetricFormatter.FormatBytesPerSecond(row.NetworkSendBytesPerSecond),
                ProcessColumnKey.NetworkReceive => MetricFormatter.FormatBytesPerSecond(row.NetworkReceiveBytesPerSecond),
                ProcessColumnKey.GpuEngine => row.GpuEngine ?? "—",
                ProcessColumnKey.GpuMemory => MetricFormatter.FormatBytes(row.GpuDedicatedMemoryBytes),
                ProcessColumnKey.StartTime => row.StartTimeUtc?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) ?? "—",
                ProcessColumnKey.CommandLine => row.CommandLine ?? "—",
                ProcessColumnKey.Publisher => row.Publisher ?? "—",
                ProcessColumnKey.Path => row.Path ?? "—",
                ProcessColumnKey.ParentPid => row.ParentPid.ToString(CultureInfo.InvariantCulture),
                ProcessColumnKey.Signature => row.Signature ?? "—",
                _ => string.Empty,
            };
            double textWidth = EstimateTextWidth(text);
            if (textWidth > maxTextWidth)
            {
                maxTextWidth = textWidth;
            }
        }

        return ProcessColumnLayout.ClampWidth(key, Math.Min(420, maxTextWidth + 24));
    }

    private static double EstimateTextWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        double width = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            width += c switch
            {
                >= '\u2E80' => 12.8,
                >= 'A' and <= 'Z' => 8.1,
                >= '0' and <= '9' => 7.5,
                ' ' => 3.8,
                '.' or ',' or ':' or '/' or '%' or '·' or '-' or '(' or ')' => 4.4,
                >= 'a' and <= 'z' => 7.0,
                _ => 7.2,
            };
        }

        return width;
    }

    public void SetDetailSheetWidth(double width, bool persist = true)
    {
        double clamped = ResizeConstraints.ClampSheetWidth(width);
        UpdateUi(s => s with { DetailSheetWidth = clamped });
        Settings.ProcessTable.DetailSheetWidth = clamped;
        if (persist)
        {
            _ = SaveSettingsAsync();
        }
    }

    public void SetDetailSheetHeightPercent(double percent, bool persist = true)
    {
        double clamped = ResizeConstraints.ClampSheetHeightPercent(percent);
        UpdateUi(s => s with { DetailSheetHeightPercent = clamped });
        Settings.ProcessTable.DetailSheetHeightPercent = clamped;
        if (persist)
        {
            _ = SaveSettingsAsync();
        }
    }

    public void CommitDetailSheetSize() => _ = SaveSettingsAsync();

    // ---- advanced process operations ----

    public async Task OpenAdvancedDialogAsync(ProcessRow row)
    {
        long queryId = Interlocked.Increment(ref _advancedQueryId);
        var context = new RequestContext(queryId, 0, row.Key, CancellationToken.None);
        Ui.Update(s => ClearModals(s) with { AdvancedKey = row.Key, AdvancedOptions = null, AdvancedError = null });
        if (Runtime.ProcessAdvanced is null)
        {
            UpdateUi(s => s.AdvancedKey == row.Key ? s with { AdvancedError = "当前环境不支持高级进程操作" } : s);
            return;
        }

        try
        {
            Result<ProcessAdvancedOptions> result = await Runtime.ProcessAdvanced.QueryAsync(row.Key).ConfigureAwait(false);
            if (!context.IsCurrent(Volatile.Read(ref _advancedQueryId), 0, row.Key))
            {
                return;
            }

            if (result.IsSuccess)
            {
                ProcessAdvancedOptions options = result.Value;
                Ui.Update(s => context.IsCurrent(Volatile.Read(ref _advancedQueryId), 0, row.Key) && s.AdvancedKey == row.Key
                    ? s with
                    {
                        AdvancedOptions = options,
                        AdvancedError = null,
                        AdvancedAffinityMask = options.AffinityMask,
                        AdvancedIoPriority = options.IoPriority,
                        AdvancedMemoryPriority = options.MemoryPriority,
                        AdvancedCpuSets = new HashSet<int>(options.CpuSets),
                    }
                    : s);
            }
            else
            {
                string message = result.Error?.Message ?? "无法读取高级选项";
                Ui.Update(s => context.IsCurrent(Volatile.Read(ref _advancedQueryId), 0, row.Key) && s.AdvancedKey == row.Key ? s with { AdvancedError = message } : s);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Ui.Update(s => context.IsCurrent(Volatile.Read(ref _advancedQueryId), 0, row.Key) && s.AdvancedKey == row.Key ? s with { AdvancedError = "无法读取高级选项" } : s);
        }
    }

    public void CloseAdvancedDialog()
    {
        Interlocked.Increment(ref _advancedQueryId);
        UpdateUi(s => s with { AdvancedKey = null, AdvancedOptions = null, AdvancedError = null });
    }

    public void ToggleAdvancedAffinity(int processorIndex)
    {
        UiState ui = Ui.Peek();
        if (processorIndex < 0 || processorIndex >= 64)
        {
            return;
        }

        ulong bit = 1UL << processorIndex;
        UpdateUi(s => s with { AdvancedAffinityMask = s.AdvancedAffinityMask ^ bit });
    }

    public void SetAdvancedIoPriority(IoPriorityLevel level) => UpdateUi(s => s with { AdvancedIoPriority = level });

    public void SetAdvancedMemoryPriority(int priority) => UpdateUi(s => s with { AdvancedMemoryPriority = Math.Clamp(priority, 1, 5) });

    public void ToggleAdvancedCpuSet(int cpuSetId)
    {
        UiState ui = Ui.Peek();
        var next = new HashSet<int>(ui.AdvancedCpuSets);
        if (!next.Remove(cpuSetId))
        {
            next.Add(cpuSetId);
        }

        UpdateUi(s => s with { AdvancedCpuSets = next });
    }

    public async Task ApplyAdvancedOptionsAsync()
    {
        UiState ui = Ui.Peek();
        if (ui.AdvancedKey is not { } key || Runtime.ProcessAdvanced is null)
        {
            return;
        }

        IProcessAdvancedService service = Runtime.ProcessAdvanced;
        var outcomes = new List<CommandOutcome>();
        ProcessAdvancedOptions? original = ui.AdvancedOptions;
        if (original is not null && ui.AdvancedAffinityMask != original.AffinityMask)
        {
            outcomes.Add(await service.SetAffinityAsync(key, ui.AdvancedAffinityMask).ConfigureAwait(false));
        }

        if (original is not null && ui.AdvancedIoPriority != original.IoPriority)
        {
            outcomes.Add(await service.SetIoPriorityAsync(key, ui.AdvancedIoPriority).ConfigureAwait(false));
        }

        if (original is not null && ui.AdvancedMemoryPriority != original.MemoryPriority)
        {
            outcomes.Add(await service.SetMemoryPriorityAsync(key, ui.AdvancedMemoryPriority).ConfigureAwait(false));
        }

        if (original is not null && original.CpuSetsSupported && !SetEquals(original.CpuSets, ui.AdvancedCpuSets))
        {
            outcomes.Add(await service.SetCpuSetsAsync(key, new List<int>(ui.AdvancedCpuSets)).ConfigureAwait(false));
        }

        if (outcomes.Count == 0)
        {
            CloseAdvancedDialog();
            return;
        }

        CommandOutcome? failure = null;
        for (int i = 0; i < outcomes.Count; i++)
        {
            if (!outcomes[i].Success)
            {
                failure ??= outcomes[i];
            }
        }

        if (failure is not null)
        {
            HandleOutcome(failure, string.Empty);
            return;
        }

        ShowToast("已应用高级进程设置", NoticeKind.Success);
        CloseAdvancedDialog();
        RequestSamplingRefresh();
    }

    private static bool SetEquals(IReadOnlyList<int> left, IReadOnlySet<int> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (!right.Contains(left[i]))
            {
                return false;
            }
        }

        return true;
    }

    public void RequestQuickIoPriority(ProcessRow row, IoPriorityLevel level)
    {
        if (Runtime.ProcessAdvanced is null)
        {
            ShowToast("当前环境不支持高级进程操作", NoticeKind.Warning);
            return;
        }

        _ = RunAdvancedSingleAsync(() => Runtime.ProcessAdvanced.SetIoPriorityAsync(row.Key, level), "已更新 I/O 优先级");
    }

    public void RequestQuickMemoryPriority(ProcessRow row, int priority)
    {
        if (Runtime.ProcessAdvanced is null)
        {
            ShowToast("当前环境不支持高级进程操作", NoticeKind.Warning);
            return;
        }

        _ = RunAdvancedSingleAsync(() => Runtime.ProcessAdvanced.SetMemoryPriorityAsync(row.Key, priority), "已更新内存优先级");
    }

    private async Task RunAdvancedSingleAsync(Func<ValueTask<CommandOutcome>> operation, string successMessage)
    {
        try
        {
            CommandOutcome outcome = await operation().ConfigureAwait(false);
            HandleOutcome(outcome, successMessage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("高级进程操作失败", NoticeKind.Error);
        }
    }

    // ---- window operations & picker ----

    public async Task LoadDetailWindowsAsync(ProcessKey key)
    {
        if (Runtime.Windows is null)
        {
            DetailWindows.Value = Array.Empty<WindowInfo>();
            return;
        }

        _detailWindowsKey = key;
        long requestId = Interlocked.Increment(ref _detailWindowsQueryId);
        try
        {
            Result<IReadOnlyList<WindowInfo>> result = await Runtime.Windows.QueryForProcessAsync(key).ConfigureAwait(false);
            if (Volatile.Read(ref _detailWindowsQueryId) == requestId
                && _detailWindowsKey is { } current && current.Equals(key))
            {
                DetailWindows.Value = result.IsSuccess ? result.Value : Array.Empty<WindowInfo>();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (Volatile.Read(ref _detailWindowsQueryId) == requestId)
            {
                DetailWindows.Value = Array.Empty<WindowInfo>();
            }
        }
    }

    public void RequestWindowAction(WindowInfo window, WindowActionKind action)
    {
        if (Runtime.Windows is null)
        {
            ShowToast("当前环境不支持窗口操作", NoticeKind.Warning);
            return;
        }

        if (action == WindowActionKind.Close)
        {
            ConfirmAction(
                "关闭窗口",
                "将向窗口“" + window.Title + "”发送关闭请求。未保存的数据可能丢失。",
                "关闭窗口",
                destructive: true,
                () => RunWindowActionAsync(window, action));
            return;
        }

        _ = RunWindowActionAsync(window, action);
    }

    private async Task RunWindowActionAsync(WindowInfo window, WindowActionKind action)
    {
        if (Runtime.Windows is null)
        {
            return;
        }

        try
        {
            CommandOutcome outcome = await Runtime.Windows.ActAsync(window, action).ConfigureAwait(false);
            HandleOutcome(outcome, "窗口操作完成");
            if (Ui.Peek().DetailKey is { } key)
            {
                await LoadDetailWindowsAsync(key).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("窗口操作失败", NoticeKind.Error);
        }
    }

    public async Task OpenWindowMenuAsync(ProcessRow row, double x, double y)
    {
        if (Runtime.Windows is null)
        {
            ShowToast("当前环境不支持窗口操作", NoticeKind.Warning);
            return;
        }

        Result<IReadOnlyList<WindowInfo>> result = await Runtime.Windows.QueryForProcessAsync(row.Key).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value.Count == 0)
        {
            ShowToast(result.IsSuccess ? "该进程没有可见窗口" : result.Error?.Message ?? "无法读取进程窗口", NoticeKind.Info);
            return;
        }

        IReadOnlyList<WindowInfo> windows = result.Value;
        var items = new List<ContextMenuItem>();
        int max = Math.Min(windows.Count, 3);
        for (int i = 0; i < max; i++)
        {
            WindowInfo window = windows[i];
            string title = window.Title.Length > 22 ? window.Title[..21] + "…" : window.Title;
            if (i > 0)
            {
                items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
            }

            items.Add(new ContextMenuItem("切换到：" + title, Invoke: () => RequestWindowAction(window, WindowActionKind.BringToFront)));
            items.Add(new ContextMenuItem("最小化：" + title, Invoke: () => RequestWindowAction(window, WindowActionKind.Minimize)));
            items.Add(new ContextMenuItem((window.IsMaximized ? "还原：" : "最大化：") + title, Invoke: () => RequestWindowAction(window, window.IsMaximized ? WindowActionKind.Restore : WindowActionKind.Maximize)));
            items.Add(new ContextMenuItem("关闭：" + title, Destructive: true, Invoke: () => RequestWindowAction(window, WindowActionKind.Close)));
        }

        if (windows.Count > max)
        {
            items.Add(new ContextMenuItem(string.Empty, IsSeparator: true));
            items.Add(new ContextMenuItem("在详情面板查看全部窗口", Invoke: () => OpenDetail(row)));
        }

        OpenContextMenu(new ContextMenuModel(items, x, y, "窗口操作"));
    }

    public async Task StartWindowPickerAsync()
    {
        if (Runtime.Windows is null)
        {
            ShowToast("当前环境不支持拾取窗口", NoticeKind.Warning);
            return;
        }

        if (Ui.Peek().WindowPickerActive)
        {
            return;
        }

        long generation = Interlocked.Increment(ref _windowPickerGeneration);
        _windowPickerCancellation?.Cancel();
        _windowPickerCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _windowPickerCancellation = cts;
        CancellationToken token = cts.Token;
        UpdateUi(s => ClearModals(s) with { WindowPickerActive = true });
        try
        {
            Result<WindowInfo?> result = await Runtime.Windows.PickWindowAsync(token).ConfigureAwait(false);
            if (token.IsCancellationRequested || generation != Volatile.Read(ref _windowPickerGeneration))
            {
                return;
            }

            UpdateUi(s => s with { WindowPickerActive = false });
            if (result.IsSuccess && result.Value is { } window)
            {
                NavigateToProcess(window.OwnerKey, window.Pid, window.Title);
            }
            else if (result.IsSuccess)
            {
                ShowToast("未选择窗口", NoticeKind.Info);
            }
            else
            {
                ShowToast(result.Error?.Message ?? "拾取窗口失败", NoticeKind.Warning);
            }
        }
        catch (OperationCanceledException)
        {
            if (generation == Volatile.Read(ref _windowPickerGeneration))
            {
                UpdateUi(s => s with { WindowPickerActive = false });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == Volatile.Read(ref _windowPickerGeneration))
            {
                UpdateUi(s => s with { WindowPickerActive = false });
                ShowToast("拾取窗口失败", NoticeKind.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_windowPickerCancellation, cts))
            {
                _windowPickerCancellation = null;
            }

            cts.Dispose();
        }
    }

    public void CancelWindowPicker()
    {
        Interlocked.Increment(ref _windowPickerGeneration);
        _windowPickerCancellation?.Cancel();
        UpdateUi(s => s with { WindowPickerActive = false });
    }

    // ---- generic action confirmation & outcome handling ----

    public void ConfirmAction(string title, string message, string confirmLabel, bool destructive, Func<Task> action) =>
        Ui.Update(s => ClearModals(s) with { ActionConfirm = new PendingActionConfirmation(title, message, confirmLabel, destructive, action) });

    public void ConfirmActionPending()
    {
        PendingActionConfirmation? pending = Ui.Peek().ActionConfirm;
        if (pending is null)
        {
            return;
        }

        Ui.Update(s => s with { ActionConfirm = null });
        _ = ExecuteActionConfirmationAsync(pending);
    }

    public void CancelActionConfirm() => UpdateUi(s => s with { ActionConfirm = null });

    private async Task ExecuteActionConfirmationAsync(PendingActionConfirmation pending)
    {
        try
        {
            await pending.Action().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ShowToast("操作失败", NoticeKind.Error);
        }
    }

    private void HandleOutcome(CommandOutcome outcome, string successMessage)
    {
        if (outcome.Success)
        {
            ShowToast(string.IsNullOrWhiteSpace(outcome.Message) ? successMessage : outcome.Message!, NoticeKind.Success);
            return;
        }

        string message = outcome.Message ?? "操作失败";
        if (outcome.ErrorCode == WinTaskErrorCodes.NeedsElevation)
        {
            message += "；请在“设置 → 权限”中以管理员身份重启 WinTask 后重试";
        }

        ShowToast(message, outcome.ErrorCode == WinTaskErrorCodes.NeedsElevation ? NoticeKind.Warning : NoticeKind.Error);
    }

    private sealed class InlineOccupancyProgress(Action<FileOccupancyProgress> report) : IProgress<FileOccupancyProgress>
    {
        public void Report(FileOccupancyProgress value) => report(value);
    }

    private bool _sheetDragVertical;
    private double _sheetDragStartX;
    private double _sheetDragStartY;
    private double _sheetDragStartWidth;
    private double _sheetDragStartPercent;
    private double _sheetDragStartPanelHeight;

    public void BeginDetailSheetResize(double x, double y, bool vertical, double panelHeight)
    {
        UiState ui = Ui.Peek();
        _sheetDragVertical = vertical;
        _sheetDragStartX = x;
        _sheetDragStartY = y;
        _sheetDragStartWidth = ui.DetailSheetWidth;
        _sheetDragStartPercent = ui.DetailSheetHeightPercent;
        _sheetDragStartPanelHeight = panelHeight > 0 ? panelHeight : 1;
    }

    public void UpdateDetailSheetResize(double x, double y)
    {
        if (_sheetDragVertical)
        {
            SetDetailSheetWidth(_sheetDragStartWidth + (_sheetDragStartX - x), persist: false);
        }
        else if (_sheetDragStartPanelHeight > 0)
        {
            double delta = _sheetDragStartY - y;
            double factor = (_sheetDragStartPanelHeight + delta) / _sheetDragStartPanelHeight;
            SetDetailSheetHeightPercent(_sheetDragStartPercent * factor, persist: false);
        }
    }

    public void EndDetailSheetResize() => CommitDetailSheetSize();

    public void OpenProcessAdvancedFromContext(ProcessRow row)
    {
        _ = OpenAdvancedDialogAsync(row);
    }
}
