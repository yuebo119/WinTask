# ADR-0010：列式 SoA 快照与自绘 ProcessTable

- 状态：已实施（2026-12-21）；跳转滚动、UI tick 与热启动达标，空闲工作集仍未达 G-01，0.1.0 不发布
- 日期：2026-12-21
- 关联：ADR-0004、ADR-0008、ADR-0011、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`、`src/WinTask.Domain/Snapshot.cs`、`src/WinTask.UI/ProcessTable.cs`

## 背景

ADR-0008 实测确认：当前 `ItemsRepeater` 元素树在 1000 行远距跳转时 P95 约 55–71 ms，其中 layout 约 24–28 ms、paint 约 9–10 ms、其余为协调/样式；即使只做行复用也不足以达到 ≤16.7 ms。快照与视图仍是 AoS（`ProcessRow[]`），每次采样与刷新都会分配/复制行对象数组，UI tick 约 11–17 ms，空闲工作集约 120–125 MB（门禁 ≤80 MB）。用户于 2026-12-21 明确选择方案 A：批准自绘 `ProcessTable` + 列式 SoA 专项，达标前 0.1.0 不发布，不弱化任何现有门禁。

## 决策

### 1. 列式 SoA 快照（Domain/Engine）

- 新增 `ProcessColumns`：按字段分数组存储（键、名称/状态/路径等字符串列、CPU/内存/磁盘/网络/GPU/电源等数值列、线程/句柄/会话、标志位、元数据列），容量按需翻倍，`Count` 表示有效行数；字符串列在归还快照池时清空引用，避免保留已退出进程数据。
- `ProcessSnapshot` 由持有 `ProcessRow[]` 改为持有 `ProcessColumns` + `Count`；池化租约、引用计数、预算与泄漏语义不变。`ProcessMetricsTracker` 直接写入列缓冲（`BuildColumns`），不再为每行创建 `ProcessRow`；`BuildRows` 保留为测试/合成数据兼容入口。
- 新增只读轻量视图 `ProcessRowView`（readonly struct）：包装 `ProcessColumns` + 行号，属性与 `ProcessRow` 同名同义；`ToRow()` 仅在命令、详情、菜单回调等需要逃逸/持久化的边界物化单个 `ProcessRow`，不在 UI 刷新边界批量物化数组。
- `ProcessViewRow` 改为 readonly struct，承载 `ProcessRowView`；分组头等合成行仍可包装单个 `ProcessRow`（数量很小）。`ProcessViewLogic` 新增列式 `BuildView(IReadOnlyList<ProcessRowView> ...)` / `FilterAndSort(ProcessSnapshotView ...)` 路径；排序索引、搜索、分组与聚合均直接读列，不再复制行对象数组。保留旧 `ProcessRow[]` 重载供既有单元测试使用。
- UI `SnapshotView.Rows` 改为 `ProcessRowCollection`（只读列视图）。`AppModel.RefreshFromSnapshot` 持有快照租约时把列数据复制到双缓冲 `ProcessColumns` 之一并交换，旧快照租约随即释放；双缓冲只在 UI 线程顺序复用，视图/菜单回调必须在边界物化 `ProcessRow`，避免持有可变列缓冲引用。选择裁剪、详情 CPU 历史与复制等只读路径直接按列读取，UI 刷新边界不再批量物化 `ProcessRow[]`。

### 2. 自绘 ProcessTable（UI）

- **结构**：`ProcessTable` 保留 DOM 表头（列标题、汇总、排序箭头、列宽拖动/键盘/右键菜单、`columnheader` 语义），表体改为：
  - 原生滚动容器（`overflow:auto` + `ScrollController` + 透明占位块）负责滚轮、滚动条、平滑滚动与 `ScrollController.MaxOffset/JumpTo` 兼容；
  - 视口大小的 `DrawingSurface` 负责绘制可见行（`Draw` 回调 + `InvalidatePaint()`），滚动时只失效绘制、不触发组件重建；`PaintVersion` 仅在数据/列/选择/主题/图标版本变化时递增；
  - 可见行语义镜像（少量 DOM `Row` 元素，`part=item`、`aria-posinset/setsize/selected`、完整 `aria-label`），随滚动用属性覆盖增量更新，供 UIA/屏幕阅读器读取行与值；表头保持 `columnheader`/`aria-sort`。
- **绘制**：冻结名称列（左侧固定宽度，其余列随水平滚动裁剪在名称列右侧），列宽算法与 `ProcessColumnLayout` 一致（名称列弹性 `minmax(MinNameWidth, 1fr)`）；行背景/悬停/选中/分组分隔、语义热图胶囊、状态点/徽章、5 档电源条、真实应用图标（`ProcessIconCache` 位图）与彩色首字母字形回退。文本通过 `TextEngine.CreateLayout` 生成 `TextLayout`，按 `(文本, 样式, 宽度)` 做有界 FIFO 缓存（`MaxTextCacheEntries = 512`，见 `ProcessTablePainter.cs`），避免平滑滚动重复 shaping；文本裁剪使用单行省略号。可见行语义镜像固定 64 槽池（`SemanticPoolSize = 64`），槽位与 `rowIndex % 64` 绑定，保证滚动或刷新重建时不产生重复/错位行。
- **交互**：滚动容器负责指针命中（按 `OffsetY/OffsetX` 换算行与列）：单击选择/Ctrl/Shift 多选、双击/Enter 详情、右键行/分组菜单、悬停行冻结排序与 `⋯` 更多按钮、分组/树展开折叠；列宽拖动与表头交互保持原实现。所有高频滚动/悬停路径不写 `State<T>`。
- **主题**：`ProcessTable` 接收解析后的深色/高对比标记与配色令牌（与 `ShellStyles` 的 `--wt-*` 对齐），在主题切换时重建/失效绘制。
- **无数据**：保留空状态 DOM 文案；搜索/视图切换仍通过 `BuildViewRows` 驱动。

### 3. 性能与工作集验收

- 保持 `tests/WinTask.Performance`、`tests/WinTask.StartupProbe` 的测量方法与门禁阈值不变；新增列式排序/视图基准与自绘表跳转/平滑滚动帧耗时；Headless 与 AotSmoke 验证虚拟化语义、最后一行的语义行可见、滚动不重建组件（构建计数不变）与 AOT 发布可启动。
- 工作集专项按实测推进：优先移除元素树/样式/渲染缓存增量，评估 `UseRenderCacheOptions`（受控 glyph/image/layer 缓存）、光栅线程数、进程图标/文本布局缓存上限与不必要的常驻缓存；不采用会引发大进程表 OOM 的硬限制作为产品方案。
- 仅当同条件实测达到：跳转 P95 ≤16.7 ms、UI tick ≤4 ms、空闲工作集 ≤80 MB（目标 60 MB），且功能/无障碍/视觉回归通过后，0.1.0 才进入发布流程。

## 实施结果与实测（2026-12-21）

### 已落地

- 列式 SoA：`Domain/ProcessColumns.cs`（`ProcessColumns`/`ProcessRowView`/`ProcessRowCollection`）、`Domain/Snapshot.cs`（快照持有列缓冲，归还池时清空字符串引用）、`Engine/ProcessMetricsTracker.cs`（`BuildColumns` 直写列）、`Engine/SamplingCoordinator.cs`、`Engine/ProcessRowFactory.cs`（合成列）、`Engine/ProcessViewLogic.cs`（`ProcessViewRow` readonly struct + 列式过滤/排序/分组/聚合，保留旧重载）、`Engine/SelectionLogic.cs`、`Engine/CommandPolicy.cs`（`CollectTreeViews`/`ContainsProtectedViews`）、`Domain/Protection.cs`（`ProcessRowView` 签名）。
- 自绘表：`UI/ProcessTable.cs`（DOM 表头 + `DrawingSurface` 表体 + 原生滚动容器 + 64 槽语义镜像；滚动/悬停只 `InvalidatePaint` 不重建）、新增 `UI/ProcessTablePainter.cs`（绘制与 512 项文本缓存、`ProcessTableLayout`、诊断计数）、`UI/ProcessTable` 主题/高对比参数、`UI/ProcessIconCache.cs` 位图访问、`UI/ProcessPage.cs` 列式读取与行/分组菜单边界物化。
- UI 模型：`UI/AppModel.cs` 双缓冲 `ProcessColumns` 视图、`OpenDetail(ProcessRowView)`、批量/结束树/效率/暂停恢复命令使用 `ProcessRowView` 并在命令边界物化；`UI/Overlays.cs` 列式命令面板搜索。
- 测试/探针：`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs` 覆盖自绘表虚拟化、最后一行的语义行、水平冻结、图标位图缓存、重建后语义行唯一性（`ProcessTable_semantic_rows_stay_unique_after_rebuild_at_scrolled_offset`）与统计栏宽度持久化；`tests/WinTask.AotSmoke`、`tests/WinTask.Performance`、`tests/WinTask.GoldenShots`、`tests/WinTask.Engine.Tests`、`tests/WinTask.Windows.IntegrationTests` 同步更新。

### 实测（同机：Win10 22H2 19045 / 32 逻辑处理器 / 150% DPI / 非管理员）

| 项目 | 实测 | 门禁 | 判定 |
|---|---|---|---|
| 排序 P95（1000 行，`artifacts/perf/final-2.json`；另一轮 `final-1.json`） | 最新：平均 0.70 ms；P95 **1.02 ms**；最大 4.60 ms（另一轮 0.85 / **1.24** / 5.68 ms） | ≤100 ms | 通过 |
| 远距跳转滚动帧 P95（Headless 软件管线） | 最新：**10.41 ms**；最大 11.21 ms（另一轮 **12.29** / 15.19 ms）；阶段均值 style 1.26 / layout 0.40 / paint 2.57 ms；样式元素 41.45、段落 0、命令 41 | ≤16.7 ms | 通过（Headless） |
| 平滑滚动帧 P95 | 最新：**2.10 ms**；最大 2.63 ms（另一轮 2.39 / 3.29 ms） | ≤16.7 ms | 通过（Headless） |
| 实例化/绘制行数、总高度 | 初始 24、最大 25 行；32,000 px；最后一行语义可见 | 20–30 + overscan | 通过 |
| UI tick P95（`StartupProbe`，`--software` AOT，两轮各 5 次） | 最新：**2.84 / 2.96 / 2.96 / 3.12 / 3.21 ms**（另一轮 2.97–3.76 ms；单次热身样本不计入） | ≤4 ms | 通过 |
| 热启动窗口就绪（第 2–5 次） | 最新：61.81–84.63 ms；平均 **69.19 ms**，P95 **84.63 ms**（另一轮平均 70.87 ms / P95 76.15 ms；`artifacts/probe-final2.json`、`probe-final.json`） | ≤150 ms | 通过 |
| 新二进制首次启动 | 138.03 / 145.03 ms（两轮首轮，非真正冷启动） | 参考 | 真正冷启动 ≤400 ms 未验证 |
| 空闲工作集（`--software`，两轮各 5 次） | **108.6–111.2 MB**；私有 77.9–80.1 MB（最新一轮 108.6–111.2 / 77.9–80.1；上一轮 109.9–111.1 / 78.8–79.7） | ≤80 MB（目标 60 MB） | **未达标** |
| 默认 D3D11 后端空闲工作集（单次探针，`artifacts/probe-hw.txt`） | **138.1 MB**；私有 133.7 MB；GC 后 137.2 MB；UI tick P95 3.23 ms；线程 45 | ≤80 MB | **未达标** |
| NativeAOT 单文件 | `WinTask.exe` **17,767,936 字节（16.94 MiB）**；0 警告/0 错误 | 单文件 | 通过 |
| 自动化回归 | **96/96 测试**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 集成 19）；AotSmoke 通过（realized=24）；GoldenShots 23/23 逐像素一致；`--check-english` 无残留中文 | 全通过 | 通过 |

- 工作集阻塞说明（实测 + 推断）：本机同条件下用最小 AwAUI + `ShellStyles` AOT 窗口测得约 **80.5 MB** 基线（本地诊断，非仓库基线，输出未入库），且本机进程注入了第三方输入法 TSF 模块（Sogou 等）；即零业务逻辑的 AwAUI 窗口已贴近 80 MB 门禁，当前应用 108.6–111.2 MB 与门禁的差距不能简单归因于进程表/快照。该数据仅用于定位，不改变门禁：**G-01 空闲工作集仍未通过，0.1.0 不发布**；需在干净物理基准机/VM 上按同条件复测，并继续评估默认渲染后端与框架基线（见 ADR-0011）。
- 真实窗口补充验证（150% DPI，`WinTask.exe --software`）：进程页显示真实应用图标（`PrivateExtractIconsW` 48px，无图标回退字形）；性能页资源列表为 7 项（CPU/内存/磁盘/单个以太网/GPU 0/GPU 1/电池），WAN Miniport 伪适配器与 `Microsoft Basic Render Driver` 已隐藏；真实鼠标拖动分隔条从 294 → 354 像素，`%LOCALAPPDATA%\WinTask\settings.json` 的 `performance.statsWidth` 持久化为 354，分隔条 UIA 名称同步更新为“当前 354 像素”。

## 影响

- 改动：`Domain/ProcessColumns.cs`（新增）、`Domain/Snapshot.cs`、`Domain/Protection.cs`、`Engine/ProcessMetricsTracker.cs`、`Engine/SamplingCoordinator.cs`、`Engine/ProcessRowFactory.cs`、`Engine/ProcessViewLogic.cs`、`Engine/SelectionLogic.cs`、`Engine/CommandPolicy.cs`、`UI/AppModel.cs`、`UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`（新增）、`UI/ProcessPage.cs`、`UI/Overlays.cs`、`UI/ProcessIconCache.cs`、`UI/ShellPage.cs`、`UI/ShellStyles.cs`、`Desktop/Program.cs`、`Desktop/DesktopBootstrap.cs`、`Windows/WindowsProcessIconSource.cs`、`Windows/BatteryProbe.cs`、`Windows/Interop/*`、相关测试/探针/黄金截图。
- 兼容性：`ProcessRow` 公共记录保留（测试/命令/详情/聚合仍用）；`ProcessSnapshot.Rows` 改为列视图集合（提供 `Length`/索引器/`IReadOnlyList<ProcessRowView>`）；`ProcessViewRow.Row` 变为 `ProcessRowView`。调用方与测试已同步更新，未弱化断言。
- 视觉：自绘表落地后 23 张黄金截图已重新生成并人工核对，`--check` 像素比对与 `--check-english` 通过。
- 未改变：分层（UI 无 P/Invoke）、AOT 约束（无反射/dynamic/WMI）、默认权限、零遥测、不修改 AwAUI 源码；G-01 全部阈值保持不变。

## 备选与取舍

- **继续用元素树做行复用**：layout+paint 已约 33 ms，无法达 16.7 ms，且要重写虚拟化/UIA；未采用。
- **整表包括表头全部自绘**：表头交互（列宽拖动、键盘、右键菜单、排序语义）DOM 成本低且已有完善实现，保留 DOM 表头可降低回归风险；未采用全自绘表头。
- **自绘但保留全部单元格 DOM**：200+ 文本节点重新引入 layout/paint 瓶颈，违背专项目标；未采用，改为可见行语义镜像 + `aria-label` 汇总值。
- **列式快照只在采样侧、UI 侧物化 `ProcessRow[]`**：会增加每拍对象分配并恶化 GC/UI tick，违背 ADR-0008 约束；未采用。
- **直接放宽 G-01 或提前发布 0.1.0**：用户已明确拒绝；未采用。
