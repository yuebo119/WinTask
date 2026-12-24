# WinTask 0.4.0 实现验证记录（进行中）

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-24 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；AwAUI 0.3.11（ADR-0027）；TUnit 1.95.10；Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0；标准权限会话 |
| 范围 | 0.4.0 首批任务：0.4-001 统一行悬停详情卡（进程/服务/启动/连接）；0.4-002 暗色主题中性灰阶统一（ADR-0039）；0.4-003 MCP 完善（版本统一、`list_services`/`list_startup` 只读白名单工具、`readOnlyHint`）；0.4-004 可访问性自动化部分（暗色对比度/中性层级、悬停卡隐藏与指针安全）；0.4-005 边界测试与性能回归；0.4-008 本轮门禁复验 |
| 结论 | 本轮功能已落地并通过本地自动化验证：Release 构建 0 警告/0 错误、**265/265 测试通过**（Domain 20、Engine 99、Windows 集成 44、UI Headless 83、Architecture 19）、`dotnet format --verify-no-changes` 通过、`--check-english` 通过、48 张黄金截图生成并人工查看悬停/暗色场景、性能探针不回退、依赖漏洞审计无已知漏洞、NativeAOT 单文件发布成功（`WinTask.exe` **27,166,720 字节**，SHA-256 `9e081b91ef1c3009df3d90f32ce96557e318e871cb8503dd409a669094342064`，`--version` 与 `--cli performance --json` 冒烟通过）。**0.4.0 尚未完成、未发布**：可访问性人工验收、空闲工作集门禁、7 天 soak、外部哈希信誉查询与最终发布门禁仍待后续；**更多语言按用户 2026-12-24 决定暂不纳入 0.4.0，移至 0.5+**。 |

---

## 1. 本轮改动

| 任务 | 改动 | 文件 |
|---|---|---|
| 0.4-001 进程悬停卡 | `ProcessTablePainter` 的唯一名称列悬停详情卡：`应用名 (exe)` + `PID`/`N 个进程`、完整路径（缺失显示 `路径不可用`，等宽折行最多 2 行）、`用户 · 状态标记`（**不显示 CPU/内存**）、搜索命中原因与摘录；仅在名称列触发并跟随鼠标指针，显示前延迟 180 ms、淡入 120 ms、淡出 100 ms；在 `DrawingSurface` 内自绘，零 DOM 重建；通过 `Root.Clock` 调度渲染帧；新增 `LastHoverTooltipText` 诊断文本供测试断言 | `src/WinTask.UI/HoverCardTiming.cs`、`ProcessTablePainter.cs`、`ProcessTable.cs` |
| 0.4-001 管理页悬停卡 | 新增 `ManagementUi.HoverTip`（标题/副标题/字段/说明，字段折行）与 `RowTipController`（页面级绝对定位卡片；只在名称单元格绑定事件，跟随鼠标指针，180 ms 延迟 + 120 ms 淡入 + 100 ms 淡出，`Root.Clock` 调度，`RequestAfterLayout` 边界修正）；服务/启动/连接行及连接分组行预构建隐藏卡片，`SetStyleOverride` 切换 `display/opacity/left/top`；滚动、离开页面、卸载时隐藏；悬停不重建表格、不改 `State<T>` | `src/WinTask.UI/ManagementUi.cs`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`、`ShellStyles.cs` |
| 0.4-002 高级灰阶暗色主题 | `ShellStyles` 暗色 token 重写为五级中性高级灰（chrome `#1a1a1a` / bg `#202020` / card `#262626` / surface `#2e2e2e` / elevated `#363636`），文字 `#ededed`/`#cfcfcf`/`#a0a0a0`，边框 `#3a3a3a`/`#313131`/`#4d4d4d`，悬停 `#313131`，选中 `#34404e`，主色 `#7aa9ff`；同步 `ProcessTablePalette.Dark`、`ChartAreaView` 提示框、`WindowsMonitorOverlay` 暗色覆盖层 | `src/WinTask.UI/ShellStyles.cs`、`ProcessTablePainter.cs`、`ChartAreaView.cs`、`src/WinTask.Windows/WindowsMonitorOverlay.cs` |
| 0.4-003 MCP 完善 | `initialize` 版本改取 `AppRuntime.DefaultVersion`（不再硬编码）；工具全部添加 `annotations.readOnlyHint=true`；新增 `list_services` 与 `list_startup` 只读工具及源生成 JSON 模型；`RuntimeMcpDataSource` 接入 `IServiceStore`/`IStartupStore` 并映射白名单字段（服务：名称/显示名/状态/启动类型/延迟启动/PID/受保护；启动：名称/发布者/启用/位置/需管理员/失效）；无账户、镜像路径、命令行、启动路径、连接地址等敏感字段 | `src/WinTask.Engine/McpServer.cs`、`src/WinTask.Domain/CliModels.cs`、`DomainJsonContext.cs`、`src/WinTask.Desktop/Program.cs` |
| 本地化 | 新增悬停卡相关英文字符串（`路径不可用`/`个进程`/`个连接`/`搜索命中：`） | `src/WinTask.UI/Localization/en.txt` |
| 测试与截图 | 新增 Headless 测试 4 项：进程悬停卡内容（无 CPU/内存）/仅名称列触发/延迟/离开清除；管理页悬停卡字段/仅名称单元格触发/长路径折行/连接分组/离开隐藏；管理页悬停卡延迟 + 淡入 + 淡出透明度序列；暗色中性灰层级/对比度/自绘表面像素一致；MCP 测试扩展覆盖版本、工具列表、`readOnlyHint`、新工具白名单与敏感字段缺失；黄金截图新增 6 张悬停/暗色场景（悬停截图改为指针跟随与名称触发） | `tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`、`tests/WinTask.Engine.Tests/RulesStartupMcpTests.cs`、`tests/WinTask.GoldenShots/Program.cs` |

## 2. 验证结果

| 检查 | 命令 / 证据 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build WinTask.slnx -c Release` | 成功，0 警告 / 0 错误 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build` | **265/265 通过**（Domain 20、Engine 99、Windows 集成 44、UI Headless 83、Architecture 19），0 跳过 |
| 代码格式 | `dotnet format WinTask.slnx --verify-no-changes` | 通过（无改动输出） |
| 英文界面扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` | `English UI scan passed: no untranslated Chinese in tested states` |
| 黄金截图 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- local/golden-0.4` | 48 张生成成功；新增 `processes-hover`、`processes-dark-hover`、`services-hover`、`services-dark-hover`、`startup-hover`、`connections-hover` 场景并人工查看进程/服务/启动/连接悬停卡（指针跟随、仅名称触发）与暗色主题 |
| 性能探针 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 30` | 排序 P95 **1.129 ms**（≤100）、平滑帧 P95 **2.224 ms**、跳转帧 P95 **12.871 ms**（≤16.7）、最大跳转 14.534 ms；无回退 |
| 漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目无已知漏洞 |
| NativeAOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o local/aot-0.4` | 成功；`WinTask.exe` **27,166,720 字节**，SHA-256 `9e081b91ef1c3009df3d90f32ce96557e318e871cb8503dd409a669094342064`；`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 返回 `schemaVersion=1` 真实数据（发布时预期随 0.4.0 版本准备统一更新版本号） |
| 暗色对比度（自动化） | Headless `Dark_theme_uses_neutral_graphite_layers_with_readable_contrast` | 五级 layer RGB 三通道相等且亮度严格递增；`--wt-fg` 对卡片 ≥7:1；`--wt-fg2` / `--wt-muted-fg` / `--wt-primary` 对卡片 ≥4.5:1；自绘暗色表体像素与 CSS `--wt-card` 一致 |
| 悬停卡行为（自动化） | Headless `Process_table_hover_card_shows_path_and_key_fields_and_clears_on_leave`、`Management_pages_show_row_hover_cards_with_key_fields_and_wrap_long_paths`、`Management_hover_card_delays_then_fades_in_and_out` | 进程卡含路径/PID/状态且不含 CPU/内存，延迟期间不绘制，仅名称列触发、移到其他列淡出清空；服务/启动/连接/连接分组卡仅在名称单元格触发，长路径折行使卡片增高；手动时钟验证 180 ms 延迟 → 淡入透明度 0→中间值→1 → 离开后淡出中间值→隐藏 |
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
2. **0.4-005 稳定性/性能边界**：空闲工作集仍高于 80 MB 门禁（0.3.0 记录 114–120 MB，本轮未做内存优化）；7 天实际时长 soak 未执行；本轮仅完成悬停/暗色/长文本/缺字段自动化边界与性能探针回归。
3. **0.4-006 外部哈希信誉查询**：尚未设计实现（需先补 ADR，默认关闭、逐次确认、仅 SHA-256、超时/失败降级、不自动重试）。
4. **0.4-007 更多语言**：按用户 2026-12-24 决定暂不纳入 0.4.0，移至 0.5+；当前仍仅 zh/en，不阻塞 0.4.0 验收。
5. **黄金截图基线**：本轮生成 48 张到本地忽略目录 `local/golden-0.4` 并人工查看，但未刷新 `docs/screenshots` 本地基线，也未运行相对该基线的 `--check` 逐像素比较（视觉基线有意变更，需在基准环境刷新后执行）。
6. **MCP 外部客户端联调**：协议与同用户管道测试通过，但未用外部 MCP 客户端实机联调。
7. **0.4.0 发布门禁**：版本号仍为 `0.3.0`（未到发布准备）；0.4.0 尚未发布，未签名/7 天 soak/EV 签名等发布相关未验证项继续沿用 0.3.0 记录。
