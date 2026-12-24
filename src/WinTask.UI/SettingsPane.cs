using System;
using AwAUI;
using AwAUI.Svg;
using AwAUI.UI;
using WinTask.Domain;

namespace WinTask.UI;

/// <summary>
/// Unified Win11-style settings dialog body: all categories render as one continuous scrollable
/// page while the left navigation acts as a scroll-spy table of contents. Keeping the scroll
/// controller in this component preserves position across settings-triggered shell rebuilds.
/// </summary>
public sealed class SettingsPane : Component
{
    private readonly record struct SettingCategory(string Key, string Title, string Description, SvgDocument Icon);

    private static readonly SettingCategory[] s_categories =
    [
        new("appearance", "外观与主题", "主题、强调色、界面密度与动效偏好；所有更改即时生效并自动保存。", WtIcons.Sun),
        new("process", "进程与视图", "应用分组口径与进程页分区方式，仅影响“应用”视图。", WtIcons.Apps),
        new("startup", "启动与窗口", "登录启动、默认页面、窗口关闭行为与全局热键。", WtIcons.Rocket),
        new("refresh", "采样与刷新", "前台与后台采样节拍、图表时间范围与刷新状态。", WtIcons.Refresh),
        new("components", "托盘与监控", "托盘图标、悬停卡片、桌面与任务栏监控及告警阈值。", WtIcons.Cpu),
        new("history", "历史与接口", "本地历史、保留策略与只读 MCP 接口；数据仅保存在本机。", WtIcons.History),
        new("alerts", "提醒与诊断", "诊断横幅、通知提示、历史警告与泄漏提示。", WtIcons.Alert),
        new("rules", "规则与自动化", "按进程名或路径匹配并设置优先级或效率模式，支持回滚。", WtIcons.Sliders),
        new("permission", "权限与系统", "当前权限、按次 UAC 提权与任务管理器替换（IFEO）。", WtIcons.Shield),
        new("cleanup", "存储与清理", "清理临时文件与旧版原生库；不会触碰用户数据或其他文件。", WtIcons.Folder),
        new("language", "语言与区域", "界面语言与数字、单位格式；切换后立即生效。", WtIcons.Globe),
        new("update", "更新与版本", "GitHub Releases 版本检查、下载校验与失败回滚。", WtIcons.ArrowDown),
        new("about", "关于", "版本信息、项目支持、开源许可与诊断工具。", WtIcons.Info),
    ];

    private readonly ScrollController _controller = new();
    private readonly Ref<Element> _scrollRef = new();
    private readonly Ref<Element>[] _navRefs = new Ref<Element>[s_categories.Length];
    private readonly Ref<Element>[] _sectionRefs = new Ref<Element>[s_categories.Length];
    private double _savedY;
    private string? _lastRequested;
    private int _activeIndex = -1;

    public SettingsPane()
    {
        for (int i = 0; i < s_categories.Length; i++)
        {
            _navRefs[i] = new Ref<Element>();
            _sectionRefs[i] = new Ref<Element>();
        }
    }

    public AppModel? Model { get; set; }

    public string RequestedCategory { get; set; } = "appearance";

    public bool AnimateIn { get; set; }

    protected override void OnUnmount()
    {
        _lastRequested = null;
        _activeIndex = -1;
        base.OnUnmount();
    }

    protected override Node Build()
    {
        Loc.Use(Model?.Settings.Language.Preference ?? LanguagePreference.SimplifiedChinese);
        AppModel? model = Model;
        if (model is null)
        {
            return new Div { Class = "wt-settings" };
        }

        UiState ui = model.Ui.Value;
        int requestedIndex = FindCategoryIndex(RequestedCategory);
        if (requestedIndex < 0)
        {
            requestedIndex = 0;
        }

        bool scrollToRequested = !string.Equals(_lastRequested, s_categories[requestedIndex].Key, StringComparison.Ordinal);
        _lastRequested = s_categories[requestedIndex].Key;

        var nav = new Div { Class = "wt-settings-nav", AriaLabel = "设置分类" };
        for (int i = 0; i < s_categories.Length; i++)
        {
            SettingCategory category = s_categories[i];
            string captured = category.Key;
            int capturedIndex = i;
            var item = new Div
            {
                Class = "wt-settings-nav-item",
                Role = Role.Tab,
                TabIndex = 0,
                AriaLabel = category.Title,
                Ref = _navRefs[i],
                Children = [UiKit.Icon(category.Icon, 16), new Text(category.Title)],
            };
            item.OnClick = e =>
            {
                e.StopPropagation();
                if (!string.Equals(Model?.Ui.Peek().SettingsCategory, captured, StringComparison.Ordinal))
                {
                    Model?.SetSettingsCategory(captured);
                }
                else
                {
                    ScrollToIndex(capturedIndex);
                }
            };
            item.OnKeyDown = e =>
            {
                if (e.Key is "Enter" or " ")
                {
                    e.PreventDefault();
                    e.StopPropagation();
                    if (!string.Equals(Model?.Ui.Peek().SettingsCategory, captured, StringComparison.Ordinal))
                    {
                        Model?.SetSettingsCategory(captured);
                    }
                    else
                    {
                        ScrollToIndex(capturedIndex);
                    }
                }
            };
            nav.Children.Add(item);
        }

        var sections = new Div { Class = "wt-settings-sections" };
        for (int i = 0; i < s_categories.Length; i++)
        {
            SettingCategory category = s_categories[i];
            var head = new Div
            {
                Class = "wt-settings-section-head",
                Children =
                [
                    new Div { Class = "wt-settings-section-icon", Children = [UiKit.Icon(category.Icon, 18)] },
                    new Div
                    {
                        Class = "wt-settings-section-title-block",
                        Children =
                        [
                            new Text(category.Title) { Class = "wt-settings-section-title" },
                            new Text(category.Description) { Class = "wt-settings-section-desc" },
                        ],
                    },
                ],
            };
            var body = new Div
            {
                Class = "wt-settings-section-body",
                Children = Overlays.BuildSettingsCategoryBody(model, ui, category.Key),
            };
            sections.Children.Add(new Div
            {
                Class = "wt-settings-section",
                Ref = _sectionRefs[i],
                Children = [head, body],
            });
        }

        var scroll = new Div
        {
            Class = "wt-settings-scroll",
            Ref = _scrollRef,
            ScrollController = _controller,
            OnScroll = e =>
            {
                _savedY = e.Offset.Y;
                UpdateActiveNav(force: false);
            },
            Children = [sections],
        };

        var bodyRow = new Div { Class = "wt-settings-body", Children = [nav, scroll] };
        var footer = new Div
        {
            Class = "wt-settings-footer",
            Children =
            [
                new Text("更改即时生效并自动持久化到本地") { Class = "wt-settings-footnote" },
                UiKit.Button("完成", model.CloseSettings, "primary"),
            ],
        };
        var dialog = new Div
        {
            Class = "wt-settings",
            Children =
            [
                Overlays.DialogHeader(WtIcons.Settings, "设置", "统一管理外观、行为、数据与系统集成；所有更改即时生效并自动保存。", model.CloseSettings),
                bodyRow,
                footer,
            ],
        };

        Root?.RequestAfterLayout(() =>
        {
            if (scrollToRequested)
            {
                ScrollToIndex(requestedIndex, updateModel: false);
            }
            else if (_savedY > 0.5)
            {
                _controller.JumpTo(0, _savedY);
                UpdateActiveNav(force: true);
            }
            else
            {
                UpdateActiveNav(force: true);
            }
        });

        Node node = Overlays.ModalOverlay(AnimateIn, model.CloseSettings, dialog);
        return Loc.Apply(node);
    }

    private static int FindCategoryIndex(string key)
    {
        for (int i = 0; i < s_categories.Length; i++)
        {
            if (string.Equals(s_categories[i].Key, key, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private void ScrollToIndex(int index, bool updateModel = false)
    {
        if (index < 0 || index >= _sectionRefs.Length)
        {
            return;
        }

        Element? section = _sectionRefs[index].Current;
        if (section is null)
        {
            return;
        }

        Rect sectionRect = section.GetBoundingClientRect();
        Rect scrollRect = _scrollRef.Current?.GetBoundingClientRect() ?? default;
        double delta = scrollRect.Height > 0 ? sectionRect.Top - scrollRect.Top : sectionRect.Top;
        double target = Math.Max(0d, _controller.OffsetY + delta - 10d);
        _controller.JumpTo(0, target);
        _savedY = target;
        UpdateActiveNav(force: true, preferredIndex: index);
        _ = updateModel;
    }

    private void UpdateActiveNav(bool force, int preferredIndex = -1)
    {
        if (!force && _activeIndex == preferredIndex && preferredIndex >= 0)
        {
            return;
        }

        int active = preferredIndex >= 0 ? preferredIndex : ComputeActiveIndex();
        if (!force && active == _activeIndex)
        {
            return;
        }

        _activeIndex = active;
        for (int i = 0; i < _navRefs.Length; i++)
        {
            Element? item = _navRefs[i].Current;
            if (item is null)
            {
                continue;
            }

            if (i == active)
            {
                item.SetStyleOverride("background", "var(--wt-sel)");
                item.SetStyleOverride("color", "var(--wt-primary)");
                item.SetStyleOverride("font-weight", "600");
                item.SetStyleOverride("box-shadow", "inset 2.5px 0 0 var(--wt-primary)");
            }
            else
            {
                item.SetStyleOverride("background", null);
                item.SetStyleOverride("color", null);
                item.SetStyleOverride("font-weight", null);
                item.SetStyleOverride("box-shadow", null);
            }
        }
    }

    private int ComputeActiveIndex()
    {
        Element? scroll = _scrollRef.Current;
        if (scroll is null)
        {
            return 0;
        }

        Rect scrollRect = scroll.GetBoundingClientRect();
        if (scrollRect.Height <= 0)
        {
            return 0;
        }

        double threshold = scrollRect.Top + Math.Min(96d, scrollRect.Height * 0.25d);
        int active = 0;
        for (int i = 0; i < _sectionRefs.Length; i++)
        {
            Element? section = _sectionRefs[i].Current;
            if (section is null)
            {
                continue;
            }

            Rect rect = section.GetBoundingClientRect();
            if (rect.Top <= threshold)
            {
                active = i;
            }
            else
            {
                break;
            }
        }

        if (_controller.MaxOffset.Y > 0.5
            && _controller.OffsetY >= _controller.MaxOffset.Y - 4d)
        {
            active = _sectionRefs.Length - 1;
        }

        return active;
    }
}
