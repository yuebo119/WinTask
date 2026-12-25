using System;
using System.Collections.Generic;
using System.Globalization;
using AwAUI.Platform;
using AwAUI.Svg;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

public static partial class Overlays
{
    internal sealed record PaletteBuildResult(List<PaletteItem> Items, int TotalMatches, Dictionary<PaletteGroup, int> GroupTotals);

    private readonly record struct PaletteGroupResult(PaletteGroup Group, int Total, List<PaletteItem> Items);

    public static List<PaletteItem> BuildPaletteItems(AppModel model, SnapshotView snapshot, UiState ui) =>
        BuildPaletteResult(model, snapshot, ui).Items;

    internal static PaletteBuildResult BuildPaletteResult(AppModel model, SnapshotView snapshot, UiState ui)
    {
        Loc.Use(model.Settings.Language.Preference);
        PaletteQuery query = PaletteQuery.Parse(ui.PaletteQuery);
        if (query.IsEmpty)
        {
            return BuildEmptyPalette(model, snapshot, ui);
        }

        PaletteScope scope = ui.PaletteScope;
        var groups = new List<PaletteGroupResult>(10);
        if (PaletteSearch.InScope(scope, PaletteScope.Pages))
        {
            groups.Add(BuildPageGroup(model, ui, query, GroupCap(scope, PaletteScope.Pages)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Actions))
        {
            groups.Add(BuildActionGroup(model, query, GroupCap(scope, PaletteScope.Actions), quickOnly: false));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Settings))
        {
            groups.Add(BuildSettingGroup(model, query, GroupCap(scope, PaletteScope.Settings), categoriesOnly: false));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Resources))
        {
            groups.Add(BuildResourceGroup(model, snapshot, query, GroupCap(scope, PaletteScope.Resources)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Processes))
        {
            groups.Add(BuildProcessGroup(model, snapshot, query, GroupCap(scope, PaletteScope.Processes)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Services))
        {
            groups.Add(BuildServiceGroup(model, query, GroupCap(scope, PaletteScope.Services)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Startup))
        {
            groups.Add(BuildStartupGroup(model, query, GroupCap(scope, PaletteScope.Startup)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Connections))
        {
            groups.Add(BuildConnectionGroup(model, query, GroupCap(scope, PaletteScope.Connections)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.History))
        {
            groups.Add(BuildHistoryGroup(model, query, GroupCap(scope, PaletteScope.History)));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Rules))
        {
            groups.Add(BuildRuleGroup(model, query, GroupCap(scope, PaletteScope.Rules)));
        }

        return MergeGroups(scope, groups);
    }

    private static int GroupCap(PaletteScope scope, PaletteScope itemScope)
    {
        if (scope != PaletteScope.All)
        {
            return PaletteSearch.MaxVisibleItems;
        }

        return itemScope switch
        {
            PaletteScope.Pages => 6,
            PaletteScope.Actions => 32,
            PaletteScope.Settings => 32,
            PaletteScope.Resources => 24,
            PaletteScope.Processes => 32,
            PaletteScope.Services => 24,
            PaletteScope.Startup => 20,
            PaletteScope.Connections => 24,
            PaletteScope.History => 24,
            _ => 20,
        };
    }

    private static PaletteBuildResult MergeGroups(PaletteScope scope, List<PaletteGroupResult> groups)
    {
        if (groups.Count == 0)
        {
            return new PaletteBuildResult([], 0, new Dictionary<PaletteGroup, int>());
        }

        if (scope != PaletteScope.All)
        {
            PaletteGroupResult single = groups[0];
            var singleTotals = new Dictionary<PaletteGroup, int>(1) { [single.Group] = single.Total };
            return new PaletteBuildResult(single.Items, single.Total, singleTotals);
        }

        int grandTotal = 0;
        var ranked = new List<(PaletteItem Item, int GroupIndex)>();
        for (int g = 0; g < groups.Count; g++)
        {
            PaletteGroupResult group = groups[g];
            grandTotal += group.Total;
            for (int i = 0; i < group.Items.Count; i++)
            {
                ranked.Add((group.Items[i], g));
            }
        }

        if (ranked.Count == 0)
        {
            return new PaletteBuildResult([], grandTotal, new Dictionary<PaletteGroup, int>());
        }

        ranked.Sort(static (left, right) =>
        {
            int score = right.Item.Score.CompareTo(left.Item.Score);
            if (score != 0)
            {
                return score;
            }

            int group = left.GroupIndex.CompareTo(right.GroupIndex);
            return group != 0 ? group : left.Item.Order.CompareTo(right.Item.Order);
        });
        if (ranked.Count > PaletteSearch.MaxVisibleItems)
        {
            ranked.RemoveRange(PaletteSearch.MaxVisibleItems, ranked.Count - PaletteSearch.MaxVisibleItems);
        }

        var keepCounts = new int[groups.Count];
        var seen = new bool[groups.Count];
        var groupOrder = new List<int>(groups.Count);
        for (int i = 0; i < ranked.Count; i++)
        {
            int groupIndex = ranked[i].GroupIndex;
            keepCounts[groupIndex]++;
            if (!seen[groupIndex])
            {
                seen[groupIndex] = true;
                groupOrder.Add(groupIndex);
            }
        }

        var items = new List<PaletteItem>(ranked.Count);
        var totals = new Dictionary<PaletteGroup, int>(groupOrder.Count);
        for (int i = 0; i < groupOrder.Count; i++)
        {
            int groupIndex = groupOrder[i];
            PaletteGroupResult group = groups[groupIndex];
            int keep = Math.Min(keepCounts[groupIndex], group.Items.Count);
            for (int j = 0; j < keep; j++)
            {
                items.Add(group.Items[j]);
            }

            totals[group.Group] = group.Total;
        }

        return new PaletteBuildResult(items, grandTotal, totals);
    }

    private static PaletteBuildResult BuildEmptyPalette(AppModel model, SnapshotView snapshot, UiState ui)
    {
        PaletteScope scope = ui.PaletteScope;
        var groups = new List<PaletteGroupResult>(10);
        if (PaletteSearch.InScope(scope, PaletteScope.Pages))
        {
            groups.Add(BuildPageGroup(model, ui, default, 6));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Actions))
        {
            groups.Add(BuildActionGroup(model, default, scope == PaletteScope.All ? 8 : 80, quickOnly: scope == PaletteScope.All));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Settings))
        {
            groups.Add(BuildSettingGroup(model, default, 80, categoriesOnly: true));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Resources))
        {
            groups.Add(BuildResourceGroup(model, snapshot, default, 24));
        }

        if (PaletteSearch.InScope(scope, PaletteScope.Processes))
        {
            groups.Add(BuildProcessGroup(model, snapshot, default, scope == PaletteScope.All ? 6 : 12));
        }

        if (scope == PaletteScope.Services)
        {
            groups.Add(BuildServiceGroup(model, default, 12));
        }

        if (scope == PaletteScope.Startup)
        {
            groups.Add(BuildStartupGroup(model, default, 12));
        }

        if (scope == PaletteScope.Connections)
        {
            groups.Add(BuildConnectionGroup(model, default, 12));
        }

        if (scope == PaletteScope.History)
        {
            groups.Add(BuildHistoryGroup(model, default, 12));
        }

        if (scope == PaletteScope.Rules)
        {
            groups.Add(BuildRuleGroup(model, default, 12));
        }

        var items = new List<PaletteItem>(48);
        var totals = new Dictionary<PaletteGroup, int>(groups.Count);
        for (int g = 0; g < groups.Count; g++)
        {
            PaletteGroupResult group = groups[g];
            items.AddRange(group.Items);
            totals[group.Group] = group.Items.Count;
        }

        return new PaletteBuildResult(items, items.Count, totals);
    }

    private static PaletteGroupResult BuildPageGroup(AppModel model, UiState ui, PaletteQuery query, int cap)
    {
        var top = new PaletteTopHits(cap);
        PalettePageDefinition[] pages = PaletteCatalog.Pages;
        int limit = query.IsEmpty ? Math.Min(pages.Length, cap) : pages.Length;
        for (int i = 0; i < limit; i++)
        {
            PalettePageDefinition page = pages[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string rawTitle = "切换到" + page.Title;
                string localizedTitle = Loc.T(rawTitle);
                string localizedDesc = Loc.T(page.Description);
                score = PaletteSearch.Score(query, localizedTitle, rawTitle, page.Title, page.Description, localizedDesc, page.Keywords);
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            PalettePageDefinition page = pages[hits[i].Index];
            string title = Loc.T("切换到" + page.Title);
            string subtitle = Loc.T(page.Description);
            PalettePageDefinition captured = page;
            items.Add(new PaletteItem(
                PaletteGroup.Pages,
                title,
                subtitle,
                page.Shortcut,
                () => model.SetPage(captured.Page),
                page.Icon,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Pages, top.Total, items);
    }

    private static PaletteGroupResult BuildActionGroup(AppModel model, PaletteQuery query, int cap, bool quickOnly)
    {
        var top = new PaletteTopHits(cap);
        PaletteActionDefinition[] actions = PaletteCatalog.Actions;
        int limit = query.IsEmpty ? actions.Length : actions.Length;
        for (int i = 0; i < limit; i++)
        {
            PaletteActionDefinition action = actions[i];
            if (quickOnly && !action.Quick)
            {
                continue;
            }

            string title = action.DynamicTitle?.Invoke(model) ?? action.Title;
            string description = action.DynamicDescription?.Invoke(model) ?? action.Description;
            int score = 0;
            if (!query.IsEmpty)
            {
                score = PaletteSearch.Score(
                    query,
                    Loc.T(title),
                    title,
                    Loc.T(description),
                    description,
                    action.Keywords);
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
            if (query.IsEmpty && top.Total >= cap)
            {
                break;
            }
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            PaletteActionDefinition action = actions[hits[i].Index];
            string title = action.DynamicTitle?.Invoke(model) ?? action.Title;
            string description = action.DynamicDescription?.Invoke(model) ?? action.Description;
            PaletteActionDefinition captured = action;
            items.Add(new PaletteItem(
                PaletteGroup.Actions,
                Loc.T(title),
                Loc.T(description),
                action.Shortcut,
                () => captured.Run(model),
                action.Icon,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Actions, top.Total, items);
    }

    private static PaletteGroupResult BuildSettingGroup(AppModel model, PaletteQuery query, int cap, bool categoriesOnly)
    {
        var top = new PaletteTopHits(cap);
        SettingsPane.SettingCategory[] categories = SettingsPane.Categories;
        int categoryLimit = query.IsEmpty ? Math.Min(categories.Length, cap) : categories.Length;
        for (int i = 0; i < categoryLimit; i++)
        {
            SettingsPane.SettingCategory category = categories[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string rawTitle = "设置：" + category.Title;
                string localizedTitle = Loc.T(rawTitle);
                string localizedDesc = Loc.T(category.Description);
                score = PaletteSearch.Score(
                    query,
                    localizedTitle,
                    rawTitle,
                    category.Title,
                    category.Description,
                    localizedDesc,
                    "settings preferences 设置 选项 偏好");
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score, 0);
        }

        if (!categoriesOnly)
        {
            PaletteSettingDefinition[] settings = PaletteCatalog.Settings;
            int settingLimit = query.IsEmpty ? Math.Min(settings.Length, cap) : settings.Length;
            for (int i = 0; i < settingLimit; i++)
            {
                PaletteSettingDefinition setting = settings[i];
                int score = 0;
                if (!query.IsEmpty)
                {
                    string localizedTitle = Loc.T(setting.Title);
                    string localizedDesc = Loc.T(setting.Description);
                    score = PaletteSearch.Score(
                        query,
                        localizedTitle,
                        setting.Title,
                        setting.Description,
                        localizedDesc,
                        setting.Keywords);
                    if (score < 0)
                    {
                        continue;
                    }
                }

                top.Offer(i, score, 1);
            }
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            PaletteHit hit = hits[i];
            if (hit.Kind == 0)
            {
                SettingsPane.SettingCategory category = categories[hit.Index];
                string key = category.Key;
                items.Add(new PaletteItem(
                    PaletteGroup.Settings,
                    Loc.T("设置：" + category.Title),
                    Loc.T(category.Description),
                    null,
                    () => model.OpenSettings(key),
                    category.Icon,
                    hit.Score,
                    order++));
                continue;
            }

            PaletteSettingDefinition setting = PaletteCatalog.Settings[hit.Index];
            SettingsPane.SettingCategory owner = FindSettingCategory(setting.CategoryKey);
            string categoryKey = setting.CategoryKey;
            string subtitle = Loc.T(owner.Title) + " · " + Loc.T(setting.Description);
            items.Add(new PaletteItem(
                PaletteGroup.Settings,
                Loc.T(setting.Title),
                subtitle,
                null,
                () => model.OpenSettings(categoryKey),
                owner.Icon,
                hit.Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Settings, top.Total, items);
    }

    private static SettingsPane.SettingCategory FindSettingCategory(string key)
    {
        SettingsPane.SettingCategory[] categories = SettingsPane.Categories;
        for (int i = 0; i < categories.Length; i++)
        {
            if (string.Equals(categories[i].Key, key, StringComparison.Ordinal))
            {
                return categories[i];
            }
        }

        return categories[0];
    }

    private static PaletteGroupResult BuildResourceGroup(AppModel model, SnapshotView snapshot, PaletteQuery query, int cap)
    {
        List<PerformanceResource> resources = PerformancePage.BuildResources(model, snapshot, includeSeries: false);
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(resources.Count, cap) : resources.Count;
        HardwareOverview hardware = model.Hardware.Value;
        for (int i = 0; i < limit; i++)
        {
            PerformanceResource resource = resources[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string localizedTitle = Loc.T(resource.Title);
                string localizedSubtitle = Loc.T(resource.Subtitle);
                string? cpuModel = resource.Kind == PerformanceResourceKind.Cpu ? hardware.Cpu.Name : null;
                score = PaletteSearch.Score(
                    query,
                    localizedTitle,
                    resource.Title,
                    resource.ModelName,
                    resource.Subtitle,
                    localizedSubtitle,
                    resource.ValueText,
                    cpuModel,
                    ResourceKeywords(resource.Kind));
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            PerformanceResource resource = resources[hits[i].Index];
            string subtitle = string.IsNullOrWhiteSpace(resource.ModelName)
                ? Loc.T(resource.Subtitle)
                : resource.ModelName + " · " + Loc.T(resource.Subtitle);
            string resourceId = resource.Id;
            items.Add(new PaletteItem(
                PaletteGroup.Resources,
                Loc.T(resource.Title),
                subtitle,
                resource.ValueText,
                () => OpenPerformanceResource(model, resourceId),
                ResourceIcon(resource.Kind),
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Resources, top.Total, items);
    }

    private static void OpenPerformanceResource(AppModel model, string resourceId)
    {
        model.SetPage(AppPage.Performance);
        List<PerformanceResource> latest = PerformancePage.BuildResources(model, model.Snapshot.Peek(), includeSeries: false);
        for (int i = 0; i < latest.Count; i++)
        {
            if (string.Equals(latest[i].Id, resourceId, StringComparison.Ordinal))
            {
                model.SelectResource(latest[i].Index);
                return;
            }
        }
    }

    private static PaletteGroupResult BuildProcessGroup(AppModel model, SnapshotView snapshot, PaletteQuery query, int cap)
    {
        ProcessRowCollection rows = snapshot.Rows;
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(rows.Length, cap) : rows.Length;
        for (int i = 0; i < limit; i++)
        {
            ProcessRowView row = rows[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string title = ProcessNameUi.Title(row);
                string? pidText = query.HasDigit ? row.Pid.ToString(CultureInfo.InvariantCulture) : null;
                score = PaletteSearch.Score(
                    query,
                    title,
                    row.Name,
                    row.ApplicationName,
                    pidText,
                    row.Path,
                    row.CommandLine,
                    row.UserName,
                    row.Publisher,
                    row.GroupName,
                    ProcessStatusSearchText(row.Status),
                    row.GpuEngine,
                    row.PackageGroupKey);
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            ProcessRowView row = rows[hits[i].Index];
            string title = ProcessNameUi.Title(row);
            string? exe = ProcessNameUi.ExeHint(row);
            string status = Loc.T(row.Status);
            string cpu = MetricFormatter.FormatPercent(row.CpuPercent);
            string memory = MetricFormatter.FormatProcessMemory(row.MemoryBytes);
            string stats = status + " · CPU " + cpu + " · " + Loc.T("内存") + " " + memory;
            string subtitle = string.IsNullOrEmpty(exe) ? stats : exe + " · " + stats;
            string meta = "PID " + row.Pid.ToString(CultureInfo.InvariantCulture);
            ProcessRow materialized = row.ToRow();
            ProcessKey key = row.Key;
            uint pid = row.Pid;
            string name = row.Name;
            items.Add(new PaletteItem(
                PaletteGroup.Processes,
                title,
                subtitle,
                meta,
                () =>
                {
                    model.NavigateToProcess(key, pid, name);
                    model.OpenDetail(materialized);
                },
                WtIcons.Apps,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Processes, top.Total, items);
    }

    private static PaletteGroupResult BuildServiceGroup(AppModel model, PaletteQuery query, int cap)
    {
        IReadOnlyList<ServiceInfo> services = model.Services.Value;
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(services.Count, cap) : services.Count;
        for (int i = 0; i < limit; i++)
        {
            ServiceInfo service = services[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string? pidText = query.HasDigit && service.Pid is { } pid
                    ? pid.ToString(CultureInfo.InvariantCulture)
                    : null;
                score = PaletteSearch.Score(
                    query,
                    service.DisplayName,
                    service.Name,
                    service.Description,
                    service.Group,
                    ServiceStateSearchText(service.Status),
                    ManagementUi.StartTypeText(service),
                    pidText,
                    service.ImagePath,
                    service.Account,
                    service.IsProtected ? "受保护 protected" : null,
                    service.DelayedAutoStart ? "延迟启动 delayed" : null);
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            ServiceInfo service = services[hits[i].Index];
            string title = string.IsNullOrWhiteSpace(service.DisplayName) ? service.Name : service.DisplayName;
            string subtitle = service.Name + " · " + Loc.T(ServiceViewLogic.StateText(service.Status)) + " · " + ManagementUi.StartTypeText(service);
            if (!string.IsNullOrWhiteSpace(service.Group))
            {
                subtitle += " · " + service.Group;
            }

            string? meta = service.Pid is { } pidText ? "PID " + pidText.ToString(CultureInfo.InvariantCulture) : null;
            ServiceInfo captured = service;
            items.Add(new PaletteItem(
                PaletteGroup.Services,
                title,
                subtitle,
                meta,
                () =>
                {
                    model.SetPage(AppPage.Services);
                    model.OpenServiceDetail(captured);
                },
                WtIcons.Server,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Services, top.Total, items);
    }

    private static PaletteGroupResult BuildStartupGroup(AppModel model, PaletteQuery query, int cap)
    {
        IReadOnlyList<StartupItem> startupItems = model.StartupItems.Value;
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(startupItems.Count, cap) : startupItems.Count;
        for (int i = 0; i < limit; i++)
        {
            StartupItem item = startupItems[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                score = PaletteSearch.Score(
                    query,
                    item.Name,
                    item.Publisher,
                    item.Command,
                    item.LocationDetail,
                    StartupViewLogic.LocationKindText(item.Location),
                    StartupViewLogic.LocationScopeText(item),
                    StartupViewLogic.StatusText(item),
                    StartupLocationSearchText(item.Location),
                    item.TargetPath,
                    item.FilePath,
                    item.TaskPath,
                    item.PackageFamilyName);
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            StartupItem item = startupItems[hits[i].Index];
            string state = Loc.T(StartupViewLogic.StatusText(item));
            string subtitle = Loc.T(StartupViewLogic.LocationScopeText(item)) + " · " + state;
            if (!string.IsNullOrWhiteSpace(item.Publisher))
            {
                subtitle += " · " + item.Publisher;
            }

            StartupItem captured = item;
            items.Add(new PaletteItem(
                PaletteGroup.Startup,
                item.Name,
                subtitle,
                item.RequiresAdmin ? Loc.T("需要管理员") : null,
                () =>
                {
                    model.SetPage(AppPage.Startup);
                    model.OpenStartupDetail(captured);
                },
                WtIcons.Rocket,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Startup, top.Total, items);
    }

    private static PaletteGroupResult BuildConnectionGroup(AppModel model, PaletteQuery query, int cap)
    {
        IReadOnlyList<ConnectionInfo> connections = model.Connections.Value;
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(connections.Count, cap) : connections.Count;
        for (int i = 0; i < limit; i++)
        {
            ConnectionInfo item = connections[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string? pidText = query.HasDigit ? item.Pid.ToString(CultureInfo.InvariantCulture) : null;
                string? localPortText = query.HasDigit ? item.LocalPort.ToString(CultureInfo.InvariantCulture) : null;
                string? remotePortText = query.HasDigit ? item.RemotePort.ToString(CultureInfo.InvariantCulture) : null;
                score = PaletteSearch.Score(
                    query,
                    ProcessNameUi.ConnectionTitle(item),
                    item.ProcessName,
                    item.ProcessApplicationName,
                    item.ProcessDisplayName,
                    item.ProcessPath,
                    item.LocalAddress,
                    item.RemoteAddress,
                    localPortText,
                    remotePortText,
                    pidText,
                    ConnectionStateSearchText(item.State),
                    ConnectionViewLogic.ProtocolText(item));
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            ConnectionInfo item = connections[hits[i].Index];
            string title = ProcessNameUi.ConnectionTitle(item);
            string protocol = ConnectionViewLogic.ProtocolText(item);
            string state = Loc.T(ConnectionViewLogic.StateText(item));
            string local = SensitiveDisplay.Text(model, item.LocalAddress + ":" + item.LocalPort.ToString(CultureInfo.InvariantCulture));
            string remote = item.RemotePort == 0
                ? "*"
                : SensitiveDisplay.Text(model, item.RemoteAddress + ":" + item.RemotePort.ToString(CultureInfo.InvariantCulture));
            string subtitle = protocol + " · " + state + " · " + local + " → " + remote;
            string meta = "PID " + item.Pid.ToString(CultureInfo.InvariantCulture);
            ConnectionInfo captured = item;
            items.Add(new PaletteItem(
                PaletteGroup.Connections,
                title,
                subtitle,
                meta,
                () =>
                {
                    model.SetPage(AppPage.Connections);
                    model.OpenConnectionDetail(captured);
                },
                WtIcons.Network,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Connections, top.Total, items);
    }

    private static PaletteGroupResult BuildHistoryGroup(AppModel model, PaletteQuery query, int cap)
    {
        IReadOnlyList<HistoryProcessAggregate> processes = model.HistoryTopProcesses.Value;
        IReadOnlyList<HistoryEvent> events = model.HistoryEvents.Value;
        IReadOnlyList<WarningHistoryEntry> warnings = model.WarningHistory.Value;
        var top = new PaletteTopHits(cap);
        if (query.IsEmpty)
        {
            int processLimit = Math.Min(processes.Count, Math.Max(1, cap - 8));
            for (int i = 0; i < processLimit; i++)
            {
                top.Offer(i, 0, 0);
            }

            int remaining = cap - processLimit;
            int eventLimit = Math.Min(events.Count, remaining / 2);
            for (int i = 0; i < eventLimit; i++)
            {
                top.Offer(i, 0, 1);
            }

            int warningLimit = Math.Min(warnings.Count, Math.Max(0, cap - processLimit - eventLimit));
            for (int i = 0; i < warningLimit; i++)
            {
                top.Offer(i, 0, 2);
            }
        }
        else
        {
            for (int i = 0; i < processes.Count; i++)
            {
                HistoryProcessAggregate process = processes[i];
                string? pidText = query.HasDigit ? process.Pid.ToString(CultureInfo.InvariantCulture) : null;
                int score = PaletteSearch.Score(
                    query,
                    process.Name,
                    pidText,
                    "history process aggregate 历史 进程 平均 CPU 峰值 内存",
                    MetricFormatter.FormatPercent(process.AverageCpuPercent),
                    MetricFormatter.FormatProcessMemory(process.PeakMemoryBytes));
                if (score >= 0)
                {
                    top.Offer(i, score, 0);
                }
            }

            for (int i = 0; i < events.Count; i++)
            {
                HistoryEvent ev = events[i];
                string? processName = ev.TopProcessName;
                int score = PaletteSearch.Score(
                    query,
                    ev.Title,
                    ev.Detail,
                    ev.Kind.ToString(),
                    ev.Severity.ToString(),
                    processName,
                    HistoryEventKindSearchText(ev.Kind),
                    "历史 事件 history event");
                if (score >= 0)
                {
                    top.Offer(i, score, 1);
                }
            }

            for (int i = 0; i < warnings.Count; i++)
            {
                WarningHistoryEntry entry = warnings[i];
                int score = PaletteSearch.Score(
                    query,
                    entry.Title,
                    entry.Summary,
                    entry.ProcessName,
                    entry.Source,
                    entry.Severity,
                    entry.RuleId,
                    "历史 警告 warning history");
                if (score >= 0)
                {
                    top.Offer(i, score, 2);
                }
            }
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            PaletteHit hit = hits[i];
            if (hit.Kind == 0 && hit.Index < processes.Count)
            {
                HistoryProcessAggregate process = processes[hit.Index];
                string subtitle = Loc.T("平均 CPU") + " " + MetricFormatter.FormatPercent(process.AverageCpuPercent)
                    + " · " + Loc.T("内存峰值") + " " + MetricFormatter.FormatProcessMemory(process.PeakMemoryBytes);
                string queryName = process.Name;
                items.Add(new PaletteItem(
                    PaletteGroup.History,
                    process.Name,
                    subtitle,
                    "PID " + process.Pid.ToString(CultureInfo.InvariantCulture),
                    () =>
                    {
                        model.CloseHistoryReplay();
                        model.SetPage(AppPage.History);
                        model.SetHistorySearch(queryName);
                    },
                    WtIcons.Apps,
                    hit.Score,
                    order++));
            }
            else if (hit.Kind == 1 && hit.Index < events.Count)
            {
                HistoryEvent ev = events[hit.Index];
                long timestamp = ev.TimestampUnixMs;
                string meta = AppModel.FormatHistoryTime(timestamp);
                items.Add(new PaletteItem(
                    PaletteGroup.History,
                    ev.Title,
                    ev.Detail,
                    meta,
                    () => _ = model.ReplayHistoryAsync(timestamp),
                    WtIcons.Alert,
                    hit.Score,
                    order++));
            }
            else if (hit.Kind == 2 && hit.Index < warnings.Count)
            {
                WarningHistoryEntry entry = warnings[hit.Index];
                string meta = AppModel.FormatHistoryTime(entry.TimestampUnixMs);
                items.Add(new PaletteItem(
                    PaletteGroup.History,
                    entry.Title,
                    entry.Summary,
                    meta,
                    () => model.OpenWarningHistoryEntry(entry),
                    WtIcons.Alert,
                    hit.Score,
                    order++));
            }
        }

        return new PaletteGroupResult(PaletteGroup.History, top.Total, items);
    }

    private static PaletteGroupResult BuildRuleGroup(AppModel model, PaletteQuery query, int cap)
    {
        IReadOnlyList<ProcessRule> rules = model.Runtime.Rules?.Rules ?? Array.Empty<ProcessRule>();
        var top = new PaletteTopHits(cap);
        int limit = query.IsEmpty ? Math.Min(rules.Count, cap) : rules.Count;
        for (int i = 0; i < limit; i++)
        {
            ProcessRule rule = rules[i];
            int score = 0;
            if (!query.IsEmpty)
            {
                string title = string.IsNullOrWhiteSpace(rule.DisplayName) ? rule.Pattern : rule.DisplayName;
                string matchText = RuleMatchText(rule);
                string actionText = RuleActionText(rule);
                score = PaletteSearch.Score(
                    query,
                    title,
                    rule.Pattern,
                    matchText,
                    actionText,
                    rule.Enabled ? "已启用 enabled" : "已禁用 disabled",
                    "rules automation 规则");
                if (score < 0)
                {
                    continue;
                }
            }

            top.Offer(i, score);
        }

        PaletteHit[] hits = top.ToSorted();
        var items = new List<PaletteItem>(hits.Length);
        int order = 0;
        for (int i = 0; i < hits.Length; i++)
        {
            ProcessRule rule = rules[hits[i].Index];
            string title = string.IsNullOrWhiteSpace(rule.DisplayName) ? rule.Pattern : rule.DisplayName;
            string subtitle = RuleMatchText(rule) + " · " + RuleActionText(rule);
            items.Add(new PaletteItem(
                PaletteGroup.Rules,
                title,
                subtitle,
                rule.Enabled ? Loc.T("已启用") : Loc.T("已禁用"),
                () => model.OpenSettings("rules"),
                WtIcons.Sliders,
                hits[i].Score,
                order++));
        }

        return new PaletteGroupResult(PaletteGroup.Rules, top.Total, items);
    }

    private static string RuleMatchText(ProcessRule rule)
    {
        string kind = Loc.T(rule.MatchKind == RuleMatchKind.Path ? "路径" : "名称");
        return kind + " · " + rule.Pattern;
    }

    private static string RuleActionText(ProcessRule rule)
    {
        if (rule.ActionKind == RuleActionKind.Priority)
        {
            return Loc.T("优先级：") + Loc.T(PriorityText(rule.Priority));
        }

        return Loc.T(rule.EfficiencyEnabled ? "效率模式：开启" : "效率模式：关闭");
    }

    private static SvgDocument ResourceIcon(PerformanceResourceKind kind) => kind switch
    {
        PerformanceResourceKind.Cpu => WtIcons.Cpu,
        PerformanceResourceKind.Memory => WtIcons.Memory,
        PerformanceResourceKind.Disk => WtIcons.Disk,
        PerformanceResourceKind.Network => WtIcons.Network,
        PerformanceResourceKind.Gpu => WtIcons.Gpu,
        PerformanceResourceKind.Battery => WtIcons.Battery,
        _ => WtIcons.Cpu,
    };

    private static string ResourceKeywords(PerformanceResourceKind kind) => kind switch
    {
        PerformanceResourceKind.Cpu => "cpu processor performance 处理器 性能",
        PerformanceResourceKind.Memory => "memory ram performance 内存 性能",
        PerformanceResourceKind.Disk => "disk storage io performance 磁盘 存储 性能",
        PerformanceResourceKind.Network => "network ethernet wifi adapter performance 网络 网卡 适配器",
        PerformanceResourceKind.Gpu => "gpu graphics video performance 显卡 图形",
        PerformanceResourceKind.Battery => "battery power performance 电池 电源",
        _ => "npu ai performance 神经处理",
    };

    private static string ProcessStatusSearchText(string status) => status switch
    {
        "正在运行" => "正在运行 running active",
        "已挂起" => "已挂起 suspended",
        "无响应" => "无响应 not responding hung",
        "效率模式" => "效率模式 efficiency mode",
        _ => status,
    };

    private static string ServiceStateSearchText(ServiceState state) => state switch
    {
        ServiceState.Running => "运行中 running",
        ServiceState.Stopped => "已停止 stopped",
        ServiceState.Paused => "已暂停 paused",
        ServiceState.StartPending => "正在启动 start pending",
        ServiceState.StopPending => "正在停止 stop pending",
        ServiceState.PausePending => "正在暂停 pause pending",
        ServiceState.ContinuePending => "正在恢复 continue pending",
        _ => "未知 unknown",
    };

    private static string StartupLocationSearchText(StartupLocationKind location) => location switch
    {
        StartupLocationKind.RegistryCurrentUser => "registry current user hkcu 注册表 当前用户",
        StartupLocationKind.RegistryLocalMachine => "registry local machine hklm 注册表 所有用户",
        StartupLocationKind.StartupFolderUser => "startup folder user 启动文件夹 当前用户",
        StartupLocationKind.StartupFolderCommon => "startup folder common 启动文件夹 所有用户",
        StartupLocationKind.AppPackage => "app package store 应用包",
        _ => "scheduled task 计划任务",
    };

    private static string ConnectionStateSearchText(ConnectionState state) => state switch
    {
        ConnectionState.Listen => "监听 listen",
        ConnectionState.Established => "已建立 established",
        ConnectionState.Closed => "已关闭 closed",
        ConnectionState.Bound => "已绑定 bound",
        ConnectionState.TimeWait => "TIME_WAIT",
        ConnectionState.CloseWait => "CLOSE_WAIT",
        ConnectionState.SynSent => "SYN_SENT",
        ConnectionState.SynReceived => "SYN_RECEIVED",
        ConnectionState.FinWait1 => "FIN_WAIT_1",
        ConnectionState.FinWait2 => "FIN_WAIT_2",
        ConnectionState.LastAck => "LAST_ACK",
        ConnectionState.Closing => "CLOSING",
        ConnectionState.DeleteTcb => "DELETE_TCB",
        _ => "未知 unknown",
    };

    private static string HistoryEventKindSearchText(HistoryEventKind kind) => kind switch
    {
        HistoryEventKind.CpuHigh => "CPU 高负载 cpu high",
        HistoryEventKind.MemoryPressure => "内存压力 memory pressure",
        HistoryEventKind.DiskSlow => "磁盘慢 disk slow",
        HistoryEventKind.GpuHigh => "GPU 高负载 gpu high",
        HistoryEventKind.NoData => "无数据 no data",
        HistoryEventKind.AppHang => "应用挂起 app hang",
        HistoryEventKind.Leak => "泄漏 leak",
        _ => "启动尖峰 startup spike",
    };

    public static Node BuildPalette(AppModel model, UiState ui, SnapshotView snapshot, Ref<Element>? inputRef, bool animateIn = false)
    {
        Loc.Use(model.Settings.Language.Preference);
        PaletteBuildResult result = BuildPaletteResult(model, snapshot, ui);
        List<PaletteItem> items = result.Items;
        int activeIndex = items.Count == 0 ? 0 : Math.Clamp(ui.PaletteIndex, 0, items.Count - 1);
        string queryText = ui.PaletteQuery.Trim();

        var list = new Div { Class = "wt-palette-list" };
        PaletteGroup? lastGroup = null;
        for (int i = 0; i < items.Count; i++)
        {
            PaletteItem item = items[i];
            if (lastGroup is null || lastGroup.Value != item.Group)
            {
                lastGroup = item.Group;
                int groupTotal = result.GroupTotals.TryGetValue(item.Group, out int total) ? total : 0;
                var groupHead = new Div
                {
                    Class = "wt-palette-group",
                    Children =
                    [
                        new Text(Loc.T(PaletteSearch.GroupLabel(item.Group))),
                        new Span(groupTotal.ToString(CultureInfo.InvariantCulture)) { Class = "wt-palette-group-count" },
                    ],
                };
                list.Children.Add(groupHead);
            }

            PaletteItem capturedItem = item;
            var row = new Div
            {
                Class = "wt-palette-item" + (i == activeIndex ? " active" : string.Empty),
                Role = Role.MenuItem,
                TabIndex = -1,
                Children =
                [
                    new Div
                    {
                        Class = "wt-palette-icon-box",
                        Children = [UiKit.Icon(item.Icon ?? PaletteGroupIcon(item.Group), 16)],
                    },
                    new Div
                    {
                        Class = "wt-palette-main",
                        Children =
                        [
                            new Text(item.Title) { Class = "wt-palette-title" },
                            new Text(item.Subtitle) { Class = "wt-palette-sub" },
                        ],
                    },
                ],
            };
            if (!string.IsNullOrEmpty(item.Meta))
            {
                row.Children.Add(new Text(item.Meta!) { Class = "wt-palette-meta" });
            }

            row.Attributes["aria-selected"] = i == activeIndex ? "true" : "false";
            row.OnClick = e =>
            {
                e.StopPropagation();
                RunPaletteItem(model, capturedItem);
            };
            list.Children.Add(row);
        }

        if (items.Count == 0)
        {
            bool scoped = ui.PaletteScope != PaletteScope.All;
            string emptyTitle = scoped && queryText.Length == 0 ? Loc.T("此分类暂无内容") : Loc.T("没有匹配结果");
            string emptyDescription = scoped && queryText.Length == 0
                ? Loc.T("试试切换“全部”或输入关键词搜索。")
                : Loc.T("试试输入进程名、PID、路径、服务名、端口、设置项或历史事件，或切换上方分类范围。");
            list.Children.Add(new Div
            {
                Class = "wt-palette-empty",
                Children =
                [
                    new Div
                    {
                        Class = "wt-palette-empty-icon",
                        Children = [UiKit.Icon(WtIcons.Search, 20)],
                    },
                    new Text(emptyTitle) { Class = "wt-palette-empty-title" },
                    new Text(emptyDescription) { Class = "wt-palette-empty-desc" },
                ],
            });
        }

        var input = new Input
        {
            Value = ui.PaletteQuery,
            Placeholder = Loc.T("搜索页面、操作、设置、进程、服务、启动项、连接与历史…"),
            AriaLabel = Loc.T("命令面板搜索"),
            Class = "wt-palette-input",
            Ref = inputRef,
            OnInput = e => model.SetPaletteQuery(e.Value),
            OnKeyDown = e =>
            {
                switch (e.Key)
                {
                    case "ArrowDown":
                        e.PreventDefault();
                        model.MovePaletteSelection(1, items.Count);
                        break;
                    case "ArrowUp":
                        e.PreventDefault();
                        model.MovePaletteSelection(-1, items.Count);
                        break;
                    case "Tab":
                        e.PreventDefault();
                        model.CyclePaletteScope((e.Modifiers & KeyModifiers.Shift) != 0 ? -1 : 1);
                        break;
                    case "Enter":
                        e.PreventDefault();
                        if (items.Count > 0)
                        {
                            PaletteItem selected = items[Math.Clamp(model.Ui.Peek().PaletteIndex, 0, items.Count - 1)];
                            RunPaletteItem(model, selected);
                        }

                        break;
                    case "Escape":
                        e.PreventDefault();
                        model.ClosePalette();
                        break;
                }
            },
        };

        var inputChildren = new NodeList
        {
            UiKit.Icon(WtIcons.Search, 18),
            input,
        };
        if (ui.PaletteQuery.Length > 0)
        {
            var clear = new Div
            {
                Class = "wt-palette-clear",
                Role = Role.Button,
                TabIndex = -1,
                AriaLabel = Loc.T("清除搜索"),
                Children = [UiKit.Icon(WtIcons.X, 14)],
            };
            clear.OnClick = e =>
            {
                e.StopPropagation();
                model.ClearPaletteQuery();
            };
            inputChildren.Add(clear);
        }

        inputChildren.Add(new Span("Esc") { Class = "wt-kbd" });

        var scopeRow = new Div
        {
            Class = "wt-palette-scopes",
            Role = Role.Group,
            AriaLabel = Loc.T("搜索范围"),
        };
        PaletteScope[] scopes = PaletteSearch.Scopes;
        for (int i = 0; i < scopes.Length; i++)
        {
            PaletteScope scope = scopes[i];
            bool activeScope = ui.PaletteScope == scope;
            PaletteScope capturedScope = scope;
            var chip = new Div
            {
                Class = "wt-palette-scope" + (activeScope ? " active" : string.Empty),
                Role = Role.Button,
                TabIndex = -1,
                AriaLabel = Loc.T(PaletteSearch.ScopeLabel(scope)),
                Children =
                [
                    UiKit.Icon(ScopeIcon(scope), 13),
                    new Text(Loc.T(PaletteSearch.ScopeLabel(scope))),
                ],
            };
            chip.Attributes["aria-pressed"] = activeScope ? "true" : "false";
            chip.OnClick = e =>
            {
                e.StopPropagation();
                model.SetPaletteScope(capturedScope);
            };
            scopeRow.Children.Add(chip);
        }

        string resultText = result.TotalMatches > items.Count
            ? Loc.T(string.Create(CultureInfo.InvariantCulture, $"显示前 {items.Count} / 共 {result.TotalMatches} 项"))
            : Loc.T(string.Create(CultureInfo.InvariantCulture, $"{result.TotalMatches} 项结果"));
        var footer = new Div
        {
            Class = "wt-palette-foot",
            Children =
            [
                new Div
                {
                    Class = "wt-palette-foot-left",
                    Children =
                    [
                        new Span("↑↓") { Class = "wt-kbd" },
                        new Text(Loc.T("选择")),
                        new Span("Tab") { Class = "wt-kbd" },
                        new Text(Loc.T("切换分类")),
                        new Span("Enter") { Class = "wt-kbd" },
                        new Text(Loc.T("打开")),
                        new Span("Esc") { Class = "wt-kbd" },
                        new Text(Loc.T("关闭")),
                    ],
                },
                new Div
                {
                    Class = "wt-palette-foot-right",
                    Children = [new Text(resultText)],
                },
            ],
        };

        return new Div
        {
            Class = "wt-overlay palette" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.ClosePalette();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-palette",
                    AriaLabel = Loc.T("全局搜索"),
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div { Class = "wt-palette-input-row", Children = inputChildren },
                        scopeRow,
                        list,
                        footer,
                    ],
                },
            ],
        };
    }

    private static SvgDocument ScopeIcon(PaletteScope scope) => scope switch
    {
        PaletteScope.All => WtIcons.Search,
        PaletteScope.Pages => WtIcons.Apps,
        PaletteScope.Actions => WtIcons.Zap,
        PaletteScope.Settings => WtIcons.Settings,
        PaletteScope.Resources => WtIcons.Cpu,
        PaletteScope.Processes => WtIcons.Apps,
        PaletteScope.Services => WtIcons.Server,
        PaletteScope.Startup => WtIcons.Rocket,
        PaletteScope.Connections => WtIcons.Network,
        PaletteScope.History => WtIcons.History,
        _ => WtIcons.Sliders,
    };

    private static SvgDocument PaletteGroupIcon(PaletteGroup group) => ScopeIcon(PaletteSearch.ScopeOf(group));

    private static void RunPaletteItem(AppModel model, PaletteItem item)
    {
        model.ClosePalette();
        item.Invoke();
    }
}
