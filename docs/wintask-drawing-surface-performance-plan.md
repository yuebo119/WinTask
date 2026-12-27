# WinTask 高频渲染与 DrawingSurface 性能优化方案（v1.0）

> 本文档面向 WinTask 性能页与实时数据界面的下一轮深度优化，重点评估并落地 **AwAUI 现有 `DrawingSurface` 直接光栅化**，并综合细粒度响应式、静态层缓存、增量时间序列、低分配 .NET 热路径与可观测验证体系，形成可分阶段实施、可测量、可回滚的完整方案。本文档仅描述方案与任务，不代表其中任何一项已经实施。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-27，待实施） |
| 基线 | 当前 `main`：`3a2d2a5`（AUD-18/19/20/22/23 残余项已收口；工作区干净，未推送） |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[指标口径](wintask-metrics-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[历史优化方案](wintask-optimization-plan.md)、[全链路深审计方案](wintask-deep-audit-optimization-plan.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md) §60～§61、[ADR-0061](adr/0061-deep-audit-ownership-executor-history-contracts.md) |
| 约束 | 不新增运行时依赖；不修改 AwAUI 源码；仅使用 AwAUI 0.3.25 现有公开 API；不写跨平台兼容层；保持 NativeAOT/裁剪零警告与单文件发布；不删/弱化测试、不压制警告；默认标准权限、零遥测 |
| 目标 | 在 3a2d2a5 基础上消除性能页每拍 SVG 构建/解析与不必要的区域重建，将图表刷新迁移至 AwAUI `DrawingSurface` 直接绘制与增量失效，并建立可复用的高性能实时图表基础组件 |

## 0. 执行约定与完成定义

- 状态图例：`- [ ]` 待办；`- [~]` 进行中；`- [x]` 已完成（附验证证据）；`- [!]` 阻断（写明原因与解除条件）。
- 每个任务先补能复现瓶颈的探针/测试，再改实现；**性能结论先证明行为等价，再同机同条件实测比较**。
- 先做 DrawingSurface 最小能力 spike 与单图表迁移验证，再批量推广；每个阶段保留独立提交与可回滚边界，禁止一次性大改全部页面。
- 不引入第三方图表库、SkiaSharp、WebView2、Electron/Chromium 或新的原生渲染依赖；不修改 AwAUI 源码；仅使用 AwAUI 现有 `DrawingSurface`/`DrawingContext`/现有图形与布局 API。
- 不以降低数据刷新频率、隐藏 N/A、改成 0、跳过测试、放宽断言或压制分析器警告换取性能。
- **完成定义**：功能/视觉行为等价 + 新增测试与全量回归通过 + 同机 A/B 性能数据可复核 + 格式/锁文件/漏洞审计/AOT/英文扫描/黄金截图通过 + 文档与 ADR 收口；缺一不得标记完成。

## 1. 现状基线与瓶颈（2026-12-27，`3a2d2a5`）

### 1.1 已验证基线

| 项目 | 当前基线 |
|---|---|
| 测试 | **481/481**（Domain 27、Engine 160、Architecture 21、Windows 集成 107、UI Headless 166） |
| 黄金截图 | `TestResults/golden-20261227-14` 75/75 逐像素一致（相对 `golden-20261227-audit` 2 张 800×520 溢出页 4 px 滚动偏移） |
| AOT | `artifacts/publish/win-x64-audit2/WinTask.exe` 30,961,664 字节，SHA-256 `dac3d530bd3dce3a8913f20ce8269aa4c8e75f9a7828f1cda7a2712fa0d641b3` |
| 性能页 Headless（600 进程，`local/bench-perfpage.cs`，30 次） | `RefreshFromSnapshot` 0.228 ms / 118,496 B；`UiFrameLoop` avg **1.246 ms** / P95 **1.325 ms**，`FrameAllocated` **222,678 B** |
| 表格/排序探针（1000 行，10 次） | 排序 avg 0.986 ms / P95 3.33–3.38 ms；跳转帧 P95 14.36–17.12 ms（噪声）；平滑帧 P95 2.44 ms；末行可达 |
| 账本约束 | 进程页 `StructureBuildCount` 快照刷新前后不变；`ProcessTable` 已为 DrawingSurface 自绘 + 值键控缓存 + 语义行缓存；性能页骨架已增量化，但高频图表与部分区域仍重建 |

### 1.2 仍存在的成本结构

上一轮已经完成：
- 性能页骨架不再读取 `Snapshot.Value`，快照更新通过 `AppModel.SnapshotUiRefreshed` 与 `State<int> _liveRevision` 驱动；
- 侧栏/标题/图表头/坐标轴文本使用 `Text.Bind` 直接更新；资源模型与 `(序列源, 窗口)` 的 `SeriesSliceView` 缓存；
- 统计卡、详情、GPU 概览、蓝牙概览、逻辑核/NUMA、内存/磁盘/GPU/电池额外区块拆为 `LiveRegionHost` 独立组件；图表组件通过 `LiveRevision` 局部重绘；
- 但以下成本仍在每拍发生：

| 编号 | 残留成本 | 代码位置（当前实现） | 影响 |
|---|---|---|---|
| R-01 | 主图/迷你图/核心图每个快照重建 SVG：`StringBuilder` 拼接标记 → `SvgDocument.Parse` → 组件/元素树 diff | `Charts.Area`、`Charts.MiniChart`、`Charts.CoreChart`、`ChartAreaView.Build`、`PerformancePage.BuildChartPlot`/`BuildCoresBlock`/`BuildCoreCard`/`BuildDiskExtras`/`BuildGpuOverview` 等 | 每拍主图 1 个（约 3 KB 标记）+ 侧栏迷你图 5–7 个（约 1.5 KB/个）+ 可见核心卡片/GPU 引擎图；是 `FrameAllocated=222,678 B` 的主要来源之一，且伴随解析对象树与布局/绘制树重建 |
| R-02 | 图表静态层（背景、网格、渐变、刻度）随每拍重新生成与解析 | `Charts.Area`/`Charts.MiniChart`/`Charts.CoreChart` 每次调用都重新生成 `<defs>`、渐变、网格线与标记文本 | 重复光栅化/命令构建；窗口尺寸、主题未变时纯属重复工作 |
| R-03 | `LiveRegionHost` 仍让统计卡、额外区块、逻辑核/NUMA、GPU/蓝牙/详情区域每拍重建节点树与格式化字符串 | `PerformancePage` 的 `LiveRegionHost` 区域组件；`BuildStatsCard`/`BuildSummaryStats` 每次构造列表与字符串 | 统计卡与额外区块仍产生每拍对象/字符串分配；未达到“只更新变化叶子”的细粒度增量 |
| R-04 | 高频数值通过 `Text.Bind(Func<string>)` 返回新字符串，未利用格式化零分配能力与字形/布局复用 | `PerformancePage.LiveText`/`LiveResourceText`；`ChartAreaView` 覆盖层已使用 `DrawingSurface` + `PaintLayout` | 每秒多次格式化字符串与文本布局查找；在 600 进程/多图表下累积 GC 压力 |
| R-05 | 序列极值与刻度每拍重复扫描/计算 | `BuildResources` 中网络最大吞吐循环；`BuildDiskExtras`/`BuildBatteryExtras` 对读/写/功率序列求 max；`BuildChartBody` 读取 `Windowed` 但极值缓存未统一 | 300 点/序列量级不大，但与 R-01/R-03 叠加后仍增加 CPU/分配；未来窗口扩大或高频采样时放大 |
| R-06 | 图表迁移涉及多个页面，若只改性能页会产生重复实现 | `PerformancePage`、`HistoryPage`（`Charts.Area`/`Charts.Sparkline`）、`ProcessPage` 详情（`Charts.Area` CPU 迷你图） | 需要抽出可复用的 `DrawingSurface` 图表原语，避免样式/语义分叉 |
| R-07 | `DrawingSurface` API 能力与软件/GPU 渲染一致性尚未验证 | 当前仅用于 `ChartAreaView` 悬停覆盖层、`ProcessTablePainter`、托盘/浮层；绘图区主图仍为 SVG | 若直接改写可能遇到路径/渐变/抗锯齿/DPI 粗差；需要先做最小能力验证与像素基线测试 |

### 1.3 瓶颈判断

- 当前性能页已不是“整页重建”问题，而是 **图表 SVG 生成/解析 + 剩余区域组件每拍重建 + 值格式化** 的组合成本。
- 主图/迷你图/核心图都在每秒（可选 0.5 秒）刷新周期内运行，**DrawingSurface 直接绘制**能同时消除字符串构建、解析和元素树 diff，是最直接的可控收益点。
- 但 DrawingSurface 不是银弹：绘制本身的填充/描边成本仍存在，且像素表现与 SVG 有差异；必须按 **先小验证、单组件迁移、A/B 测量、视觉复核** 的顺序推进。

## 2. 目标与范围

### 2.1 目标

1. **图表光栅化**：将性能页主图、侧栏迷你图、GPU 引擎图、磁盘/电池子图、NUMA 图、逻辑处理器卡片图迁移到 AwAUI `DrawingSurface` 直接绘制；静态背景层按 `(尺寸, DPI, 主题, 高对比, 刻度)` 缓存复用，动态曲线层在数据/主题变化时重绘，交互覆盖层独立 paint-only。
2. **增量更新**：将剩余 `LiveRegionHost` 整区重建改为按需构建 + 细粒度绑定/局部重绘；快照刷新不触发页面骨架和未变化区域重建。
3. **数据管道**：为时间序列增加轻量版本/极值缓存与只读切片复用；统一资源模型与图表共享极值/刻度，为未来更长窗口提供 MinMax/LTTB 降采样预留契约。
4. **低分配热路径**：减少每拍字符串、临时数组、闭包和集合分配；在不牺牲可读性/可测试性的前提下使用 `Text.BindFormatted`/Span 格式化、`ArrayPool`/栈缓冲、可复用几何缓冲与有界缓存。
5. **可验证**：建立同机可重复的图表/页面 A/B 探针、Headless 几何/语义测试、黄金截图基线与视觉检查流程，所有优化有前后数据。
6. **通用复用**：抽取可复用 `DrawingSurface` 图表原语，供性能页、历史页趋势图、进程详情迷你图共享，保持视觉与语义一致。

### 2.2 非目标

- 不改用 SkiaSharp、WebView2、Electron/Chromium、Direct2D 外部封装或第三方图表库；不新增运行时依赖。
- 不修改 AwAUI 源码或引入框架补丁；不新增跨平台兼容层。
- 不降低采样频率、不改变指标口径、不更改 N/A/真实 0 语义、不插值/不伪造数据。
- 不重构进程表/管理表/托盘等已达标模块；除非为共享图表原语/公共绘制 helper 所必需。
- 不承诺所有场景帧耗时同比例下降；以同机 A/B 与 GC 分配、GC 暂停、P95 帧时间、内存工作集共同判定。

## 3. 前沿技术映射与取舍

| 方向 | 代表技术/实践 | 对 WinTask 的适用性 | 优先级 |
|---|---|---|---|
| Immediate-mode 2D 渲染 | AwAUI `DrawingSurface` + `DrawingContext` 直接绘制；FreeType/GPU 字形图集；egui/Dear ImGui 思路 | **高**：已有 `DrawingSurface`、`PaintLayout`、`DrawLine`/`FillCircle`/`FillRoundRect`/`DrawPolyline` 等用法；不改依赖 | P0 |
| 静态层缓存 + 分层合成 | 背景/渐变/网格离屏缓存；动态曲线层与交互覆盖层分离；脏矩形/区域失效；WPF `BitmapCache`、WinUI Composition、Skia Graphite 思路 | **高**：坐标轴/图例留在 DOM 保证无障碍与英文扫描；图表内部用静态层 + 动态层 + 覆盖层三分离 | P0 |
| 细粒度响应式/增量计算 | Signals/Memo、push-pull 依赖图、版本戳/脏标记、memoized selectors、Salsa/Adapton 思路 | **高**：已有 `State<int>`/`Text.Bind` 区域增量；下一步把剩余区域重建改为叶子绑定 + 版本/签名缓存 | P1 |
| 时间序列增量数据管道 | 环形缓冲、版本号/仅追加尾部、缓存 extrema、切片视图；M4/MinMax/LTTB 降采样 | **中高**：当前 300 点不需要重降采样；先做极值/刻度缓存与版本化失效，更高采样率/窗口扩展时启用 MinMax/LTTB | P1 |
| 低分配 .NET 11 热路径 | `Span`/`stackalloc`/`ArrayPool`/`InlineArray`、`ISpanFormattable`/`Text.BindFormatted`、`CompositeFormat`、`SearchValues`、`TensorPrimitives` | **高**：配合 `NativeAOT` 与现有缓存策略；仅在 profiler 证实收益处使用，避免结构体复制反效果 | P1 |
| GPU 原生/实例化图表 | GPU instancing、解析抗锯齿、SDF 字形、compute shader 降采样、DXGI flip / DirectComposition | **低（当前阶段）/中（长期）**：AwAUI 现有 `DrawingSurface` 已覆盖；在大量图表/更高数据量前不引入原生互操作复杂度 | P2 |
| 跨栈 UI 重写 | Flutter Impeller、WinUI 3 Composition、Avalonia/Skia 渲染管线、Web Canvas/WebGPU（uPlot/ECharts） | **仅作参考**：不引入新框架；借鉴其“静态层缓存、直接绘制、增量失效、像素级降采样”原则 | P2（参考） |

### 3.1 明确不选

- **SkiaSharp / Win2D / 第三方图表库**：新增原生依赖/打包体积/AOT 兼容/许可与性能不可控，且 AwAUI 已有自定义绘制能力。
- **WebView2 / Canvas in Chromium**：启动延迟、内存与安全面恶化，违背单文件低内存目标。
- **立即自研 GPU 实例化/SDF 图表引擎**：当前 300 点规模下投入产出比低；先以 `DrawingSurface` 立即模式验证上限，再按数据决定是否进入 P2。
- **把所有图表都放进一个全局大 Surface**：会丢失按卡片局部失效能力，且可能破坏布局/滚动虚拟化；保持每个图表独立 `DrawingSurface` 或小批量复用表面，按实际 A/B 决定。

## 4. 目标架构

### 4.1 分层

```
数据层（已有）
  SamplingCoordinator → SnapshotStore/租约 → SnapshotView/SystemMetrics
  PerformanceHistory（NullableRing × 资源/核心/GPU/网络）
        │ 只读快照、序列切片、版本/极值
        ▼
表现数据层（增量）
  PerformancePage 骨架（结构状态：资源列表/选中资源/主题/布局）
  Live binding（文本/数值/图例/aria/title 的细粒度更新）
  区域组件（仅在结构/内容签名变化时构建）
        │ ChartDataSource（不可变视图 + Revision + ScaleProvider）
        ▼
渲染层（新）
  ChartSurface（AwAUI DrawingSurface）
   ├─ StaticLayerCache：网格/渐变/刻度/背景（按尺寸/DPI/主题/高对比缓存）
   ├─ DynamicPlotPainter：面积/折线/断点/端点（直接 DrawingContext 命令）
   └─ InteractionOverlay：悬停十字线/提示（已有 DrawingSurface，保持独立 paint-only）
```

### 4.2 关键契约

1. **数据不可变 + 版本化**：图表只读取快照/环形序列的只读值；`SeriesView` 暴露 `Revision`/`Count`/索引器；数据更新只推进版本并 `InvalidatePaint()`，不在绘制回调中修改模型或分配大对象。
2. **三层失效**：
   - 静态层：`(Width, Height, DpiScale, Dark, HighContrast, AxisMax, AxisLabelsKey)` 变化才重建；
   - 动态层：数据版本、序列引用/窗口变化才重绘；
   - 覆盖层：鼠标悬停坐标或选中索引变化才重绘。
3. **N/A 语义严格保留**：`null` 不得插值、不得连接为 0；折线/面积按段断开；真实 0 为有效点。绘制代码只消费已过滤的 `double?` 序列。
4. **无障碍不退化**：图表宿主继续提供 `AriaLabel`（如 `Loc.ChartAria(title, window)`）、语义文本/图例/坐标轴 DOM；`DrawingSurface` 仅替代图形绘制，不替代可读文本与装备/交互语义；英文扫描、高对比、减少动效与键盘/悬停行为保持一致。
5. **仅 AwAUI 现有公开能力**：绘制原语以 0.3.25 实际可用 API 为准（`FillRect`/`FillRoundRect`/`StrokeRoundRect`/`FillCircle`/`DrawLine`/`DrawPolyline`/`FillPath`/`PaintLayout`/可用渐变画笔等）；若某能力在公开 `DrawingContext` 上不可用，用分段填充/预计算渐变条带/缓存的离屏静态位图降级，不修改 AwAUI、不新增包。
6. **主线程边界**：所有 `DrawingSurface` 回调在 UI 线程；采样/历史/元数据后台线程只发布不可变快照；不在绘制回调做 I/O、锁等待或格式化大字符串。

### 4.3 复用边界

- 新增 `ChartPlotPrimitives`/`ChartSurfaceView`（位于 `WinTask.UI`，内部类型）承载：线性坐标映射、NiceMax/刻度生成、面积/折线分段路径、渐变/颜色缓存、端点标记、静态层缓存键、可复用绘制缓冲。
- 性能页先迁移；历史页主图/趋势图、进程详情 CPU 迷你图共用同一原语，避免保留两套图表行为。
- 既有 `Charts` SVG 方法保留给仍需 SVG 的场景/测试，直到所有调用点迁移并回归；不在迁移中途删除公共测试辅助。

## 5. 任务清单

> 任务按优先级与依赖分阶段执行；每个任务独立提交。预计先完成 PERF-00～04 后重新评估下一阶段顺序。

### PERF-00 基线冻结、图表专项探针与性能预算（P0，规模 S，无依赖）

- [ ] 目标：在 `3a2d2a5` 之上固定图表/性能页基线，建立可重复的图表渲染 A/B 探针与预算。
- 文件：`tests/WinTask.Performance`（新增/扩展探针入口或本地脚本协议）、`docs/wintask-0.4.0-verification.md`、`local/bench-perfpage.cs`（本地基线脚本，不入库）。
- 步骤：
  1. 记录当前 `git rev-parse HEAD`、环境（Windows 10 19045、.NET 11、AwAUI 0.3.25、32 逻辑处理器）、基线数据（`UiFrameLoop` 1.246 ms avg / 1.325 ms P95 / 222,678 B；拆出 `Refresh`、`BuildView`、UI 帧、图表相关耗时/GC 计数）。
  2. 增加本地/可复现的图表探针维度：图表数量（侧栏 6 项 + 主图 + 逻辑核可见卡/GPU 引擎卡）、窗口 60/120/300 秒、0.5/1/5 秒刷新、浅/暗/高对比、800×520/1240×800/200% DPI；记录时间、分配、GC 次数、绘制命令数/段落数。
  3. 定义阶段门禁（同机同条件预热 1 次 + 正式 N 次取 P95/平均）：不退化既有 1000 行表格/排序/跳转/平滑/启动/空闲门禁；目标为后续 PERF-02～05 提供可比较基线。
- 验收：基线数据与探针命令可复核；现有 481 测试/黄金不因探针改动变化；明确仪器不进入生产遥测（零遥测约束）。

### PERF-01 AwAUI `DrawingSurface` 能力 spike 与像素级绘制基线（P0，规模 S，依赖 PERF-00）

- [ ] 目标：验证 0.3.25 现有 API 能否复刻主图/迷你图/核心图所需全部图形能力，避免实施中途发现能力缺口。
- 文件：`local/spike-drawingsurface.cs`（或临时测试夹具）、`local/inspect-drawing.cs`（现有检查脚本，不入库）、必要 Headless 测试。
- 步骤：
  1. 用真实 `DrawingContext` 验证：圆角/矩形填充、纯色/多段线性渐变（含透明端点）、折线/多边形路径、圆点/端点高光、裁剪、矩形坐标变换、`PaintLayout` 文本、DPI 缩放、软件渲染与 headless OffscreenHost 输出像素一致性。
  2. 对比现有 SVG `Charts.Area`/`MiniChart`/`CoreChart` 在固定合成数据下的光栅输出：记录几何坐标、端点半径、渐变停靠点、断点语义；明确允许的像素差异（抗锯齿差异允许，布局/颜色/数据形状不允许漂移）。
  3. 若缺少路径渐变/裁剪能力，确定替代实现（分段矩形/多条带/离屏位图缓存/纯色分层）并验证性能；不修改 AwAUI。
- 验收：spike 通过并产出最小可行绘制 API 清单；形成主图/迷你图/核心图 3 组固定样例探针（浅/暗/高对比）；无生产代码回归；若能力不足以视觉等价，阻断 PERF-02 并记录替代方案。

### PERF-02 共享图表原语与静态层缓存（P0，规模 M，依赖 PERF-01）

- [ ] 目标：在 `WinTask.UI` 内建立 `DrawingSurface` 图表绘制基础层，供所有图表复用。
- 文件：新增 `src/WinTask.UI/ChartRenderModel.cs` / `ChartPlotPainter.cs` / `ChartStaticLayerCache.cs`（命名可按实现调整）、`ChartAreaView.cs`、`PerformancePage.cs` 调用侧。
- 步骤：
  1. `ChartPlotPainter`：输入只读序列（A/B）、`Max`、窗口、颜色、文字/格式选择器、内容矩形；输出与 SVG 相同的面积渐变、网格、折线断段、端点标记、意图相同的坐标映射；所有临时几何缓冲使用 `ArrayPool`/复用列表，不逐帧 `new List<Point>`；无 LINQ/闭包分配。
  2. 静态层缓存：按 `(Width, Height, DpiScale, Dark, HighContrast, Max, AxisLabelStyle, FontVersion)` 缓存背景/网格/渐变/刻度层；缓存有界 LRU（按图表/尺寸键，避免无限增长），主题/DPI/尺寸变化失效；与动态曲线层分离绘制。
  3. 数据与极值：`ChartSeriesView`/`ScaleProvider` 提供只读切片、窗口、最大值/刻度（资源模型 `ChartMax` 缓存结果）；绘制层只读该视图，不在绘制回调重新扫描所有点；为网络自动刻度提供稳定的 `MaxProvider`。
  4. 明确 N/A 断段与真实 0 的路径构造测试；坐标映射/相机变换不依赖 DOM 测量，使用 `DrawingSurfacePaintContext.ContentBox` 的 Rect/Scale。
- 验收：新增原语单元/Headless 绘制探针覆盖断点、0、全 N/A、极值、缩放；绘制路径不调用 `SvgDocument.Parse`/不产生每拍标记字符串；静态层命中缓存时无分配/无重新构建；现有 481 测试通过。

### PERF-03 主图 `ChartAreaView` 迁移到 DrawingSurface（P0，规模 M，依赖 PERF-02）

- [ ] 目标：性能页主图（CPU/内存/磁盘/网络/GPU/电池/NUMA 等）由 SVG 改为直接绘制，同时保留悬停覆盖层与无障碍。
- 文件：`src/WinTask.UI/ChartAreaView.cs`、`PerformancePage.cs`、`HistoryPage.cs`（如共享）、相关 Headless/GoldenShots。
- 步骤：
  1. 将 `ChartAreaView` 拆为静态背景/动态曲线绘制表面 + 现有覆盖层（`DrawingSurface` 十字线与 `PaintLayout` 提示）；`ChartAreaView` Build 不再生成 SVG 节点；布局/尺寸变化通过 ContentBox 变化触发重绘而非重建组件。
  2. `LiveRevision`/数据版本变化只调用 `InvalidatePaint()`；`MaxProvider`/窗口/颜色变更按需更新动态层；主题切换/主题 token 变化使静态层与动态层缓存失效。
  3. 保留 `Div.wt-chart-host`/`AriaLabel`/图例/坐标轴 DOM（Y 轴动态刻度文本按需绑定更新），保持现有 `wt-chart-*` 几何与悬停事件；`ChartAreaView` 对外属性兼容现有调用方。
  4. 用 PERF-00 探针与 golden 检查 800×520/960×600/1024×768/1240×800、浅/暗/高对比、hover/crosshair、电池/内存/磁盘/GPU/网络；必要时更新黄金基线并人工复核。
- 验收：主图每拍不再创建 SVG 标记/解析对象；600 进程探针 `FrameAllocated` 明显下降、`UiFrameLoop` 不回退；悬停读数与 N/A 语义等价；相关 Headless/黄金/英文扫通过。

### PERF-04 迷你图/核心图/引擎图/子图迁移（P0/P1，规模 M，依赖 PERF-02、PERF-03）

- [ ] 目标：侧栏迷你图、逻辑处理器核心图、GPU 引擎图、磁盘/电池子图全部使用共享 DrawingSurface 原语。
- 文件：`ChartAreaView.cs`（或新增 `MiniChartView`/`CoreChartView` 绘制实现）、`PerformancePage.cs`、`PerformanceHistory.cs`、`HistoryPage.cs`、`ProcessPage.cs`（详情迷你图，按共享原语评估迁移）。
- 步骤：
  1. 侧栏 `MiniChartView` 改为固定尺寸小 Surface 直接绘制；静态渐变/网格/端点样式复用；6 项资源所有迷你图不再调用 `Charts.MiniChart`；悬停/拖拽/资源排序行为不变。
  2. 逻辑核心卡片 `CoreChartView` 与 `Charts.CoreChart` 迁移；保留核心数字轮廓（`Charts.CoreIndex` 可保留静态 SVG 或随卡片静态层缓存，评估后选择无每拍分配的方案）；虚拟化滚动时只重绘可见槽位，不重建全部核心卡。
  3. GPU 引擎卡片、磁盘读写子图、电池功率图、NUMA 卡片图迁移；`ChartAreaView` 统一承载或抽共用 painter。
  4. 历史页趋势图/Sparkline 与进程详情 CPU 迷你图作为 P1 复用迁移，避免两套图表实现；先验证无行为差异再替换。
- 验收：性能页所有图表生产路径不再调用 SVG 标记生成/解析；侧栏图表数量≥5 场景分配显著下降；虚拟核滚动/GPU 引擎切换/暗色/高对比/英文扫描/黄金回归通过。

### PERF-05 剩余页面区域细粒度更新（P1，规模 M，依赖 PERF-03/04）

- [ ] 目标：去掉统计卡、额外区块、逻辑核/NUMA、GPU/蓝牙/详情等区域每拍整棵重建。
- 文件：`PerformancePage.cs`、`ChartAreaView.cs`（局部绑定 helper）、`ProcessTable` 可复用绑定模式、`AppModel.cs`（仅事件/版本接口必要时）。
- 步骤：
  1. 对 `LiveRegionHost` 建立内容签名/结构签名：只有标签结构/字段集合/状态变化时重建；纯数值变化走绑定的 `Text`（或 `Text.BindFormatted`）与图表 `InvalidatePaint`。
  2. 统计卡：把 `metrics/facts/notes` 拆为静态行结构 + 动态值选择器/可绑定槽位；CPU 利用率/频率/线程/句柄/运行时间等每拍值更新不重建行 DOM、不重排整卡；工具提示/aria 通过缓存签名更新。保持 `PerformancePage_stats_refresh_live_for_each_snapshot_and_include_seconds` 语义。
  3. 额外区块：内存四段条/图例、磁盘读写图例、GPU 内存条、电池快捷瓦片改为直接更新宽度/文本/表面重绘，不整块重建；逻辑核虚拟网格与 GPU 引擎网格仅在可见/结构变化时重建卡片，卡片内数值/核心图走叶子更新。
  4. 详情/蓝牙区域在保持动态特征的前提下只重绘变化字段；不为低频/静态硬件卡片做每拍重建。
  5. 在复杂场景若短期无法完全叶子化，保留区域组件但增加 `Signature` 跳过未变化的重建，并记录剩余重建原因。
- 验收：快照刷新不重建页面骨架与未变化区域；600 进程探针进一步降低 `FrameAllocated`/帧耗时；Headless 断言文本/图表/aria/选中/排序/资源切换全部更新正确；不增加结构重建测试中的隐藏重建。

### PERF-06 时间序列/刻度/极值数据管道（P1，规模 S/M，依赖 PERF-02）

- [ ] 目标：消除每拍重复极值扫描与不必要的切片/格式化，预留大数据量降采样扩展点。
- 文件：`src/WinTask.UI/PerformanceHistory.cs`、`AppModel.cs`、`PerformancePage.cs`、相关测试。
- 步骤：
  1. `NullableRing` 增加单调版本号/追加计数（或极值维护）并暴露只读、无分配的一致性视图；`SeriesSliceView` 继续零复制；窗口/容量变化时正确失效。
  2. 统一在资源模型/序列层计算当前窗口的 min/max/nice max（网络自适应刻度、磁盘读写、电池功率、核心/引擎图共用），避免 `BuildResources`/`BuildDiskExtras`/`BuildBatteryExtras` 各自重复扫描；结果带版本戳并在追加后增量更新。
  3. 轴刻度文本/格式化在 max/format/语言不变时缓存复用；提供 `ScaleProvider` 供动态层读取；变更时才失效。
  4. 为未来 600+ 点/更高采样频率设计接口：保留原始序列，绘制层可按像素宽度走 MinMax/LTTB 降采样（本阶段先实现契约/纯函数测试，默认不启用，除非探针证明需要）；降采样不得插值 N/A、不得改变真实 0。
- 验收：极值/刻度缓存命中时每拍无序列全扫描；流式追加/窗口过渡/N/A/真实 0 测试通过；历史/图表数据口径与 `wintask-metrics-spec.md` 一致。

### PERF-07 文本、数字格式化与字形/布局热路径（P1，规模 M，依赖 PERF-03/05）

- [ ] 目标：降低绑定文本每拍字符串分配与重复排版成本，保持 100% 文本/本地化一致。
- 文件：`PerformancePage.cs`、`ChartAreaView.cs`（`PaintLayout` 缓存）、`Loc.cs`、`WinTask.UI` 公共格式化 helper。
- 步骤：
  1. 对纯数字/百分比/字节/频率/时间等高频数值评估 `Text.BindFormatted<T>` + `ISpanFormattable` 或等价 span 格式化；复合文本拆为“数值绑定 + 静态单位/标签节点”，避免为每个数值构造完整字符串；保持 `tabular-nums`、宽度占位与 ARIA 文本完整（ARIA 可独立更新/延迟）。
  2. 图表悬停提示的 `TextLayout` 缓存按 `(文本, 样式, 语言, 缩放)` 有界 LRU 复用；避免指针移动时重复 `CreateLayout`；静态轴/图例文本布局缓存。
  3. 数字/文本格式化遵循当前文化/语言与既有 `MetricFormatter`/`Loc` 输出逐字符一致；中文/英文 golden 与英文扫描覆盖。
  4. 仅在 profiler 证明收益处使用 `SearchValues`/SIMD/`TensorPrimitives`；不为了微优化引入复杂缓存。
- 验收：性能页文本绑定热路径分配下降（探针数据）；数字格式/文化/英文/中文/无障碍文本测试全过；黄金像素无未审查变化。

### PERF-08 渲染缓存边界、失效与并发安全（P1，规模 M，依赖 PERF-02～07）

- [ ] 目标：确保静态层/动态层/覆盖层缓存与失效正确，不产生陈旧图像、内存泄漏或线程竞争。
- 文件：`ChartAreaView.cs`、新增缓存文件、`PerformancePage.cs`、测试。
- 步骤：
  1. 静态层缓存键完整覆盖尺寸、DPI、缩放、主题（浅/暗）、高对比、字体/语言、轴最大值与刻度标签、格式选择器；任何输入变化必须失效。
  2. 动态层缓存/版本覆盖序列引用/内容版本、窗口、最大刻度、可见区、数据 N/A 变化；`LiveRevision` 与序列版本必须同步，禁止用旧值重绘新层。
  3. 覆盖层只依赖悬停索引/坐标/可见数据；指针离开清空；Resize/DPI 变化重新映射坐标。
  4. 缓存全部有界（按图表/大小/条目上限的 LRU 或可数预算）；组件卸载释放 `DrawingSurface` 引用与缓存，避免把整页节点/大数组留到全局静态；无静态无限增长。
  5. 并发约束：绘制只在 UI 线程；后台采样/历史线程不直接修改 Surface；`State` 写入在 UI 线程或按现有 `PostToUi`/Reactive 语义合批。
- 验收：Headless/单元测试覆盖主题/尺寸/DPI/数据刷新/悬停/卸载失效；内存探针长跑无增长；无跨线程崩溃/错绘；现有 `PostToUi`/单写者约定不被破坏。

### PERF-09 可复用图表迁移到历史页与进程详情（P2，规模 S/M，依赖 PERF-04）

- [ ] 目标：统一项目内所有仍有每拍/每次交互 SVG 重建的图表，降低维护分叉。
- 文件：`HistoryPage.cs`、`ProcessPage.cs`、可复用 `DrawingSurface` 图表原语、GoldenShots/Headless。
- 步骤：
  1. 先量化历史页/详情页图表刷新频率、分配与耗时（受页面切换/悬停/时间范围变化影响）；若收益明确再迁移。
  2. 替换 `Charts.Area`/`Charts.Sparkline` 调用为共享 Surface 控件；保持历史比较双序列、降采样 `Downsample` 行为、时间轴/事件标记/主题/无障碍语义。
  3. 保留 `Charts.*` 供 rollback/未迁移场景与测试对比，直到全部调用方稳定切换。
- 验收：历史页加载/切范围/回放/悬停与进程详情刷新功能等价；对应黄金/Headless/英文扫描通过；不引入跨页状态缓存污染。

### PERF-10 降采样与大规模扩展（P2，规模 M，依赖 PERF-06）

- [ ] 目标：为更长历史窗口/更高采样频率提供可选降采样，不让当前 300 点场景过度设计。
- 文件：`PerformanceHistory.cs`、`ChartPlotPainter`、相关纯函数与测试。
- 步骤：
  1. 引入纯函数/无状态降采样策略（MinMax 保极值与 N/A 断点；LTTB 可选用于平滑视觉），做 100/300/600/1200/2000 点测试。
  2. 仅当窗口点数显著超过可见像素列/性能探针显示红字时通过阈值启用；默认 300 点保持原始绘制。
  3. 保持时间映射、悬停索引回查原始样本、复制/导出/历史页数据与 `wintask-metrics-spec.md` 图表口径一致；不得伪造/插值。
- 验收：降采样曲线极值/断点/真实 0 保持；绘制耗时/分配优于直接绘制阈值被证明；未启用路径不回归；仅在证据支持时合入。

### PERF-11 性能门禁、测试与视觉回归体系（P0，贯穿）

- [ ] 目标：所有优化都有可重复证据，防止性能回退或用视觉退化换速度。
- 文件：`tests/WinTask.Performance`、`tests/WinTask.UI.HeadlessTests`、`tests/WinTask.GoldenShots`、`docs/wintask-test-performance-plan.md`。
- 步骤：
  1. 为图表新增 Headless 几何/绘制探针（ContentBox、坐标映射、N/A 断段、端点位置、静态层缓存命中、无 SVG 解析调用/分配计数），避免仅凭截图判断。
  2. 将性能页探针（600 进程/多图表/不同尺寸/主题）纳入本地性能报告；若稳定可加入 `WinTask.Performance` 的可选 `--charts` 模式或文档化命令；门禁不依赖易抖动的绝对阈值作为唯一判据，结合分配量、结构构建计数、回归比例。
  3. 黄金流程：每次迁移前记录旧基线；迁移后保留 `--max-diff-pixels` 报告与差异热区，人工审查浅/暗/高对比/800×520/200% DPI/Hover；不得盲更新基线。
  4. 继续执行现有质量门禁：`dotnet build WinTask.slnx -c Release`、串行全量 `dotnet test`、`dotnet format --verify-no-changes`、`--locked-mode` restore、漏洞审计、英文扫描、AOT 发布与 `--version`/`--cli performance --json` 冒烟；记录原始数据到验证记录。
- 验收：每阶段测试全过且测试数不减少；性能 A/B 数据与黄金差异有记录；无跳过/压制警告/放宽断言；发布产物可复核。

### PERF-12 文档、ADR 与发布收口（P0，依赖 PERF-01～11 对应阶段）

- [ ] 目标：把 DrawingSurface 渲染管线决策与数据/性能契约沉淀到权威文档。
- 文件：`docs/adr/`（新增 ADR 记录 DrawingSurface 绘图、静态层缓存、序列版本/降采样契约）、`docs/wintask-architecture-design.md`、`docs/wintask-metrics-spec.md`（如口径/图表交互有变化）、`docs/wintask-0.4.0-verification.md`（新验证章节）、`docs/README.md` 索引。
- 步骤：
  1. 记录前后性能数据（同机 A/B、原始 JSON/探针日志路径不进仓库）、golden 新基线差异审查、AOT 字节/SHA 与冒烟结果。
  2. 更新文档计数/引用路径/ADR 状态，检查无漂移；只提交本任务文件；不推送/发布/合并（需单独授权）。
- 验收：文档与代码一致；决策/取舍/未验证项完整；工作区干净。

## 6. 阶段路线与优先级

| 阶段 | 范围 | 任务 | 退出条件 |
|---|---|---|---|
| 0 基线与验证 | 探针、能力 spike、基线冻结 | PERF-00、PERF-01 | 基线数据可复核；DrawingSurface API 能力清单与 3 组样例探针通过；若能力不足停止并调整方案 |
| 1 核心图表迁移 | 共享原语 + 主图 | PERF-02、PERF-03 | 主图无 SVG 解析；主图 A/B 收益明确；视觉/悬停/无障碍回归通过 |
| 2 迷你图表与页面叶子化 | 侧栏/核心/引擎/子图 + 统计卡/区域 | PERF-04、PERF-05 | 性能页生产路径不再每拍生成 SVG；`FrameAllocated` 达阶段目标；结构重建不随快照增加 |
| 3 数据与文本热路径 | 序列版本/极值/刻度、文本格式/布局 | PERF-06、PERF-07、PERF-08 | 极值/刻度缓存正确；文本分配/布局下降；缓存失效与内存测试通过 |
| 4 广度扩展与收口 | 历史页/详情迁移、可选降采样、门禁/文档 | PERF-09、PERF-10、PERF-11、PERF-12 | 全量门禁通过；性能/黄金/AOT/文档完成；未验证项明确 |

推荐先执行阶段 0～2，并在阶段 2 结束后用同一 A/B 探针判断是否继续阶段 3/4；若 DrawingSurface 在某类图表上视觉成本/实现复杂度超过收益，保留该图表 SVG 并记录缺口，不强行迁移。

## 7. 验收矩阵与量化目标

### 7.1 性能目标（相对 `3a2d2a5` 基线，同机 Release、预热后多次取平均/P95）

| 指标 | 基线（§61） | 阶段目标 | 验证方式 |
|---|---|---|---|
| 性能页 `UiFrameLoop` avg / P95（600 进程、CPU 概览） | 1.246 ms / 1.325 ms | avg ≤0.95 ms / P95 ≤1.05 ms（目标 ≥25% 改善）；理想 ≤0.85 ms | `local/bench-perfpage.cs` 多轮取中位/P95，记录 raw JSON |
| 性能页 `FrameAllocated`（600 进程） | 222,678 B | ≤110 KB（≥50% 下降）；阶段 2 优先达成 | 同上，GC.GetAllocatedBytesForCurrentThread 区间 |
| 性能页生产图表 SVG 构建/解析 | 每拍主图+迷你图+核心图 | 0 次（`Charts.Area/MiniChart/CoreChart` 不进入生产路径；仅保留未迁移/测试用途） | 代码检索 + 分配/探针计数 |
| `StructureBuildCount` | 快照刷新不变 | 快照刷新不变；悬停/滚动不触发骨架重建 | Headless 回归测试 |
| 1000 行排序 P95 / 跳转帧 P95 / 平滑帧 P95 | 3.33–3.38 / 14.36–17.12 / 2.44 ms | 排序 ≤3.5 ms、跳转 ≤16.7 ms、平滑不回退 | `WinTask.Performance --rows 1000 --iterations 10` |
| 冷/热启动、空闲 CPU/工作集、AOT 体积 | 既定门禁 + §61 AOT | 无可见回退；AOT 体积变化记录并解释 | StartupProbe/AOT 发布/性能记录 |
| 长跑内存/GC | §61 记录 | 图表 Surface/静态层缓存有界；多次刷新后无持续增长 | 探针循环 + 点采样 GC/工作集 |

> 目标为方向性门禁；如单机噪声导致抖动，以多次运行中位数与稳定回归（不退化既有门禁）为准，并在验证记录中如实记录异常轮次，不能通过放宽断言掩盖回退。

### 7.2 功能/视觉/工程门禁

- **语义**：N/A 与真实 0 严格区分；不插值、不伪造；网络/磁盘/GPU/电池/CPU/内存序列与现有指标口径逐项一致。
- **视觉**：浅色/暗色/高对比、800×520、960×600、1024×768、1240×800、200% DPI、Hover/十字线/提示、逻辑核心/NUMA/GPU 引擎/磁盘/电池子图全部检查；黄金差异逐张解释并人工确认后更新基线。
- **交互**：图表悬停坐标/读数、右键菜单、资源切换、CPU 模式切换、GPU 引擎选择/单引擎视图、侧栏拖拽、虚拟核心滚动、减少动效保持。
- **无障碍/本地化**：`aria-label`/`role`、焦点/键盘、英文扫描、中文/英文文本与 tooltip 一致。
- **工程**：481+ 测试全过（新增不删旧）、`dotnet format --verify-no-changes`、`--locked-mode`、16 项目漏洞审计、NativeAOT 零警告与冒烟、`--cli performance --json`、无新依赖/无 AwAUI 修改、零遥测。

## 8. 风险、回滚与安全边界

| 风险 | 影响 | 缓解/回滚 |
|---|---|---|
| DrawingSurface 视觉与 SVG 有亚像素/渐变/抗锯齿差异 | 黄金失败、用户感知样式变化 | PERF-01 先做固定样例像素对比；坐标/颜色/端点对齐；逐阶段新基线人工审查；允许回退单图表到旧 SVG 实现 |
| AwAUI `DrawingContext` 公开 API 缺少路径渐变/裁剪能力 | 无法直接复刻外观 | spike 先验证；使用分段渐变/离屏静态层/简化阴影降级，不修改 AwAUI、不加依赖；记录能力缺口 |
| 缓存未失效导致陈旧数据/主题/DPI 错误 | 数据/视觉不正确 | 缓存键完整覆盖输入；版本号/主题/尺寸变化强制失效；Headless/单测覆盖，含卸载清理 |
| 序列版本/极值缓存与追加/窗口切换竞态 | 图表错绘/越界 | 只在 UI 线程读取/更新或基于不可变快照与单调版本；单元测试覆盖追加/窗口/回放/切换 |
| 绘制回调分配/锁等待/跨线程操作 | UI 卡顿/崩溃 | 绘制只读预计算视图；禁止 I/O/锁/大对象；`CreateLayout` 缓存；性能探针监控 |
| 性能目标未达或某页收益低 | 复杂度上升收益不足 | 阶段门禁后重新评估；PERF-04 按图表类型分批，历史页/降采样设 P2 可选；保留旧路径可回退 |
| 黄金基线被盲更新掩盖回归 | 视觉/无障碍退化被掩盖 | 每次差异必须归类到预期像素/布局；结合 Headless 几何与无障碍断言；禁止无审查批量更新 |
| 范围膨胀/依赖引入 | 违反项目约束 | 严格遵守非目标；PR/提交只含本任务文件；新增依赖须单独 ADR + 用户授权 |

**回滚策略**：按任务/提交粒度回退；PERF-02/03 提供独立 `ChartAreaView` 迁移提交，PERF-04 按图表类型拆分提交；保留既有 `Charts.*` SVG 实现到全部迁移稳定后再评估清理；数据管道理化独立提交，可单独回退；任何门禁失败先定位根因，不回退到删测试、弱化断言、跳过检查或压制警告。

## 9. 验证命令与原始数据约定（本地、不入库）

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore
dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/chart-opt-<tag>.json
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check TestResults/golden-<baseline> --max-diff-pixels 0
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64-<tag>
```

- 本地性能页探针：`local/bench-perfpage.cs`（基线/改后各跑多轮，记录 `RefreshFromSnapshot`、`UiFrameLoop`、`FrameAllocated`、表/排序/帧 P95 与工作集）。
- 本地 Windows 源探针：`local/bench-windows.cs`；视图探针：`local/bench-view.cs`。
- 原始 JSON/日志/黄金目录写入 `artifacts/`、`TestResults/`、`local/`（按 `.gitignore` 不入库），验证记录只汇总可复核数值与路径。
- 发布后还原被 `dotnet publish` 改写的 `packages.lock.json` 并复验 `--locked-mode`；不修改或删除用户运行中的预览进程/目录。

## 10. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1.0 | 2026-12-27 | 初版：基于 `3a2d2a5` 基线与上一轮讨论，制定 DrawingSurface 直接绘制、静态层缓存、细粒度失效、序列数据管道、低分配文本热路径与验证门禁的完整分阶段方案；待按 PERF-00～PERF-12 实施 |
