# ADR-0062：性能页 DrawingSurface 图表渲染与增量区域缓存契约

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[wintask-drawing-surface-performance-plan.md](../wintask-drawing-surface-performance-plan.md)、[wintask-drawing-surface-task-list.md](../wintask-drawing-surface-task-list.md)、[wintask-architecture-design.md](../wintask-architecture-design.md)、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §62、ADR-0057、ADR-0059、ADR-0061

## 背景

PERF-00 在完整的性能页合成夹具（600 进程、300 点窗口、2 磁盘、2 网络适配器、2 GPU/6 引擎、电池、32 逻辑核、2 NUMA、蓝牙）上归因为：

- 完整 CPU 概览 UI 帧 **13.303 ms / 2,524,774 B**（低配 CPU/内存夹具为 3.312 ms / 636,928 B），其中 `RefreshFromSnapshot` 仅 0.518 ms / 7,823 B、`BuildResources` 0.057 ms / 3,530 B；
- 页面上有 1 张主图 + 9 张侧栏迷你图；单独反射测量 SVG 路径单图成本：`Charts.Area` 300 点 0.651 ms / 197 KB、`Charts.MiniChart` 1.064 ms / 335 KB、`Charts.CoreChart` 0.539 ms / 185 KB、`Charts.CoreIndex` 0.037 ms / 15.6 KB；
- 图表相关成本占性能页 UI 帧分配与耗时约 90%，超过 PERF-01 闸门 1 的 ≥30% 门槛；C4 极值/刻度扫描（`BuildResources` 0.057 ms / 3.5 KB）可忽略。

PERF-01 原型（`DrawingSurface` + `FillArea`/`DrawPolyline`/`LinearGradientBrush`/`ClipRect`/`FillEllipse`）相对 SVG 单图：重绘帧 0.077 ms / 8.6 KB vs 0.896 ms / 243 KB（耗时 −91.4%，分配 −96.5%），1x/2x 像素对照最大通道差 2/5、无 >8 像素；`InvalidatePaint()` 触发整面重绘，`InvalidatePaint(Rect)` 在 Headless 中命令数不变（10→10）仅触发整面重绘，因此不作为局部绘制正确性机制；`AlwaysRepaint` 无重绘收益；`FinishReusing`/`DisplayList` 跨上下文复用的生命周期与资源归属未获公开保证，列为 not-do。

## 决策

### 1. 性能页图表改用 AwAUI 0.3.25 `DrawingContext` 直接绘制

- 新增内部 `ChartSeriesView`/`ChartPlotPainter`/`ChartStyleCache`（`src/WinTask.UI/ChartPlotPainter.cs`、`ChartStyleCache.cs`）：
  - `ChartPlotPainter.PaintArea`/`PaintCore` 使用 `FillArea`、`DrawPolyline`、`DrawEllipse`（端点与单点圆）、`DrawLine`（网格）、`LinearGradientBrush`/`GradientStop` 与 `ClipRect`，不解析路径、不构造 SVG 字符串、不调用 `SvgDocument.Parse`；仅使用 AwAUI 0.3.25 公开 API，无新依赖、无反射；
  - 缺失值（`null`/NaN/Inf）在分段边界断开，不插值；真实 0 保留；单点绘制为椭圆标记；全空仅绘网格；N/A 与真实 0 语义与 `wintask-metrics-spec.md` 一致；
  - 以原 SVG `viewBox` 坐标为逻辑坐标线性映射到 `ContentBox`（x/y 独立缩放，与 `preserveAspectRatio="none"` 一致），描边宽度保持 non-scaling（网格 1、主图 A 2.2/B 1.8、迷你图 A 1.8/B 1.5、核心图 1.8、端点半径与圆点按各轴缩放为椭圆），保证 100%/200% DPI 与任意容器尺寸下布局/形状等价；
  - 复用的 `Point` 组件内缓冲按需增长，不在绘制回调分配 `List`/闭包/LINQ。
- `ChartAreaView`（主图/子图/NUMA/GPU 引擎与显存图）、`MiniChartView`（侧栏）、`CoreChartView`（逻辑核）改用 `DrawingSurface`；保留 `.wt-chart-surface`/`.wt-chart-svg`/`.wt-mini-chart-svg`/`.wt-core-chart-svg`/`.wt-chart-overlay` 类名、DOM 结构、aria、图例/坐标轴/右键菜单/悬停读数与覆盖层逻辑；覆盖层同样使用 `DrawingSurface` 并以 `PaintVersion`/`InvalidatePaint` 在数据修订时重绘提示。
- `Charts.CoreIndex` 继续以 SVG 作为静态背景空心数字，但由 `CoreIndexView` 组件按索引缓存，仅首次/索引变化时构建，不在每拍快照刷新时重建；`Charts.Area/MiniChart/CoreChart/Sparkline` 保留给历史页（按需/10 秒节流刷新，PERF-11 评估跳过）。
- 进程详情 Sheet 的 CPU 迷你图（`ProcessPage`，详情打开时随每拍快照重绘）改用 `StaticChartAreaView`（`DrawingSurface`、无悬停覆盖层、共享 `ChartPlotPainter`/`ChartStyleCache`），不再每拍构造/解析 SVG。
- 清理性能页旧的未调用内联构建器（旧 `BuildGpuOverview`/`BuildGpuEnginesBlock`/`BuildGpuEngineMenu`/`BuildGpuStats`、旧 `BuildMemoryExtras`/`BuildDiskExtras`/`BuildBatteryExtras`/`BuildGpuExtras`、旧 `BuildDetail`/`InfoCard`/`HealthCard` 等），删除重复路径并缩减 AOT 体积。

### 2. 数据修订与失效契约

- 单写者：全部 `DrawingContext` 调用仅发生在 UI 线程的 `DrawingSurface.Draw` 回调；后台仅发布不可变快照。
- `ChartAreaView`/`MiniChartView`/`CoreChartView` 读取传入的 `State<int> LiveRevision` 注册修订依赖；修订变化时重建组件回调但**返回缓存的 Node**，对已挂载的 `DrawingSurfaceElement` 调用 `InvalidatePaint()` 重绘，不重建元素树、不重新分配节点；`Build` 同时刷新 `_effectiveMax`/提示布局索引。
- 尺寸/DPI/主题/颜色/语言/窗口/轴范围变化通过 `ChartStyleCache` 键（颜色、暗色、内容框高度、主图/迷你图模式）与 `PropsEqual`/`AdoptProps` 自然失效；不依赖脏区；`ContentBox` 变化由 `DrawingSurface` 布局自动触发重绘。
- **不启用** `InvalidatePaint(Rect)` 局部绘制、`AlwaysRepaint`、`DisplayList`/离屏位图缓存；缓存仅保留可确定复用的几何/画笔/布局对象。

### 3. 样式与文本布局缓存

- `ChartStyleCache` 为每组件实例私有、有界 LRU：area 渐变样式 12 项、core 样式 6 项、tooltip `TextLayout` 24 项；键含颜色十六进制、暗色、内容框高度、mini/area 模式（渐变坐标与内容框高度绑定）；`TextLayout` 键含文本、样式 ID、最大宽度，`TextEngine` 更换时清空文本缓存。
- 组件 `OnUnmount` 清空缓存并释放缓存节点引用；无全局无界静态表；所有缓存只在 UI 线程访问；不缓存像素位图/不变命令列表。

### 4. 增量区域缓存与绑定叶子

- `LiveRegionHost` 新增可选 `Signature`（结构/显示字段键）与 `Refresh`（动态属性刷新）：签名不变时返回缓存内容节点、跳过内容重建，并通过 `Refresh` 更新含动态值的 `aria-label`/`title`；签名变化（资源类型、语言、设置修订、磁盘/网卡存在性、无线字段、核心/NUMA 数量与索引、GPU 引擎/选择/菜单状态、蓝牙设备字段等）才重新执行内容。
- 统计卡（CPU/内存/磁盘/网络/电池/NPU）改为 `StatMetricDescriptor`/`StatFactDescriptor` 值提供器 + `LiveText` 绑定：行结构静态，数值/频率/线程/句柄/运行时间/网络字节速率等通过 `Text.Bind` 刷新，含动态值的工具提示/aria 由 `Refresh` 更新，静态 schema 变化才重建行 DOM。
- 逻辑核卡、NUMA 卡、GPU 引擎卡改为独立组件（`CoreCardView`/`NumaCardView`/`GpuEngineCardView`）：数值文本绑定 `LiveRevision`，aria/title 通过 `Model.SnapshotUiRefreshed` 直接在已挂载元素上 `SetAttributeOverride`，图表以稳定序列视图和 `LiveRevision` 重绘；父区域用签名缓存，快照刷新不重建卡片。
- 额外区块（内存四段条、磁盘读写图例+子图、电池快捷瓦片+功率子图）改为 `MemoryExtrasView`/`DiskExtrasView`/`BatteryExtrasView`：静态结构缓存、数值绑定、内存段宽度用 `SetStyleOverride` 更新、子图使用 `ChartAreaView` + `MaxProvider` 实时重算窗口极值。
- GPU 概览改为 `GpuOverviewView`（引擎网格、专用/共享显存图表、GPU 统计卡 `BuildBoundSummaryStats`），按结构键缓存并在引擎选择/菜单/单引擎切换时重建；蓝牙概览通过 `BluetoothStructureSignature` 仅在显示字段变化时重建。
- 性能详情区域（`DetailView`）按资源类型构建静态卡片结构并缓存根节点：CPU/内存/磁盘/网络/GPU/电池/NPU 的全部值改为 `Text.Bind` 字段绑定（`DetailInfoCard`/`DetailHealthCard`），硬件/快照结构键（资源、语言、SmartHex、敏感显示、硬件对象与加载态、GPU 引擎结构等）变化才重建；含动态值的 CPU 频率 `aria-label`、IPv6 `title` 在每次修订按 `Ref` 更新；`SmartHex`/隐私脱敏切换触发结构键重建。
- **残余**：历史页 `Charts.*` SVG 未迁移（刷新 10 秒节流/按需加载，非高频瓶颈；PERF-11 评估跳过）；降采样（PERF-10）未启用。

## 备选与取舍

- **保留 SVG、只做区域/文本优化**：低风险但 C1 每拍解析/元素树成本保留；PERF-00 归因显示图表占约 90%，未采用。
- **`DisplayList`/离屏位图缓存静态背景**：需要跨上下文公开语义与生命周期保证，原型未验证收益/安全，且每图仅数条网格/渐变命令，未采用。
- **第三方 GPU 图表库/自研渲染器**：违反依赖/AOT/单文件/内存约束，或远超 300 点场景成本，拒绝。
- **`Text.BindFormatted<T>` 替换数值格式化**：现有 `MetricFormatter` 负责单位、缺失值、文化格式与本地化，逐项改写风险高且未单独归因到显著收益，未采用；保留 `ChartStyleCache` 对提示 `TextLayout` 的缓存。
- **`NullableRing` 版本/极值缓存与 MinMax/LTTB 降采样**：C4（`BuildResources` 0.057 ms / 3.5 KB）与 300 点规模下收益不显著，未引入额外复杂度。

## 影响与验证

- 生产性能页动态图表不再调用 `Charts.Area/MiniChart/CoreChart` 或构造/解析 SVG（仅 `CoreIndexView` 静态缓存使用 `Charts.CoreIndex`）；无新运行时依赖、未修改 AwAUI；NativeAOT 发布通过。
- 同机 A/B（`local/bench-perfpage-full.cs`，600 进程、300 秒窗口、浅色、1240×800，5 次正式 + 1 预热，前/后；完整 19 场景见验证记录 §62）：CPU 概览 **13.303→4.357 ms / 2,524,774→306,000 B（−67.3% / −87.9%）**；核心页 **34.310→8.552 ms / 9,467,792→805,163 B（−75.1% / −91.5%）**；GPU 页 **17.754→6.659 ms / 3,574,266→500,395 B（−62.5% / −86.0%）**；低配 300 点 **3.312→1.270 ms / 636,928→91,078 B（−61.7% / −85.7%）**；全场景耗时降幅 57.2%–75.1%、分配降幅 81.7%–91.5%，达标（≥50% 分配、≥25% 耗时）。
- 测试：新增 6 项（`ChartRenderingTests` 4 项：缓存 LRU/清空、N/A/0/单点命令预算与像素、实时重绘与卸载释放；`PerformancePage_live_regions_skip_unchanged_stats_cores_and_numa_content` 1 项；`PerformancePage_detail_region_refreshes_bound_fields_without_rebuilding_dom` 1 项），共 **487/487** 通过；`dotnet format --verify-no-changes`、`--locked-mode`、漏洞审计、英文扫描通过。
- 黄金：最终基线 `TestResults/golden-20261227-16`（75 张）；相对 `golden-20261227-15` 仅 `detail-sheet-1240x800.png` 的进程详情 CPU 迷你图区域 456 像素抗锯齿差（最大通道差 33，无布局/内容/文本变化），其余 74 张逐像素一致；相对旧基线 `golden-20261227-14` 24 张性能页图表图存在抗锯齿/采样级像素差（最大通道差 ≤203，布局、颜色语义、数据形状、提示/图例/文字逐张人工核对一致），其余 51 张逐像素一致。
- AOT：`artifacts/publish/win-x64-final/WinTask.exe` **31,089,664 字节**（清理死代码后较 `win-x64-drawing-surface` 31,110,144 B 减少 20,480 B；相对 §61 基线 +128,000 B，+0.41%），SHA-256 `a61085002c764db5062f6fc543955527354894bbc8718bc0f1bd586b6b8d23c8`；`--version` 输出 `WinTask 0.3.0`；`--cli performance --json` 退出码 0、`ok=true`；发布后已还原 6 个锁文件并复验 `--locked-mode`。
- 未验证/限制：真实 D3D11 窗口渲染与 200% DPI 实机视觉人工核对未执行（软件离屏渲染 100%/200% 对照与 Headless 像素测试通过）；Win11 实机与 7 天 soak 沿用现有未验证项；历史页 SVG 与降采样按条件任务保留现状。
