# WinTask NativeAOT 生产版内存优化任务清单（v1.0）

> 执行清单，配套 [NativeAOT 生产版内存优化方案 v1.0](wintask-aot-memory-optimization-plan.md)。状态约定：`- [ ]` 待办、`- [~]` 进行中/部分完成、`- [x]` 已完成（附证据）、`- [!]` 阻断（写明原因与解除条件）。本清单为待实施计划，尚未代表任何代码优化已落地。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-29） |
| 对应方案 | [wintask-aot-memory-optimization-plan.md](wintask-aot-memory-optimization-plan.md) |
| 代码基线 | `45ee4b8`（生产 AOT 实测产物 `artifacts/publish/win-x64-production-20261229/WinTask.exe`，31,681,024 B，SHA-256 `74ca5856853e5a864be226d19351d60931f715065d336d2c4f166ab30b1f41bc`） |
| 任务总数 | **12**：AOT-M-01～AOT-M-12 |
| 当前进度 | **0 完成 / 12 待办**（2026-12-29 生成；基线数据已采集，代码优化未实施） |
| 证据规则 | 完成项必须附：改动文件/提交、命令与结果、失败→通过测试、探针原始数据（WS/私有提交/PrivateWS/GC 堆/GC 已提交/LOH/碎片/线程）、性能/视觉回归、文档更新；未执行或环境受限项明确写“未验证” |
| 完成定义 | 行为/指标语义/视觉等价 + 回归测试通过 + 格式/分析器零警告 + AOT 产物验证 + 单变量 A/B 有收益且无回退 + 文档/任务状态更新；缺一不得勾选 `[x]` |
| 约束 | 不修改 AwAUI 源码；NativeAOT 裁剪零警告；不删测试、不弱化断言、不跳过、不压制警告；不调用 `EmptyWorkingSet`；不阻塞活动前台 UI；不伪造/篡改内存指标；涉及外部发送、发布、删除等操作另行取得授权 |

## 0. 执行规则

### 0.1 通用流程

1. 开始任务前读取方案对应章节、现行规格、相关源码与已有基线条目；复述任务范围、输入、输出与验收。
2. 内存/性能改动前先记录当前 HEAD 的基线数据（AOT-M-01 已给出初始基线，进入实施时按当前 HEAD 重跑）；每项改动保留可回退开关或独立提交。
3. 每项性能优化只改变一个变量；同机同条件预热后做至少 2 轮对照，记录 `workingSetMb`、`privateMb`、`privateWorkingSetMb`、`gcHeapMb`、`gcCommittedBeforeMb`、`gcLohMb`、`gcFragmentationBeforeMb`、`uiTickP95Ms`、切页/帧耗时与线程/句柄。
4. 测试和视觉等价优先：页面切换、历史/回放、图表、黄金截图、本地化/英文扫描不得回退；不得以降低指标口径或隐藏页面来伪造收益。
5. 每个任务完成时更新本文件复选框、证据位置与状态汇总，并按仓库提交规则只提交本任务相关文件。
6. 全流程遵守 `AGENTS.md` 与 `docs/README.md` 权威顺序；不直接修改 AwAUI 包源码。

### 0.2 命令与探针模板

命令使用 Windows PowerShell 写法；AOT 探针必须在隔离 `%LOCALAPPDATA%` + 历史库副本下运行，避免读写用户真实数据：

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/<tag>
```

探针场景（示例；参数按任务需要选择）：

```powershell
# 1) AOT 进程页空闲 60 s（不对探针自身强制 GC）
& 'artifacts/publish/<tag>/WinTask.exe' --software `
  --probe-json 'artifacts/aot-mem/<tag>/idle-60.json' `
  --probe-output 'artifacts/aot-mem/<tag>/idle-60.txt' `
  --probe-samples 'artifacts/aot-mem/<tag>/idle-60.jsonl' `
  --probe-seconds 60 --probe-sample-ms 1000 --probe-no-gc

# 2) 全页巡检 90 s（结束后回到进程页）
& 'artifacts/publish/<tag>/WinTask.exe' --software --probe-tour=full `
  --probe-json 'artifacts/aot-mem/<tag>/full-90.json' `
  --probe-output 'artifacts/aot-mem/<tag>/full-90.txt' `
  --probe-samples 'artifacts/aot-mem/<tag>/full-90.jsonl' `
  --probe-seconds 90 --probe-sample-ms 1000 --probe-no-gc

# 3) 3 轮切页循环 45 s
& 'artifacts/publish/<tag>/WinTask.exe' --software --probe-tour=cycle `
  --probe-json 'artifacts/aot-mem/<tag>/cycle-45.json' `
  --probe-output 'artifacts/aot-mem/<tag>/cycle-45.txt' `
  --probe-seconds 45 --probe-sample-ms 1000 --probe-no-gc
```

说明：

- 探针报告以 `--probe-no-gc` 捕获自然状态；需要验证 GC 后存活/提交时另跑不带 `--probe-no-gc` 的对照，不要把探针自身末尾 GC 当成产品行为。
- `dotnet publish` 的 restore 可能重写 `packages.lock.json`；发布后检查 `git status`，只还原本次发布改写的锁文件，不夹带其他改动。
- 历史库副本使用一致快照复制；空库与真实库结果分开记录，不能把磁盘文件大小当常驻内存。

## 1. 阶段与闸门

| 阶段 | 任务集合 | 进入条件 | 退出（完成）条件 |
|---|---|---|---|
| 0 基线 | AOT-M-01 | 代码基线固定，工作区干净 | 当前 HEAD 的 AOT 空闲/巡检/循环基线数据与命令归档，可重复 |
| 1 P0 回收 | AOT-M-02～AOT-M-04 | 基线可复现；已确认 GC 回收目标与回退开关 | 离开性能/历史页后 15 s 内达到 `WS ≤170 MB、私有 ≤120 MB、PrivateWS ≤100 MB、GC 已提交 ≤40 MB、LOH ≤10 MB`；`uiTickP95 ≤4 ms`；无功能回归 |
| 2 P1 收敛 | AOT-M-05～AOT-M-09 | P0 收口或用户确认调整目标 | 每个候选改动均有单变量 A/B；保留项无性能/视觉/语义回退；无收益项有数据结论 |
| 3 门禁收口 | AOT-M-10～AOT-M-12 | 阶段 1/2 完成；AOT-M-11 已取得用户口径决定 | 全量门禁、AOT 发布、验证记录、任务状态与文档索引完整 |

阶段 1 的验收以**页面切换后回落到基线区间**为核心，不以“冷启动更低”替代；阶段 2 不强制每一项都必须产生正收益，但禁止把无证据的改动合入。

## 2. 可执行任务

### AOT-M-01 固化当前 HEAD 的 AOT 生产基线与证据（P0，规模 S，依赖：无）

- [ ] 状态：待办
- 对应方案：§2、§6
- 涉及文件/产物：`artifacts/publish/win-x64-aot-memory-baseline/WinTask.exe`（本地构建产物，不入库）、`artifacts/aot-mem/baseline/`（探针输出，不入库）；本任务清单与后续验证记录。
- 步骤：
  1. 确认工作区干净，记录 `git rev-parse HEAD`、`dotnet --version`、Windows 版本、DPI/窗口尺寸、权限、是否软件渲染；
  2. 从当前 HEAD 发布 AOT 到 `artifacts/publish/win-x64-aot-memory-baseline`，记录 exe 字节数与 SHA-256，运行 `--version`；
  3. 准备隔离 `%LOCALAPPDATA%`（`artifacts/aot-mem/baseline/data`）与历史库一致副本（约 79 MB 真实库副本或明确记录空库对照），设置 `selectedPage=0`（进程页）并固定窗口尺寸；
  4. 依次执行 §0.2 的空闲 60 s、`--probe-tour=full` 90 s、`--probe-tour=cycle` 45 s；每项至少重复 2 次，记录原始 JSON/TXT/JSONL；
  5. 从 JSON/TXT 汇总 §2 表所需字段，写入“基线记录”并检查是否与方案 §2（WS 146.9 / 私有 102.1 / PWS 86.8 / GC 34.5 / LOH 3.4）处于同量级；偏差 >10% 需记录原因（窗口尺寸、模块集合、历史库状态等）而不是直接忽略。
- 验收：记录包含 HEAD、exe 字节数/SHA、环境、隔离数据说明、三场景原始文件路径与汇总值；复测波动可解释；不改生产源码。
- 回滚：无生产代码改动。
- 证据：
  - [ ] HEAD / exe SHA / 发布命令记录
  - [ ] 空闲 60 s 汇总与文件路径
  - [ ] full tour 90 s 末段与峰值汇总
  - [ ] cycle 45 s 汇总

### AOT-M-02 页面离开/空闲态受控 GC 与 LOH 压缩（P0，规模 M，依赖：AOT-M-01）

- [ ] 状态：待办
- 对应方案：§3 R1、§5.1
- 涉及文件：`src/WinTask.Desktop/Program.cs`（`PageChanged`、`ScheduleIdleTrim`、`ApplyIdleTrim`、`StartActiveTrimMonitor`）、`src/WinTask.Desktop/DesktopBootstrap.cs`、`src/WinTask.Desktop/DesktopProbe.cs`（如增加回收诊断字段）、新增可测试的内部回收策略类（位置遵循 Desktop 组合根边界）。
- 步骤：
  1. 在 Desktop 组合根实现一个**独立、可回退的回收策略对象**：记录 `PageChanged` 源/目标页面、最近一次回收时间、累计分配阈值（`GC.GetTotalAllocatedBytes(false)`）及进行中状态；
  2. 触发条件：离开 `AppPage.Performance` 或 `AppPage.History` 后延迟 2–5 s；或在窗口非活动/最小化/隐藏时的 idle trim 路径；满足“距上次回收 ≥15–30 s 且期间新增分配 ≥16–32 MB”才执行；模态/关闭/更新/退出进行中跳过；
  3. 原型验证 A/B 两种回收动作（按实际 SDK 行为选型并记录，不可假设 API 组合一定可用）：
     - 变体 A：`GCSettings.LargeObjectHeapCompactionMode = LargeObjectHeapCompactionMode.CompactOnce` + 后台/非阻塞 `GC.Collect`（若 `blocking:false` 与压缩组合不被支持，改为非活动窗口短时 compacting GC）；
     - 变体 B：仅对非活动/最小化窗口执行一次短时 compacting GC；
     - 两者都保留 `host.TrimMemory(aggressive:true)`；
  4. 增加开关（如环境变量 `WT_MEMORY_RECLAIM=0` 或内部配置）用于关闭回收做基线对照；默认值在 AOT-M-04 通过体验门槛后再决定；
  5. 在探针输出增加回收诊断（次数、耗时、回收前后 `GC.GetGCMemoryInfo()` 的 `TotalCommittedBytes`/堆/LOH 可获取字段），避免在 UI 热路径同步写日志；
  6. 为触发条件/冷却/阈值策略写单元测试或 Headless 测试（不依赖真实窗口的部分），验证不会重复排队、不会在关闭态执行、异常安全。
- 验收：AOT-M-04 P0 场景达标；活动前台无阻塞式完整 GC；`uiTickP95 ≤4 ms`；关闭开关时行为与当前基线一致；代码注释写明为何只在离开重页面/非活动时触发及回退方式。
- 回滚：开关关闭，或回退 `Program.cs`/策略类改动；不涉及数据格式/公共 API。

### AOT-M-03 切页释放重页面组件与状态字段（P0，规模 M，依赖：AOT-M-01）

- [ ] 状态：待办
- 对应方案：§3 R2、§5.2
- 涉及文件：`src/WinTask.UI/ShellPage.cs`（`BuildContent` 页面缓存字段）、`src/WinTask.UI/PerformancePage.cs`（字段与 `OnUnmount`）、`src/WinTask.UI/HistoryPage.cs`、必要时 `ServicesPage.cs` / `StartupPage.cs` / `ConnectionsPage.cs`；测试 `tests/WinTask.UI.HeadlessTests/`。
- 步骤：
  1. 盘点 `ShellPage` 的页面缓存字段（`_processPage`、`_performancePage`、`_historyPage`、`_servicesPage`、`_startupPage`、`_connectionsPage`）及每个页面的 `OnUnmount` 清理范围；
  2. 保留 `ProcessPage` 缓存；对 `PerformancePage`、`HistoryPage` 及管理页在离开时释放组件引用（可集成 AOT-M-02 的 2–5 s 延迟窗口，避免立即切回时重建抖动；先做立即释放与延迟释放 A/B）；
  3. 在 `PerformancePage.OnUnmount` 清理 `_resourceCache`、`_liveResources`、`_liveResourcesById`、`_liveSnapshot`、`_liveUi`、`_liveHardware`、`_liveCurrent`、`_liveStructureKey`、`_statsCardRefresh`、`_resourceItemRefs`、`_resourceRects`、`_liveUpdaters` 等字段，确认解除 `SnapshotUiRefreshed` 订阅；
  4. 确认 `HistoryPage` 离开仍通过 `AppModel.ReleaseHistoryPageState` 释放 frames/compare/sparkline/replay，再释放页面组件；不得误清调色板共享小数据；
  5. 增加 Headless 测试：反复 Performance→Processes→Performance、History→Processes→History，断言无陈旧数据、无重复订阅/重复 `LiveClock`、无残留更新器；验证切页 P95 与黄金截图。
- 验收：离开页面后组件/状态引用释放可测（探针或测试计数）；再次进入页面数据/图表正确；切页 P95 ≤50 ms；无黄金截图差异（若有意变更请人工审查后更新基线并记录）；不改变波形/历史/字体/主题行为。
- 回滚：恢复页面缓存字段或调整延迟释放；保留回归测试。

### AOT-M-04 P0 联合 A/B 验证与体验门禁（P0，规模 M，依赖：AOT-M-02、AOT-M-03）

- [ ] 状态：待办
- 对应方案：§4、§6
- 涉及文件/产物：`artifacts/aot-mem/<tag>/` 原始数据；验证记录（任务清单证据区或新建 `docs/wintask-aot-memory-optimization-verification-2026-12-29.md`）；如需要更新 `docs/README.md` 索引。
- 步骤：
  1. 构建至少三组 AOT 产物：基线（无改动）、仅 AOT-M-02、AOT-M-02+03；环境变量关闭回收可做同产物对照；
  2. 对每组执行：空闲 60 s、full tour 90 s 后等 15 s、cycle 45 s、以及“手动打开性能页后切回进程页等 15 s”；每组至少 2 轮；记录方案 §4 全部指标与 `uiTickP95/layout/paint`；
  3. 检查功能回归：切页/性能页/历史页/搜索/图表 hover/设置/退出；运行 `dotnet format --verify-no-changes`、相关 Headless/Architecture 测试与黄金截图检查；
  4. 判定：达到 P0 目标（WS ≤170 MB、私有 ≤120 MB、PWS ≤100 MB、GC 已提交 ≤40 MB、LOH ≤10 MB）且体验回退 ≤10% 才通过；未达标按单变量拆分定位，不能用单次强制 GC 后数字替代；
  5. 记录最终采用的默认策略（活动/非活动触发条件、延迟、阈值、冷却）与回滚方式。
- 验收：原始数据完整可复核；结论区分“实测/推断/未验证”；通过后更新任务状态为 `[x]` 或对未达标项保持 `[~]`/`[!]` 并写明。
- 回滚：仅测试/文档，无生产回滚；若方案未过门槛回到 AOT-M-02/03 调整。

### AOT-M-05 渲染缓存预算：`MaxGradientRowCacheBytes` 收敛（P1，规模 S，依赖：AOT-M-04）

- [ ] 状态：待办
- 对应方案：§3 R3、§5.3
- 涉及文件：`src/WinTask.Desktop/Program.cs`（`builder.UseRenderCacheOptions(...)`）；如需增加测试则 `tests/WinTask.Desktop*` 无独立测试项目时通过探针/构建验证。
- 步骤：
  1. 记录当前默认值（未设置，推断使用 AwAUI 默认 16 MB）与基线性能页/历史页图表 `uiPaintP95`、WS/GC 已提交/LOH；
  2. 在 `UseRenderCacheOptions` 设置 `options.MaxGradientRowCacheBytes = 4 * 1024 * 1024`，构建 AOT 做同条件 full tour/性能页→进程页对照；再试 `2 * 1024 * 1024`；
  3. 若 2 MB 使图表绘制 P95 回退 >10% 或视觉异常，选 4 MB 或恢复默认并记录无收益/回退数据；
  4. 保留 Glyph 2 MB、RasterImage 4 MB 不变；不得通过改 AwAUI 源码实现。
- 验收：A/B 证明保留方案在图表页减少 LOH/GC 已提交或 WS ≥2 MB（或明确无收益并保持原值）；图表视觉一致、`uiPaintP95` 不回退 >10%；记录最终配置。
- 回滚：恢复 `UseRenderCacheOptions` 原值。

### AOT-M-06 AOT GC 参数与提交段保留 A/B（P1，规模 S，依赖：AOT-M-04）

- [ ] 状态：待办
- 对应方案：§3 R5、§5.4
- 涉及文件：`src/WinTask.Desktop/WinTask.Desktop.csproj`（`System.GC.ConserveMemory`、`System.GC.RetainVM`）；`artifacts/aot-mem/` 对照数据。
- 步骤：
  1. 以当前 `ConserveMemory=5` 为基线，分别发布 `7`、`9` 的 AOT 变体（每次只改一个值）；
  2. 每变体跑空闲 60 s（含手动触发页面切换后空闲）与 full tour，记录 WS/私有/PWS、`gcCommitted`、`gcHeap`、LOH/碎片、`gcPauseTotalMs`、`gcAllocRate`、UI tick P95 与切页延迟；
  3. 若 `ConserveMemory` 明显降低提交且无体验回退（UI tick P95 ≤4 ms、无 GC 卡顿）则候选保留；否则保持 5；
  4. 不在无测量情况下引入 `GCHeapHardLimit` 等高风险配置；若后续要试验需单独任务并写明 OOM/性能风险与回滚。
- 验收：至少 2 轮 A/B 数据；明确最终值；未改善需给出证据并保持原值；不出现回归或稳定性问题。
- 回滚：恢复 csproj 原配置并重新发布。

### AOT-M-07 性能页额外模块/原生堆归因与按需初始化（P1，规模 M，依赖：AOT-M-04）

- [ ] 状态：待办
- 对应方案：§2.4、§3 R4、§5.5
- 涉及文件：`src/WinTask.Desktop/Program.cs`、`src/WinTask.Windows/HardwareInfoSource.cs`、`src/WinTask.Windows/GpuPerfProbe.cs` 及 GPU/PDH/硬件相关适配器、`src/WinTask.UI/PerformancePage.cs`（按需触发点）；可能涉及 `WindowsPlatformServices.cs`。
- 步骤：
  1. 在隔离环境记录“仅进程页空闲”与“进入性能页后”的模块列表差异（利用探针 `moduleCount`/`moduleTop` + 本机诊断工具，记录额外模块名与加载来源）；
  2. 同步记录非 GC 原生私有区域增量（目标解释当前约 +10.8 MB 其他原生 WS 与 +11 MB 模块 WS）；
  3. 定位初始化来源（GPU 适配器/PDH/DirectWrite/D3D12/硬件信息/蓝牙/输入法等），判断哪些可延迟到首个性能页请求/对应资源页激活时再加载，且不能破坏性能页首次数据完整性与指标语义；
  4. 只在有把握的路径延迟初始化/释放；保留错误降级与源新鲜度语义；
  5. A/B 验证内存收益与首次进入性能页耗时（不劣化现有体验），增加相应单元/集成测试。
- 验收：定位报告完整；保留的改动减少 ≥5 MB（模块/原生或 WS）且指标结果/新鲜度不变；首次性能页加载在现有体验预算内；无权限/可用性边界回退。
- 回滚：恢复原初始化顺序/调用点；保持原始行为测试。

### AOT-M-08 AwAUI 大数组/帧掩码上游问题最小复现与反馈材料（P1，规模 S，依赖：AOT-M-01）

- [ ] 状态：待办
- 对应方案：§3 R3、§5.6
- 涉及文件/产物：仅本机诊断与文档草稿（例如 `docs/` 外部反馈草稿或 `artifacts/aot-mem/upstream/` 本地证据）；**不修改 AwAUI 源码，不直接改包 DLL**。
- 步骤：
  1. 用性能页/全页巡检与空闲场景对照，记录 GC 已提交/堆/LOH/碎片，并定位 `Single[]`/LOH 与 `RasterContext._frameMasks`、`GradientRowCache` 的关联（作为推断需标注验证边界）；
  2. 构造最小复现（可在诊断工程/探针中只触发大圆角/渐变/图表而不引入 WinTask 业务），记录每种数组大小、数量、存活时间、是否被池化；
  3. 整理上游反馈草稿：现象、复现命令、数据（LOH 26 MB、批量 `float[]` 等）、期望（更小元素类型/更积极释放/可配置池上限）；**对外发送或提交 upstream issue 需用户单独授权**；
  4. 若上游已有可用新版本，另立依赖升级任务（按 AGENTS 写 ADR、更新锁文件、全量验证），本任务不直接升级。
- 验收：复现与数据完整、问题边界清楚、无本地 AwAUI 改动；草稿可审阅；对外发送前保持本地。
- 回滚：无生产改动。

### AOT-M-09 历史/性能页瞬时数组与页面状态持有审计（P1，规模 M，依赖：AOT-M-04）

- [ ] 状态：待办
- 对应方案：§2.4、§5.7
- 涉及文件：`src/WinTask.UI/HistoryPage.cs`、`src/WinTask.UI/AppModel.History.cs`、`src/WinTask.UI/PerformancePage.cs`、`src/WinTask.UI/ChartAreaView.cs`、`src/WinTask.UI/PerformanceHistory.cs`。
- 步骤：
  1. 对照 `m1-on`（GC 提交 72.2 MB、LOH 26 MB）与 `m4-cycle`（GC 提交 35.4 MB、LOH 4 MB），审计历史页/性能页离开后仍被引用的字段（页面组件、调色板、缓存字典、回放/对比任务、投影对象）；
  2. 检查 `ReleaseHistoryPageState`、`Cancel`/代次校验及 `OnUnmount` 是否覆盖全部页面级大对象；检查 `PerformancePage` 中 `ResourceCache`/`SeriesSliceView`/`ChartStyleCache`/`TextLayout` 等是否被页面外对象持有；
  3. 只修复经实测确认的保留引用/重复加载；补充循环切页测试（3 次以上）验证无单调增长；
  4. 若确认现有释放逻辑已正确、剩余仅为 GC 延迟，则记录“无额外代码收益”，由 AOT-M-02 承担回收。
- 验收：页面循环后 GC 堆/LOH/WS 不持续增长；修复项有测试与 A/B；历史回放/对比/搜索/调色板行为不变；无证据的“潜在泄漏”不盲目改代码。
- 回滚：按修复项独立回退；不改历史数据格式。

### AOT-M-10 非活动/最小化/隐藏态渲染缓存与帧缓冲回收评估（P2，规模 M，依赖：AOT-M-04）

- [ ] 状态：待办
- 对应方案：§5.8
- 涉及文件：`src/WinTask.Desktop/Program.cs`、`src/WinTask.Windows`（如有窗口/渲染适配器可调用点）；AwAUI 侧仅评估公开 API，不改包源码。
- 步骤：
  1. 测量最小化/隐藏/切换到其他程序时当前 `host.TrimMemory`、渲染缓存和帧缓冲（约 8.1–8.5 MB）是否已被释放；记录 WS/私有/PWS/GC 已提交数据；
  2. 若 AwAUI 公开 API 能在隐藏/最小化时释放软件 DIB/离屏缓冲且恢复首帧满足视觉/耗时预算，再在 Desktop 组合根接入并验证（仅非活动/隐藏态）；
  3. 若没有安全公开 API 或恢复首帧超预算，记录为 AwAUI 上游限制并关闭本任务，不用反射/非公开接口绕过。
- 验收：仅非活动态有效；恢复窗口后内容完整、首帧时间可接受；无崩溃/空白帧/焦点异常；有收益 ≥2 MB 才保留代码，否则记录无收益结论。
- 回滚：移除非活动态回收调用。

### AOT-M-11 空闲内存门禁指标口径决策与规格同步（P2，规模 S，依赖：AOT-M-04；需用户拍板）

- [ ] 状态：待办
- 对应方案：§1、§4、§8
- 涉及文件：`AGENTS.md`（当前约 8 KB 预算，改动前核对守卫）、`docs/wintask-test-performance-plan.md`、可能的 `docs/adr/` 新 ADR（编号按现有 ADR 顺序，先确认）、`docs/README.md`（如新增文档/ADR）。
- 步骤：
  1. 向用户提交对比数据：当前门禁“空闲工作集 ≤80 MB（目标 60 MB）”与 AOT 固定下限（模块/共享页 63 + GC 下限 35 + 帧缓冲 8.5 + 其他原生）；给出 PrivateWS（AOT 空闲 86.8 MB，目标可设 ≤80 MB）与总 WS 两套口径建议；
  2. 用户确认后，如修改门禁口径，同步更新测试计划/规格/AGENTS（若涉及）与 ADR，并更新相关检查或文档说明；若用户选择维持原口径，记录“不满足/差异接受”与监测项，不擅自改规格；
  3. 不得在未获决策前通过改低指标文字或只统计 PrivateWS 宣称原门禁通过。
- 验收：用户决策有记录；规格/ADR/索引一致；架构文档守卫与格式通过；新口径的基线测量方法可被 AOT-M-01/AOT-M-04 复用。
- 回滚：文档与决策记录按原状态恢复（需用户确认）。

### AOT-M-12 最终全量验证、AOT 发布与收口（P2，规模 M，依赖：AOT-M-02～AOT-M-11 中实际实施项）

- [ ] 状态：待办
- 对应方案：§4、§6、§7
- 涉及文件/产物：`docs/wintask-aot-memory-optimization-verification-2026-12-29.md`（新建或在本任务清单记录）、`docs/README.md`（若新增文档）、任务清单状态、最终 AOT 发布目录；是否需要 ADR 按 AOT-M-11 决策。
- 步骤：
  1. 按 §0.2 运行 Release 构建、格式、全量测试、漏洞审计、黄金截图检查/英文扫描、AOT 冒烟与最终 AOT 发布；
  2. 在隔离环境运行最终 AOT 的空闲 60 s、full tour 90 s、cycle 45 s 与“性能页→进程页”场景，汇总与基线/阶段目标的对照（含所有原始数据路径）；
  3. 核对所有已完成任务的证据（提交/文件/测试/性能数据）；未实施/无收益/未验证项明确列出，不写成已通过；
  4. 检查工作区只包含本任务文档/代码，按仓库规则提交（只暂存本任务文件；不夹带 `bin/`、`obj/`、`artifacts/`、`local/`、日志或临时脚本）；提交信息用中文 `类型(范围)：描述`；
  5. 输出收口摘要：改动与取舍、实际验证与结果、未验证项、外部效应（是否需用户重启/发布权限等）。
- 验收：全量门禁结果与当前 HEAD 对应；最终 AOT 产物字节数/SHA-256/`--version` 记录；验证记录与文档索引完整；未验证项如实列出；任务清单状态更新完毕。
- 回滚：按各前序任务回滚；提交只含本任务文件，可按提交回退。

## 3. 证据记录模板

每个完成任务在条目下追加：

```text
- 提交/文件：
- 命令：
- 结果：构建 [ ] 0 警告/0 错误；格式 [ ]；测试 [ ]；黄金 [ ]；AOT [ ]
- A/B 数据：
  - 基线：WS=… / 私有=… / PWS=… / GC heap=… / GC committed=… / LOH=… / 碎片=… / uiTickP95=…
  - 改动：WS=… / 私有=… / PWS=… / GC heap=… / GC committed=… / LOH=… / 碎片=… / uiTickP95=…
  - 原始路径：`artifacts/aot-mem/<tag>/...`
- 功能/视觉等价：
- 未验证项/环境受限：
- 回滚方式：
```

## 4. 状态汇总

| 阶段 | 任务 | 状态 |
|---|---|---|
| 0 | AOT-M-01 | 待办 |
| 1 | AOT-M-02、AOT-M-03、AOT-M-04 | 待办 |
| 2 | AOT-M-05、AOT-M-06、AOT-M-07、AOT-M-08、AOT-M-09 | 待办 |
| 3 | AOT-M-10、AOT-M-11、AOT-M-12 | 待办 |

> 后续每完成一项，更新本表、任务条目复选框与证据区；不得只改状态不附证据。
