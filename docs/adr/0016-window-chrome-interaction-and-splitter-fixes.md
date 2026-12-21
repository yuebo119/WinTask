# ADR-0016：窗口缩放与界面交互修复（ExtendClientArea、最大化/还原图标、性能分隔条与命令入口）

- 状态：已实施（2026-12-22）
- 日期：2026-12-22
- 关联：ADR-0015、`docs/wintask-ui-ux-spec.md`、`docs/wintask-layout-and-drag-spec.md`、`docs/wintask-0.1.0-verification.md`

## 背景

用户实测反馈四类界面问题：

1. 标题栏的“搜索或运行命令…”与进程工具栏的“搜索名称、PID 或命令行”看起来是两个搜索框，入口含义不清；
2. 最大化后标题栏最大化按钮仍显示单方框，未按 Windows 规范切换为“重叠窗口”还原图标；窗口按钮/标题栏命中区没有使用系统原生语义；
3. 性能页左右两栏（左侧资源列表 / 右侧主区）无法拖动；右侧统计栏分隔条在拖动超过约 1 秒后也会中断（每秒快照刷新重建 `PerformancePage` 实例并丢失拖动状态）；
4. 窗口无法拖动边缘/四角缩放，缩放时布局与断点重排未验证；标题栏双击不最大化。

根因：主窗口使用 `WindowDecorations.None` + 无 `data-window-region` 标记，AwAUI 的 `ResolveNonClientHitTest` 仅在 `ExtendClientArea` 或手工区域下提供系统缩放边框与命中区；标题栏按钮为纯客户端绘制且图标固定；`ShellPage.BuildContent` 每次重建都 `new PerformancePage`，导致拖动字段在 1 s 快照刷新后清零；原实现只做了右侧统计栏分隔条，没有原型中的左侧资源列表分隔条。

## 决策

1. **搜索入口去歧义**：标题栏入口改为独立的“命令面板”按钮（Command 图标 + `Ctrl K`，宽度 204/176/148 随断点收窄），保留 `Ctrl+K` 打开命令面板搜索页面/操作/设置/性能资源/进程；进程页工具栏的 `Ctrl+F` 输入框是唯一的搜索框，仅过滤当前进程表。
2. **窗口边框与命中区**：主窗口改用 `WindowDecorations.ExtendClientArea` 且 `Resizable = true`；标题栏根节点设置 `data-window-region="caption"`，窗口按钮分别设置 `minimize` / `maximize` / `close`；其余交互控件由 AwAUI `IsInteractiveControl` 自动返回 Client。系统负责标题栏拖动、双击最大化/还原、右键系统菜单、边缘/四角缩放（8 px 命中区）与 Windows 11 Snap Layouts；移除自绘标题栏的 `BeginDragMove`/双击计时逻辑。
3. **最大化/还原图标与状态**：`ShellPage` 订阅 `Window.StateChanged`，通过 `State<bool>` 触发重建；最大化时按钮图标由单方框切换为重叠窗口 `WtIcons.Restore`，aria/tooltip 在“最大化”与“还原”之间切换；还原后恢复单方框图标。补充英文翻译 `最大化 || Maximize`、`还原 || Restore`。
4. **性能页双分隔条与跨刷新拖动**：
   - 新增左侧资源列表分隔条（`.wt-perf-side-splitter`，188–360 px，默认 XL 252 / L 224 / M 200 px，≤860 px 隐藏并切换为顶部横向资源条）；`PerformanceSettings.SidebarWidth`（`double?`，null 使用断点默认）持久化自定义宽度，`AppModel.SetPerformanceSidebarWidth` 负责夹取与复位；双击/`Home/Enter` 清空自定义宽度恢复断点默认，`←/→` ±16/48 px。
   - 保留并修正右侧统计栏分隔条（230–420 px，默认 294 px，`StatsWidth` 持久化），补齐双击复位并统一键盘步长 ±16/48 px。
   - `ShellPage` 复用同一 `ProcessPage` / `PerformancePage` 组件实例，使拖动状态（起始宽度、指针 ID、边界夹取）跨每秒快照重建存活；拖动中通过 CSS 变量 `SetStyleOverride` 实时更新宽度，松开提交并保存设置。
   - 响应式断点对齐原型：≤1079 px 概览单列并隐藏统计栏分隔条、进程工具栏允许换行、搜索框弹性伸缩；≤860 px 性能页改为顶部横向资源条并隐藏资源列表分隔条。
5. **测试与视觉基线**：新增 Headless 测试覆盖资源列表分隔条 aria 值/夹取/复位、标题栏 `data-window-region` 与唯一搜索框；共 106 项测试。23 张黄金截图重新生成并逐像素校验；`--check-english` 通过（新增分隔条与窗口按钮翻译条目）。

## 验证

- Headless/全量测试：106/106 通过；格式与构建 0 警告；GoldenShots 23/23 逐像素一致、英文扫描通过。
- 真实窗口（Win10 22H2 / 150% DPI / 2560×1600）：
  - `WM_NCHITTEST`：标题栏空白 = `HTCAPTION(2)`、右边缘 = `HTRIGHT(11)`、内容区 = `HTCLIENT(1)`；拖动右边框使窗口宽度 1882 → 1762 物理像素；
  - 双击标题栏空白最大化（`IsZoomed=True`，全屏工作区），最大化按钮 UIA 名称/图标自动切换为“还原”；点击该按钮还原并恢复“最大化”；
  - 资源列表分隔条长拖动（中途停顿 1.4 s 跨多次 1 s 快照刷新）宽度 252 → 319 px 并写入 `settings.json`；统计栏分隔条长拖动 294 → 337 px 并持久化；
  - 960×600、1240×800、1600×900 进程/性能页真实窗口与黄金截图检查无溢出，工具栏/概览/侧栏按断点正确重排。
- 本次修改后将重新发布 AOT 单文件与发布包并同步验证记录/发布说明中的体积与校验和。

## 影响

- 代码：`src/WinTask.Desktop/Program.cs`（ExtendClientArea/Resizable）、`src/WinTask.UI/ShellPage.cs`（命令按钮、原生区域、状态订阅、组件实例复用）、`PerformancePage.cs`（双分隔条与持久化拖动）、`ShellStyles.cs`（标题栏/性能响应式）、`WtIcons.cs`（Command/Restore）、`Localization/en.txt`、`WinTask.Domain/Settings.cs`、`AppModel.cs`；测试 `ProcessTableHeadlessTests.cs`；黄金截图 23 张。
- 行为：标题栏拖动/双击/右键菜单、窗口缩放与 Snap 由系统原生提供；命令面板入口不再显示为搜索框；性能页左右两栏与统计栏均可拖动并持久化。
- 文档：UI/UX 规范、布局与拖拽规范、任务清单、截图说明与本 ADR 同步。
