using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.Domain;
using WinTask.Engine;

namespace WinTask.UI;

public static partial class Overlays
{
    public static Node BuildActionConfirm(AppModel model, PendingActionConfirmation pending, bool animateIn = false)
    {
        var dialog = new Div
        {
            Class = "wt-dialog wt-dialog-confirm",
            Children =
            [
                DialogHeader(WtIcons.Alert, pending.Title, pending.Message, model.CancelActionConfirm, danger: pending.Destructive),
                DialogFooter(
                    null,
                    UiKit.Button("取消", model.CancelActionConfirm, "ghost"),
                    UiKit.Button(pending.ConfirmLabel, model.ConfirmActionPending, pending.Destructive ? "danger" : "primary")),
            ],
        };
        return ModalOverlay(animateIn, model.CancelActionConfirm, dialog);
    }

    public static Node BuildColumnDialog(AppModel model, UiState ui, bool animateIn = false)
    {
        List<ProcessColumnKey> ordered = ProcessColumnLayout.NormalizeOrder(model.Ui.Peek().ColumnOrder);
        int visibleCount = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            if (ordered[i] == ProcessColumnKey.Name || !ui.HiddenColumns.Contains(ordered[i]))
            {
                visibleCount++;
            }
        }

        var body = new Div { Class = "wt-dialog-body wt-col-dialog-body" };

        var searchRow = new Div { Class = "wt-col-search-row" };
        var searchInput = new Input
        {
            Value = ui.ColumnDialogSearch,
            Placeholder = "搜索列名称或类别",
            AriaLabel = "搜索列",
            OnInput = e => model.SetColumnDialogSearch(e.Value),
        };
        searchRow.Children.Add(new Div
        {
            Class = "wt-search wt-col-search",
            Children =
            [
                UiKit.Icon(WtIcons.Search, 16, "wt-search-icon"),
                searchInput,
            ],
        });
        var meta = new Div { Class = "wt-col-options-meta" };
        meta.Children.Add(new Text($"已显示 {visibleCount} / {ordered.Count} 列") { Class = "wt-col-count" });
        searchRow.Children.Add(meta);
        body.Children.Add(searchRow);

        var filterRow = new Div { Class = "wt-col-filter-row" };
        (string Key, string Label)[] categoryDefs =
        [
            ("all", "全部"),
            ("basic", "基本信息"),
            ("cpu", "CPU"),
            ("memory", "内存"),
            ("disk", "磁盘与 I/O"),
            ("network", "网络"),
            ("gpu", "GPU"),
        ];
        var categories = new Div { Class = "wt-col-categories", Role = Role.Group, AriaLabel = "列分类" };
        foreach ((string key, string label) in categoryDefs)
        {
            int count = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ColumnMatches(ordered[i], key, string.Empty))
                {
                    count++;
                }
            }

            string captured = key;
            var choice = new Div
            {
                Class = "wt-col-category" + (ui.ColumnDialogCategory == key ? " active" : string.Empty),
                Role = Role.Radio,
                TabIndex = 0,
                AriaLabel = "列分类：" + label,
                Children =
                [
                    new Text(label),
                    new Span(count.ToString(CultureInfo.InvariantCulture)) { Class = "wt-col-category-count" },
                ],
            };
            choice.OnClick = e =>
            {
                e.StopPropagation();
                model.SetColumnDialogCategory(captured);
            };
            categories.Children.Add(choice);
        }

        filterRow.Children.Add(categories);
        body.Children.Add(filterRow);

        var optionsCard = new Div { Class = "wt-col-options-card" };
        optionsCard.Children.Add(new Div
        {
            Class = "wt-col-option-text",
            Children =
            [
                new Text("资源值显示") { Class = "wt-field-label" },
                new Text("内存与网络列可选择显示实际值或占系统总量百分比（磁盘列始终显示实际吞吐）") { Class = "wt-field-desc" },
            ],
        });
        optionsCard.Children.Add(BuildChoiceInline(
            ["实际值", "百分比"],
            ui.ResourceMode == ResourceDisplayMode.Percent ? 1 : 0,
            index => model.SetResourceDisplayMode(index == 1 ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual)));
        body.Children.Add(optionsCard);

        string query = ui.ColumnDialogSearch.Trim();
        var list = new Div { Class = "wt-col-dialog-list" };
        foreach (ProcessColumnKey key in ordered)
        {
            if (!ColumnMatches(key, ui.ColumnDialogCategory, query))
            {
                continue;
            }

            bool isName = key == ProcessColumnKey.Name;
            bool visible = isName || !ui.HiddenColumns.Contains(key);
            ProcessColumnKey capturedKey = key;
            var row = new Div
            {
                Class = "wt-col-row" + (visible ? string.Empty : " is-hidden") + (isName ? " is-fixed" : string.Empty),
            };
            row.Children.Add(new Div
            {
                Class = "wt-col-row-icon",
                Children = [UiKit.Icon(ColumnCategoryIcon(key), 16)],
            });
            var text = new Div { Class = "wt-col-row-text" };
            text.Children.Add(new Text(ProcessColumnLayout.Title(key)) { Class = "wt-col-row-title" });
            text.Children.Add(new Text(ProcessColumnLayout.CategoryTitle(ProcessColumnLayout.CategoryOf(key)) + (isName ? " · 固定显示" : string.Empty)) { Class = "wt-col-row-desc" });
            row.Children.Add(text);

            var orderActions = new Div { Class = "wt-col-order" };
            orderActions.Children.Add(UiKit.IconButton(WtIcons.ArrowUp, () => model.MoveColumn(capturedKey, -1), "上移列 " + ProcessColumnLayout.Title(capturedKey), size: 13, tooltip: "上移"));
            orderActions.Children.Add(UiKit.IconButton(WtIcons.ArrowDown, () => model.MoveColumn(capturedKey, 1), "下移列 " + ProcessColumnLayout.Title(capturedKey), size: 13, tooltip: "下移"));
            row.Children.Add(orderActions);

            var toggle = new Div
            {
                Class = "wt-switch" + (visible ? " on" : string.Empty) + (isName ? " disabled" : string.Empty),
                Role = Role.Switch,
                TabIndex = isName ? -1 : 0,
                AriaLabel = "显示列 " + ProcessColumnLayout.Title(capturedKey),
                Children = [new Div { Class = "wt-switch-knob" }],
            };
            toggle.Attributes["aria-checked"] = visible ? "true" : "false";
            if (isName)
            {
                toggle.Attributes["title"] = "名称列固定显示";
            }
            else
            {
                toggle.OnClick = e =>
                {
                    e.StopPropagation();
                    model.ToggleColumn(capturedKey);
                };
            }

            row.Children.Add(toggle);
            list.Children.Add(row);
        }

        if (list.Children.Count == 0)
        {
            list.Children.Add(new Div
            {
                Class = "wt-col-empty",
                Children =
                [
                    UiKit.Icon(WtIcons.Search, 22, "wt-col-empty-icon"),
                    new Text("没有匹配的列") { Class = "wt-empty-title" },
                    new Text("尝试更换关键词或选择其他分类") { Class = "wt-empty-sub" },
                ],
            });
        }

        body.Children.Add(list);

        var dialog = new Div
        {
            Class = "wt-dialog wide wt-columns-dialog",
            Children =
            [
                DialogHeader(WtIcons.Columns, "选择列", "自定义进程表显示的列与排列顺序；勾选立即生效，并自动保存到本机。", model.CloseColumnDialog),
                body,
                DialogFooter(
                    [
                        UiKit.Button("全选", model.ShowAllColumns, "ghost", icon: WtIcons.Check),
                        UiKit.Button("仅保留名称", model.ClearOptionalColumns, "ghost", icon: WtIcons.X),
                        UiKit.Button("自动宽度", model.AutoFitAllColumns, "ghost", icon: WtIcons.Columns),
                        UiKit.Button("恢复默认", model.ResetColumns, "ghost", icon: WtIcons.Restore),
                    ],
                    UiKit.Button("完成", model.CloseColumnDialog, "primary")),
            ],
        };
        return ModalOverlay(animateIn, model.CloseColumnDialog, dialog);
    }

    private static AwAUI.Svg.SvgDocument ColumnCategoryIcon(ProcessColumnKey key) => ProcessColumnLayout.CategoryOf(key) switch
    {
        ProcessColumnLayout.ColumnCategory.Cpu => WtIcons.Cpu,
        ProcessColumnLayout.ColumnCategory.Memory => WtIcons.Memory,
        ProcessColumnLayout.ColumnCategory.Disk => WtIcons.Disk,
        ProcessColumnLayout.ColumnCategory.Network => WtIcons.Network,
        ProcessColumnLayout.ColumnCategory.Gpu => WtIcons.Gpu,
        _ => WtIcons.List,
    };

    private static bool ColumnMatches(ProcessColumnKey key, string category, string query)
    {
        bool categoryMatch = category switch
        {
            "basic" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Basic,
            "cpu" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Cpu,
            "memory" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Memory,
            "disk" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Disk,
            "network" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Network,
            "gpu" => ProcessColumnLayout.CategoryOf(key) == ProcessColumnLayout.ColumnCategory.Gpu,
            _ => true,
        };
        if (!categoryMatch)
        {
            return false;
        }

        return query.Length == 0
            || Loc.T(ProcessColumnLayout.Title(key)).Contains(query, StringComparison.OrdinalIgnoreCase)
            || Loc.T(ProcessColumnLayout.ShortTitle(key)).Contains(query, StringComparison.OrdinalIgnoreCase)
            || Loc.T(ProcessColumnLayout.CategoryTitle(ProcessColumnLayout.CategoryOf(key))).Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static Div BuildChoiceInline(string[] options, int selected, Action<int> onSelect)
    {
        var choices = new Div { Class = "wt-choice-row" };
        for (int i = 0; i < options.Length; i++)
        {
            int captured = i;
            var choice = new Div
            {
                Class = "wt-choice" + (i == selected ? " active" : string.Empty),
                Role = Role.Radio,
                TabIndex = 0,
                AriaLabel = options[i],
                Children = [new Text(options[i])],
            };
            choice.OnClick = e =>
            {
                e.StopPropagation();
                onSelect(captured);
            };
            choices.Children.Add(choice);
        }

        return choices;
    }

    public static Node BuildFileOccupancyDialog(AppModel model, UiState ui, bool animateIn = false)
    {
        var body = new Div { Class = "wt-dialog-body" };
        var dropZone = new Div
        {
            Class = "wt-dropzone",
            Role = Role.Button,
            TabIndex = 0,
            AriaLabel = "拖入文件或文件夹查询占用",
            Children =
            [
                UiKit.Icon(WtIcons.Folder, 24, "wt-dropzone-ico"),
                new Text("将文件或文件夹拖到此处") { Class = "wt-dropzone-title" },
                new Text("支持 Restart Manager 与句柄扫描兜底；不修改文件") { Class = "wt-dropzone-sub" },
            ],
        };
        dropZone.OnDragOver = e =>
        {
            e.Effect = DragDropEffects.Copy;
            e.PreventDefault();
            e.StopPropagation();
        };
        dropZone.OnDrop = e =>
        {
            string? path = null;
            if (e.Data.Files.Count > 0)
            {
                path = e.Data.Files[0].Path;
            }
            else if (e.Data.Uris.Count > 0 && e.Data.Uris[0].IsFile)
            {
                path = e.Data.Uris[0].LocalPath;
            }

            e.PreventDefault();
            e.StopPropagation();
            if (!string.IsNullOrWhiteSpace(path))
            {
                model.OpenFileOccupancy(path);
            }
        };
        body.Children.Add(dropZone);

        var pathInput = new Input
        {
            Value = ui.FileOccupancyPath,
            Placeholder = "输入文件或文件夹路径",
            AriaLabel = "文件或文件夹路径",
            Class = "wt-input",
            OnInput = e => model.SetFileOccupancyPath(e.Value),
            OnSubmit = e => _ = model.QueryFileOccupancyAsync(e.Value),
        };
        var pathRow = new Div { Class = "wt-row" };
        pathRow.Children.Add(pathInput);
        pathRow.Children.Add(UiKit.Button("选择文件", () => _ = model.BrowseFileOccupancyAsync(false), "small"));
        pathRow.Children.Add(UiKit.Button("选择文件夹", () => _ = model.BrowseFileOccupancyAsync(true), "small"));
        pathRow.Children.Add(UiKit.Button("查询", () => _ = model.QueryFileOccupancyAsync(ui.FileOccupancyPath), "primary small"));
        body.Children.Add(pathRow);

        var recursiveRow = new Div { Class = "wt-field-row" };
        recursiveRow.Children.Add(new Div
        {
            Class = "wt-field-text",
            Children =
            [
                new Text("包含子目录") { Class = "wt-field-label" },
                new Text("查询文件夹时递归包含其后代文件（最多 256 个文件/2048 个句柄标识）") { Class = "wt-field-desc" },
            ],
        });
        var recursiveToggle = new Div
        {
            Class = "wt-switch" + (ui.FileOccupancyRecursive ? " on" : string.Empty),
            Role = Role.Switch,
            TabIndex = 0,
            AriaLabel = "包含子目录",
            Children = [new Div { Class = "wt-switch-knob" }],
        };
        recursiveToggle.OnClick = e =>
        {
            e.StopPropagation();
            model.SetFileOccupancyRecursive(!ui.FileOccupancyRecursive);
        };
        recursiveRow.Children.Add(recursiveToggle);
        body.Children.Add(recursiveRow);

        if (ui.FileOccupancyBusy)
        {
            int percent = Math.Clamp(ui.FileOccupancyPercent, 0, 100);
            var progress = new Div { Class = "wt-progress" };
            progress.Children.Add(new Div { Class = "wt-progress-fill", Style = string.Create(CultureInfo.InvariantCulture, $"width:{percent}%") });
            body.Children.Add(progress);
            body.Children.Add(new Text(Loc.T(string.Create(CultureInfo.InvariantCulture, $"正在查询占用… {percent}% · {StageText(ui.FileOccupancyStage)}"))) { Class = "wt-field-desc" });
        }

        if (!string.IsNullOrEmpty(ui.FileOccupancyError))
        {
            body.Children.Add(new Div
            {
                Class = "wt-notice-box wt-notice-warning",
                Children = [new Text(ui.FileOccupancyError!)],
            });
        }

        if (ui.FileOccupancyResult is { } result)
        {
            var summary = new Div { Class = "wt-occ-summary" };
            summary.Children.Add(new Text(result.Occupants.Count == 0 ? "未发现占用该路径的进程" : Loc.T(string.Create(CultureInfo.InvariantCulture, $"发现 {result.Occupants.Count} 个占用进程"))) { Class = "wt-detail-card-title" });
            if (result.IsPartial)
            {
                summary.Children.Add(new Span("部分结果") { Class = "wt-mini-badge" });
            }

            if (result.TimedOut)
            {
                summary.Children.Add(new Span("句柄扫描超时") { Class = "wt-mini-badge" });
            }

            if (!string.IsNullOrEmpty(result.Note))
            {
                summary.Children.Add(new Text(LocalizeOccupancyNote(result.Note!)) { Class = "wt-field-desc" });
            }

            body.Children.Add(summary);

            if (result.Occupants.Count > 0)
            {
                var list = new Div { Class = "wt-occ-list" };
                foreach (FileOccupant occupant in result.Occupants)
                {
                    FileOccupant captured = occupant;
                    var row = new Div { Class = "wt-occ-row" };
                    row.Children.Add(UiKit.AppGlyph(occupant.Name, occupant.Name));
                    var text = new Div
                    {
                        Class = "wt-occ-text",
                        Children =
                        [
                            new Text(Loc.T(string.Create(CultureInfo.InvariantCulture, $"{occupant.Name}（PID {occupant.Pid}）"))) { Class = "wt-mt-name" },
                            new Text((occupant.Source == FileOccupancySource.RestartManager ? "Restart Manager" : Loc.T("句柄扫描")) + (string.IsNullOrWhiteSpace(occupant.Path) ? string.Empty : " · " + SensitiveDisplay.Text(model, occupant.Path))) { Class = "wt-mt-sub" },
                        ],
                    };
                    row.Children.Add(text);
                    row.Children.Add(UiKit.Button("转到进程", () => model.FileOccupancyGoToProcess(captured), "ghost small"));
                    row.Children.Add(UiKit.Button("结束进程", () => model.FileOccupancyEndProcess(captured), "danger-soft small"));
                    list.Children.Add(row);
                }

                body.Children.Add(list);
            }

            if (result.Unqueryable.Count > 0)
            {
                var masked = new List<string>(result.Unqueryable.Count);
                for (int i = 0; i < result.Unqueryable.Count; i++)
                {
                    masked.Add(SensitiveDisplay.Text(model, result.Unqueryable[i]));
                }

                body.Children.Add(new Text(Loc.T(string.Create(CultureInfo.InvariantCulture, $"无法查询的路径（{result.Unqueryable.Count}）：{string.Join(Loc.IsEnglish ? ", " : "、", masked)}"))) { Class = "wt-field-desc" });
            }

            body.Children.Add(new Div
            {
                Class = "wt-row",
                Children = [UiKit.Button("复制结果", () => _ = model.CopyTextAndToastAsync(BuildOccupancyText(model, result), "已复制文件占用结果"), "ghost small", icon: WtIcons.Copy)],
            });
        }

        var dialog = new Div
        {
            Class = "wt-dialog wide wt-occupancy-dialog",
            Children =
            [
                DialogHeader(WtIcons.Folder, "文件占用", "查询占用指定文件或文件夹的进程；优先使用 Restart Manager，失败或目录场景使用句柄扫描。", model.CloseFileOccupancyDialog),
                body,
                DialogFooter(null, UiKit.Button("关闭", model.CloseFileOccupancyDialog, "primary")),
            ],
        };
        return ModalOverlay(animateIn, model.CloseFileOccupancyDialog, dialog);
    }

    private static string LocalizeOccupancyNote(string note)
    {
        if (!Loc.IsEnglish || note.Length == 0)
        {
            return Loc.T(note);
        }

        // Probe notes combine controlled clauses with "；"; localize each fragment so composite
        // notes keep their exact-key translations without treating arbitrary data as a message.
        string[] clauses = note.Split('；', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (clauses.Length <= 1)
        {
            return Loc.T(note);
        }

        for (int i = 0; i < clauses.Length; i++)
        {
            clauses[i] = Loc.T(clauses[i]);
        }

        return string.Join("; ", clauses);
    }

    private static string StageText(string stage) => stage switch
    {
        "restart-manager" => "Restart Manager 查询",
        "handle-scan" => "句柄扫描",
        "done" => "完成",
        _ => "准备中",
    };

    private static string BuildOccupancyText(AppModel model, FileOccupancyResult result)
    {
        var builder = new StringBuilder();
        builder.AppendLine(Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径: {SensitiveDisplay.Text(model, result.Path)}")));
        builder.AppendLine(result.IsPartial
            ? Loc.T(string.Create(CultureInfo.InvariantCulture, $"占用进程: {result.Occupants.Count}（部分结果）"))
            : Loc.T(string.Create(CultureInfo.InvariantCulture, $"占用进程: {result.Occupants.Count}")));
        foreach (FileOccupant occupant in result.Occupants)
        {
            builder.AppendLine(occupant.Name + "	PID " + occupant.Pid.ToString(CultureInfo.InvariantCulture) + "	" + (occupant.Source == FileOccupancySource.RestartManager ? "Restart Manager" : Loc.T("句柄扫描")) + "	" + SensitiveDisplay.Text(model, occupant.Path ?? "—"));
        }

        if (!string.IsNullOrEmpty(result.Note))
        {
            builder.AppendLine(LocalizeOccupancyNote(result.Note!));
        }

        return builder.ToString();
    }

    public static Node BuildAdvancedDialog(AppModel model, UiState ui, bool animateIn = false)
    {
        ProcessAdvancedOptions? options = ui.AdvancedOptions;
        var body = new Div { Class = "wt-dialog-body" };
        if (!string.IsNullOrEmpty(ui.AdvancedError))
        {
            body.Children.Add(new Div
            {
                Class = "wt-notice-box wt-notice-warning",
                Children = [new Text(ui.AdvancedError!)],
            });
        }
        else if (options is null)
        {
            body.Children.Add(new Text("正在读取进程高级设置…") { Class = "wt-field-desc" });
        }
        else
        {
            body.Children.Add(new Text("CPU 亲和性") { Class = "wt-field-label" });
            var affinity = new Div { Class = "wt-choice-row wt-choice-wrap" };
            int count = Math.Min(options.LogicalProcessorCount, 64);
            for (int i = 0; i < count; i++)
            {
                int captured = i;
                bool active = (ui.AdvancedAffinityMask & (1UL << i)) != 0;
                var choice = new Div
                {
                    Class = "wt-choice" + (active ? " active" : string.Empty),
                    Role = Role.Radio,
                    TabIndex = 0,
                    AriaLabel = "CPU " + i.ToString(CultureInfo.InvariantCulture),
                    Children = [new Text("CPU " + i.ToString(CultureInfo.InvariantCulture))],
                };
                choice.OnClick = e =>
                {
                    e.StopPropagation();
                    model.ToggleAdvancedAffinity(captured);
                };
                affinity.Children.Add(choice);
            }

            body.Children.Add(affinity);

            body.Children.Add(new Text("I/O 优先级") { Class = "wt-field-label" });
            string[] ioLabels = ["很低", "低", "正常", "高", "关键"];
            body.Children.Add(BuildChoiceInline(ioLabels, (int)ui.AdvancedIoPriority, index => model.SetAdvancedIoPriority((IoPriorityLevel)index)));

            body.Children.Add(new Text("内存优先级") { Class = "wt-field-label" });
            string[] memoryLabels = ["1 最低", "2 低", "3 中", "4 低于正常", "5 正常"];
            body.Children.Add(BuildChoiceInline(memoryLabels, Math.Clamp(ui.AdvancedMemoryPriority - 1, 0, 4), index => model.SetAdvancedMemoryPriority(index + 1)));

            body.Children.Add(new Text("CPU 集") { Class = "wt-field-label" });
            if (!options.CpuSetsSupported || options.AvailableCpuSets.Count == 0)
            {
                body.Children.Add(new Text("当前系统不支持 CPU 集，或未返回可用 CPU 集。") { Class = "wt-field-desc" });
            }
            else
            {
                var sets = new Div { Class = "wt-choice-row wt-choice-wrap" };
                foreach (int setId in options.AvailableCpuSets)
                {
                    int captured = setId;
                    bool active = ui.AdvancedCpuSets.Contains(setId);
                    var choice = new Div
                    {
                        Class = "wt-choice" + (active ? " active" : string.Empty),
                        Role = Role.Radio,
                        TabIndex = 0,
                        AriaLabel = "CPU 集 " + setId.ToString(CultureInfo.InvariantCulture),
                        Children = [new Text("#" + setId.ToString(CultureInfo.InvariantCulture))],
                    };
                    choice.OnClick = e =>
                    {
                        e.StopPropagation();
                        model.ToggleAdvancedCpuSet(captured);
                    };
                    sets.Children.Add(choice);
                }

                body.Children.Add(sets);
            }

            body.Children.Add(new Text("高级操作按进程身份校验；需要管理员权限时请以管理员身份重启 WinTask。高风险操作会要求确认。") { Class = "wt-field-desc" });
        }

        var dialog = new Div
        {
            Class = "wt-dialog wide wt-advanced-dialog",
            Children =
            [
                DialogHeader(WtIcons.Sliders, "高级进程设置", "CPU 亲和性、I/O 优先级、内存优先级与 CPU 集", model.CloseAdvancedDialog),
                body,
                DialogFooter(
                    null,
                    UiKit.Button("取消", model.CloseAdvancedDialog, "ghost"),
                    UiKit.Button(Loc.T("应用", "action"), () => _ = model.ApplyAdvancedOptionsAsync(), "primary", disabled: options is null)),
            ],
        };
        return ModalOverlay(animateIn, model.CloseAdvancedDialog, dialog);
    }
}
