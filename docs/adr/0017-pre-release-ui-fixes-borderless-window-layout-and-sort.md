# ADR-0017：0.1.0 发布前界面修复（无边框窗口、资源列表、响应式排版与排序冻结）

- 状态：已实施（2026-12-22）
- 日期：2026-12-22
- 关联：ADR-0016、`docs/wintask-ui-ux-spec.md`、`docs/wintask-layout-and-drag-spec.md`、`docs/wintask-0.1.0-verification.md`

## 背景

用户在 0.1.0 发布候选实测中反馈五类界面问题：

1. 窗口顶部出现一条黑色原生标题栏（带原生最小化/最大化/关闭按钮），叠在自绘标题栏上方；
2. 性能页资源列表应像 Windows 任务管理器一样“迷你图在左、文字在右”；
3. 顶部“命令面板”入口未水平居中；
4. GPU、电池及其他性能页在最小窗口 960×600 下出现文字与图表重叠、内容被裁切；
5. 进程页排序在悬停行后失效。

根因与证据：

- **顶部黑条**：ADR-0016 将主窗口改为 `WindowDecorations.ExtendClientArea`，AwAUI 保留 `WS_OVERLAPPEDWINDOW` 样式并依赖 `WM_NCCALCSIZE` 扩展客户区；用户截图中的黑色条带高度等于 150% DPI 下的系统原生标题栏（约 35 px）且带原生 caption 按钮，说明在某些窗口状态下原生非客户区被暴露。本地按启动、最大化、还原、移动、边缘缩放、贴靠、隐藏/显示、置顶、管理员启动等路径复测未能稳定复现，但该方案结构上仍保留原生标题栏路径，无法保证任意状态下不出现黑条。
- **资源列表**：现有行是“图标 + 名称/副标题 + 右侧数值/迷你 sparkline”，与用户要求及 Windows 任务管理器布局不一致。
- **窄窗口重叠**：`.wt-chart-wrap`、`.wt-battery-visual` 使用 `flex: 1`（`flex-shrink: 1`）且 `.wt-card` 设 `min-height: 0` + `overflow: hidden`，在 960×600 可用高度不足时图表/电池图形被压缩到 0 高度而子内容溢出，覆盖后面的区块；单列概览的统计卡也被网格行拉伸。
- **排序失效**：`ProcessTable` 每次快照重建都会新建组件实例，而悬停冻结集合在 `AppModel` 中按行 key 累积；快照重排或重建后 `pointerleave` 用当前行 key 解除旧 key 失败，`_hoveredRows.Count > 0` 永久为真，`BuildViewRows` 一直返回冻结顺序，列头排序状态虽已更新但行顺序不变。

## 决策

1. **无边框主窗口（取代 ADR-0016 的 ExtendClientArea 部分）**：
   - `Program.cs` 将主窗口改回 `WindowDecorations.None`（`WS_POPUP`）+ `Resizable = true`；`WS_POPUP` 没有原生标题栏，结构上不可能再出现顶部黑条；Win11 仍按系统版本启用 Mica，Win10 保持纯色回退。
   - 标题栏根节点不再设置 `data-window-region="caption"`；`.wt-drag` 空白区由 `OnTitleDragPointerDown` 处理：首次按下调用 `HostWindow.BeginDragMove()` 进入系统移动循环，450 ms 内再次按下切换 `ToggleMaximize()`（双击最大化/还原）。
   - 新增 8 个透明边缘/四角命中层（`.wt-resize-n/s/w/e/nw/ne/sw/se`，6 px 边 / 12 px 角，z-index 90），左键按下调用 `HostWindow.BeginDragResize(WindowResizeEdge.*)`，由 AwAUI 的无边框缩放路径临时加 `WS_THICKFRAME` 并执行系统缩放循环。
   - 最小化/最大化·还原/关闭按钮继续保留 `data-window-region="minimize|maximize|close"` 命中区，供 AwAUI 派发指针事件并保留 Windows 11 Snap Layouts 的 `HTMAXBUTTON` 语义；`ShellPage` 继续订阅 `Window.StateChanged` 切换还原/最大化图标与 aria。
2. **性能页资源列表**：改为 Windows 任务管理器式行布局——左侧 68×38 彩色边框迷你面积图（新增 `Charts.MiniChart`，固定量程、缺失断线、网络双系列），右侧文本列第一行完整资源名、第二行当前值（加粗）+ 副标题（省略号）；移除左侧图标与右侧数值/sparkline 列。
3. **命令面板居中**：`.wt-titlebar` 设为定位容器，`.wt-cmd-trigger` 绝对定位 `left: 50%; top: 50%; transform: translate(-50%, -50%)`，各断点仅调整宽度（204/176/148 px），不再受左侧品牌宽度影响。
4. **性能页响应式排版**：
   - 概览容器改 `flex: 1 0 auto`（主区 `overflow: auto` 承担纵向滚动）；图表包裹/绘图/核心/NUMA/电池可视区从 `flex: 1` 改为 `flex: 1 0 auto`，禁止被压缩到内容最小高度以下；`wt-chart-head`/`wt-extra-head`/`wt-legend`/`wt-quick-tiles` 允许换行，长数值/副标题省略，标题栏头部可换行。
   - ≤1079 px 单列概览改为 `flex: none` + 两行 `auto`，统计卡 `flex: none` 且统计行不再内部滚动（整页主区滚动），避免网格把图表卡压扁；紧凑高度（≤680 px）图表最小高度 130 px。
5. **进程页排序与悬停冻结**：
   - `AppModel` 悬停状态收敛为单个 `_hoveredKey`，新增 `ClearRowHover()`；`BuildViewRows` 仅在排序/搜索/视图/折叠条件与冻结时一致时才冻结顺序，显式排序/搜索/视图变化始终生效。
   - `ProcessTable` 记录实际进入的 `_hoverKey`，同一行索引对应 key 变化时先 leave 旧 key 再 enter 新 key；`OnBodyPointerLeave` 调用 `ClearRowHover()`，即使表格在指针停留期间重建也能解除冻结。
6. **测试与视觉基线**：新增 Headless 测试覆盖“悬停后排序仍生效 + 重建后释放冻结”“960×600 图表卡无重叠/裁切”“资源迷你图在文字左侧”；测试总数 107（UI Headless 24）。黄金截图新增 `performance-cpu-960x600.png`、`performance-gpu-960x600.png`、`performance-battery-960x600.png`，共 26 张，全部重新生成并 `--check` 逐像素一致。

## 验证

- 构建/格式/测试：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；**107/107 测试**通过（Domain 15、Engine/Storage 41、UI Headless 24、Windows 集成 27）；NativeAOT 单文件 `WinTask.exe` **17,883,648 字节（17.06 MiB）**；AotSmoke `realized=24`；GoldenShots 26/26 逐像素一致、`--check-english` 通过。
- 真实窗口（Win10 22H2 / 150% DPI / 2560×1600，最终 AOT 产物）：
  - 窗口客户区与窗口矩形一致、顶部偏移 0，截图无原生黑条；标题栏命令面板中心与窗口中心偏差 0 px；
  - 标题栏空白拖动移动窗口（+72,+36 物理像素）；右边缘/底边缘/左边缘/上边缘/右下角缩放分别验证（+72、+40、+60/-60、+40/-40、+40/+40）；
  - 双击标题栏最大化（客户区 2560×1540，工作区）；最大化时按钮切换为“还原”，真实鼠标点击还原按钮恢复 1440×940 并保留位置；最小化按钮 `IsIconic=True`、恢复后正常；关闭按钮退出进程；
  - 悬停进程行 2.6 s 后点击 CPU 列头：`sortDescending` 由 true→false 且 UIA 行顺序同步变为升序（Secure System 0.0% 在前），再次离开后点击恢复降序；
  - 性能页 GPU/电池 960×600 真实窗口与离屏黄金截图无重叠、无裁切，主区可纵向滚动；资源列表迷你图在左、文字在右。
- 历史验证（托盘悬停、UAC/IFEO/ETW、冷启动/热启动/UI tick、NSIS 安装卸载、更新通道）沿用 ADR-0014/0015 记录，未受本轮改动影响。

## 影响

- 代码：`src/WinTask.Desktop/Program.cs`（None/Resizable）、`src/WinTask.UI/ShellPage.cs`（标题栏拖动/双击、边缘缩放层）、`ShellStyles.cs`（居中、边缘层、性能响应式、资源列表）、`Charts.cs`（MiniChart）、`PerformancePage.cs`（资源行布局）、`ProcessTable.cs`（hover key）、`ProcessPage.cs`、`AppModel.cs`（单 hover key + 冻结条件 + ClearRowHover）；测试 `ProcessTableHeadlessTests.cs`、`tests/WinTask.GoldenShots/Program.cs`；黄金截图 26 张。
- 行为：窗口为无边框 `WS_POPUP`，不再出现原生标题栏；标题栏空白由应用调用系统移动循环，双击由应用计时切换最大化；边缘/四角由透明命中层驱动 AwAUI `BeginDragResize`；性能页窄窗口优先保证内容完整并允许滚动；进程排序不再被悬停冻结吞掉。
- 文档：UI/UX 规范、布局与拖拽规范、任务清单、验证记录、发布说明、变更日志与截图说明同步。
