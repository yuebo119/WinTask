# WinTask UI 渲染分层与改进方案（v1.0）

> 结论先行：当前 UI 以 AwAUI 为统一运行时，但实现是“AwAUI 元素树 + 自建 CSS / AwAUI `DrawingSurface` 自绘 / 原生 GDI 自绘”三层混合；这已被实测证明是满足性能门禁的正确选择。下一阶段**不更换 UI 框架、不把热点自绘改回高层组件**，而是补齐分层契约与规格纠偏、完成剩余 UI 热路径与无障碍任务、把自绘区性能基准与回归护栏纳入仓库，并清理低频遗留自绘路径与验证缺口。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-28） |
| 分析基线 | `main` `c8b91cb`（含并行落地的 E08 命令面板提交；其余分析基于该基线源码与文档，实施前请按最新源码复核） |
| 状态 | 建议方案，未实施；本文件不改变任何运行时行为 |
| 范围 | UI 渲染选型边界、自绘治理、UI 热点路径、规格一致性与验证缺口 |
| 关联 | [ADR-0010](adr/0010-columnar-soa-and-self-rendered-process-table.md)、[ADR-0011](adr/0011-render-and-memory-baseline.md)、[ADR-0059](adr/0059-hot-path-reuse-incremental-ui-and-allocation-reduction.md)、[ADR-0061](adr/0061-deep-audit-ownership-executor-history-contracts.md)、[ADR-0062](adr/0062-drawingsurface-charts-and-incremental-region-cache.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[架构设计](wintask-architecture-design.md)、[全量重审方案](wintask-full-reaudit-optimization-plan.md)、[全量重审任务清单](wintask-full-reaudit-task-list.md)、[验证记录 2026-12-28](wintask-full-reaudit-verification-2026-12-28.md) |
| 不在范围 | 采样、快照、历史存储等非 UI 后端待办；这些沿用全量重审任务清单，不在此重复 |

## 0. 结论摘要

1. **全部 UI 构建在 AwAUI 上，但不是“全部使用 AwAUI 现成组件”**。壳层、管理页、设置页、对话框、Sheet、Toast、命令面板等使用 AwAUI 的组件模型与 6 个内建元素原语（`div/text/span/img/svg/input`）加本地 CSS（`ShellStyles.Css` 1857 行）实现；生产路径不加载 `AwAUI.Shadcn` 的生成 CSS，也没有发现对 `AwAUI.Shadcn` 组件或 `AwAUI.Icons.Lucide` 组件的直接调用。
2. **高频/大数据量区域自绘是必要取舍，不是历史包袱**。进程表表体与性能页实时图表使用 AwAUI 公开的 `DrawingSurface` + `DrawingContext` 直接绘制，实测将远距跳转 P95 从 55–71 ms 降到约 10–12 ms，将 CPU 概览帧从 13.303 ms / 2,524,774 B 降到 4.357 ms / 306,000 B（ADR-0010、ADR-0062）。
3. **保持现有三层混合边界，不扩大、不缩小自绘范围**。常规控件、表单、管理页、弹窗继续走 AwAUI 元素树；热点虚拟化表格与实时图表继续走 `DrawingSurface`；托盘图标/悬停卡片/右键菜单/桌面浮层继续保持原生 GDI 或软件光栅。没有新的实测证据前，不将任何热点改回元素树或 SVG。
4. **现在真正需要做的是**：
   - 修正 [UI/UX 规格 §9](wintask-ui-ux-spec.md) 与实现的描述漂移，并用 ADR 固化分层与自绘准入规则；
   - 完成全量重审剩余的 UI 热路径任务：`E09`（P0）优先，随后 `E07`、`E12/E13/E15`、`E16`，以及依赖 `C06/C07` 的 `E04/E05`（`E08` 命令面板独立组件已由提交 `c8b91cb` 落地，待任务清单同步与复核）；
   - 把图表/性能页基准从 `local/` 临时脚本升级为仓库内可复现探针，并加入结构护栏，防止热点路径重新引入 SVG/元素树绘制；
   - 收敛低频遗留自建 SVG 路径（历史页 `Charts.Area/Sparkline` 与死代码 `Charts.MiniChart/CoreChart`）；
   - 补齐自绘区在真实 D3D11、200% DPI、Win11 23H2+ 与物理基准机上的验证缺口（与 `G08` 收口一致）。

## 1. 当前实现盘点与证据

### 1.1 分层现状

| 层 | 实现方式 | 覆盖范围 | 关键证据 |
|---|---|---|---|
| L1：AwAUI 元素树 + 自建 CSS | AwAUI `Component` + 内建元素（`Div`/`Text`/`Span`/`Input`/`Svg`/`Image`）+ `ShellStyles.Css`；根节点设置 Shadcn 语义属性，但不加载生成的 Shadcn/Tailwind CSS | 主窗口壳层（无边框标题栏、页签、经典菜单、状态栏、边缘缩放）、进程页工具栏/搜索/表头/语义镜像、服务/启动/连接管理表、设置页、详情 Sheet 框架、对话框、Toast、右键菜单、命令面板、历史页 | `ShellPage.cs`、`ShellStyles.cs`、`ManagementUi.cs`、`Overlays*.cs`、`SettingsPane.cs`、ADR-0011 |
| L2：AwAUI `DrawingSurface` 自绘 | `DrawingSurface` + `DrawingContext`（面积/折线/椭圆/直线/渐变/裁剪/文本布局） | 进程表表体（行背景、悬停/选中、分组行、热图胶囊、状态/徽章、电源条、图标、文本省略、拖列预览、行悬停详情卡）；性能页主图/子图/侧栏迷你图/逻辑核/NUMA/GPU 引擎与显存图；进程详情 CPU 迷你图；图表悬停十字线与读数覆盖层 | `ProcessTable.cs`、`ProcessTablePainter.cs`、`ChartAreaView.cs`、`ChartPlotPainter.cs`、`ChartStyleCache.cs`、ADR-0010、ADR-0062 |
| L3：原生 GDI / 软件光栅 | 独立 Win32 弹出窗口 + GDI 绘制；CPU 自写像素光栅 | 托盘动态图标（4×4 超采样 RGBA）；托盘悬停卡片；托盘右键菜单；可选桌面/任务栏监视浮层 | `TrayIconRenderer.cs`、`WindowsTrayIcon.cs`、`WindowsMonitorOverlay.cs`、`TrayStatusText.cs` |
| 低频自建 SVG（L1 例外） | 字符串拼 SVG → `SvgDocument.Parse` | 历史页面积图与迷你图（`Charts.Area`/`Charts.Sparkline`）；逻辑核背景空心数字（`Charts.CoreIndex`，缓存静态节点） | `HistoryPage.cs`、`Charts.cs`、`ChartAreaView.cs`（`CoreIndexView`） |

补充事实：

- `WinTask.UI` 源码中 `new Div` 591 次、`new Text` 320 次、`new Span` 65 次、`new Input` 8 次、`new Svg` 7 次、`new Image` 2 次，说明常规界面主体是 AwAUI 元素树。
- `WinTask.UI.csproj` 引用 `AwAUI.Shadcn`、`AwAUI.Tailwind`、`AwAUI.Icons.Lucide`、`AwAUI.Markup`；`_Imports.awaui` 有对应命名空间导入，但当前生产代码未发现这些高层组件的调用；图标来自 `WtIcons.cs` 中手写的 24 px Lucide 几何路径。
- `docs/wintask-ui-ux-spec.md` §9 的映射表仍写着 `AwAUI.Charts.StreamingLineChart`、`DrawingSurface 局部 InvalidatePaint(Rect)`、`AwAUI.Icons.Lucide` 等，与当前实现及 ADR-0062（明确不使用 `InvalidatePaint(Rect)` 局部绘制与 `DisplayList`）不一致，属于需要修正的规格漂移。

### 1.2 自绘与原生绘制关键实测

| 项目 | 改造前 | 改造后 | 门禁/说明 | 来源 |
|---|---|---|---|---|
| 进程表 1000 行远距跳转（元素树 → DrawingSurface） | P95 约 55–71 ms（layout 24–28 ms、paint 9–10 ms） | 跳转 P95 约 10.41–12.29 ms（Headless）；平滑滚动 P95 约 2.10 ms；排序 P95 约 1.0 ms；UI tick P95 约 2.84–3.21 ms | 跳转/滚动 ≤16.7 ms、UI tick ≤4 ms | ADR-0010 实测表 |
| 性能页 CPU 概览 UI 帧（SVG → DrawingSurface） | 13.303 ms / 2,524,774 B | 4.357 ms / 306,000 B（−67.3% / −87.9%） | 分配 −85%+、耗时显著下降 | ADR-0062 |
| 性能页核心页 UI 帧 | 34.310 ms / 9,467,792 B | 8.552 ms / 805,163 B（−75.1% / −91.5%） | 同上 | ADR-0062 |
| 性能页全场景 A/B | — | 耗时降 57.2%–75.1%、分配降 81.7%–91.5% | 条件闸门（≥50% 分配、≥25% 耗时） | ADR-0062 |
| 去掉完整 Shadcn/Tailwind 生成 CSS | 加载完整生成样式表 | AOT 缩小 90,624 B；`--software` 空闲工作集约 120–125 MB → 108.6–111.2 MB；UI tick 约 11–17 ms → 2.84–3.76 ms | 视觉由本地 token 完整接管，黄金截图重建 | ADR-0011 |

### 1.3 当前验证基线（2026-12-28）

- 构建/格式/测试：Release 构建 0 警告 0 错误；`570/570` 测试通过（Domain 33、Engine 203、Windows 集成 134、UI Headless 178、Architecture 22）；`dotnet format --verify-no-changes` 通过。
- 黄金截图：`golden-20261228-final` 75 张，0 像素差通过；`--self-test` 与 `--check-english` 通过。
- NativeAOT 发布：`WinTask.exe` 31,254,016 B，SHA-256 `0bb3ee4c…f16f`；AOT 冒烟通过。
- 性能冒烟（Headless，非正式门禁）：1000 行排序平均 1.36 ms / P95 3.34 ms；跳转帧 P95 3.74 ms；平滑帧 P95 2.06 ms；空闲工作集 59.06 MB。
- 尚未验证：Win11 23H2+ 实机、管理员 ETW 实时事件流、真实 D3D11 / 200% DPI 全量视觉、物理基准机正式性能门禁、7 天 soak。

## 2. 目标决策：三层渲染契约（建议新增 ADR-0063）

### 2.1 分层职责

- **L1（AwAUI 元素树 + 本地 CSS）**：默认选择。适用于所有常规控件、表单、列表/管理表、设置、菜单、对话框、Sheet、Toast、命令面板和低频页面。交互、焦点、UIA/aria、文本排版、主题联动优先使用 AwAUI 与 DOM 语义。
- **L2（AwAUI DrawingSurface 自绘）**：仅用于满足以下条件的已识别热点：高频（秒级刷新或连续动画）、大行数虚拟化表格、或密集图形（数百点曲线、热图、图标矩阵）。自绘回调必须是唯一写入点，只读不可变快照/投影；滚动与悬停只走 `InvalidatePaint()`，不触发元素树重建或 `State<T>` 写入。
- **L3（原生 GDI / 软件光栅）**：仅用于主窗口之外的独立弹出窗口与通知区位图（托盘图标、托盘悬停卡片、托盘右键菜单、桌面/任务栏监视浮层）。这些路径不得引入 AwAUI 第二渲染上下文，也不得把 P/Invoke 移入 `WinTask.UI`。

### 2.2 自绘准入与禁止规则

新增或迁移自绘面必须同时满足：

1. 先用 AwAUI 元素树实现并测量；只有明确无法满足对应性能门禁（给出指标与夹具）时才允许改为 `DrawingSurface`；
2. 必须列出无障碍语义镜像（UIA/aria、键盘路径、焦点）、主题/高对比/DPI/缺测语义、文本与图标缓存上限及卸载清理方案；
3. 必须有 Headless 行为/像素测试 + 黄金截图 + 同机同夹具 A/B 数据；
4. 不新增运行时依赖、不修改 AwAUI 源码；网络/系统访问仍留在 `WinTask.Windows`；不启用未验证的 `DisplayList`/离屏位图缓存或 `InvalidatePaint(Rect)` 局部绘制。

**禁止**：

- 在普通页面/控件上新建 `DrawingSurface` 自绘，或用自绘替代标准表单控件；
- 在没有 A/B 数据前把热点改回高层组件（如 Shadcn 组件、`AwAUI.Charts`）或每拍重建 SVG；
- 无界缓存、每拍 LINQ/闭包/字符串分配、未做本地化扫描的自绘文本；
- 为“技术栈统一”而引入第二套组件库或另一套 CSS 体系。

### 2.3 明确不做什么

- **不把 `ProcessTable` 表体改回元素树**：ADR-0010 已实测无法满足 ≤16.7 ms 的跳转门禁；
- **不把性能页图表改回每拍 SVG 或 `AwAUI.Charts.StreamingLineChart`**：ADR-0062 已实测图表相关占 UI 帧约 90%，自绘后耗时/分配大幅下降；
- **不为了用上 `AwAUI.Shadcn`/Lucide 而重写现有壳层与图标**：当前视觉已通过 75 张黄金基线；如未来要统一图标来源，作为独立小任务验证，不与热点优化捆绑；
- **不把托盘/浮层迁入 AwAUI**：它们位于主窗口之外，GDI 自绘更轻、更独立，且已具备像素与布局测试。

## 3. 改进项清单

> 优先级说明：P0 = 先做且低风险；P1 = 本轮核心功能/性能/护栏；P2 = 可选清理或后续收口。`E/C` 编号对应 [全量重审任务清单](wintask-full-reaudit-task-list.md)。

### P0

#### UI-01 规格纠偏与分层契约固化（对应文档：UI/UX 规格 §9；建议 ADR-0063）

**问题**：

- `docs/wintask-ui-ux-spec.md` §9 仍描述 `AwAUI.Charts.StreamingLineChart`、`DrawingSurface 局部 InvalidatePaint(Rect)`、`AwAUI.Icons.Lucide`，而实际实现分别是 `ChartAreaView`/`ChartPlotPainter` 的整面 `InvalidatePaint()`、`WtIcons` 手写 SVG；ADR-0062 已明确不用局部 `InvalidatePaint(Rect)`。
- 架构与规格多处写“AwAUI + Shadcn”，容易被理解为使用 `AwAUI.Shadcn` 组件，但当前生产路径实际使用本地 `ShellStyles.Css` 与根节点语义属性（ADR-0011）。

**动作**：

1. 新增 `docs/adr/0063-ui-rendering-layer-contract.md`（或纳入 ADR-0062 后续修订），写入 §2 的三层职责、准入/禁止规则与当前自绘清单。
2. 更新 `wintask-ui-ux-spec.md` §9 的映射表：
   - 热图/迷你图 → 进程表表体内由 `ProcessTablePainter` 随表体绘制；性能页图表使用 `ChartAreaView`/`ChartPlotPainter`，`InvalidatePaint()` 整面重绘；
   - 性能大图 → `DrawingSurface` 直接绘制（`ChartPlotPainter`），不使用 `StreamingLineChart`；
   - 图标 → `WtIcons` 手写 SVG（Lucide 24 px 几何），不调用 `AwAUI.Icons.Lucide` 组件；
   - 主题 → 本地 `ShellStyles` token + 根节点 Shadcn 语义属性，不加载完整生成的 Shadcn/Tailwind CSS。
3. 在 `wintask-architecture-design.md` 与 `awaui-dotnet11-technical-plan.md` 相关位置补一句“Shadcn 指设计语义/视觉基线；生产组件与 CSS 以本地实现为准”，避免后续实现误判。

**涉及文件**：`docs/wintask-ui-ux-spec.md`、`docs/wintask-architecture-design.md`、`docs/adr/README.md`、新增 ADR-0063。

**验收**：文档不再描述未使用的组件/API；`ArchitectureTests` 通过；无代码行为变更。

#### UI-02 统一性能历史时间轴与绘制几何（既有 E09，P0）

**问题**：性能页时间序列与绘制/提示/导出可能各自推导时间与点索引；悬停十字线、提示圆点、曲线端点、TSV 导出需要共用同一时间模型与几何，否则补发、暂停/恢复、不同采样间隔和 DPR 下会出现错位或重复点。

**动作**（沿用 E09，补充自绘契约）：

1. `PerformanceHistory` 历史点带单调时间/来源序号/值与质量标记；同源同序号只追加一次，补发只更新对应来源；暂停/恢复不重复写入。
2. 窗口按真实时间映射横轴；`ChartPlotPainter` 与 `ChartAreaView` 悬停/提示/覆盖层、TSV 导出共用同一时间模型与共享 `PlotGeometry`（X/Y/时间/最近点）。
3. 测试 0.5/1/2/5 秒间隔、暂停恢复、迟到补发、缺测断点（不插值）、真实 0、DPR 1x/2x；断言悬停点落在曲线端点上；更新黄金基线。
4. 保持既有约束：缺失值断线、N/A 与真实 0 区分、不新增依赖。

**涉及文件**：`PerformanceHistory.cs`、`PerformancePage.cs`、`ChartAreaView.cs`、`ChartPlotPainter.cs`、`PerformanceClockTests.cs`、`ChartRenderingTests.cs`、黄金测试。

**验收**：曲线/十字线/提示/导出时间一致；无重复点与插值；`ChartRenderingTests` 与黄金通过；性能不退化（同夹具对比）。

### P1

#### UI-03 详情 Sheet 增量刷新（既有 E07；E08 已落地待复核）

> E08 命令面板独立组件已由提交 `c8b91cb` 实现（Palette 独立组件、ShellPage 不再因快照刷新重建、陈旧命中按实时身份校验），本文档基线已包含；待任务清单状态与验证记录同步后销项，不再作为待办重复实施。

**E07 详情面板增量刷新**：

- 将详情静态结构/身份区与实时数值/迷你图分离；数值使用 `Text.Bind`/变更更新，CPU 迷你图保持 `StaticChartAreaView` 按历史版本失效；同一拍不重建整棵详情树、不复制数组；去除重复 PID 输出。
- 验收：Headless 统计 `BuildCount` 与分配，普通快照刷新不重建静态结构；所有显示值与 aria 文本及时更新；黄金一致。

**依赖/说明**：E07 复用现有详情结构与图表宿主；不依赖采样重构。实施前先确认工作区无并行改动覆盖。

#### UI-04 分组索引稳定化与筛选/排序优化（既有 E04、E05）

**前置**：按任务清单，E04 依赖 `C06`（共享基础快照）与 `C07`（辅助源独立数据块），三者当前为待办/大任务。**不要跳过前置做“伪优化”或重复复制列。**

**动作**：

1. 先推进 `C06 → C07`（见全量重审任务清单），拿到常规基础列零复制与辅助源独立版本数据块的正确性/分配数据；
2. `E04`：稳定身份/拓扑/成员关系与每拍数值分离，普通刷新只更新行指标，分组结构构建计数为 0；
3. `E05`：排序/筛选键与版本化；排序键未变且数值不参与时不重排；预计算比较键；N/A 永远置底、升降序一致、稳定并列；覆盖 100/1000/3000 行与搜索/排序/指标变动基准。
4. 每阶段与旧实现逐元素对照，证明排序/分组/聚合结果等价。

**验收**：普通快照刷新分组结构构建为 0；无关指标变化不触发重排；排序结果逐元素一致；排序 P95 不劣于当前基线（约 1–3 ms Headless 冒烟量级，正式基准另测）。

#### UI-05 自绘区无障碍、键盘与本地化收口（既有 E12、E13、E15 剩余）

**动作**：

1. 进程表分组无障碍标签跟随百分比模式与可见列；表头 resizer 支持 Tab/方向键/Enter/Space，拖拽期间同步 `aria-valuenow`；拖动表头时分区行与数据行共用跳列/偏移绘制。
2. 自绘文本缓存键纳入语言/敏感显示模式/视图版本，切换语言立即失效；`en.txt` 唯一性守卫；英文扫描覆盖自绘文本、进程名、aria 标签。
3. 图标请求批次通知与过期取消（配合 `G02` 已有有界队列），不因持续入队饿死；进程图标缓存/画布位图释放可验证。
4. 测试 64 槽语义镜像在紧凑行高 28 px、大视口、高 DPI 下的可见行覆盖；语义行唯一性与重建后 remap 不重复。

**验收**：键盘全路径可用；屏幕阅读器标签与真实值/百分比模式一致；语言切换无陈旧文本；无未释放位图资源。

#### UI-06 仓库内可复现的性能页/图表基准（新增）

**问题**：ADR-0062 的关键 A/B 数据来自 `local/bench-perfpage-full.cs`（未随仓库跟踪）；`tests/WinTask.Performance` 目前只覆盖进程表/历史，没有性能页多资源图表帧基准。未来任何 UI 改动无法在同一门禁下自动复现“性能是否回退”。

**动作**：

1. 将完整夹具移植到 `tests/WinTask.Performance`（新增 `PerfPageProbe.cs` 或独立模式）：600 进程、300 点窗口、2 磁盘、2 网卡、2 GPU/6 引擎、电池、32 逻辑核、2 NUMA、蓝牙；生成与 ADR-0062 可比的 CPU/内存/磁盘/网络/GPU/核心页场景。
2. 输出 JSON：每场景 UI 帧耗时（avg/P95）、`FrameAllocated`、结构 Build 次数、资源构建耗时/分配；同时保留进程表 1000 行排序/跳转/平滑滚动基准。
3. 作为性能探针纳入 CI 冒烟（不设易抖动的绝对墙钟阈值，先设上限/趋势对照与 JSON 归档）；正式门禁仍在物理基准机执行。
4. 给定参考基线：CPU 概览帧约 4.36 ms / 306 KB，核心页约 8.55 ms / 805 KB（同机同夹具，ADR-0062）；超过 10% 回退需解释。

**验收**：仓库内命令可复现生成 JSON；与 ADR-0062 数据量级一致；不新增运行时依赖；不依赖 `local/` 目录。

#### UI-07 自绘边界与回归护栏（新增，ArchitectureTests + 既有测试增强）

**问题**：自绘/元素树的边界目前靠 ADR 与约定，缺少可执行守卫；未来一次“顺手改回 SVG/元素树”或新增 `DrawingSurface` 页面可能绕过评审。

**动作**：

1. 在 `WinTask.ArchitectureTests` 增加源码/依赖守卫：
   - 允许直接使用 `DrawingSurface` 的生产文件清单固定为当前自绘清单（`ProcessTable.cs`、`ChartAreaView.cs`、`ChartPlotPainter.cs` 等，按实际实现收敛）；新增文件必须显式更新清单并附 ADR/测试；
   - 禁止性能热路径文件（`PerformancePage.cs`、`ChartAreaView.cs`、`ChartPlotPainter.cs`）调用 `Charts.Area/MiniChart/CoreChart/Sparkline` 或 `SvgDocument.Parse`（允许 `Charts.CoreIndex` 静态背景例外，单独白名单）；
   - 保持 UI 不出现 P/Invoke/`Microsoft.Win32` 的既有层边界检查。
2. 将自绘区验证要求写入 UI 测试约定：进程表语义镜像/键盘/ARIA、图表缺测/真实 0/单点/DPR/卸载缓存释放、黄金截图（浅/深/高对比/200% DPI）。
3. 将自绘清单与准入规则写入 ADR-0063；评审清单中增加“是否触碰自绘边界/是否新增每拍分配/是否更新黄金基线”。

**验收**：故意在热路径加入 `Charts.Area` 或新增未登记 `DrawingSurface` 时测试失败；当前基线全部通过；无运行时开销（仅测试工程扫描）。

#### UI-08 低频遗留自建 SVG 收敛（新增，决策门）

**现状**：

- `HistoryPage` 仍用 `Charts.Area` / `Charts.Sparkline`（10 秒节流/按需刷新），迁移收益低但存在两套图表代码；
- `Charts.CoreChart` 在 `src` 与 `tests` 均无引用；`Charts.MiniChart`/`MiniChartMarkup` 仅余测试引用；`Charts.CoreIndex` 仍被 `CoreIndexView` 使用；`EndpointStyleForRatio` 仅测试引用。
- `ProcessTableHeadlessTests` 中有旧 SVG 断言（`MiniChartMarkup`、`CoreIndexMarkup`、`EndpointStyleForRatio`）。

**决策（推荐）**：

1. **不强行把历史页迁移到 DrawingSurface**。历史页非高频，按需/10 秒节流，迁移需重建对比曲线/回放标记等布局并引入黄金风险，收益有限；在代码与 UI 规格中明确标注“历史页 SVG 为低频例外，禁止扩散到高频页面”。
2. 做一次安全清理（单独提交、可回滚）：
   - 删除无引用的 `Charts.CoreChart`；
   - 将 `Charts.MiniChart`/`MiniChartMarkup`、`EndpointStyleForRatio` 的旧 SVG 测试替换为对当前 `ChartPlotPainter`/`ChartStyleCache` 的等价断言（不删除测试意图，只更新被测实现），然后删除死代码；
   - 保留 `Charts.Area/Sparkline/CoreIndex` 并注明适用范围。
3. 如果未来产品要求统一图表渲染，再单独立项评估历史页迁移（验证历史页布局/回放/对比/黄金），不作为本轮前置。

**验收**：`rg` 无死代码引用；测试总数不减少（以等价新断言替代）；黄金 0 差异；AOT 体积不增加（预期略降）。

### P2

#### UI-09 依赖与样式治理说明（新增）

- **AwAUI 子包**：`AwAUI.Shadcn`、`AwAUI.Tailwind`、`AwAUI.Icons.Lucide`、`AwAUI.Markup` 仍被项目引用并列入架构守卫白名单，但生产不加载生成 CSS、不直接调用其组件。**建议保留引用**（避免锁文件/依赖基线大改，保持主题语义兼容），在 ADR-0063 与架构文档中明确“依赖存在 ≠ 生产使用”；如未来要移除，须单独立项写 ADR、验证构建/AOT/锁文件差异。
- **ShellStyles.Css**：1857 行单一字符串常量。可在 P2 仅做零行为重构：拆为 token/主题、壳层、进程页、性能页、管理页、弹层等 `const string` 片段再拼接（编译期常量，不增加运行时开销），并核对输出字节一致与黄金通过。无明确维护痛点时可不做。

#### UI-10 真实环境验证补全（收口 G08 的 UI 部分）

当前自绘区验证主要依赖 Headless 软件渲染与黄金截图，仍需在发布门禁前补齐：

1. **真实 D3D11 窗口**下检查进程表滚动/悬停卡/性能页图表/高 DPI 清晰度（ADR-0062 尚未实机验证）；
2. **200% DPI** 下全部自绘区域与关键页面检查；当前黄金仅 `processes-200pct-1240x800.png` 一张 200% 基线，建议扩展性能页图表/历史页/管理页/详情 Sheet 的 200% 黄金或实机清单；
3. **Win11 23H2+ 实机**：Mica/圆角、标题栏、托盘、高对比主题、图表渲染；
4. **物理基准机正式门禁**与 7 天 soak：空闲工作集 ≤80 MB、UI tick ≤4 ms、跳转/滚动/排序门禁；Headless 冒烟不能替代正式门禁。

**验收**：验证记录中逐项给出主机/系统/DPI/后端、原始数据与结论；未执行项不写成通过。

## 4. 执行顺序与退出条件

| 阶段 | 任务 | 前置 | 退出条件 |
|---|---|---|---|
| 阶段 1（文档与契约） | UI-01 | 无 | ADR-0063 落地；UI/UX 规格 §9 与架构描述纠正；无代码行为变更 |
| 阶段 2（P0 自绘正确性） | UI-02（E09） | 无（只依赖既有历史数据结构） | 时间轴/几何共用；新增测试与黄金通过；性能页基准无回退 |
| 阶段 3（P1 热路径与无障碍） | UI-03（E07）、UI-05（E12/E13/E15 剩余） | UI-02 可并行 | 详情不随快照重建；键盘/ARIA/本地化测试全过 |
| 阶段 4（基准与护栏） | UI-06、UI-07 | UI-02 稳定 | 基准入库可复现；结构守卫能拦截回归 |
| 阶段 5（结构优化） | C06→C07→UI-04（E04/E05） | C06/C07 完成 | 普通刷新分组构建 0；排序结果逐元素一致；基准达标 |
| 阶段 6（清理与实机） | UI-08、UI-09、UI-10 | 上述稳定 | 死代码清理、测试等价替换、黄金 0 差异；实机与正式门禁记录完整 |

## 5. 验收矩阵

| 检查 | 命令/方法 | 通过标准 |
|---|---|---|
| 构建 | `dotnet build WinTask.slnx -c Release` | 0 警告 / 0 错误 |
| 格式 | `dotnet format WinTask.slnx --verify-no-changes` | 通过 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release` | 全部通过，0 跳过，测试数不低于 570（替换旧断言须等价） |
| 黄金截图 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- TestResults/golden-<新基线>` 后 `-- --check` | 0 像素差；人工核对差异；`--check-english` 与 `--self-test` 通过 |
| AOT | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64-final` | 成功；记录字节数与 SHA-256；`--version` 正确；AotSmoke 通过 |
| 性能探针 | 新增 `WinTask.Performance` 性能页模式 + 既有进程表模式 | 输出 JSON；CPU 概览/核心页等场景与 ADR-0062 基线同量级且无 >10% 回退（同机同夹具） |
| 结构守卫 | `tests/WinTask.ArchitectureTests` | 自绘文件清单/SVG 热点禁令/层边界检查通过；负对照（故意违规）失败 |
| 实机验证 | 真实 D3D11、200% DPI、Win11 23H2+、物理基准机 | 按验证记录逐项填写，不用 Headless 代替 |

## 6. 风险、约束与回滚

- **文档风险**：UI/UX 规格与 ADR 是权威约束，更新后需确认不与 `wintask-architecture-design.md`、ADR-0062 冲突；发现冲突以更具体的 ADR 为准并修正总纲。
- **代码任务**：每个任务按现有任务清单独立提交/独立回滚；不删除测试、不弱化断言、不压制警告；黄金差异必须逐张人工核对后建新基线。
- **性能风险**：UI-06/UI-07 只加探针与测试，不改运行时路径；若结构守卫导致合法新自绘被阻断，通过显式更新清单与补 ADR 解决，而不是放宽全部检查。
- **清理风险**：UI-08 删除死代码与更新旧 SVG 测试须在单独提交中完成，确认 `rg` 无引用且新断言覆盖原语义；若历史页后续要迁移，另立 ADR。
- **不改变**：不修改 AwAUI 源码、不新增运行时依赖、不引入跨平台兼容层、不把 `WinTask.Windows` 原生绘制逻辑迁入 `WinTask.UI`；P/Invoke 与 WinRT 位置限制维持现状。

## 7. 关联待办对照

- **本轮方案新增**：UI-01、UI-06、UI-07、UI-08、UI-09、UI-10。
- **沿用全量重审任务**：E09（UI-02）、E07（UI-03）、E04/E05（UI-04，前置 C06/C07）、E12/E13/E15（UI-05）。
- **已完成不重复**：E01、E02、E03、E06、E08（代码已落地，任务清单待同步）、E10、E17；E11/E14/E16 按任务清单继续收口（E11 与 UI-03 的异步代次相关，E16 随 UI-02 之后复测）。
