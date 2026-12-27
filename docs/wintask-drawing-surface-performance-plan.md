# WinTask 高频渲染与 DrawingSurface 性能优化方案（v1.2）

> 面向性能页及同类实时图表的下一轮优化：以 AwAUI 0.3.25 现有 `DrawingSurface` 替代每拍 SVG 构建/解析，配合细粒度失效、区域叶子化、序列/文本热路径与可验证门禁。本文档定义方案与实施结果（v1.3，§10 已实施，契约见 ADR-0062）；详细执行清单见 [DrawingSurface 任务清单](wintask-drawing-surface-task-list.md)。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.3（2026-12-27，补记实施结果；v1.2 复核基准夹具覆盖与量化门禁） |
| 基线 | `main` `3a2d2a5`（工作区干净；481/481 测试；黄金 75/75；AOT 30,961,664 B） |
| 任务清单 | [wintask-drawing-surface-task-list.md](wintask-drawing-surface-task-list.md)（PERF-00～PERF-11 可勾选执行项与验收） |
| 关联 | [架构](wintask-architecture-design.md)、[指标](wintask-metrics-spec.md)、[测试与性能](wintask-test-performance-plan.md)、[深审计方案](wintask-deep-audit-optimization-plan.md)、[验证 §60～§61](wintask-0.4.0-verification.md)、[ADR-0061](adr/0061-deep-audit-ownership-executor-history-contracts.md) |
| 约束 | 不新增运行时依赖；不修改 AwAUI 源码；仅用 0.3.25 现有公开 API；无跨平台层；NativeAOT/裁剪零警告、单文件、标准权限、零遥测；不删/弱化测试、不压制警告 |

## 0. 结论与前置判定

- **方向成立**：AwAUI 0.3.25 已提供直接绘制所需全部核心能力（路径/面积/折线/圆/圆角/裁剪/线性渐变/文本/批量图元/区域失效），无需引入新依赖；SVG 每拍产生标记字符串、`SvgDocument.Parse` 与元素树 diff，直接绘制可消除这三项，并降低 GC 分配。
- **收益边界**：`DrawingSurface` 仍需执行路径构建与光栅化，不会让填充/描边成本消失；收益主要是 CPU 构建/解析/分配，不保证所有场景帧耗时等比例下降。D3D11 与软件渲染需分别验证。
- **先证伪再改造**：当前 `FrameAllocated=222,678 B` 中图表占比尚未拆分。PERF-00 必须先测出 SVG 构建/解析、图表绘制、区域重建、文本格式化的各自占比；若图表相关可消除成本占比过低或直接绘制光栅成本高于节省，则调整范围（仅迁移高占比图表或停止），不以既定目标倒推结论。
- **优质备选**：保留 SVG、仅优化剩余区域重建/文本/数据管道也是一条低风险路径；DrawingSurface 方案只有在 PERF-01 原型证明“视觉可接受 + 图表相关耗时/分配显著下降”后进入生产迁移。

## 1. 基线与瓶颈

### 1.1 已测基线（`3a2d2a5`）

| 指标 | 数值 | 来源 |
|---|---|---|
| 测试/黄金/AOT | 481/481；`golden-20261227-14` 75/75；AOT 30,961,664 B SHA-256 `dac3d530…41b3` | 验证 §61 |
| 性能页 Headless 低配夹具（600 进程，仅 CPU/内存 → 侧栏 2 项+主图；30 次） | `RefreshFromSnapshot` 0.228 ms/118,496 B；`UiFrameLoop` avg 1.246 ms、P95 1.325 ms；`FrameAllocated` 222,678 B | `local/bench-perfpage.cs` |
| 表格/排序（1000 行，10 次） | 排序 avg 0.986/P95 3.33–3.38 ms；跳转 P95 14.36–17.12 ms；平滑 P95 2.44 ms | `WinTask.Performance` |
| 既有无回归约束 | 进程页 `StructureBuildCount` 快照刷新不变；`ProcessTable` 已用 DrawingSurface；无已知新依赖 | §61 |

> **夹具覆盖修正**：`local/bench-perfpage.cs` 的 `SyntheticSource` 仅构造 `CpuSystemMetrics`（无 cores/NUMA）与 `MemorySystemMetrics`；无磁盘、网络、GPU、电池、蓝牙、NPU 数据。因此该基准只测到 2 张侧栏迷你图 + 1 张 CPU 主图 + 统计卡，**222,678 B / 1.246 ms 是低配下界**，不是真实 6+ 图表页的代表值；第 6 节目标在 PERF-00 补齐多资源夹具前均为暂定值。

### 1.2 当前成本项（已确认代码存在，占比待 PERF-00 测量）

| ID | 成本 | 位置 | 性质 |
|---|---|---|---|
| C1 | 每拍重建图表 SVG：字符串拼接→`SvgDocument.Parse`→元素树 diff | `Charts.Area`/`MiniChart`/`CoreChart` → `ChartAreaView.Build`、`PerformancePage` 多处图表构造 | 每拍主图 1 个+侧栏 5–7 个+可见核心/引擎/子图；主要可消除项 |
| C2 | 逻辑核/NUMA/GPU/蓝牙/详情/统计卡/额外区块由 `LiveRegionHost` 每拍重建节点与格式化字符串 | `PerformancePage` 区域组件、`BuildStatsCard`/`BuildSummaryStats` 等 | 独立于图表；即使不做 DrawingSurface 也应处理 |
| C3 | 高频数值 `Text.Bind(Func<string>)` 返回新字符串；提示/轴文本重复布局 | `PerformancePage.LiveText`/`LiveResourceText`、`ChartAreaView.EnsureTip` | 次级；需 profiler 确认 |
| C4 | 序列极值/刻度每拍重复扫描 | `BuildResources` 网络 max、`BuildDiskExtras`/`BuildBatteryExtras` max | 300 点量级成本小；优先级应低于 C1/C2 |
| C5 | SVG 静态部分（渐变/网格/背景）随每拍重算；含每图渐变 ID/标记字符串 | `Charts.Area`/`MiniChart`/`CoreChart` | 与 C1 合并评估，单独缓存收益有限 |
| C6 | `Charts.*` SVG 也用于历史页/进程详情 | `HistoryPage`、`ProcessPage` | 复用原语的广度机会，非性能页首要目标 |

### 1.3 已核实的 AwAUI 0.3.25 能力

通过反射确认 `AwAUI.Graphics.DrawingContext` 公开提供：
- 图元/批量：`FillRect`/`FillRects`、`FillRoundRect`/`FillRoundRects`、`FillCircle`/`FillCircles`、`DrawLine`/`DrawLines`、`DrawPolyline`、`FillArea(ReadOnlySpan<Point>, baseline, Paint, bool)`、`DrawSmoothCurve`；
- 路径：`VectorPath.FromRect/FromRoundRect/FromEllipse/Snapshot`、`FillPath`、`StrokePath`、`ClipRect`、`ClipRoundRect`、`ClipPath`；
- 画笔：`Paint`、`Stroke`、`LinearGradientBrush(Point, Point, ReadOnlySpan<GradientStop>, SpreadMode, Matrix3x2?)`、`GradientStop`、`ImageSampling`、`BoxShadow`；
- 文本：`DrawGlyphRun`/`DrawHorizontalGlyphRun`、`TextLayout.Paint`（项目既有 `DrawingContextTextExtensions.PaintLayout` 封装）；
- 状态/失效：`Save/Restore`、`Translate/Transform`、`ClipRect`、`DrawingSurfaceElement.InvalidatePaint()` 与 `InvalidatePaint(Rect)`、`LastContentBox`、`DrawingContext.FinishReusing`/`DisplayList`/`DrawDisplayList`（跨上下文复用语义需 spike 验证，不预置假设）。

结论：无需自研底层光栅器；现有 API 足以实现面积图、损失断线、渐变、端点标记与裁剪。

## 2. 方案合理性与缺陷/修正

### 2.1 预期收益与非收益

| 项目 | 预期变化 | 依据/限制 |
|---|---|---|
| SVG 字符串构造、`SvgDocument.Parse`、元素树 diff | 消除（生产路径不再调用 `Charts.*`） | 每拍每图一次；是主要目标 |
| 图表构建分配 | 大幅下降至接近固定绘制缓冲/命令分配 | 用 `ArrayPool`/复用 `Point`、`VectorPath`、`Paint/Stroke/Brush`、`TextLayout`；路径本身仍需构建 |
| 填充/描边光栅化成本 | 基本保留；软件/D3D11 渲染器仍需执行 | 直接绘制不减少像素填充；仅当避免重复静态栅格化时略降 |
| 静态背景/网格/渐变 | 复用已构建画笔/路径/文本布局；不默认缓存位图 | 若建立 `DisplayList`/离屏缓存需验证内存、生命周期与收益；小图收益低 |
| 页面区域重建/文本格式化 | 独立优化（PERF-05/07），不依赖 DrawingSurface | 需先归因；避免把全部希望押在图表上 |
| 真实窗口/Cold-start/工作集 | 预期不回退；原因：减少托管对象但新增少量绘制缓冲 | 必须有启动/工作集/长跑探针验证 |

### 2.2 原方案缺陷与本版修正

| 缺陷 | 问题 | 修正 |
|---|---|---|
| 归因缺失/夹具不足 | 原方案直接把 222 KB/1.25 ms 归因于 SVG，且夹具仅 CPU/内存，遗漏多资源图表、核心/NUMA/GPU 引擎/额外区块 | PERF-00 先扩展完整多资源夹具（磁盘/网络/GPU/电池/核心/NUMA/引擎）并归因拆解；目标随实测占比确定，不达标则停止/缩小范围 |
| 缓存过度承诺 | 假定可为每图缓存像素静态层；AwAUI 跨上下文 `DisplayList`/Framebuffer 复用未验证，可能增加内存/失效复杂度 | 先缓存可确定复用且廉价的几何/画笔/布局对象；`DisplayList`/离屏位图仅在 PERF-01 证明安全且 A/B 有收益后启用，否则放弃 |
| 目标拍脑袋 | `FrameAllocated≤110 KB` 未考虑图表占比 | 改为条件门禁：若图表可归因占比≥60%，总目标≤110 KB；否则以“消除图表相关 ≥85% 分配/构建耗时”为准并重定总目标，记录原始数据 |
| 视觉等价假设过强 | SVG 与直接绘制抗锯齿/渐变采样可能有像素差，黄金工具逐像素零容忍 | PERF-01 建立几何/数据/像素差异对比；黄金逐张审查后建新基线；禁止盲更新；Headless 几何断言兜底 |
| 文本/区域范围膨胀 | `BindFormatted`、细粒度响应式、极值、降采样与 DrawingSurface 混在一起，可能先做低收益项 | 排序按归因：C1（DrawingSurface）→ C2（区域叶子化）→ C3/C4 条件优化；C4/降采样在 300 点规模默认不启用 |
| 缺少绘制/验证细节 | 未覆盖 DPI、裁剪、悬停命中、N/A 断段、软件/GPU 渲染器差异、资源释放 | 新增契约与 PERF-01/08 验收：DPI/高对比/暗色/断段/悬停/卸载/软件+D3D11 |
| 顺序与回滚 | 假设一次迁移所有图表 | 按主图→迷你/核心→其他顺序，按提交可回滚；保留 `Charts.*` 直到全部迁移稳定；不做长期双运行时路径 |
| 数据管道过早设计 | 300 点 MinMax/LTTB 收益有限 | 降采样列为 P2 条件项；先做版本/极值缓存，若探针显示极值扫描可忽略则不实现降采样 |

### 2.3 备选方案比较

| 方案 | 优点 | 缺点 | 取舍 |
|---|---|---|---|
| A. `DrawingSurface` 直接绘制（本方案） | 复用 AwAUI 现有能力；消除 SVG 解析/diff；可细粒度重绘；无新依赖 | 需要复刻图形/悬停/DPI；光栅成本仍在 | **优先验证并采用（P0）** |
| B. 保留 SVG，仅优化区域/文本/数据 | 风险低、改动小 | C1 的每拍解析/元素树成本保留；黄金零变化 | 作为回退/并行基线；PERF-00 后若 A 收益不足则回到 B |
| C. 第三方 GPU 图表库/SkiaSharp/WebView2 | 功能成熟 | 违反依赖/AOT/单文件/内存/安全约束 | 拒绝 |
| D. 自研 GPU 实例化/SDF 图表引擎 | 理论峰值高 | 成本/风险远高于 300 点场景；维护与多渲染器一致性难 | 仅长期观察，当前不做 |

## 3. 目标架构与契约

```
Snapshot/History（不可变视图 + 版本/极值）
        │ 只读 ChartSeriesView（序列、窗口、Revision、MaxProvider）
        ▼
PerformancePage 骨架（只在结构/选中/主题/布局变化时 Build）
  ├─ 绑定叶（文本/数值/aria/title；按内容/版本更新）
  └─ ChartSurface（AwAUI DrawingSurface，每个图表独立）
       ├─ StaticGeometryCache：网格/渐变/静态轴布局/Paint/Stroke（按内容框/DPI/主题/高对比/刻度键缓存）
       ├─ DynamicPlotPainter：FillArea/DrawPolyline/FillCircle/FillPath（复用 Point/VectorPath 缓冲）
       └─ InteractionOverlay：十字线/提示（独立 DrawingSurface，保持 paint-only）
```

硬契约：
1. **单写者**：`DrawingSurface` 只在 UI 线程回调；后台只发布不可变数据与版本；不在绘制回调做 I/O/锁/大对象分配。
2. **三层失效**：静态键（`ContentBox.Width/Height`, `Scale`, `Dark`, `HighContrast`, 轴最大值/刻度/字体/语言/格式）→ 重建静态资源；动态键（序列版本/窗口/max/N/A 数据/主题）→ 重绘动态层；交互键（悬停索引/坐标）→ 仅重绘覆盖层。`InvalidatePaint(Rect)` 仅作局部优化，不替代正确性失效。
3. **语义保持**：`null` 断线不插值、真实 0 有效；hover/环比/时间标注/ARIA/键盘/右键菜单/图例/英文文案不退化；轴/图例/标题保留 DOM 文本和语义。
4. **资源释放与有界**：缓存随组件卸载释放；所有缓存有上限；`Point`/`VectorPath`/`TextLayout` 复用缓冲；不建长期全局无限缓存。
5. **仅现有 API**：不修改 AwAUI、不新增依赖；`DisplayList`/离屏缓存仅在 PERF-01 验证公开语义和收益后使用。

## 4. 先决实验与量化门禁（PERF-00/01）

- **PERF-00 归因**：先扩展合成夹具（保留 CPU/内存低配对照，新增 2 磁盘、2 网络适配器、2 GPU/多引擎、电池、16/32 逻辑核、2 NUMA 节点、蓝牙设备），在 10/600 进程、60/120/300 s 窗口、浅/暗/高对比、800×520/1240×800/200% DPI 下分别测：`Refresh`、UI 帧、SVG 构造/解析（可用不同图表数量/隐藏图表对照或内部计数器）、区域重建、文本绑定、GC 次数/分配、绘制命令数；记录 P50/P95/平均与原始 JSON（本地）。
- **PERF-01 原型**：用 `DrawingSurface` 在离屏夹具中实现固定 300 点主图 + 1 个迷你图；对比 SVG：构造/解析耗时与分配、首帧/重复重绘、软件与 D3D11 输出、像素差/几何/断段；验证 `FillArea`/`DrawPolyline`/`LinearGradientBrush`/`ClipRect`/`InvalidatePaint(Rect)` 行为。
- **进入生产迁移的闸门（需全部满足）**：
  1. 图表相关可归因成本占当前 UI 帧分配或耗时 ≥30%（否则先做 C2 区域优化，或只迁移占比最高的一类图表）；
  2. 原型相对 SVG 的图表构建/解析耗时下降 ≥70%，分配下降 ≥70%，且图表光栅绘制耗时没有抵消收益（同条件微基准下直接绘制不慢于 SVG 总成本）；
  3. 视觉差异可归类（无布局/颜色/数据形状错误），无不符合预期的交互/DPI/软件-D3D11 问题；
  4. 不新增依赖、AOT 兼容、测试可写。
- 任一闸门失败：记录数据与原因，保留 SVG 路径，仅继续 C2/C3 低风险优化，不进入大规模迁移。

## 5. 任务清单（紧凑版）

| ID | 任务 | 关键步骤 | 验收/退出条件 | 规模/依赖 |
|---|---|---|---|---|
| PERF-00 | 基线冻结+图表归因探针 | 冻结 `3a2d2a5`；拆分 C1–C5 耗时/分配/GC/绘制命令；多尺寸/主题/DPI 基线；同机同条件协议 | 原始数据可复核；明确图表占比与后续 target；不改变现有测试/黄金 | S / 无 |
| PERF-01 | DrawingSurface 能力与原型 spike | 200% DPI/裁剪/渐变/断段/圆点/文本/悬停；`DisplayList`/`InvalidatePaint(Rect)` 语义；SVG 对照几何/像素；软件与 D3D11 探针 | 4 项闸门全过；产出最小可行 API 清单与 not-do 清单；失败则停止并记录 | S-M / PERF-00 |
| PERF-02 | 共享图表原语 | `ChartSeriesView`（只读/版本/MaxProvider）；`ChartPlotPainter`（`FillArea`/`DrawPolyline`/`FillCircle`，N/A 断段，复用 `ArrayPool<Point>`/缓冲）；`ChartStyleCache`（`Paint`/`Stroke`/`LinearGradientBrush`/静态 `VectorPath`/`TextLayout`，按内容框/DPI/主题/高对比/刻度缓存，有界 LRU） | 单测覆盖 N/A/0/全空/极值/窗口；新原语不新增 `Charts.*` 调用（既有调用由 PERF-03/04 迁移）；静态缓存命中有探针数据；既有 481 测试通过 | M / PERF-01 |
| PERF-03 | 主图 `ChartAreaView` 迁移 | 拆动态图表面+现有交互覆盖层；`LiveRevision`/数据版本触发 `InvalidatePaint`；保留 DOM 轴/图例/ARIA/悬停读数；尺寸/DPI/主题失效；移除每拍 SVG 创建 | 主图无 SVG 构造/解析；A/B 分配/耗时下降；hover/暗色/高对比/800×520/英文/无障碍/黄金审查通过 | M / PERF-02 |
| PERF-04 | 迷你图/核心图/引擎图/子图迁移 | `MiniChartView`、`CoreChartView`、GPU 引擎图、磁盘/电池子图迁移；逻辑核滚动仅更新可见卡；静态数字/渐变样式复用；评估历史页/详情页共享迁移（P2） | 性能页生产图表零 SVG 解析；侧栏/多核/多引擎场景分配与耗时下降；交互/虚拟滚动/黄金审查通过 | M / PERF-02、03 |
| PERF-05 | 剩余区域叶子化与签名缓存 | 统计卡/额外区块/详情/GPU/蓝牙/核心/NUMA：静态行结构+动态值绑定；`LiveRegionHost` 加内容签名跳过未变化重建；工具提示/aria 随签名更新 | 快照刷新不重建页面骨架和未变化区域；`PerformancePage_stats_refresh...` 等全过；探针显示 C2 分配/耗时下降 | M / PERF-00、03 |
| PERF-06 | 序列版本/极值/刻度缓存 | `NullableRing` 单调版本/追加计数；资源/图表共享窗口 max/nice max 缓存；轴/格式缓存；仅当探针显示 C4 显著才保留 | 极值/刻度缓存命中无全扫描；追加/窗口/N/A/真实 0 测试全过；未显示收益则不引入复杂度 | S-M / PERF-02、条件 |
| PERF-07 | 文本/数字/布局热路径 | 评估 `Text.BindFormatted<T>`/Span 格式化+静态单位节点；`TextLayout` 缓存（提示/轴/图例）有界 LRU；保持 ARIA/中英文/文化格式 | 文本热路径分配下降；中英文/格式/无障碍/黄金测试全过；收益不足则不保留 | M / PERF-03、05、条件 |
| PERF-08 | 缓存失效/内存/并发安全 | 缓存键完整覆盖（尺寸/DPI/主题/高对比/语言/格式/刻度/版本）；卸载释放；有界预算；长跑/GC 探针；跨线程审查 | 无陈旧图像/泄漏/竞态；多尺寸/主题/DPI/刷新/悬停/卸载测试通过；内存不持续增长 | M / PERF-02～07 |
| PERF-09 | 验证门禁与发布收口 | 补充 Headless/探针/黄金对比；运行格式/锁/漏洞/AOT/英文扫描/CLI 冒烟；记录原始数据；更新 ADR/架构/验证记录/文档 | 全门禁通过；黄金差异逐张审查；AOT 体积/SHA/冒烟记录；文档一致；不推送/发布（需授权）；未验证项明列 | M / 全部 |
| PERF-10 | 降采样扩展（可选 P2） | MinMax/LTTB 纯函数、断点/极值契约；仅当窗口点数显著超过像素列且探针证实收益时启用 | 默认路径不变；极值/N/A/真实 0/悬停回查正确；无收益不启用 | S-M / PERF-06 |
| PERF-11 | 历史页/详情页复用迁移（可选 P2） | 用共享原语替换 `HistoryPage`/`ProcessPage` SVG 图表；先测收益 | 功能/视觉/无障碍等价；收益不足保持 SVG | S-M / PERF-04 |

## 6. 量化验收矩阵

| 指标 | 基线 | 门禁/目标 |
|---|---|---|
| 生产图表 SVG 标记/解析 | 每拍多图 | 迁移范围内 = 0（`Charts.*` 不进入生产路径）；代码检索+探针验证 |
| 图表相关构建分配/耗时 | 待 PERF-00 归因 | 直接绘制相对 SVG 基线：构建/解析分配与耗时下降 ≥70%（PERF-01 原型闸门） |
| 性能页 `UiFrameLoop` / `FrameAllocated`（低配夹具，600 进程） | 1.246 ms avg / 1.325 ms P95 / 222,678 B（仅 CPU/内存+主图下界） | **暂定**：PERF-00 补齐多资源夹具后重测基线；条件目标为若图表可归因分配≥60%，`FrameAllocated` 在新基线上下降 ≥50% 且帧耗时下降 ≥25%，否则消除 ≥85% 图表相关成本并重定并记录总目标；全过程不得回退 |
| 区域重建（C2） | 统计卡/额外等每拍重建 | 快照刷新不重建骨架/未变化区域；Headless `StructureBuildCount` 不变 |
| 1000 行排序/跳转/平滑 | 0.986/P95 3.33–3.38；14.36–17.12；2.44 ms | 排序 P95 ≤3.5 ms、跳转 P95 ≤16.7 ms、平滑不回退；异常轮次复测并记录 |
| 冷/热启动、空闲 CPU/工作集、AOT | §61 基线 | 无可见回退；AOT 体积/SHA 记录；长跑内存/句柄无增长 |
| 测试/门禁 | 481/481；75 黄金；格式/锁/漏洞/英文/AOT | 测试不减少不弱化；新增图表/失效/区域/性能测试；所有命令通过；黄金差异逐张人工审查并建新基线；不盲更新 |

## 7. 风险与回滚

| 风险 | 缓解/回滚 |
|---|---|
| 直接绘制视觉与 SVG 有抗锯齿/渐变差异 | PERF-01 像素/几何对比；同坐标/同渐变色标；黄金新基线逐张审查；单图表可回退 |
| 直接绘制光栅/路径构建反而更慢 | PERF-01 同条件微基准；不通过则停止；保留 SVG 作为基线；避免为缓存增加复杂度 |
| `DisplayList`/离屏位图缓存失效或内存涨 | 默认不启用，先验证公开 API 生命周期/线程；只缓存简单画笔/静态路径/TextLayout；缓存有界并卸载释放 |
| 剩余区域/文本改动引入陈旧值或无障碍回归 | 版本/签名失效单测；Headless 断言文本/ARIA/选中/资源/模式切换；黄金/英文扫描；逐项提交回滚 |
| 过度设计（300 点做降采样/SIMD） | PERF-06/10 条件触发；先看归因数据；默认关闭大序列路径 |
| 黄金被盲更新掩盖回归 | 差异按区域/像素量归类；结合几何/Headless/人工查看；禁止无审查批量更新 |

**回滚**：PERF-01 失败即终止 DrawingSurface 生产改动；PERF-02/03/04 按提交独立回退；保留 `Charts.*` 到迁移稳定；PERF-05～08 独立提交；不回退到删测试、弱化断言、跳过检查或压制警告。

## 8. 验证命令（本地、不入库原始数据）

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

本地探针：`local/bench-perfpage.cs`（页面帧/分配）、`local/bench-windows.cs`（Windows 源）、`local/bench-view.cs`（视图）；原始 JSON/日志/黄金目录写入 `artifacts/`、`TestResults/`、`local/`（不入库）；发布后还原被改写的锁文件并复验 `--locked-mode`。不终止/覆盖用户运行中的预览目录。

## 9. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1.0 | 2026-12-27 | 初版：DrawingSurface 迁移+静态层/细粒度/数据/文本/验证任务框架 |
| v1.1 | 2026-12-27 | 复核 AwAUI 0.3.25 实际 API；补充归因前置门禁与条件目标；修正静态层缓存/性能目标/视觉等价/优先级缺陷；压缩冗余文字，合并/裁剪条件任务（PERF-06/07/10/11 按归因触发） |
| v1.2 | 2026-12-27 | 发现并修正基准夹具覆盖不足（仅 CPU/内存，222 KB/1.25 ms 仅为下界）；要求 PERF-00 扩展多资源/核心/NUMA/GPU 夹具后重测与归因；量化目标标记暂定；链接独立任务清单 |
| v1.3 | 2026-12-27 | 补记实施结果（§10）：PERF-00 完整夹具基线、PERF-01 四闸门、PERF-02～05 迁移与增量区域缓存（含详情逐字段绑定）、死代码清理、PERF-06/07/10/11 条件评估与进程详情迷你图迁移、487 测试/新黄金 `golden-20261227-16`/AOT 31,089,664 B/A-B 数据；契约见 ADR-0062；历史页与 D3D11/实机环境为记录残余 |

## 10. 实施结果（2026-12-27，v1.3）

> 本节记录已执行的 PERF-00～PERF-11 结果；原始 JSON/日志与探针保存在本地 `artifacts/perf/`、`local/`（不入库）。契约见 [ADR-0062](adr/0062-drawingsurface-charts-and-incremental-region-cache.md)，完整验证见 [0.4.0 验证记录 §62](wintask-0.4.0-verification.md)。

### 10.1 PERF-00 完整夹具与归因

环境：Windows 10 19045 x64（32 逻辑处理器、约 31.3 GiB 可见内存）、.NET 11.0.1、AwAUI 0.3.25、Release。扩展 `local/bench-perfpage-full.cs`：2 磁盘、2 网卡（含 Wi-Fi）、2 GPU（4+2 引擎）、电池、32 逻辑核、2 NUMA、蓝牙 3 设备；序列含真实 0、null 断点与连续值；支持 10/600 进程、60/120/300 s 窗口、浅/暗/高对比、800×520/1240×800/200% DPI、CPU/内存/磁盘/网络/GPU/电池/逻辑核/NUMA/详情/蓝牙页面。

- 完整 CPU 概览（600 进程、300 点、浅色 1240×800）：`RefreshFromSnapshot` 0.518 ms / 7,822 B；`BuildResources` 0.057 ms / 3,530 B；UI 帧 **13.303 ms / 2,524,774 B**（P95 16.837 ms / 2,610,192 B）；元素 1 主图 + 9 迷你图 + 1 覆盖层。
- 低配对照（仅 CPU/内存、300 点）：UI 帧 3.312 ms / 636,928 B；原低配 60 点下界 2.10–3.31 ms / 0.29–0.64 MB。完整夹具多出的 7 迷你图与核心/区域使成本上升至 ~2.5 MB/帧。
- 单图 SVG 构建+解析（反射同源调用）：`Area` 0.651 ms / 197 KB、`AreaTwoSeries` 1.152 ms / 369 KB、`MiniChart` 1.064 ms / 335 KB、`CoreChart` 0.539 ms / 185 KB、`CoreIndex` 0.037 ms / 15.6 KB。
- 归因：图表 SVG 构建/解析占完整页 UI 帧分配约 90%，远超闸门 1（≥30%）；C4 极值/刻度扫描 0.057 ms/3.5 KB 可忽略；决定进入阶段 1。

### 10.2 PERF-01 能力与原型闸门

`local/spike-drawingsurface.cs`（报告 `artifacts/perf/spike/spike-report.json`）：

- 行为：挂载 1 次 Draw；空闲帧不重绘；`InvalidatePaint()` 触发重绘；`InvalidatePaint(Rect)` 仅触发整面重绘（命令字节 10→10），不作为局部绘制依赖；`AlwaysRepaint` 未产生额外帧收益；`DisplayList`/`FinishReusing` 列为 not-do。
- 微基准（300 点、620×180）：DrawingSurface 帧 0.077 ms / 8.6 KB（回调 0.048 ms / 0.6 KB）vs SVG 帧 0.896 ms / 243 KB（−91.4% / −96.5%）；直接绘制总成本低于 SVG 总成本。
- 像素：1x changed 4,956/111,600、max channel diff 2；2x（1240×360）changed 6,091/446,400、max diff 5；无 >8 像素；N/A 断段、真实 0、单点、裁剪与渐变形状一致；文本 `PaintLayout` 在 100%/200% 的墨迹边界约 2×（9,12–73,19 → 19,24–147,39）。
- 四闸门：①图表占比 ~90% ≥30%；②耗时/分配降幅 ≥70% 且总成本不增；③视觉无布局/颜色/数据形状错误（差异限于抗锯齿/采样，D3D11 实机见未验证项）；④无新依赖、AOT 兼容、可自动化测试。全部满足，进入生产迁移。

### 10.3 PERF-02～05 实施与 A/B

- PERF-02：新增 `ChartSeriesView`/`ChartPlotPainter`（`FillArea`/`DrawPolyline`/`DrawEllipse`/`LinearGradientBrush`，复用 `Point` 缓冲、N/A 断段、真实 0、单点/端点）与 `ChartStyleCache`（area 12 / core 6 / text 24 有界 LRU，卸载清空）。
- PERF-03/04：`ChartAreaView`、`MiniChartView`、`CoreChartView` 迁移 DrawingSurface 并缓存节点，修订时 `InvalidatePaint()`；`CoreIndexView` 静态缓存空心数字；性能页生产动态图表不再调用 `Charts.Area/MiniChart/CoreChart` 或每拍解析 SVG（历史/进程页仍用 `Charts.*`）。
- PERF-05：`LiveRegionHost` 增加签名缓存与 Refresh；统计卡、逻辑核/NUMA 卡、GPU 概览/引擎卡、内存/磁盘/电池额外区块、蓝牙概览组件化/绑定/结构签名；详情区域 `DetailView` 静态卡片结构 + `Text.Bind` 字段绑定（资源/硬件/SmartHex/敏感显示/GPU 引擎结构键缓存，CPU 频率 aria 与 IPv6 title 按修订刷新，`PerformancePage_detail_region_refreshes_bound_fields_without_rebuilding_dom` 覆盖）；动态 `aria-label`/`title` 随值更新。性能页旧的未调用内联构建器已清理。
- 同机同条件 A/B（`local/bench-perfpage-full.cs`，600 进程、300 s、浅色 1240×800，5 次正式 + 1 预热；本地 `artifacts/perf/perf00-*` 与 `perf-final-*`）：

| 场景 | UI 帧 avg ms（前→后） | UI 帧 avg B（前→后） | 耗时/分配降幅 |
|---|---|---|---|
| 完整 CPU 概览 | 13.303→4.357 | 2,524,774→306,000 | −67.3% / −87.9% |
| 完整内存概览 | 10.620→4.123 | 2,589,664→297,765 | −61.2% / −88.5% |
| 完整磁盘概览 | 12.492→4.475 | 2,807,862→316,602 | −64.2% / −88.7% |
| 完整网络概览 | 12.677→4.295 | 2,836,464→316,528 | −66.1% / −88.8% |
| 完整 GPU 概览 | 17.754→6.659 | 3,574,266→500,395 | −62.5% / −86.0% |
| 完整电池概览 | 11.401→4.741 | 2,810,453→328,470 | −58.4% / −88.3% |
| 逻辑处理器（32 核） | 34.310→8.552 | 9,467,792→805,163 | −75.1% / −91.5% |
| NUMA | 13.578→4.076 | 2,634,622→301,603 | −70.0% / −88.6% |
| 详情 | 10.915→3.034 | 2,373,416→277,397 | −72.2% / −88.3% |
| 蓝牙 | 11.999→4.205 | 2,379,298→273,669 | −65.0% / −88.5% |
| 低配（仅 CPU/内存） | 3.312→1.270 | 636,928→91,078 | −61.7% / −85.7% |

条件矩阵（10 进程、60/120 s、暗色、高对比、800×520、200% DPI、16 核）耗时降幅 57.2%–73.8%、分配降幅 81.7%–89.8%，均达标且无回退。

### 10.4 条件任务与残余

- PERF-06（条件）：C4 归因 0.057 ms/3.5 KB 可忽略；不引入 `NullableRing` 版本/极值缓存（各区块使用轻量窗口极值提供器）。
- PERF-07（条件）：提示 `TextLayout` 进入 `ChartStyleCache`；`Text.BindFormatted<T>` 未采用（单位/缺失/文化/本地化语义风险且未归因到显著收益）。
- PERF-10（P2）：300 点/像素列规模无瓶颈，不启用 MinMax/LTTB 降采样。
- PERF-11（P2）：`ProcessPage` 详情打开时随每拍快照重建，其 CPU 迷你图已改用共享 `StaticChartAreaView`（DrawingSurface，无悬停覆盖层）；历史页刷新按需且 10 秒节流，收益不足，保留 `Charts.*` SVG。
- 残余：真实 D3D11 窗口与 200% DPI 实机人工核对、Win11 实机与 7 天 soak 未验证；历史页 SVG 与降采样按条件任务保留现状。
- 详情字段绑定补充 A/B（600 进程、300 s、浅色 1240×800，5/1）：UI 帧分配 277,397→270,077 B（−2.6%，P95 389,048→379,736 B），详情 DOM 根元素跨快照刷新保持同一实例，CPU 频率字段/aria 实时刷新。
- PERF-09 验证摘要：487 测试全部通过（+6，含图表原语/像素/缓存/区域缓存/详情绑定断言）、`dotnet format --verify-no-changes`、`--locked-mode`、漏洞审计、英文扫描通过；最终黄金 `TestResults/golden-20261227-16`（75 张，自检逐像素一致；相对 -15 仅 `detail-sheet-1240x800.png` 进程详情 CPU 迷你图 456 像素抗锯齿差，相对 -14 为 24 张性能图表抗锯齿/采样差 + 上述详情图）；AOT `artifacts/publish/win-x64-final/WinTask.exe` 31,089,664 B（较初版 DrawingSurface 发布减少 20,480 B）SHA-256 `a61085002c764db5062f6fc543955527354894bbc8718bc0f1bd586b6b8d23c8`，`--version`/`--cli performance --json` 冒烟通过；1000 行排序复测 avg 0.969–0.978 ms / P95 3.328–3.348 ms、跳转 P95 15.56–15.60 ms、平滑 2.32–2.44 ms（首次异常 3.559 ms 复测恢复）。
