# WinTask 0.4.0 实现验证记录（进行中）

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-24 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；AwAUI 0.3.11（ADR-0027）；TUnit 1.95.10；Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0；标准权限会话 |
| 范围 | 0.4.0 已完成批次：0.4-001 统一行悬停详情卡（进程/服务/启动/连接）；0.4-002 暗色主题中性灰阶统一（ADR-0039）；0.4-003 MCP 完善（版本统一、`list_services`/`list_startup` 只读白名单工具、`readOnlyHint`）；0.4-009 服务/启动/连接统一列排序；0.4-010 统一模态框与重做选择列弹窗；0.4-011 单页滚动设置与 13 分类重排（ADR-0040）；0.4-004 可访问性自动化部分；0.4-005 边界测试与性能回归；0.4-008 本轮门禁复验 |
| 结论 | 已落地并通过本地自动化验证：Release 构建 0 警告/0 错误、**270/270 测试通过**（Domain 20、Engine 102、Windows 集成 44、UI Headless 85、Architecture 19）、`dotnet format --verify-no-changes` 通过、`--check-english` 通过、48 张黄金截图生成并人工查看悬停/暗色/设置/列弹窗/文件占用/高级设置/法律弹窗场景、性能探针不回退、依赖漏洞审计无已知漏洞、NativeAOT 单文件发布成功（`WinTask.exe` **27,215,872 字节**，SHA-256 `3a14ef45617635736735a50d8e39b934827dcb051c113d8a8f0217a9441c3010`，`--version` 与 `--cli performance --json` 冒烟通过）。**0.4.0 尚未完成、未发布**：可访问性人工验收、空闲工作集门禁、7 天 soak、外部哈希信誉查询与最终发布门禁仍待后续；**更多语言按用户 2026-12-24 决定暂不纳入 0.4.0，移至 0.5+**。 |

---

## 1. 本轮改动

| 任务 | 改动 | 文件 |
|---|---|---|
| 0.4-001 进程悬停卡 | `ProcessTablePainter` 的唯一名称列悬停详情卡：`应用名 (exe)` + `PID`/`N 个进程`、完整路径（缺失显示 `路径不可用`，等宽折行最多 2 行）、`用户 · 状态标记`（**不显示 CPU/内存**）、搜索命中原因与摘录；仅在名称列触发并跟随鼠标指针，显示前延迟 180 ms、淡入 120 ms、淡出 100 ms；在 `DrawingSurface` 内自绘，零 DOM 重建；通过 `Root.Clock` 调度渲染帧；新增 `LastHoverTooltipText` 诊断文本供测试断言 | `src/WinTask.UI/HoverCardTiming.cs`、`ProcessTablePainter.cs`、`ProcessTable.cs` |
| 0.4-001 管理页悬停卡 | 新增 `ManagementUi.HoverTip`（标题/副标题/字段/说明，字段折行）与 `RowTipController`（页面级绝对定位卡片；只在名称单元格绑定事件，跟随鼠标指针，180 ms 延迟 + 120 ms 淡入 + 100 ms 淡出，`Root.Clock` 调度，`RequestAfterLayout` 边界修正）；服务/启动/连接行及连接分组行预构建隐藏卡片，`SetStyleOverride` 切换 `display/opacity/left/top`；滚动、离开页面、卸载时隐藏；悬停不重建表格、不改 `State<T>` | `src/WinTask.UI/ManagementUi.cs`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`、`ShellStyles.cs` |
| 0.4-002 高级灰阶暗色主题 | `ShellStyles` 暗色 token 重写为五级中性高级灰（chrome `#1a1a1a` / bg `#202020` / card `#262626` / surface `#2e2e2e` / elevated `#363636`），文字 `#ededed`/`#cfcfcf`/`#a0a0a0`，边框 `#3a3a3a`/`#313131`/`#4d4d4d`，悬停 `#313131`，选中 `#34404e`，主色 `#7aa9ff`；同步 `ProcessTablePalette.Dark`、`ChartAreaView` 提示框、`WindowsMonitorOverlay` 暗色覆盖层 | `src/WinTask.UI/ShellStyles.cs`、`ProcessTablePainter.cs`、`ChartAreaView.cs`、`src/WinTask.Windows/WindowsMonitorOverlay.cs` |
| 0.4-003 MCP 完善 | `initialize` 版本改取 `AppRuntime.DefaultVersion`（不再硬编码）；工具全部添加 `annotations.readOnlyHint=true`；新增 `list_services` 与 `list_startup` 只读工具及源生成 JSON 模型；`RuntimeMcpDataSource` 接入 `IServiceStore`/`IStartupStore` 并映射白名单字段（服务：名称/显示名/状态/启动类型/延迟启动/PID/受保护；启动：名称/发布者/启用/位置/需管理员/失效）；无账户、镜像路径、命令行、启动路径、连接地址等敏感字段 | `src/WinTask.Engine/McpServer.cs`、`src/WinTask.Domain/CliModels.cs`、`DomainJsonContext.cs`、`src/WinTask.Desktop/Program.cs` |
| 本地化 | 新增悬停卡相关英文字符串（`路径不可用`/`个进程`/`个连接`/`搜索命中：`） | `src/WinTask.UI/Localization/en.txt` |
| 0.4-009 统一列排序 | `ServiceSortKey` 追加 `Protected/Description`；新增 `StartupSortKey`、`ConnectionSortKey` 与 `ConnectionViewLogic.Sort`；比较辅助统一文本空值/未知枚举/`PID 0`/远端 `*` 与端口 0 永远排后（升/降序一致）；连接分组新增 `preserveOrder` 保留排序输入顺序；`ManagementUi` 表头渲染统一箭头、`aria-sort`、`title` 与 click/Enter/Space；服务 7 列、启动 6 列、连接 8 列全部接入；启动/连接可见行 helper 统一供表格、全选、复制与键盘导航使用；UiState 增加排序键/方向状态 | `src/WinTask.Engine/ManagementViewLogic.cs`、`src/WinTask.UI/AppModel.cs`、`AppModel.Management.cs`、`ManagementUi.cs`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`、`ShellPage.cs` |
| 0.4-010 统一模态框与选择列 | 新增 `ModalOverlay`/`DialogHeader`/`DialogFooter` 共享结构并统一圆角/宽度/字段卡片样式；法律文档、快捷键、运行新任务、确认/动作确认、更新提示、文件占用、高级设置、选择列全部改用；重做选择列弹窗（搜索框+已显示计数、分类 chips+数量、资源值卡片、带图标/固定标记/上下移/开关的列行、空态、底部全选/仅保留名称/自动宽度/恢复默认）；搜索匹配扩展至分类标题并跟随当前语言 | `src/WinTask.UI/Overlays.cs`、`Overlays.Management.cs`、`ShellStyles.cs` |
| 0.4-011 单页滚动设置 | 新增 `SettingsPane`：13 分类一次性渲染到单一 `.wt-settings-scroll`，左侧固定目录通过 scroll-spy + `SetStyleOverride` 跟随当前分区，点击目录定位、重建保留滚动偏移，窄屏转顶部横向目录；`Overlays` 设置分类重排并重写专业文案（更新卡片移入“更新与版本”、泄漏提示移入“提醒与诊断”、暴露“窗口始终置顶”、关于并入统一页面、关于不再有独立滚动区）；保留全部原配置绑定与 schema；新增/更新英文词条 | `src/WinTask.UI/SettingsPane.cs`、`Overlays.cs`、`ShellPage.cs`、`ShellStyles.cs`、`src/WinTask.UI/Localization/en.txt` |
| 测试与截图 | 新增 Headless 测试 4 项（首批：进程悬停卡、管理页悬停卡、悬停延迟淡入淡出、暗色层级对比度）与本轮 2 项（三页表头点击排序与 `aria-sort`、设置连续滚动/scroll-spy/导航定位），并扩展选择列弹窗结构/分类搜索断言；Engine 新增 3 项排序测试（服务/启动/连接全列、缺失值最后、分组保序）；MCP 测试扩展覆盖版本、工具列表、`readOnlyHint`、新工具白名单与敏感字段缺失；黄金截图覆盖 48 张（新增 6 张悬停/暗色场景，刷新设置/列弹窗/文件占用/高级设置/管理页排序表头） | `tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`、`tests/WinTask.Engine.Tests/ManagementLogicTests.cs`、`RulesStartupMcpTests.cs`、`tests/WinTask.GoldenShots/Program.cs` |

## 2. 验证结果

| 检查 | 命令 / 证据 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build WinTask.slnx -c Release` | 成功，0 警告 / 0 错误 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build` | **270/270 通过**（Domain 20、Engine 102、Windows 集成 44、UI Headless 85、Architecture 19），0 跳过 |
| 代码格式 | `dotnet format WinTask.slnx --verify-no-changes` | 通过（无改动输出） |
| 英文界面扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` | `English UI scan passed: no untranslated Chinese in tested states` |
| 黄金截图 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- local/golden-0.4` | 48 张生成成功；人工查看设置（外观/组件/关于）、选择列、文件占用、高级设置、法律弹窗及服务/启动/连接页排序表头与新图；悬停/暗色场景保留 |
| 性能探针 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 30` | 排序 P95 **1.164 ms**（≤100）、平滑帧 P95 **2.138 ms**、跳转帧 P95 **11.699 ms**（≤16.7）、最大跳转 13.494 ms；无回退 |
| 漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目无已知漏洞 |
| NativeAOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o local/aot-0.4` | 成功；`WinTask.exe` **27,215,872 字节**，SHA-256 `3a14ef45617635736735a50d8e39b934827dcb051c113d8a8f0217a9441c3010`；`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 返回 `schemaVersion=1` 真实数据（发布时预期随 0.4.0 版本准备统一更新版本号） |
| 管理排序（自动化） | Engine `Service_view_sorts_by_every_column_with_missing_values_last`、`Startup_view_sorts_by_every_column_and_keeps_unknown_impact_last`、`Connection_view_sorts_by_every_column_and_preserves_group_order`；Headless `Management_pages_share_clickable_column_sorting_with_aria_state` | 覆盖全部排序键、缺失/Unknown 最后、升降序切换、分组保序；Headless 点击服务 PID/状态、启动发布者/启动影响、连接协议表头，断言模型排序状态、`aria-sort`、箭头类与行顺序 |
| 设置滚动与定位（自动化） | Headless `Settings_page_scroll_spy_and_nav_clicks_track_continuous_sections`、`About_page_exposes_actions_and_embedded_legal_documents` | 断言 13 分区共享一个 `.wt-settings-scroll`、无旧 `.wt-about-scroll`、初始激活“外观与主题”、滚到底激活“关于”、点击目录切换到“规则与自动化”并定位分区、同分类点击从底部滚回分区；旧设置/关于/清理/规则测试保持通过 |
| 暗色对比度（自动化） | Headless `Dark_theme_uses_neutral_graphite_layers_with_readable_contrast` | 五级 layer RGB 三通道相等且亮度严格递增；`--wt-fg` 对卡片 ≥7:1；`--wt-fg2` / `--wt-muted-fg` / `--wt-primary` 对卡片 ≥4.5:1；自绘暗色表体像素与 CSS `--wt-card` 一致 |
| 悬停卡行为（自动化） | Headless `Process_table_hover_card_shows_path_and_key_fields_and_clears_on_leave`、`Management_pages_show_row_hover_cards_with_key_fields_and_wrap_long_paths`、`Management_hover_card_delays_then_fades_in_and_out` | 进程卡含路径/PID/状态且不含 CPU/内存，延迟期间不绘制，仅名称列触发、移到其他列淡出清空；服务/启动/连接/连接分组卡仅在名称单元格触发，长路径折行使卡片增高；手动时钟验证 180 ms 延迟 → 淡入透明度 0→中间值→1 → 离开后淡出中间值→隐藏 |
| 选择列弹窗（自动化） | Headless `ColumnDialog_advanced_dialog_and_window_picker_work` | 断言 `.wt-columns-dialog`、Header/Footer 结构、7 个分类 chip、已显示/仅保留名称/自动宽度/恢复默认文案；搜索“基本信息”只保留基本信息列；既有开关/清除/全选/恢复默认/资源值/高级设置/窗口拾取断言通过 |
| MCP（自动化） | Engine `Mcp_protocol_is_read_only_whitelisted_and_rejects_explicitly` | `initialize` 版本来自 `AppRuntime.DefaultVersion`；`tools/list` 含 6 个只读工具与 `readOnlyHint: true`；`list_services`/`list_startup` 返回白名单字段且不含账户/镜像路径/命令行/目标路径；未知工具、非法范围、超时、超大请求仍显式拒绝 |

## 3. 暗色主题色阶与对比度

| 层级/角色 | Token | 值 | 用途 |
|---|---|---|---|
| 窗口框架 | `--wt-chrome` | `#1a1a1a` | 标题栏/菜单栏/标签栏/状态栏 |
| 画布 | `--wt-bg` | `#202020` | 页面内容区 |
| 卡片 | `--wt-card` | `#262626` | 主卡片/自绘进程表表面 |
| 内嵌表面 | `--wt-surface` | `#2e2e2e` | 卡片内嵌块、输入/分组表面 |
| 浮层/悬停卡 | `--wt-elevated` | `#363636` | 菜单、对话框、Sheet、悬停卡、提示框 |
| 主文字/次级/弱化 | `--wt-fg` / `--wt-fg2` / `--wt-muted-fg` | `#ededed` / `#cfcfcf` / `#a0a0a0` | 卡片背景上对比度分别 ≥7:1 / ≥4.5:1 / ≥4.5:1 |
| 主色 | `--wt-primary` | `#7aa9ff` | 焦点、选中、主按钮、链接；卡片上 ≥4.5:1 |
| 悬停/选中/边框 | `--wt-hover` / `--wt-sel` / `--wt-border` | `#313131` / `#34404e` / `#3a3a3a` | 行悬停、行选中、浮层与输入边框 |

## 4. 悬停详情卡内容矩阵

| 列表 | 标题/副标题 | 关键字段 |
|---|---|---|
| 进程/进程组 | `应用名 (exe)`（同名去重）；右侧 `PID n` 或 `N 个进程` | 仅在名称列悬停触发并跟随鼠标；完整路径（等宽折行，最多 2 行）；`用户 · 状态标记（受保护/效率模式/已挂起/无响应/管理员/32 位）`（不显示 CPU/内存）；搜索命中时追加 `搜索命中：<原因>` 与摘录 |
| 服务 | 显示名 + 服务名 | 状态 · 启动类型、PID、登录身份、组、保护、路径（等宽折行）、描述（约 220 字上限） |
| 启动项 | 名称 + 发布者 | 状态、作用域、启动影响（无数据 `—`）、所需权限（需管理员时）、签名、命令（等宽折行）、失效说明 |
| 连接 | 应用名 + `exe · PID · 进程角色` | 端点 `协议 · 状态 · IPv4/IPv6`、本地地址:端口、远端地址:端口（无远端 `—`）、进程路径（等宽折行） |
| 连接分组 | 应用名 + `N 个连接`（+ 未知/无所属） | 主程序路径（等宽折行） |

卡片统一 `--wt-elevated` + `--wt-border` + 8 px 圆角 + `--wt-shadow-pop`，**仅在名称列/名称单元格触发**，跟随鼠标指针（指针右下方偏移 16/18 px，靠近边缘翻转/夹取）；显示前延迟 180 ms、淡入 120 ms、淡出 100 ms（`减少动效` 跳过淡入淡出）；`role=tooltip` + `aria-hidden=true` + `pointer-events:none`；离开名称区域、滚动表格、重建页面或卸载时隐藏；长路径/命令折行不裁切。

## 5. 未完成 / 未验证项

1. **0.4-004 可访问性全面验收**：自动化对比度与悬停卡隐藏已通过；Narrator/NVDA 实机朗读、200% DPI、中文 IME、高对比实机矩阵仍待人工验收。
2. **0.4-005 稳定性/性能边界**：空闲工作集仍高于 80 MB 门禁（0.3.0 记录 114–120 MB，本轮未做内存优化）；7 天实际时长 soak 未执行；本轮仅完成悬停/暗色/管理排序/模态框/设置滚动/长文本/缺字段自动化边界与性能探针回归。
3. **0.4-006 外部哈希信誉查询**：尚未设计实现（需先补 ADR，默认关闭、逐次确认、仅 SHA-256、超时/失败降级、不自动重试）。
4. **0.4-007 更多语言**：按用户 2026-12-24 决定暂不纳入 0.4.0，移至 0.5+；当前仍仅 zh/en，不阻塞 0.4.0 验收。
5. **黄金截图基线**：本轮生成 48 张到本地忽略目录 `local/golden-0.4` 并人工查看设置/列弹窗/文件占用/高级设置/法律弹窗与管理页排序表头，但未刷新 `docs/screenshots` 本地基线，也未运行相对该基线的 `--check` 逐像素比较（视觉基线有意变更，需在基准环境刷新后执行）。
6. **MCP 外部客户端联调**：协议与同用户管道测试通过，但未用外部 MCP 客户端实机联调。
7. **0.4.0 发布门禁**：版本号仍为 `0.3.0`（未到发布准备）；0.4.0 尚未发布，未签名/7 天 soak/EV 签名等发布相关未验证项继续沿用 0.3.0 记录。

## 6. 管理排序、模态框与设置页增量（0.4-009–011，ADR-0040）

- **排序**：`ManagementViewLogic` 的排序辅助统一处理空字符串/`null`、未知枚举（服务状态/启动类型、启动影响、连接状态）、连接远端 `*`/端口 0 与 PID 0，确保缺失/未知值在升序和降序都排在最后；服务/启动/连接排序均带稳定 tie-break；`ConnectionViewLogic.GroupByApp(..., preserveOrder: true)` 保留排序后的输入顺序；页面工具栏筛选项/搜索/隐藏系统与排序共用 `SortedRows`/`VisibleRows`，避免复制/全选/键盘导航与表格顺序不一致。
- **模态框**：`ModalOverlay` 处理遮罩关闭与阻止冒泡；`DialogHeader` 统一图标、标题、描述与关闭；`DialogFooter` 统一左右组；`.wt-dialog` 统一 12 px 圆角与 520/680/440 px 宽度层级，字段行在弹窗内统一卡片底色；`BuildColumnDialog` 重做为搜索 + 计数 + 分类 chips + 资源值卡片 + 列行 + 空态 + 左右 Footer，并修复列搜索未匹配分类标题的问题。
- **设置页**：`SettingsPane` 将 13 个分类一次渲染为连续滚动区，固定左侧目录、`ScrollController` 单滚动、scroll-spy 仅使用 `SetStyleOverride` 更新激活项（背景 `--wt-sel` / 主色文字 / 600 字重 / 左侧主色条），点击目录按模型分类切换或直接定位，`_savedY` 在重建后恢复滚动；所有原配置绑定保留，更新卡片移入“更新与版本”、泄漏提示移入“提醒与诊断”、暴露 `Startup.AlwaysOnTop`、“关于”并入滚动区且不再渲染独立 `AboutPane` 滚动区。
- **验证限制**：人工视觉检查基于 1240×800 黄金截图；<960 px 窄屏目录横排、200% DPI、中文 IME、Narrator/NVDA 仍属于 0.4-004 待人工验收项；滚动动画未单独计时，计入既有切页/交互预算。
