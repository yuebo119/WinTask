# WinTask DrawingSurface 与高频渲染性能优化任务清单（v1.0）

> 执行清单，配套 [高频渲染与 DrawingSurface 性能优化方案](wintask-drawing-surface-performance-plan.md) v1.2。状态：`- [ ]` 待办、`- [~]` 进行中/部分完成、`- [x]` 已完成（附证据）、`- [!]` 阻断。所有代码基线为 `3a2d2a5`，文档修订见 `c88f154`、`f46af13`。
>
> **实施结果（2026-12-27）**：PERF-00～PERF-11 已全部执行并收口；动态图表迁移、共享原语、增量区域缓存（含详情逐字段绑定）、缓存/失效测试、新黄金基线与 AOT 全部完成，性能页旧的未调用内联构建器已清理。同机 A/B：CPU 概览帧 13.303→4.357 ms / 2,524,774→306,000 B（−67.3%/−87.9%），核心页 34.310→8.552 ms / 9,467,792→805,163 B（−75.1%/−91.5%），GPU 页 17.754→6.659 ms / 3,574,266→500,395 B（−62.5%/−86.0%）；481→487 测试（+6，现 487/487）、新黄金 `golden-20261227-16`（75 张）、AOT 31,089,664 B SHA-256 `a6108500…23c8`。实现契约见 ADR-0062，验证与残余见 `wintask-0.4.0-verification.md` §62；PERF-11 已迁移进程详情 CPU 迷你图，历史页按需/节流刷新保留 SVG；PERF-06/07/10 按条件评估并记录结论（跳过或仅保留文本布局缓存）。

| 项目 | 内容 |
|---|---|
| 代码基线 | `main` `3a2d2a5`（481/481 测试；黄金 `golden-20261227-14` 75/75；AOT 30,961,664 B） |
| 约束 | 不新增运行时依赖；不改 AwAUI 源码；仅用 AwAUI 0.3.25 公开 API；NativeAOT/裁剪零警告；单文件；标准权限；零遥测；不删/弱化测试、不压制警告 |
| 推进原则 | 先归因与原型（阶段 0），过闸门后再迁移；每任务独立验证/提交；条件任务无收益即记录并跳过 |

## 0. 阶段、依赖与闸门

| 阶段 | 任务 | 进入/退出条件 |
|---|---|---|
| 阶段 0：基线/原型 | PERF-00、PERF-01 | 扩展多资源夹具并完成归因；DrawingSurface 原型通过 4 项闸门；否则停止或缩小范围 |
| 阶段 1：核心图表 | PERF-02、PERF-03、PERF-04（先主图，再迷你/核心/子图） | 生产目标图表零 SVG 构建/解析；A/B 改善；视觉/交互/无障碍通过 |
| 阶段 2：区域与热路径 | PERF-05、PERF-08、PERF-09；PERF-06/07 仅在 PERF-00 显示显著收益时执行 | C2 区域重建/分配下降；缓存失效与内存安全；全门禁与文档收口 |
| 阶段 3：可选扩展 | PERF-10、PERF-11 | 仅在探针证明有收益且不增加复杂度时执行，否则记录跳过 |

依赖：`PERF-00 → PERF-01 → PERF-02 → {PERF-03, PERF-04} → PERF-05 → PERF-08 → PERF-09`；`PERF-06/07` 依赖 `PERF-02/03/05` 且受 PERF-00 数据约束；`PERF-10` 依赖 `PERF-06`；`PERF-11` 依赖 `PERF-04`。

**PERF-01 四项硬闸门（全部满足才进入阶段 1）**：
1. 完整多资源夹具上，图表相关可归因成本占性能页 UI 帧分配或耗时 ≥30%；否则先做 C2 区域优化或缩至占比最高图表。
2. 原型相对 SVG：图表构建/解析耗时下降 ≥70%、分配下降 ≥70%；直接绘制总成本（含光栅/命令回放）不高于 SVG 总成本。
3. 视觉无布局/颜色/数据形状错误；DPI/裁剪/断段/悬停/软件与 D3D11 对照通过或差异可解释并被接受。
4. 不新增依赖、AOT 兼容、可写自动化测试。

## 1. 任务明细

### PERF-00 基线冻结、完整夹具与成本归因（P0，规模 S，无依赖）

- [x] 记录环境（Windows 10 19045 x64、.NET 11、AwAUI 0.3.25、逻辑处理器/内存、Release 配置）与基线命令结果；确认无旧产物复用。
- [x] 扩展性能页探针夹具（`local/bench-perfpage.cs`，保持不入库）：
  - [x] 保留现有 CPU/内存低配模式作对照；
  - [x] 新增完整资源模式：2 磁盘、2 网络适配器、2 GPU（含 4 引擎/多显存数据）、电池、16/32 逻辑核、2 NUMA 节点、蓝牙设备；序列含真实 0、null/N/A 与连续值；
  - [x] 支持参数：进程数（10/600）、窗口（60/120/300 s）、主题（浅/暗/高对比）、尺寸（800×520/1240×800/200% DPI）、资源/页面模式切换（CPU 概览/内存/磁盘/网络/GPU/电池/逻辑核/NUMA/详情）。
- [x] 归因测量：在固定条件下分别记录 `RefreshFromSnapshot`、UI 帧耗时/分配、图表数/构建次数、区域组件重建、文本绑定、GC 次数/分配、Draw 命令/段落；用“完整页 vs 低配页 vs 隐藏图表/区域”差分估算 C1–C5 占比；至少 1 次预热 + 多次正式运行，记录平均/P50/P95 与原始 JSON（`artifacts/perf/`、本地）。
- [x] 更新基线记录：把低配下界（222,678 B / 1.246 ms）与完整夹具基线并列写入方案/验证草稿；计算 PERF-01 闸门 1，给出继续/缩小/停止决定。
- **验收**：夹具确定性可复现；归因覆盖各成本项；无生产代码行为变化；现有 481 测试/黄金不因探针变动失败。
- **回滚**：探针为本地/测试辅助，不影响生产。

### PERF-01 DrawingSurface 能力与原型 spike（P0，规模 S-M，依赖 PERF-00）

- [x] 用 `local/spike-drawingsurface.cs`（或 Headless 临时夹具）验证 AwAUI 0.3.25 公开能力：
  - [x] `FillArea`、`DrawPolyline`/`DrawLines`、`FillPath`/`StrokePath`、`FillCircle`、`LinearGradientBrush`/`GradientStop`、`ClipRect`/`ClipPath`、`Save/Restore`/`Transform`；
  - [x] 文本：`TextLayout.Paint`/`DrawingContextTextExtensions.PaintLayout`（项目现有）；`TextLayout` 缓存复用与缩放；`PaintLayout` 在 100%/200% DPI 的坐标一致性；
  - [x] `InvalidatePaint()` 与 `InvalidatePaint(Rect)` 的脏区语义、重绘次数、坐标空间；验证失败不依赖脏区正确性；
  - [x] `FinishReusing`/`DisplayList`/`DrawDisplayList` 跨上下文复用、生命周期、内存成本（不可用/无收益则明确 not-do）。
- [x] 原型实现：固定 300 点主图（面积渐变+网格+折线断段+端点）与 1 个迷你图，数据与现有 `Charts.Area`/`MiniChart` 相同；同一 `OffscreenHost` 下对照几何/像素/断段/悬停映射。
- [x] 微基准：SVG 构建/解析 vs DrawingSurface 构建/绘制；分别测首帧与连续重绘；测分配、耗时、命令数、GC；记录软件与 D3D11 探针结果（真实窗口探针注意不覆盖用户预览目录）。
- [x] 输出：能力清单 + not-do 清单 + 闸门 1–4 结论；不通过则填写失败数据并停止生产迁移，仅保留阶段 2 低风险项。
- **验收**：闸门全过；原型可复现且包含 200% DPI、N/A 断段、真实 0；AOT/无新依赖确认。
- **回滚**：原型代码仅本地/测试，不进入生产。

### PERF-02 共享图表原语与样式缓存（P0，规模 M，依赖 PERF-01）

- [x] 新增内部 `ChartSeriesView`（只读序列/窗口/版本/最大值提供器；无每拍复制）与 `ChartPlotPainter`（建议文件 `src/WinTask.UI/ChartPlotPainter.cs`）：
  - [x] 坐标映射、`FillArea`/`DrawPolyline`/`FillCircle`/`FillPath`、N/A 断段（不连接）、真实 0、全空/单点/极值；
  - [x] 复用 `Point`/`VectorPath`/段缓冲（`ArrayPool` 或组件内固定缓冲），无逐帧 `List`/闭包/LINQ 分配。
- [x] `ChartStyleCache`（建议 `ChartStyleCache.cs`）：缓存 `Paint`/`Stroke`/`LinearGradientBrush`/静态 `VectorPath`/`TextLayout`/轴刻度；缓存键含 `ContentBox` 宽高、DPI/Scale、Dark、HighContrast、语言、轴 max/刻度/格式、字体版本；LRU 有上限，组件卸载清理。
- [x] 明确不默认启用 `DisplayList`/离屏位图缓存；只有 PERF-01 验证安全且有收益时才加入并设键/失效/预算。
- [x] 单测/Headless：N/A 分段、0、极值、窗口变化、空数据、断线坐标；缓存键变化失效；工厂/原语测试不依赖真实窗口。
- **验收**：原语测试通过；新代码不调用 `Charts.*`；无逐拍 `SvgDocument`/临时大数组；既有 481 测试通过；风格/分析器零警告。
- **回滚**：原语为新增内部代码，删除/不接入不影响现有页面。

### PERF-03 主图 `ChartAreaView` 迁移（P0，规模 M，依赖 PERF-02）

- [x] 重构 `ChartAreaView`：主绘图区改为 `DrawingSurface`（或内部 `ChartSurfaceView`），保留现有独立交互覆盖层 `DrawingSurface`（十字线/`PaintLayout` 提示）；删除主图 SVG 节点生成路径（`Charts.Area` 不再由性能页调用）。
- [x] 数据/版本/尺寸/主题/DPI/格式变化触发准确 `InvalidatePaint`；内容框变化只重排/重绘不重建页面骨架；`MaxProvider` 动态刻度与轴文本同步更新；不持有过期序列引用。
- [x] 保留 `.wt-chart-host`/`.wt-chart-plot`/aria/图例/坐标轴/右键菜单/事件行为；悬停坐标映射与值/时间提示与旧版一致；减少动效/暗色/高对比/200% DPI 正常。
- [x] 验证：主图相关 Headless/绘制探针、hover/键盘/右键测试；check 黄金并逐张审查差异（浅/暗/高对比/800×520/200% DPI）；记录主图 A/B 构建分配/耗时与帧数据。
- **验收**：主图生产路径零 SVG 构建/解析；A/B 有明确收益且无回退；视觉/无障碍/黄金新基线人工确认；481+ 测试通过。
- **回滚**：`ChartAreaView` 迁移独立提交，可单独 revert 回 SVG；保留 `Charts.Area`。

### PERF-04 迷你图/核心图/引擎图/子图迁移（P0/P1，规模 M，依赖 PERF-02、PERF-03）

- [x] `MiniChartView`/侧栏图表迁移为 `DrawingSurface`；静态渐变/网格/端点样式复用；6+ 资源同时刷新与网络自动刻度验证。
- [x] `CoreChartView`/`Charts.CoreChart` 迁移；逻辑核卡虚拟网格只重绘可见槽位；`Charts.CoreIndex` 保持静态/缓存方案，避免每拍重建。
- [x] GPU 引擎卡片图、磁盘读写子图、电池功率图、NUMA 卡片图迁移；单/多引擎视图、GPU 资源切换验证。
- [x] 历史页 `Charts.Area`/`Sparkline`、`ProcessPage` 详情 CPU 迷你图先测收益；若迁移归入 PERF-11，不阻塞性能页。
- [x] 测试：侧栏拖拽/资源切换/悬停、核心滚动、GPU 菜单/单引擎、磁盘/电池/NUMA 数据/暗色/高对比/英文/黄金逐张审查；记录多图表 A/B。
- **验收**：性能页生产图表不再调用 `Charts.*`（SVG）；多资源/核心/引擎场景分配与耗时明显下降；全部交互/视觉/无障碍回归通过。
- **回滚**：按图表类型/提交拆分，可回退任一子项；保留 SVG 实现至稳定。

### PERF-05 剩余页面区域叶子化与签名缓存（P1，规模 M，依赖 PERF-00、PERF-03）

- [x] 统计卡：`BuildStatsCard`/`BuildSummaryStats` 静态行结构 + 动态值绑定/更新；数值/频率/线程/句柄/运行时间等刷新不重建行 DOM；工具提示/aria 按签名更新；保留资源类型切换/网络字段/内存四段等结构变化重建。
- [x] 额外区块：内存四段条（宽度/图例）、磁盘读写图例、GPU 内存条、电池快捷瓦片、GPU/蓝牙/详情动态字段改为局部更新或签名跳过；不每拍重建整块。（内存/磁盘/电池额外区块、GPU 概览/引擎与蓝牙已组件化/签名缓存；详情区域已改为 DetailView 逐字段绑定 + 结构键缓存，见新增测试 `PerformancePage_detail_region_refreshes_bound_fields_without_rebuilding_dom`）
- [x] 逻辑核/NUMA/GPU 引擎网格：只在结构/可见范围变化时重建卡片，卡片内数值与 `DrawingSurface` 独立更新；虚拟滚动处理与现有行为一致。
- [x] 为 `LiveRegionHost` 增加签名/条件重建能力：输入未变返回缓存节点/跳过重建；签名覆盖资源/主题/UI 模式/结构字段。
- [x] 验证：现有 `PerformancePage_stats_refresh_live_for_each_snapshot_and_include_seconds`、内存组合、CPU 模式、GPU/蓝牙/详情测试；新增签名单测与 `StructureBuildCount` 断言；A/B 记录 C2 下降。
- **验收**：快照刷新不重建骨架和未变化区域；动态文本/aria/图表全部更新；C2 分配/耗时下降；无视觉/交互回归。
- **回滚**：区域按类型/提交回退；保留原 `LiveRegionHost` 重建路径作为回退。

### PERF-06 序列版本、极值与刻度缓存（P1/P2 条件，规模 S-M，依赖 PERF-02、PERF-03）

- [x] 先看 PERF-00 的 C4 占比：若极值扫描/刻度可忽略，记录数据并跳过实现，避免过度设计。（PERF-00：`BuildResources` 0.057 ms / 3.5 KB；全序列扫描可忽略，验证后跳过 `NullableRing` 版本/极值缓存；仅在额外区块/GPU 展示层保留轻量 `TailMax`/`DiskIoMax` 窗口极值提供器）
- [x] `NullableRing` 增加单调版本/追加计数（必要时窗口极值缓存）；资源模型/图表共享窗口 max/nice max；轴刻度/格式按版本/键缓存；`SeriesSliceView` 保持零复制。
- [x] 测试：追加/窗口滚动/容量切换/N/A/真实 0/极值边界/无数据；缓存命中不扫描全序列；历史/导出/图表口径一致。
- **验收**：C4 有可测收益才合入；无陈旧 max/窗口错误；测试通过。
- **回滚**：独立提交回退；不改变原始序列/历史数据。

### PERF-07 文本、数字格式化与布局热路径（P1/P2 条件，规模 M，依赖 PERF-03、PERF-05）

- [x] 先测文本/格式化分配与布局占比；仅对显著项改造。（评估结论：提示 `TextLayout` 已纳入 `ChartStyleCache` 24 项有界 LRU；`Text.BindFormatted<T>`/静态单位节点未采用——现有 `MetricFormatter` 负责单位/缺失/文化/本地化，逐项改写语义风险高且未归因到显著收益）
- [x] 评估 `Text.BindFormatted<T>`/`ISpanFormattable` + 静态单位节点；复合文本保持宽度/对齐/占位，ARIA 独立更新且不滞后错误；中英文与文化格式逐字符一致。
- [x] `ChartAreaView` 提示与静态轴/图例 `TextLayout` 缓存按 `(文本, 样式, 语言, 缩放)` 有界 LRU；指针移动不重复创建布局；卸载清理。
- [x] 验证：数值/单位/百分比/频率/字节/时间格式测试；中文/英文/高对比/黄金；分配探针下降。
- **验收**：有明确分配/耗时收益；无文本漂移/无障碍回归；否则不保留复杂缓存。
- **回滚**：按绑定/布局缓存子项回退。

### PERF-08 缓存失效、生命周期与并发安全（P1，规模 M，依赖 PERF-02～07）

- [x] 审查所有图表/区域缓存键：尺寸、DPI、主题、高对比、语言、字体、轴 max/刻度、格式、数据版本、窗口、资源选择；任一变化必须失效。
- [x] 组件卸载/页面切换释放 Surface 引用、`TextLayout`/画笔/路径/缓冲；缓存有界（LRU/容量上限），无全局无界静态表；不在后台线程修改 UI 对象。
- [x] 测试：多尺寸/主题/DPI/数据刷新/悬停/卸载/切换页面；长跑多轮刷新后 GC/工作集/句柄无增长；无脏区残留（若使用 `InvalidatePaint(Rect)`）。
- **验收**：失效/释放/并发测试通过；长跑无增长；`InvalidatePaint(Rect)` 若语义不符合则不启用。
- **回滚**：缓存/脏区优化可独立关闭（不改变功能路径）。

### PERF-09 验证门禁、性能对比与文档收口（P0，规模 M，依赖对应实施任务）

- [x] 新增/更新 Headless/绘制探针测试覆盖：N/A 断段、真实 0、极值、悬停映射、主题/DPI/尺寸、缓存失效、区域叶子更新、`StructureBuildCount` 不变。
- [x] 黄金流程：迁移前后基线与差异报告；逐张人工检查受影响图（浅/暗/高对比/800×520/960×600/1024×768/1240×800/200%/hover/逻辑核/NUMA/GPU 引擎/磁盘/电池子图）；差异归类后建立新基线，禁止盲更新。
- [x] 运行完整门禁：`dotnet build -c Release`、串行全量 `dotnet test`、`dotnet format --verify-no-changes`、`dotnet restore --locked-mode`、漏洞审计、英文扫描、AOT 发布与 `--version`/`--cli performance --json` 冒烟、本地 `WinTask.Performance` 1000 行探针、性能页多资源 A/B、启动/空闲/内存探针。
- [x] 文档：ADR（DrawingSurface 渲染/静态缓存/数据版本契约，如涉及长期决策）、`wintask-architecture-design.md`、`wintask-metrics-spec.md`（若交互/口径说明变化）、`wintask-0.4.0-verification.md` 新章节；更新方案任务状态与变更记录。
- [x] 记录原始数据路径、命令、测试计数、AOT 字节/SHA、黄金新旧基线与未验证项；还原发布改写的锁文件并复验；只提交本任务文件；不推送/不发布。
- **验收**：全部门禁通过；无删/弱化测试或压制警告；性能/视觉/文档证据完整；工作区干净。
- **回滚**：按提交回退；失败门禁先定位根因。

### PERF-10 降采样扩展 MinMax/LTTB（P2 可选，规模 S-M，依赖 PERF-06）

- [x] 仅当窗口点数显著超过可见像素列或探针显示绘制瓶颈时启动；否则在任务中记录“不启用”及数据。（结论：窗口上限 300 点/像素列约 600–1200，绘制瓶颈已随 DrawingSurface 迁移消除，C4 可忽略；不启用 MinMax/LTTB，保持原始绘制）
- [x] 纯函数/测试：MinMax 保极值/断点，LTTB 可选；N/A 不插值、真实 0 保持；悬停回查原始索引；原始数据/导出/历史不受影响。
- [x] 在阈值启用前后做 A/B；默认 300 点保持原始绘制。
- **验收**：有可复核收益才默认启用；契约测试全过；否则不修改生产绘制路径。

### PERF-11 历史页/详情页图表共享迁移（P2 可选，规模 S-M，依赖 PERF-04）

- [x] 先测 `HistoryPage`（主趋势图/Sparkline/比较图）与 `ProcessPage` 详情 CPU 迷你图的分配/耗时；收益不足则跳过并记录。（结论：`ProcessPage` 详情打开时随每拍快照重建，已用 `StaticChartAreaView`（DrawingSurface）迁移 CPU 迷你图；`HistoryPage` 刷新按需且 10 秒节流，收益不足，保留 `Charts.*` SVG）
- [x] 收益明确时用共享 DrawingSurface 原语替换对应 `Charts.*` 调用；保持历史范围/比较/回放/事件标记/主题/无障碍语义。
- [x] 黄金/Headless/英文扫描通过；不引入跨页面状态缓存污染。
- **验收**：收益有数据且功能/视觉等价；否则保留 SVG。

## 2. 阶段提交与收口约定

- 每个 PERF 任务（或 PERF-04 每类图表）独立提交，信息格式 `优化：<真实改动>`（全角冒号、无范围括号），只含本任务文件；文档与验证同任务收口时按逻辑单元聚合。
- 先验证行为等价，再比较性能；任何性能结论附同机同条件原始数据与平均/P50/P95。
- 条件任务（PERF-06/07/10/11）允许“验证后跳过”，但必须在清单勾选并写明数据与原因，不能默认声称完成。
- 不删测试、不弱化断言、不跳过测试、不压制分析器/AOT 警告、不新增运行时依赖、不修改 AwAUI 源码。
- 完成定义：功能/视觉/无障碍等价 + 新增与全量回归通过 + 同机 A/B 证据 + 格式/锁文件/漏洞审计/AOT/英文扫描/黄金审查通过 + 文档/ADR/验证记录更新；未验证项明确记录。
