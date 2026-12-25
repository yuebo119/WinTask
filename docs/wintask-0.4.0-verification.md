# WinTask 0.4.0 实现验证记录（进行中）

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-25 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；AwAUI 0.3.11（ADR-0027）；TUnit 1.95.10；Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0；标准权限会话 |
| 范围 | 0.4.0 已完成批次：0.4-001 统一行悬停详情卡（进程/服务/启动/连接）；0.4-002 暗色主题灰阶统一（ADR-0039，最终由 ADR-0042 按参考截图校准为冷炭灰与清晰边界）；0.4-003 MCP 完善（版本统一、`list_services`/`list_startup` 只读白名单工具、`readOnlyHint`）；0.4-009 服务/启动/连接统一列排序；0.4-010 统一模态框与重做选择列弹窗；0.4-011 单页滚动设置与 13 分类重排（ADR-0040）；0.4-012 用户反馈修复（性能统计栏数值截断、进程表网络占比与表头精度、ETW IPv6 TCP/UDP 流量）；0.4-013 分组行去底色、逻辑处理器实时频率网格/渐变曲线、CPU 与内存统计实时刷新与秒级 uptime（ADR-0041）及暗色冷炭灰阶校准（ADR-0042）；0.4-014 性能页统一视觉重构（ADR-0043）；0.4-015 暗色自然光再平衡（ADR-0044）；0.4-016 性能页 V18 视觉落地、GPU 页与 Windows 任务管理器数据对齐并移除硬件详情 Sheet（ADR-0045）；0.4-004 可访问性自动化部分；0.4-005 边界测试与性能回归；0.4-008 本轮门禁复验 |
| 结论 | 已落地并通过本地自动化验证：Release 构建 0 警告/0 错误、**280/280 测试通过**（Domain 20、Engine 103、Windows 集成 47、UI Headless 91、Architecture 19）、`dotnet format --verify-no-changes` 通过、`--check-english` 通过、54 张黄金截图生成并人工查看 V18 性能页（浅/暗 CPU 总体与逻辑处理器、主图瓦片对齐、窄栏停靠统计、960×600/1024×768）、GPU 浅/暗/引擎菜单与既有页面、依赖漏洞审计无已知漏洞、NativeAOT 单文件发布成功（`WinTask.exe` **27,360,256 字节**，SHA-256 `25990a553ee8ed827b65629cfeed3d222ae7b4300adc649dfb96db658b1d1a35`，`--version` 与 `--cli performance --json` 冒烟通过）。**0.4.0 尚未完成、未发布**：可访问性人工验收、空闲工作集门禁、7 天 soak、外部哈希信誉查询与最终发布门禁仍待后续；**更多语言按用户 2026-12-24 决定暂不纳入 0.4.0，移至 0.5+**。 |

---

## 1. 本轮改动

| 任务 | 改动 | 文件 |
|---|---|---|
| 0.4-001 进程悬停卡 | `ProcessTablePainter` 的唯一名称列悬停详情卡：`应用名 (exe)` + `PID`/`N 个进程`、完整路径（缺失显示 `路径不可用`，等宽折行最多 2 行）、`用户 · 状态标记`（**不显示 CPU/内存**）、搜索命中原因与摘录；仅在名称列触发并跟随鼠标指针，显示前延迟 180 ms、淡入 120 ms、淡出 100 ms；在 `DrawingSurface` 内自绘，零 DOM 重建；通过 `Root.Clock` 调度渲染帧；新增 `LastHoverTooltipText` 诊断文本供测试断言 | `src/WinTask.UI/HoverCardTiming.cs`、`ProcessTablePainter.cs`、`ProcessTable.cs` |
| 0.4-001 管理页悬停卡 | 新增 `ManagementUi.HoverTip`（标题/副标题/字段/说明，字段折行）与 `RowTipController`（页面级绝对定位卡片；只在名称单元格绑定事件，跟随鼠标指针，180 ms 延迟 + 120 ms 淡入 + 100 ms 淡出，`Root.Clock` 调度，`RequestAfterLayout` 边界修正）；服务/启动/连接行及连接分组行预构建隐藏卡片，`SetStyleOverride` 切换 `display/opacity/left/top`；滚动、离开页面、卸载时隐藏；悬停不重建表格、不改 `State<T>` | `src/WinTask.UI/ManagementUi.cs`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`、`ShellStyles.cs` |
| 0.4-002 高级灰阶暗色主题 | `ShellStyles` 暗色 token 重写为五级中性高级灰（ADR-0039 初版），经 ADR-0041 提亮后最终按参考截图校准为 ADR-0042 的冷炭灰 `#17171B`/`#1A1A1E`/`#232327`/`#2C2C31`/`#333338`（见 §9）；同步 `ProcessTablePalette.Dark`、`ChartAreaView` 提示框、`WindowsMonitorOverlay`/`WindowsTrayIcon` 暗色覆盖层与暗色设置页描边/分隔线 | `src/WinTask.UI/ShellStyles.cs`、`ProcessTablePainter.cs`、`ChartAreaView.cs`、`src/WinTask.Windows/WindowsMonitorOverlay.cs`、`WindowsTrayIcon.cs` |
| 0.4-003 MCP 完善 | `initialize` 版本改取 `AppRuntime.DefaultVersion`（不再硬编码）；工具全部添加 `annotations.readOnlyHint=true`；新增 `list_services` 与 `list_startup` 只读工具及源生成 JSON 模型；`RuntimeMcpDataSource` 接入 `IServiceStore`/`IStartupStore` 并映射白名单字段（服务：名称/显示名/状态/启动类型/延迟启动/PID/受保护；启动：名称/发布者/启用/位置/需管理员/失效）；无账户、镜像路径、命令行、启动路径、连接地址等敏感字段 | `src/WinTask.Engine/McpServer.cs`、`src/WinTask.Domain/CliModels.cs`、`DomainJsonContext.cs`、`src/WinTask.Desktop/Program.cs` |
| 本地化 | 新增悬停卡相关英文字符串（`路径不可用`/`个进程`/`个连接`/`搜索命中：`） | `src/WinTask.UI/Localization/en.txt` |
| 0.4-009 统一列排序 | `ServiceSortKey` 追加 `Protected/Description`；新增 `StartupSortKey`、`ConnectionSortKey` 与 `ConnectionViewLogic.Sort`；比较辅助统一文本空值/未知枚举/`PID 0`/远端 `*` 与端口 0 永远排后（升/降序一致）；连接分组新增 `preserveOrder` 保留排序输入顺序；`ManagementUi` 表头渲染统一箭头、`aria-sort`、`title` 与 click/Enter/Space；服务 7 列、启动 6 列、连接 8 列全部接入；启动/连接可见行 helper 统一供表格、全选、复制与键盘导航使用；UiState 增加排序键/方向状态 | `src/WinTask.Engine/ManagementViewLogic.cs`、`src/WinTask.UI/AppModel.cs`、`AppModel.Management.cs`、`ManagementUi.cs`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`、`ShellPage.cs` |
| 0.4-010 统一模态框与选择列 | 新增 `ModalOverlay`/`DialogHeader`/`DialogFooter` 共享结构并统一圆角/宽度/字段卡片样式；法律文档、快捷键、运行新任务、确认/动作确认、更新提示、文件占用、高级设置、选择列全部改用；重做选择列弹窗（搜索框+已显示计数、分类 chips+数量、资源值卡片、带图标/固定标记/上下移/开关的列行、空态、底部全选/仅保留名称/自动宽度/恢复默认）；搜索匹配扩展至分类标题并跟随当前语言 | `src/WinTask.UI/Overlays.cs`、`Overlays.Management.cs`、`ShellStyles.cs` |
| 0.4-011 单页滚动设置 | 新增 `SettingsPane`：13 分类一次性渲染到单一 `.wt-settings-scroll`，左侧固定目录通过 scroll-spy + `SetStyleOverride` 跟随当前分区，点击目录定位、重建保留滚动偏移，窄屏转顶部横向目录；`Overlays` 设置分类重排并重写专业文案（更新卡片移入“更新与版本”、泄漏提示移入“提醒与诊断”、暴露“窗口始终置顶”、关于并入统一页面、关于不再有独立滚动区）；保留全部原配置绑定与 schema；新增/更新英文词条 | `src/WinTask.UI/SettingsPane.cs`、`Overlays.cs`、`ShellPage.cs`、`ShellStyles.cs`、`src/WinTask.UI/Localization/en.txt` |
| 0.4-012 用户反馈修复 | 性能统计行改 `grid-template-columns: minmax(0, 1fr) auto`，右侧数值移除 `max-width`/省略号，空间不足只省略左侧标签，修复线程/句柄/速度等显示为 `125...`/`3.53 G...`；新增 `NetworkUtilization` 统一物理适配器优先的容量与吞吐口径，网络表头与百分比列共用链路容量分母并排除虚拟/离线适配器，首拍/无容量 N/A；表头小占比保留小数（`<0.1%`/`0.2%`）；`EtwNetworkSource` 分类补齐 IPv6 TCP/UDP 发送/接收事件 `26/27/58/59`；防火墙阻断无字节按真实 0（源不可用才 `—`） | `src/WinTask.Engine/NetworkUsage.cs`、`TableSummary.cs`、`src/WinTask.UI/ShellStyles.cs`、`ProcessPage.cs`、`ProcessTable.cs`、`ProcessTablePainter.cs`、`ProcessCellFormatter.cs`、`src/WinTask.Domain/Formatting.cs`、`src/WinTask.Windows/EtwNetworkSource.cs` |
| 测试与截图 | 新增 Headless 测试 4+2+2+1 项：首批悬停卡/暗色 4 项、排序与设置滚动 2 项、统计栏最小宽度布局与网络容量百分比/表头精度 2 项、0.4-013 实时统计/秒级 uptime 1 项与 0.4-014 顶部对齐断言（逻辑处理器网格/渐变/统计同屏与冷炭灰/清晰边界断言扩展现有测试）；Engine 新增排序 3 项与网络容量口径 1 项；Domain 增加网络表头格式化断言；Windows 集成更新 ETW 事件分类（含 IPv6 与排除事件）并增加每核频率就绪轮询；黄金截图覆盖 52 张（含暗色逻辑处理器页、暗色设置页、浅/暗 CPU 与内存页面，刷新网络/磁盘/GPU/电池等性能页、设置/列弹窗/文件占用/高级设置/管理页排序表头、进程/统计栏与暗色进程页等） | `tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`、`tests/WinTask.Engine.Tests/EngineLogicTests.cs`、`ManagementLogicTests.cs`、`tests/WinTask.Domain.Tests/DomainMetricsTests.cs`、`tests/WinTask.Windows.IntegrationTests/WindowsAdapterIntegrationTests.cs`、`tests/WinTask.GoldenShots/Program.cs` |

## 2. 验证结果

| 检查 | 命令 / 证据 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build WinTask.slnx -c Release` | 成功，0 警告 / 0 错误 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build` | **274/274 通过**（Domain 20、Engine 103、Windows 集成 44、UI Headless 88、Architecture 19），0 跳过 |
| 代码格式 | `dotnet format WinTask.slnx --verify-no-changes` | 通过（无改动输出） |
| 英文界面扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` | `English UI scan passed: no untranslated Chinese in tested states` |
| 黄金截图 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- local/golden-0.4` | 52 张生成成功；人工查看性能页统一视觉（顶线对齐、无边框面板、隐藏分割线、渐变主图、统计铺满、无竖线网格、网络蓝/橙双渐变）、冷炭灰暗色设置页与逻辑处理器、暗色进程页及统计栏（`3.53 GHz`、秒级 uptime、网络 `0.4%` 完整显示） |
| 性能探针 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 30` | 排序 P95 **1.260 ms**（≤100）、平滑帧 P95 **2.195 ms**、跳转帧 P95 **12.897 ms**（≤16.7 门禁通过） |
| 快照延迟 | 本地 `NativeProcessSnapshotSource` 30 次连续读取探针（0.4-013 优化后） | 最小 3.34 ms / 中位 4.05 ms / **P95 4.87 ms** / 最大 4.92 ms；Windows 集成 `Nt_snapshot_latency_stays_within_ten_millisecond_budget` 在完整并发测试套件下通过 |
| 漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目无已知漏洞 |
| NativeAOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o local/aot-0.4` | 成功；`WinTask.exe` **27,240,448 字节**，SHA-256 `f538287e0934a4f77b0557d9c6aa0eb4c1147821cfefe0b3d31122a9f9a4bdf4`；`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 返回 `schemaVersion=1` 真实数据（发布时预期随 0.4.0 版本准备统一更新版本号） |
| 管理排序（自动化） | Engine `Service_view_sorts_by_every_column_with_missing_values_last`、`Startup_view_sorts_by_every_column_and_keeps_unknown_impact_last`、`Connection_view_sorts_by_every_column_and_preserves_group_order`；Headless `Management_pages_share_clickable_column_sorting_with_aria_state` | 覆盖全部排序键、缺失/Unknown 最后、升降序切换、分组保序；Headless 点击服务 PID/状态、启动发布者/启动影响、连接协议表头，断言模型排序状态、`aria-sort`、箭头类与行顺序 |
| 设置滚动与定位（自动化） | Headless `Settings_page_scroll_spy_and_nav_clicks_track_continuous_sections`、`About_page_exposes_actions_and_embedded_legal_documents` | 断言 13 分区共享一个 `.wt-settings-scroll`、无旧 `.wt-about-scroll`、初始激活“外观与主题”、滚到底激活“关于”、点击目录切换到“规则与自动化”并定位分区、同分类点击从底部滚回分区；旧设置/关于/清理/规则测试保持通过 |
| 暗色对比度（自动化） | Headless `Dark_theme_uses_cool_charcoal_layers_with_clear_borders` | 五级冷炭灰 R=G、B 比 R 高 4–5 级且亮度严格递增；卡片/画布红通道差 9、边框/卡片差 16、分隔线/卡片差 9；边框对卡片对比度 ≥1.2；`--wt-fg` 对卡片 ≥7:1；`--wt-fg2`/`--wt-muted-fg`/`--wt-primary` ≥4.5:1；暗色设置页侧栏/底栏使用画布层并保留行分隔；自绘暗色表体像素与 CSS `--wt-card` 一致 |
| 悬停卡行为（自动化） | Headless `Process_table_hover_card_shows_path_and_key_fields_and_clears_on_leave`、`Management_pages_show_row_hover_cards_with_key_fields_and_wrap_long_paths`、`Management_hover_card_delays_then_fades_in_and_out` | 进程卡含路径/PID/状态且不含 CPU/内存，延迟期间不绘制，仅名称列触发、移到其他列淡出清空；服务/启动/连接/连接分组卡仅在名称单元格触发，长路径折行使卡片增高；手动时钟验证 180 ms 延迟 → 淡入透明度 0→中间值→1 → 离开后淡出中间值→隐藏 |
| 选择列弹窗（自动化） | Headless `ColumnDialog_advanced_dialog_and_window_picker_work` | 断言 `.wt-columns-dialog`、Header/Footer 结构、7 个分类 chip、已显示/仅保留名称/自动宽度/恢复默认文案；搜索“基本信息”只保留基本信息列；既有开关/清除/全选/恢复默认/资源值/高级设置/窗口拾取断言通过 |
| 统计栏与网络（自动化） | Domain `Formatter_keeps_not_available_distinct_from_zero`；Engine `Network_utilization_uses_active_physical_capacity_and_keeps_unmeasured_as_na`；Headless `Performance_stats_values_are_not_truncated_at_minimum_panel_width`、`ProcessTable_network_percent_uses_link_capacity_and_precise_header`；Windows 集成 `Etw_network_event_ids_classify_send_and_receive_directions` | 表头小占比 `0.2%`/`<0.1%`；5 Mbps ÷ 1000 Mbps 容量 = `0.5%` 而非按当前总吞吐算成 100%；容量为 0 显示 `—`；首拍/未测得网络利用率为 N/A；虚拟适配器不稀释物理容量；统计栏最小 230 px 下值元素宽度自然且不越界；ETW 分类包含 IPv4/IPv6 TCP/UDP 发送/接收并排除连接/失败/TCPCOPY 事件 |
| MCP（自动化） | Engine `Mcp_protocol_is_read_only_whitelisted_and_rejects_explicitly` | `initialize` 版本来自 `AppRuntime.DefaultVersion`；`tools/list` 含 6 个只读工具与 `readOnlyHint: true`；`list_services`/`list_startup` 返回白名单字段且不含账户/镜像路径/命令行/目标路径；未知工具、非法范围、超时、超大请求仍显式拒绝 |

## 3. 暗色主题色阶与对比度

| 层级/角色 | Token | 值 | 用途 |
|---|---|---|---|
| 窗口框架 | `--wt-chrome` | `#1e1e20` | 标题栏/菜单栏/标签栏/状态栏 |
| 画布 | `--wt-bg` | `#212123` | 页面内容区、性能侧栏、暗色设置页主体/侧栏/底栏 |
| 卡片 | `--wt-card` | `#2b2b2d` | 主卡片/自绘进程表表面/设置字段行（叠加顶部 3.5% 漫射高光） |
| 内嵌表面 | `--wt-surface` | `#343437` | 卡片内嵌块、输入/分组表面 |
| 浮层/悬停卡 | `--wt-elevated` | `#3d3d40` | 菜单、对话框、Sheet、悬停卡、提示框 |
| 主文字/次级/弱化 | `--wt-fg` / `--wt-fg2` / `--wt-muted-fg` | `#ededf0` / `#d4d4d9` / `#a9a9b1` | 卡片背景上对比度分别 ≥7:1 / ≥4.5:1 / ≥4.5:1 |
| 主色 | `--wt-primary` | `#7aa9ff` | 焦点、选中、主按钮、链接；卡片上 ≥4.5:1 |
| 悬停/选中/边框/分隔 | `--wt-hover` / `--wt-sel` / `--wt-border-subtle` / `--wt-line` | `#39393c` / `#36465a` / `#3d3d40` / `#343437` | 行悬停、行选中、卡片外框、卡片行分隔（ADR-0044 自然光再平衡） |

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
5. **黄金截图基线**：本轮生成 52 张到本地忽略目录 `local/golden-0.4` 并人工查看性能页（浅/暗 CPU、内存、网络、磁盘、GPU、逻辑处理器）、冷炭灰暗色设置页/进程页与列弹窗/文件占用/高级设置/法律弹窗管理页排序表头，但未刷新 `docs/screenshots` 本地基线，也未运行相对该基线的 `--check` 逐像素比较（视觉基线有意变更，需在基准环境刷新后执行）。
6. **MCP 外部客户端联调**：协议与同用户管道测试通过，但未用外部 MCP 客户端实机联调。
7. **0.4.0 发布门禁**：版本号仍为 `0.3.0`（未到发布准备）；0.4.0 尚未发布，未签名/7 天 soak/EV 签名等发布相关未验证项继续沿用 0.3.0 记录。

## 6. 管理排序、模态框与设置页增量（0.4-009–011，ADR-0040）

- **排序**：`ManagementViewLogic` 的排序辅助统一处理空字符串/`null`、未知枚举（服务状态/启动类型、启动影响、连接状态）、连接远端 `*`/端口 0 与 PID 0，确保缺失/未知值在升序和降序都排在最后；服务/启动/连接排序均带稳定 tie-break；`ConnectionViewLogic.GroupByApp(..., preserveOrder: true)` 保留排序后的输入顺序；页面工具栏筛选项/搜索/隐藏系统与排序共用 `SortedRows`/`VisibleRows`，避免复制/全选/键盘导航与表格顺序不一致。
- **模态框**：`ModalOverlay` 处理遮罩关闭与阻止冒泡；`DialogHeader` 统一图标、标题、描述与关闭；`DialogFooter` 统一左右组；`.wt-dialog` 统一 12 px 圆角与 520/680/440 px 宽度层级，字段行在弹窗内统一卡片底色；`BuildColumnDialog` 重做为搜索 + 计数 + 分类 chips + 资源值卡片 + 列行 + 空态 + 左右 Footer，并修复列搜索未匹配分类标题的问题。
- **设置页**：`SettingsPane` 将 13 个分类一次渲染为连续滚动区，固定左侧目录、`ScrollController` 单滚动、scroll-spy 仅使用 `SetStyleOverride` 更新激活项（背景 `--wt-sel` / 主色文字 / 600 字重 / 左侧主色条），点击目录按模型分类切换或直接定位，`_savedY` 在重建后恢复滚动；所有原配置绑定保留，更新卡片移入“更新与版本”、泄漏提示移入“提醒与诊断”、暴露 `Startup.AlwaysOnTop`、“关于”并入滚动区且不再渲染独立 `AboutPane` 滚动区。
- **验证限制**：人工视觉检查基于 1240×800 黄金截图；<960 px 窄屏目录横排、200% DPI、中文 IME、Narrator/NVDA 仍属于 0.4-004 待人工验收项；滚动动画未单独计时，计入既有切页/交互预算。

## 7. 用户反馈修复：统计栏截断、网络占比与 IPv6 流量（0.4-012）

- **统计信息截断**：根因是 `.wt-stat-row` 使用 flex + `.wt-sr-val` 的 `max-width: 72%` 与 `text-overflow: ellipsis` 组合，窄统计栏/动态数值下右侧值被压缩为 `125...`、`2150...`、`3.53 G...`；改为 `display: grid; grid-template-columns: minmax(0, 1fr) auto`，数值列移除 `max-width`/省略号并保持 `white-space: nowrap; justify-self: end`，标签列作为可压缩列按需省略；Headless 在最小统计栏宽度 230 px 断言值元素保持自然宽度且位于行内，黄金截图确认 `3.53 GHz`/`3.20 GHz` 等完整显示。
- **网络占比**：根因有两处：① `TableSummary` 用所有适配器吞吐合计 ÷ 所有适配器链路速度合计（包含虚拟适配器，且首拍吞吐不可用仍算 0%）；② 进程表“百分比”模式用进程吞吐 ÷ 当前总吞吐，导致有流量时最大进程接近 100%，与表头链路利用率口径不一致。新增 `NetworkUtilization.FromAdapters`：只选在线且链路速度 >0 的适配器，存在在线物理适配器时排除虚拟适配器（否则回退虚拟适配器），首拍或任一选中适配器未测得时利用率 N/A；`TableSummary.NetworkCapacityMbps` 传入 `ProcessTable.TotalNetworkCapacityMbps`，进程百分比与表头共用容量分母；表头网络百分比新增 `FormatNetworkPercentHeader`（`<0.1%` / 一位小数 / ≥10% 取整）。
- **防火墙/无流量场景**：`EtwNetworkSource` 原本仅识别 IPv4 事件 `10/11/42/43`，遗漏 IPv6 TCP `26/27` 与 IPv6 UDP `58/59`，导致 IPv6/双栈或部分被防火墙重定向后的流量无数据；已补齐并由 Windows 集成测试校验分类，同时明确排除 connect/fail/TCPCOPY 等非用户载荷事件。防火墙完全阻止出站时，WFP 在数据到达 TCP/IP 发送/接收路径前丢弃，系统没有可统计字节；当 ETW 源健康且无事件时按现有 `ProcessMetricsTracker` 语义显示真实 `0.0 Kbps`，ETW 不可用/无权限时显示 `—`，不把被阻断尝试伪造为流量或误报缺失。
- **未验证项**：当前会话为标准权限（IsElevated=false），`Etw_network_source_collects_traffic_when_elevated` 与真实防火墙出站规则下的实机抓包/对比未执行；IPv6 事件分类与解析布局已由 manifest 和单元分类测试确认，但管理员会话的 IPv6 实际流量端到端复测需在提权环境补做。网络表头小占比格式在黄金截图中显示为 `0.4%`（此前为 `0%`）。

## 8. 暗色层次提亮、分组行去底色、逻辑处理器实时频率与统计实时刷新（0.4-013，ADR-0041）

- **分组行去底色**：删除 `ProcessTablePalette.GroupBg` 与自绘 `viewRow.IsGroup ? palette.GroupBg` 分支；`.wt-mt-row.group` 移除背景声明，仅保留文字层级与可点击样式，悬停/选中回到统一规则。黄金截图确认折叠应用行不再整行变色，管理表分组行透明。
- **暗色主题提亮并统一同步（色阶最终以 §9 / ADR-0042 为准）**：`ShellStyles` 深色 token 在 0.4-013 中先由 ADR-0041 提亮，随后按用户参考截图由 ADR-0042 校准为冷炭灰 `--wt-chrome #17171b` / `--wt-bg #1a1a1e` / `--wt-card #232327` / `--wt-surface #2c2c31` / `--wt-elevated #333338`，边框 `#333338` / `#2c2c31`；同步 `ProcessTablePalette.Dark`、`ChartAreaView` 提示框、`WindowsMonitorOverlay` 与 `WindowsTrayIcon`（悬停卡/右键菜单/强调色）；Headless 断言冷炭灰 R=G、B 适度偏冷、亮度递增、卡片/边框/分隔对比与主/次/弱化/主色对比度满足 ≥7:1 / ≥4.5:1 且自绘表体像素与 CSS 一致。
- **逻辑处理器网格与实时频率**：`CpuCoreSample` 增加可选 `CurrentFrequencyMhz`；每核卡片显示编号、实时频率（GHz）、利用率与 `Charts.CoreChart` 网格渐变曲线（3×3 网格、竖向 `userSpaceOnUse` 线性渐变描边与半透明填充、深浅两套配色、缺失断线），布局为 `repeat(auto-fit, minmax(116px, 1fr))`（1240 px 下 4 列 × 2 行）；右侧统计卡在逻辑处理器模式下保留同屏显示。新增 `CpuFrequencySampler` 以 PDH `Processor Frequency × % Processor Performance ÷ 100` 按实例 `group,cpu` 计算每逻辑处理器频率，后台 `Timer` 初始化基线后约 700 ms 刷新并通过不可变数组发布，快照路径仅 `GetLatest()` 读取；Unsupported/未就绪时回退 `CallNtPowerInformation` 平均频率，不伪造逐核值。
- **统计实时刷新**：`PerformancePage` 每次快照重建统计卡（CPU 利用率、速度、进程/线程/句柄、正常运行时间；内存使用中/可用/已提交/缓存/分页池/非分页池），`FormatUptime` 增加秒（中英同步）；`GetPerformanceInfo` 缓存 TTL 由 5 s 降为 500 ms，使 1 s 前台采样逐拍刷新，同时保持快照 P95 预算；压缩内存保持真实缺测 `—`。`NativeProcessSnapshotSource` 实现 `IDisposable` 释放频率采样器；`WindowsPlatformServices.Dispose` 联动释放。
- **实机探针（真实机器，32 逻辑处理器）**：首次读取回退速度 2501 MHz，约 1.2 s 后速度 3760 MHz，32 核逐核频率 3.38–4.14 GHz 全部有值；两次读取相隔 1.2 s，内存已提交 23,608,864,768 → 23,600,721,920 字节、已缓存 15,987,175,424 → 15,987,752,960 字节、分页池 932,884,480 → 932,732,928 字节、uptime 20200 → 20202 秒，均随采样更新。
- **自动化验证**：Headless 88/88 通过（`PerformancePage_switches_cpu_modes_and_renders_memory_composition` 断言 4 张 `.wt-core`、`4.10 GHz` 频率文案、4 个 `.wt-core-chart-svg`、1 个展开网格、1 张统计卡含速度；新增 `PerformancePage_stats_refresh_live_for_each_snapshot_and_include_seconds` 用 3 个快照验证 CPU 10→55%、3.20→4.25 GHz、线程 111→555、句柄 1111→5555、uptime 0 秒→1 秒，切换内存验证 2.0/3.0 GB、200/300 MB、256/384 MB、4.0 GB 更新）；Windows 集成 44/44 通过（`Nt_snapshot_reads_processes_cpu_and_memory` 轮询断言逐核频率 >0，`Nt_snapshot_latency_stays_within_ten_millisecond_budget` 通过）；Domain 20、Engine 103、Architecture 19 全部通过；黄金截图 52 张（含 `settings-appearance-dark-1240x800.png`、`performance-cpu-logical-dark-1240x800.png`、`performance-cpu-dark-1240x800.png`、`performance-memory-dark-1240x800.png` 与暗色进程页等并人工查看）。
- **延迟修复记录**：初版将 PDH 每核频率同步采样放入 `ReadFrequency` 并把 `GetPerformanceInfo` 每拍直调，导致完整并发测试套件下快照 P95 升至 19.3–21.7 ms；改为后台定时 PDH 发布 + `GetPerformanceInfo` 500 ms TTL 后，本地连续探针 P95 4.87 ms，完整 `--solution` 测试 274/274 稳定通过。
- **未验证项**：CPU 温度、GPU 实测瓦数等仍不做；压缩内存无可靠标准源仍是 `—`；`CpuFrequencySampler` 的 PDH 频率在 Intel/混合架构/处理器组上的跨平台数值仅经本机 AMD 32 逻辑处理器与集成测试验证，Windows 11 主力机与多处理器组机器实测待补；暗色视觉人工检查基于 1240×800 黄金截图，200% DPI/Narrator 仍属 0.4-004 待人工验收项。

## 9. 暗色冷炭灰阶按参考截图校准（ADR-0042）

- **参考截图采样**：用户提供设置页参考图（1472×1177）实测：侧栏/画布 `#1A1A1E`、卡片 `#232327`、卡片外边框/侧栏分隔 `#333338`、卡片内行分隔 `#2C2C31`、主文字 `#EDEDF1`、说明文字约 `#9F9FA2`。该配色比 ADR-0041 的 `#272727/#2e2e2e` 更深、略偏冷（B 通道 +4–5），但卡片/边框/分隔与背景的边界更清晰。
- **最终暗色 token（ADR-0042 时点，后续由 ADR-0044 提亮为自然光石墨灰，见 §11）**：`--wt-chrome #17171b` / `--wt-bg #1a1a1e` / `--wt-card #232327` / `--wt-surface #2c2c31` / `--wt-elevated #333338`；文字 `#ededf1 / #d4d4da / #a0a0a8 / #7c7c85`；边框 `--wt-border #3d3d43` / `--wt-border-subtle #333338` / `--wt-border-strong #4a4a51`；`--wt-line #2c2c31`；悬停 `#2e2e33`、选中 `#2f3d50`、资源悬停 `#232327`、资源选中 `#2c3b4c`、表头 `#1f1f23`、输入 `#202024`、控件 `#343439`、分段/次要 `#2a2a2f`；主色保持 `#7aa9ff`。暗色设置页 `.wt-settings`/`.wt-settings-nav`/`.wt-settings-footer` 统一使用 `--wt-bg`，字段行/列表卡/规则/历史/关于卡片增加 1 px `--wt-border-subtle` 描边，列表行间使用 1 px `--wt-line` 分隔，复刻参考截图的“深色画布 + 清晰描边卡片 + 细分隔线”。
- **同步硬编码绘制层**：`ProcessTablePalette.Dark` 更新为同一组冷炭灰（CardBg/Fg/Fg2/Muted/MutedFg/Muted2/Border/BorderSubtle/Hover/Selected/Tooltip 及热图 alpha 24/42/54/70；Indigo/Teal/Rose 暗色选中底压暗）；`ChartAreaView` 暗色提示框背景 `#333338`、边框 `#4a4a51`、主文字 `#ededf1`、弱化 `#a0a0a8`；`WindowsMonitorOverlay` 与 `WindowsTrayIcon` 悬停卡/右键菜单同步 `(51,51,56)` 底、`(74,74,81)` 边框/分隔/轨道、`(237,237,241)` 标题、`(212,212,218)` 正文、`(160,160,168)` 弱化；右键悬停底 `(47,61,80)`。
- **自动化验证**：Headless `Dark_theme_uses_cool_charcoal_layers_with_clear_borders` 通过：五层 R=G、B 比 R 高 4–5、亮度递增；卡片-画布红通道差 9、边框-卡片差 16 且边框/卡片对比度 ≥1.2、分隔线-卡片差 9；`--wt-fg` 对卡片 ≥7:1，`--wt-fg2`/`--wt-muted-fg`/`--wt-primary` ≥4.5:1；自绘暗色表体像素与 CSS `--wt-card` 一致；设置页暗色侧栏/行分隔规则存在。低层测试/构建全套复验：Release 0 警告/0 错误、274/274 测试通过、格式与 `--check-english` 通过、漏洞审计 16 个项目无已知漏洞；性能探针排序 P95 1.260 ms / 平滑 2.195 ms / 跳转 12.897 ms；AOT 单文件 27,240,448 字节，SHA-256 `f538287e0934a4f77b0557d9c6aa0eb4c1147821cfefe0b3d31122a9f9a4bdf4`，`--version`/`--cli performance --json` 冒烟通过。
- **视觉检查**：新增 `settings-appearance-dark-1240x800.png`，并重生成 `processes-dark-1240x800.png`、`performance-cpu-logical-dark-1240x800.png`、`services-dark-hover-1240x800.png` 等 52 张黄金截图；人工查看设置页与参考图配色层次一致，进程页/逻辑处理器页分组行无整行底色且卡片边界清晰。
- **未验证项**：暗色视觉基于 1240×800 黄金截图；托盘/任务栏原生覆盖层只做代码色值同步，未做像素级人工复核；浅色主题与高对比主题未改变，沿用既有测试与截图。

## 10. 性能页统一视觉重构（0.4-014，ADR-0043）

- **问题复盘**：资源栏表头仅约 23 px 高、主区标题行约 50 px，资源卡起点比主图卡高约 35–40 px，形成左高右低错位；资源卡整块 `--res-soft` 彩色底使左栏视觉重量过重；主图/统计卡描边 + 两条常驻分割线 + 图表 3 竖线/5 横线 + 核心卡描边 + `wt-extra-block` 顶线叠加；右侧统计行集中在顶部，下方空白；CPU 总体模式还内嵌 32 个重复核心小图。
- **模块规划**：左栏改为轻量资源导航（中性 `--wt-muted` 迷你图块 + 彩色趋势线，未选透明、悬停 `--wt-res-hover`、选中 `--wt-res-sel` + 主色条）；左侧“资源”表头与主区标题行统一 `--wt-perf-head-h: 50px` 并垂直居中，资源卡与主图卡共用顶部基线（Headless 断言误差 <2 px）；主区保持“资源标题/按钮 → 主图面板 + 统计面板”，M 档及以下仍自动下移统计面板；CPU 总体模式移除紧凑核心网格，核心网格只保留在“逻辑处理器”模式。
- **无边框面板与去线**：性能页 `.wt-card` 去掉描边、圆角 12 px，浅色使用 `--wt-elevated` 白色表面、暗色使用 `--wt-card #232327`；资源栏/统计栏两条分割线默认透明，仅悬停/拖动/聚焦显示主色 2 px；`wt-extra-block`/`wt-cores-block` 去顶线；核心卡去 1 px 边框改用 `--wt-surface` 圆角 8 px；主图仅保留 25/50/75% 3 条水平参考线并移除竖线（核心小图同样仅 3 条水平线且透明度降低）。
- **渐变图表与修色**：`Charts.Area` 增加 `dark` 参数，为单/双系列生成独立竖向 `linearGradient` 描边与渐变面积填充（暗色顶部 70% 提亮、浅色顶部 18% 压暗；渐变节点 0/0.28/0.72/1，低利用率也能看到层次）；`ChartAreaView`、历史主图、进程详情 60 秒火花线按主题传入；网络主图修复为接收蓝 `#3b82f6` / 发送橙 `#f59e0b`（此前两线同为橙色）；暗色内存组合条“可用”段改用 `--wt-mem-available #4a4a52`，不再出现亮白长条。
- **统计与排版**：统计标题改 12 px/650 弱化色小节（0.04em 字距），数值改 `--wt-fg` 600，统计行 `justify-content: space-between` 均匀铺满面板（脚注固定底部；小窗口仍 `flex:none` 完整展开可滚动）；主指标 30 px/650、卡片内边距统一 18×20 / 18×18；图表卡在 CPU 总体模式只含主图自然撑满高度。
- **自动化与截图**：274/274 测试通过（含 `Performance_sidebar_cards_are_compact_and_keep_fixed_text_width_when_resized` 新增顶部对齐断言）；Release 构建 0 警告、格式、英文扫描、漏洞审计 16 项目通过；性能探针排序 P95 1.260 ms / 平滑 2.195 ms / 跳转 12.897 ms；新增 `performance-cpu-dark-1240x800.png`、`performance-memory-dark-1240x800.png` 并刷新浅色/暗色性能页共 52 张黄金截图，人工查看确认主图/子图渐变、仅水平参考线、无边框面板、资源栏与主面板对齐、统计均匀分布、网络双色渐变及 960×600 无重叠；AOT 单文件 27,240,448 字节，SHA-256 `f538287e0934a4f77b0557d9c6aa0eb4c1147821cfefe0b3d31122a9f9a4bdf4`。
- **未验证项**：视觉检查基于 1240×800 与 960×600 黄金截图；历史页/进程详情在暗色主题下的渐变火花线仅由代码路径与自动化渲染覆盖，未逐张人工查看；200% DPI、Narrator 等仍属 0.4-004 待人工验收项。

## 11. 暗色自然光再平衡（0.4-015，ADR-0044）

- **目标**：在 ADR-0042 参考色与 ADR-0043 性能页布局基础上，把暗色背景“再灰一点、再亮一点”，让页面像自然光下的哑光石墨材质：亮度统一、不过黑、不过蓝、不刺眼，同时保持层级清晰。
- **最终五级**：`--wt-chrome #1e1e20` / `--wt-bg #212123` / `--wt-card #2b2b2d` / `--wt-surface #343437` / `--wt-elevated #3d3d40`；相对冷炭灰整体提亮 7–10 级（画布 26→33、卡片 35→43），蓝通道偏色由 +4~5 收敛到 +1~3；卡片/画布差 10、边框 `#3d3d40` 比卡片亮 18、分隔线 `#343437` 比卡片亮 9。文字 `#ededf0 / #d4d4d9 / #a9a9b1 / #85858e`（主文字护栏 ≥7:1、次级/弱化/主色 ≥4.5:1）。
- **自然光质感**：暗色卡片与浮层（`.wt-card`、性能卡片、对话框、命令面板、菜单、Toast、设置、Sheet）叠加极轻顶部漫射高光（`rgba(255,255,255,0.035) → 0.012@34% → 0@68%`）；阴影改为更柔和的漫射（control 0.2、lift 0.32/0.15、pop 0.42/0.22、sheet 0.4/0.3、scrim 0.48/0.34、tip 0.3/0.2），避免近黑重影。
- **同步层**：`ProcessTablePalette.Dark`（CardBg 43,43,45 / Fg 237,237,240 / Muted 52,52,55 / Border 85,85,90 / Hover 57,57,60 / Selected 54,70,90 / Tooltip 61,61,64、热图 alpha 22/38/50/66、三套强调色选中底）、`ChartAreaView` 提示框、`WindowsMonitorOverlay`、`WindowsTrayIcon`（菜单 hover 54,70,90）全部更新；`--wt-mem-available #55555b`；图表暗色参考线 `#8c8c94`（主图 0.14 / 核心 0.13），主图暗色渐变顶/中混合比 0.64/0.34。
- **自动化验证**：Headless `Dark_theme_uses_cool_charcoal_layers_with_clear_borders` 更新并通过（五层 R=G、B−R 1–4、画布 R≥32、卡片-画布 10、边框-卡片 18、分隔-卡片 9、对比度门槛保持、顶部漫射高光规则存在、自绘表体像素与 CSS `--wt-card` 一致）；全套 274/274 测试通过、Release 0 警告/0 错误、格式与英文扫描通过、漏洞审计 16 项目无已知漏洞；性能探针排序 P95 1.260 ms / 平滑 2.195 ms / 跳转 12.897 ms；AOT 单文件 27,240,448 字节，SHA-256 `f538287e0934a4f77b0557d9c6aa0eb4c1147821cfefe0b3d31122a9f9a4bdf4`，`--version`/`--cli performance --json` 冒烟通过。
- **视觉检查**：重新生成 52 张黄金截图，人工查看 `performance-cpu-dark-1240x800.png`、`performance-memory-dark-1240x800.png`、`settings-appearance-dark-1240x800.png`、`processes-dark-1240x800.png`：背景由近黑转为哑光石墨灰，卡片/画布层次均匀柔和，文字清晰不过曝，面板顶部有轻微漫射光。
- **未验证项**：暗色视觉基于 1240×800 黄金截图；托盘/任务栏监控覆盖层仅做代码色值同步，未做像素级人工复核；高对比暗色下的顶光叠加未单独用真实高对比显示器验收。

## 12. 性能页 V18 视觉落地、GPU 页与 Windows 任务管理器数据对齐、移除硬件详情 Sheet（0.4-016，ADR-0045）

- **性能页 V18**：圆角统一 8/6/4 px；左侧资源栏移除“资源 N 项”表头、透明融入画布、默认 316 px，迷你图 88×50 贴边无内边距无参考线并改竖向渐变填充；资源卡 66 px/圆角 6/间距 2；选中行 `--wt-res-sel` + 2 px 主色条；右侧主面板 `--wt-card`（暗色 `#2b2b2d` + 顶部 sheen）圆角 8 px，内部图表透明直接铺在面板；页头 `CPU` + `概览/详情` 左置、型号单行右对齐且与 NUMA 按钮右边缘对齐（误差 <2 px，Headless 断言），移除“硬件详情”按钮；逻辑处理器模式大数字显示总体实时利用率、隐藏标签、悬停显示 `N 秒内的利用率 %` 提示，核心网格 4 列×82 px、无横向参考线；总体主图保留 3 条水平参考线；统计标题移至数据卡外主面板背景，标题底边与 NUMA 按钮底边对齐、数据卡（`--wt-surface` 圆角 6、内边距 14×16×12）顶部/底部与逻辑核心网格首/末行对齐；CPU 统计拆为 6 行动态指标（13/13.5 px、500 字重、不截断）+ `硬件信息` 标题 + 8 行硬件字段（12.5/13 px）；默认统计宽 336 px；分隔线默认完全透明，仅拖拽时显示 1 px 主色线；≤1079 px 窄栏统计停靠下方为宽数据卡（6 列动态网格 + 320 px 硬件列），≤860 px 资源栏转横向滚动条。
- **GPU 页**：全宽主面板依次为引擎选择器（`3D ▾` + 下拉列出全部引擎及实时利用率，选中持久化到 UiState，点击外部/Esc 关闭）+ 选中引擎利用率与 60/120/300 秒曲线（3 条水平参考线）、`专用 GPU 内存利用率`（`7 / 512 MB` 与曲线）、`共享 GPU 内存利用率`（`0.0 / 15.6 GB` 与曲线）、底部极简统计两栏（利用率/专用 GPU 内存/GPU 内存/共享 GPU 内存/GPU 温度 + 驱动程序版本/驱动程序日期/DirectX 版本/物理位置/为硬件保留的内存）。`PerformanceHistory` 增加每 GPU 专用/共享显存已用与每引擎历史环，缺失保持空档。
- **GPU 数据管道**：`GpuPerfProbe` 通过 `D3DKMTQueryAdapterInfo(KMTQAITYPE_ADAPTERPERFDATA=62, NODEPERFDATA=61)` 读取温度（0.1 °C，0 或 >200 °C 视为不可用）、显存时钟与节点 0 核心时钟，适配器句柄按 LUID 缓存并在 `Dispose` 关闭；PDH 引擎实例解析 `eng_N` 序号、`engtype` 读取到结尾并规范化显示名（`Compute 0`、`High Priority 3D`、`Video JPEG 0`、`Video Codec 0`、`Video Decode 1`、`Security 1`、`OFA 0`、`JPEG Decode 0`、`VR` 等）后按序号排序；`DxgiAdapters` 增加 `SubSysId/Revision` 与 `EnumerateForHardware()`；`HardwareInfoSource` 通过 `Enum\PCI` 的 VEN/DEV/SUBSYS/REV 精确匹配适配器并经实例 `Driver` 映射到生效驱动子键，读取驱动版本/日期、`LocationInformation`（解析 `PciBus/PciDevice/PciFunction`）与 `qwMemorySize`，`HardwareReservedBytes = qwMemorySize − DXGI DedicatedVideoMemory`；`GpuFeatureLevelProbe` 以 D3D12/D3D11 探测输出 `12 (FL 12.1)`；`MetricFormatter.FormatMemoryPair` 提供紧凑 `used/total` 文本。
- **真机探针（Windows 10 19045，标准权限，本机 AMD Radeon 610M + NVIDIA RTX 5060）**：AMD 610M：驱动 `32.0.21045.35002`、日期 `2026-12-10`、`12 (FL 12.1)`、PCI 总线 5/设备 0/功能 0、专用总量 512 MB（DXGI 485.76 MB + 硬件保留 26.2 MB）、共享 15.6 GB、温度 83–85 °C、核心 600 MHz、显存 2600 MHz、引擎 11 项顺序 `3D/Copy/Compute 0/Compute 1/Timer 0/Security 1/High Priority Compute/High Priority 3D/Video JPEG 0/Video Decode 1/Video Codec 0`；RTX 5060：驱动 `32.0.16.2147`、日期 `2026-11-28`、`12 (FL 12.1)`、PCI 1/0/0、硬件保留 252 MB、温度 68–70 °C、核心 1792 MHz、显存 11001 MHz、引擎规范化 `3D/Video Decode/Copy/Security/Video Encode/OFA 0/JPEG Decode 0/VR`。与任务管理器截图字段一致（温度随负载浮动）。
- **移除硬件详情**：删除性能页“硬件详情”按钮、`OpenHardwareSheetAsync/CloseHardwareSheet`、`UiState.HardwareSheetOpen`、`BuildHardwareSheet`、`DetailSheetHost` 硬件分支、命令面板“打开硬件详情”项与 Esc 分支；`概览/详情` 分段与页内详情保留。
- **自动化验证**：Release 构建 0 警告/0 错误；**279/279 测试通过**（Domain 20、Engine 103、Windows 集成 47、UI Headless 90、Architecture 19）。新增 `PerformancePage_gpu_overview_shows_task_manager_data_and_engine_menu`（验证 GPU 型号、`GPU 1 · 85 °C`、三图、`7/512 MB`、`0.0/16.1 GB`、`0.0/15.6 GB`、驱动/日期/FL/PCI/26.2 MB、引擎菜单 4 项与选择 `Compute 0` 后主值 `12.5%`）、`PerformancePage_cpu_overview_uses_v18_layout_alignment_and_statistics_hierarchy`（统计标题外置、数据卡与首行核心卡对齐、标题底边与 NUMA 按钮底边对齐、型号右缘与 NUMA 按钮右缘对齐、悬停提示文案与 CSS 规则）、`FormatMemoryPair`、`NormalizeEngineType`、`ParsePciLocation`、内嵌下划线 engtype 解析与真实 GPU 温度/时钟/引擎大小写集成断言；`dotnet format --verify-no-changes` 通过、`--check-english` 通过（新增 GPU 副标题与 `PCI 总线/设备/功能` 等模板）、漏洞审计 16 项目无已知漏洞；性能探针 30 次迭代排序 P95 1.196 ms、平滑 2.087 ms、跳转 12.999 ms；AOT 单文件 `WinTask.exe` **27,354,624 字节**，SHA-256 `59e022a3b120197bc1007de4dce0ca59fcb9d33bc39a519b176e5cbd21871f92`，`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 冒烟通过（返回双 GPU、磁盘、网络数据）。
- **黄金截图**：共 53 张（移除 `hardware-sheet-1240x800.png`，新增 `performance-gpu-engines-1240x800.png`、`performance-gpu-dark-1240x800.png`）；人工查看 V18 暗色逻辑处理器、暗色总体、暗色内存、GPU 浅/暗/引擎菜单、960×600 窄栏与浅色逻辑处理器：圆角收敛、统计标题外置且与核心网格对齐、型号与 NUMA 按钮右对齐、GPU 页在 1240×800 完整显示全部字段且暗色与设计一致。
- **未验证项**：GPU 页与 V18 视觉基于 1240×800/960×600 黄金截图与合成数据；真机 GPU 数值由本地探针读取，未与任务管理器做逐像素同屏对照（硬件保留显存采用 `qwMemorySize − DXGI DedicatedVideoMemory` 口径，已与本机任务管理器截图 26.2 MB 对齐）；Windows 11 与混合显卡切换（Optimus/独显直连）未在本轮实测；200% DPI/Narrator 仍属 0.4-004 待人工验收项。
- **2026-12-25 后续视觉细化（同 0.4-016/ADR-0045）**：① 主图背景瓦片：概览网格改共享两行（页头/统计标题、图表体/统计卡），主图绘图区+横轴包进 `.wt-chart-tile`（`--wt-surface` 圆角 6、内边距 12×14×10）且不包含 `% 利用率/大数字/总体·逻辑处理器·NUMA` 行；瓦片与 `.wt-stats-card` 同色且顶边对齐（Headless 断言 <2.5 px）；逻辑处理器/NUMA 保持各自瓦片。② 窄栏统计停靠：≤1079 px 时仿 Windows 任务管理器排版——左 6 列动态网格（利用率/速度 24 px、进程/线程/句柄 20 px、正常运行时间 17 px、标签 12 px，跨度 3/3、2/2/2、整行），右 300 px 硬件列（12.5/13 px）；左右块同高 stretch + `space-between` 分布，顶边/底边对齐（Headless 断言 <1.5 px）；隐藏 `硬件信息` 小标题；8 列核心卡隐藏频率文本，仅显示编号与利用率。③ 验证：Headless 91（新增 `PerformancePage_docked_statistics_match_task_manager_typography_and_edge_alignment`，扩展 V18 测试断言瓦片不含分段行/与统计卡顶对齐/`--wt-surface`）、全量 **280/280**、format/`--check-english`、漏洞审计通过；黄金截图 **54 张**（新增 `performance-cpu-logical-1024x768.png`，重生成性能页并人工查看暗色总体/逻辑、浅色总体、暗色内存、960×600 与 1024×768 停靠统计）；AOT `WinTask.exe` **27,360,256 字节**，SHA-256 `4690a226e461220f527ef39833223a0bd9102f156bd585f1286aa509277cc752`，`--version`/`--cli performance --json` 冒烟通过。已启动新 AOT 构建预览。未验证项同 §12（Win11/混合显卡切换、200% DPI/Narrator 人工验收；窄栏统计以 1024×768/960×600 黄金截图与 Headless 几何断言验证）。
- **2026-12-25 后续视觉细化二（同 0.4-016/ADR-0045）**：① 主面板背景改为 `var(--wt-bg)`，与左侧资源栏及画布一致（浅色 `#f4f4f5`、暗色 `#212123`），去掉主面板独立白底/`#2b2b2d`+sheen；数据瓦片仍用 `--wt-surface`。② CPU `% 利用率` 常驻标签在总体/逻辑处理器/NUMA 全部移除，统一改为悬停 30 px 大数值显示提示（总体/NUMA 为 `% 利用率`，逻辑处理器为 `N 秒内的利用率 %`）；总体模式页头变矮后主图瓦片仍与统计卡顶对齐。③ `FormatUptime` 改为 WTM 同款 `d:hh:mm:ss`（`0:20:26:49`、`1:00:00:45`）；窄栏停靠统计右侧硬件列改 `96px + minmax(0,1fr)` 两列、数值左对齐，动态指标与硬件列顶/底对齐，`.wt-sr-label` 取消省略号避免 `正常运行时间` 截断。④ 验证：Headless 91（更新 uptime 断言并补充总体悬停提示、无可见 CPU 标签、窄栏硬件列对齐、主面板 `--wt-bg` 与会话格式断言）、全量 **280/280**、format/`--check-english` 通过；54 张黄金截图重生成并人工查看浅/暗总体与 1024×768 窄栏；AOT `WinTask.exe` **27,360,256 字节**，SHA-256 `25990a553ee8ed827b65629cfeed3d222ae7b4300adc649dfb96db658b1d1a35`；已启动新构建预览。
