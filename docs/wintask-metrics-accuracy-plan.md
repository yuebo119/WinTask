# WinTask 百分比指标与 CPU 频率准确性优化方案（v1.1）

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.1（2026-12-27，补充方案论证与实施任务清单；审计基线 `main` = `30edf68`，408/408 测试） |
| 状态 | 已实施（2026-12-27：M-01～M-04、M-06 已落地并通过自动化验证；M-05 待 Win11 2026+ NPU 实机验证，未改代码；详见验证记录 §46） |
| 目标版本 | 0.4.x 缺陷修复批次（M-01～M-04、M-06）；M-05 待 Win11 NPU 实机验证 |
| 关联文档 | [指标口径](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[架构设计](wintask-architecture-design.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md) |
| 核心原则 | 行业标准与 Windows 同源口径优先；可解释、可对照、可回归；不改采样架构与分层；不新增运行时依赖；不引入驱动、服务或提权 |

---

## 0. 摘要与判定总表

本方案对 WinTask 全部百分比指标和 CPU 频率显示做只读审计。大多数核心指标使用行业通用或 Windows 任务管理器同源定义，不需要修改；确认需要处理的问题如下：

| 编号 | 核心判定 | 优先级 | 影响 | 是否修改 |
|---|---|---|---|---|
| M-01 | GPU `GPU Engine` 实例按进程给出份额；整卡/引擎% 当前取进程最大值，违反“同引擎跨进程求和后取最忙引擎” | P0 | 多进程共享引擎时整卡 GPU%、引擎表、性能页、历史/托盘/诊断低报 | 修改 |
| M-02 | CPU 频率有 PDH 采样与 `CallNtPowerInformation` 两套数据源；PDH 样本无新鲜度，失败后旧值不回退；基准频率首拍来源不稳定 | P1 | 同一程序两个当前频率；详情页可为过期值；与外部工具对照误导 | 修改 |
| M-03 | 资源百分比模式下磁盘单元格分母为“全部物理盘当前吞吐合计”，表头为“最忙磁盘活动时间%”，同列两种指标 | P1 | 低吞吐时百分比剧烈波动或被截为 100%，不能与任务管理器/活动时间对照 | 修改（推荐方案 B） |
| M-04 | 网络利用率把发送+接收合计除以链路容量并 clamp 100%，全双工/多适配器语义未在界面说明 | P2 | 双向满载提前到 100%，多适配器进程份额偏低 | 仅补说明，不改公式 |
| M-05 | NPU 利用率取所有 `NPU Engine` 实例最大值；实例是否按进程划分未验证 | P2（待验证） | 若为每进程实例，与 M-01 同类低报 | 实机验证后决定 |
| M-06 | 指标规格与实现存在文字漂移及能力声明过度 | P2 | 文档与代码不一致，验收依据失真 | 同步文档 |

**判定原则**：百分比必须能说清分子、分母、时间窗口、是否可加以及数据来源；同一指标全链路只能有一个定义和一个生产者。聚合方式必须符合数据源语义（例如 per-process 计数不能直接取最大当作物理引擎占用）。不满足者列入 M-01～M-03，用词不准确者列入 M-04/M-06。

---

## 1. 问题论证与优化方案

### 1.1 M-01：GPU 引擎利用率按物理引擎汇总（P0）

**事实与证据**

- `PdhGpuSource.ReadEngineCounter`（`src/WinTask.Windows/PdhGpuSource.cs:309-358`）读取 PDH `\GPU Engine(*)\Utilization Percentage`。实例名格式为 `pid_<PID>_luid_<High>_<Low>_phys_<n>_eng_<ord>_engtype_<Type>`，当前解析器已输出 `pid`、`luid`、`eng` 序号和 `engtype`（`PdhGpuSource.cs:621-690`），未解析 `phys`。
- 当前按 `(LUID, engtype)` 分组，对同一组内多个进程实例执行 `Math.Max(existing.Utilization, value)`（`PdhGpuSource.cs:341-348`）。适配器整卡利用率再从这些最大值中取最大（`PdhGpuSource.cs:166-208`）；引擎分项表直接使用这些值。
- PDH 的每个 `GPU Engine` 实例表示**单个进程在单个物理引擎上的占用份额**。微软 DirectX 团队对任务管理器 GPU 数据的说明是：整卡 GPU% 取最繁忙的单个引擎（不是所有引擎求和或平均），每进程 GPU% 取该进程跨所有 GPU/引擎的最繁忙引擎；社区项目 NetSpeedTray 的实测也验证同一引擎多个进程份额需要相加后与任务管理器吻合（44% + 34% + 13% → 约 91%，取进程最大值只有约 44%）。

**推理：为什么当前算法必然低报**

设进程 p 在物理引擎 e 上的份额为 `u(p,e)`，则：

```text
物理引擎占用        E(e) = min(100, Σp u(p,e))
适配器整卡利用率    U    = max_e E(e)
每进程 GPU%         P(p) = max_e u(p,e)
```

当前实现计算的是 `U' = max_e max_p u(p,e)`。由于 `max_p u(p,e) ≤ Σp u(p,e)`，恒有 `U' ≤ U`；只有每个引擎至多一个进程有非零份额时等号成立。三个进程共享同一 3D 引擎各占 40%/30%/20% 时，正确值 `E = 90%`，当前 `U' = 40%`，低报一半以上。

**备选方案排除**

- 继续取进程最大值：缺陷本身，排除。
- 所有引擎求和或求平均：各引擎可并行且可能共享底层核心，求平均会稀释满载单引擎，求和会把并行引擎重复计入超过 100%，也与 DirectX 官方“最忙引擎”定义不符，排除。
- 每进程先求和再取最大：会把同一进程在不同并行引擎上的占用相加，不能代表任一物理引擎的真实负载，排除。
- 正确顺序只能是：**先按物理引擎汇总所有进程（0–100 clamp），再在引擎间取最大**。

**优化方案**

1. 扩展 `TryParseEngineInstance` 输出 `physOrdinal`（解析 `phys` 后整数，缺失默认 0，非法拒绝），保持现有测试调用兼容。
2. 数据结构从 `Dictionary<(luid), Dictionary<engtype, ...>>` 改为按物理引擎身份分组：键 `(Phys, Ordinal)`，值保存累加的 `Utilization`、显示用 `EngineType` 文本及排序序号。理由：`engtype` 只是显示标签，同一物理引擎可能因驱动/空标签/别名出现不同文本，不能作为身份键。
3. 对每个有效实例累加 `Utilization`（忽略 `CStatus != 0`、非有限值、负数、解析失败、非活动 LUID）；聚合后 `Math.Clamp(sum, 0, 100)`。适配器 `UtilizationPercent` 取各引擎汇总值的最大者，`BusiestEngine` 为对应引擎名；引擎分项列表按序号/名称排序并展示相同汇总值。
4. 每进程语义保持现状：`_processUtil` 仍按 PID 取所有 GPU/引擎实例的最大值，并保留多 GPU 时的 `(GPU n)` 标签，与 DirectX 官方每进程定义一致。
5. 把“实例集合 → 物理引擎汇总 → 最忙引擎”抽成内部纯函数/累加器，便于无 GPU 的 CI 用固定实例名和值做回归，不依赖真实 PDH。
6. 下游自动受益：`TableSummary.cs:41-51`、性能页 GPU 卡片与引擎表、历史 GPU 帧（`HistoryModels.cs:97-101`）、托盘/覆盖层、`DiagnosisEngine` 均读取 `GpuAdapterMetrics.UtilizationPercent`/`Engines`，无需逐处改公式，只需加入防止回退的断言。

**验证与风险**

- 单元/解析测试：同引擎 `44+34+13=91`、`40+30+20=90`；不同引擎不求和（A 40+30，B 45+35 → 80）；不同 `phys`/LUID/`eng` 序号不合并；同序号不同 `engtype` 标签仍合并；单进程值不变；>100 clamp；NaN/负值/无效状态被忽略；`phys` 缺失/非法解析边界。
- 实机：同时运行两个以上同 GPU 引擎的进程，核对 WinTask 与任务管理器性能页 GPU%（容差按规格 §8 绝对 ≤5 个百分点）及引擎分项曲线。
- 风险：采样窗口错位导致求和瞬时略超 100%，用 clamp 处理；字典热路径开销需保持在 GPU 源预算内；失败可还原本任务提交，无数据/协议/权限变更。

---

### 1.2 M-02：CPU 频率单一数据源与采样失效回退（P1）

**事实与证据**

- 主页面“速度”使用 `system.Cpu.CurrentFrequencyMhz`（`PerformancePage.cs:219, 2950`）。其来源是 `CpuFrequencySampler`（`src/WinTask.Windows/CpuFrequencySampler.cs`）：约 700 ms 读取 PDH `Processor Frequency` 与 `% Processor Performance`，按每逻辑处理器 `Frequency × % Processor Performance / 100`（`:177`）发布数组（`:189`），`ReadFrequency` 再对有效核取平均（`NativeProcessSnapshotSource.cs:455-525`）。
- CPU 详情页“当前 / 基准频率”读取 `hardware.Cpu.CurrentFrequencyMhz`（`PerformancePage.cs:3290`），来自 `HardwareInfoSource.ReadCurrentMhz()` 的一次性 `CallNtPowerInformation(ProcessorPowerInformation)`（`HardwareInfoSource.cs:680-711`），并经 `HardwareService` 缓存；普通 `EnsureHardwareAsync(false)` 在已有缓存时不会刷新（`AppModel.cs:2375-2395`）。
- `CpuFrequencySampler.GetLatest()`（`:62`）只返回数组、无采样时间戳；`ReadFrequency` 一旦拿到 `perCore` 就无条件覆盖 `CallNtPowerInformation` 平均值。PDH 查询失败或卡住后会无限沿用最后一次数组。
- 基准频率来源不稳定：`ReadFrequency` 首拍以 `ProcessorPowerInformation.MaxMhz` 平均值为 `BaseFrequencyMhz`（`:503-508`），随后 `_baseFrequencyMhz` 才读取注册表 `~MHz`，首拍与后续可能不同；`CpuSystemMetrics.CurrentFrequencyMhz` 的 `MetricSource` 固定为 `Win32`（`NativeProcessSnapshotSource.cs:444`），与 PDH 主路径不符。
- 外部对照：截图 `4.48 GHz` 与 `4.50 GHz` 仅差 0.02 GHz（0.4%），是独立采样时刻差异，不是公式错误。Windows 11 24H2/25H2/26H1/26H2 安装 2026-11-19 KB5132057 及之后更新后，任务管理器“速度”存在微软已确认的显示缺陷（停在基准频率或固定低值，其他工具正常）。任务管理器“速度”的常规公式与 WinTask 主路径相同：`基准频率 × % Processor Performance / 100`（PerfMon `Processor Information` 计数器同源）。

**推理：为什么必须统一数据源与新鲜度**

- 同一指标在同一界面出现两个值，且详情页来自不刷新的一次性缓存，违背“一个指标一个生产者”原则；用户无法知道哪个值对应当前时刻。
- 采样系统有明确周期（约 700 ms），没有时间戳就无法区分“最新样本”和“陈旧样本”，失败时会把旧值当作新值发布，违背项目“不伪造/不陈旧冒充”的数据可靠性规则。
- 基准频率是静态属性，首拍用 `MaxMhz` 推导、后续用注册表，数值定义不稳定；基准频率应一次解析并在生命周期内复用。
- 频率是硬件动态量，任何两个独立采样的程序都不保证逐位相同；方案目标是定义清晰、来源唯一、失效可解释，而非追平任务管理器的瞬时采样；尤其在 KB5132057 影响下，任务管理器“速度”本身不可作为基准。

**优化方案**

1. **统一实时源**：`PerformancePage.BuildDetail` 的“当前 / 基准频率”改用 `system.Cpu.CurrentFrequencyMhz` 与 `system.Cpu.BaseFrequencyMhz`，与侧栏、统计卡、每核频率网格读取同一快照；硬件概览仅保留静态字段 `BaseFrequencyMhz`，从 `CpuHardwareInfo` 移除 `CurrentFrequencyMhz`（或不再展示且不参与实时页面），删除 `HardwareInfoSource.ReadCurrentMhz` 的一次性实时读取。
2. **基准频率解析一次**：`NativeProcessSnapshotSource` 解析顺序固定为注册表 `~MHz` → PDH `Processor Frequency` 各实例平均 → `ProcessorPowerInformation.MaxMhz` 平均；成功后进程生命周期内复用。`CpuFrequencySampler` 以同值为 `Processor Frequency` 缺失回退。`CpuSystemMetrics.BaseFrequencyMhz` 的 `MetricSource` 按实际来源标记，不再固定为不一致的值。
3. **采样新鲜度**：`CpuFrequencySampler` 每次成功采样发布不可变快照 `(Values, SampledAtTimestamp, MeasuredBaseMhz)`，时间戳用 `Stopwatch.GetTimestamp()`；新增 `TryGetFresh(now, maxAgeMs, out sample)`，`maxAgeMs = Math.Max(3 × 700 ms, 2.5 s)`（与项目源级新鲜度参数风格一致）。`PdhCollectQueryData` 失败、空值、异常不更新采样时间戳。
4. **明确回退**：`ReadFrequency` 仅在 PDH 快照未过期时采用 `perCore` 与平均值；过期或不可用时用 `CallNtPowerInformation(ProcessorPowerInformation)` 平均 `CurrentMhz`，`coreFrequencies = null`（每核显示 `—`），`MetricSource.Win32`，支持时置 `Estimated`。PDH 恢复后下一次发布自然接续，不伪造中间点。
5. **语义标注**：UI tooltip/aria 统一为“各逻辑处理器平均当前时钟（`Processor Frequency × % Processor Performance / 100`，约 700 ms 采样，估算值，不是有效时钟或硬件实际时钟）”；详情字段改为“当前频率（平均）/ 基准频率”。规格 §1.3 记录公式、阈值、回退、来源、与 PerfMon 对照方式及 KB5132057 已知缺陷；不针对微软 bug 改公式。

**备选方案排除**

- 全应用改用 `CallNtPowerInformation`：该 API 同样是系统估算，且会失去 PDH 与 PerfMon/任务管理器公式的可对照性，排除。
- 读取 MSR/TSC 实际频率：需要内核驱动/高权限，违反默认标准权限与无驱动约束，排除。
- 平滑或强行对齐任务管理器“速度”：会追逐外部采样时序与 KB5132057 显示缺陷，排除。
- 保留双源但同步刷新硬件缓存：仍有两套采样时刻和两种误差，未解决“一个指标一个源”，排除。

**验证与风险**

- 单元测试：新鲜度阈值内/边界/超时/failure 不更新时间；基准频率优先级与全缺失返回 `Unavailable`；平均值跳过 null/0/负值；全部无效返回 null。
- Headless 回归：构造 `HardwareOverview.Cpu.CurrentFrequencyMhz` 与 `Snapshot.System.Cpu.CurrentFrequencyMhz` 不同值的页面，断言详情页显示快照值；侧栏、统计卡、详情、每核数值一致；tooltip/aria 含“平均估算/约 700 ms/非有效时钟”。
- Windows 集成：读取 PDH `\Processor Information(_Total)\% Processor Performance` 与 `\Processor Information(_Total)\Processor Frequency`，计算 `频率 × 百分比 / 100` 与快照对照（容差建议相对 ≤5% 或绝对 ≤150 MHz，写入规格）；多次采样避免窗口错位。手动对参照用 PerfMon 公式，不用受 KB5132057 影响的任务管理器速度。
- 风险：删除 `CpuHardwareInfo.CurrentFrequencyMhz` 需清理引用与测试；回退阈值 2.5 s 高于 700 ms 周期，正常不会误判过期；快照路径仍只读 `Volatile.Read`，无锁无阻塞。

---

### 1.3 M-03：资源百分比模式的磁盘列语义统一（P1）

**事实与证据**

- 资源百分比模式由设置/命令面板开启（`ProcessPage.cs:71`，`AppModel.Management.cs:1329-1332`）。
- 内存：`PrivateWorkingSet / TotalPhys × 100`（`ProcessCellFormatter.cs:31,97`，分母 `ProcessPage.cs:35`）。网络：`进程 Mbps / 有效链路容量 Mbps × 100`（`ProcessCellFormatter.cs:44-45`，与表头共用容量分母）。CPU/GPU 本身即百分比。
- 磁盘：单元格为 `ProcessDiskBytesPerSec / Σ(各物理盘 ReadBytesPerSec + WriteBytesPerSec) × 100`（`ProcessPage.cs:40-45`，`ProcessCellFormatter.cs:38`）；表头“磁盘%”为 `Summary.DiskPercent = max(ActivityPercent)`（`TableSummary.cs:33-36`），来源 `100 − % Idle Time`（`DiskMetricsSource.cs:201-210`）。

**推理：为什么这是缺陷**

- 百分比要有确定分母：容量（内存/链路）或固定系统总量（逻辑处理器总时间）。磁盘单元格分母是“当前全部物理盘读+写吞吐之和”，随其他进程负载实时变化，不是磁盘容量也不是设备活动时间；总吞吐接近 0 时任何微小 I/O 可得高百分比，总吞吐很高时同一进度百分比又被稀释。
- 表头与单元格在同一列展示两个不同物理量（时间忙占比 vs 吞吐份额），用户无法相加或对照；也无法与任务管理器进程列（MB/s）和资源监视器活动时间对照。
- 标准权限快照（NT `IoCounters`）只有每进程 I/O 字节速率与每物理盘空闲/忙时间，没有每进程 I/O 服务时间归属；`% Disk Time` 本身会随并发请求漂移，项目已正确改用 `100 − % Idle Time`。若要得每进程活动时间份额，需要按进程归属服务时间（ETW/额外采样与权限），非现有数据源可低成本准确得出。

**方案比较与选择**

- **方案 B（推荐）**：百分比模式下磁盘列保留实际吞吐（`FormatBytesPerSecond(row.DiskBytesPerSecond)`，读+写），tooltip/aria 与规格说明“磁盘没有稳定容量分母；保留实际吞吐，表头百分比为最忙磁盘活动时间”。理由：符合任务管理器进程磁盘列行业惯例；消除伪精确百分比；改动最小。
- **方案 A（备选）**：保留现公式，但单元格改名“磁盘吞吐占比”，列头/无障碍/复制与 tooltip 全部标注“读+写速率 ÷ 所有物理盘读+写速率合计，非设备活动时间”，规格写明表头 `ActivityPercent` 与单元格不同源。仅在产品坚持百分比视觉时采用。
- **方案 C（排除）**：用“进程吞吐占总量比 × 磁盘活动时间”估算进程活动份额。偷换概念、无数据源依据，排除。

**实现（方案 B）与验证**

- `ProcessCellFormatter.Text` 的 `Disk` 分支在 `ResourceDisplayMode.Percent` 下返回实际吞吐；`ProcessTablePainter` 单元格、tooltip、无障碍、复制路径同步；移除磁盘百分比调用与 `ProcessPage.totalDisk` 未用计算；`TableSummary.DiskPercent` 与排序（`DiskBytesPerSecond`）不变。
- Headless：百分比模式磁盘列显示 `x MB/s` 而非 `%`；内存/网络仍为 `%`；tooltip/aria 文案正确；默认实际模式无回归。规格 §0.3/§2.2/§3.1 同步。

---

### 1.4 M-04：网络利用率全双工与多适配器说明（P2）

**事实与判断**

- 公式：优先在线非虚拟物理适配器（无物理时回退虚拟）的 `Σ发送 Mbps + Σ接收 Mbps ÷ Σ链路速度 Mbps × 100`，clamp 0–100（`NetworkUsage.cs:27-66`）；进程网络百分比复用同一容量分母（`ProcessCellFormatter.cs:44-45`）。表头 `<10%` 保留一位/`<0.05%` 显示 `<0.1%`（`Formatting.cs:34-50`）是正确的防空转处理。
- 这不是计算错误，而是定义选择：全双工链路上发送与接收可同时进行，两者相加会较早达到 100% 并被截断；部分工具按方向或取 `max(方向)/容量`。多物理适配器时容量分母为全部有效物理适配器之和，单进程若只走一张网卡会显得偏低。

**论证：为何只补说明不改公式**

- 现有定义与规格 §4.1/§4.2、表头与单元格共用分母的已有设计自洽，改动公式会改变既有历史/截图/测试基线，且“合计吞吐/容量”仍是常见资源利用率表达。
- 真正的问题在界面未解释“合计”和“全双工截断”，用户容易把 100% 当成链路满速或故障；补充 tooltip/aria 与规格即可消除歧义，成本远低于改变指标语义。
- 分方向利用率（发送/接收或最大值）属于新显示需求，涉及布局、格式化、测试与历史数据解释，列入后续需求，不在本批次。

**实施与验证**

- 网络表头与进程网络百分比 tooltip/aria 增加：“发送 + 接收合计 ÷ 在线物理适配器链路容量合计；全双工双向满载可能达到 100% 截断；多适配器按容量合计。”同步中英文资源；规格 §4.1/§4.2 补充；数值/排序不变，Headless 校验文案与数值无回归。

---

### 1.5 M-05：NPU 引擎聚合验证（P2，待硬件）

**事实与推理**

- `PdhGpuSource.ReadNpu`（`PdhGpuSource.cs:404-449`）对 `\NPU Engine(*)\Utilization Percentage` 所有实例取最大并 clamp 0–100。当前主机为 Windows 10 19045 且无 NPU，无法确认实例名是否包含 `pid_`、是否为每进程份额。
- 若实例为每进程份额，数学上与 M-01 相同：`max` 会低报，应改为同 NPU 物理引擎跨进程求和后取最忙引擎；若实例本身已是每引擎汇总值，当前 max 正确。没有实机证据时修改会冒破坏正确行为的风险。

**计划**

- 在 Windows 11 2026+ 带 NPU 实机采集并保存 `NPU Engine` 实例样本，与任务管理器 NPU 页/NPU 列对照；若 per-process，复用 M-01 累加器并补 fixture/集成测试；若 per-engine，保留 max 并补规格与测试。规格 §5.2 记录结论；在此之前不修改代码。

---

### 1.6 M-06：规格与文案同步（P2）

| 位置 | 漂移/缺口 | 修订 |
|---|---|---|
| `wintask-metrics-spec.md` §1.1 | 写“主实现优先 `CycleTime` 差量”，实现使用 `RawProcessSample.CpuTime100ns = UserTime + KernelTime`（`NativeProcessSnapshotSource.cs:122`、`ProcessMetricsTracker.cs:125-127`） | 按实际实现改写为标准 `% Processor Time` 口径；`CycleTime` 仅保留在 §1.2 CPU Utility 近似列。若未来改用 CycleTime 路径需单独立项 |
| §1.2 | CPU Utility 近似列 | 保留并强调非微软官方每进程算法 |
| §1.3 | 缺采样窗口/失效回退/来源/Win11 缺陷 | 补 PDH 公式、约 700 ms、新鲜度阈值与回退、`MetricSource`、平均当前时钟≠有效时钟、KB5132057 显示缺陷链接 |
| §0.3/§2.2/§3.1 | 资源百分比模式缺磁盘语义 | 按 M-03 最终选择更新 |
| §3.2 | 写“NVMe/ATA SMART”，代码仅 `DiskProbe.TryReadNvmeHealth` | 改为“当前仅 NVMe；ATA SMART 未实现” |
| §4.1/§4.2 | 未说明全双工/多适配器 | 按 M-04 补充 |
| §5.1 | 未写同引擎跨进程求和 | 按 M-01 写明实例身份、汇总与最忙引擎规则 |
| §5.2 | NPU 只写最忙引擎 | M-05 验证后补充；验证前标注待确认 |
| §6.2/§4.2/§5.1 | NVMe 寿命、Wi-Fi 信号百分比、GPU 内存说明 | 补“`100 − Percentage Used` 为厂商估算”“`wlanSignalQuality` 0–100 非 RSSI dBm”“共享显存可重复计入” |
| §9 变更记录 | 当前 v1.22 | 实施后按实际升版（v1.23+）记录 M-01～M-06 |
| `wintask-ui-ux-spec.md` | 频率/网络/磁盘 tooltip 与详情字段名 | 同步文案与字段名 |
| `wintask-0.4.0-verification.md` | 待补实施结果 | 追加测试数量、通过数、格式、AOT 体积、Win11/任务管理器/PerfMon 对照与未验证项 |

无需新 ADR：均为既有指标规格的实现修正与文案同步，不改变架构分层、依赖、安全边界或数据/schema；若 M-05 引入新 NPU 数据契约或平台能力变更，再评估 ADR。

---

## 2. 全量百分比指标审计矩阵

“结论”列中“标准”表示符合行业/Windows 定义且本次不改；“任务”指向 M 编号或保持。

| 类别 | 指标 | 公式/来源（当前代码） | 对照标准 | 结论 |
|---|---|---|---|---|
| CPU | 整机 CPU% | `(ΔKernel + ΔUser − ΔIdle)/(ΔKernel + ΔUser) × 100`，`NtQuerySystemInformation(SystemProcessorPerformanceInformation)`，回退 `GetSystemTimes`（`NativeProcessSnapshotSource.cs:340-368, 384-404`） | `% Processor Time`；Linux `/proc/stat`；Win11 2025+ 任务管理器统一时间公式 | 标准 |
| CPU | 内核/用户 CPU% | `(ΔKernel − ΔIdle)/总时间`、`ΔUser/总时间`（`:366-368`） | PerfMon `% Privileged Time`（去空闲）/`% User Time`；任务管理器拆分 | 标准 |
| CPU | 进程 CPU% | `Δ(User + Kernel)/(Δwall × N)×100`，clamp 0–100（`Metrics.cs:21-41`、`ProcessMetricsTracker.cs:125-127`、`NativeProcessSnapshotSource.cs:122`） | `% Processor Time` 进程口径；Win11 2025+ Processes/Users；`ps/top` | 标准；§1.1 文字同步 M-06 |
| CPU | 每逻辑处理器/NUMA% | 每核忙时间/总时间；NUMA 为节点内核平均（`:343-349, 406-432`） | PerfMon 每核 `% Processor Time`；NUMA 无统一标准 | 标准；NUMA tooltip 标注（M-06） |
| CPU | 当前速度/频率 | `Processor Frequency × % Processor Performance / 100`，约 700 ms PDH 平均（`CpuFrequencySampler.cs`、`NativeProcessSnapshotSource.cs:455-525`） | 任务管理器速度/PerfMon 同源公式；实际时钟需 MSR/特权工具 | 公式标准；源/新鲜度/基准修正 M-02 |
| CPU | CPU Utility 对照列 | `ΔCycleTime/(Δwall×N×baseHz)×100`，回退 `standard×current/base`（`Metrics.cs:48-81`） | 旧任务管理器进程 Utility 未公开 | 近似估算，保持隐藏+标注 |
| CPU | C1/C2/C3 空闲状态% | PDH `% C1/C2/C3 Time`，clamp 0–100（`HardwareInfoSource.cs:713-760`） | PerfMon 标准计数器 | 标准；标注为 C-State 驻留占比 |
| CPU | 热图档位/诊断阈值 | `Metrics.cs:140-185`、`DiagnosisModels.cs:112-132` | 项目自定义 | 保留 |
| 内存 | 系统内存使用率% | `(TotalPhys − AvailPhys)/TotalPhys×100`（`SystemMetrics.cs:69-70`，`GlobalMemoryStatusEx`） | 任务管理器“使用中 = 总量 − 可用” | 标准 |
| 内存 | 进程内存%（百分比模式） | `PrivateWorkingSet/TotalPhys×100`（`ProcessCellFormatter.cs:31,97`、`ProcessPage.cs:35`） | 类似 `ps/top %MEM`（用 Private WS） | 合理；tooltip 注明（M-06） |
| 内存 | 已提交/上限、内存热图 | 字节显示；Private WS/总量四档 | `CommitTotal/CommitLimit` 标准；热图自定义 | 无百分比/自定义，保持 |
| 磁盘 | 设备活动时间% | `100 − % Idle Time`，clamp 0–100（`DiskMetricsSource.cs:201-210`） | 任务管理器活动时间/资源监视器；正确避开 `% Disk Time` | 标准 |
| 磁盘 | 进程磁盘%（百分比模式） | `进程读写速率/Σ物理盘读写速率×100`（`ProcessPage.cs:40-45`、`ProcessCellFormatter.cs:38`）；表头为 `max(ActivityPercent)` | 无对应标准，与活动时间不同义 | 缺陷，M-03 修改 |
| 磁盘 | NVMe 剩余寿命%/可用备用空间% | `100 − PercentageUsed` clamp 0–100；`Available Spare` 原值（`DiskProbe.cs:258,271,279`） | NVMe Health Log 标准字段；Percentage Used 为厂商估算 | 保留；标注估算，ATA SMART 未实现 |
| 网络 | 适配器/整机网络利用率% | `(Σsend + Σrecv)/(Σ链路容量)×100` clamp 0–100；优先物理适配器（`NetworkUsage.cs:27-66`） | 吞吐/链路容量常见；全双工可分离方向 | 保留公式；补说明 M-04/M-06 |
| 网络 | 进程网络%（百分比模式） | `进程 Mbps/有效链路容量×100`（`ProcessCellFormatter.cs:44-45`） | 派生份额；与表头共用分母 | 保留；tooltip 说明 |
| 网络 | Wi-Fi 信号强度% | WLAN API `wlanSignalQuality` 0–100（`WlanProbe.cs:126-127`） | Windows Native Wifi API；非 RSSI dBm | 标准；tooltip 注明 |
| GPU/NPU | GPU 整卡%/引擎分项% | 当前各进程实例取 max，再引擎间 max（`PdhGpuSource.cs:166-208, 309-358`） | DirectX 官方：同引擎跨进程求和→最忙引擎 | 缺陷，M-01 修改 |
| GPU/NPU | 进程 GPU%/GPU 引擎列 | 进程所有 GPU/引擎取最大（`PdhGpuSource.cs:229-244, 350-354`） | DirectX 官方：进程最忙引擎 | 标准 |
| GPU/NPU | 表头/性能页/历史/托盘/诊断 GPU% | 依赖适配器 `UtilizationPercent`（`TableSummary.cs:41-51`、`HistoryModels.cs:97-101` 等） | 随 M-01 自动修正 | 随 M-01 验证 |
| GPU/NPU | NPU% | `\NPU Engine(*)\Utilization Percentage` 各实例取 max（`PdhGpuSource.cs:404-449`） | Win11 2026 任务管理器 NPU 列；实例格式待确认 | 待验证 M-05 |
| 电池/电源 | 电池电量%/健康度% | `BatteryLifePercent` 回退 `Current/FullCharge×100`；`FullCharge/Design×100` clamp 0–200（`BatteryProbe.cs:44,72,113-121`） | Windows 电源 API / `powercfg /batteryreport` 常用定义 | 标准 |
| 电池/电源 | 蓝牙设备电量% | PnP 电池属性原值 0–100（`WinRtBluetoothCollector.cs:201-222`） | Windows 标准设备属性 | 标准 |
| 电池/电源 | 进程电源使用情况 | `0.50×CPU% + 0.35×GPU% + 0.15×磁盘分`，归一，5 档（`Metrics.cs:88-125`） | 无公开标准；任务管理器同类亦为非公开估算 | 自定义估算，保留 `Estimated` |
| 其他 | 启动影响、历史均值/峰值/趋势、诊断阈值、热图档位、进度% | 自定义规则/聚合/进度 | 非行业性能指标 | 保留；说明阈值来源 |

---

## 3. 实施任务清单

### 3.1 执行顺序与提交边界

按 M-01 → M-02 → M-03/M-04/M-06 → M-05 顺序执行；每个阶段独立验证并按逻辑单元提交：T-01～T-04 一组，T-05～T-08 一组，T-09～T-11 一组，T-12 单独，T-13 收尾记录。只暂存本任务文件，不夹带用户其它改动。

### 3.2 任务表

| 任务 | 所属 | 具体内容 | 涉及文件/位置 | 依赖 | 完成判据 |
|---|---|---|---|---|---|
| T-01 | M-01 | 扩展 `TryParseEngineInstance` 解析 `physOrdinal`（缺失默认 0，非法拒绝），更新解析测试 | `src/WinTask.Windows/PdhGpuSource.cs:621-690`；`tests/WinTask.Windows.IntegrationTests/PdhGpuSourceParserTests.cs` | 无 | `phys_0/1`、缺失/非法用例通过；现有解析测试不回归 |
| T-02 | M-01 | 新增物理引擎累加器/纯函数；键 `(Phys, Ordinal)` 保留显示标签，跨 PID 求和并 clamp 0–100；返回引擎分项与最忙引擎；保持 `_processUtil` 每进程最忙语义 | `src/WinTask.Windows/PdhGpuSource.cs:32, 309-358` | T-01 | 纯函数可在无 GPU 环境测试；进程语义断言不变 |
| T-03 | M-01 | 接入 `ReadEngineCounter`、适配器 `Engines`/`UtilizationPercent`；补下游断言（`TableSummary` GPU%、历史 GPU 帧、诊断阈值仍取适配器值） | `PdhGpuSource.cs:166-208, 229-244`；`TableSummary.cs`、`HistoryModels.cs`、相关 Engine 测试 | T-02 | 引擎分项与整卡共用聚合结果；下游测试通过 |
| T-04 | M-01 | 聚合回归测试（44+34+13=91、40+30+20=90、跨引擎不求和、跨 phys/LUID/eng 不合并、同序号不同标签合并、>100 clamp、NaN/负值忽略）；实机多进程 GPU 对照；规格 §5.1 更新 | `tests/.../GpuEngineAggregationTests.cs`（新）或解析测试文件；`docs/wintask-metrics-spec.md` §5.1 | T-03 | 单元全过；实机与任务管理器 GPU% 在绝对 ≤5 pp；规格同步 |
| T-05 | M-02 | `CpuFrequencySampler` 发布带 `SampledAtTimestamp` 的不可变快照；新增 `TryGetFresh(now,maxAgeMs)`，阈值 `max(3×700ms,2.5s)`；失败不更新时间戳 | `src/WinTask.Windows/CpuFrequencySampler.cs` | 无 | 新鲜/边界/过期/failure 单元测试通过 |
| T-06 | M-02 | `NativeProcessSnapshotSource` 基准频率解析优先级固定（注册表 `~MHz` → PDH `Processor Frequency` 平均 → `MaxMhz` 平均）并复用；过期/失败回退 `CallNtPowerInformation`，`coreFrequencies=null`，按来源设 `MetricSource`/`Estimated` | `src/WinTask.Windows/NativeProcessSnapshotSource.cs:455-525`；`Metrics.cs` 相关模型 | T-05 | 基准优先级/全缺失用例；过期回退测试；每核缺失不写旧值 |
| T-07 | M-02 | 详情页改读快照 `system.Cpu.CurrentFrequencyMhz/BaseFrequencyMhz`；移除 `HardwareInfoSource.ReadCurrentMhz` 与 `CpuHardwareInfo.CurrentFrequencyMhz` 实时用途（清理引用/模型/测试）；更新 tooltip/aria 与本地化 | `src/WinTask.UI/PerformancePage.cs:3290`；`HardwareInfoSource.cs:98,680-711`；`HardwareModels.cs:31`；`Localization/*` | T-06 | 编译无残留引用；Headless 详情/概览同值；文案含“平均估算/约700ms/非有效时钟” |
| T-08 | M-02 | CPU 频率测试：Headless 用不同硬件概览/快照值断言显示快照；Windows 集成与 PerfMon `频率×%性能/100` 对照（容差写入规格）；规格 §1.3 + KB5132057 注记 | `tests/WinTask.UI.HeadlessTests/*`、`tests/WinTask.Windows.IntegrationTests/WindowsAdapterIntegrationTests.cs:70`、`docs/wintask-metrics-spec.md` §1.3 | T-07 | Headless/集成通过；对照容差与已知缺陷说明入规格 |
| T-09 | M-03 | 方案 B：百分比模式下磁盘列保留实际吞吐；`ProcessCellFormatter`/`ProcessTablePainter` 单元格、tooltip、无障碍、复制同步；清理 `ProcessPage.totalDisk` 未用计算；Headless/本地化 | `src/WinTask.UI/ProcessCellFormatter.cs:29-46`、`ProcessTablePainter.cs:1354-1465`、`ProcessPage.cs:40-45,71`、Headless 测试 | 无 | 百分比模式磁盘文本为 `x MB/s`、非 `%`；内存/网络仍为 `%`；tooltip/aria 说明；默认模式无回归 |
| T-10 | M-04 | 网络表头/进程百分比 tooltip/aria 与本地化说明全双工与多适配器；规格 §4.1/§4.2 补充 | `src/WinTask.UI/ProcessTable.cs:977`、`ProcessTablePainter.cs`、`Localization/*`、`docs/wintask-metrics-spec.md` §4.1/§4.2 | 无 | 文案存在且中英文同步；数值与排序不变 |
| T-11 | M-06 | 修订指标规格 §0.3/§1.1/§1.2/§1.3/§2.2/§3.1/§3.2/§4.1/§4.2/§5.1/§5.2/§6.2/§9（升版+变更记录）；必要时 UI 规格；核对索引与链接 | `docs/wintask-metrics-spec.md`、`docs/wintask-ui-ux-spec.md` | T-04/T-08/T-09/T-10 | 规格与实现逐项一致；ArchitectureTests 文档守卫通过 |
| T-12 | M-05 | **阻塞**：Win11 2026+ NPU 实机采集 `NPU Engine` 实例样本与任务管理器对照；若 per-process，复用 M-01 累加器并补 fixture/集成测试、规格 §5.2；若 per-engine，保留 max 并补测试与说明 | `src/WinTask.Windows/PdhGpuSource.cs:404-449`、NPU 测试与规格 §5.2 | 硬件环境 | 实例格式结论有记录；代码/测试随结论落地；未验证前不改代码 |
| T-13 | 收尾 | 全量验证（build/test/format、AOT/裁剪与体积、性能预算）；追加 `0.4.0` 验证记录；检查只提交本任务文件 | 全仓库；`docs/wintask-0.4.0-verification.md` | T-01～T-11 | 命令全过并记录；无新增警告/跳过；验证记录与未验证项完整 |

### 3.3 完成定义（DoD）

- 每项任务先补失败用例或明确现有用例覆盖，再改实现；不删测试、不弱化断言、不压制新增警告。
- 代码任务必须同步对应规格/文案，并在 `wintask-0.4.0-verification.md` 记录自动化结果与手动对照结果、未验证项。
- 不改变既有公开 JSON/CLI/MCP/历史字段集合；T-07 删除 `CpuHardwareInfo.CurrentFrequencyMhz` 时先全局搜索引用与测试。
- 不夹带用户其它未提交改动；每次提交前运行对应最小验证与 `git diff --check`。

---

## 4. 验证方法与质量门禁

### 4.1 统一命令

```powershell
dotnet build WinTask.slnx -c Release
dotnet test --solution WinTask.slnx -c Release
dotnet format WinTask.slnx --verify-no-changes
```

- 实施后执行全量测试、格式检查、AOT/裁剪构建与体积记录；相关性能门禁（采样源预算、发布截止、UI tick/排序/滚动）按仓库基线确认无回退。
- Headless/GoldenShots 文案变化只更新受影响夹具，保留英文扫描与无障碍断言。

### 4.2 手动与外部对照

- **GPU（M-01）**：同机运行多个使用同一 GPU 引擎的程序，对比 WinTask 性能页 GPU% 与任务管理器 GPU 页/引擎趋势；规格 §8 容差绝对 ≤5 pp；同时核对表头、进程页与历史一致性。
- **CPU 频率（M-02）**：使用 PerfMon/PowerShell 读取基准公式作参考：

```powershell
$perf = (Get-Counter '\Processor Information(_Total)\% Processor Performance').CounterSamples.CookedValue
$freq = (Get-Counter '\Processor Information(_Total)\Processor Frequency').CounterSamples.CookedValue
[math]::Round($freq * $perf / 100, 0)   # MHz，仅作近似核对，采样时刻不同属正常
```

若目标为 Windows 11 24H2/25H2/26H1/26H2 且已装 KB5132057 或之后更新，任务管理器“速度”可能停在基准/固定低值，按微软已知显示缺陷处理，不作为 WinTask 对照基准。

- **磁盘百分比（M-03）**：百分比模式下确认磁盘列为实际吞吐、表头仍为最忙磁盘活动时间，两者不会出现同符号不同义的百分比；核对复制/无障碍文本一致。
- **网络（M-04）**：核对表头与进程百分比 tooltip/aria 文案；数值与排序无变化。

### 4.3 回退策略

- 任务均为计算/展示层修正，无数据库 schema、协议或权限变化；单任务失败可直接还原对应提交。
- M-01 出现驱动实例名不兼容时保留解析回退并先补 fixture；求和短暂超 100% 已由 clamp 限制。
- M-02 保留 `CallNtPowerInformation` 回退；阈值常量可调但不取消过期检查。
- M-03 若产品最终选方案 A，保留原公式，仅调整标签与规格，无需数据迁移。

---

## 5. 非目标

- 不改整机/进程 CPU% 的标准时间占比定义，不把默认改为 `% Processor Utility`；与 Win10/旧版任务管理器数值差异已在规格说明。
- 不新增整机 CPU `% Processor Utility` 对照显示（需要时另立需求，读取 PDH `Processor Information(_Total)\% Processor Utility` 并标注对照）。
- 不使用 MSR/内核驱动读取硬件实际频率或“有效时钟”；维持标准权限、无驱动/服务约束，只展示 PDH 平均当前时钟并如实标注。
- 不实现 ATA SMART 解析，只在规格中如实写明当前仅 NVMe；需要时另立任务评估权限与设备兼容。
- 不改网络容量分母选择、采样间隔、CPU 电源估算、热图档位、诊断阈值、启动影响等自定义规则；不改变公开数据字段集合（T-07 清理除外，需同步全部引用）。

---

## 6. 参考依据

1. Microsoft Learn：CPU usage exceeds 100% in Task Manager and Performance Monitor if Intel Turbo Boost is active（`% Processor Time` 与 `% Processor Utility` 区别）：https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/cpu-usage-exceeds-100
2. Windows Insider Blog：Build 26120.3360（任务管理器多页面统一标准 CPU 指标，Details 保留 CPU Utility 列）：https://blogs.windows.com/windows-insider/2025/02/28/announcing-windows-11-insider-preview-build-26120-3360-dev-and-beta-channels/
3. Windows 11 25H2 Release Health：Task Manager might display incorrect CPU speed after Windows updates（KB5132057，Confirmed）：https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-25h2#task-manager-might-display-incorrect-cpu-speed-after-windows-updates
4. DirectX Developer Blog：GPUs in the task manager（整卡取最忙引擎、每进程取最忙引擎、`GPU Engine` 实例语义）：https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/
5. NetSpeedTray Issue #328：同引擎多进程 GPU 利用率低报与修复验证（社区实测旁证）：https://github.com/erez-c137/NetSpeedTray/issues/328
6. Windows Latest：Windows 11 24H2 任务管理器 CPU 公式统一报道（2025-05，KB5058411 等）：https://www.windowslatest.com/2025/05/26/windows-11-24h2s-task-manager-new-cpu-usage-formula-rolls-out-to-everyone/
7. Microsoft Learn：`Processor Information`、`GPU Engine`、`PhysicalDisk`、`GetSystemPowerStatus` 等 Windows 性能计数器/API 文档（实现依据见各节）。

---

## 7. 修订记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v1.0 | 2026-12-27 | 首版：只读审计产出 M-01～M-06、全量百分比审计总表、实施顺序、验收与回退 |
| v1.1 | 2026-12-27 | 补充各问题完整论证（事实/推理/备选排除/验证/风险）、删减重复描述、增加 T-01～T-13 实施任务清单与 DoD |
