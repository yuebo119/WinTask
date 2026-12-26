# WinTask 百分比指标与 CPU 频率准确性优化方案（v1.0）

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-27，只读审计产出，待实施） |
| 状态 | 方案已确认，代码尚未修改；按 M-01 → M-02 → M-03/M-04/M-06 → M-05 顺序分阶段实施 |
| 目标版本 | 0.4.x 缺陷修复批次（M-01、M-02、M-03、M-04、M-06）；M-05 随 Win11 NPU 物理环境验证 |
| 审计基线 | `main` = `30edf68`（ADR-0055，v1.23 指标规格，408/408 测试） |
| 关联文档 | [指标口径](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[架构设计](wintask-architecture-design.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md) |
| 核心原则 | 行业标准与 Windows 同源口径优先；可解释、可对照、可回归；不改采样架构与分层；不新增运行时依赖；不引入驱动、服务或提权 |

---

## 0. 摘要与任务总表

本方案来自对 WinTask 全部百分比指标和 CPU 频率显示的只读审计。核心指标大多采用行业通用或 Windows 任务管理器同源定义：整机 CPU%（时间占比）、进程 CPU%、系统内存使用率、进程内存占比、设备磁盘活动时间、Wi-Fi 信号质量、电池电量/健康度、NVMe 剩余寿命、GPU 单进程利用率等无需修改。

确认需要处理的问题按优先级如下：

| 编号 | 问题 | 优先级 | 影响 | 主要文件 | 结论 |
|---|---|---|---|---|---|
| M-01 | GPU 适配器/引擎利用率对同引擎多进程取最大值，Task Manager 要求先按引擎汇总进程再取最忙引擎 | P0 | 多进程共享 GPU 引擎时整卡 GPU%、引擎表、性能页、历史/托盘/诊断均低报 | `src/WinTask.Windows/PdhGpuSource.cs` | 建议修改 |
| M-02 | CPU 频率主页面与详情页数据源不一致；PDH 采样失败后旧值不回退；基准频率首拍来源不稳定 | P1 | 同一程序出现两个“当前频率”，详情页频率可能过期；与外部工具对比出现误导 | `CpuFrequencySampler.cs`、`NativeProcessSnapshotSource.cs`、`HardwareInfoSource.cs`、`PerformancePage.cs` | 建议修改 |
| M-03 | 进程表资源百分比模式下，磁盘单元格分母为总吞吐量，与表头活动时间%不是同一指标 | P1 | 百分比模式下磁盘列语义混淆，不能与任务管理器/磁盘活动时间比较 | `ProcessCellFormatter.cs`、`ProcessTablePainter.cs`、`ProcessPage.cs` | 建议修改（推荐方案 B） |
| M-04 | 网络利用率把发送+接收合计除以链路容量并截断 100%，全双工/多适配器语义未在界面说明 | P2 | 全双工双向负载可能提前到 100%，用户易误读 | `NetworkUsage.cs`、UI tooltip/aria、规格 | 建议补充标注，不改公式 |
| M-05 | NPU 利用率对所有 `NPU Engine` 实例取最大值；若实例同样按进程划分会低报 | P2（待验证） | 有 NPU 的 Win11 2026+ 设备可能低估 NPU% | `PdhGpuSource.ReadNpu` | 硬件验证后再决定 |
| M-06 | 指标规格与实现存在文字漂移，多处标注/限制需要同步 | P2 | 文档与代码不一致，用户按规格核对会被误导 | `docs/wintask-metrics-spec.md` 等 | 建议同步文档 |

保持现状、不需要修改的指标与自定义估算见 §3 审计总表与 §5 非目标。

---

## 1. 审计范围与方法

### 1.1 范围

- 采集与计算层：`src/WinTask.Domain`、`src/WinTask.Engine`、`src/WinTask.Windows` 中全部百分比与频率相关代码。
- 展示与聚合层：`src/WinTask.UI` 中性能页、进程表、历史、托盘、诊断、资源百分比模式、详情页。
- 规格对照：`docs/wintask-metrics-spec.md` v1.22、`docs/wintask-ui-ux-spec.md`、`docs/wintask-test-performance-plan.md`。
- 外部依据：Microsoft Learn 支持文档、Windows Insider 公告、Windows 11 Release Health、DirectX Developer Blog、任务管理器行为公开说明与社区复现案例。

### 1.2 审计主机与验证边界

- 本地实机为 Windows 10 22H2 x64（19045），已对照 WinTask 与 Windows 10 任务管理器。
- 未在 Windows 11 24H2/25H2/26H1/26H2 实机复现，Win11 行为以微软官方文档、公告和公开报道为准。
- 本机无 NPU，M-05 的实例格式无法在本机验证，列为待硬件验证项。
- 本次没有修改任何代码，只产出本方案文档。

### 1.3 任务管理器口径结论（用于对照）

- **CPU 利用率%**：Windows 10 22H2 与 Windows 11 23H2 及更早版本，任务管理器性能页使用 `% Processor Utility`（按当前/基准频率倍率折算）；Windows 8 到 2024 年的这一行为由微软 KB 3200459 解释。Windows 11 24H2/25H2 自 2025 年 Insider Build 26120.3360 起并经 2025 年 4–5 月累积更新（KB5055523、KB5058411 等）统一所有页面为标准时间算法：

  ```text
  CPU % = Δ Process CPU Time ÷ (Δ Elapsed Time × Logical Processors) × 100
  ```

  Details 页保留可选的 `CPU Utility` 旧值列。WinTask 的 CPU% 已采用标准时间算法，与新 Win11 任务管理器一致；与 Win10/旧版任务管理器出现 8.7% 与 16% 这类差异属于口径不同，不是缺陷。
- **CPU 速度**：任务管理器“速度”的事实公式为 `基准/标称频率 × % Processor Performance ÷ 100`，数据来自 PDH `Processor Information`（`% Processor Performance`、`Processor Frequency`），跨逻辑处理器取平均；与 WinTask 主路径同源。注意 Win11 24H2/25H2/26H1/26H2 安装 2026-11-19 KB5132057 及之后更新后存在微软已确认的显示缺陷：任务管理器“速度”会停在基准频率或固定低值，其他监控工具仍正常。该缺陷只影响显示，不影响 CPU 实际性能，不能作为 WinTask 频率的对照基准。

---

## 2. 缺陷与优化项详述

### 2.1 M-01：GPU 引擎利用率按物理引擎汇总（P0）

#### 现象与证据

- `src/WinTask.Windows/PdhGpuSource.cs:309-358` 的 `ReadEngineCounter` 读取 `\GPU Engine(*)\Utilization Percentage`，实例名形如 `pid_<PID>_luid_<High>_<Low>_phys_<n>_eng_<ord>_engtype_<Type>`。
- 当前实现按 `(LUID, engtype)` 分组，对同一引擎的多个进程实例执行 `Math.Max(existing.Utilization, value)`（`PdhGpuSource.cs:341-348`）。
- 随后适配器整卡利用率从这些“每引擎最大值”中再取最大（`PdhGpuSource.cs:166-208`），引擎分项表直接展示这些最大值；进程表头 GPU%、性能页侧栏/主图、历史 GPU 帧（`HistoryModels.cs:97-101`）、托盘/覆盖层、诊断的 GPU 瓶颈都消费该结果。

#### 根因

PDH `GPU Engine(*)\Utilization Percentage` 的每个实例表示**单个进程在单个物理引擎上的占用份额**；WDDM 调度器在某一时刻把引擎分配给一个进程，因此同一引擎的总占用等于各进程份额之和。任务管理器及微软 DirectX 团队的说明是：

- 整卡 GPU% 取**最繁忙的单个引擎**（不是所有引擎求和，也不取所有引擎平均）；
- 单个引擎的占用需要先汇总该引擎所有进程的份额；
- 每进程 GPU% 取该进程在所有 GPU/引擎中的最繁忙引擎。

当前实现取“最大的单进程贡献”，等价于把最忙的单个进程当作整卡占用。多个进程共享同一引擎时会明显低报。例如同一 3D 引擎上三个进程分别 40%、30%、20%，正确结果约 90%，当前会显示约 40%。社区项目 NetSpeedTray 的同类缺陷报告与修复也复现了这一点（44% + 34% + 13% 应约 91%，原实现约 44%）。

#### 优化方案

**目标**：同一物理引擎的所有进程贡献求和后 clamp 到 0–100，再取最繁忙引擎作为适配器 GPU%；引擎分项表展示相同的汇总值；每进程 GPU% 保持现有“最忙引擎”语义不变。

1. **扩展实例解析**
   - 扩展 `PdhGpuSource.TryParseEngineInstance`（`PdhGpuSource.cs:621-690` 附近）输出 `phys` 物理适配器序号或 `physOrdinal`；解析 `phys` 关键字后的下一个整数，缺失时默认 0，保持对旧驱动/测试实例名的兼容。
   - 保留 `pid`、`luidHigh`、`luidLow`、`engineOrdinal`（`eng` 序号）、`engtype` 文本解析；继续拒绝缺少 `pid`/`luid`/`engtype` 的格式。
2. **重构引擎分组数据结构**
   - 当前键：`Dictionary<(uint High, uint Low), Dictionary<string, (double Utilization, uint Ordinal)>>`（`PdhGpuSource.cs:32`）。
   - 改为按物理引擎身份分组：`Dictionary<(uint High, uint Low), Dictionary<(uint Phys, uint Ordinal), GpuEngineAccumulator>>`，其中 `GpuEngineAccumulator` 保存 `double Utilization` 累加值、`string EngineType` 显示名与排序用 `uint Ordinal`。
   - 分组键优先使用 `(Phys, Ordinal)`，避免同一引擎被不同 `engtype` 文本（空标签、别名等）拆开；`EngineType` 取首个非空规范化名称，若后续出现更明确的非空名称可覆盖空标签。`engtype` 规范化继续走现有 `EngineTypeName` / `NormalizeEngineType`。
3. **累加与裁剪**
   - 对每个有效实例，把 `item.Value.DoubleValue` 累加到对应物理引擎的 `Utilization`；忽略 `CStatus != 0`、非有限值、负数或解析失败的实例；只有 `_activeLuids` 中的 LUID 才计入。
   - 聚合完成后对每个引擎执行 `Math.Clamp(sum, 0, 100)`；任务管理器同样以 100% 为上限。采样窗口内的轻微重复计数不应让界面显示 >100%。
   - 适配器 `UtilizationPercent` = 所有引擎汇总值中的最大值，同时记录 `BusiestEngine` 为该引擎显示名。
   - 引擎分项列表按 `Ordinal`、再按 `EngineType` 排序，`GpuEngineSample` 使用汇总值。
4. **保持每进程语义不变**
   - `_processUtil` 仍按 PID 取该进程所有引擎实例中的最大值与对应引擎名；`_processUtilLuid` 用于多 GPU 时追加 `(GPU n)` 标签。此行为与 DirectX 官方“每进程最忙引擎”一致，不需要改为求和。
   - 若同一进程在多个 GPU 上都有实例，保留现有“跨所有 GPU 取最忙引擎”的显示规则。
5. **下游自动受益**
   - `TableSummary.cs:41-51` 的 GPU 汇总、性能页 GPU 卡/引擎表、历史帧 GPU 最大值、托盘/覆盖层、`DiagnosisEngine` GPU 瓶颈阈值均读取 `GpuAdapterMetrics.UtilizationPercent` / `Engines`，修复后无需逐一改公式；只需补充断言防止未来回退。
6. **可测试的纯函数**
   - 建议把“实例集合 → 每引擎汇总 → 最忙引擎”的核心聚合抽成内部纯函数（例如 `AggregateEngineUtilization` 或 `GpuEngineAggregator`），输入为解析后的 `(Luid, Phys, Ordinal, EngineType, Pid, Utilization)` 样本或实例名与值，输出引擎分项与整卡 GPU%。这样可在无 GPU 的 CI 上做完整回归，避免依赖真实 PDH。

#### 为什么不采用其他方案

- **继续取进程最大值**：无法修正同引擎多进程低报，正是本缺陷。
- **对所有引擎求和或求平均**：DirectX 官方明确否定，GPU 各引擎可并行，求平均会把满载 3D 稀释成很低，求和会把并行引擎算成超过 100% 或重复计算共享核心。
- **对每进程分项求和**：不同进程使用不同引擎时可能把并行引擎相加，同样不等于最忙引擎。正确聚合顺序只能是“先同引擎内跨进程求和，再引擎间取最大”。

#### 影响与风险

- 正：多进程共享引擎（浏览器、桌面合成 `dwm.exe`、虚拟机、杀毒/GPU 加速程序）时 GPU% 与任务管理器更接近；性能页、表头、历史、托盘、诊断一致。
- 风险：采样窗口跨进程略有错位时求和可能短暂超过 100%，用 0–100 clamp 处理；引擎汇总值是估算性质，规格 §8 已规定与任务管理器对照容差为绝对 ≤5 个百分点。
- 性能：只在采样热路径增加一层按引擎键的字典更新，实例数通常几十到几百，内存分配可用现有引擎类型缓存/复用策略控制；需在性能验证中确认 GPU 采样仍在源预算内。

#### 验证

单元/解析测试（放在 `tests/WinTask.Windows.IntegrationTests/PdhGpuSourceParserTests.cs` 或新增 `GpuEngineAggregationTests.cs`，复用现有 `TryParseEngineInstance` 调用方式）：

1. 同引擎三进程 `44 + 34 + 13` → 91%，最忙引擎为该引擎。
2. 同引擎 `40 + 30 + 20` → 90%。
3. 不同引擎不求和：引擎 A `40 + 30`、引擎 B `45 + 35` → 取 B 的 80%，不是 150%。
4. 不同 `phys`/不同 LUID/不同 `eng` 序号互不合并；相同 `eng` 序号但 `engtype` 标签不同仍应合并到同一物理引擎。
5. 单进程值保持不变；超过 100 时 clamp 到 100；NaN、负值、无效 CStatus 被忽略且不影响其他进程累加。
6. `pid_0` 等系统实例保持现有参与规则，避免无意改变整卡口径。
7. `TryParseEngineInstance` 新解析 `phys` 的边界：有 `phys_0`/`phys_1`、缺失 `phys` 时默认 0、截断/非法数字拒绝。

Windows 集成与手动验证：

- 实机同时运行两个以上占用同一 GPU 引擎的程序（例如硬件加速浏览器 + 桌面合成/视频），对比 WinTask 性能页 GPU% 与任务管理器性能页 GPU%，按规格 §8 容差验证；同时核对引擎分项表与性能监视器/任务管理器引擎趋势。
- 现有 `WindowsAdapterIntegrationTests` 的 GPU 两拍就绪测试保持通过。

规格同步：`wintask-metrics-spec.md` §5.1 明确“整机/引擎分项 = 同引擎跨进程求和后取最忙引擎；每进程 = 跨 GPU 最忙引擎”。

---

### 2.2 M-02：CPU 频率单一数据源与采样失效回退（P1）

#### 现象与证据

- Linux/Windows 对照中用户看到 WinTask 与任务管理器 CPU 频率存在差异。截图中的 `4.48 GHz` 与 `4.50 GHz` 只差 0.02 GHz（0.4%），属于两个程序独立采样时刻不同造成的正常抖动；更大的差异需要分情况排查（见下）。
- WinTask 主页面“速度”来自 `system.Cpu.CurrentFrequencyMhz`：性能页侧栏副标题 `PerformancePage.cs:219`、统计卡 `PerformancePage.cs:2950`。
- WinTask CPU 详情页“当前 / 基准频率”却读取 `hardware.Cpu.CurrentFrequencyMhz` 与 `hardware.Cpu.BaseFrequencyMhz`（`PerformancePage.cs:3290`），其中当前频率来自 `HardwareInfoSource.ReadCurrentMhz()` 的一次性 `CallNtPowerInformation(ProcessorPowerInformation)`（`HardwareInfoSource.cs:680-711`），经 `HardwareService` 缓存，普通 `EnsureHardwareAsync(false)` 不刷新（`AppModel.cs:2375-2395`）。
- 主数据源 `CpuFrequencySampler`（`src/WinTask.Windows/CpuFrequencySampler.cs`）每约 700 ms 读取 PDH `% Processor Performance` 与 `Processor Frequency`，按每逻辑处理器计算 `Frequency × % Processor Performance / 100`（`:177`）并发布数组（`:189`）；`GetLatest()` 只返回数组（`:62`），没有采样时间戳。`NativeProcessSnapshotSource.ReadFrequency`（`NativeProcessSnapshotSource.cs:455-525`）一旦拿到 `perCore` 就用它覆盖 `CallNtPowerInformation` 的平均值，后续 PDH 失败或卡住时旧数组会被无限期沿用。
- 基准频率来源不稳定：`ReadFrequency` 首拍把 `ProcessorPowerInformation.MaxMhz` 的平均值作为 `BaseFrequencyMhz` 返回（`:503-508`），随后 `_baseFrequencyMhz` 才取注册表 `~MHz`；后续快照才返回注册表值，首拍与后续可能不同。`CpuSystemMetrics.CurrentFrequencyMhz` 的 `MetricSource` 固定为 `Win32`（`NativeProcessSnapshotSource.cs:444`），即便实际来自 PDH。
- Win11 外部背景：Windows 11 24H2/25H2/26H1/26H2 安装 2026-11-19 KB5132057 及之后更新后，任务管理器“速度”存在微软已确认的显示缺陷（停在基准频率或固定低值），其他监控工具仍正常；不能拿该状态下任务管理器“速度”当标准答案。

#### 根因

1. **同一指标两个数据源**：主页面用 PDH 采样平均值，详情页用 `CallNtPowerInformation` 一次性值，且后者缓存不刷新，数值和新鲜度都可能不同。
2. **采样新鲜度缺失**：`CpuFrequencySampler` 没有记录最近成功采样时刻，失败后 `GetLatest` 仍返回旧值，主循环也无法区分“新鲜”与“陈旧”，导致错误地覆盖回退值。
3. **基准频率解析顺序不一致**：首拍使用 `MaxMhz` 平均值，后续使用注册表 `~MHz`，且 PDH `Processor Frequency` 与注册表基准未统一。
4. **外部对照基准不可靠**：最新 Win11 任务管理器频率显示本身存在已知缺陷；正确对照是 PerfMon `Processor Frequency × % Processor Performance / 100`。

#### 优化方案

**目标**：全应用只使用一个“当前频率（平均估算）”数据源；采样失败/过期时明确回退并标注；基准频率定义唯一且稳定；详情页与概览、每核网格、侧栏显示同一快照数值。

1. **统一实时频率数据源**
   - 详情页 `PerformancePage.BuildDetail` 的“当前 / 基准频率”改用 `system.Cpu.CurrentFrequencyMhz` 与 `system.Cpu.BaseFrequencyMhz`（与侧栏、统计卡、每核网格一致）；仅当快照不可用时可按明确优先级回退硬件概览的基准值。
   - `HardwareInfoSource.BuildCpu` 不再为界面实时展示调用 `ReadCurrentMhz()`；从 `CpuHardwareInfo` 移除 `CurrentFrequencyMhz`（或保留为兼容字段但不再展示、不参与任何实时页面），避免后续再次出现双源。`BaseFrequencyMhz` 仍保留为静态硬件信息。
   - 如果硬件概览/详情有手动刷新按钮，保持其只刷新静态硬件信息，不再显示一次性的“当前频率”。
2. **统一基准频率解析**
   - 在 `NativeProcessSnapshotSource` 中一次性解析并缓存基准频率，优先级固定为：注册表 `~MHz` → PDH `Processor Frequency` 各实例平均（来自 `CpuFrequencySampler` 已有读取）→ `ProcessorPowerInformation.MaxMhz` 平均。解析成功后整个进程生命周期复用同一值，不再首拍用 `MaxMhz`、后续换注册表。
   - `CpuFrequencySampler` 使用同一基准值作为每实例 `Processor Frequency` 不可用时的回退；PDH 每实例 `Processor Frequency` 有效时仍以 PDH 原值为准。
   - `CpuSystemMetrics.BaseFrequencyMhz` 的 `MetricSource` 按实际来源标记（注册表/Pdh/Win32），不再固定 `Registry` 或 `Win32` 与实际来源不符。
3. **采样新鲜度与回退**
   - 引入不可变快照结构（例如 `CpuFrequencySample(double?[] Values, long SampledAtTimestamp, double? MeasuredBaseMhz)`），`CpuFrequencySampler` 每次成功 `SampleLocked` 后原子发布新快照，包含 `Stopwatch.GetTimestamp()` 采样时刻。
   - 增加 `TryGetFresh(long nowTimestamp, int maxAgeMs, out CpuFrequencySample sample)` 或等价 API；`maxAgeMs` 建议取 `Math.Max(3 × 700 ms, 2.5 s)`（与现有源新鲜度参数风格一致，具体常量集中定义并写入规格）。
   - `SampleLocked` 失败（`PdhCollectQueryData != 0`、无有效值、异常）时不更新采样时刻；`ReadFrequency` 仅在快照未过期时使用 PDH 数组。
   - 过期/无 PDH 样本时，`ReadFrequency` 使用 `CallNtPowerInformation(ProcessorPowerInformation)` 的平均 `CurrentMhz` 回退，并设置 `CurrentFrequencyMhz` 的 `MetricSource.Win32`（可用时 `Estimated` 状态）；`coreFrequencies` 置空，每核频率对应显示 `—` 或明确缺失，不拿旧数组冒充新值。
   - 成功恢复 PDH 后下一次发布自动接续，不伪造中间点。
4. **状态与展示标注**
   - 在 `CpuSystemMetrics.CurrentFrequencyMhz` 上按来源设置 `MetricSource.Pdh` 或 `MetricSource.Win32`；`MetricValue` 支持 `Estimated` 时，回退值标记 `Estimated`，并在 UI tooltip 中体现“回退估算”。
   - “速度”与“当前频率”统一 tooltip/aria：`各逻辑处理器平均当前时钟（Processor Frequency × % Processor Performance / 100，约 700 ms 采样，估算值，并非有效时钟或硬件实际时钟）`；详情字段名建议改为“当前频率（平均）/ 基准频率”。
   - 规格 §1.3 补充采样窗口、回退规则、与任务管理器/PerfMon 对照方式，以及 KB5132057 已知缺陷说明。不要为了迎合任务管理器已知 bug 修改 WinTask 公式。
5. **不改采样架构**
   - 保持 `CpuFrequencySampler` 独立 700 ms 定时器、快照路径只读已发布数组的架构，不把 PDH 频率读取并入主采样线程，避免影响快照预算。

#### 验证

- **纯逻辑/单元测试**
  - 频率样本新鲜度：刚采样、等于阈值、超过阈值、PDH 失败不更新时间；过期为 false。
  - 基准频率优先级：注册表存在时不取 MaxMhz；注册表缺失时回退 PDH 平均/MaxMhz；全缺失时 `Unavailable` 且不伪造 0。
  - 平均值计算：跳过 null/0/负值、保留有效核数，全部无效返回 null。
- **Headless UI 测试**
  - 用故意设置不同值的 `HardwareOverview.Cpu.CurrentFrequencyMhz` 与 `Snapshot.System.Cpu.CurrentFrequencyMhz` 构造页面，断言详情页显示快照值而不是硬件概览值（回归本缺陷）。
  - 验证性能页“速度”、每核频率网格、详情页“当前/基准频率”在同快照下数值一致；tooltip/aria 文本包含“平均估算”与采样说明。
- **Windows 集成**
  - 在 Windows 测试中用 PerfMon/PDH 读取 `\Processor Information(_Total)\% Processor Performance` 与 `\Processor Information(_Total)\Processor Frequency`，按公式计算 `base × performance / 100`，与快照 `CurrentFrequencyMhz` 对照；考虑采样窗差异，容差建议相对 ≤5% 或绝对 ≤150 MHz（写进规格 §8 或 §1.3 说明）。注意采样时刻不同，需连续多次采样取中位或允许窗口偏移。
  - 模拟/故障注入或单元测试验证 `CpuFrequencySampler` 在 PDH 失败后样本过期并回退；Windows 集成至少覆盖正常路径与每核非空。
- **手动对照**
  - Win11 对比时先在 Perfmon 中添加 `% Processor Performance` 与 `Processor Frequency` 计算参考值；确认目标机器未受 KB5132057 影响，或用其他监控工具交叉验证。任务管理器“速度”停在基准频率时按微软已知显示缺陷处理，不视为 WinTask 偏差。

#### 影响与风险

- 正：消除同一程序内两个频率值；详情页不再显示陈旧的硬件缓存；PDH 异常时能显示回退值或 `—`，不再永久停留在旧值；基准频率首拍与后续一致。
- 风险：`CpuHardwareInfo.CurrentFrequencyMhz` 若被测试/外部 JSON 消费需同步更新（当前仅 `PerformancePage.cs:3290` 使用）；删除字段会影响编译期调用方，按引用清理即可。回退阈值需要验证不会在正常 1 s 采样下误判过期（700 ms 周期，2.5 s 阈值足够）。
- 性能：仅增加每 700 ms 一次时间戳和一次结构发布；快照读取路径仍是 `Volatile.Read`，无新增锁或阻塞。

---

### 2.3 M-03：资源百分比模式的磁盘列语义统一（P1）

#### 现象与证据

- 资源值百分比模式由设置/命令面板“资源值显示：百分比”开启（`AppModel.Management.cs`、`ProcessPage.cs:71`）。
- 内存百分比：`PrivateWorkingSet / TotalPhys × 100`（`ProcessCellFormatter.cs:31,97`，分母 `ProcessPage.cs:35`），与系统内存总量同分母，含义清晰。
- 网络百分比：`进程 Mbps / 有效链路容量 Mbps × 100`（`ProcessCellFormatter.cs:44-45`），与表头汇总共用容量分母。
- 磁盘百分比：`ProcessDiskBytesPerSec / Σ(各物理盘 ReadBytesPerSec + WriteBytesPerSec) × 100`（`ProcessPage.cs:40-45`，`ProcessCellFormatter.cs:38`）。表头“磁盘%”却是 `Summary.DiskPercent = max(ActivityPercent)`，即最忙物理盘的 `100 − % Idle Time` 活动时间（`TableSummary.cs:33-36`，`DiskMetricsSource.cs:201-210`）。
- 因此同一列中，表头显示“磁盘活动时间 4.7%”，某进程可能显示“占当前总吞吐 50%”，两者分母和含义完全不同；总吞吐接近 0 时单元格还会返回 `—` 或出现由其他进程微小 I/O 导致的 100%。

#### 根因

通用 `ProcessCellFormatter.Percent(value, total)` 假设每个资源都有一个容量/总量分母。CPU、内存、网络有稳定或系统级分母（逻辑处理器总时间、物理内存总量、链路容量），磁盘没有：Windows 标准快照只有每进程 I/O 字节速率和每物理盘活动时间，没有逐进程 I/O 服务时间归属；`% Disk Time` 本身在并发请求下还会漂移，项目已正确改用 `100 − % Idle Time`。用“当前全部物理盘读写吞吐合计”做分母只是瞬时占当前观测吞吐的份额，既不是磁盘容量，也不是设备活动时间。

#### 优化方案

推荐分两步，方案 B 作为默认实施：

**方案 B（推荐，语义最清楚）**
- 资源百分比模式下，磁盘列仍显示实际吞吐（`FormatBytesPerSecond(row.DiskBytesPerSecond)`，读+写），不再换算百分比；在列头 tooltip/aria 与规格中说明：“磁盘没有稳定的容量分母；百分比模式保留实际吞吐（读+写），表头百分比为最忙磁盘活动时间（100 − 空闲时间）”。
- 内存/网络/CPU/GPU 百分比模式保持不变；表头汇总保持不变。
- 理由：与任务管理器进程列“磁盘 MB/s”的行业惯例一致；不会在低吞吐时产生 100% 或随其他进程负载变化的百分比；避免把吞吐份额误读为设备活动时间。

**方案 A（仅当产品坚持磁盘列也显示百分比）**
- 保留现有计算公式，但界面与文案明确区分：单元格标注为“磁盘吞吐占比”，tooltip 给出公式“进程读+写速率 ÷ 所有物理盘读+写速率合计 × 100，非设备活动时间”；列头/无障碍/复制内容使用同一名称；规格 §0.3、§2.2、§3.1 写明表头 `ActivityPercent` 与单元格不同源。
- 不推荐把单元格改成设备活动时间份额：标准权限下没有逐进程 I/O 服务时间，乘以活动时间只是猜测，会伪造精确度。

**实现位置（方案 B）**
- `ProcessCellFormatter.Text` 的 `ProcessColumnKey.Disk` 分支在 `ResourceDisplayMode.Percent` 下返回 `FormatBytesPerSecond`；`ProcessTablePainter` 中磁盘单元格绘制与 tooltip（`ProcessTablePainter.cs:1354-1465` 附近）同步；删除 `ProcessCellFormatter.Percent(row.DiskBytesPerSecond, totalDiskBytesPerSecond)` 调用相关死代码或保留工具函数供其他列使用；`ProcessPage.cs` 可移除 `totalDisk` 计算（若无其他消费方）。
- 保留 `TableSummary.DiskPercent`（系统最忙磁盘活动时间），不改磁盘活动时间标准口径。

#### 验证

- Headless 测试：百分比模式下磁盘列文本为 `读+写` 实际吞吐（如 `1.5 MB/s`），不再出现“50%”；内存/网络仍显示百分比；tooltip/aria 包含“磁盘保留实际吞吐”说明。
- 复制/详情/列自动宽度使用同一文本（`ProcessTablePainter` 与 `ProcessCellFormatter` 共用 `Text` 路径），确保 `ProcessTable.cs:681`、`ProcessTablePainter` 与无障碍文本一致。
- 规格与 UI/UX 规格更新；不影响默认实际值模式与排序（磁盘排序仍按 `DiskBytesPerSecond`）。

#### 影响与风险

- 正：去掉一个没有行业标准的百分比，符合任务管理器进程磁盘列惯例；消除表头/单元格同符号不同义。
- 风险：习惯百分比模式的用户会看到磁盘列从百分比变为 MB/s；在设置/命令面板描述与 tooltip 中明确说明即可。若用户/产品选择方案 A，保留数值行为，只做文案与规格修正。

---

### 2.4 M-04：网络利用率语义说明与多适配器分母（P2）

#### 现象与证据

- 整机/表头网络利用率定义：选中适配器（优先在线非虚拟物理适配器，无物理适配器才回退虚拟）的 `发送 Mbps + 接收 Mbps` 合计 ÷ 链路容量合计 × 100，clamp 0–100（`src/WinTask.Engine/NetworkUsage.cs:27-66`）。
- 进程网络百分比复用同一容量分母（`ProcessCellFormatter.cs:44-45`，规格 §4.1）。
- 表头格式化对 `<0.05%` 显示 `<0.1%`、`<10%` 保留一位小数，避免小流量被四舍五入为 0（`Formatting.cs:34-50`），这一点无需改。

#### 根因与判断

- 网络利用率用“吞吐 ÷ 链路速度”是常见做法；发送和接收相加对应任务管理器式的“总吞吐/链路容量”直觉，但以太网/Wi-Fi 多为全双工，双向同时满载时两者相加会先达到 100% 并被截断，不代表链路故障或实际上限。
- 部分行业工具按方向分别显示（发送利用率、接收利用率）或取 `max(发送, 接收) / 容量`。这不是 WinTask 的计算错误，而是定义选择未在界面说明。
- 多物理适配器时容量分母是全部有效在线物理适配器容量之和，单进程网络即使只走一张网卡也按总容量计算，份额会偏低；规格已说明同一分母设计。

#### 优化方案

- **不改公式**：保持与规格 §4.1/§4.2、表头/进程列共用分母的一致性，避免为小众语义改动引入回归。
- **补充文案与规格**：
  - 网络表头百分比与进程网络百分比 tooltip/aria 增加说明：“发送 + 接收合计 ÷ 在线物理适配器链路容量合计；全双工双向满载可能提前达到 100% 截断；多适配器按容量合计。”
  - `docs/wintask-metrics-spec.md` §4.1/§4.2 补充全双工与多适配器说明。
- **可选后续（本次不做）**：若用户需要更精确的双向视图，可增加发送/接收分方向利用率或 `max(方向)/容量` 作为可选显示；需要新的数据/文案设计与测试，不在本缺陷批次范围。

#### 验证

- Headless：网络表头/进程 tooltip 与 aria 文案存在且本地化（`Localization/zh-CN`、`en.txt` 对应键值同步）；数值与排序不变。
- 规格同步。

---

### 2.5 M-05：NPU 引擎聚合验证与条件修复（P2，待硬件）

#### 现象与证据

- `PdhGpuSource.ReadNpu`（`PdhGpuSource.cs:404-449`）读取 `\NPU Engine(*)\Utilization Percentage`，对所有有效实例取最大值，并 clamp 0–100；`NpuMetrics.EngineName` 为最大值对应实例的 engtype。
- 当前主机为 Windows 10 19045 且无 NPU，无法确认 `NPU Engine` 实例名是否像 `GPU Engine` 一样包含 `pid_`、是否按进程拆分。

#### 计划

1. 在 Windows 11 2026+ 带 NPU 的实机（Copilot+ PC 等）用 `typeperf`/PerfMon/PowerShell 枚举 `NPU Engine` 实例名并保存只读样本。
2. **若实例为每进程/每引擎**（类似 `GPU Engine`）：复用 M-01 的聚合逻辑，先按 NPU 物理引擎汇总所有 PID，再取最忙引擎；`EngineName` 取对应引擎显示名；补充与 GPU 相同的求和/clamp/跨引擎不求和回归测试。
3. **若实例本身已是每引擎聚合值**：保留当前 max 语义，只补充规格说明与测试。
4. 规格 §5.2 更新 NPU 实例语义、聚合规则与验证记录；在支持设备上对比任务管理器 NPU 页/任务管理器 Processes 的 NPU 列。
5. 状态：**阻塞于硬件**；不凭推测修改代码。若后续实现，应保证总 CPU/GPU 热路径无额外分配或复用现有解析缓存。

---

### 2.6 M-06：规格与界面标注同步（P2）

为避免文档继续误导实现与验收，以下修订与 M-01～M-04 同批完成：

| 文档/位置 | 当前问题 | 修订内容 |
|---|---|---|
| `docs/wintask-metrics-spec.md` §1.1 | 写“主实现：优先用快照 `CycleTime` 差量…” | 实现 `ProcessMetricsTracker.cs:125-127` 使用 `RawProcessSample.CpuTime100ns = UserTime + KernelTime`（`NativeProcessSnapshotSource.cs:122`）。推荐把文档改为实际实现（标准 `% Processor Time` 口径）；`CycleTime` 仅保留在 §1.2 CPU Utility 近似列。若未来要改用 CycleTime 路径，需单独立项并给出校验/测试 |
| §1.2 | CPU Utility 为近似对照 | 保持，补充“不是微软官方每进程算法；旧任务管理器值随版本不同” |
| §1.3 | 未说明采样窗口/失效回退/来源/已知 Win11 缺陷 | 写明 PDH `Processor Frequency × % Processor Performance / 100`、约 700 ms 刷新、`PdhFrequencySnapshot` 新鲜度阈值与 `CallNtPowerInformation` 回退语义、`MetricSource` 标记；增加“平均当前时钟 ≠ 有效时钟”；注明 Win11 24H2+ 安装 KB5132057 后的任务管理器速度已知显示缺陷（附链接） |
| §0.3 / §2.2 / §3.1 | 资源百分比模式只描述内存/网络/磁盘公式，未区分磁盘语义 | 按 M-03 最终选择更新：方案 B 写明磁盘百分比模式保留实际吞吐；方案 A 写明“吞吐占比”公式及与表头活动时间的区别 |
| §3.2 | 健康状态写“NVMe 健康日志/ATA SMART，可得时” | 代码当前仅实现 NVMe Health Log/IOCTL（`DiskProbe.TryReadNvmeHealth`），无 ATA SMART 解析。改为“当前仅 NVMe；ATA SMART 未实现（设备不支持或需后续任务）”，不要宣称已有能力 |
| §4.1 / §4.2 | 网络百分比公式存在但未注明全双工/多适配器语义 | 补充“发送 + 接收合计 / 在线物理链路容量，全双工可能提前到 100% 截断；多适配器容量合计” |
| §5.1 | “整机利用率 = 各引擎最大值”“引擎分项”未说明跨进程求和 | 明确 `GPU Engine` 实例每进程；引擎分项 = 同物理引擎跨进程求和后 clamp；整卡 = 最忙引擎；每进程 = 跨 GPU 最忙引擎；给出 `(LUID, phys, eng 序号)` 身份分组说明 |
| §5.2 | NPU 只写“最忙引擎” | M-05 验证后补充实例格式与聚合；验证前标注“待实机确认” |
| §6.2 / §6.4 | 电池/蓝牙已标准；补充 NVMe 寿命说明即可 | 写明剩余寿命 = `100 − Percentage Used`，Percentage Used 是厂商估算且可超过 100；`Available Spare` 为原始 NVMe 字段 |
| §7 / §7.1 | 热图/电源估算/启动影响阈值 | 标注为 WinTask 自定义规则/估算，非行业标准；保留现有 `Estimated` 说明 |
| §9 变更记录 | 当前 v1.22 | 计划完成后按实际修订升版（v1.23 或后续），记录 M-01～M-06 对应变更 |
| `docs/wintask-ui-ux-spec.md` | 频率/网络/磁盘 tooltip 与详情字段名 | 同步“速度（平均估算）/ 当前频率（平均）/ 基准频率”和网络/磁盘说明文案 |
| `docs/wintask-0.4.0-verification.md` | 测试与 AOT 验证记录 | 实施后追加章节：测试数量、通过数、格式检查、AOT 体积、Win11 实机/任务管理器/PerfMon 对照结果与未验证项 |

无需新增 ADR：M-01～M-04 属于既有指标规格的实现修正与文案同步，不改变架构分层、依赖、安全边界或发布流程；若 M-05 引入新的 NPU 数据契约或改变平台能力探测，再评估是否补 ADR。

---

## 3. 全量百分比指标审计总表

说明：“结论”列中“标准”表示符合行业/Windows 标准定义，本次不修改；“修正/标注”对应上方任务编号。

### 3.1 CPU

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| 整机 CPU% | `(ΔKernel + ΔUser − ΔIdle)/(ΔKernel + ΔUser) × 100`，`NtQuerySystemInformation(SystemProcessorPerformanceInformation)`，回退 `GetSystemTimes`（`NativeProcessSnapshotSource.cs:340-368, 384-404`） | `% Processor Time` 时间占比；Linux `/proc/stat`；Win11 2025 后任务管理器统一时间算法 | 标准，无需修改 |
| 内核/用户 CPU% | 扣除空闲后的内核差量/总时间、用户差量/总时间（`NativeProcessSnapshotSource.cs:366-368`） | PerfMon `% Privileged Time`（去空闲）/`% User Time`，任务管理器内核/用户拆分 | 标准，无需修改 |
| 进程 CPU% | `Δ(User+Kernel)/(Δwall × 逻辑处理器数) × 100`，clamp 0–100（`Metrics.cs:21-41`、`ProcessMetricsTracker.cs:125-127`、`NativeProcessSnapshotSource.cs:122`） | `% Processor Time` 进程口径；Win11 2025+ Processes/Users 同公式；`ps/top` %CPU 概念 | 标准；仅修正规格 §1.1 的 CycleTime 文字（M-06） |
| 每逻辑处理器 CPU% | 每核忙时间/总时间 × 100（`NativeProcessSnapshotSource.cs:343-349`） | PerfMon 每核 `% Processor Time` | 标准，无需修改 |
| NUMA 节点利用率% | 节点内逻辑处理器 busy 百分比平均（`NativeProcessSnapshotSource.cs:406-432`） | 无统一标准；属节点计算平均占用 | 保留；建议 tooltip 标注“节点内逻辑处理器平均占用”（M-06） |
| CPU 当前速度/频率 | 每逻辑处理器 `Processor Frequency × % Processor Performance / 100`，约 700 ms PDH 采样，平均有效核（`CpuFrequencySampler.cs`、`NativeProcessSnapshotSource.cs:455-525`） | Windows 任务管理器速度/PerfMon 公式；硬件实际时钟需 MSR/特权工具 | 公式符合；统一数据源、新鲜度回退、基准解析（M-02） |
| CPU Utility 对照列 | `ΔCycleTime/(Δwall×N×baseHz)×100`，回退 `standard × current/base`（`Metrics.cs:48-81`） | 旧任务管理器进程级 Utility 未公开精确算法 | 近似估算；保留默认隐藏并标注（M-06 文档） |
| C1/C2/C3 空闲状态% | PDH `% C1 Time`/`% C2 Time`/`% C3 Time`，clamp 0–100（`HardwareInfoSource.cs:713-760`） | PerfMon 标准计数器 | 标准；tooltip 说明为 C-State 驻留占比（M-06） |
| 热图档位/诊断阈值 | `Metrics.cs:140-185`、`DiagnosisModels.cs:112-132` | 产品自定义 | 保留，无需改 |

### 3.2 内存

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| 系统内存使用率% | `(TotalPhys − AvailPhys)/TotalPhys × 100`（`SystemMetrics.cs:69-70`，`GlobalMemoryStatusEx`） | 与任务管理器“使用中 = 总量 − 可用”一致 | 标准，无需修改 |
| 进程内存%（资源百分比模式） | `PrivateWorkingSet / TotalPhys × 100`（`ProcessCellFormatter.cs:31,97`、`ProcessPage.cs:35`） | 类似 `ps/top` `%MEM`（但用 Private Working Set 而非 RSS） | 合理；建议 tooltip 注明（M-06） |
| 已提交/上限 | 仅字节显示（`PerformancePage.cs` 统计卡） | `CommitTotal/CommitLimit` 标准口径 | 无百分比，无需修改 |
| 内存热图 | Private WS / 物理总量四档（`Metrics.cs:168-180`） | 产品自定义 | 保留 |

### 3.3 磁盘

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| 设备活动时间% | `100 − % Idle Time`，clamp 0–100（`DiskMetricsSource.cs:201-210`） | 任务管理器“活动时间”、资源监视器同定义；正确避开 `% Disk Time` 并发漂移 | 标准，无需修改 |
| 进程磁盘%（资源百分比模式） | `进程读写速率 / Σ物理盘读写速率 × 100`（`ProcessPage.cs:40-45`、`ProcessCellFormatter.cs:38`）；表头为 `max(ActivityPercent)` | 无对应标准；与磁盘容量/活动时间不同义 | 修改：推荐百分比模式保留实际吞吐并标注（M-03 方案 B）；或明确改名“吞吐占比”（方案 A） |
| NVMe 剩余寿命% | `100 − PercentageUsed`，clamp 0–100（`DiskProbe.cs:258,271,277`） | NVMe Health Log 标准字段；Percentage Used 为厂商估算 | 保留；tooltip/规格标注估算（M-06）；ATA SMART 未实现仅 NVMe |
| NVMe 可用备用空间% | 原始 `Available Spare` 0–100（`DiskProbe.cs:279`） | NVMe 标准字段 | 标准，无需修改 |

### 3.4 网络

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| 适配器/整机网络利用率% | `(Σsend + Σrecv Mbps)/(Σ链路容量 Mbps) × 100`，clamp 0–100；优先物理适配器（`NetworkUsage.cs:27-66`） | 吞吐/链路容量常见；全双工常按方向或取最大方向 | 保留公式；补充全双工/多适配器 tooltip 与规格（M-04） |
| 进程网络%（资源百分比模式） | `进程 Mbps / 同一有效链路容量 × 100`（`ProcessCellFormatter.cs:44-45`） | 派生份额，非任务管理器标准列 | 保留；与表头共用分母，tooltip 说明（M-04/M-06） |
| Wi-Fi 信号强度% | WLAN API `wlanSignalQuality` 0–100（`WlanProbe.cs:126-127`） | Windows Native Wifi API 定义；非 RSSI dBm | 标准；tooltip 注明（M-06） |

### 3.5 GPU / NPU

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| GPU 适配器整卡% | 当前：各引擎实例取 max → 引擎间取 max（`PdhGpuSource.cs:166-208, 309-358`） | DirectX 官方：单引擎先汇总所有进程，再取最忙引擎 | **缺陷，M-01 修复** |
| GPU 引擎分项% | 当前：同 `(LUID, engtype)` 跨进程取 max（`PdhGpuSource.cs:341-348`） | 同上，应跨进程求和后 clamp | **缺陷，M-01 修复** |
| 进程 GPU% / GPU 引擎列 | 该进程所有 GPU/引擎实例取最大（`PdhGpuSource.cs:229-244, 350-354`） | DirectX 官方：进程最忙引擎 | 标准，无需修改 |
| 表头 GPU% / 性能页 / 历史 / 托盘 / 诊断 | 依赖适配器 `UtilizationPercent`（`TableSummary.cs:41-51`、`HistoryModels.cs:97-101` 等） | 随 M-01 自动修正 | 随 M-01 验证 |
| NPU% | `\NPU Engine(*)\Utilization Percentage` 各实例取 max（`PdhGpuSource.cs:404-449`） | Win11 2026 任务管理器 NPU 列；实例格式待确认 | 待硬件验证（M-05） |
| GPU 进程专用/共享显存 | PDH `GPU Process Memory` 字节数 | 微软说明共享显存可重复计入 | 非百分比，无需修改 |

### 3.6 电池 / 电源 / 蓝牙

| 指标 | 实现公式/来源 | 行业标准或 Windows 对照 | 结论 |
|---|---|---|---|
| 电池电量% | `GetSystemPowerStatus.BatteryLifePercent`，回退 `CurrentCapacity/FullChargeCapacity × 100`（`BatteryProbe.cs:44,72,113-119`） | Windows 电源 API/任务管理器同源 | 标准，无需修改 |
| 电池健康度% | `FullChargeCapacity/DesignCapacity × 100`，clamp 0–200（`BatteryProbe.cs:121`） | `powercfg /batteryreport` 常用定义；允许 >100% | 标准，无需修改 |
| 蓝牙设备电量% | PnP 电池属性原值 0–100（`WinRtBluetoothCollector.cs:201-222`） | Windows 标准设备属性 | 标准，无需修改 |
| 进程电源使用情况 | `0.50×CPU% + 0.35×GPU% + 0.15×磁盘分`，分项归一，5 档（`Metrics.cs:88-125`） | 无公开行业标准；任务管理器同类也是非公开估算 | 自定义估算，保留 `Estimated` 标注 |

### 3.7 其他

| 项目 | 性质 | 结论 |
|---|---|---|
| 启动影响等级、历史平均/峰值/趋势、诊断阈值、热图档位 | 项目自定义规则/聚合 | 已文档化，无需修改；文案说明阈值来源 |
| 更新下载进度%、文件占用进度% | 进度百分比 | 非性能指标，无需修改 |
| `docs/wintask-metrics-spec.md` §1.1 CycleTime、§3.2 ATA SMART 等 | 规格与实现漂移 | M-06 同步修订 |

---

## 4. 实施顺序、验收与回退

### 4.1 分阶段实施

| 阶段 | 任务 | 建议顺序与依赖 | 主要改动 | 验收 |
|---|---|---|---|---|
| 阶段 1 | M-01 GPU 聚合 | 独立，可立即实施 | `PdhGpuSource` 解析/聚合重构；解析与聚合测试；规格 §5.1 | 44+34+13=91 等单元用例；实机多进程 GPU 与任务管理器容差；现有 GPU 测试全过 |
| 阶段 2 | M-02 CPU 频率 | 独立于 M-01 | `CpuFrequencySampler` 快照时间戳/新鲜度；`NativeProcessSnapshotSource` 基准频率解析；`HardwareInfoSource`/Web UI 详情改读快照；测试 | 详情/概览同值；过期回退；PDH 对照；Headless 回归 |
| 阶段 3 | M-03 + M-04 + M-06 | 无代码冲突可与阶段 2 并行 | 资源百分比模式磁盘列（方案 B）；网络 tooltip；规格/UI 规格/本地化文案 | Headless/复制/无障碍文案；文档一致性检查 |
| 阶段 4 | M-05 NPU | 阻塞于 NPU 实机 | 仅验证后实施 | 实机实例采样记录、聚合测试（若需要） |
| 收尾 | 验证记录与收口 | 全部完成后 | `docs/wintask-0.4.0-verification.md` 追加章节、测试与 AOT 结果 | 全量构建/测试/格式检查 |

每个阶段可独立提交，建议按 M-01、M-02、M-03/M-04/M-06 分开，避免把行为修正与文案混合成难以回滚的大提交；实施时只请求本任务文件，不夹带用户其它改动。

### 4.2 统一质量门禁

实施完成后运行：

```powershell
dotnet build WinTask.slnx -c Release
dotnet test --solution WinTask.slnx -c Release
dotnet format WinTask.slnx --verify-no-changes
```

- 架构测试与 Headless/GoldenShots 按仓库现有门禁执行；若 Headless 文案变化涉及 GoldenShots 英文扫描夹具，只更新受影响的合法基线，不删除或弱化断言。
- 发布产物按仓库流程验证 AOT/裁剪无新警告，记录 AOT 体积与测试计数；不得用压制警告或跳过测试取得通过。
- 性能：本次改动不新增运行时依赖、不改变采样线程模型；M-01/M-02 改动后确认采样源预算/发布截止未回归，UI tick/排序/滚动不受影响。

### 4.3 回归与验收清单

- [ ] M-01：同引擎跨进程求和单元测试全部通过；不同引擎不求和；clamp 100；每进程 GPU% 不回退；实机多进程 GPU 与任务管理器对照在容差内。
- [ ] M-02：详情页与侧栏/统计卡/每核网格频率来自同一快照；PDH 失败超阈值回退 `CallNtPowerInformation` 且过期旧值不覆盖；基准频率首次与后续一致；PDH 对照公式验证通过；Win11 KB5132057 说明写入规格。
- [ ] M-03：百分比模式磁盘列按方案 B 显示实际吞吐并带 tooltip/aria；内存/网络百分比保持；规格 §0.3/§2.2/§3.1 更新。
- [ ] M-04：网络利用率 tooltip/aria 说明全双工与多适配器；公式与数值不变。
- [ ] M-05：有 NPU 实机的实例名与聚合结论记录在案；未验证前不做推测性修改。
- [ ] M-06：指标规格版本号与变更记录更新；ATA SMART 限制、NVMe 寿命、Wi-Fi 信号、资源百分比、CPU CycleTime 文字与实现一致。
- [ ] 全量测试、格式检查、AOT 构建与验证记录更新完成。

### 4.4 回退策略

- 所有任务均为只读计算/展示层改动，无数据库 schema、无外部协议、无权限边界变化；单任务失败可直接还原对应提交。
- M-01 若在特定驱动上出现求和轻微超 100%，clamp 已限制显示；若发现驱动实例名格式与现有解析冲突，保留原有解析回退路径并补 fixture 后再调整。
- M-02 保留原 `CallNtPowerInformation` 读取逻辑作为回退；若 PDH 新鲜度阈值在测试环境误判，可调整常量但不取消过期检查。
- M-03 若产品最终选择方案 A，公式保留原样，仅调整标签/规格；无需数据迁移。

---

## 5. 非目标与保持现状

- 不改变整机/进程 CPU% 的标准时间占比定义，不改用 `% Processor Utility` 作为默认；与 Windows 10/旧版任务管理器数值不同属于已知口径差异，规格已有解释。
- 不新增 CPU 整机 `% Processor Utility` 对照显示（如后续需要，另立需求，读取 PDH `Processor Information(_Total)\% Processor Utility` 并标注对照）。
- 不尝试用 MSR/内核驱动获取硬件实际频率或“有效时钟”；维持标准权限、无驱动/服务约束；只用 PDH 平均当前时钟并如实标注。
- 不实现 ATA SMART 解析；只在文档中如实写明当前仅 NVMe（若需要 ATA SMART，另立任务并评估权限/设备兼容）。
- 不修改网络容量分母选择（在线物理适配器优先、无物理时回退虚拟）、不改变采样间隔、不改变 CPU 电源估算/热图/诊断/启动影响等自定义规则。
- 不改变公开 JSON/CLI/MCP/历史格式中的字段集合；M-02 如需移除 `CpuHardwareInfo.CurrentFrequencyMhz`，同步检查所有序列化/测试引用。

---

## 6. 参考依据

1. Microsoft Learn：CPU usage exceeds 100% in Task Manager and Performance Monitor if Intel Turbo Boost is active（`% Processor Time` 与 `% Processor Utility` 区别）：https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/cpu-usage-exceeds-100
2. Windows Insider Blog：Announcing Windows 11 Insider Preview Build 26120.3360（任务管理器统一标准 CPU 指标、Details 保留 CPU Utility 列）：https://blogs.windows.com/windows-insider/2025/02/28/announcing-windows-11-insider-preview-build-26120-3360-dev-and-beta-channels/
3. Windows 11 25H2 Release Health：Task Manager might display incorrect CPU speed after Windows updates（KB5132057，Confirmed）：https://learn.microsoft.com/en-us/windows/release-health/status-windows-11-25h2#task-manager-might-display-incorrect-cpu-speed-after-windows-updates
4. DirectX Developer Blog：GPUs in the task manager（整卡取最忙引擎、每进程取最忙引擎、GPU Engine 计数语义）：https://devblogs.microsoft.com/directx/gpus-in-the-task-manager/
5. NetSpeedTray Issue #328：同引擎多进程 GPU 利用率低报与修复验证（社区复现，作为聚合语义旁证）：https://github.com/erez-c137/NetSpeedTray/issues/328
6. Windows Latest：Windows 11 24H2 任务管理器 CPU 公式统一报道（2025-05，含 KB5058411 及 Processes 公式）：https://www.windowslatest.com/2025/05/26/windows-11-24h2s-task-manager-new-cpu-usage-formula-rolls-out-to-everyone/
7. Microsoft Learn：`PhysicalDisk`、`Processor Information`、`GPU Engine`、`GetSystemPowerStatus` 等 Windows 性能计数器/API 文档（实现依据，具体字段见各节）。

---

## 7. 修订记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v1.0 | 2026-12-27 | 首版：基于只读审计列出 M-01～M-06、全量百分比审计总表、实施顺序、验收与回退策略 |
