# ADR-0061：全链路深审计的所有权、执行器与历史契约

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[wintask-deep-audit-optimization-plan.md](../wintask-deep-audit-optimization-plan.md)、[wintask-architecture-design.md](../wintask-architecture-design.md)、[wintask-metrics-spec.md](../wintask-metrics-spec.md)、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §60、ADR-0008、ADR-0025、ADR-0050、ADR-0052、ADR-0059

## 背景

2026-12-27 对采样、快照、历史、SQLite、UI 刷新、元数据、动作与本地化的全链路只读审计发现 20 项根因，集中在四层：

1. **所有权**：`NativeProcessSnapshotSource` 被采样器、连接页、动作服务并发共享；UI 以双缓冲整表复制快照并在后台定时器与 dispatcher 两路刷新；`PID 0` 用 UI 侧 `CopyFromExcludingPid` 左移补丁隐藏；快照池 `AcquireLatest/Return` 存在引用计数 ABA 窗口。
2. **执行器**：`DedicatedAsync` 每次调用新建 OS 线程；历史查询/导出、连接、动作、元数据、硬件等重 I/O 在 UI 线程同步执行；120+ 常驻/临时线程并存。
3. **发布与历史**：发布时先算状态再二次读取 worker 槽位；观察者在发布锁内同步执行；历史写入失败静默计成功、`FlushAsync` 伪成功、容量清理盲删整天；历史帧重复记录 stale/supplementary 时间戳；网络字节固定按 5 秒折算。
4. **数据搬运与 UI 热路径**：每拍重复复制列、`Loc` 模板线性扫描与多层遍历、性能历史每条曲线复制 300 元素数组、进程表单元缓存满阈值全清。

## 决策

### 1. 单一写入者、不可变发布与快照租约

- **采样器独占可变原源**：`NativeProcessSnapshotSource` 含内部读锁，主实例只供采样 worker 使用；连接页/动作服务通过 `ILatestSnapshotSource`（`SnapshotStore` 实现）获取不可变快照租约，不再调用采样源的 `ReadAsync`；未注入 provider 的独立/测试实例回退到自带隔离源并由内部锁串行化。
- **一次性 SourceBundle**：`SamplingCoordinator` 在 `_publishGate` 内一次性抓取全部 worker `Latest` 槽位到 `_slotBuffer`，状态、值、序列、时间戳与快照全部来自同一份捕获；`_publishedSequences`/`_lastRegularTick` 仅在 `_store.Publish` 成功后更新。
- **通知解耦**：快照发布后在释放 `_publishGate` 后把快照（额外引用）交给单线程有界通知泵（容量 64，满载丢最旧并计 `QueueDropped`）；观察者阻塞不延迟采样节拍，不持有发布锁。`FlushNotificationsAsync` 仅供测试/关闭同步。
- **UI 单写者与租约**：`AppModel.RefreshFromSnapshot` 在 Shell 安装的 `PostToUi` 下把后台调用投递到 UI 线程；无线程环境（Headless 测试）用 `_refreshGate` 串行。UI 不再维护 `_viewBuffers` 双缓冲，`SnapshotView.Rows` 直接投影当前租约列；切换快照时保留一代 `_retiredSnapshotLease` 宽限供上一帧绘制/布局读取，再释放更旧租约。Shell 页面刷新完全事件驱动：`SnapshotPublished` 投递刷新，新鲜度按一次性 deadline 定时，页面轮询仅在活动页面/可见窗口按 2/5/10 s 一次性调度，隐藏/最小化/暂停停表。
- **快照池引用安全**：`SnapshotStore.Publish/AcquireLatest/Clear` 在同一锁内完成交换/加引用，消除 ABA；池归还时按上一行数裁剪超过 2048 且不足 1/4 利用率的列数组（`ProcessColumns.ResetCapacity`），采样器 `_baseColumns` 同步收缩。

### 2. PID 0 在采集边界统一排除

- `ProcessMetricsTracker.BuildColumns` 在写入列时跳过 PID 0（System Idle Process），输出行号连续递增；`RawProcessBatch` 保留 PID 0 原始行供空闲核算/诊断。`SamplingCoordinator` 的 `Cpu.ProcessCount` 直接使用输出行数；`ProcessSnapshot.ProcessCountExcludingIdle == Count`。
- 删除 `ProcessColumns.CopyFromExcludingPid/ShiftLeft` 与 UI 侧排除复制；系统 CPU/空闲占比继续来自系统计数器，历史/诊断/规则/泄漏/CLI/MCP 自然不再看到 PID 0 伪进程；旧历史库/热环/事件读取保留 `pid <> 0` 过滤以兼容既有数据。

### 3. 有界可复用执行器

- 新增 `BoundedWorkerDispatcher`（Domain）：固定工作线程、有界队列、满载返回失败并计 `RejectedTasks`、取消前未开始不执行、运行中取消丢弃结果、停止后不创建新线程；按 `WorkDomain` 提供单例池：
  - `General`（2 线程）/ `HistoryRead`（2）/ `HistoryRequest`（2，IHistoryService 门面调用）/ `HistoryWrite`（1）/ `Metadata`（1）/ `Management`（1）/ `Actions`（1）/ `FileOccupancy`（1）；全部惰性创建。
- `DedicatedAsync.RunAsync` 保留原签名但改为提交到 `General` 池（新增 `WorkDomain` 重载）；`CommandDispatcher`、`SqliteHistoryStore`、`ProcessMetadataService`、`ProcessIconCache`、Windows 服务/启动/高级/诊断/窗口/签名/连接/动作/文件占用、硬件、PDH 初始化、清理等调用点按领域迁移；`SourceWorker.Stop` 拆分 `RequestStop`/`WaitForExit`，`SamplingCoordinator.Dispose` 并行通知并总等待上限 500 ms；历史写线程改为无超时阻塞等待（信号唤醒）。
- `SourceHealthTracker` 的指数退避按调用方提供的单调毫秒判断，同时保留 Unix 展示时间戳；采样器传入单调 tick/完成时间，避免墙上时钟回拨。

### 4. 历史写入、清理与时间语义

- **失败可观察与有界重试**：写事务失败最多重试 3 次（25/50 ms 退避），耗尽后整批丢弃并计 `FailedWrites`/`PartialData`，保留 `LastError`（恢复后不静默清除）；`FlushAsync/AppendAsync` 在截至调用时刻的队列处理包含失败或丢弃时返回 `Result.Failure`，`WrittenBatches` 只统计已提交批次。队列溢出计入 `DroppedWrites`，writer 状态事件（入队/flush/停止）全部通过 `AutoResetEvent` 唤醒。
- **容量清理安全化**：`TryOpen` 在首次建表前设置 `PRAGMA auto_vacuum=INCREMENTAL`，既有库迁移时执行一次受控 `VACUUM`；`EnforceSizeCap` 每次删最老一段（整天或 1 小时间隔可选，永不删最新时间戳），随后执行 `incremental_vacuum` + `wal_checkpoint(TRUNCATE)` 并以实际文件大小判断；若删除后文件未缩小则停止并返回 `SizeTargetMet=false` 与 `CapacityStopReason`，不再盲删下一天。`HistoryRetentionResult` 新增可选 `SizeTargetMet/CapacityStopReason`。
- **Schema v2**：`process_samples` / `process_samples_minute` 增加 `interval_seconds REAL`；`TryOpen` 自动 `ALTER TABLE` 迁移并设置 `user_version=2`；旧只读 `.wtrace`/v1 库按列存在性检测回退 5 秒/60 秒换算。`HistoryProcessSample` 新增可选 `IntervalSeconds`；`HistoryRecorder` 用相邻单调时间差写入实际 tick/暖写间隔；热环与 SQLite Top 聚合按 `net_mbps × 125000 × COALESCE(interval_seconds, 5/60)` 积分字节；分钟聚合写入 `interval_seconds=60`。`HistoryFramePoint.FromSystemMetrics` 仅当适配器就绪（Send/Receive Mbps 均可用）才累加，真实 0 保留 0、全部不可用保持 null。
- **历史采集与查询**：`HistoryRecorder` 忽略 NT 非 Fresh 帧和 `ts <= lastRecordedUnixMs` 重复帧（计数 `IgnoredStaleFrames/IgnoredDuplicateFrames`），Top-40 用有界插入选择替代全量 `List.Sort`，暖写按单调 5 秒节拍；`HotHistoryRing` 保持时间戳严格递增、覆盖槽清理尾部引用、`Clear` 清空样本数组；`HistoryEventDetector` 忽略 <= 上次时间戳的重复帧。SQLite 读查询走固定 2 连接的线程安全只读池并在 `HistoryRead` worker 执行；状态查询合并为单条多子查询；Top 进程阶段二用 `keys` CTE 一次 SQL 聚合全部获胜键；导出/导入/保留/删除走 `HistoryWrite` worker；AppModel 历史加载增加 generation 校验并丢弃被新范围/源取代的结果；只读导入副本激活后不再轮询。
- **启动异步打开**：Desktop 组合根先用 `DeferredHistoryService` 占位，UI 启动后通过 `DedicatedAsync(Management)` 打开 SQLite、创建 `HistoryRecorder/HistoryService` 并替换；失败写日志并保持降级占位；初始化完成提醒 `AppModel.OnHistoryServiceReady()`；退出等待打开任务并有序释放。

### 5. 正确性语义

- **ETW readiness**：`PerProcessNetworkBatch` 新增 `IsReady`（默认 true 兼容既有夹具）；ETW 首拍/重置/超过 10 秒间隔返回 `IsReady=false`，tracker 对未就绪源写 N/A；就绪后空样本写真实 0。
- **PID 复用保护**：tracker 持久记录每个 PID 最近归属的 `ProcessKey`；同 PID 不同创建时间时，该拍 GPU/网络等 PID 键控叠加层置 N/A，待新身份稳定后恢复归属；CPU/磁盘等基于 `ProcessKey` 的指标不受影响。
- **元数据服务**：`GetOrResolveAsync` 仅在锁内查缓存/登记单飞，解析提交到 `Metadata` worker，不在锁内调用 resolver；缓存与预取状态在同一锁内原子更新并清理；LRU 使用链表+节点表维护插入顺序并在 manifest 重试淘汰时同步移除；manifest 重试按单调时间；预取单遍扫描并按优先级入队，预热 drain 改为异步续体避免占用 worker；取消仅取消等待者。
- **历史/采集缓冲**：`NativeProcessSnapshotSource` 单次遍历把进程记录写入复用 `RawProcessSample[]` 缓冲（`RawProcessBatch.ProcessCount` 标记有效长度并增长缓冲），缓存 `CpuTopology`；避免每拍新数组与二次计数遍历。窗口枚举仍按拍执行（保持可见窗口语义新鲜度）。
- **本地化与性能页/表**：`Loc` 建立首字符模板桶 + 无前缀模板列表（按原全局优先级归并）、失败路径用 `Span<int>` 存边界不分配捕获数组、顶部结果有界缓存（8192）、`T(context)` 只拼接一次；英文 UI 扫描通过。`NullableRing` 提供零复制 `Ordered` 视图，`PerformancePage.Windowed` 返回零复制 `SeriesSliceView`；`ProcessTablePainter` 单元格缓存改为 2048 项 LRU（填充队列），不再满阈值全清。

## 影响

- 采样器不再与 UI/动作共享可变 NT 源；UI 刷新只持租约，隐藏/暂停时无 200 ms 常驻定时器；后台阻塞不再每次创建线程；采样/历史/元数据/动作各有独立有界队列，线程数固定且可诊断。
- 历史写入失败对 UI/诊断可见且可重试，容量清理可验证实际释放且不会因主库未收缩而清空多天；历史网络字节按实际采样间隔积分，旧数据保持兼容回退。
- PID 0 从全部展示与统计链路移除，进程计数/托盘/CLI/MCP 一致；原始快照仍保留其行用于系统核算。
- 新增 17 项测试（Domain +3、Engine +11、UI Headless +1 及相关更新）；无新运行时依赖、无 AwAUI 修改、NativeAOT 发布通过。
- 残余性能项已全部收口（2026-12-27 补记，验证记录 §61）：
  - **AUD-18 窗口状态缓存**：`WindowStateCache` 使用 WinEvent 钩子（窗口创建/销毁/显示/隐藏/cloaked/最小化）事件失效可见窗口扫描，2 s 有界 TTL 兜底，钩子不可用时逐拍扫描；可见窗口集合以 `(HWND, ownerPid)` 缓存，无响应状态每拍对已缓存句柄调用 `IsHungAppWindow` 轻量更新，保持可见/无响应语义。
  - **AUD-19 GPU 进程显存契约与有界名称缓存**：`GpuProcessMemoryAccumulator` 按 `(pid, luid)` 去重（同一适配器重复 PDH 实例取最大值，不重复相加），不同 LUID 适配器之和为进程专用/共享显存；`BoundedStringPool` 以 LRU（4096）替代实例名池满清，GPU 标签/额外引擎类型采用有界 FIFO；磁盘拓扑刷新时预计算显示名/挂载点/文件系统/容量，避免每拍字符串构造。
  - **AUD-20 视图排序与成员缓冲池化**：`ProcessViewLogic` 使用 `ArrayPool` 池化排序行/索引、树视图输出与 `TreeMember` 组缓冲；Unified 视图按筛选后有效成员数输出，FilterAndSort/BuildListView 直接构建结果数组，不再创建中间 `List`。
  - **AUD-22 语义行标签缓存**：`ProcessTable` 为 `aria-label` 增加内容双 HashCode 64 位签名 + `(Kind, Key, GroupKey)` 缓存（LRU 1024），语言/搜索/列/百分比模式/总量等区域输入变化时整体失效；语义槽位记录标签/选中/setsize，仅真正变化时写入属性。
  - **AUD-23 性能页增量刷新与资源缓存**：`AppModel.SnapshotUiRefreshed` 事件驱动 `PerformancePage` 的 `State<int>` 版本，页面骨架不再读取 `Snapshot.Value`；侧栏/标题/图表头/坐标轴高频数值使用 `Text.Bind` 直接更新，`ChartAreaView`/`MiniChartView` 读取版本状态局部重绘，统计卡/详情/GPU/蓝牙/逻辑核/NUMA/额外区块拆为独立增量区域组件；`PerformancePage` 资源模型按资源键复用记录并缓存窗口序列切片视图。`StructureBuildCount` 回归测试验证快照刷新不重建页面骨架；同机 A/B 性能页帧耗时 1.494→1.246 ms、帧分配 239,631→222,678 B。
  - 黄金基线：新基线 `golden-20261227-14` 自检 75/75 逐像素一致；相对 `golden-20261227-audit` 73 张一致，仅 2 张 800×520 溢出页（电池/逻辑处理器）因增量刷新改变滚动布局时机产生 4 px 垂直偏移（人工查看内容完整、可滚动）。

## 备选与取舍

- **只在 UI 侧加锁而不改发布路径**：无法修复共享可变源、引用 ABA 与发布槽位错位；未采用。
- **按调用新建线程（原 `DedicatedAsync`）**：线程爆炸且无法约束阻塞任务；改为固定领域池，保留 `DedicatedAsync` 兼容入口。
- **清理超限时按整天循环删除**：主库不收缩时会清空多天数据；改为回收空间+实际大小判断+未达标停止。
- **保留 PID 0 并继续在 UI 左移**：双倍复制且历史/诊断仍见伪进程；改为采集边界统一排除。
- **历史网络字节继续固定 5 秒**：首拍/前台/后台间隔不同导致偏差；改为 schema v2 记录实际间隔，旧库回退。
