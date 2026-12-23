# ADR-0033：数据可靠性加固（PDH 就绪、真实进程标志、元数据预取、过期标记与 I/O 口径）

- 状态：已接受
- 日期：2026-12-23
- 关联：`src/WinTask.Windows/PdhGpuSource.cs`、`src/WinTask.Windows/ProcessFlagProbe.cs`、`src/WinTask.Windows/NativeProcessSnapshotSource.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.Windows/WindowsProcessActionService.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessMetadataService.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.Desktop/CliRunner.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/ProcessTablePainter.cs`

## 背景

对显示数据与真实 Windows 行为做审计后确认以下缺陷：

- **P0 GPU 预热伪 0%**：`PdhGpuSource` 在 PDH 会话初始化后第一次 `PdhCollectQueryData` 尚未产生有效 Engine 样本时仍返回 `IsReady=true` 与空进程映射，`ProcessMetricsTracker` 因此把所有进程写为 `gpuPercent=0`；CLI 单次 `--cli performance` 还因 PDH 两拍未完成而输出 GPU 利用率/磁盘活动率为 null。
- **P1 进程状态标志缺失**：`NativeProcessSnapshotSource` 固定 `IsProtected=false`、`IsEfficiencyMode=false`，没有无响应检测；效率模式命令成功后状态列与右键菜单勾选不回读真实状态，PPL 保护进程只依赖名称/PID 启发式。
- **P1 元数据盲区**：`ProcessMetadataService` 仅在打开详情时解析路径/命令行/用户/发布者/签名；实时快照的 `Path` 为 null，可选表列长期 `—`，`ProcessViewLogic.IsWindowsProcess` 的 System32 路径判断也无法生效，导致部分 Windows 进程被归入后台分区。
- **P2 过期标记未接入**：`MetricFormulas.IsStale` 已实现但 UI 未使用；采样失败时旧快照没有逐页/状态栏过期提示。
- **P2 每进程磁盘口径**：快照已读入 `OtherTransferCount` 与读写操作计数，但只计算读写字节速率；没有其他 I/O、总 I/O 与 IOPS 展示，与 `docs/wintask-metrics-spec.md` §3.1 不一致。

## 决策

1. **PDH 就绪语义与 CLI 等待**
   - `PdhGpuSource` 记录成功收集次数 `_collectCount`；仅当 `_collectCount >= 2` 且 `ReadEngineCounter` 实际读到至少一个 `CStatus == 0` 的有限样本时，`GpuBatch.IsReady` 才为 true。预热期/Engine 计数器缺失返回 `IsReady=false`、空进程样本，adapter 存量的有效显存值仍可展示；`ProcessMetricsTracker` 在 `!IsReady` 时保持进程 GPU 利用率/引擎/显存为 N/A（不写 0），仅在就绪后对映射中缺失的进程报告合法 0。
   - `CliRunner.TakeSampleAsync` 先做两拍采样，再最多 3 秒按 200 ms 间隔重试，直到至少一个磁盘有活动率且至少一个 GPU 有利用率（或无对应设备）后返回；超时仍返回最新快照并保留 null（不伪造 0）。
2. **真实进程标志（效率模式/受保护/无响应）**
   - 新增 `ProcessFlagCache` + `ProcessFlagProbe`：NT 快照热路径只读取缓存，不执行 `OpenProcess`；缓存以 `ProcessKey` 为键，有界队列（1024，去重）由单个后台任务排空，可见窗口进程 TTL 2.5 s 优先刷新、其余 8 s，失败 15 s 退避，缓存上限 2048。
   - 查询流程校验创建时间防 PID 复用；受保护标志经 `WindowsNative.IsHandleProtected`（`GetProcessInformation(ProcessProtectionLevelClass=7)`）；效率模式优先 `GetProcessInformation(ProcessPowerThrottlingClass=4)`，在 Windows 10 上该查询返回 `ERROR_INVALID_PARAMETER` 时回退 `NtQueryInformationProcess(ProcessPowerThrottlingState=77)`（同一 `PROCESS_POWER_THROTTLING_STATE` 结构，`StateMask & 1` 判定）。
   - `WindowsProcessActionService.SetEfficiencyMode` 成功后把确认结果乐观写入缓存（内核状态异步生效，立即回查可能仍是旧值），TTL 到期后再由后台查询校正。
   - 无响应在既有 `EnumWindows` 遍历中同步调用 `IsHungAppWindow` 记录 hung PID；`RawProcessSample.IsHung`、`ProcessFlags.Hung` 与状态优先级 `已挂起 > 无响应 > 效率模式 > 正在运行` 接入 `ProcessMetricsTracker`，状态列/详情/右键效率模式勾选读取真实标志。
3. **元数据有界后台预取**
   - `ProcessMetadataService.RequestPrefetch(ProcessColumns, count)` 在 `SamplingCoordinator` 成功构建列后调用：只入队（上限 512，去重，失败 30 s 退避），后台单任务排空；优先“拥有可见窗口”或 CPU ≥ 1% 的热行，其余按顺序；缓存命中直接跳过。
   - `WindowsProcessMetadataResolver` 增加按路径缓存发布者/签名（上限 256，重复 exe 共享一次 `WinVerifyTrust`/版本查询），并不再为每个进程执行 `EnumWindows`（`HasVisibleWindow` 由 NT 快照提供，元数据字段保留 null 让快照值生效）。解析结果进入缓存后下一拍快照填充 Path/CommandLine/UserName/UserSid/Publisher/Signature，并让 `Grouping.NameFor`/`IsWindowsProcess` 使用真实路径。
4. **过期（Stale）状态接入**
   - `UiState.DataStale` 由 `AppModel` 用 `MetricFormulas.IsStale(now, snapshot.TimestampUnixMs, sampler.IntervalMilliseconds)` 计算；`ShellPage` 200 ms 定时器调用 `TickFreshness`（采样停止发布时也能标记），暂停状态不显示过期；新快照到达后自动清除。
   - 状态栏显示 `数据过期`（警示色）+ 保留 `最后更新`；进程页显示 `数据已过期 · 显示上次成功采样，等待采样恢复` 横幅；`ProcessTable.DataStale` 使文本切换为 muted 调色板（行置灰），仍可查看旧值；快照值不被修改。
5. **每进程磁盘口径统一**
   - `ProcessMetricsTracker` 用 `OtherTransferCount` 与读/写/其他操作计数差值计算 `OtherBytesPerSecond`、`ReadOperationsPerSecond`、`WriteOperationsPerSecond`、`OtherOperationsPerSecond`；新增 `ProcessRow`/`ProcessColumns` 数组字段（可选尾部参数，历史/CLI/存储兼容）。
   - 默认“磁盘”列与热图/Power 估算保持 `读 + 写` 吞吐（Windows 任务管理器未公开该列精确公式，不宣称逐字节一致；与任务管理器常见读写吞吐对照口径一致）；详情 Sheet 与复制详情显示读/写/其他、总 I/O（读 + 写 + 其他）与三项 IOPS，`docs/wintask-metrics-spec.md` §3.1 同步更新。

## 影响

- 默认应用视图分组与可选列在后台预取完成后自动填充真实路径/用户/命令行/发布者/签名，无需打开详情；预热前短时间仍显示 `—`（无数据不伪造）。
- 采样线程不新增慢 I/O；额外后台负载仅来自有界 `OpenProcess` 标志查询与元数据预取，队列/缓存均有上限，失败退避。
- Windows 10 效率模式回读依赖原生查询 class 77 回退；Windows 11 使用公开 `GetProcessInformation`。受保护 PPL 进程若无法以 `PROCESS_QUERY_LIMITED_INFORMATION` 打开则保留未知（false）并依赖硬保护名单/动作前实时校验。
- 无响应检测仅覆盖拥有可见顶层窗口且被 `IsHungAppWindow` 标记的进程；非窗口后台阻塞不标“无响应”（与任务管理器语义一致）。
- 新增字段与 UI 文案已补英文翻译；公共 API 仅追加可选尾部参数/列，兼容既有调用与设置。
- 真实验证见 `docs/wintask-0.3.0-verification.md` §3.19。

## 备选与取舍

- **GPU 空映射直接返回 null 而非依赖 IsReady**：保留 `IsReady` 作为源级就绪语义更符合既有 `ProcessMetricsTracker` 契约与测试；空映射但就绪时缺进程即为合法 0。
- **采样线程同步查询全部进程标志**：300+ 次 `OpenProcess` 可能拖慢每拍 1 s 采样，且保护进程/权限路径更慢；采用缓存+后台队列。
- **每拍全量元数据解析**：`WinVerifyTrust`/版本查询/命令行解析会长期占用采样预算；采用一次性有界预取 + 缓存。
- **先不做元数据提取只修 Path**：用户明确要求可选表列也不再长期 `—`，因此完整元数据预取 + 路径缓存，Path 随下一拍自然修正分组。
- **过期只改状态栏**：用户要求页面级/行级可见性；同时提供状态栏、页头横幅与行文本置灰，且不改变旧数据值。
