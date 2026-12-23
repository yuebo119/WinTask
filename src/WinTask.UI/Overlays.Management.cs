using System;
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
        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CancelActionConfirm();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text(pending.Title) { Class = "wt-dialog-title" },
                                new Text(pending.Message) { Class = "wt-dialog-desc" },
                            ],
                        },
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("取消", model.CancelActionConfirm, "ghost"),
                                UiKit.Button(pending.ConfirmLabel, model.ConfirmActionPending, pending.Destructive ? "danger" : "primary"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

    public static Node BuildColumnDialog(AppModel model, UiState ui, bool animateIn = false)
    {
        var body = new Div { Class = "wt-dialog-body" };
        var search = new Input
        {
            Value = ui.ColumnDialogSearch,
            Placeholder = "搜索列名称",
            AriaLabel = "搜索列",
            Class = "wt-input",
            OnInput = e => model.SetColumnDialogSearch(e.Value),
        };
        body.Children.Add(search);

        var categories = new Div { Class = "wt-choice-row wt-choice-wrap" };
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
        foreach ((string key, string label) in categoryDefs)
        {
            string captured = key;
            var choice = new Div
            {
                Class = "wt-choice" + (ui.ColumnDialogCategory == key ? " active" : string.Empty),
                Role = Role.Radio,
                TabIndex = 0,
                AriaLabel = "列分类：" + label,
                Children = [new Text(label)],
            };
            choice.OnClick = e =>
            {
                e.StopPropagation();
                model.SetColumnDialogCategory(captured);
            };
            categories.Children.Add(choice);
        }

        body.Children.Add(categories);

        body.Children.Add(new Div
        {
            Class = "wt-field-row",
            Children =
            [
                new Div
                {
                    Class = "wt-field-text",
                    Children =
                    [
                        new Text("资源值显示") { Class = "wt-field-label" },
                        new Text("内存/磁盘/网络列显示实际值或占系统容量百分比") { Class = "wt-field-desc" },
                    ],
                },
                BuildChoiceInline(
                    ["实际值", "百分比"],
                    ui.ResourceMode == ResourceDisplayMode.Percent ? 1 : 0,
                    index => model.SetResourceDisplayMode(index == 1 ? ResourceDisplayMode.Percent : ResourceDisplayMode.Actual)),
            ],
        });

        string query = ui.ColumnDialogSearch.Trim();
        var list = new Div { Class = "wt-col-dialog-list" };
        foreach (ProcessColumnKey key in ProcessColumnLayout.NormalizeOrder(model.Ui.Peek().ColumnOrder))
        {
            if (!ColumnMatches(key, ui.ColumnDialogCategory, query))
            {
                continue;
            }

            bool isName = key == ProcessColumnKey.Name;
            bool visible = isName || !ui.HiddenColumns.Contains(key);
            var row = new Div { Class = "wt-field-row wt-col-row" };
            row.Children.Add(new Div
            {
                Class = "wt-field-text",
                Children =
                [
                    new Text(ProcessColumnLayout.Title(key)) { Class = "wt-field-label" },
                    new Text(ProcessColumnLayout.CategoryTitle(ProcessColumnLayout.CategoryOf(key))) { Class = "wt-field-desc" },
                ],
            });
            ProcessColumnKey capturedKey = key;
            var actions = new Div { Class = "wt-col-row-actions" };
            actions.Children.Add(UiKit.IconButton(WtIcons.ArrowUp, () => model.MoveColumn(capturedKey, -1), "上移列 " + ProcessColumnLayout.Title(capturedKey), size: 14, tooltip: "上移"));
            actions.Children.Add(UiKit.IconButton(WtIcons.ArrowDown, () => model.MoveColumn(capturedKey, 1), "下移列 " + ProcessColumnLayout.Title(capturedKey), size: 14, tooltip: "下移"));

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

            actions.Children.Add(toggle);
            row.Children.Add(actions);
            list.Children.Add(row);
        }

        if (list.Children.Count == 0)
        {
            list.Children.Add(new Div
            {
                Class = "wt-notice-box",
                Children = [new Text("没有匹配的列")],
            });
        }

        body.Children.Add(list);

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseColumnDialog();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog wide wt-columns-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text("选择列") { Class = "wt-dialog-title" },
                                new Text("勾选要显示的列；列顺序、宽度与显示状态会自动保存并在重启后保留") { Class = "wt-dialog-desc" },
                            ],
                        },
                        body,
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("全选", model.ShowAllColumns, "ghost small"),
                                UiKit.Button("清空", model.ClearOptionalColumns, "ghost small"),
                                UiKit.Button("自动宽度", model.AutoFitAllColumns, "ghost small"),
                                UiKit.Button("恢复默认", model.ResetColumns, "ghost small"),
                                new Div { Class = "wt-toolbar-spacer" },
                                UiKit.Button("完成", model.CloseColumnDialog, "primary small"),
                            ],
                        },
                    ],
                },
            ],
        };
    }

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
            || ProcessColumnLayout.Title(key).Contains(query, StringComparison.OrdinalIgnoreCase)
            || ProcessColumnLayout.ShortTitle(key).Contains(query, StringComparison.OrdinalIgnoreCase);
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
                summary.Children.Add(new Text(result.Note!) { Class = "wt-field-desc" });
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
                            new Text((occupant.Source == FileOccupancySource.RestartManager ? "Restart Manager" : Loc.T("句柄扫描")) + (string.IsNullOrWhiteSpace(occupant.Path) ? string.Empty : " · " + occupant.Path)) { Class = "wt-mt-sub" },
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
                body.Children.Add(new Text(Loc.T(string.Create(CultureInfo.InvariantCulture, $"无法查询的路径（{result.Unqueryable.Count}）：{string.Join(Loc.IsEnglish ? ", " : "、", result.Unqueryable)}"))) { Class = "wt-field-desc" });
            }

            body.Children.Add(new Div
            {
                Class = "wt-row",
                Children = [UiKit.Button("复制结果", () => _ = model.CopyTextAndToastAsync(BuildOccupancyText(result), "已复制文件占用结果"), "ghost small", icon: WtIcons.Copy)],
            });
        }

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseFileOccupancyDialog();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog wide wt-occupancy-dialog",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text("文件占用") { Class = "wt-dialog-title" },
                                new Text("查询哪些进程正在占用指定文件或文件夹；优先使用 Restart Manager，失败或目录场景使用辅助进程句柄扫描") { Class = "wt-dialog-desc" },
                            ],
                        },
                        body,
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children = [UiKit.Button("关闭", model.CloseFileOccupancyDialog, "primary small")],
                        },
                    ],
                },
            ],
        };
    }

    private static string StageText(string stage) => stage switch
    {
        "restart-manager" => "Restart Manager 查询",
        "handle-scan" => "句柄扫描",
        "done" => "完成",
        _ => "准备中",
    };

    private static string BuildOccupancyText(FileOccupancyResult result)
    {
        var builder = new StringBuilder();
        builder.AppendLine(Loc.T(string.Create(CultureInfo.InvariantCulture, $"路径: {result.Path}")));
        builder.AppendLine(result.IsPartial
            ? Loc.T(string.Create(CultureInfo.InvariantCulture, $"占用进程: {result.Occupants.Count}（部分结果）"))
            : Loc.T(string.Create(CultureInfo.InvariantCulture, $"占用进程: {result.Occupants.Count}")));
        foreach (FileOccupant occupant in result.Occupants)
        {
            builder.AppendLine(occupant.Name + "	PID " + occupant.Pid.ToString(CultureInfo.InvariantCulture) + "	" + (occupant.Source == FileOccupancySource.RestartManager ? "Restart Manager" : Loc.T("句柄扫描")) + "	" + (occupant.Path ?? "—"));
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

        return new Div
        {
            Class = "wt-overlay" + (animateIn ? " wt-motion-in" : string.Empty),
            OnPointerDown = e =>
            {
                e.StopPropagation();
                model.CloseAdvancedDialog();
            },
            Children =
            [
                new Div
                {
                    Class = "wt-dialog wide",
                    OnPointerDown = e => e.StopPropagation(),
                    Children =
                    [
                        new Div
                        {
                            Class = "wt-dialog-header",
                            Children =
                            [
                                new Text("高级进程设置") { Class = "wt-dialog-title" },
                                new Text("CPU 亲和性、I/O 优先级、内存优先级与 CPU 集") { Class = "wt-dialog-desc" },
                            ],
                        },
                        body,
                        new Div
                        {
                            Class = "wt-dialog-footer",
                            Children =
                            [
                                UiKit.Button("取消", model.CloseAdvancedDialog, "ghost"),
                                UiKit.Button(Loc.T("应用", "action"), () => _ = model.ApplyAdvancedOptionsAsync(), "primary", disabled: options is null),
                            ],
                        },
                    ],
                },
            ],
        };
    }
}
