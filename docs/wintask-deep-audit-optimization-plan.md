# WinTask 全链路深审计与极致性能优化方案（v1.0）

> 本文档承接 2026-12-27 对当前工作树的全链路只读审计，给出可执行的优化架构、分阶段路线和任务清单。仅记录方案与任务，不代表其中任何一项已经实施。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.2（2026-12-27，全部残余性能项补齐并验证） |
| 审计基线 | 初始审计 `1d306c8`；编写本文时最新 `HEAD` 为 `e723c78`，已复核关键实现仍成立 |
| 状态 | 已实施（2026-12-27；见 §7 变更记录与 [0.4.0 验证记录](wintask-0.4.0-verification.md) §60～§61；AUD-18/19/20/22/23 残余项已全部补齐，AUD-00 因无法追溯采集改前全量基线保留 `[~]`；决策见 ADR-0061） |
| 目标版本 | 正确性/数据丢失类修复优先进入 `0.x.y` 修复批次；架构与性能改造批次由发布负责人确认，遵循 `0.x.0` 逐项叠加、`0.x.y` 仅修复/安全/小体验、`1.0.0` 需人工确认的规则 |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[任务与验收表](wintask-task-list.md)、[历史综合优化方案 v4.3](wintask-optimization-plan.md)、[指标口径](wintask-metrics-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md)、[ADR 索引](adr/README.md) |
| 审计范围 | 238 个 C# 文件（约 10.6 万行含测试）的清点；重点逐段通读采样、快照、进程指标、分组/视图、历史、SQLite、桌面入口、托盘、主要 Windows 适配器及相关测试；并行分区因模型额度中断，未逐行覆盖全部 UI 页面与适配器细节，未覆盖部分不作为证据 |
| 验证状态 | 本轮仅做静态只读分析，未改源码、未运行构建/测试/性能基准。文中的复制量、线程数和开销均为代码/类型布局静态推导，需按 `AUD-00` 实测确认 |
| 核心原则 | 正确性先于性能；单一所有权与不可变发布；有界复用替代线程爆炸；事件驱动替代轮询；真实 0 与 N/A 严格区分；不伪造、不插值；不删测试、不弱化断言、不压制警告；保持 NativeAOT/裁剪零警告与零遥测 |

## 0. 执行约定与完成定义

- 状态图例：`- [ ]` 待办；`- [~]` 进行中；`- [x]` 已完成（附验证证据）；`- [!]` 阻断（写明原因与解除条件）。
- 每个任务先写能复现缺陷的失败测试（旧实现失败、修复后通过），再改实现；完成时必须给出代码、测试、验证记录、文档/规格与必要 ADR 的完整证据。
- 涉及快照所有权、后台执行器、历史写入/清理契约、PID 展示边界的行为变更，实施前按现有 ADR 模板新增决策记录（编号以实施时 `docs/adr/README.md` 顺延），并同步 `docs/wintask-architecture-design.md`、`docs/wintask-metrics-spec.md` 等权威文档。
- 不新增运行时依赖；不修改 AwAUI 源码；不增加跨平台兼容层；不把“隐藏数据/改成 0/跳过断言”当作修复。
- 每项改动保持单一逻辑单元，提交只包含本任务文件；不夹带其他会话/用户的未提交改动。
- **完成定义**：功能/正确性验收 + 受影响测试与全量回归 + 格式/分析器/AOT/漏洞审计（按影响面）+ 性能基线对比不退化 + 文档与验证记录更新，缺一不得标记完成。

## 1. 审计结论摘要

当前架构骨架方向正确：列式 `ProcessColumns`、快照池、按源单飞 worker、无 barrier 最新值发布、`DrawingSurface` 进程表、有界历史队列都保留。但以下根因集中在**所有权、线程、发布、历史持久化**四层，必须整体修复；继续加局部缓存或阈值会让竞态与错误语义被掩盖。

### 1.1 缺陷 / 优化项总览

| ID | 优先级 | 问题摘要 | 关键证据（当前源码符号/文件） | 对应任务 |
|---|---|---|---|---|
| F-01 | P0 | `NativeProcessSnapshotSource` 同一实例被采样器、连接页、动作服务并发调用；无锁修改缓冲区/名称缓存/CPU 基线，且同步读取阻塞 UI | `WindowsPlatformServices`、`NativeProcessSnapshotSource.ReadCore`、`WindowsConnectionStore.QueryAsync`、`WindowsProcessActionService.TerminateTreeAsync/RestartExplorerAsync`、`AppModel.Management.LoadConnectionsAsync` | AUD-02 |
| F-02 | P0 | UI 刷新由 200 ms ThreadPool 定时器与 `SnapshotPublished` dispatcher 两条路径并发进入；`AppModel` 无锁操作 `_viewBuffers`、`_viewBufferIndex`、分组模型与 `Snapshot.Value`；旧租约视图会被后续刷新覆写 | `ShellPage.OnMount`、`AppModel.RefreshFromSnapshot`、`_viewBuffers`、`ProcessTable.Rows`/`SnapshotView` | AUD-03 |
| F-03 | P0 | SQLite 写入异常回滚后仍累计 `_writtenBatches`；`FlushAsync` 对所有等待者返回成功；失败批次被丢弃且下一次成功会清除错误标记 | `SqliteHistoryStore.WriterLoopCore`、`CompleteFlushWaitersLocked`、`FlushAsync`、`_lastWriteError` | AUD-04 |
| F-04 | P0 | `EnforceSizeCap` 文件大小超限时每次删除最老一整天，但主库不随 `DELETE` 缩小，可能连续删除多天乃至清空历史；`DeleteOldestWholeDays` 未使用 | `SqliteHistoryStore.EnforceSizeCap`、`GetDatabaseSize`、`CreateSchema`（无 `auto_vacuum`/`VACUUM`） | AUD-05 |
| F-05 | P0 | 多个异步入口在 UI 线程同步做重 I/O：详情元数据解析、连接页初次 NT 快照、动作服务进程树快照、历史导出/导入/状态/保留 | `AppModel.LoadMetadataAsync`、`ProcessMetadataService.GetOrResolveAsync`、`WindowsProcessMetadataResolver.ResolveAsync`、`WindowsConnectionStore.QueryAsync`、`WindowsProcessActionService`、`AppModel.History.ExportHistoryAsync/ImportHistoryAsync/SwitchToImportedHistoryAsync`、`SqliteHistoryStore` | AUD-06、AUD-07 |
| F-06 | P1 | 发布快照先构造 `states` 再二次读取 worker `.Latest`，迟到结果可造成值与状态/时间戳/序列不一致；观察者在 `_publishGate` 内同步执行 | `SamplingCoordinator.PublishSnapshot`、`SnapshotPublished` 调用点、`HistoryRecorder.Capture` | AUD-08 |
| F-07 | P1 | 历史采集在采样线程同步排序全量进程；未过滤 stale replay/supplementary 发布，热环被重复旧时间戳污染 | `HistoryRecorder.Capture`、`SamplingCoordinator` stale replay、`HotHistoryRing.Record` | AUD-09 |
| F-08 | P1 | GPU/网络按 PID 查表而非 `ProcessKey`，PID 复用可错误归属；ETW 首拍/重置返回成功空 map，tracker 对所有进程写 0 | `ProcessMetricsTracker.BuildColumns/ApplyOverlays`、`EtwNetworkSource.ReadAsync`、`PerProcessNetworkBatch` 缺 readiness | AUD-10 |
| F-09 | P1 | 历史帧网络全零时被写为 `null`；热环/SQLite 固定按 5 秒折算网络字节，分钟聚合行低估；采样分配量跨 `await` 用当前线程计数相减 | `HistoryFramePoint.FromSystemMetrics`、`HotHistoryRing`、`SqliteHistoryStore.QueryProcessesAsync/AggregateMinutesCoreAsync`、`SamplingCoordinator.RunAsync` | AUD-01、AUD-15 |
| F-10 | P1 | 池化 `ProcessSnapshot` 的 `AcquireLatest`/`AddRef`/`Return`/`PrepareForReuse` 存在引用计数 ABA 窗口；峰值容量不收缩 | `SnapshotStore.AcquireLatest`、`ProcessSnapshot.AddRef/Release/PrepareForReuse`、`SnapshotPool.Rent/Return` | AUD-11 |
| F-11 | P1 | PID 0 隐藏采用 UI 整表复制+左移的补丁，接近两倍复制，尾部字符串引用不清理，且引擎/诊断/规则/泄漏检测仍见 PID 0 | `ProcessColumns.CopyFromExcludingPid/ShiftLeft`、`AppModel.RefreshFromSnapshot`、`LeakDetector`、`DiagnosisService`、`RuleService` | AUD-12 |
| F-12 | P1 | `DedicatedAsync` 每次调用新建/销毁 OS 线程；历史加载 4–5 线程、连接每 2 秒一次查询、元数据/图标/标志 drain 各自新建线程；阻塞动作取消后仍继续执行 | `DedicatedAsync.RunAsync` 及各调用点、`AppModel.History.LoadHistoryCoreAsync`、`ProcessMetadataService.RequestPrefetch`、`ProcessIconCache`、`ProcessFlagCache` | AUD-06 |
| F-13 | P1 | 每源常驻 worker（7 个）、ETW 线程、采样线程、历史写线程并存；关闭时逐 worker `Join(250)`；历史写入空闲 `WaitOne(50)`、ShellPage `200 ms` 定时器持续唤醒 | `SourceWorker`、`SamplingCoordinator.Dispose`、`SqliteHistoryStore.WriterLoopCore`、`ShellPage.OnMount`、`Program` 定时器 | AUD-13 |
| F-14 | P1 | 历史页面加载无请求 generation/取消；旧请求可覆盖新范围/导入源结果；只读导入副本仍每 10 秒轮询；每次查询新建 SQLite 只读连接，状态查询做多表 COUNT/MIN/MAX，Top 进程二次循环查询 | `AppModel.History.LoadHistoryAsync/LoadHistoryCoreAsync/ReplayHistoryAsync`、`AppModel.Management.TickPages`、`SqliteHistoryStore` | AUD-14 |
| F-15 | P1 | 本地化模板在检查前缀前分配捕获数组；`TranslateInternal` 线性扫描模板；`T` 拼接上下文；`Loc.Apply` 在 Shell/Page/Table 多层重复遍历 | `Loc.T/TemplateRule.TryApply/TranslateInternal/Apply`、`ShellPage.Build`、`ProcessPage.Build`、`ProcessTable.Build` | AUD-21 |
| F-16 | P1/P2 | 快照列整表复制：42 列约 452 B/行；正常刷新写列后复制到 `_baseColumns`、再复制到 UI 缓冲（PID 0 补丁再加一次左移）；stale replay 再复制；`_baseColumns`/池/双缓冲保留放大后的峰值容量 | `ProcessColumns` 布局与 `CopyFrom`、`SamplingCoordinator.PublishSnapshot`、`AppModel.RefreshFromSnapshot`、`Program` 的 `PoolCapacity=4` | AUD-03、AUD-11、AUD-12、AUD-18 |
| F-17 | P2 | 采样每拍分配完整 `RawProcessSample[]`、CPU 核心/NUMA 数组；NT 遍历两次；每拍 `EnumWindows` 多次 Win32 调用 | `NativeProcessSnapshotSource.ReadCore/CountProcessEntries/ReadSystemCounters`、`WindowsNative.FillWindowStates` | AUD-18 |
| F-18 | P2 | 视图/分组每拍创建 `ProcessRow`/`ViewItem` 并逐组排序复制 | `ProcessViewLogic.BuildUnifiedAppIdentityTreeView/AggregateTree/WithApplicationTitle/SortRows`、`ProcessGrouping` | AUD-20 |
| F-19 | P2 | 性能页每次 Snapshot 重建全部资源，`ToOrderedArray`/`Windowed` 为所有曲线分配复制数组；进程表缓存达阈值全清、滚动时重建语义行 aria-label | `PerformancePage.BuildResources`、`PerformanceHistory.ToOrderedArray/Windowed`、`ProcessTablePainter` 缓存、`ProcessTable.UpdateSemanticRows` | AUD-22、AUD-23 |
| F-20 | P2 | GPU/PDH/WorkUnit/网络每拍新建字典/标签/对象；GPU 进程显存按 PID 汇总多适配器；元数据预取每拍全表两遍扫描、manifest 重试淘汰不清理插入队列；历史写入/查询连接与执行器开销叠加 | `PdhGpuSource`、`PdhWorkUnitSource`、`DiskMetricsSource`、`NetworkMetricsSource`、`ProcessMetadataService`、`SqliteHistoryStore`、`Program` 启动时同步打开历史库 | AUD-16、AUD-17、AUD-19 |

### 1.2 静态数据搬运估算（需实测确认）

- `ProcessColumns` 有 42 个数组：约 1 个 `ProcessKey[]`（16 B/行）、15 个字符串数组（120 B/行）、9 个 `double?[]`（144 B/行）、8 个 `long?[]`（128 B/行）、其余约 44 B/行，合计约 **452 B/行**。
- 正常前景刷新一拍至少有：`BuildColumns` 写列 + `_baseColumns.CopyFrom` + UI `CopyFromExcludingPid` 的整表复制/左移；500 进程约 0.68 MB/拍、1000 进程约 1.36 MB/拍、5000 进程约 6.8 MB/拍被额外复制/写入（不含采集原始数组）。
- 常驻线程：采样线程 1、每源 `SourceWorker` 最多 7、历史写线程 1、ETW 线程（网络/进程生命周期）最多 2；另有按需创建的 `DedicatedAsync` 线程和 AwAUI/运行时线程。空闲唤醒源包括 ShellPage 200 ms 定时器、历史 writer 50 ms 超时、托盘/监视器（启用时）1 s 定时器。
- 这些是静态推导，不是性能结论；所有优化必须按 `AUD-00` 建立同机 A/B 基线后验证。

## 2. 目标架构

### 2.1 五条硬原则

1. **单一写入者、不可变发布**：采样器独占可变采样状态；发布后的 `ProcessSnapshot` 只读。连接页、动作、诊断、UI、历史只读快照或明确租约，绝不复用/改写已发布列缓冲。
2. **有界复用执行器**：删除“每次调用新建 OS 线程”的 `DedicatedAsync` 语义，改为按领域划分的固定有界 worker 队列；请求具备单飞、最新值胜出、取消令牌、结果 generation 校验；阻塞 native 调用不占 UI 线程或共享线程池。
3. **事件驱动调度**：UI 只在快照发布、用户操作或一次性截止时间到达时工作；清理 200 ms/50 ms 常驻轮询、隐藏/后台时 UI 定时器；所有 UI 状态由 UI 线程单写者串行更新。
4. **结构共享与最小搬运**：列式快照保持 SoA，但消除同一数据的多份整表副本；基础 NT 列不可变，可选源以叠加层/视图呈现；元数据/身份列共享；所有池和缓存按字节预算裁剪并正确清理引用。
5. **历史真实可解释**：写入失败必须可观察；清理按实际释放空间与保留规则执行；时间窗/网络字节按真实采样间隔和分辨率计算；真实 0 与 N/A 严格区分；历史采样与热环/磁盘解耦。

### 2.2 目标数据流

```
Windows 采集源（NT / PDH / ETW / WinRT 窄例外）
        │  单写者/只读快照提供者
        ▼
有界执行器（源采样、历史 IO、管理/元数据按领域隔离）
        │
        ▼
ProcessMetricsTracker ──► 不可变 SnapshotFrame（基础列 + 可选叠加层）
        │                         │
        │                         ├─► ProcessSnapshotStore（最新租约，不覆写）
        │                         ├─► 历史采集队列（去重/增量 Top-N） ─► 热环 / SQLite 写线程
        │                         └─► 诊断/规则/泄漏（只读租约）
        ▼
UI 单写者（dispatcher）：持有当前租约/索引投影 ─► ProcessView（结构模型与指标分离）
        │                                        └─► DrawingSurface paint / 直接绑定
        └─► 一次新鲜度截止时间 + 页面可见性事件（无 200 ms 轮询）
```

### 2.3 当前 → 目标的关键变化

| 领域 | 当前 | 目标 |
|---|---|---|
| 快照读取 | 多个调用者共享可变 `NativeProcessSnapshotSource`；UI 复制到双缓冲 | 采样器独占可变源；只读 `IProcessSnapshotProvider`；UI 持租约或不可变投影 |
| 发布 | 先算状态后二次读 `.Latest`；事件在发布锁内同步执行 | 一次性捕获不可变 `SourceBundle`；发布后通知；观察者入队 |
| 线程 | 每调用新建 `DedicatedAsync` 线程；每个源常驻线程 | 固定有界执行器 + 复用队列；仅保留必要 native 隔离线程 |
| 刷新 | 200 ms 定时器 + dispatcher 两路并发进入 `AppModel` | UI 单写者事件驱动 + 一次性 freshness deadline |
| 列复制 | 每拍 `_baseColumns`、UI 缓冲、PID 0 左移多份复制 | 结构共享/叠加层；无整表复制；PID 0 在采集边界建模 |
| 历史 | 同步观察者在发布锁内全排序；写入失败静默成功；容量清理盲删整天 | 异步去重采集；失败可观察/重试；增量真空与目标字节清理 |
| 历史查询 | 4–5 线程、每查询新连接、无 generation | 有界读取 worker、连接复用、批量查询、请求 generation |
| 本地化 | 模板未命中先分配捕获数组、线性扫描、多层 `Apply` | 前缀/长度索引、零分配预检、缓存、单次翻译 |
| 性能页/表 | 每拍重建资源/序列数组；缓存阈值全清 | 零复制环视图、仅活动页构建、paint-only/DrawingSurface、LRU/窗口缓存 |

## 3. 分阶段路线与阶段门

| 阶段 | 任务 | 退出条件（必须全部满足） |
|---|---|---|
| 阶段 0：基线冻结 | AUD-00、AUD-01 | 固定提交与机器信息；构建/测试/格式/AOT/性能原始数据归档；每拍分段计量可用且无误导；每个缺陷有失败测试计划 |
| 阶段 1A：阻断性修复 | AUD-02、AUD-03、AUD-04、AUD-05、AUD-06 | 无共享源并发/UI 同步阻塞；历史失败可观察；容量清理不误删且能验证实际释放；有界执行器可用 |
| 阶段 1B：正确性收口 | AUD-07、AUD-08、AUD-09、AUD-10、AUD-11、AUD-12 | 所有 P0/P1 数据正确性测试通过；发布/历史/PID 归属/快照池并发压力通过；PID 0 单一模型落地 |
| 阶段 2：调度与存储 | AUD-13、AUD-14、AUD-15、AUD-16、AUD-17 | 无每调用线程/空闲轮询；历史查询/写入达到目标延迟且无旧结果覆盖；启动不因历史库同步阻塞 |
| 阶段 3：数据搬运与 UI | AUD-18、AUD-19、AUD-20、AUD-21、AUD-22、AUD-23 | 复制量/分配量下降有 A/B 证据；本地化/性能页/进程表 P95 与分配指标不回退并达到既定目标；黄金与行为等价 |
| 阶段 4：收口 | AUD-24 | 全量门禁、AOT 发布、性能对比、文档/验证记录/ADR 全部完成；未验证项明确列出 |

依赖关系：`AUD-00 → AUD-01`；`AUD-00 → AUD-02/03/04/05`；`AUD-06 → AUD-07/13/14/16`；`AUD-03 → AUD-11/12/20`；`AUD-08 → AUD-09`；`AUD-12 → AUD-20/22`；`AUD-06 → AUD-18/19`；所有任务在 `AUD-24` 汇总验证。

---

## 4. 任务清单

### AUD-00 基线冻结、验证矩阵与性能探针门禁（P0，规模 M，无依赖）

- [~] 状态：部分完成（已记录基线 `a2ce5ee`：Release 构建通过、450/450 测试、格式通过与最终验证数据；未在首轮改动前采集全量性能/黄金基线，故首轮无同会话改前 A/B；第二轮残余项已以 `b6b5d22` 源码提取基线完成同机 A/B（见验证记录 §61），原始未采集部分保持诚实限制）
- 目的：在修改前固定当前 `HEAD`、环境、测试与性能基线，避免用旧产物或缓存掩盖回归，并为每个任务确定可复现判据。
- 文件：
  - 修改（执行时）：`docs/wintask-0.4.0-verification.md` 或新验证记录章节、`docs/wintask-test-performance-plan.md`（如需补充测点）
  - 使用现有：`tests/WinTask.Performance/Program.cs`、`tests/WinTask.StartupProbe/Program.cs`、`scripts/measure-cold-start.ps1`、`scripts/soak.ps1`、`tests/WinTask.ArchitectureTests`
- 步骤：
  1. 记录 `HEAD`、Windows 版本、CPU/内存/存储、.NET SDK/AwAUI/SQLite 版本与发布配置（`PublishAot=true`）。
  2. 运行并归档当前全量结果：`dotnet restore WinTask.slnx --locked-mode`；Release 构建；`dotnet format --verify-no-changes`；串行全量测试（记录总数/失败/跳过）；AOT 发布与冒烟；性能冒烟（1000 行）与启动探针；按现有门禁记录冷/热启动、切页、滚动、排序、UI tick、空闲 CPU/工作集/私有字节/线程/句柄。
  3. 固定本次审计发现的 20 项根因对应测试名与命令；明确哪些基准需物理基准机、哪些仅合成夹具，不得把合成测试当真实 Windows 证据。
  4. 归档原始 JSON/日志/产物路径与 SHA-256；确认没有复用历史 `artifacts/`、`TestResults/`、`docs/screenshots/` 产物。
- 验收：基线记录可在验证文档复核；每个后续任务都有“验证命令 + 通过判据”；无源码行为改变。
- 回滚：文档性改动可直接撤销。

### AUD-01 修正性能计量与分段观测（P0/P1，规模 M，依赖 AUD-00）

- [x] 状态：已完成（分配量按同线程区间分段测量且非负；新增 BuildColumns/SourceWait/ColumnCopy/Publish/Refresh/HistoryEnqueue/SQLite 查询与写入分段计时并接入诊断；删除未使用 FrameMs/ColumnRefreshCopyMs；测试见 EngineCoreTests/SamplingFreshnessTests）
- 目的：当前 `SamplingAllocatedBytes` 跨 `await` 用 `GC.GetAllocatedBytesForCurrentThread()` 相减，线程切换后不可信；`FrameMs`/`SourceMs`/`LeaseLeaks`/`QueueDropped`/`RejectedResults` 等字段无写入方；`UiTickMs` 只测 `ShellPage.Build`，不代表整帧。必须先修度量，否则后续优化无法判定。
- 文件：`src/WinTask.Engine/PerformanceMeters.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/ProcessTablePainter.cs`、对应测试/探针。
- 步骤：
  1. 为分配量测量建立同线程同步区间（或在跨线程时记录线程 ID 并跳过/分段；禁止负值累计）。
  2. 让所有已暴露 meter 有真实写入/读取方，或删除/标记实验性字段；修正诊断文本与探针字段。
  3. 增加同步分段计时：采样触发/等待、`BuildColumns`、列复制、快照发布、UI 刷新复制、视图构建、布局/绘制、历史入队、SQLite 查询/写入；计时使用单调时钟，避免在热路径引入字符串分配。
  4. 测试：跨线程异步采样时分配计数非负且不把其他线程分配算入；固定同步工作量的分段计时非零且单调；诊断输出字段与写入一致。
- 验收：采样探针中 `allocSamplingMb` 可信；诊断/探针不再报告永远为 0 的假指标；新增观测对 UI/采样预算影响可测且不成为新瓶颈。
- 回滚：观测字段可独立关闭，不允许改变采样/业务行为。

### AUD-02 统一共享快照源：单写多读、禁止 UI 同步读取（P0，规模 L，依赖 AUD-00）

- [x] 状态：已完成（`ILatestSnapshotSource` 由 `SnapshotStore` 提供；连接/动作服务读不可变租约或隔离源并串行化；`NativeProcessSnapshotSource` 内含读锁；多数入口已迁领域 worker）
- 根因：F-01。`NativeProcessSnapshotSource` 的 `_processBuffer`/`_nameCache`/`_visibleWindowPids`/CPU 基线均无锁；`WindowsPlatformServices` 把同一实例交给采样器、`WindowsConnectionStore`、`WindowsProcessActionService`；`ReadAsync` 同步执行 `ReadCore`，连接/动作入口可阻塞 UI 或与采样竞争。
- 文件：`src/WinTask.Windows/WindowsPlatformServices.cs`、`src/WinTask.Windows/NativeProcessSnapshotSource.cs`、`src/WinTask.Windows/WindowsConnectionStore.cs`、`src/WinTask.Windows/WindowsProcessActionService.cs`、`src/WinTask.Desktop/Program.cs`、`tests/WinTask.Windows.IntegrationTests`、`tests/WinTask.Engine.Tests`。
- 步骤：
  1. 先写并发压力测试：同一 `NativeProcessSnapshotSource` 上采样线程与连接/动作调用同时运行，断言无异常、名称/窗口/CPU 连续且不丢基线；旧实现应可复现竞争/基线错乱。
  2. 定义只读快照提供接口（例如 `IProcessSnapshotProvider.TryGetLatest`/租约读取，具体名在 ADR 中锁定）；采样器独占可变源，连接/动作/诊断改读不可变快照或独立单飞只读服务。
  3. `WindowsConnectionStore.QueryAsync` 不再调用采样器的 `ReadAsync`；从当前快照按 `ProcessKey` 获取进程身份（无法验证身份时按未知处理，不按裸 PID 误归）。
  4. `WindowsProcessActionService` 的进程树/Explorer 重启验证改读同一只读快照或在有界执行器中使用隔离只读源；禁止在 UI 线程执行任何快照读取。
  5. 若确有独立快照需求，使用独立实例并串行化/缓存，不复用采样器实例。
- 验收：并发压力测试、采样连续性测试、动作树验证测试通过；UI 线程不执行 `NtQuerySystemInformation`/`EnumWindows`；连接页进程归属按 `ProcessKey` 正确；无共享字典/缓冲区并发访问。
- 回滚：按调用方逐个切回旧实现前先保留只读服务，不允许退回共享可变源。

### AUD-03 UI 单写者刷新与不可变快照租约/投影（P0，规模 L，依赖 AUD-00）

- [x] 状态：已完成（删除 `_viewBuffers`；UI 持租约投影 + 一代宽限租约；`PostToUi` 单写者 + `_refreshGate`；删除 200 ms 常驻定时器，改为事件驱动 + 一次性新鲜度/页面 deadline）
- 根因：F-02、F-16。`ShellPage` 同时用 ThreadPool 定时器（200 ms）与 dispatcher 投递 `SnapshotPublished` 刷新 `AppModel`；`RefreshFromSnapshot` 无锁操作双缓冲/分组模型；旧 `SnapshotView` 指向可被后续刷新覆写的 `_viewBuffers`。
- 文件：`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.Domain/Snapshot.cs`、`src/WinTask.Engine/SnapshotStore.cs`、`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ProcessTable.cs`、Headless 测试。
- 步骤：
  1. 先写 Headless/并发测试：制造快照发布、定时器刷新、UI dispatcher 刷新同时发生，断言刷新序列单调、分组模型与行键一致、UI 构建期间读取的列不被覆写、旧视图释放前不会被复用。
  2. 将 `AppModel` 所有状态/缓冲/分组模型修改限定在单一 UI 线程（或单一串行队列）；`RefreshFromSnapshot` 检查调用线程或投递到 dispatcher，禁止后台直接改 `Snapshot.Value`/`_groupingModel`/`_viewBuffers`。
  3. 删除常驻 200 ms 刷新定时器：`SnapshotPublished` 只发轻量通知；新鲜度过期用一次性定时器按 deadline 调度；间隔/可见性/暂停变化时重排；最小化/后台/暂停时停止 UI 定时器。
  4. 移除 `_viewBuffers` 整表拷贝：UI 持当前 `SnapshotLease` 或不可变 `SnapshotView`/索引投影；切换快照时原子替换并释放旧租约；需要长期保留的数据使用独立不可变副本。
  5. 保留 `ProcessTable.Sync` 的增量更新语义；对 `ProcessPage`/`Snapshot.Value` 的读取建立清晰租约边界，保证渲染期间快照有效。
- 验收：并发/Headless 压力测试通过；无数据撕裂/旧序列回退/分组模型引用损坏；隐藏/暂停时无 200 ms 唤醒；进程/性能/历史页黄金或行为等价测试通过（如视觉变化需按流程重生成并人工核对）。
- 回滚：单写者与租约是后续任务基础，若需回退只能整体回退本阶段，不恢复后台并发写模型。

### AUD-04 历史写入失败传播、重试与计数（P0，规模 M，依赖 AUD-00）

- [x] 状态：已完成（3 次有界重试 + 丢弃计数 + 持久 LastError/PartialData；Flush/Append 失败传播；`HistoryStatus` 新增 FailedWrites/RetriedWrites；测试 `Write_failure_is_reported_retried_and_not_counted_as_written`）
- 根因：F-03。`WriterLoopCore` 回滚后仍累加 `_writtenBatches`；`CompleteFlushWaitersLocked`/`FlushAsync` 一律成功；失败批次丢失无审计。
- 文件：`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Engine/HistoryRecorder.cs`、`src/WinTask.Engine/HistoryService.cs`、`tests/WinTask.Engine.Tests/HistoryStoreTests.cs`、`StorageTests.cs`、`ManifestRetryTests.cs`。
- 步骤：
  1. 用测试数据库触发器/故障注入（例如在 `frames` 插入时 `RAISE(ABORT)`）或可测试写失败钩子，先写失败测试：事务回滚后 `AppendAsync`/`FlushAsync` 不得报告成功，失败批次计数递增，`WrittenBatches` 不增长。
  2. 明确写入契约：成功/失败/丢弃分别计数；失败批次进入有界重试或记录明确丢弃并暴露到 `HistoryStatus`；重试有退避和上限，不无限阻塞写线程。
  3. 修正 `FlushAsync` 返回值和 `CompleteFlushWaitersLocked` 语义，区分“已成功落盘”与“已处理但失败”；关闭/Dispose 时对未落盘批次有明确结果。
  4. 确保失败恢复后 `PartialData`/错误状态不会无痕清除；保留最近错误与累计失败数供 UI/诊断查看。
  5. 压力测试：持续写入、事务失败、恢复、关闭、队列溢出；验证队列容量、丢弃策略和线程退出。
- 验收：失败路径测试旧实现失败/新实现通过；`HistoryStatus` 可解释失败；不丢数据静默成功；全量历史测试通过。
- 回滚：保留旧批次格式与 schema；失败重试策略可配置为仅上报丢弃（需记录原因），但不能回退到伪成功。

### AUD-05 容量清理与保留策略安全化（P0，规模 M，依赖 AUD-00、AUD-04）

- [x] 状态：已完成（`auto_vacuum=INCREMENTAL`+迁移 VACUUM；按段删除后 `incremental_vacuum`+WAL truncate 并以实际文件大小判定；未缩小即停止并返回 SizeTargetMet/CapacityStopReason；测试 `Capacity_cleanup_deletes_only_needed_oldest_data_and_shrinks_file`）
- 根因：F-04。`EnforceSizeCap` 仅依据 SQLite 主库+WAL+SHM 文件大小循环删除整天，`DELETE` 不收缩主库，可能连续删多天；`DeleteOldestWholeDays` 未使用。
- 文件：`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Domain/HistoryModels.cs`、`src/WinTask.Engine/HistoryService.cs`、`tests/WinTask.Engine.Tests/HistoryStoreTests.cs`、相关设置/验证。
- 步骤：
  1. 先写失败测试：构造多天历史，设置仅比当前数据库略小的 `MaxSizeBytes`，旧实现应复现多天/全部删除或无法满足；新实现后断言只删除所需最老数据、保留天数/最新数据不丢、文件大小实际下降。
  2. 建库/迁移时启用合适的空间回收策略（如 `auto_vacuum=INCREMENTAL`，对已有库按迁移/受控 `VACUUM` 处理并记录兼容性）；清理后执行受控 `incremental_vacuum`/checkpoint，并以实际文件大小 + 高水位评估是否继续。
  3. 明确 `DeleteOldestWholeDays` 与精确清理语义：按时间/行数/字节目标选择删除范围；单次删除上限、循环上限与失败退出原因写入结果；不在未释放主库空间时盲目继续删下一天。
  4. 清理/聚合与写入线程的并发协调：写事务与 retention 互斥/顺序明确；避免 `BEGIN IMMEDIATE` 长时间阻塞或 SQLITE_BUSY 静默失败。
  5. 将 retention/聚合移到后台执行器（见 AUD-06/07），UI 只接收结果。
- 验收：容量测试证明文件实际缩小且删除量有界；7/30 天保留与分钟聚合正确；无锁死/忙等；现有历史查询仍返回正确时间范围。
- 回滚：保留旧库兼容；若新空间策略不适用目标 SQLite，可保留安全删除上限并明确“未满足大小目标”而不是继续盲删。

### AUD-06 有界可复用后台执行器替换线程即发即弃（P0/P1，规模 L，依赖 AUD-00）

- [x] 状态：已完成（`BoundedWorkerDispatcher` + 8 个 `WorkDomain` 池；`DedicatedAsync` 改为复用池；有界队列/拒绝/取消/停止语义与 3 项 Domain 测试；线程数与队列诊断计数）
- 根因：F-05、F-12。`DedicatedAsync.RunAsync` 每次创建新 `Thread`；无法取消已开始阻塞动作；历史加载、管理页、元数据、图标、文件占用等大量调用导致线程 churn。
- 文件：新增 `src/WinTask.Domain` 或 `src/WinTask.Engine` 的 `BoundedWorkerDispatcher`/等价类型（具体位置由架构 ADR 决定）；修改 `DedicatedAsync.cs` 及所有调用点：`ProcessMetadataService`、`ProcessIconCache`、`ProcessFlagCache`、`HistoryService/SqliteHistoryStore`、`AppModel`、`WindowsConnectionStore`、`WindowsProcessActionService`、`WindowsFileOccupancyProbe`、`WindowsServiceStore/StartupStore`、`HardwareInfoSource` 等。
- 步骤：
  1. 先写测试：N 个并发请求最多使用固定数量工作线程；队列有界且返回明确拒绝/合并策略；取消后未开始任务不执行，已开始阻塞任务结果不提交；停止时不再创建线程。
  2. 定义领域队列（历史读、历史写/维护、管理查询、元数据/图标、动作/文件占用；具体数量在 ADR 固定），支持优先级/最新值合并/单飞，所有任务携带取消令牌和 generation。
  3. 将 `DedicatedAsync` 迁移为有界执行器（保留 tokio 兼容语义的适配层或删除，避免保留两套线程模型）；禁止热路径 `new Thread`。
  4. 确保 native 阻塞 worker 与 Task 线程池隔离，避免阻塞池饥饿；队列关闭/异常处理/未观察异常有测试。
  5. 增加诊断计数：队列深度、执行耗时、拒绝/合并数、当前线程数。
- 验收：线程数随并发请求数不线性增长；历史/管理/元数据调用在测试中不创建新线程；取消/关闭测试通过；性能探针线程数与分配下降。
- 回滚：若某领域不兼容可临时给该领域独立小池，但不得恢复每调用新线程。

### AUD-07 同步重 I/O 全后台化（P0，规模 L，依赖 AUD-06）

- [x] 状态：已完成（元数据在 Metadata worker 解析；连接/动作/服务/启动/高级/诊断/签名/窗口/硬件/清理迁移领域 worker；历史服务门面调用走 HistoryRequest，SQLite 读/写走 HistoryRead/HistoryWrite；命令执行走 Actions）
- 根因：F-05。详情元数据、连接页、动作树/Explorer、历史导出/导入/状态/保留均在 UI 线程执行同步工作。
- 文件：`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/AppModel.History.cs`、`src/WinTask.UI/AppModel.Management.cs`、`src/WinTask.Engine/ProcessMetadataService.cs`、`src/WinTask.Engine/HistoryService.cs`、`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Windows/WindowsConnectionStore.cs`、`src/WinTask.Windows/WindowsProcessActionService.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、相关 Headless/Engine 测试。
- 步骤：
  1. 为阻断 UI 路径写测试：使用阻塞 fake resolver/连接/导出器，断言调用 `LoadMetadataAsync`/`ExportHistoryAsync`/`ImportHistoryAsync`/`LoadConnectionsAsync`/动作执行后，UI 线程在阻塞完成前可继续运行（或用同步上下文/线程 ID 断言）。
  2. `ProcessMetadataService.GetOrResolveAsync` 不在锁内调用 resolver；只登记 `_inFlight` 后把解析提交给有界执行器；缓存命中可同步返回。
  3. `LoadMetadataAsync`、连接页 `QueryAsync`、动作树/Explorer 验证改走后台执行器；连接页优先使用当前快照而非再次读 NT 源。
  4. 历史 `ExportWtTraceAsync`/`ImportWtTraceAsync`/`ApplyRetentionAsync`/`GetStatusAsync`/删除全部经后台执行；UI 显示进行中状态并防止重复点击/旧结果覆盖。
  5. 元数据解析器保持纯后台 worker 调用；若底层 resolver 返回同步 `ValueTask`，调用方必须在提交给 worker 后才执行，不能先同步执行再 await。
- 验收：所有列出的 UI 入口不再在 UI 线程执行 native/SQLite/压缩/哈希；阻塞测试在旧实现失败、新实现通过；取消/关闭无 UI 卡死；现有功能测试通过。
- 回滚：按入口逐个回退前必须先保留后台化和失败提示，不允许退回 UI 同步。

### AUD-08 发布快照一次性捕获 SourceBundle 与观察者解耦（P1，规模 M，依赖 AUD-03、AUD-06）

- [x] 状态：已完成（一次性捕获 `_slotBuffer`；发布成功后才推进序列/时间；释放 publish gate 后交给有界通知泵；观察者阻塞测试与分段计时测试通过）
- 根因：F-06。`SamplingCoordinator.PublishSnapshot` 先算状态后二次读 `.Latest`；`SnapshotPublished` 在 `_publishGate` 内同步通知 `HistoryRecorder` 等观察者。
- 文件：`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.Engine/SourceWorker.cs`、`src/WinTask.Engine/SourceSample.cs`、`src/WinTask.Engine/HistoryRecorder.cs`、`tests/WinTask.Engine.Tests/SamplingFreshnessTests.cs`、`WorkUnitSamplingTests.cs`。
- 步骤：
  1. 写测试：在状态计算与取值之间注入迟到 worker 完成（可控 barrier/测试源），旧实现应出现状态/值时间戳不一致；新实现必须使用同一 immutable `SourceBundle`，一份快照内状态、值、序列、时间戳完全一致。
  2. `PublishSnapshot` 入口一次性抓取所有 worker `Latest` 及来源状态到局部不可变 bundle；后续构建只用该 bundle；删除二次 `.Latest` 读取。
  3. `_publishedSequences`、`_lastRegularTick` 仅在 `_store.Publish` 成功后更新；异常路径释放/归还 rented snapshot，确保不泄漏。
  4. 将 `SnapshotPublished` 改为发布后通知并在释放 `_publishGate` 后触发；观察者只拿到租约/只读句柄或轻量引用，重工作入队后台；禁止任何订阅者在发布锁内做同步长任务。
  5. 补充诊断：记录发布所用 bundle 序号与快照序列，便于测试确认无重复/错配。
- 验收：迟到完成测试、发布/补充发布并发测试、观察者阻塞不延迟下一拍测试通过；不再出现值/状态/时间戳错位。
- 回滚：若事件异步化需要兼容旧订阅者，先确保所有观察者迁移后再切换，不保留锁内重订阅者。

### AUD-09 历史采集去重、stale/supplementary 隔离与增量 Top-N（P1，规模 M，依赖 AUD-08）

- [x] 状态：已完成（NT 非 Fresh/重复时间戳帧跳过并计数；Top-N 有界插入选择；热环单调/清理引用；事件检测去重；暖写单调节拍；历史采集在通知泵线程执行；测试覆盖热环单调/引用清理与去重路径）
- 根因：F-07。`HistoryRecorder.Capture` 在采样线程同步 `Sort` 全量进程；未检查 NT Fresh/时间戳，stale replay 和 supplementary 以旧时间戳重复写热环。
- 文件：`src/WinTask.Engine/HistoryRecorder.cs`、`src/WinTask.Engine/HotHistoryRing.cs`、`src/WinTask.Engine/HistoryEventDetector.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`、历史相关测试。
- 步骤：
  1. 写测试：NT Stale 连续发布、supplementary 发布、正常恢复后，热环/事件/磁盘不重复记录同一旧帧；记录仅在新基础时间戳/新 NT 序列时发生。
  2. `HistoryRecorder` 接收发布元数据（是否 fresh NT、基础时间戳、序列、supplementary/stale 标志）或在快照/通知中携带；非 fresh/重复帧跳过热环、事件与 warm 写入。
  3. 热环每拍 Top-40 用有界选择/堆，不再全量 `List.Sort`；每 5 秒 warm 写入按需做部分选择；排序/聚合移出发布锁，放到历史 worker（依赖 AUD-06）。
  4. 修复热环/去重边界：`Record` 覆盖旧槽时清理剩余样本文本引用；`Clear` 清理 `_samples` 引用；按时间戳单调推进避免重复/倒退覆盖。
  5. 历史事件检测不重复处理同一时间戳；warm 写入节流使用单调时间或时间戳序列，避免墙上时钟回拨。
- 验收：重复/stale/supplementary 测试通过；发布锁内无历史排序；热环 600 槽保持单调真实时间样本；采样分配与延迟改善有基线对比。
- 回滚：保留旧数据格式；去重策略可通过测试开关对照，但不能重新允许重复写旧帧。

### AUD-10 PID 复用身份校验与 ETW readiness 语义（P1，规模 M，依赖 AUD-08）

- [x] 状态：已完成（`PerProcessNetworkBatch.IsReady` + ETW 首拍/重置/长间隔未就绪 N/A；tracker PID 复用拒绝 GPU/网络归属并测试；真实零仍为 0）
- 根因：F-08。GPU/网络按 PID 查表；ETW 首拍/重置返回成功空 map，tracker 将缺失 PID 写 0。
- 文件：`src/WinTask.Domain/RawSamples.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Windows/EtwNetworkSource.cs`、`src/WinTask.Windows/PdhGpuSource.cs`、`src/WinTask.Windows/GpuEngineAggregation.cs`、相关测试。
- 步骤：
  1. 写失败测试：同 PID 不同创建时间复用，旧 PID 的 GPU/网络样本不得赋给新进程；ETW 首拍/Reset/超过最大间隔后进程网络列为 N/A 而非 0；真实观测到零流量仍为 0。
  2. 为 `PerProcessNetworkBatch`/进程样本增加就绪或基线标志（与 `GpuBatch.IsReady` 对齐），或让源在未就绪时返回 Unavailable/空且 tracker 不写 0。
  3. GPU/网络字典键升级为 `ProcessKey`，或在样本中携带创建时间并在 tracker 按当前 `ProcessKey` 校验；源不能提供身份时明确丢弃/标为 `Unknown`，不按裸 PID 误归。
  4. `ApplyOverlays` 同步修复；保持无样本但有就绪源的进程真实 0 语义与测试。
  5. 增加 PID 复用时序测试、首拍/恢复/超时测试。
- 验收：上述测试通过；所有 GPU/网络/CPU 归属按 `ProcessKey`；没有伪造 0。
- 回滚：如果 ETW/PDH 源无法立即携带身份，先启用 readiness 修复假 0，再完成身份键迁移；不得保留按裸 PID 误归。

### AUD-11 快照池引用安全与峰值容量回收（P1，规模 M，依赖 AUD-03）

- [x] 状态：已完成（SnapshotStore 单锁发布/获取消除 ABA；池回收裁剪超 2048 超额数组，`_baseColumns` 同步收缩；并发发布/获取压力测试与池修剪测试通过）
- 根因：F-10、F-16。`AcquireLatest` 读裸指针后 `AddRef`，与 `Return`/`Rent` 的普通 `_refCount=1` 重置存在 ABA 窗口；池化快照/列数组峰值容量不收缩。
- 文件：`src/WinTask.Domain/Snapshot.cs`、`src/WinTask.Engine/SnapshotStore.cs`、`src/WinTask.UI/AppModel.cs`（移除双缓冲后配合）、`tests/WinTask.Domain.Tests/DomainMetricsTests.cs`、`tests/WinTask.Engine.Tests/EngineCoreTests.cs`、新增并发测试。
- 步骤：
  1. 写并发压力测试：高频发布/获取租约/归还与池复用并发；旧实现应能出现 `RefCount` 异常/租约错误，新实现稳定。
  2. 选择并记录策略（ADR）：快照对象不池化只池化数组，或使用 retired 状态 + CAS/epoch 安全回收；禁止 `PrepareForReuse` 非原子重置引用计数。
  3. 池容量按字节预算/行数上限管理；进程峰值回落后裁剪超额数组；`_baseColumns`/视图投影容量按当前规模收缩；复制/归还清理全部尾部字符串引用。
  4. 测试大进程数峰值后回落到正常规模的私有字节/保留缓冲；无 `LeaseLeaks`/负引用计数。
- 验收：并发测试稳定；峰值后内存可回落（有基线对比）；无池化数据错用。
- 回滚：安全池策略需通过 ADR；若复杂度过高，优先采用“快照对象不池化、数组池化”的简单方案。

### AUD-12 PID 0 展示边界统一与移除 `CopyFromExcludingPid`（P1，规模 M，依赖 AUD-03、AUD-11）

- [x] 状态：已完成（PID 0 在 `ProcessMetricsTracker` 列构建边界排除；`ProcessCountExcludingIdle == Count`；删除 `CopyFromExcludingPid/ShiftLeft` 与 UI 排除复制；原 Domain 用例更新为列复制/清理对照，新增 Engine/Headless 断言）
- 根因：F-11。`CopyFromExcludingPid` 先全列复制再 `ShiftLeft` 再复制；尾部引用未清理；诊断/规则/泄漏仍消费 PID 0。
- 文件：`src/WinTask.Domain/ProcessColumns.cs`、`src/WinTask.Domain/Snapshot.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/LeakDetector.cs`、`src/WinTask.Engine/DiagnosisService.cs`、`src/WinTask.Engine/RuleService.cs`、`src/WinTask.Engine/HistoryRecorder.cs`、`src/WinTask.UI/AppModel.cs`、`tests/WinTask.Domain.Tests/ProcessColumnsTests.cs`、Headless/Engine 测试。
- 步骤：
  1. 写测试：PID 0 不进入展示行、历史 Top/CLI/MCP/诊断/泄漏/规则候选；系统 CPU 仍由系统计数器/明确 accounting 提供；真实进程计数不含 PID 0；缩小行数后尾部字符串引用被清理。
  2. 在采集/列构建边界定义统一的视图模型：例如生成不带 PID 0 的展示列，或 `ProcessSnapshot` 明确区分 `AccountingRows` 与 `DisplayRows`；UI/历史/诊断/规则统一用展示行，CPU 总量不从展示行反推。
  3. 删除 `CopyFromExcludingPid`/`ShiftLeft` 和 `_viewBuffers` 排除逻辑；任何复制只做一次分段拷贝或直接使用不可变视图。
  4. `ProcessCountExcludingIdle` 改为构建时维护的计数/明确字段，移除每次访问的线性扫描。
  5. 回归所有现有 PID 0 Headless/Integration/History 测试并补诊断/规则/泄漏测试。
- 验收：全链路无 PID 0 伪进程；UI 刷新不再双倍复制；尾部引用清理测试通过；计数/托盘/CLI/MCP 一致。
- 回滚：若展示模型需要逐步切换，保留临时开关必须只影响展示过滤，不恢复整表复制补丁。

### AUD-13 采样/源线程与空闲唤醒治理（P1，规模 M，依赖 AUD-06）

- [x] 状态：已完成（采样关闭并行通知 worker 且有界总等待 500 ms；历史 writer 信号阻塞无 50 ms 轮询；健康退避单调时间；Shell 定时器仅事件/一次性 deadline；保留按源隔离 worker 以保护阻塞 native 调用）
- 根因：F-13。7 个 `SourceWorker` 常驻线程、`Dispose` 串行 `Join(250)` 可阻塞关闭；历史 writer 50 ms 超时轮询；ShellPage/托盘/监视器定时器空闲唤醒。
- 文件：`src/WinTask.Engine/SourceWorker.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Desktop/Program.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.Engine/SourceHealthTracker.cs`、相关测试。
- 步骤：
  1. 写测试/探针：空闲时线程数/唤醒次数受控；隐藏/暂停时无 UI 轮询；慢源阻塞时关闭不长期卡住调用线程；源恢复/超时仍正常。
  2. 合并/复用可同步完成的源到有界采样 worker，减少常驻线程/栈；保留必要的 native 阻塞隔离并允许异步取消/超时；`Dispose` 并行通知、只对仍存活线程做有界非阻塞等待，资源回收线程安全。
  3. 历史 writer 改为信号阻塞等待（无 50 ms 轮询），`Dispose` 用 stop 信号唤醒；托盘/监视器定时器按设置和可见性启停；ShellPage 定时器由 AUD-03 处理。
  4. `SourceHealthTracker` 退避改用单调时间（或注入 TimeProvider 单调时间戳），避免墙上时钟回拨。
  5. 记录线程数、唤醒次数、关闭耗时基线对比。
- 验收：空闲 CPU/线程/唤醒指标达到既定目标且无回退；慢源压力/关闭测试通过；采样节奏/新鲜度语义不变。
- 回滚：线程合并若影响源并行度，按源逐个回退到隔离线程，但禁止恢复每调用新线程。

### AUD-14 历史查询架构：连接复用、批量 SQL、请求 generation 与导入副本只读（P1，规模 L，依赖 AUD-06、AUD-07）

- [x] 状态：已完成（只读连接池 2 连接；状态合并单 SQL；Top 进程阶段二单 SQL 聚合全部键；导出/导入/保留/删除后台 worker；AppModel generation 丢弃过期范围/源结果并测试；导入副本不轮询）
- 根因：F-14。历史加载每条查询新建只读连接；状态查询多表 COUNT/MIN/MAX；Top 进程二次循环 20 次查询；旧请求可覆盖新范围/数据源；导入只读副本仍每 10 秒轮询。
- 文件：`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Engine/HistoryService.cs`、`src/WinTask.UI/AppModel.History.cs`、`src/WinTask.UI/AppModel.Management.cs`、`tests/WinTask.Engine.Tests/HistoryStoreTests.cs`、Headless 历史测试。
- 步骤：
  1. 写测试：切换范围/搜索/导入源时旧请求完成后不得写入新状态；只读导入副本激活后不因轮询重复查询；并发查询不争用/泄漏连接；错误状态不被旧请求覆盖。
  2. 历史读使用固定 1–2 个只读连接（或受控连接池）与有界读取 worker；取消时在 SQL 执行前/结果提交前检查 token/generation；`LoadHistoryCoreAsync` 返回前验证当前 generation/源/范围。
  3. 状态统计缓存/增量维护，避免每次全表多 COUNT/MIN/MAX；Top 进程阶段二合并为一次查询（CTE/窗口函数/批量 key）；查询计划/索引在基线数据上验证。
  4. 导入副本（`IHistoryService` with `startMaintenance:false`/只读 store）激活时加载一次，禁止 `TickPages` 10 秒重复加载；实时历史按实际新数据时间戳或 10 秒节流触发。
  5. 保持查询语义（N/A、时间范围、Limit）并用既有测试 + 新并发测试验证。
- 验收：历史加载线程/连接数不随查询数增长；旧结果覆盖测试通过；查询 P95/分配较基线改善；导入副本无重复轮询。
- 回滚：查询批处理若改变结果顺序/聚合，保留原 SQL 语义测试为准，不回退到每查询新连接。

### AUD-15 历史指标时间语义：网络零值、采样间隔与分钟聚合（P1，规模 M，依赖 AUD-00、AUD-09）

- [x] 状态：已完成（`FromSystemMetrics` 真实 0/null 区分；schema v2 `interval_seconds` + v1 回退；记录 tick/暖写实际间隔；热环/SQLite 按实际间隔积分网络字节，分钟聚合写 60 s；新增 Domain/Engine 三项测试）
- 根因：F-09。网络全零适配器求和得到 null；热环/SQLite 固定乘 5 秒；分钟聚合按平均 Mbps 却按 5 秒折算；分配计量问题见 AUD-01。
- 文件：`src/WinTask.Domain/HistoryModels.cs`、`src/WinTask.Engine/HotHistoryRing.cs`、`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/HistoryPage.cs`、相关测试。
- 步骤：
  1. 写测试：所有适配器真实 0 吞吐→帧字段为 0；无适配器/源不可用→null；不同采样间隔（0.5/1/2/5 秒）和分钟聚合行换算为正确字节量；历史 Top 网络值与样本积分一致。
  2. 快照/样本中保留采样间隔或时间戳差值，网络字节按 `Mbps * 125000 * 实际秒数` 或直接累加字节；热环与 SQLite 查询/聚合使用同一口径；分钟行按 60 秒代表区间计算。
  3. `HistoryFramePoint.FromSystemMetrics` 按适配器有效性判断真实 0/N/A；无数据与零值测试固定。
  4. 保持指标口径与 `docs/wintask-metrics-spec.md` 同步更新。
- 验收：新增测试通过；历史曲线/网络字节与原始样本积分一致（误差在约定范围）；不出现虚假 null/低 12 倍。
- 回滚：数据格式尽量兼容；若需 schema 版本迁移，按 storage 版本规则执行并保留旧数据读取测试。

### AUD-16 历史 SQL/写入/聚合与启动路径治理（P1/P2，规模 M，依赖 AUD-04、AUD-05、AUD-14）

- [x] 状态：已完成（历史打开/迁移/checkpoint 移至 Desktop 启动后台任务，`DeferredHistoryService` 占位并保证退出有序释放；写批事务/prepared 复用保持；状态与 Top 查询合并；保留/导出/导入/聚合后台 worker）
- 根因：F-14、F-20。历史写入每批执行大量单条 prepared `ExecuteNonQuery`；启动时同步打开历史库并 `wal_checkpoint`；retention/聚合/导出与写线程耦合。
- 文件：`src/WinTask.Storage/SqliteHistoryStore.cs`、`src/WinTask.Engine/HistoryService.cs`、`src/WinTask.Desktop/Program.cs`、`src/WinTask.Desktop/DesktopBootstrap.cs`、测试与性能探针。
- 步骤：
  1. 基线测量 7 天合成数据集写入吞吐/事务耗时/私有字节/启动时间；新增测试覆盖批量事务边界、失败回滚、关闭时 flush 和新 schema/迁移。
  2. 批次写使用事务内批量执行/参数复用（保持参数类型和冲突语义）；减少无意义 `INSERT OR REPLACE` 宽表更新与重复字符串绑定；保持单写线程顺序。
  3. 启动时不在创建主窗口前同步 `TryOpen`/`wal_checkpoint`：先显示 UI，再后台打开历史服务；打开失败沿用降级提示且不阻塞采样/UI；首次启用时可懒建库。
  4. retention/聚合/导出使用后台 worker，避免与 UI/采样线程争用；记录锁等待/失败原因。
  5. 验证历史数据完整性、可用性、无句柄/连接泄漏。
- 验收：历史写入/查询/启动探针较基线改善；启动不再被 SQLite 打开/checkpoint 阻塞；现有历史测试全过。
- 回滚：启动懒加载若影响历史可用性提示可保留同步轻量配置加载，但重 SQLite 操作必须后台。

### AUD-17 元数据服务：锁外解析、增量预取与缓存队列修复（P1，规模 M，依赖 AUD-06、AUD-07）

- [x] 状态：已完成（锁内仅缓存/单飞登记，解析走 Metadata worker；LRU 链表+节点与 manifest 淘汰一致；单调候选重试；预取单遍扫描与优先级；异步 drain 不再阻塞 worker；缓存与预取状态同锁原子更新）
- 根因：F-05、F-20。`GetOrResolveAsync` 在 `_gate` 内启动同步 resolver；`RequestPrefetch` 每拍两遍扫描所有进程；manifest 重试淘汰不清理 `_insertionOrder`；预取 drain 每次新建线程。
- 文件：`src/WinTask.Engine/ProcessMetadataService.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`src/WinTask.UI/AppModel.cs`（详情/预取交互）、Engine 测试。
- 步骤：
  1. 写测试：慢 resolver 不阻塞缓存命中/预取登记；过期/淘汰后缓存与插入队列一致；连续 manifest 重试不再提前淘汰活跃条目；取消只影响等待者不破坏其他订阅者结果。
  2. 只在锁内检查缓存/登记 in-flight（`ReferenceEquals` 校验移除），解析与 `Store` 移出锁并提交到元数据专用有界 worker；保持单飞去重。
  3. 预取队列只接收新增/过期/失败重试键，不在每拍全量扫描；缓存淘汰用真实 LRU/时间队列并同步移除插入顺序；manifest 重试使用单调时间。
  4. 详情页 `LoadMetadataAsync` 只等待后台结果，重开详情不重复阻塞；关闭/切换后旧结果不写入当前详情。
- 验收：并发/慢解析/取消/缓存淘汰测试通过；采样线程发布路径不再因元数据锁阻塞；预取队列有界且无重复线程。
- 回滚：单飞/缓存策略可按功能开关回退，但禁止回到锁内同步解析。

### AUD-18 采集直写列、复用原始缓冲与窗口枚举优化（P1/P2，规模 L，依赖 AUD-06、AUD-12）

- [x] 状态：已完成（单次遍历解析 + 复用 `RawProcessSample[]`（`RawProcessBatch.ProcessCount` 标记有效前缀）+ 缓存 CPU 拓扑 + 源读锁；`WindowStateCache` 以 WinEvent 钩子（CREATE/DESTROY/SHOW/HIDE/CLOAKED/UNCLOAKED/MINIMIZE）事件失效可见窗口扫描，2 s 有界 TTL 兜底，无响应状态每拍对已缓存可见窗口调用 `IsHungAppWindow` 轻量探测；钩子不可用回退逐拍扫描保持语义；新增 5 项缓存/失效/TTL/回退回归测试；Windows 探针 nt-snapshot 1,710→1,678 B/读，耗时在噪声内）
- 根因：F-16、F-17。NT 源每拍分配 `RawProcessSample[]`/CPU 核心/NUMA 数组，`CountProcessEntries` 二次遍历；`FillWindowStates` 每拍枚举窗口并做多次 Win32 调用。
- 文件：`src/WinTask.Windows/NativeProcessSnapshotSource.cs`、`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.Domain/RawSamples.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`、性能探针。
- 步骤：
  1. 基线测量进程快照 P50/P95/分配量/工作集（多进程规模 100/500/1000/5000 合成或受控采集）。
  2. 复用进程原始缓冲/解析结果（池化数组或直写 staging 列），去掉每拍全量分配；合并计数与解析遍历；复用 CPU 核心/NUMA 缓冲；缓存拓扑/Windows 目录/窗口状态辅助数据。
  3. 评估 `FillWindowStates` 频率/事件化方案（在不改变可见窗口语义前提下），减少每拍 EnumWindows 和多 Win32 调用；为窗口可见/挂起变化写回归测试。
  4. 保持快照/指标语义与标准权限；不引入隐藏不准确性的缓存（缓存新鲜度需有界）。
- 验收：采样 P50/P95/分配量/工作集较基线改善；进程/窗口归属测试通过；无句柄/线程泄漏；不改变 N/A/CPU 语义。
- 回滚：缓冲复用若引入生命周期复杂性可回退到分配方案，但保留已证明收益且测试充分的子项。

### AUD-19 GPU/PDH/网络/磁盘源去分配与多适配器语义（P2，规模 M，依赖 AUD-10）

- [x] 状态：已完成（明确并测试 GPU 进程显存契约：同一 `(pid,luid)` 重复 PDH 实例按最大值去重不相加，不同 LUID 适配器显存相加为进程总显存；`GpuProcessMemoryAccumulator` 接入专用/共享显存；`BoundedStringPool` LRU（4096）替代满清，GPU 额外引擎类型/GPU n 标签有界 FIFO 缓存；磁盘拓扑预计算显示名/挂载点/文件系统/容量；多适配器与字符串池新增 6 项测试；同机探针 disk 428→304 B、pdh-gpu 8,622→7,383 B、pdh-workunit 482→497 B（噪声内）、nt/network/battery 保持）
- 根因：F-20。每拍新建 GPU 进程样本字典/标签、GPU 进程显存按 PID 汇总多适配器/实例；WorkUnit 实例名缓存清空；磁盘显示名/对象每拍构造；Networking 拓扑缓存已较好但仍需核对分配。
- 文件：`src/WinTask.Windows/PdhGpuSource.cs`、`src/WinTask.Windows/GpuEngineAggregation.cs`、`src/WinTask.Windows/PdhWorkUnitSource.cs`、`src/WinTask.Windows/DiskMetricsSource.cs`、`src/WinTask.Windows/NetworkMetricsSource.cs`、`src/WinTask.Windows/NetworkProbe.cs`、相关集成/单测。
- 步骤：
  1. 写多适配器/多 GPU 进程显存归属测试：明确进程显存是单适配器/总和的契约，不能把不同适配器实例重复相加；GPU 引擎聚合保持物理引擎跨进程求和规则。
  2. 复用预分配字典/列表/显示名称/实例名缓存（有界 LRU/字节预算，不在满时全清）；减少每拍新对象/字符串/标签；保持 PDH 字符串解析零分配路径。
  3. 核对磁盘/网络源每拍字典/列表/格式化成本；对可缓存拓扑/名称按 TTL 或变化失效，不牺牲新鲜度。
  4. 性能探针记录各源 P50/P95、分配量与工作集对比。
- 验收：多 GPU/多适配器测试通过；各源 P95/分配不回退并改善；不伪造 0/N/A；无 PDH 句柄/内存泄漏。
- 回滚：按源独立回退，但保留已验证的零分配解析与多适配器修复。

### AUD-20 视图/分组结构模型与指标分离、复用数组（P1/P2，规模 L，依赖 AUD-03、AUD-12）

- [x] 状态：已完成（分组模型 `TryRebase` 复用与无双缓冲投影保持；`ProcessViewLogic` 排序行/索引/树视图输出使用 `ArrayPool`，Unified 视图组成员复制改为池化 `TreeMember[]` 并按筛选有效长度输出，FilterAndSort/BuildListView 不再构造中间 `List` 并池化排序缓冲；100/500/1000/5000 行同机探针：Apps/Sections 分配 27,601/85,201/157,201/733,201→24,401/66,001/118,001/534,001 B（1000 行 −24.9%，5000 行 −27.2%），List 分配 15,865/78,265/156,265/781,622→10,561/52,161/104,161/520,161 B；新增排序缓冲确定性与筛选组成员回归测试）
- 根因：F-18。`BuildUnifiedAppIdentityTreeView` 每拍为 group/single 新建 `ProcessRow`/`ViewItem`，`WithApplicationTitle` 复制整行；`SortRows` 每组 `ToArray`+索引+闭包；分组/视图每次快照重建扁平数组。
- 文件：`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.Engine/ProcessGrouping.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessPage.cs`、tests/WinTask.Engine.Tests/ProcessGroupingTests.cs、ProcessViewLogicTests.cs、Headless 测试。
- 步骤：
  1. 基线记录 100/500/1000/5000 行的 `BuildView` 耗时/分配量/GC；先写等价性测试覆盖 Apps/Tree/List、分组展开/折叠、搜索、排序、N/A 最后、悬停冻结。
  2. 将 `ProcessGroupingModel` 视为结构骨架（键、成员索引、根/主进程、显示名、分组原因），指标每次按索引读取/更新；避免为数值变化重建 `ProcessRow`/ViewItem/成员列表。
  3. 排序复用索引数组与预计算排序键；悬停/菜单冻结复用顺序映射，不每次复制排序整表；按需物化展开组成员。
  4. 复用/池化 `ProcessViewRow[]` 与临时列表，避免每拍大数组分配；保持线程/租约安全（配合 AUD-03）。
  5. 用分配探针与排序/滚动 P95 验证。
- 验收：等价性测试全过；1000 行视图构建分配/耗时明显下降；排序 P95 满足 ≤100 ms、滚动 P95 不回退；无行为差异。
- 回滚：按视图模式逐项回退，不能牺牲分组身份/搜索语义。

### AUD-21 本地化模板索引、缓存与单次翻译 Apply（P1/P2，规模 M，依赖 AUD-00）

- [x] 状态：已完成（首字符模板桶+无前缀模板按原优先级归并；Span 边界校验延迟捕获分配；8192 项结果缓存；`T(context)` 单次拼接；英文 UI 扫描通过；未删除组件边界翻译入口，保留独立组件构建语义）
- 根因：F-15。`TemplateRule.TryApply` 在首段匹配前分配 `string[holes]`；`TranslateInternal` 对每个未命中字符串线性扫所有模板；`T` 拼接上下文；`Loc.Apply` 在 Shell/Page/Table 多层遍历整棵树。
- 文件：`src/WinTask.UI/Loc.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ProcessTable.cs`、`PerformancePage.cs`、`HistoryPage.cs` 等调用 `Loc.Apply` 的文件、Headless/localization 测试。
- 步骤：
  1. 写分配/功能测试：英文模式下翻译固定动态文本的分配量受控；模板带上下文/多占位符/递归/前缀相近/无匹配等既有用例全部一致。
  2. 模板按首段字面量或前缀+长度索引；检查前缀/后缀匹配后再分配捕获缓冲；使用 `ReadOnlySpan`/栈上小数组/池化数组；结果按（文本/语言）有界缓存（避免缓存无限增长）。
  3. `T` 避免为 context 先拼接两遍字符串；可预组合或按 context 索引；`Loc.Apply` 只保留一层入口（优先在 Shell 或源节点翻译，不在父子组件重复遍历）；页面自身不再重复 `Loc.Apply`。
  4. 保留中英文/特殊字符/减少动效无障碍文本测试与黄金截图检查。
- 验收：英文扫描/本地化测试全过；英文模式 UI 分配量与构建耗时改善；中文模式零额外遍历；无翻译结果变化（除非同步更新黄金基线并人工确认）。
- 回滚：索引/缓存有功能开关时保持与旧实现输出逐字符一致；不保留多层 `Apply`。

### AUD-22 ProcessTable 绘制缓存、语义行与滚动增量（P2，规模 M，依赖 AUD-20）

- [x] 状态：已完成（单元格缓存保持 2048 项 LRU、文本布局逐键 LRU、语义行滚动仅更新进入视口槽位；新增 `aria-label` 内容签名缓存（双 `HashCode` 64 位签名 + 行键）LRU 1024，内容未变直接复用标签，语义槽位跟踪 label/selected/setsize 仅在变化时写入属性；语言、搜索、列、百分比模式、内存/网络总量等区域输入变化时整体失效；全部 166 项 Headless/481 项全量测试通过，黄金视觉一致）
- 根因：F-19。`ProcessTablePainter` 文本缓存 256、单元格缓存 1024 达阈值全清；滚动/刷新时 `UpdateSemanticRows` 对进入视口每个单元格重拼完整 `aria-label` 并多次 `SetAttributeOverride`；每次滚动全表面 `InvalidatePaint()`。
- 文件：`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/ProcessTablePainter.cs`、`src/WinTask.UI/ProcessCellFormatter.cs`、`src/WinTask.UI/ProcessNameUi.cs`、Headless/性能探针。
- 步骤：
  1. 基线记录 1000 行滚动/跳转/悬停/选择的帧耗时、分配量、绘制命令/字形数量；增加 Headless 验证滚动后行内容/命中/无障碍标签正确。
  2. 文本/单元缓存改为按可见单元格+overscan 配置的 LRU/窗口淘汰，不达到上限整体清空；复用格式化结果，减少每次 paint 的字符串/布局创建。
  3. 语义行只在槽位/内容真正变化时更新；按行键+可见列/语言版本缓存 `aria-label`；滚动只为新进入视口的槽位更新（批量设置属性），避免每次 scroll 全量重建。
  4. 评估仅失效受影响绘制区域/静态行缓存（保持 AwAUI `DrawingSurface` 快路径，不引入高 CPU 裁剪/GPU 退化）；保留 60 fps/16.7 ms 目标。
  5. 选择/悬停/排序/列拖拽/搜索黄金与 Headless 测试验证。
- 验收：1000 行滚动 P95 不退化并改善；滚动分配量下降；无障碍标签与行内容测试全过；无重建 VDOM 于滚动路径。
- 回滚：绘制缓存/语义行优化按子项可回退，但不得降低无障碍正确性或滚动帧率。

### AUD-23 PerformanceHistory 零复制与 PerformancePage paint-only（P1/P2，规模 M，依赖 AUD-00、AUD-03）

- [x] 状态：已完成（`NullableRing.Ordered`/零复制切片保持；性能页骨架不再读取 `Snapshot.Value` 触发整页重建，改由 `AppModel.SnapshotUiRefreshed` 驱动 `State<int>` 版本；高频侧栏/标题/图表头/坐标轴文本改 `Text.Bind` 直接更新，主图/迷你图/核心图拆为读取版本状态的独立图表组件，统计卡、详情、GPU 概览、蓝牙概览、逻辑核/NUMA、额外区块为独立增量区域组件；资源模型按资源键复用记录与窗口序列视图，稳定静态字段/序列不再重复分配；新增 `StructureBuildCount` 回归测试验证快照刷新不重建页面骨架；同机 A/B 探针（600 进程性能页）帧耗时 1.494→1.246 ms（−16.6%）、帧分配 239,631→222,678 B（−7.1%）；1000 行排序/跳转/平滑探针 0.986 ms/3.38 ms P95、跳转 P95 14.36 ms、平滑 P95 2.44 ms；黄金新基线 75/75 自检一致，仅 2 张 800×520 溢出页因增量刷新改变滚动布局时机出现 4 px 垂直偏移，已人工查看内容完整可滚动并纳入新基线）
- 根因：F-19。`BuildResources` 每次 Snapshot 都读取所有 `PerformanceHistory` 序列；`ToOrderedArray` 为每条曲线分配 300 元素数组，`Windowed` 再复制；性能页每秒重建全页面节点树与所有资源模型。
- 文件：`src/WinTask.UI/PerformanceHistory.cs`、`src/WinTask.UI/PerformancePage.cs`、`src/WinTask.UI/Charts.cs`、`src/WinTask.UI/ChartAreaView.cs`、Headless/性能测试。
- 步骤：
  1. 基线记录性能页/概览/详情/CPU 网格切换与 1 秒刷新耗时、分配量、绘制命令/缓存命中。
  2. `NullableRing` 增加零复制窗口视图/只读索引接口（或消费端使用 `ReadOnlySpan`/迭代器）；移除每条曲线的 `ToOrderedArray` + `Windowed` 临时数组；仅构建当前页/当前资源需要的序列。
  3. 性能页高频数值/图表改为 `DrawingSurface`/直接绑定增量刷新或 paint-only，离散状态（当前资源/详情开关/主题）保留 `State<T>`；避免每次快照重建整个页面节点树。
  4. 资源模型/格式化结果缓存按资源键复用；曲线滚动/悬停不重建 VDOM；减少动效/暗色/高对比模式保持。
  5. 黄金/Headless/性能基准对照，确认视觉/数据等价。
- 验收：性能页刷新分配量/耗时显著下降；保留全部图表/资源切换/拖拽/暗色行为；无每秒整页重建；既有 UI tick/内存门禁不回退。
- 回滚：按页面区域（概览/详情/资源侧栏）逐项回退，保持数据语义不变。

### AUD-24 全量验证、性能对比与文档收口（P0，规模 M，依赖 AUD-01～AUD-23）

- [x] 状态：已完成（Release 构建 0 警告/0 错误；481/481 测试通过；格式/锁文件/漏洞审计/英文扫描通过；新黄金基线 `golden-20261227-14` 75/75 自检逐像素一致；同机 A/B 探针、AOT 发布与全部残余项证据见验证记录 §60～§61；AUD-00 因无法追溯采集首轮改前全量基线保留部分完成说明）
- 目的：证明优化后的正确性、性能与交付质量，形成可复核记录。
- 文件：`docs/wintask-0.4.0-verification.md`（或对应版本验证记录）、`docs/README.md`、`docs/wintask-deep-audit-optimization-plan.md`（更新任务状态与变更记录）、必要 ADR/架构/指标/UI 文档、发布产物校验。
- 步骤：
  1. 运行全量门禁：`dotnet restore WinTask.slnx --locked-mode`、Release 构建、`dotnet format WinTask.slnx --verify-no-changes`、串行全量测试、英文扫描、黄金截图比对、`dotnet list WinTask.slnx package --vulnerable --include-transitive`、AOT 冒烟/桌面 AOT 发布并运行。
  2. 运行与 `AUD-00` 同机同条件性能对比：冷/热启动、切页、1000 行滚动 P95、排序、选择/键盘、UI tick、空闲 CPU/工作集/私有字节/线程/句柄、历史查询/写入/容量清理、采样源 P95/分配量；原始数据归档并记录 P95/最大/样本数。
  3. 对照逐项关闭 F-01～F-20：每项附回归测试/验证命令与结果；未覆盖的硬件/系统条件明确列为未验证项，不伪装通过。
  4. 更新文档索引/交叉链接/ADR 状态与变更记录；核对文档中计数、命令、引用路径无漂移；工作区只提交本任务文件。
- 验收：全部自动门禁通过；性能无回退（或由维护者基于可解释证据明确接受并记录）；所有任务状态、证据、未验证项完整；AOT/SHA/产物路径可复核。
- 回滚：发布前任何门禁失败停止收口并定位根因，不回退到删除测试/弱化断言/压制警告。

## 5. 验收矩阵与测试要求

| 类别 | 必须覆盖 | 通过标准 |
|---|---|---|
| 并发与所有权 | 共享快照源、UI 刷新、快照池、发布/迟源、动作/连接 | 无数据竞争/撕裂/错序；压力测试稳定；采样基线连续；UI 线程不阻塞 |
| 历史持久化 | SQLite 写失败、队列溢出、重试、Dispose、容量清理、迁移/打开只读 | 失败不伪成功；数据不静默丢失；文件实际回收；保留规则正确；关闭不丢已确认数据 |
| 指标语义 | N/A/真实 0、PID 复用、ETW readiness、历史网络积分/分钟聚合、CPU 口径 | 与 `docs/wintask-metrics-spec.md` 一致；无伪造 0/旧进程归属/12 倍误差 |
| UI/行为等价 | 进程表排序/搜索/折叠/悬停/选择/无障碍、性能页/历史页、深浅/高对比/中英文 | Headless、英文扫描、黄金截图（必要时人工核对更新）通过；无行为回退 |
| 性能与资源 | 冷/热启动、切页、1000 行滚动、排序、UI tick、空闲 CPU/WS、线程/句柄、分配/GC、历史查询/写入 | 同机预热 1 次 + 正式 5 次 P95；不回退既有门禁；目标改善项有前后对比和原始数据 |
| 构建与发布 | 格式、分析器 warnings-as-errors、AOT/trim 零警告、锁文件、漏洞审计、AOT 发布与冒烟 | 命令全部通过；产物字节/SHA/路径/运行结果写入验证记录；无新依赖/无 AwAUI 修改 |

**建议执行命令（按影响面；Release 配置，不依赖旧构建产物）**：

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive
dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/<tag>.json
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

**注意**：性能基准必须在与 `AUD-00` 相同的机器/配置/数据集下比较；先验证行为等价，再比较耗时/分配。没有实测数据、未执行或被跳过不能算通过；不得以删除测试、弱化断言、跳过测试或压制警告取得通过。

## 6. 风险、回滚与明确不做

### 6.1 主要风险

| 风险 | 触发点 | 应对 |
|---|---|---|
| 快照不可变/租约改造影响 UI 渲染生命周期 | AUD-03/AUD-11/AUD-12 | 用单一租约边界与测试覆盖；先引入投影视图再删除旧双缓冲；保留旧行为对照测试 |
| 有界执行器队列满/饥饿/死锁 | AUD-06/AUD-07/AUD-13 | 领域隔离、有界队列、明确拒绝/合并策略、取消与关闭测试；不在队列任务内同步等待同一队列 |
| 历史 schema/空间回收迁移 | AUD-05/AUD-15/AUD-16 | 版本化 schema 迁移/兼容读取测试；先在临时数据库验证；不破坏既有只读 `.wtrace` 导入 |
| PID 0/网络/GPU 语义调整影响历史/诊断 | AUD-10/AUD-12/AUD-15 | 先补失败测试和规格；行为变更写入 ADR/指标规格；逐项全量回归 |
| 缓存/复用引入陈旧数据或引用泄漏 | AUD-11/AUD-16/AUD-19/AUD-22 | 所有缓存按字节/时间有界，明确定义 TTL/失效；引用清理与内存回落测试；不牺牲新鲜度 |
| 性能优化改变黄金/交互 | AUD-20～AUD-23 | 先等价性测试与基准；UI 变化仅人工确认后更新黄金基线；保留减少动效/暗色/高对比/无障碍 |

### 6.2 回滚策略

- 按任务/阶段独立提交，确保可单独回退；安全/正确性修复不得回退到数据丢失、伪成功、假 0 或共享可变源语义。
- 数据格式变更必须具备前向/后向兼容或明确迁移步骤；无法兼容时先在临时库演练并能恢复旧文件。
- 回滚前保存基线对比、失败测试与验证记录；不删除用户数据、不破坏现有 `.wtrace` 文件。

### 6.3 明确不做

- 不为性能重写 AwAUI 或修改其源码；不绕过 `DrawingSurface`/直接绑定既定高频路径。
- 不引入新运行时依赖、EF Core、Newtonsoft、WMI/System.Management、跨平台兼容层或跨平台测试。
- 不以增加无限缓存、延长源新鲜度阈值、隐藏 N/A/改成 0、减少采样频率来“优化”。
- 不在没有基线证据前做纯微调；不把旧文档/旧测量结果当作新产物验证。
- 不删除测试、不弱化断言、不跳过测试、不压制分析器/AOT 警告；不以放宽性能门禁代替根因修复。
- 不把 PID 0 过滤、历史去重、ETW readiness 等问题继续做成散落条件分支；统一在所有权/采集边界解决。

## 7. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1.0 | 2026-12-27 | 初版：基于全链路审计生成 P0/P1/P2 缺陷清单、目标架构、阶段路线与 AUD-00～AUD-24 可执行任务；未实施方案，待基线冻结与 ADR 评审后按阶段推进 |
| v1.1 | 2026-12-27 | 实施收口：完成 AUD-00～17、21、24 与 AUD-18 部分子项并经全门禁验证；AUD-18/19/20/22/23 残余性能项标注 `[~]`；决策记录 ADR-0061，验证证据见 [0.4.0 验证记录](wintask-0.4.0-verification.md) §60 |
| v1.2 | 2026-12-27 | 残余性能项收口：AUD-18 窗口状态事件缓存与挂起轻量探测、AUD-19 GPU 进程显存 `(pid,luid)` 契约/有界缓存/磁盘拓扑预计算、AUD-20 排序与成员缓冲池化、AUD-22 `aria-label` 内容签名缓存与区域失效、AUD-23 性能页骨架增量化/绑定刷新/图表局部重绘/资源模型缓存全部完成并补测；同机 A/B、新黄金基线与全门禁见验证记录 §61 |
