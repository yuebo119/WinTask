# WinTask 优化方案：实时采样、最新真实数据与低延迟渲染（v3.0）

**面向实时监控核心路径的统一优化方案：固定节拍、常驻源 worker、单飞邮箱、最新值发布、源级时间戳与极端资源降级**

| 项目 | 内容 |
|---|---|
| 文档版本 | v3.0（2026-12-26，重写：已落地优化项全部移出；整合实时采样调查、权威实现对照与统一采样架构方案） |
| 状态 | 待评审；实施前补 ADR-0052，并同步 [指标定义](wintask-metrics-spec.md)、验证记录与任务清单 |
| 适用范围 | 0.4.0 后续批次与 0.5.0；遵循 `0.x.0` 逐项叠加、`0.x.y` 仅修复与安全 |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[任务与验收表](wintask-task-list.md)、[优化任务清单](wintask-optimization-task-list.md)、[指标定义](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[安全与 IPC 设计](wintask-security-ipc-design.md)、[ADR 索引](adr/README.md) |
| 原则 | 最新真实数据优先；采样与 UI 解耦；单源故障隔离；不伪造 0、不插值；标准权限；无新增运行时依赖；零遥测；NativeAOT 与裁剪零警告 |

---

## 1. 背景、范围与现状基线

### 1.1 范围

本方案只保留**尚未落地**的优化项：

1. **P0 核心**：统一采样与发布架构（固定节拍、常驻源 worker、单飞邮箱、无全局 barrier 最新值发布、源级时间戳/陈旧状态、极端资源下的降级契约）。
2. **P1 配套**：源级诊断探针、故障注入/负载测试门禁、优化后的热路径缓存策略（网络拓扑/驱动元数据 TTL）。
3. **P2 数据完整性补充**：Wi-Fi SSID、信号强度与 DNS 名称展示（现有数据模型/页面尚未补齐）。

已落地项（UWP/打包应用窗口归属与身份聚合、Catalog 签名校验、系统内存缓存/压缩、磁盘活动时间/容量/页面文件/介质类型、GPU 硬件保留显存、Wi-Fi PHY 连接类型 `802.11ac`、固定截止时刻调度基础、性能页运行时间外推、`Task.Run` 清理等）不再作为优化任务列入本方案。

### 1.2 当前实现基线（2026-12-26）

- 最近落地基础：`ae51cd1` 固定截止调度 `PlanNextTick`（扣除单拍采样耗时、超时重同步）、采样线程 `Normal` 优先级、性能页正常运行时间实时外推；`9f06969` 清除全部 51 处 `Task.Run`，新增 `DedicatedAsync` 专用后台线程异步桥接与 ArchitectureTests 禁令守卫，天然异步路径直接 `await`。
- 单源耗时实测（本机 Win10 19045，标准权限，重复采样）：进程快照中位数 8.2 ms（最大 45.4 ms）、GPU 4.4 ms（最大 9.1 ms）、磁盘 0.37 ms（最大 9.9 ms）、网络 4.1 ms（最大 17.5 ms）、Work Unit 0.16 ms（最大 2.7 ms）、电池 0.02 ms（最大 1.24 ms）；硬件信息 380.8–556.2 ms，但属懒加载缓存源，不在每拍路径。
- 窗口探针（20 秒页面巡检）：`mainToReadyMs=111.51`、`uiTickP95Ms=0.06`、`snapshotP95Ms=28.62`（冷启动首拍除外）、`threads=52`。
- 现有覆盖：365/365 自动化测试通过；`Task.Run` 禁令已有 ArchitectureTests 守卫。

### 1.3 已确认的剩余缺口

1. `SamplingCoordinator.SampleOnceAsync` 仍使用全局 `Task.WhenAll` barrier，最慢源决定整份快照发布时间；单个同步源阻塞会无限推迟全部数据。
2. `SamplingOptions.SourceBudgetMs` 默认 2000 ms，大于 1 秒与 0.5 秒间隔；同步源不能取消；超时没有源级隔离、旧值年龄与状态。
3. `SamplingCoordinator.ReadAsync` 当前用 `DedicatedAsync` 为每源每拍创建临时线程（异步化后的过渡实现）；0.5 秒采样下线程创建/销毁偏多，阻塞源线程无法安全回收，缺少常驻源 worker 与单飞控制。
4. 所有源共用快照拍时间戳；速率计算使用协调器两次 `SampleOnceAsync` 之间的 `deltaSeconds`，与各源实际读取时刻可能相差数百毫秒至数秒；源级旧值没有独立年龄。
5. `NetworkProbe.Enumerate` 每拍执行 `GetIfTable2`、`GetAdaptersAddresses` 与驱动注册表查询；适配器拓扑/地址/驱动元数据尚未统一做 TTL 缓存（磁盘拓扑已有 5 秒刷新、GPU 适配器只枚举一次）。
6. UI 只有全局 `数据过期`；无法指示单个源旧了多久，迟到源完成也不会在下一拍前立即反映。
7. WinTask Wi-Fi 页尚未显示 WTM 已展示的 SSID、信号强度、DNS 名称（PHY 连接类型已对齐）。

---

## 2. 权威实现与行业实践

### 2.1 Windows 自带任务管理器

微软未公开 `taskmgr.exe` 的完整线程级源码；综合微软文档、界面行为与第三方逆向资料，可确认的机制如下：

- **定时器轮询 + 低优先级拍点合并**：任务管理器性能页按更新速度刷新（默认 Normal 约 1 秒，High 约 0.5 秒，支持更低档位与暂停）。第三方逆向在 `taskmgr.exe` 中定位到与更新速度对应的硬编码定时器间隔；微软文档明确 `WM_TIMER` 是低优先级消息，`GetMessage`/`PeekMessage` 仅在没有更高优先级消息时投递，计时器精度取决于系统时钟和消息循环处理频率（[WM_TIMER](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-timer)、[About timers](https://learn.microsoft.com/en-us/windows/win32/winmsg/about-timers)、[Task Manager update 默认 1 秒](https://learn.microsoft.com/en-us/answers/questions/3910576/wrong-real-time-update-of-task-manager-on-win11-24)、[Reverse engineering Task Manager](https://vollragm.github.io/posts/task-manager/)）。
- **忙时合并而非排队重放**：UI 忙或系统卡顿时定时器拍点延迟或合并；恢复后直接显示最新状态，不会把卡顿期间的历史快照逐条补画。任务管理器并非硬实时，极端负载下同样可能停顿或跳变。
- **当前计数器 + 实际时间差**：CPU/进程/内存等来自系统内核计数器；GPU 页根据微软 DirectX 团队说明直接来自内核 VidMm/VidSch（[GPUs in the Task Manager](https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/)）。速率类指标按 Windows PDH 文档使用两次采集的原始值与时间戳计算，至少需要两次 `PdhCollectQueryData`（[Collecting Performance Data](https://learn.microsoft.com/en-us/windows/win32/perfctrs/collecting-performance-data)）。
- **固定窗口覆盖绘制**：性能图是固定 60 秒环形窗口，每拍把当前值追加到最新位置并重绘；不存在“历史采样副本队列”。

结论：任务管理器的可靠原则是**定时器驱动、拍点可合并、只读当前累计计数器、按真实时间差算速率、UI 覆盖式显示最新状态**。其限制是内部线程模型未公开、各源可能耦合在刷新链路中、极端资源下无法保证每拍必达。

### 2.2 开源/权威实现对照

| 实现 | 调度 | 慢源/并发策略 | UI 取数方式 | 可借鉴点 |
|---|---|---|---|---|
| **Windows PDH / PerfMon** | 查询批量采集；`PdhCollectQueryDataEx` 可创建等待线程按间隔采集并触发事件 | 速率计数器内部保存前一次原始样本，按真实时间戳格式化；文档明确至少两拍、建议间隔至少 1 秒 | 调用方每拍读取格式化值 | 累计值 + 两次真实时间差模型；慢刷新不会伪造速率 |
| **Windows ETW / WPR** | 内核每处理器缓冲区，`EventWrite` 写入；满后刷给文件或实时消费者 | 缓冲/消费跟不上时丢事件并计数 `EventsLost`、`RealTimeBuffersLost`；实时会话缓冲有限且无消费者会忽略新事件；推荐 `FlushTimer` 从 5–10 秒调优 | 实时消费者 `ProcessTrace` 持续拉取事件流 | ETW 是高吞吐事件流且明确丢失语义，适合事件增量与可审计丢失统计；不适合作为“每秒快照必须完整”的骨架（[Sessions](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/sessions)、[EVENT_TRACE_PROPERTIES](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/ns-evntrace-event_trace_properties)） |

### 2.3 提炼出的 Latest-Truth 六条原则

1. **固定节拍**：按单调时钟绝对截止时刻启动，不在工作完成后叠加等待；错拍跳过并重同步，不补拍。
2. **单源单飞**：同一源最多一个采样在途；新触发与未完成拍合并；结果只写最新提交槽。
3. **慢源隔离**：每源独立线程或隔离执行单元；源慢只影响自己的状态，不拖调度器、其他源与 UI。
4. **最新值发布**：UI 只取最新快照；回调/通知不带历史数据；迟到结果按序号覆盖，旧结果丢弃；渲染慢则丢帧不排队。
5. **真实时间与来源**：每源保留真实开始/结束单调时间与墙上时间；速率按源自身实际时间差计算；标 `Fresh/Stale/Unavailable`；不伪造 0，不沿用坏基线。
6. **极端状态可解释降级**：预算内未完成则按截止发布旧值/不可用；阻塞源被隔离并标陈旧；恢复后重置基线并自动回到新状态。

---

## 3. 目标、硬约束与保证边界

### 3.1 目标

- 前台间隔 0.5/1/2/5 秒可配；每拍在绝对时间边界启动。
- 正常条件所有动态源完成时间远低于间隔；0.5 秒档每拍动态源 P99 < 200 ms，1 秒档 P99 < 300 ms。
- 单个源缓慢、阻塞、抛异常、CPU 100%、磁盘 IO 100% 时，核心快照仍按发布截止输出，慢源显示真实旧值/不可用及年龄。
- UI 永不等待采样；渲染慢于采样时直接显示最新快照，不出现历史样本积压。
- 所有显示数值均真实、可追溯（源、采样时间、状态），不伪造 0、不插值。

### 3.2 硬约束

- 默认标准权限；不新增服务、内核驱动、运行时依赖；不写 HKLM；零遥测；NativeAOT/裁剪零警告。
- 禁止 `Task.Run`（ArchitectureTests 已守卫）；无天然异步接口的 Win32/PDH/SQLite 调用继续以专用后台线程异步桥接，不在 UI 线程执行；天然异步路径（管道、定时器、延迟）直接 await。
- 保留现有 CLI/MCP JSON 字段兼容（`schemaVersion=1`）；新源级状态/时间戳先用于内部快照、UI 新鲜度与本地探针，不破坏既有字段。

### 3.3 保证边界

Windows 用户态无硬实时保证，同步驱动/内核调用可能无限阻塞。本方案不承诺“CPU/IO 100% 或驱动挂死时所有源必在 1 秒内返回”，严格保证的是：调度节拍不累计漂移、错拍不补、单源隔离、发布截止必发布、慢源真实降级、旧结果不覆盖新结果、恢复后自动刷新真实数据。

---

## 4. 目标架构设计

### 4.1 固定节拍调度器（在既有 `PlanNextTick` 基础上升级）

- 独立调度线程以单调时钟维护 `nextDeadline = T0 + k × interval`；`0.5/1/2/5 s`。
- 使用高精度可等待计时器或等价 `TimeProvider` 截止等待，禁止忙等自旋；每拍只发触发信号与拍序号，不在调度线程执行源采样或重计算。
- 时间预算：
  - `sourceBudget = min(interval × 40%, 300 ms)`（1 s → 300 ms；0.5 s → 200 ms）。
  - `publishCutoff = min(interval × 50%, 400 ms)`（1 s → 400 ms；0.5 s → 250 ms）。
- 每拍到 `publishCutoff` 即使仍有源未完成也必须发布，并在快照中保留这些源的上次真实值、原时间戳与 `Stale` 状态。
- 调度线程自身误拍或单拍超时：跳过已错过拍次并重新对齐当前时钟，不补拍、不连续追帧；记录 `DroppedTickCount`、`TickSlipMs`。

### 4.2 源级常驻 worker 与单飞邮箱

- 每个动态源一个常驻专用线程（进程快照、GPU、磁盘、网络、Work Unit、电池），不再每拍创建临时线程；线程生命周期与源一致，名称可诊断。
- 每个源槽包含：
  - `Latest: SourceSample<T>?`（最新提交结果）
  - `InFlight`、`PendingTrigger`、`PendingSequence`
  - `SourceSequence` 单调递增
- 触发规则：拍点写入 `PendingTrigger` 并唤醒；若该源已有采样在途，仅合并触发（最多记一次 pending），不并行启动第二个采样。
- 完成规则：结果返回后若序号小于等于已提交序号则丢弃；否则写 `Latest`，通知发布器；若期间有 pending 触发，立即再采样一次。
- 阻塞源不会创建新线程堆积；若调用永不返回，该源保持 `Stale/Unavailable`，调度器/其他源/UI 继续运行。
- 过渡安排：S2 完成后，`SamplingCoordinator` 源 fan-out 不再使用每拍 `DedicatedAsync` 临时线程；`DedicatedAsync` 保留给管理/存储/UI 的按需同步调用。

### 4.3 源分级、TTL 与热路径优化

| 源层级 | 示例 | 节拍 | 策略 |
|---|---|---|---|
| 核心每拍源 | Nt 进程快照（含进程 CPU/内存/磁盘计数）、系统 CPU、系统内存 | 每拍 | 预算内完成；正常 P99 目标 < 50 ms；单源故障不阻塞发布 |
| 动态每拍源 | GPU、设备磁盘、适配器网络、Work Unit、电池 | 每拍（Work Unit 可 1–2 s） | 预算内未完成用上次真实值并标旧；下一拍继续 |
| 事件驱动源 | ETW 网络、ETW 进程生命周期 | 事件触发 | 不占每拍预算；无事件按既有规则显示真实 0 或 N/A |
| 低频/静态源 | 硬件概览、SMBIOS、磁盘/网卡拓扑、驱动版本/日期、CPU 拓扑、地址/DNS | TTL 5–30 s 或显式刷新 | 永不进入每拍关键路径；热插拔/接口变化可提前失效 |

- **网络热路径**：每拍只调用 `GetIfTable2` 读取计数器；`GetAdaptersAddresses`、驱动注册表、WLAN PHY/SSID 查询、接口过滤排序走拓扑/元数据缓存（建议 TTL 5–10 秒）；接口上下线事件可触发提前刷新。
- **GPU/磁盘**：适配器枚举只做一次；PDH 会话与 D3DKMT 句柄常驻；磁盘/卷/设备元数据沿用 5 秒拓扑刷新；SMART/健康/温度保持独立低频路径。
- **硬件**：保持懒加载后台缓存，不阻塞首屏或采样。
- **采样热路径禁止**：每拍线程创建、注册表/文件系统/磁盘扫描、日志文件写入、历史数据库写入、UI 绘制、无界集合/分配。

### 4.4 源级样本契约与真实速率

每个源提交统一记录：

```text
SourceSample<T> {
    Value,
    SourceSequence,
    SampledStartedAtMonotonic,
    SampledCompletedAtMonotonic,
    SampledAtUnixMs,
    Status: Fresh | Stale | Unavailable,
    ErrorCode
}
```

- 速率指标在源内计算：`Δcounter / (本次读取单调时间 − 上次成功读取单调时间)`，不用调度拍名义间隔；Work Unit/GPU/网络等自带前值与时间戳。
- 源前值基准失效（超时、失败、暂停恢复、进程重建）时重置该源前值；首个有效样本的速率保持 `N/A`，绝不拿坏基线出值。
- 新鲜度：`age > max(2 × 该源间隔, 2.5 s)` 标 `Stale`；超过最大可接受年龄（按源定义）显示 `—` 或保留上次值并明确标注年龄；超时/无权限/失败不得写 0。
- 快照聚合读取各源最新槽；同一快照允许不同源拥有不同时间戳/状态；聚合只累加有效且未过期成员，过期成员不按 0 参与求和，排序保持 N/A 最后。

### 4.5 无 barrier 最新值发布与 UI 消费

- 发布器不等待全部源：每拍在 `publishCutoff` 用已提交源槽构建不可变快照并写入 `SnapshotStore`（只保留最新一份）。
- 迟到源完成时触发合并补充发布：50 ms 窗口最多一次，避免多源同时返回引起 UI 连续重建；不阻塞下一拍。
- UI 每次展示/刷新只读最新快照；渲染耗时超过采样间隔时跳过中间帧，绝不排队历史快照。
- 曲线按源时间戳绘图；错拍/缺测留空，不插值；正常运行时间/相对时间在绘制时按单调时间外推。
- 旧版 Snapshot/CLI 字段保持兼容；源级时间戳/状态先用于内部聚合与 UI 新鲜度，再按需扩展诊断输出。
- UI 线程只做渲染与轻量格式化，不执行源采样、PDH、SQLite、注册表或文件扫描。

### 4.6 极端状态行为

| 场景 | 行为契约 |
|---|---|
| CPU 100% | 调度器/源 worker 常驻专用线程，不依赖共享线程池；错拍跳过不补；每拍按截止时刻发布已有结果；慢源标旧；UI 线程不被采样等待阻塞 |
| 磁盘 IO 100% | 每拍热路径不读写磁盘；拓扑/硬件/驱动元数据走 TTL；PDH/SQLite/磁盘慢调用只阻塞各自 worker；核心快照继续发布 |
| 单个内核/驱动调用挂起 | 源 worker 被隔离；发布器按 `publishCutoff` 发布并标源旧值/不可用；不创建新 worker 堆积、不无限重试；调用返回后下一拍自动恢复并重置基线 |
| 0.5 秒档 | 每拍动态源预算 200 ms、发布截止 250 ms；静态/拓扑/硬件源不占每拍预算；未达预算的辅助源按 TTL 降级或标旧 |
| 暂停/后台/最小化 | 保持前台 1 秒/后台 5 秒/暂停语义；前台恢复对齐下一截止，不补发暂停期间拍次 |
| UI 渲染慢 | 采样线程照常运行；UI 消费最新快照并丢旧帧；不出现历史样本队列 |

### 4.7 观测与诊断

- 每源本地指标：`SourceDurationMs`（P50/P95/P99）、`SourceStartLagMs`、`FreshAgeMs`、`TickSlipMs`、`DroppedTicks`、`CoalescedTriggers`、`StaleSourceCount`、`WorkerRestarts`。
- 通过 `--probe-output` / 本地诊断日志输出，零遥测；探针同时输出每源时间戳/状态摘要，便于验证任务管理器与 `Get-Counter` 对照。

---

## 5. 实施任务与验收

### 5.1 P0：实时采样与发布架构

#### RT-01 源级诊断与测试夹具

- 改动：`src/WinTask.Engine/PerformanceMeters.cs`、`SamplingCoordinator.cs`、探针输出 `Program.cs`/`CliRunner.cs`；测试新增故障源/慢源/时序断言。
- 步骤：为每源记录耗时/开始延迟/年龄/丢拍/合并次数；新增可注入阻塞、永不返回、随机延迟、抛异常的源测试夹具；记录当前基线数据。
- 验收：探针可输出每源 P50/P95/P99；故障注入测试在实现前能稳定复现当前全局等待问题；现有测试与性能门禁不回归。
- 回滚：诊断字段仅本地输出，可独立关闭/回退。

#### RT-02 热路径缓存与源级 TTL

- 改动：`NetworkProbe.cs`、`NetworkMetricsSource.cs`、`DiskProbe.cs`/`DiskMetricsSource.cs`、`HardwareInfoSource.cs`、`PdhGpuSource.cs`。
- 步骤：网络每拍只读 `GetIfTable2` 计数器；地址/驱动/接口/WLAN 元数据缓存 5–10 秒并支持接口变化失效；核对磁盘 5 秒拓扑与 GPU 一次性枚举；不在热路径读注册表/文件/枚举慢设备。
- 验收：网络稳态 SourceDuration 下降；采样结果与元数据变化一致（接口上下线/驱动刷新可触发失效）；无新依赖/权限。
- 回滚：TTL 缓存可关闭强制每拍刷新；失效错误保留旧元数据并在诊断标记。

#### RT-03 源预算与发布截止

- 改动：`SamplingCoordinator.cs`（`SamplingOptions`/`SourceBudgetMs`、源级超时、`PlanNextTick` 结合预算）。
- 步骤：预算按 `min(interval×40%,300ms)`、发布截止 `min(interval×50%,400ms)` 落地；到截止必发布；超时源标旧；后台/暂停保持现有间隔。
- 验收：0.5/1/2/5 秒档节拍边界误差与丢拍统计符合目标；单源阻塞不再推迟整份快照；现有 Engine 调度测试通过。
- 回滚：预算可通过配置恢复旧值（仅作回滚，不长期保留）。

#### RT-04 常驻源 worker 与单飞邮箱

- 改动：新增源 worker/mailbox 组件（Engine 内）；`SamplingCoordinator.ReadAsync` 改为向常驻 worker 提交触发并等待/读取提交槽；移除采样路径的每拍 `DedicatedAsync` 临时线程。
- 步骤：每动态源常驻线程；单源单飞、pending 合并、序号覆盖、异常捕获与健康状态；worker 关闭/资源释放与采样管理器生命周期一致。
- 验收：0.5 秒档无每拍线程创建（线程数稳定）；单个阻塞/永不返回源不影响其他源与发布；源恢复后自动回到 Fresh；`Task.Run` 仍为 0。
- 回滚：Revert 此任务即可回到 `DedicatedAsync` 过渡实现；不修改外部 CLI schema。

#### RT-05 无 barrier 最新值发布器

- 改动：`SamplingCoordinator.cs`、`SnapshotStore`/快照构建逻辑、`ProcessMetricsTracker` 接入。
- 步骤：发布器从各源最新提交槽合成不可变快照；在 `publishCutoff` 强制发布；迟到结果 50 ms 合并补充发布；丢弃旧序号；只保留最新快照。
- 验收：慢源/多源同时迟到测试中，快照发布不会等待全部源；快照序列单调；无旧样本覆盖新样本；UI 只收到最新状态；首拍/半成品字段保持 N/A 语义。
- 回滚：保留旧发布路径作为特性开关回退（仅回滚窗口），默认走新发布器。

#### RT-06 源级时间戳、状态与真实速率

- 改动：`RawSamples`/`SystemMetrics`/Engine 追踪器（`ProcessMetricsTracker`、`Pdh*Source`、`DiskMetricsSource`、`NetworkMetricsSource`）；快照模型内部字段。
- 步骤：源提交样本带开始/结束单调时间、墙上时间、状态；进程 CPU/磁盘、GPU、网络、Work Unit、磁盘设备速率改用源自身实际时间差；超时/恢复重置前值；CLI/历史读取兼容。
- 验收：故障/延迟注入下速率仍准确（与参考计时对照）；长时间运行/进程退出/PID 复用/源恢复无坏基线；首拍 N/A；快照内各源时间戳可追溯。
- 回滚：保留快照级时间戳兼容字段；源级状态字段可关闭展示，计算逻辑按测试结果回退。

#### RT-07 UI 新鲜度与无积压消费

- 改动：`AppModel.cs`、`PerformancePage.cs`、`ShellPage.cs`、状态栏/提示；Headless/GoldenShots 更新。
- 步骤：读取快照时使用各源时间戳/状态；旧于阈值的源显示 `Stale`/年龄/`—`；正常值保持既有格式；曲线按源时间戳落点、缺测留空；渲染慢时直接消费最新快照；不排队、不插值、不把旧值冒充新鲜。
- 验收：模拟慢渲染/慢采样时 UI 只显示最新状态；更新/暂停/恢复/切换页面行为正确；Headless 与黄金截图更新通过；UI tick ≤4 ms 门禁不回归。
- 回滚：源级陈旧标记与曲线留空可独立开关（仅回滚），基础数值与结构保持。

#### RT-08 极端负载、0.5 秒与探针门禁

- 改动：`tests/WinTask.Engine.Tests`、`tests/WinTask.Windows.IntegrationTests`、`tests/WinTask.UI.HeadlessTests`、探针/性能测试脚本、CI 门禁配置（按需）。
- 步骤：故障注入（阻塞 5 秒、永不返回、异常、随机延迟）；受控 CPU 100% 与高磁盘 IO 压力脚本；0.5 秒档连续运行；探针新增源级统计；更新 `docs/wintask-test-performance-plan.md` 与 CI 门禁。
- 验收：达到 §6 验收矩阵全部阈值；无伪造 0/无历史积压/无队列增长/无线程泄漏；既有冷热启动、切页、1000 行滚动、排序、UI tick、空闲 CPU、工作集 80 MB 门禁不回退。
- 回滚：极端测试仅增加测试与探针，可按环境跳过（不得删除既有断言）；生产降级策略按 RT-03/RT-04 回退。

### 5.2 P2：Wi-Fi 信息补齐（可与 P0 并行，低风险）

#### RT-09 WLAN SSID、信号强度与 DNS 名称

- 改动：`WlanProbe.cs`（已解析连接属性，扩展读取 SSID/`wlanSignalQuality`）、`NetworkProbe.cs`、`NetworkAdapterMetrics`、`PerformancePage.cs` 网络统计 facts、英文词条、Headless/集成测试与黄金截图。
- 步骤：同一 `WlanQueryInterface(wlan_intf_opcode_current_connection)` 结果中读取 SSID、信号质量（0–100% 展示）、补显示已存在 `DnsName`；断开/查询失败显示 `—` 不伪造 0；不新增线程/依赖/权限。
- 验收：WLAN 页与 WTM 同拍一致（SSID/信号强度/DNS 名称；数值变化允许采样时差）；非 Wi-Fi/未连接/非英文系统回退正确；Headless/黄金截图更新通过。
- 回滚：只增加可选字段与展示，可直接回退 UI 展示；不影响 PHY 连接类型。

---

## 6. 测试、性能门禁与验收矩阵

| 项 | 目标/门禁 |
|---|---|
| 正常 1 秒档 | 所有动态源 P99 < 300 ms；源开始延迟 P95 < 50 ms；丢拍 0；拍间隔抖动在可解释范围 |
| 0.5 秒档 | 每拍动态源 P99 < 200 ms；发布截止 250 ms；无每拍线程创建；无队列增长 |
| 故障注入 | 阻塞/永不返回源不阻塞其他源与发布；问题源标旧/不可用；恢复后 1–2 拍回到 Fresh；无 0 伪造 |
| CPU 100% | 核心源持续出新鲜快照；辅助源按需标旧；UI 响应与既有 UI tick 门禁保持 |
| 磁盘 IO 100% | 热路径不触发磁盘/注册表阻塞；核心快照继续；慢源隔离并标旧 |
| 数据真实性 | 首拍速率 N/A；超时/无权限不写 0；源恢复重置基线；速率与参考工具/实际时钟误差在既有规格容差内 |
| 兼容性 | CLI/MCP `schemaVersion=1` 字段保持；现有 365 项测试全部通过并新增覆盖；ArchitectureTests 继续禁止 `Task.Run` |
| 既有门禁 | 冷启动 ≤400 ms、热启动 ≤150 ms、切页 ≤50 ms、1000 行滚动 P95 ≤16.7 ms、排序 ≤100 ms、选键盘 ≤16 ms、UI tick ≤4 ms、空闲 CPU ≤0.2% 单核、空闲工作集 ≤80 MB（目标 60 MB）不回退 |
| 文档 | 完成 ADR-0052、指标规格（源级时间/陈旧语义）、测试与性能计划、验证记录；文档索引/链接守卫通过 |

**测量方法**：同机同配置，预热 1 次 + 正式至少 5 次取 P95；故障注入与压力脚本原始数据随版本归档；无数据或未执行项不得标记通过。

---

## 7. 风险、回滚与不做项

### 7.1 风险与缓解

- 常驻线程数量（1 调度 + 1 发布 + 动态源 worker 数）对工作集/句柄的影响：每个 worker 使用有界栈与轻量邮箱，实测确认不突破 80 MB 门禁；不保留每拍临时线程。
- 采样线程优先级提升与 CPU 争夺：核心 worker 使用受控优先级并保持工作极短；通过 100% CPU 压力测试对比 UI tick/前台响应，不无限提升优先级。
- 源 worker 无限阻塞无法安全强杀：隔离并标 `Stale/Unavailable`，定义最大年龄与恢复后基线重置；不通过重启新线程掩盖挂起。
- 源级时间戳/状态模型改动面广：先加内部字段保持 CLI 兼容，分阶段合并；每阶段跑全量测试与探针基线对比。
- 0.5 秒档与 80 MB 空闲工作集/UI tick 4 ms 的权衡：在物理基准机按验收矩阵验证，未达标时先降级静态源频率或优化热路径，不弱化门禁。

### 7.2 不做项

- 不用 `Task.Run` 或共享线程池重新包装同步源；保持专用线程/异步边界与架构测试禁令。
- 不把 ETW 全量事件当作每拍快照的可靠队列；ETW 仅做事件增量并保留丢失计数。
- 不通过插值、伪造 0、隐藏过期数据制造“实时”观感。
- 不新增内核驱动、服务、WMI/厂商 SDK 或管理员默认权限。
- 不改动既有指标定义/展示语义（除源级新鲜度/年龄字段），不改变 CLI/MCP 既有字段与排序/N/A 规则。
- 不在本方案重新列入已落地优化项。

---

## 8. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-25 | 初版 36 项优化总览 |
| v1.1 | 2026-12-26 | 补充方案论证 |
| v1.2 | 2026-12-26 | 补充二次论证与分波次方案 |
| v2.0 | 2026-12-26 | 36 项审计重写：去除已实现/不合理项，仅保留 UWP 窗口归属与 Catalog 签名两项 |
| v2.1 | 2026-12-26 | 追加 §10 统一采样实时性与资源争用方案 |
| v3.0 | 2026-12-26 | 重写为完整最优方案：移除已落地项（UWP/Catalog/内存磁盘对齐/GPU 硬件保留/Wi-Fi PHY/固定节拍基础/`Task.Run` 清理）；整合任务管理器、系统计数接口（PDH/ETW）与同类监控工具的设计对照；保留实时采样与最新真实数据架构（RT-01～RT-08）与 Wi-Fi 信息补齐（RT-09）及完整验收/回滚 |
