# WinTask 全量重审与极致性能优化方案（v1.1）

> 本文档记录 2026-12-27 对当前工作树 `db3c346` 的一次独立全量重审结论与优化路线。重审从源码重新取证，不复用历史优化结论或既有缓存结果。方案尚未实施，不代表其中任一项已经完成或达到目标；证据不足的分区发现已标注来源和待复验状态。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.1（2026-12-27，补充分区审查发现与实施约束） |
| 审计基线 | `db3c346cfcec7c3fe25baea454f6856492240f95`（工作区干净） |
| 工具链 | .NET SDK 11.0.101；Windows SDK 10.0.26100.0 |
| 执行方式 | 17 个独立分区审查会话（指定模型 `deepseek-v4.1-flash`）与主代理复核、实验及裁决（`gpt-6.3-astra`） |
| 审计范围 | 250 个 C# 文件、114,130 行；另覆盖脚本、工作流、AwAUI 标记、CSS、原型与图标工具 |
| 验证范围 | 静态源码复核、本机数据采样、Windows SDK 头文件核对、内存 SQLite 合成实验 |
| 未执行 | 全量 Release 构建/测试、性能门禁、NativeAOT 发布、真实 D3D11/DPI 与长期 soak |
| 证据标注 | 主代理复核与实验条目见正文对应段落；全文带“分区审查待复验”的条目来自子代理源码审查，尚未全部由主代理独立复现或实机验证 |
| 状态 | 方案已完善，未实施 |
| 任务清单 | [wintask-full-reaudit-task-list.md](wintask-full-reaudit-task-list.md)（A01–G12，共 93 项可执行清单） |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[指标规格](wintask-metrics-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[历史深审计方案](wintask-deep-audit-optimization-plan.md)、[DrawingSurface 性能方案](wintask-drawing-surface-performance-plan.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md) |

## 0. 执行约定与证据等级

下文统一使用四类证据等级，避免把推断当作已证缺陷。

| 等级 | 含义 |
|---|---|
| **实验确认** | 已通过独立合成数据、本机只读采样或 SDK 核对复现 |
| **源码确认** | 已核实实现、调用路径和触发条件 |
| **竞态风险** | 源码允许该执行顺序，尚未动态复现 |
| **优化候选** | 存在可解释成本，需要同条件基准决定是否采用 |

约束：

- 不修改 AwAUI 源码，不新增运行时依赖；保持 NativeAOT、单文件、标准权限与零遥测。
- 不以隐藏数据、改成 0、降低刷新频率或弱化测试取得性能收益。
- 涉及数据语义、快照所有权、历史格式或操作权限的变更，实施前按现有 ADR 流程记录决策。
- 本轮未运行的构建、测试、AOT 与实机验证，不作为任何结论已达到的证明。

## 1. 总体结论与优先顺序

当前 C#/.NET 11 + NativeAOT + AwAUI + DrawingSurface + SoA 列式快照 + SQLite 的技术方向成立，不推荐更换语言、UI 框架或数据库作为首轮行动。下一阶段的主要收益集中在以下六项。

1. **修复 Windows 原生数据读取和进程身份识别**：核实不佳的结构体布局、优先级映射、进程组选择与 PID 复用风险。
2. **减少 UI 线程阻塞**：前台主动完整 GC、同步文件系统访问、诊断准备与部分规则执行。
3. **减少数据搬运和快照滞留**：整表列复制、重复投影、辅助源补发与通知积压。
4. **修正采样截止时间与迟到结果**：同步阶段预算漏计、卡住来源的长期影响、补发窗口。
5. **重构历史统计与 SQLite 查询**：聚合覆盖、累计流量失真、删除顺序及查询开销。
6. **重建有效性能门禁**：真实帧间隔、输入延迟、完整分配、数据年龄与负对照测试。

目标架构可概括为：

> **单次采集、按源更新、不可变共享、按需投影、增量绘制、有界后台处理。**

## 2. 审计范围、方法与统计

### 2.1 模型分工

| 角色 | 实际模型 | 执行情况 |
|---|---|---|
| 主代理 | `gpt-6.3-astra` | 统一调度、跨模块复核、独立实验与最终裁决 |
| 子代理 | `deepseek-v4.1-flash` | 17 个分区会话，全部返回 |
| 主代理补读 | 分区边界遗漏文件、项目配置、关键调用方及实验对照 | 已完成 |

分区清单与读取边界：

| 分区 | 范围 |
|---|---|
| A | `src/WinTask.Domain` 与领域测试：租约、缓冲复用、指标、设置、格式化、脱敏 |
| B | 采样引擎：`SamplingCoordinator`、`SourceWorker`、`SourceHealthTracker`、`SnapshotStore`、`ProcessMetricsTracker`、`ProcessMetadataService`、`PerformanceMeters` 与采样测试 |
| C | 视图逻辑：`ProcessGrouping`、`ProcessViewLogic`、`SelectionLogic`、`ManagementViewLogic`、表列布局与测试 |
| D | 历史存储：整个 `WinTask.Storage`、`HistoryService/Recorder/Ring` 及历史测试 |
| E | 桌面入口与诊断：`Desktop/*`、`CliParser/CliRunner`、`CommandDispatcher/Policy`、`Diagnosis*`、`LeakDetector`、`McpServer`、`RuleService`、`StartupImpactService` 与相关测试 |
| F | Windows 根目录 A–N 源与 `Bluetooth/*`（27 个源文件） |
| G | Windows 根目录 O–V 源、`Interop/*`、连接/文件占用/信任/浮层/包身份等（27 个源文件） |
| H | Windows 系统管理：平台服务组合、进程操作、诊断、服务、启动项、托盘、等待链、窗口、无线探测（16 个源文件） |
| I | 应用状态：`AppModel*.cs`、`ShellPage`、状态栏 |
| J | 性能页：`Chart*`、`Performance*` 与图表测试 |
| K | 进程表：`Process*`、`Detail*`、悬停、尺寸调整、敏感显示、分隔条 |
| L | 管理与历史界面：服务、启动、连接页、管理虚拟化、诊断 UI、设置、样式、托盘、图标 |
| M | 弹层与本地化：弹层、命令面板、调色板、本地化表与 GoldenShots |
| N | `ProcessTableHeadlessTests.cs` 第 1–6000 行 |
| O | `ProcessTableHeadlessTests.cs` 第 6001–11981 行 |
| P | Windows 集成测试、AotSmoke、ElevationProbe、ArchitectureTests |
| Q | 独立 `prototype/` 与 `assets/branding/generate_icons.py` 工具（不推断正式运行时） |

复核边界：

- 主代理直接复读并核验的核心项包括：进程优先级映射、历史分钟聚合、历史导出范围、IPv6 TCP/Restart Manager/WinTrust SDK 布局、多选菜单生命周期、历史删除顺序、UI 主线程 GC、采样调度与测试探针缺陷。
- §3.5、§4.5–4.8、§5.5、§8.4、§10.6–10.8、§11.5–11.7、§13.3 中标注“分区审查待复验”的条目已由其对应分区从当前工作树源码读取，但未全部由主代理逐条动态复现或以真实 Windows 设备验证；实施时先补对应失败测试。
- 已排除一次误报：提权路径下 IFEO 启用仍会在 `TaskManagerReplacement.Enable` 内部调用 `EvaluateEnable` 执行目录、签名与冲突自检，因此不作为缺失保护项列入方案。

### 2.2 源码统计

审计快照（`db3c346`）C# 统计：

| 模块 | 文件数 | 行数 |
|---|---:|---:|
| WinTask.Domain | 32 | 6,033 |
| WinTask.Engine | 35 | 13,357 |
| WinTask.Windows | 70 | 23,566 |
| WinTask.Storage | 8 | 3,222 |
| WinTask.UI | 47 | 36,456 |
| WinTask.Desktop | 4 | 3,149 |
| 测试项目 | 53 | 28,169 |
| 独立 C# 脚本 | 1 | 178 |
| **合计** | **250** | **114,130** |

另读取受 Git 跟踪的 308 个源码、项目配置及相关文本资源，共 5,642,420 字节。

### 2.3 未验证范围

本轮没有修改源码，没有执行全量 Release 构建、测试、格式检查、漏洞审计或 NativeAOT 发布；没有进行完整 GUI、真实 D3D11、200% DPI、真实硬件或长时间 soak 验证。文中的实验数据均注明实验条件，不能替代正式产品门禁。

## 3. 实验确认的关键缺陷

### 3.1 进程优先级映射错误（P0，实验确认）

当前链路：

```text
SystemProcessInformation.BasePriority
                ↓
RawProcessSample.BasePriority
                ↓
ProcessColumns.PriorityClasses
                ↓
ProcessRowView.Priority
                ↓
界面显示、排序、规则回滚
```

相关代码：`src/WinTask.Windows/NativeProcessSnapshotSource.cs:162`、`src/WinTask.Engine/ProcessMetricsTracker.cs:323`、`src/WinTask.Domain/ProcessColumns.cs:457`、`src/WinTask.Domain/ProcessModels.cs:244-253`。

Windows 的基础调度优先级与进程优先级类别使用不同数值。当前实现将 `BasePriority` 直接解释为 0–5 的业务枚举。

本机只读汇总 211 个可读取优先级的进程：

| 基础优先级 | 实际类别 | 当前推导类别 | 进程数 |
|---:|---|---|---:|
| 4 | Idle | High | 10 |
| 8 | Normal | Normal | 198 |
| 10 | AboveNormal | Normal | 3 |

**13 个映射错误（约 6.16%）**。该错误还会进入 `RuleService`：原本为 Idle 的进程可能被记录为 High，规则回滚恢复到错误优先级。

修复方向：分离 `BasePriority` 与 `PriorityClass`；保留原始调度值；通过系统优先级类别接口按需查询；读取失败返回未知；修改前读取真实状态，回滚只恢复本次实际修改且原始值可靠的属性。

### 3.2 历史网络累计流量被放大（P0，实验确认）

位置：`src/WinTask.Engine/HistoryRecorder.cs:249-266`、`src/WinTask.Storage/SqliteHistoryStore.cs:550,906-921`。

当前分钟聚合使用平均网络速率并固定把间隔写成 60 秒；进程只存在 5 秒也会被按 60 秒计算。

按当前源码 SQL 在内存 SQLite 中执行：

| 指标 | 聚合前 | 聚合后 |
|---|---:|---:|
| 网络速率 | 1 Mbps | 1 Mbps |
| 覆盖时间 | 5 秒 | 60 秒 |
| 网络累计字节 | 625,000 | 7,500,000 |
| 放大倍数 | 1 | **12** |

修复方向：在原始采样区间累计 `NetworkBytes = Σ(NetworkMbps × 125000 × ActualIntervalSeconds)`；能取得原生字节计数时直接保存字节增量；分钟汇总保存累计量、有效时间与缺失区间。

### 3.3 分次执行分钟聚合覆盖已有数据（P0，实验确认）

位置：`src/WinTask.Storage/SqliteHistoryStore.cs:886-923`。

当前按截止时间汇总原始数据并使用 `INSERT OR REPLACE`；截止点落在分钟中间时，后一次汇总覆盖已有的同分钟统计。

相同数据对照：

| 指标 | 原始样本 | 一次聚合 | 两次聚合 |
|---|---:|---:|---:|
| CPU 平均值 | 50% | 50% | **90%** |
| CPU 峰值 | 90% | **50%** | 90% |
| 平均内存 | 500 | **900** | **900** |
| 网络累计字节 | 15,000,000 | 15,000,000 | **22,500,000** |

确认问题：分次聚合覆盖结果、CPU 峰值丢失、平均内存被峰值取代、网络累计时间失真、样本数量语义混淆。

修复方向：只聚合已封闭的完整时间桶；各指标以可再合并统计量保存（CPU/内存/GPU 加权和与有效时长、峰值、磁盘和网络累计字节、发送/接收分开、有效/缺失样本数、首末时间、完整 `ProcessKey`）；旧数据中已经丢失的峰值不得伪造。

### 3.4 指定时间范围导出仍包含范围外数据（P0，实验确认）

位置：`src/WinTask.Storage/SqliteHistoryStore.cs:1013-1051`。

导出先复制完整数据库，再按范围删除部分数据；`process_lifecycle` 未被删除。

| 表 | 是否过滤范围 |
|---|---|
| `frames` / `process_samples` / `process_samples_minute` / `events` | 是 |
| `process_lifecycle` | **否** |

实验中插入 3 条生命周期记录，其中 2 条完全处于导出范围之外，但执行当前导出过滤后 3 条全部保留。即使默认脱敏，范围之外进程的名称和时间仍会进入导出包。

修复方向：按范围生成目标数据库，生命周期仅保留与范围相交的记录，脱敏在写入目标库前完成；导出后独立检查表记录、时间边界和敏感字段；导入时限制解压大小、磁盘占用并检查完整性。

### 3.5 数据模型、指标与设置的其他缺陷（分区审查待复验）

以下条目来自领域与采样分区源码审查，主代理未逐一动态复现，实施前应补最小失败用例。

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P0 | `CpuUtilityApprox` 在 `currentCpuTime=null` 时使用 `current ?? 0`，可生成 `Estimated 0%` | 缺失值伪装成真实/估算 0% | `src/WinTask.Domain/Metrics.cs:48-74` |
| P1 | `NetworkUtilization` 只要发送或接收任一侧有值就计入 measured，缺失侧按 0 相加 | 单侧缺测时总量与利用率被低估且不再为空 | `src/WinTask.Engine/NetworkUsage.cs:48-64` |
| P1 | 优先级类别为 null 或越界值统一映射为 Normal | 未知与真实 Normal 无法区分 | `ProcessModels.cs:244-253,457-466`（见 §3.1） |
| P1 | `Settings.Normalize` 未完整校验列宽有限性/范围、列元素为 null/重复键、窗口 Left/Top 有限性、枚举合法性、Watch/Ignore 集合 null 元素 | 损坏配置可导致布局异常、异常或启动失败 | `src/WinTask.Domain/Settings.cs:206-214,463,498-508,540` |
| P2 | 格式化先按未舍入值选单位再舍入，存在 `1048575 B → 1024.0 KB`、`999.95 B/s → 1000 B/s`；网络速率负值策略与字节速率不一致 | 边界显示不一致，难以解释 | `src/WinTask.Domain/Formatting.cs:72-82,169-179,221-231,252-254` |
| P2 | 独立 bool 与 `Flags` 双份表示依赖生产者同时填写 | 外部/测试数据可能行视图与列视图结果不同 | `ProcessModels.cs:171-176,240-242`、`ProcessColumns.cs:423-433`、`Protection.cs:47` |
| P2 | 内存 `Available > Total` 时 `UsedPercent` 未钳制；NaN 比较可能落入高严重度分类 | 异常输入显示负百分比或错误等级 | `Metrics.cs:120-128`、`SystemMetrics.cs:78-80` |

验收补测：上述每项至少覆盖缺失值、越界值、损坏配置、单位边界与序列化往返；不得把未知或不可读状态转换为 0/Normal。

## 4. Windows 原生互操作缺陷

### 4.1 IPv6 TCP 结构体字段顺序错误（P0，源码与 SDK 确认）

`src/WinTask.Windows/Interop/NativeMethods.Management.cs:192-202` 当前将 `State` 作为首字段；Windows SDK 定义的实际 x64 布局：

| 字段 | 偏移 |
|---|---:|
| LocalAddr[16] | 0 |
| LocalScopeId | 16 |
| LocalPort | 20 |
| RemoteAddr[16] | 24 |
| RemoteScopeId | 40 |
| RemotePort | 44 |
| State | 48 |
| OwningPid | 52 |

消费端 `src/WinTask.Windows/WindowsConnectionStore.cs:156-186` 直接读取结构。结构总长仍可能为 56 字节，仅检查 `sizeof` 无法发现。修复：按 SDK 布局重排，处理 Scope ID，增加原生字节样本和系统实表测试，减少每条记录两个 `byte[16]` 临时数组。

### 4.2 Restart Manager 结构体布局错误（P0，源码与 SDK 确认）

`src/WinTask.Windows/Interop/NativeMethods.Management.cs:262-279`：

| 项 | Windows SDK | 当前声明推导 |
|---|---:|---:|
| `RM_UNIQUE_PROCESS` | 12 B | 16 B |
| `ApplicationName` | 256 字符 | 260 字符 |
| `RM_PROCESS_INFO` | 668 B | 680 B |

`FILETIME` 的布局与直接用 `long` 的对齐不同。文件占用查询 `src/WinTask.Windows/WindowsFileOccupancyProbe.cs:322-344` 批量读取时，从第二条记录起可能整体错位。

### 4.3 Authenticode 签名者信息读取错误（P0，源码与 SDK 确认）

`src/WinTask.Windows/WindowsFileTrust.cs:401-435` 硬编码结构偏移并存在多余间接访问；本机 SDK x64 的 `CRYPT_PROVIDER_SGNR.pasCertChain` 位于偏移 16，当前使用偏移 24。影响签名者名称、文件签名查询与 Catalog 信息，存在非托管访问稳定性风险。修复：使用正式证书链访问接口，确保原生状态句柄在 `finally` 中释放。确认的是签名者解析问题，尚无证据表明 `WinVerifyTrust` 验证结果可被绕过。

### 4.4 其他 Windows 数据源问题

| 优先级 | 问题 | 影响 | 位置 |
|---|---|---|---|
| P1 | ETW 版本按 `ushort` 读取 | Channel 混入版本号 | `EtwProcessLifecycleSource.cs:201` |
| P1 | 部分事件版本长度检查不足 | 事件解析不可靠 | `EtwProcessLifecycleSource.cs:204-242` |
| P1 | Stop 事件各版本创建时间位置相同 | 短生命周期进程身份异常 | `EtwProcessLifecycleSource.cs:274-293` |
| P1 | ETW 时间取回调到达时间 | 事件时间线偏移 | `EtwProcessLifecycleSource.cs:296` |
| P1 | ETW 消费线程退出后状态未同步 | 采集停止仍报告正常 | `EtwNetworkSource.cs:221-225` |
| P1 | GPU 就绪标记早于活动 LUID 过滤 | 无效结果被解释为真实 0 | `PdhGpuSource.cs:291-320` |
| P1 | GPU、CPU 频率初始化失败恢复不足 | 部分指标长期不可用 | `PdhGpuSource.cs:445-469`、`CpuFrequencySampler.cs:80-94` |
| P1 | 单核无有效增量时填 0% | 空闲与缺测混淆 | `NativeProcessSnapshotSource.cs:349-364` |
| P1 | 网卡计数回退时填有效 0 | 重连或设备切换数值失真 | `NetworkMetricsSource.cs:77-82` |
| P1 | 服务暂停能力判断使用错误常量 | 不支持暂停的服务显示可暂停 | `WindowsServiceStore.cs:141` |
| P1 | 窗口拾取取消读取线程局部句柄 | 跨线程取消可能失效 | `WindowsWindowService.cs:331-344` |
| P2 | WLAN 短结果提前返回 | 特定错误路径可能泄漏原生缓冲 | `WlanProbe.cs:46-66` |
| P2 | 磁盘容量使用卷合计 | 未挂载分区和未分配空间可能遗漏 | `HardwareInfoSource.cs:597` |
| P2 | 蓝牙 stale 参数未实际使用 | 过期缓存缺少状态解释 | `WindowsBluetoothSource.cs:55-58` |

服务暂停能力已由 SDK 确认：`SERVICE_ACCEPT_PAUSE_CONTINUE = 0x00000002`；当前代码的 `0x00000010` 是 `SERVICE_ACCEPT_NETBINDCHANGE`。

整体整改要求：所有 Windows 原生适配器采用统一流程（原生 API → 字段与长度校验 → 版本解释 → 资源释放 → 类型化领域数据 → 有效/估算/过期/缺测），并增加字段偏移、数组步长、正常/空/部分/错误结果测试。

### 4.5 身份校验与进程元数据（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P0 | 进程动作/诊断/元数据/签名多处仅在 `creation != 0 && key.CreationTime100ns != 0 && 不相等` 时拒绝；查询失败或 key 时间为 0 时继续 | 高风险操作可能在身份未确认或 PID 已复用时执行/归属错误 | `WindowsProcessActionService.cs:411-415,577-582`、`WindowsProcessDiagnosticsService.cs:67-71,129-133,181-185`、`WindowsProcessMetadataResolver.cs:90-94`、`WindowsSignatureService.cs:38-42` |
| P1 | `WindowsProcessAdvancedService.OpenVerified` 只核对 PID/创建时间，不拒绝自身/受保护名称；错误一律 `NeedsElevation`（已提权也如此）；非法 I/O 级被静默钳制 | 受保护目标可能被高级操作修改；错误分类误导 | `WindowsProcessAdvancedService.cs:140,219-240,327-336` |
| P1 | `OpenProcess` 任意失败都进入 fallback，仅凭名称/PID 返回 Success 元数据；令牌打开失败仍返回 `isElevated=false` | 已退出/复用 PID 的旧路径和签名可能被重贴；权限不可读被误报为未提权 | `WindowsProcessMetadataResolver.cs:72-118,181-224` |
| P1 | `WindowsProcessIconSource`、`WindowsProcessMetadataResolver`、`WindowsWindowService`、`WindowsServiceAdapters` 部分 `ResolveAsync`/查询同步在调用线程执行路径解析、PNG/图标解码、版本/签名/目录/清单读取或窗口/服务调用 | 调用方直接 await 时阻塞 UI；无统一取消 | `WindowsProcessIconSource.cs:49-115,188-195`、`WindowsProcessMetadataResolver.cs:47-174`、`WindowsWindowService.cs:84-87`、`WindowsServiceAdapters.cs:126-128` |
| P1 | 结束进程树对子项构造的 `ProcessCommand` 未带 `TargetName`，仅依赖快照预检与句柄保护；Explorer 重启部分终止失败不汇总且后续启动失败可导致部分终止后无恢复；`RestartExplorerAsync` 无共享快照时同步等待读取 | 防护依赖路径不一致；局部终止后可能出现空 shell；阻塞执行工作器 | `WindowsProcessActionService.cs:57,141-193,365-392` |
| P2 | 元数据 fallback 构造结果仍标记成功并缓存；名称回退依赖调用方进程名 | 可能长期缓存错误归属 | `WindowsProcessMetadataResolver.cs:181-224` |

整改要求：创建时间缺失/查询失败对破坏性或提权操作按失败闭合处理；统一身份校验函数与保护规则；明确元数据未知/已退出/权限不足三态；所有重 I/O 原生解析在专用工作域执行并支持取消。

### 4.6 服务、启动项、更新与文件占用（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | 服务控制操作未统一检查受保护服务（删除有检查、其他操作缺少）；修改启动类型后再写延迟标志，后一步失败不回滚 | 可尝试控制受保护服务或留下部分生效状态 | `WindowsServiceStore.cs:259-301,400-420,435-445` |
| P1 | 启动项删除直接信任传入 DTO 的注册表路径/值、文件路径、任务路径、包标识，未重新验证其属于受支持容器；Microsoft 任务排除只在查询阶段；包名未禁路径分隔符 | 构造/陈旧 DTO 可能越界操作；删除目标不一致 | `WindowsStartupStore.cs:271-274,388-457` |
| P1 | `schtasks` 重定向 stdout/stderr 但不持续读取就 `WaitForExit(10s)`；所有非零退出码映射为 `NeedsElevation` | 大输出可填满管道导致超时；非权限失败被误分类 | `WindowsStartupStore.cs:502-545` |
| P1 | 文件占用辅助进程输出没有显式完整/部分/失败状态；父进程恒得退出码 0，丢弃 `Scan` 的 partial；取消时仅超时分支 Kill 子进程；目录文件 2048 截断与句柄表 16 MB 上限返回空未显式传播部分状态 | 把失败/截断/取消误报为完整零占用；可能遗留辅助进程 | `WindowsFileOccupancyProbe.cs:405-458,517-530,550-579,691-696,760-785` |
| P1 | 更新校验在文件缺失时部分 `IOException` 路径未捕获；新进程 5 秒内以退出码 0 结束也被判健康并删除 `.old` | 更新失败未被识别/回滚 | `UpdateVerifier.cs:34-42,245,279-283` |
| P1 | IFEO 归属判定包含宽松 `Contains("WinTask.exe")`；`IsOurCommand` 通过子串匹配参数和文件名 | 第三方同名/参数相似时误判为 WinTask，恢复操作可能删除或覆盖非自有值 | `TaskManagerReplacement.cs:76-85,130-144,200-213` |
| P2 | 文件占用对任意非零结果二分，RM 不可用且 256 文件时可产生约 511 次会话 | 管理操作放大延迟和系统调用 | `WindowsFileOccupancyProbe.cs:220-252` |
| P2 | `UpdateVerifier` 缺少 `VerifyFileHash` 对 `IOException` 的 Result 翻译一致性 | 可观察错误边界不一致 | `UpdateVerifier.cs`、`CliRunner.cs` 初始化路径 |

### 4.7 托盘、浮层、等待链与资源（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | 托盘 WndProc 中直接调用点击/双击/悬停/主题/菜单回调，异常可从 `UnmanagedCallersOnly` 边界逃逸；钩子异常未隔离 | 用户回调异常可能导致进程终止 | `WindowsTrayIcon.cs:483-546,1146` |
| P2 | 托盘与监控浮层在 `SetWindowRgn` 失败时未释放 HRGN；字体只按首次 DPI 创建；任务栏文本宽度硬编码 180 未随 DPI 缩放 | GDI/区域累积泄漏；高 DPI 显示裁剪 | `WindowsTrayIcon.cs:615-627,666-667`、`WindowsMonitorOverlay.cs:142-145,421` |
| P1 | 等待链探针只取 Toolhelp 首个线程，不核对 `ProcessKey` 创建时间；查询使用无取消令牌，2.5 秒超时后任务继续；对象名为空时 `new string(pointer)` 抛异常 | 分析错对象；超时遗留会话；单节点名称缺失使整链失败 | `WindowsWaitChainProbe.cs:33-39,53-59,183-187` |
| P2 | 等待链与窗口拾取在共享 `Management` 域同步等待用户/原生事件 | 阻塞其他管理请求 | 见 §11.1 |

### 4.8 网络、蓝牙、频率与其他数据源（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | `NetworkMetricsSource` 在 `Enumerate` 前更新 `_lastTimestamp`，枚举异常后下次成功会以旧计数差除以错误短间隔；计数下降按 0 计算有效速率；可变字典/探测缓存在并发调用下无同步 | 异常/重连后速率放大或真实 0；并发安全风险 | `NetworkMetricsSource.cs:60-82`、`NetworkProbe.cs`、`NetworkProbeCache` |
| P1 | ETW 静态 `s_active` 仅单槽；旧会话线程退出/被外部停止后 `_traceHandle` 保持非零；`ProcessTrace` 返回值被忽略、线程不 Join；网络源保持 `IsReady=true` 并返回空 rates | 采集已停止仍显示正常，空速率可能趋近 0；新旧实例事件串槽 | `EtwNetworkSource.cs:84-89,155-164,221-232,349-357`、`EtwProcessLifecycleSource.cs:54-61,175-188` |
| P1 | 蓝牙 `SetActive/ReadAsync` 直接调用异步方法，首个未完成 await 前同步执行到 WinRT 调用；异常/取消被统一转换为 `Success(Unavailable)`，饥饿退避被成功路径重置；`staleAfter` 被赋值给判别式后丢弃 | 可在 UI/调用线程阻塞；真实失败不可见；过期状态缺失 | `WindowsBluetoothSource.cs:55-60,98-153,173-189`、`WinRtBluetoothCollector.cs:49-65,168-171,264-279` |
| P2 | 蓝牙电量查询每次按 `CM_Get_Device_ID_List_SizeW` 分配最大容量 `char[]`（上限约 4M 字符≈8 MB）并枚举全部 PnP 设备，蓝牙页可见期间约每 2 秒重复 | LOH 与重复枚举开销 | `BluetoothBatteryProbe.cs:157-167` |
| P1 | CPU 频率初始化只尝试一次，失败后定时器不再安排；首拍将 Win32 Max 锁定为基频，后续 PDH `MeasuredBaseMhz` 不能升级 | 频率长期不可用或显示最大频率冒充基频 | `CpuFrequencySampler.cs:80-94`、`NativeProcessSnapshotSource.cs:540-554` |
| P2 | SMBIOS 配置电压仅当 `voltageMv == 0` 时回退最小/最大值，缺字段返回 null 时不回退；扩展内存大小未屏蔽保留位 | 硬件页面漏显或异常值 | `HardwareInfoSource.cs:193-196,215-221` |
| P2 | `PdhGpuSource` 首次初始化失败仍置 `_pdhInitialized=true` 且不清 `_initStarted`；`ReadEngineCounter` 在 LUID 过滤前置 valid；GPU 进程表未过滤 PID 0 | 永久降级或空表被当作 0 | `PdhGpuSource.cs:83-123,150,202-225,290-320,445-469` |
| P2 | `PdhWorkUnitSource` 初始化失败每个采样周期重新尝试，无退避 | 失败源造成重复开销 | `PdhWorkUnitSource.cs:48-69,187-220` |
| P2 | `Elevation` 响应反序列化 JSON 异常未捕获；helper 动作无绝对超时；与会话校验存在 PID 复用窗口 | 畸形响应逃逸到非 Result 路径；超时后动作可能继续；防护边界需加固 | `Elevation.cs:197-202,313,422-435,496-504,566` |
| P2 | `WindowsFileTrust` 把 `TRUST_E_SUBJECT_FORM_UNKNOWN`/`TRUST_E_PROVIDER_UNKNOWN` 归为 Unsigned，SHA-256 不可用后 SHA-1 NoCatalog 也可能落为 Unsigned | 不可用/查询失败与未签名混淆 | `WindowsFileTrust.cs:103-112,129-150` |

**统一说明**：ETW V3/V4 字段偏移、SMBIOS Rank 低位 0 语义、StorageProtocolDataDescriptor 输入输出偏移、DiskMetricsSource 延迟正无穷与分页文件缓存等条目来自分区推断，当前没有实机抓包或规范对照，不作为实施依据；进入实施前须按 §0 证据规则补齐验证。

## 5. 进程身份、分组与操作安全

### 5.1 多选菜单跨快照持有池化行视图（P0，高置信竞态风险）

`ProcessRowView` 可引用 `ProcessColumns` 与行索引（`src/WinTask.Domain/ProcessColumns.cs:333-357`）；多选与组菜单捕获这些视图（`src/WinTask.UI/ProcessPage.cs:315-361,403-443`）；`AppModel` 只保留当前与上一个租约（`src/WinTask.UI/AppModel.cs:802-807`）。

可能的执行顺序：

```text
快照 A → 用户打开多选菜单 → 快照 B → 快照 C 归还 A
       → 快照 D 复用 A 的数组 → 用户点击菜单，回调读取原行索引
```

单进程菜单创建时已物化独立对象；多选和组菜单仍需补齐保护。修复方向：跨帧回调仅保存 `ProcessKey`、时间、快照代次、显示名和操作前后必要事实；执行时重新获取最新租约、查找目标、检查目标存在与条件、校验策略与权限、必要时重新确认。禁止菜单、延迟任务和异步命令长期保存借用的 `ProcessRowView`。

### 5.2 点击进程组可能多选独立进程（P0，源码确认）

`src/WinTask.Engine/ProcessGrouping.cs:522-537`、`src/WinTask.Engine/SelectionLogic.cs:60-129`。

现有测试结构：

```text
python.exe      PID 500
 └─ python.exe  PID 501

python.exe      PID 502，独立运行
```

分组模型将 500/501 视为同组、502 为独立进程；但 `SelectGroup` 按行上的分组字符串扫描全表，502 可能与组共享基础键，导致界面显示组内 2 个进程而实际选中 3 个。选择集合会被键盘批量命令消费（`src/WinTask.UI/ShellPage.cs:1490-1494`）；批量命令仍有确认与保护检查。

修复：维护唯一权威成员关系，分组显示、点击选择、详情成员、批量目标、展开折叠均使用同一份成员索引；业务身份键、显示名和实际树组实例分开表示。

### 5.3 进程树父子关系验证不一致（P1，源码确认）

| 模块 | 父 PID 校验 | 创建时间顺序校验 |
|---|---|---|
| 应用分组 | 有 | 有 |
| Tree 视图 | 有 | 缺失 |
| 业务命令树收集 | 有 | 缺失 |
| Windows 执行层树遍历 | 有 | 缺失 |

位置：`ProcessGrouping.cs:255-266`、`ProcessViewLogic.cs:503-528`、`CommandPolicy.cs:263-318`、`WindowsProcessActionService.cs:141-193`。

Windows 执行层每弹出一个树节点都会重新扫描完整进程数组，最坏接近 `O(N²)`。

修复：每代身份结构变化时建立一次经过生命期校验的统一 `ProcessTopology` 索引（`ProcessKey → RowIndex`、PID 当前身份、父子关系、组成员范围），使构建 `O(N)`、查找平均 `O(1)`、子树和组遍历 `O(K)`；执行操作时独立复核真实身份。

### 5.4 规则执行与回滚未复用完整命令路径（P0，源码确认）

`src/WinTask.Engine/RuleService.cs:235-356` 直接调用 `_actions.ExecuteAsync`，而非普通 UI 命令使用的策略、确认、调度和审计路径。另存在：

- 规则动作可能直接执行同步 Win32 操作；
- 回滚恢复未被原规则改变的属性；
- 两项恢复中任一成功就增加恢复数量；
- 保存失败后内存状态已经改变；
- 删除规则忽略保存失败。

修复：统一 `CommandPolicy → TargetValidation → ConfirmationPolicy → PermissionDecision → BoundedExecutor → NativeAction → StructuredResult + Audit` 流程，自动规则使用受限策略上下文；规则持久化采用不可变候选状态，保存成功后再提交内存。

### 5.5 视图与分组补充发现（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | `BuildView` 传入外部 `ProcessGroupingModel` 时走 `BuildUnifiedAppIdentityTreeView`，该函数只读模型、不读取传入的 `rows` | 误传异快照模型会静默显示旧行与旧指标；当前 AppModel 以 `ReferenceEquals` 规避 | `ProcessGrouping.cs:680-689`、`ProcessViewLogic.cs:180-181`、`AppModel.cs:899-913` |
| P2 | 单层 `Aggregate` 的组状态取排序后的 `members[0].Status` | 组状态随排序字段变化而改变；树聚合已使用主行 | `ProcessViewLogic.cs:727`（对照 `:1171,1317`） |
| P1 | 连接页 `GroupByApp` 的键包含 `ProcessApplicationName` | 元数据异步到达时同路径连接可能一条有应用名、一条为空，被拆成两组 | `ManagementViewLogic.cs:586-610`（推断；待补异步元数据用例） |
| P2 | `TryGetGroup` 在组分配/归属合并等高频路径线性扫描 `data.Groups`；部分 helper 每次重建模型 | 大量同标识/后台根并入前台组时最坏复杂度上升 | `ProcessGrouping.cs:505,624-655,1090,1153` |
| P1 | 字符串排序将 null 转为 `string.Empty`，未复用 N/A 置底比较器；CPU Utility 未参与组聚合（见 §8.3 表） | 缺失值排序升降序位置不一致；组汇总与分区汇总不一致 | `ProcessViewLogic.cs:692,1309,1824-1892` |

统一方向：身份键、内部组 ID 与显示名称分离；所有选择、排序、聚合、命令共享唯一成员/主行判据；模型与 `rows` 不一致时拒绝或强制重算，不能悄悄读取旧数据。

## 6. 当前数据链路与数据搬运分析

### 6.1 当前链路

```mermaid
flowchart TD
    A[Windows NT / PDH / ETW / WinRT] --> B[SourceWorker]
    B --> C[SourceSlot]
    C --> D[SamplingCoordinator]
    D --> E[ProcessMetricsTracker]
    F[ProcessMetadataService] --> E
    E --> G[ProcessColumns]
    G --> H[整表复制到基础列]
    H --> I[辅助源补发时再次复制]
    I --> J[ApplyOverlays]
    G --> K[SnapshotStore]
    J --> K
    K --> L[通知队列]
    L --> M[AppModel]
    L --> N[HistoryRecorder]
    K --> O[DiagnosisService]
    K --> P[CLI / MCP / 管理查询]
    M --> Q[分组、筛选与排序]
    Q --> R[ProcessTable]
    M --> S[PerformanceHistory]
    S --> T[PerformancePage]
    N --> U[HotHistoryRing]
    N --> V[SQLite Writer]
    V --> W[历史查询]
    W --> M
    W --> O
```

值得保留：列式 SoA、不可变发布、引用计数租约、来源单飞、虚拟化、DrawingSurface 自绘、元数据异步解析、单一历史写线程。

### 6.2 整表复制规模

`ProcessColumns` 共 42 个数组（`src/WinTask.Domain/ProcessColumns.cs:28-226`）。按 x64 常规字段布局静态估算：

| 类型 | 个数 | 单行载荷 |
|---|---:|---:|
| 字符串引用 | 15 | 120 B |
| `ProcessKey` | 1 | 16 B |
| `double?` | 9 | 144 B |
| `long?` | 8 | 128 B |
| `int?` | 1 | 8 B |
| `ProcessPowerLevel?` | 1 | 8 B |
| `int`/`uint`/枚举 | 7 | 28 B |
| **合计** | **42** | **452 B** |

| 进程数 | 一次复制 | 两次复制 |
|---:|---:|---:|
| 300 | 132.42 KiB | 264.84 KiB |
| 1,000 | 441.41 KiB | 882.81 KiB |
| 3,000 | 1.29 MiB | 2.59 MiB |
| 5,000 | 2.16 MiB | 4.31 MiB |
| 10,000 | 4.31 MiB | 8.62 MiB |

复制位置：`SamplingCoordinator.cs:922`（常规）、`:933`（缩容）、`:966`（补发/重放）、`ProcessMetricsTracker.cs:488`（覆盖全表）。以上是数组载荷的静态估算，不等于 GC 分配量或工作集下降量。

### 6.3 快照通知队列的内存放大

`SamplingCoordinator.cs:84` 通知队列容量为 64，每个排队通知持有一次快照引用；快照池容量只限制空闲快照，正在引用的快照继续占用内存。慢消费者导致积压时理论值（静态估算，未证明日常出现）：

| 列容量 | 单快照列载荷 | 64 个在途快照 |
|---:|---:|---:|
| 1,024 | 0.44 MiB | 28.25 MiB |
| 2,048 | 0.88 MiB | 56.50 MiB |
| 4,096 | 1.77 MiB | 113.00 MiB |
| 8,192 | 3.53 MiB | 226.00 MiB |

修复方向：拆分消费者通知通道。

| 消费者 | 数据形式 |
|---|---|
| UI | 最新快照版本号，合并重复通知 |
| 托盘/桌面浮层 | 紧凑系统指标 |
| 历史 | 有序有效采样形成的独立记录 |
| 诊断 | 必要字段提取后释放租约 |
| CLI/MCP | 短租约读取后释放 |
| 元数据预取 | `ProcessKey` 与必要名称 |
| 操作命令 | 稳定目标身份与独立验证结果 |

## 7. 目标采样与快照架构

### 7.1 按更新频率拆分数据块

```mermaid
flowchart TD
    NT[NT 进程采集] --> B[进程基础数据]
    META[元数据解析器] --> M[版本化元数据]
    GPU[GPU / NPU] --> G[GPU 数据]
    NET[ETW 网络] --> N[网络数据]
    DISK[磁盘与系统采集] --> S[系统数据]
    WU[WorkUnit] --> U[归属关系]
    B --> F[不可变快照描述对象]
    M --> F
    G --> F
    N --> F
    S --> F
    U --> F
    F --> L[最新快照]
    F --> H[紧凑历史记录]
    F --> D[诊断输入]
    L --> V[按需视图投影]
    V --> P[进程表]
    V --> C[性能图表]
    V --> T[托盘与状态栏]
    H --> R[实时历史环]
    H --> W[单写者持久化]
    W --> Q[范围查询与聚合]
```

| 数据块 | 内容 | 更新条件 |
|---|---|---|
| Identity | `ProcessKey`、父进程、会话 | 进程生命周期变化 |
| Metadata | 路径、用户、发布者、签名、包信息 | 异步解析完成 |
| Counters | CPU、内存、I/O、线程、句柄 | NT 采样 |
| GPU | 利用率、显存、引擎 | GPU 新采样 |
| Network | 发送、接收、流量 | ETW 新采样 |
| Ownership | WorkUnit 与归属信息 | 身份关联变化 |
| Presentation | 友好名称、格式化结果 | 对应依赖变化 |

实施分三步，每步单独验证并可按条件停止：

1. **基础快照共享**：保留现有 `ProcessColumns` 访问方式，以独立基础快照持有引用，消除常规采样后的无条件整表复制。
2. **辅助源独立数据块**：GPU、网络、WorkUnit 使用独立版本；补发只修改变化来源及派生字段。
3. **身份与动态指标分离**：按身份版本复用进程关系和分组结构。

### 7.2 原始采样缓冲所有权

`NativeProcessSnapshotSource.cs:201` 的 `RawProcessBatch` 直接引用可复用 `_sampleBuffer`；读取锁释放后消费者仍可能持有。要求：采集线程拥有写缓冲；发布后只读；消费者有持有期限；最后消费者完成后才可复用；未采用结果及时释放；在途补发与下一轮采样不得覆盖正在读取的数据。先用可控线程交错测试证明风险，再在双缓冲、引用计数缓冲或所有权转移中选择。

### 7.3 采样预算与迟到结果

当前前台 1 秒参数：单源预算 300 ms、发布截止 400 ms、补发合并等待 50 ms。

- **同步前缀漏计预算**：`SourceWorker.cs:252-265` 先执行读取，仅在 `ValueTask` 未完成时启动 `CancelAfter`；同步耗时未完整计入。应在读取开始前建立绝对截止时间。
- **卡住来源反复影响等待**：超时来源的健康状态可能尚未更新，后续节拍继续等待。增加明确状态（`Idle/Running/Completed/OverBudget/Late/Unavailable/Recovering`），超预算在途来源保持单飞，后续节拍将其移出等待集合。
- **补发窗口漏调度**：`SamplingCoordinator.cs:693-698,819-822,999-1011` 中，工作线程在捕获槽位之后、更新 `_lastRegularTick` 之前完成时可能漏掉补发；需在代次提交后重新检查来源序号，并避免无新数据时无限重调度。

基础数据可用后的额外等待（0/8/16/32 ms 候选）需按显示延迟、补发次数、CPU 和数据完整性实测决定。

### 7.4 采样生命周期与 WorkUnit 归属（分区审查待复验）

- **释放与在途任务竞态**：`SamplingCoordinator.Dispose` 取消 `_disposeCts` 后在未等待 `RunAsync`/`SampleOnceAsync` 完成的情况下释放 `_gate/_publishGate`；`SourceWorker.Dispose` 在线程仍存活时不会释放信号与停止令牌，可能产生 `ObjectDisposedException` 或在退出过程中遗留句柄。需要取消、排空在途入口、worker 退出后再释放资源，并覆盖“长生命周期任务启动中调用 Dispose”的测试。
- **WorkUnit 归属回放范围**：`SamplingCoordinator.cs:871-875` 仅要求 `HasValue && LastAttemptSucceeded`，未要求当前拍新鲜；源在截止时尚未完成而槽位保留上次成功值时，旧映射会继续使用直到 Unavailable。建议仅在 `Status == Fresh` 或 `LastAttemptTickSequence == tick` 时采用，否则回退宿主自身身份。分区审查指出映射仍带创建时间校验，残余误归属有限，但需补测试。
- **采样计量覆盖不全**：`SamplingCoordinator` 的列构建计时未包含 `ApplyOverlays` 全表覆盖、`BuildSystem`、健康快照、元数据预取入队等；`PerformanceMeters` 诊断文本存在重复输出（`Refresh P95` 两次），背压跳过与超拍丢弃可能重复计入 source drop。先修计量再据此断言优化收益。

## 8. UI 低延迟与内存优化

### 8.1 取消前台主动完整 GC（P1，优先验证）

`src/WinTask.Desktop/Program.cs:587-625,752-810`：

| 条件 | 当前行为 |
|---|---|
| 启动约 2 秒后、切页约 2.2 秒后 | 允许活动窗口执行 |
| 每 15 秒检查分配 | 累计分配 ≥28 MiB 时请求执行 |
| 窗口失活、最小化 | 请求执行 |

在 UI Dispatcher 执行：`host.TrimMemory(aggressive: true)` + 两次 `GC.Collect(2, Aggressive, blocking: true, compacting: true)` + `GC.WaitForPendingFinalizers()`。

累计分配达到 28 MiB 不等于现存活跃对象或系统内存压力。建议前台正常操作不主动完整回收，UI 线程不等待终结器；从源头减少分配和长期引用；仅在最小化、长期不可见或明确内存压力时评估回收；分离图形缓存和托管内存回收；同条件对比自然工作集、GC 暂停与输入延迟。仅移到后台线程仍需考虑运行时全局停顿。

### 8.2 移除 UI 同步文件系统操作

| 位置 | 当前成本 | 改法 |
|---|---|---|
| `StartupPage.cs:434,504-505` | 构建菜单/详情时 `File.Exists`，同一路径重复检查 | 后台探测并缓存 |
| `WindowsFileOccupancyProbe.cs:56-72` | 首次 await 前检查路径并枚举目录 | 整体调度到后台 |
| `SettingsStore.cs:123-153` | 归一化、序列化、编码和目录写入 | 单写者后台保存 |
| `DiagnosisService.cs:69-78` | 整表物化进程对象 | 后台生成最小输入 |
| `RuleService.cs:285` | 同步执行进程动作 | 统一执行工作域 |
| `Program.cs:1505` | 退出时同步等待设置写入 | 有界异步关闭 |

### 8.3 进程表与视图逐拍成本

`AppModel.cs:2583-2663`：每拍重新绑定进程和分组成员，筛选排序，冻结期间再复制排序，最后同步绘制和语义元素；即使只显示约 30 行，也可能扫描全部进程多轮。

优化方向：

- 建立依赖版本：`TopologyVersion`、`IdentityVersion`、`MetricsVersion`、`SortVersion`、`FilterVersion`、`LayoutVersion`、`ThemeVersion`，无相关变化时跳过对应工作。
- 按名称排序时 CPU 变化只需更新数值显示；按 CPU 排序时按排序键变化比例决定重排或维护索引。
- 冻结期间保存 `ProcessKey` 顺序，后续刷新按当前快照索引映射、移除退出项、追加新进程，消除复制后再排序。
- 仅格式化可见单元格；静态文本、图标、热图背景、文本和高频数值分离；悬停选择只失效受影响区域；拖动继续走合成属性；无障碍语义只更新变化的可见数据。

相关 UI 缺陷（源码确认）：

| 优先级 | 问题 | 位置 |
|---|---|---|
| P1 | 历史回放旧结果覆盖新请求 | `AppModel.History.cs:330-359` |
| P1 | 历史加载重新排队时调用方只等待旧任务 | `AppModel.History.cs:116-179` |
| P1 | 旧详情查询失败清空新进程详情 | `AppModel.Management.cs:875-908,1710-1719` |
| P1 | 单飞标记丢弃操作后的必要刷新 | `AppModel.Management.cs:72-78,410-415` |
| P1 | 字符串缺失值升序排最前 | `ProcessViewLogic.cs:1824-1892` |
| P1 | 组汇总遗漏 CPU Utility | `ProcessViewLogic.cs:692,1309` |
| P2 | 列宽调整覆盖隐藏列宽度 | `ProcessTable.cs:2368-2375` |
| P2 | 刷新清除悬停行高亮 | `ProcessTable.cs:1120-1144` |
| P2 | 滚动后悬停位置失效 | `ProcessTable.cs:546-551` |
| P2 | 详情高频重建与小图数组复制 | `DetailSheetHost.cs:63-84`、`ProcessPage.cs:706` |
| P2 | 命令面板扩大 Shell 重建 | `ShellPage.cs:1245` |
| P2 | 陈旧搜索结果仍打开进程详情 | `Overlays.Palette.cs:596-609` |
| P2 | Shell 重挂载时订阅可能无法恢复 | `ShellPage.cs:85-199` |
| P2 | 管理页初始虚拟化按固定视口估算 | `ManagementVirtualizer.cs:14-43` |
| P2 | 已忽略版本缺少读取判断 | `AppModel.cs:2102` |
| P2 | 单元格文本缓存只在文化名变化时清空，语言切换/敏感显示占位后旧语言文本可能命中 | `ProcessTablePainter.cs:625-630,720-726,1531-1559`、`SensitiveDisplay.cs:23` |
| P2 | 分组无障碍标签固定按实际值输出，未跟随 ResourcePercentMode 和全部可见列 | `ProcessTable.cs:847-868` |
| P2 | 列宽 resizer 无 `TabIndex`；表头点击排序无 Enter/Space；拖拽期间 ARIA 当前值不更新 | `ProcessTable.cs:1273-1284,2240-2263,2308-2337` |
| P2 | 拖表头时分区行未按同一 `dragKey/dragOffsetX` 重绘 | `ProcessTablePainter.cs:748-771` |
| P2 | 性能资源拖拽排序仅用当前可见资源 ID 重写持久顺序，隐藏设备（蓝牙/磁盘/电池）顺序丢失 | `PerformancePage.cs:543-575,3011-3022` |
| P2 | 图标通知只在请求队列为空时触发，持续滚动持续入队则已解析图标迟迟不刷新；图标任务以阻塞方式占用 Metadata Worker | `ProcessIconCache.cs:155-164,238-256` |
| P2 | 多个模态状态未统一互斥；更新取消/关闭/ESC 对“记住此版本”的结果不一致；忽略版本写入后无读取判断 | `AppModel.cs:1606-1707,2102-2122`、`Overlays.cs:1562-1589` |
| P2 | 详情父进程文本只按 PID 首次命中查询，无创建时间核对 | `ProcessPage.cs:1168-1180`（假设，需 PID 复用样本） |
| P2 | 图标缓存淘汰仅移除引用，未显式释放资源；是否持有非托管纹理需以 AwAUI 所有权契约确认 | `ProcessIconCache.cs:285-307`（推断） |
| P3 | 复制详情重复 PID | `ProcessPage.cs:1201-1202` |

异步界面统一携带请求上下文（`RequestId`、数据源代次、`TargetIdentity`、取消令牌、范围），后台完成完整结果后校验有效性并一次性提交；成功、失败、取消、清除 Loading 均受同一请求身份约束。

### 8.4 设置、退出与界面生命周期补充（分区审查待复验）

- **设置并发与退出**：`AppModel.UpdateSettings` 直接修改可变 `Settings` 对象，随后 `_ = SaveSettingsAsync()` 且异常被吞；`SettingsStore.SaveAsync` 在进入写锁前先归一化和序列化，多个并发保存可能让旧快照后写覆盖新设置；窗口关闭处理器 `Program.cs:1492-1505` 又同步保存窗口几何。需要统一单写者保存队列、不可变设置快照、最新请求合并，以及可等待的有界退出刷新；同步单测覆盖并发追加 `Diagnosis.History` 与保存交错。
- **退出时在途更新/命令**：安装更新过程中标题栏仍可请求退出；`AppModel` 的更新 `InstallPreparedUpdateAsync` 与 `LaunchUpdaterAsync` 为 fire-and-forget 退出链；退出前没有统一取消与排空机制。建议统一 `RequestExitAsync` 状态机，安装中拒绝或等待退出；明确 updater 启动后允许父进程退出。
- **快照租约与事件解绑**：`AppModel` 的当前/退休租约没有显式最终释放路径；`Icons.IconsUpdated +=` 使用未注销 lambda；Shell 卸载未释放模型。需提供可验证的 `AppModel.Dispose/FlushAsync` 生命周期，覆盖窗口/壳重建。
- **异步进度与请求版本**：下载进度、文件占用进度在取消或完成后仍可回写旧 phase/部分结果（`AppModel.cs:2018-2033`、`AppModel.Management.cs:1191-1240`）；需要与查询相同的请求代次与终态检查。
- **本地化影响数据与自绘文本**：`Loc.Apply` 会翻译所有字符串属性/模板捕获值，英文模式下恰为“设置/系统/内存”的进程名可能被改写；英文扫描仅扫 DOM 文本，跳过 `DrawingSurface` 自绘文本及部分 `wt-proc-name` 类，且 `en.txt` 有重复键（如 `退出应用`、`匹配方式`、`退出时`），后写覆盖前项。需要区分静态 UI 文案和数据字段、扫描绘制文本、增加重复键唯一性检查；首次并发加载缓存需同步保护。

## 9. 实时曲线与时间语义

### 9.1 曲线横轴按采样序号解释时间（P1，源码确认）

位置：`PerformanceHistory.cs:138-158`、`PerformancePage.cs:591-609`、`ChartAreaView.cs:342`。当前以采样序号代表时间，且补发、手动刷新、暂停恢复、睡眠、采样失败会进一步扩大误差。

| 实际采样间隔 | 最近 60 点实际跨度 | 界面可能标注 |
|---:|---:|---:|
| 0.5 秒 | 29.5 秒 | 60 秒 |
| 1 秒 | 59 秒 | 60 秒 |
| 2 秒 | 118 秒 | 60 秒 |
| 5 秒 | 295 秒 | 60 秒 |

`ForceRefresh` 先请求采样又立即强制读取，可能重复追加同一份数据。

数据模型应为带单调时间与来源序号的有界点：同来源同序号只记录一次；补发只更新对应来源；未产生新数据的手动刷新不追加；缺测保留断点；TSV 导出使用同一时间模型；按最大时间窗口和最快采样频率计算环容量（300 秒窗口、0.5 秒采样至少覆盖约 600 个有效采样位置）。

### 9.2 悬停与绘制几何不统一

`ChartAreaView.cs:276-292` 的悬停标记使用完整矩形宽度，`ChartPlotPainter.cs:224-251` 的曲线绘制扣除右侧预留和不同纵向边距。建立共享 `PlotGeometry`（时间↔X、数值↔Y、指针↔时间、时间↔最近点），绘制、十字线、提示圆点与时间映射共用；测试应验证实际像素位置。

### 9.3 实时历史序列对齐与构建成本（分区审查待复验）

- `PerformanceHistory.Append(null)` 的早退分支只为 CPU/内核/内存/电池/GPU 等部分序列补空，未为 CPU 核心、NUMA、磁盘 I/O、网络等环补空；正常分支在 `ntFresh` 时也只遍历当前核心/NUMA 数量，不补齐消失核心的尾部。结果可能是各序列长度不一致，横轴、提示和统计错位。修复：所有环按同一时间点位统一补缺口，消失设备保留位置并按策略淘汰。
- 性能页每拍为 NPU 新建 `double?[]`，且让 `AddResource` 的 `==` 复用失效；`OnSnapshotUiRefreshed` 与 `BuildCore` 在结构变更时各调用一次 `RefreshLiveData/BuildResources`；`ApplyResourceOrder` 每拍分配 Dictionary/List/HashSet。需先确认 NPU 是否进入真实产品路径，再决定复用缓冲或接入统一资源模型。
- 性能页存在多个可疑未引用构建函数与旧 GPU 助手，宜在确认调用方为零后清理，避免误导后续优化。

## 10. 历史存储与 SQLite 查询优化

### 10.1 持久化按真实时间区间累计

`HistoryRecorder.cs:159-297` 当前在 5 秒写入时使用最近一拍的速率并当作整个写入间隔。例如第 1 秒 100 Mbps、第 2–5 秒为 0，若第五秒写入可能完全丢掉突发流量。修复：每次有效采样按 `ProcessKey` 累计区间统计量，每隔 5 秒封闭时间桶，再选择 Top-N 和关注进程写入；短生命周期进程结束时封闭已有区间。

### 10.2 统一历史写入、删除与维护顺序（P0，竞态风险）

`SqliteHistoryStore.cs:249-280,932-983`：普通采样由独立 Writer 提交，删除和维护由其他工作线程打开独立写连接。可能发生：旧采样排队 → 用户确认清除历史 → 独立连接删除成功 → 原 Writer 提交旧采样 → 已删除数据重新出现。

另外：删除成功前已清空热环；单进程删除未同步移除热环记录；Recorder 内部未提交的生命周期和事件未统一处理；长寿进程可能被保留期删掉生命周期记录；普通写入与维护存在额外写锁争用。

修复：所有数据修改进入统一 `HistoryWriter` 序列（`AppendBatch / DeleteProcess / DeleteAll / ApplyRetention / AggregateClosedBuckets / Checkpoint / FlushBarrier / Shutdown`）；控制消息可靠处理，不能因采样队列拥塞而丢弃；删除完成后更新历史代次，阻止删除前的待提交数据生效；导出在明确一致性边界取得快照。

### 10.3 SQLite 查询实验

实验条件：

- 使用当前源码的建表与查询 SQL；
- 内存 SQLite 3.53.4；项目实际锁定 SQLite 3.55.0；
- 24 小时合成数据，每 5 秒 20 条进程记录，共 345,600 条采样、80 个身份；
- 含部分缺测数据，分别模拟低轮换和高轮换的 Top 进程集合；
- 预热后正式 5 次交替查询，逐次检查 Top 20 排名和全部返回聚合字段；
- P95 采用 nearest-rank，5 个样本时等于该组最大值。

**实验一：现有表结构下比较当前实现、单次完整聚合、复合键明细查询**

| 查询范围 | 当前实现 | 单次完整聚合 | 复合键明细查询 |
|---|---:|---:|---:|
| 601 秒，低轮换 | 22.44 ms | **1.52 ms** | 2.47 ms |
| 601 秒，高轮换 | 26.29 ms | 1.51 ms | **1.16 ms** |
| 1 小时，低轮换 | 39.21 ms | **9.44 ms** | 14.27 ms |
| 1 小时，高轮换 | 32.64 ms | 9.29 ms | **6.40 ms** |
| 24 小时，低轮换 | 271.17 ms | 337.98 ms | **216.83 ms** |
| 24 小时，高轮换 | 294.33 ms | 352.35 ms | **250.91 ms** |

短窗口和长窗口适合不同算法；将所有查询统一为完整聚合会在全天查询退化。优先复用现有 `(pid, start_utc, ts)` 复合索引，将目标身份直接用于索引定位。短查询实验中复合键方案耗时下降约 89.0%–95.6%。

**实验二：预先保存完整分钟统计量**

| 查询范围 | 原始查询 P95 | 分钟统计 P95 |
|---|---:|---:|
| 10 分钟，低轮换 | 23.66 ms | **0.19 ms** |
| 10 分钟，高轮换 | 25.50 ms | **0.68 ms** |
| 1 小时，低轮换 | 39.36 ms | **1.07 ms** |
| 1 小时，高轮换 | 33.22 ms | **3.72 ms** |
| 24 小时，低轮换 | 258.83 ms | **23.76 ms** |
| 24 小时，高轮换 | 305.56 ms | **114.58 ms** |

额外成本：一次性构造 243.09 ms（低轮换）/ 299.03 ms（高轮换）；额外数据库空间 2.91 MiB（+13.0%）/ 11.62 MiB（+51.7%）。另以 15,000 条含不同采样时长、缺测和 PID 复用的数据验证 10 组范围，完整分钟统计加首尾原始样本的统计与对应原始查询一致。

结论：先优化复合键查询；完整分钟统计表仅在磁盘写入、WAL、存储空间等成本实测可接受且空间预算支持后启用。

### 10.4 诊断 601 秒查询无法命中 600 秒热环

`DiagnosisService.cs:94-96` 查询 601,000 ms；`HistoryService.cs:16,305,319` 热查询窗口 600,000 ms 并拒绝超出范围的请求，因此进入 SQLite。热环按采样数量限制：0.5 秒采样 600 点约 5 分钟，5 秒采样约 50 分钟。应全项目统一半开区间 `[from, to)`、按实际时间覆盖及样本完整度判断热查询可用性；修复当前热环结束时间包含与 SQLite 排除的差异。

### 10.5 历史页请求数量和关注进程过滤

`AppModel.History.cs:187-320` 一次完整加载最多 17 个服务请求（状态、帧、Top 进程、事件、可选对比、最多 12 个趋势小图），部分请求内含多条 SQL。关注过滤先取 Top 20 再过滤，低占用关注进程可能不显示。改法：关注条件下推到数据库；批量读取可见进程趋势；按数据库版本复用状态统计；主图统一降采样；快速切换取消过时请求；结果一次性提交；正常加载请求数设固定上限。

### 10.6 保留期、生命周期与时间回拨（分区审查待复验）

- **保留期删除活跃生命周期**：`SqliteHistoryStore.cs:814-817` 的删除条件包含 `OR (end_utc IS NULL AND start_utc < @cutoff)`。存活超过保留期（默认 7 天）的进程会被清除生命周期记录；退出时 Recorder 再发结束记录时，upsert（`:1551-1563`）只能重建缺少 path/command/user 的行，直到退出前查询缺失。另 `end_utc = COALESCE(excluded.end_utc, 旧值)` 使“误判退出后又出现”无法清除旧结束时间。应只删已结束且 `end_utc < cutoff` 的记录，或以最后有效样本时间判断失联；需要保留活跃身份字段。
- **跨分辨率平均失真**：`QueryProcessesCore` 将 raw 和 minute 通过 `UNION ALL` 后统一 `AVG`；7 天前 raw 每分钟聚成一行且仅保留 CPU 前 20，7 天内每 5 秒一行。旧 23 天与最近 7 天按样本条数加权，趋势和均值被稀释约 12 倍，`SampleCount` 把一分钟记录当一条样本；非每分钟 Top 20 的进程在旧区间消失。应按时间或有效样本加权合并，并明确 7 天前 Top 20 数据范围。
- **热环与持久层集合不一致**：热环每帧 Top≤40，温层默认 Top20（Recorder `:220-268`），`HistoryService` 只按时间长度判断走热环，同一近窗可能返回不同聚合集合；关注进程应在两条路径一致保留。
- **并发修改关注列表**：`HistoryService.WatchProcessAsync/UnwatchProcessAsync` 使用 `_watchGate`，Recorder 读取 `_settings.WatchedProcesses` 未共享同一同步；运行中增删可能导致迭代异常或漏写。
- **系统时间回拨阻断历史写入**：`HistoryRecorder.cs:136-140` 在检查 `_lastWarmWriteMonotonicMs` 之前，以 `ts <= _lastRecordedUnixMs` 直接把新样本视为重复，Unix 时间回拨期间可能停止记录直到钟追上。实时去重应基于单调时钟与来源序号，UTC 时间戳独立保存并根据偏差标记；事件关联需处理 NTP 微调。

### 10.7 背压、失败处理与批量事务（分区审查待复验）

- **队列满契约不一致**：`SqliteHistoryStore.TryEnqueue`（`:249-280`）在队列满时丢弃最旧批次却返回 `true`；接口 `HistoryPorts.cs:14-15` 声明丢弃返回 `false`。`HistoryRecorder` 仅在返回 `false` 时调用 `RecordQueueDrop`，队列丢弃不会计入该采样路径指标（`_droppedWrites` 只在状态查询可见）；被丢弃批次中的生命周期和事件不会再生成。应返回明确结果类型（入队/过期替换/拒绝），同步记录指标并给生命周期和事件独立补偿。
- **批量事务放大失败**：Writer 每轮最多取 32 批放入一个事务；单批失败导致整组回滚并一起重试/丢弃；重试 3 次仍失败仅丢弃，`_lastWriteError` 不清除，状态 `PartialData` 在本会话内可能长期为真。应限定单事务批次归属，识别毒批并隔离，其余保留；区分“当前健康状态”和“累计失败计数”。
- **静默观察者异常**：`HistoryRecorder.OnSnapshot` 捕获所有非 OOM 异常不记录；采集失败或格式错误会静默丢失一段时间而状态无提示。需计入计量并限频写脱敏日志，保留原始异常类型。
- **关闭与重放**：`HistoryRecorder` 的待写生命周期/事件在队列满时无法被重试；`SamplingCoordinator` dispose 竞态见 §7.4。

### 10.8 导入导出与查询边界（分区审查待复验）

- **导入边界**：`.wtrace` 只限制 `manifest.json` 为 1 MB，不限制 `history.db` 解压长度；没有对导入库执行 `PRAGMA integrity_check`；SHA-256 仅比对包内自填 manifest，不提供签名/来源认证。需要对解压总量、剩余磁盘空间、数据库完整性、schema 版本、表结构逐项校验。导入/导出目录 `imports/`、`exports/` 不在 `LocalDataCleanup` 范围，也没有容量回收。
- **导出失败语义**：`ExportWtTraceCore` 捕获异常后返回 `Result.Success(HistoryExportResult(false,...))`，与导入 `Result.Failure` 不一致，调用方容易把“请求完成但失败”当成功；应统一结构化错误。
- **旧数据删除**：旧数据 `key_creation=0` 时查询侧按时间反算创建时间，`DeleteProcessCore` 却按传入 `key.CreationTime100ns` 匹配 `key_creation`，反算值不等于 0 时删不掉；`QueryProcessSamplesCore`（`:610-663`）未过滤 PID 0，与其他查询不一致。
- **状态与 schema 元数据**：`GetStatusCore`（`:340-349`）每次执行 6 个 `COUNT(*)` 加 MIN/MAX，历史页每次加载都调用，对大库延迟的风险需实测；`user_version=2` 而 `meta.schema_version` 写入 `'1'`，两套版本标记不一致。改为增量维护统计或缓存，统一 schema 版本来源。
- **临时材料清理**：`JsonRuleStore.SaveAsync` 未校验 512 KB 上限而 `LoadAsync` 会拒读；`LocalDataCleanup` 不覆盖 `imports/`、`exports/`；清理策略需覆盖。`AppVersion` 在导出 manifest 中硬编码 `"0.3.0"`，后续版本会漂移，应使用 `AppRuntime.DefaultVersion`。

## 11. 线程、工作域、元数据与缓存

### 11.1 工作域阻塞相互影响

`BoundedWorkerDispatcher.cs:290-300` 配置：General 2/256，HistoryRead 2/128，HistoryWrite 1/32，Metadata 1/512，Management 1/32，Actions 1/32，FileOccupancy 1/8，HistoryRequest 2/64。

`Management` 单 Worker 承担 GPU/磁盘/历史初始化、硬件、服务操作、启动项、连接、转储、等待链、签名、窗口拾取、高级操作和本地清理；窗口拾取可能等待用户，转储可能长时访问磁盘，服务可能持续数秒。

建议按任务阻塞性质隔离：实时采样保留单飞；用户命令高优先级短队列；元数据可见优先和严格总量限制；图标有界批量与公平让出；管理查询合并并可失效；长阻塞原生调用隔离；历史读取复用少量连接；历史写入单写者；文件处理限制并发与磁盘占用；窗口拾取独立线程亲和和生命周期。避免为每类任务创建永久线程。

### 11.2 元数据预取队列缺少全局上限

`ProcessMetadataService.cs:223-305` 的容量常量 512，但每次 `RequestPrefetch` 局部计数器归零，已有在途和排队项未共同计入；慢解析 + 持续新进程会使集合增长。`Metadata` 单 Worker 还与图标及标记查询共享。分区审查补充：`ResolveAndCompleteAsync` 在专用线程中同步等待异步解析，`DrainPrefetchAsync` 逐键串行 await 且无单次解析超时/服务级取消；首个解析挂起时，后续可见窗口/热点进程永久排队，图标和进程标记查询也被共享工作域拖住。改法：等待与执行中统一总量限制；执行前验证进程存在；可见/选中/详情优先；淘汰过时低优先级任务；单键超时与有限退避；图标限量批处理并公平让出；纯异步解析或隔离阻塞调用；避免每拍在元数据锁内扫描全表。

### 11.3 多 Worker 释放逻辑

`BoundedWorkerDispatcher.cs:191-265`：多 Worker 等待同一 `AutoResetEvent`，Dispose 仅一次 `_signal.Set()`，无法保证所有空闲 Worker 被唤醒。改用可广播停止信号，并覆盖多 Worker 空闲关闭、运行中关闭、队列满关闭、并发入队与关闭、取消后旧结果不提交、线程句柄全部释放。

### 11.4 已发现的长期驻留与资源问题

| 问题 | 建议 |
|---|---|
| `ProcessColumns` 缩小时新旧 Count 间引用未清理 | 清理 `[newCount, oldCount)` 引用 |
| `_sampleBuffer` 高位旧进程数据 | 清理有效前缀外引用 |
| `_lastPidOwners` 无淘汰 | 有限代际身份记录并保留 PID 复用防护 |
| 图标请求队列缺独立上限、通知等待队列清空 | 容量限制、按批次/时间节流 |
| 网卡移除后历史环保留 | 消失设备设回收期限 |
| 包清单缓存失效不维护顺序队列 | 一致的 LRU 或版本标识 |
| `AppModel` 快照租约释放不明确 | 显式模型关闭流程和最终释放 |
| LeakDetector 近 2000 窗口上限 | 先淘汰退出身份再接纳新进程 |
| 热环查询锁内遍历、聚合、排序 | 短锁读取紧凑数据，锁外计算 |
| 进程转储、等待链、窗口拾取在共享管理域 | 隔离阻塞工作并明确生命周期 |

内存指标计量建议：Working Set、Private Working Set、Private Bytes、GC Live/Committed、Allocation Rate、LOH 分配、GC Pause、Snapshot Outstanding、Queue Retained Bytes、Icon Cache、Texture、SQLite Cache、Thread Count、GDI/USER Handles。新增建议目标（尚未达成，需实验确认）：空闲工作集 ≤80 MB（进阶 ≤60 MB）、进程页普通刷新分配 ≤100 KiB/次（≤50）、性能概览刷新分配 ≤150 KiB/次（≤64）、UI 待处理采样通知 ≤1、常规基础列完整复制消除、前台主动完整 GC 为 0、长期内存无持续增长。

### 11.5 诊断链路与启动影响（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | `app.hang` 诊断只从 `IsSuspended` 或 `Flags.Frozen` 选候选；采样器设置的是 `Hung`，未见设置 `Frozen`；UI 调用 `AnalyzeAsync()` 不传焦点 | 正常窗口无响应/挂起但未整进程暂停时不会查询等待链 | `DiagnosisService.cs:140-147`、`ProcessMetricsTracker.cs:225-243`、`AppModel.History.cs:719` |
| P1 | `DiagnosisService.AnalyzeAsync` 在调用线程同步构造所有进程 `ProcessRow`、泄漏观察、历史热/数据库查询并执行规则引擎（20 ms 仅限规则预算，不含准备）；只有等待链异步点让出 | 在进程/历史/性能页定时调用时，准备阶段可能占用 UI tick | `DiagnosisService.cs:58-120`、`AppModel.Management.cs:43-46`、`AppModel.History.cs:697-719` |
| P1 | 启动影响将 null CPU/内存/磁盘以 `?? 0` 参与阈值，可能判为 Low 并输出 `0.0%/0 B`；分类用磁盘阈值但传入 `DiskBytes=null`；登录锚点取 24 小时内最新 Explorer 启动或最早非系统进程，非真实登录点 | 缺数据伪造 0；重启 Explorer 或中途启动历史时窗口错位 | `StartupImpactService.cs:57-76,105-130,143-166` |
| P1 | GPU 诊断在无最忙引擎但显存达阈值时把可空利用率 `?? 0` 输出 `0.0% · 未知引擎`，并据此判 Warning | VRAM-only 缺测被当成 GPU 利用率 0 | `DiagnosisEngine.cs:374-408,437` |
| P1 | 等待链两个候选各 400 ms 上限，超出 20 ms 规则预算且未整体计量；`DiagnosisService.Dispose` 直接释放 gate，未等待进行中的分析 | 诊断延迟不可解释；取消/退出时可能并发 `ObjectDisposedException` | `DiagnosisService.cs:155-190` |

修复方向：整个诊断准备与规则计算后台化；为 UI 输出单一不可变报告；焦点/无响应/挂起候选优先级明确并限制总预算；所有必需指标缺失时返回未知，不把 null 当 0；登录时刻只接受明确可信的时间锚点或标注估算。

### 11.6 CLI、MCP 与命令审计（分区审查待复验）

| 优先级 | 发现 | 影响 | 位置 |
|---|---|---|---|
| P1 | CLI history/startup/diagnosis/export 等只读命令调用读写 `SqliteHistoryStore.TryOpen`（含迁移、建表、WAL/checkpoint 等写操作），未使用已有 `TryOpenReadOnly` | 对只读归档、被占用库或无写权限路径执行失败或产生写入 | `CliRunner.cs:436,502,552,650,693,729` |
| P1 | CLI `TakeSampleAsync` 构造 `SamplingSources(..., PerProcessNetwork: null, ...)`，无逐进程 ETW；`NativeProcessSnapshotSource` 未释放 | `--cli processes` 网络恒空、诊断缺少网络归属；CLI 路径资源生命周期不完整 | `CliRunner.cs:983-1026,1237-1244`、`NativeProcessSnapshotSource.cs:68-77` |
| P1 | CLI `--redact` 传给 history/diagnosis 导出，但 `WriteHistoryCsv` 未使用参数、`WriteHistoryJson` 仅写 `redacted` 标志、诊断 CSV/JSON 无脱敏参数；诊断摘要含等待链对象名 | 导出内容与声称的脱敏状态不符 | `CliRunner.cs:710-714,747,848-950`、`DiagnosisEngine.cs:523-527` |
| P1 | 启动项 JSON 直接输出 `CliStartupInfo.Id`（本地 `item.Id`），其中 folder 含完整文件路径、task 含任务路径；DTO 注释却称不含路径/用户名 | CLI JSON 泄露用户目录路径 | `CliRunner.cs:474`、`WindowsStartupStore.cs:169,237,332` |
| P1 | CLI 各命令固定用 `StoragePaths.HistoryDatabaseFile`，忽略桌面配置的 `History.Directory` | 自定义历史目录后 CLI 读到另一数据库 | `CliRunner.cs:433,496,549,644,687,726` |
| P1 | MCP `AcceptLoopAsync` 只处理 IOException/UnauthorizedAccess/OCE 等；`HandleLineAsync` 未捕获其他数据源异常；连接读取按字符调用 `ReadAsync` 无空闲/总时长，超长行后 drain 无上限 | 单次异常可让服务永久退出；慢客户端可占住单实例服务 | `McpServer.cs:244-355,500-580` |
| P1 | 命令确认仅检查 `ConfirmationNonce` 非空，无签发/一次性使用记录；helper 只检查非空；标准路径失败经 helper 重试时审计仍记 `elevated=false`；Dispose 同步等待可能阻塞 UI 5 秒 | 确认可被内部伪造/重复使用；审计不反映真实执行通道；退出可卡顿 | `CommandDispatcher.cs:48-123`、`Elevation.cs:197-202`、`Program.cs:1128-1183` |
| P1 | `DeferredHistoryInitializer.Dispose` 仅等待后台打开 5 秒；超时后 `sampler/windows` 先释放而打开线程仍可能继续 `SetInner`、调用 `OnHistoryServiceReady` | 退出竞态、后台线程访问已释放对象或跨线程更新 UI 状态 | `Program.cs:98-197,432-440`、`AppModel.History.cs:65-71` |

修复方向：CLI 只读命令统一只读打开；所有输出入口共用脱敏策略并在 JSON 中如实描述；内部定位 ID 与公开 DTO 分离；MCP 增加读/连接超时、上限、异常转协议错误及循环健康监管；确认 nonce 由调度/策略层一次性签发消费；初始化任务可取消并按所有权关闭。

## 12. 隐私、安全与可靠性整改

以下为防御性审查，未执行攻击性验证或系统保护配置修改。

| 优先级 | 风险 | 建议 |
|---|---|---|
| P0 | `.wtrace` 范围外生命周期记录 | 按范围生成导出数据库 |
| P0 | 部分动作在创建时间缺失/不可读时继续 | 高风险动作要求完整身份验证 |
| P0 | 规则与普通命令不同策略路径 | 统一策略、执行、审计 |
| P1 | 命令行部分 URL 和引号形式脱敏不完整 | 完善结构化解析与回归测试 |
| P1 | CLI 启动项 ID 可能包含完整路径 | 内部定位 ID 与公开 DTO 分离 |
| P1 | CLI 历史查询使用读写入口 | 默认复用现有只读打开能力 |
| P1 | 文件占用辅助进程丢失部分结果 | 明确完整/部分/取消/失败 |
| P1 | 更新程序提前退出被视作健康 | 增加真实就绪检查 |
| P1 | IFEO 归属宽松字符串匹配 | 精确核对安装身份和命令 |
| P1 | 导入数据库缺少完整资源限制 | 大小、空间、完整性校验 |
| P2 | MCP 异常隔离与连接生命周期不足 | 请求取消、超时、健康恢复 |

相关位置：`Redaction.cs:172-197`、`WindowsStartupStore.cs:169`、`CliRunner.cs:474`、`WindowsProcessActionService.cs:577-582`、`UpdateVerifier.cs:279`、`TaskManagerReplacement.cs:130-143,200-213`。

分区审查补充的脱敏触发样例（待补回归测试）：

- `RedactUrl` 在 URL 没有 `/`、`?`、`#` 时直接返回原 token，`https://user:pass@host` 不会遮蔽密码。
- 整段带引号的敏感参数（如 `"--password=secret"`）在识别引号前不进入赋值分支；`--password -secret` 的值以 `-` 开头时未脱敏；`RedactConnectionString` 只按分号切分，对引号/转义形式需要结构化解析。
- 这些脱敏结果会进入日志、`.wtrace` 生命周期、CLI 输出，必须覆盖带无路径 URL、引号字符串、负号开头值、混合连接串的测试。脱敏规则应优先采用字段级白名单和解析器，不依赖简单 token 前缀判断。

独立复核已排除 `TaskManagerReplacement.Enable` 提权分支绕过自检的说法：该方法内部仍调用 `EvaluateEnable` 检查目录、签名和冲突。

## 13. 测试与性能门禁体系

### 13.1 测量边界修正

`ShellPage.cs:342-362` 的 `UiTickMs` 只覆盖 `ShellPage.Build`；`RefreshMs` 在 `SnapshotUiRefreshed` 调用前已停止，部分性能页更新未纳入。用户体验链路为：快照发布 → 通知等待 → Dispatcher 排队 → 刷新投影 → 组件更新 → 布局 → 文本排版 → 绘制 → GPU 提交 → Present。

建议阶段指标：`SourceRead`、`SourceQueueLag`、`SampleToPublish`、`PublishToUi`、`UiProjection`、`UiBuild`、`UiLayout`、`UiPaint`、`FramePresent`、`InputToPresent`、`DataAgeAtPresent`、`AllocationPerRefresh`、`GcPause`。最能反映体验的是 `InputToPresent`、`DataAgeAtPresent` 和完整帧间隔。

### 13.2 现有性能测试的具体缺口

| 位置 | 问题 |
|---|---|
| `tests/WinTask.Performance/Program.cs:121` | `JumpTo` 后才计时，遗漏同步滚动处理 |
| 同文件 `:86` | 使用 `TestTextEngine`，未覆盖真实系统文字排版 |
| `tests/WinTask.Performance/HistoryProbe.cs:79` | 批量入队未验证实际丢弃和 Flush 结果 |
| 同文件 `:96` | 读取内存变化前未刷新 Process 状态 |
| `tests/WinTask.StartupProbe/Program.cs:174-201` | 探针缺失的指标可能默认为 0 |
| `scripts/SamplingStress.cs:82-103` | 多 I/O Worker 共享同一文件且异常忽略，负载可能不足 |
| `tests/WinTask.GoldenShots/Program.cs:818` | 空基线目录可能返回成功 |
| `tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs:9727` | 查询延迟 80 ms，却允许切页 <100 ms，无法可靠区分同步等待 |
| 同文件 `:9474` | 窗口契约测试未断言实际尺寸 |
| 同文件 `:1516-1545` | Palette 性能测试对同一 query 循环 20 次、无预热/计数断言，阈值 100 ms；无法确认真实输入→查询→渲染成本和缓存命中情况 |
| 同文件 `:888-932,1961-1976,2029-2040` | 更新安装测试直接调用接口或点开弹窗后绕过真实确认按钮；“取消下载”只断言文案；无下载失败/启动失败/取消路径 |
| 同文件 `:3761-3784,4574-4621` | 多处直接写 `Snapshot.Value`/`History` 后递增 `SettingsRevision`，绕过真实采样租约和刷新订阅；结构构建计数成测试实现耦合 |
| 同文件 `:378-469` | 热图仅采样单像素并硬编码零值 RGB；无低/中/高强度阈值和不可用状态验证 |
| 同文件 `:2371-2424,294-348,5563-5607` | 参考线/悬停/动画大量依赖像素均值、固定延迟和固定区域像素差；异步时序和抗锯齿变化会产生误报/漏报 |
| 同文件多处 | `Loc.Use` 在测试中切换语言未统一恢复，菜单/固定 CSS 文本断言跨越状态；需 try/finally 与计算样式或行为断言 |
| 同文件 `:6992,7028-7055` | 托盘测试把深色主题与高负载绑定，并要求和主体像素零差异；无法隔离档位和主题 |
| 同文件 `:9474-9482` | 窗口选项未被断言，`CreateWindow` 忽略 `WindowOptions` 也可能通过 |
| 同文件 `:9241-9242,11495` | 拖动整帧像素差仅为表头移动就满足；排序只断言 `Sort.Key` 不验证行顺序 |
| 同文件 `:9901-9904` | 导出导入测试真实创建并删除 `%TEMP%` 文件，且 finally 失败会污染环境；应使用隔离/虚拟文件系统或安全清理 |
| Windows 集成测试 | `WindowsAdapterIntegrationTests.cs:264,274-284` 只取前 24 个 svchost 并硬编码中/英文名称，失败直接 continue；`:679-692` 空客户集合 foreach 无断言；`WindowsSecurityAndUpdateTests.cs:324-343` 非提权直接 return 以及只断言 Count ≥ 0；`WindowsFileTrustAndPackageTests.cs:142` `uint >= 0u` 恒真、ResourceManifest 缺 `xmlns:uap` 负例未执行 |
| 架构/文档门禁 | `RepoGuard.cs:110-192` 不解析插值/原始插值字符串内的危险调用；`ArchitectureGuardTests` 文档守卫在本次新增文档验证中出现基线失败：`docs/README.md` 旧摘要含 `75/75`，`Entry_documents_do_not_embed_hardcoded_test_counts` 报错（与本文档新增项无关）；后续收口需去除入口文档硬编码测试数 |
| 文档引入自检 | 本次仅验证 Markdown 本地链接、代码围栏和新索引；未运行全量测试、AOT 与性能门禁，详见 §0/§2.3 |

每个新门禁应加入能触发失败的负对照。例如验证后台查询不阻塞 UI 时，以可控完成信号阻塞数据源，在数据源返回前断言页面切换已完成。

### 13.3 本地化、截图和原型/工具的独立发现（不混入正式运行时结论）

- **本地化数据污染**：`Loc.Apply` 不仅处理静态文案，也会翻译模板捕获值和数据字段；进程/服务名恰好为 `设置`、`系统`、`内存` 时英文模式可能被改写；`en.txt` 存在重复键（如 `发现新版本`、`退出应用`、`MCP只读接口`、`匹配方式`、`退出时` 等，后写覆盖前项）。需静态文案与数据值分离，加重复键唯一性断言和英文自绘文本扫描。
- **截图门禁有效性**：`--check-english` 只扫描叶子 DOM 文本与少数 aria/title/placeholder，跳过 `wt-proc-name`、图标层和 `DrawingSurface` 直接绘制文本；默认黄金图是中文，`CompareGolden` 空基线目录返回 0，`ComparePng` 不拒绝全白/单色/全透明图；CI 仅跑 `--check-english`，当前未见黄金图 `--check` 门禁（见 `.github/workflows/ci.yml` 与 `tests/WinTask.GoldenShots/Program.cs:436-476,810-900`）。门禁应验证非空基线、固定截图集、像素内容和英文绘制文本。
- **独立原型（仅记录，不影响正式 C# 运行时结论）**：`prototype/app.js` 的详情不随 tick 刷新、每拍重建表格/性能 DOM、通用数据表头对齐与详情 Sheet 操作后滚动复位；`assets/branding/generate_icons.py` 生成资产集合与仓库中存在尺寸不一致且 Chrome 调用无超时。原型/脚本问题应单独冻结或删除，不纳入正式程序性能预算。
- **静态审计登记**：§3.5、§4.5–4.8、§5.5、§10.6–10.8、§11.5–11.6、§13.2–13.3 的分区审查发现未全部由主代理动态复现；实施时逐项先写可失败的回归用例，并标定优先级与参数。

## 14. 分阶段实施任务清单

以下为建议顺序，任务可独立验证。状态：`[ ]` 待办，`[~]` 进行中，`[x]` 已完成，`[!]` 阻断。

### 阶段 A：建立可信性能基线

| 编号 | 任务 | 验收条件 |
|---|---|---|
| A01 | 修正启动探针缺测与退出判断 | 缺数据明确失败 |
| A02 | 修正滚动和键盘计时边界 | 含输入处理及实际帧更新 |
| A03 | 修正历史性能数据集生成 | 入库数量、丢弃、失败可验证 |
| A04 | 增加完整采样和 UI 阶段计量 | 各阶段独立可归因 |
| A05 | 建立内存与资源基线 | 工作集、GC、纹理、句柄、线程可观测 |
| A06 | 补齐黄金截图和关键测试空转问题 | 坏输入可触发失败 |

### 阶段 B：关键正确性与安全修复

| 编号 | 任务 | 验收条件 |
|---|---|---|
| B01 | 修复 IPv6 TCP 原生布局 | 原生样本与系统结果一致 |
| B02 | 修复 Restart Manager 布局 | 连续多记录解析正确 |
| B03 | 修复签名者信息读取 | 布局及真实签名文件验证 |
| B04 | 修复优先级类别与回滚 | 与实际系统类别一致 |
| B05 | 统一进程组选择 | 选择数等于实际成员 |
| B06 | 统一父子生命期校验 | PID 复用不产生错误关系 |
| B07 | 消除跨快照行视图持有 | 菜单跨多次刷新仍指向正确身份 |
| B08 | 统一规则、命令和回滚 | 策略、保护、确认和审计一致 |
| B09 | 修复历史删除顺序 | 积压写入后已删数据不复活 |
| B10 | 修复导出范围和敏感字段 | 范围外记录和限制字段检查通过 |
| B11 | 统一创建时间/身份校验与高级进程操作保护 | key 时间为 0、查询失败、PID 复用均拒绝；自身与受保护目标不能经高级操作修改 |
| B12 | 修复服务、启动项、更新和 IFEO 边界 | 受保护检查一致；启动项操作按受信容器校验；管道不死锁；失败分类准确；更新失败可回滚；IFEO 精确归属 |
| B13 | 修复文件占用、等待链、托盘与浮层资源路径 | 完整/部分/取消状态传播；辅助进程退出；等待链核验身份与超时；回调异常不终止进程；HRGN/GDI 正确释放 |
| B14 | 修复保留期活跃生命周期、关注集合竞争和系统时间回拨 | 活跃进程身份字段保留；关注列表无并发异常；时间回拨不阻断记录 |
| B15 | 修复模型/指标/格式化/设置归一化的未知与边界 | 缺测≠0/Normal；损坏配置安全归一化；单位边界一致 |
| B16 | 修复 CLI 只读路径、脱敏、启动项 ID、命令确认与审计 | 查询不改库；所有输出一致脱敏；公开 DTO 无路径；nonce 一次性签发/消费且审计记录真实执行通道 |

### 阶段 C：采样与快照重构

| 编号 | 任务 | 验收条件 |
|---|---|---|
| C01 | 单源绝对时间预算 | 同步前缀计入预算 |
| C02 | 超时源隔离与恢复 | 阻塞源不持续拖慢其他来源 |
| C03 | 修复补发调度窗口 | 迟到结果不漏发、不死循环 |
| C04 | 原始缓冲所有权 | 在途批次不可被新采样覆盖 |
| C05 | 分离 UI 和历史通知 | UI 通知严格有界 |
| C06 | 共享基础快照 | 取消常规无条件整表复制 |
| C07 | 辅助源独立数据块 | 补发只更新相关指标 |
| C08 | PID 与来源代次绑定 | 旧指标不归属新进程 |
| C09 | 清理旧引用和峰值容量 | 峰值回落后及时释放 |
| C10 | 统一取消与关闭顺序 | 线程、租约、在途任务正确收尾 |
| C11 | WorkUnit 只使用当前拍新鲜映射 | 过期/在途映射回退宿主身份，不误归属 |
| C12 | 补齐采样、覆盖、发布与健康计量 | 各阶段成本与来源背压可归因，不误计/漏计 |
| C13 | 绑定 UI 仅接收最新快照通知并隔离慢消费者 | UI 待处理通知有界；历史按采样有序消费；不共享完整快照长期引用 |

### 阶段 D：数据源真实性

| 编号 | 任务 | 验收条件 |
|---|---|---|
| D01 | ETW 事件版本与时间戳 | 按版本和实际事件定义解析 |
| D02 | ETW 活性与恢复 | 消费退出后返回正确状态 |
| D03 | GPU 活动设备与就绪状态 | 缺测不显示真实 0 |
| D04 | CPU 频率与单核数据 | 失败可恢复、缺测不伪造 |
| D05 | 网卡重连和计数器回退 | 差分基线正确重建 |
| D06 | 统一磁盘容量来源 | 硬件和实时页面数据相符 |
| D07 | 蓝牙采集与缓存生命周期 | 非活动时停止主动刷新 |
| D08 | 服务能力、文件占用和窗口拾取 | 权限、部分结果与取消状态正确 |
| D09 | 网络枚举成功后再提交基线，计数回退重建基线，缓存线程安全 | 异常后速率不放大；回退不显示 0；并发读无异常 |
| D10 | 蓝牙异步前缀/失败分类/过期语义与电量枚举复用 | SetActive 不阻塞；异常保留旧值并告警；缓存过期可见；降低 LOH 分配 |
| D11 | CPU 频率恢复与基准优先级、SMBIOS 电压、容量来源 | 首次失败可恢复；PDH 基准可升级；缺失字段正确回退；容量与磁盘源一致 |
| D12 | GPU/WorkUnit 初始化恢复与进程过滤、信任状态分类 | 首次失败可重试；PID 0 不进入 GPU 样例；不可用与未签名区分 |
| D13 | CLI 采样接入逐进程网络并释放源对象 | `--cli processes` 网络数据具备；非托管源生命周期闭合 |

### 阶段 E：UI 极致性能

| 编号 | 任务 | 验收条件 |
|---|---|---|
| E01 | 调整前台主动 GC 策略 | 常规前台操作无主动阻塞 GC |
| E02 | 移除 UI 同步 I/O | 慢文件系统不阻塞界面 |
| E03 | 诊断和规则后台化 | UI 不执行进程全表诊断准备 |
| E04 | 稳定分组索引与动态指标分离 | 数值刷新不重写完整成员关系 |
| E05 | 优化筛选与排序 | 无相关变化时跳过重排 |
| E06 | 优化悬停冻结 | 消除二次完整排序 |
| E07 | 详情增量刷新 | 静态内容不重复构建 |
| E08 | 命令面板独立组件 | 缩小快照刷新范围 |
| E09 | 统一时间轴与绘制几何 | 不同节拍下曲线正确 |
| E10 | 管理页真实视口虚拟化 | 高窗口和高 DPI 无缺行 |
| E11 | 统一异步请求代次 | 旧结果不覆盖新状态 |
| E12 | 修复悬停、列宽、排序、导航细节 | Headless 行为验证通过 |
| E13 | 修复本地化数据污染、文本缓存失效与语言扫描 | 进程名保持原文；切换语言不命中旧文本；重复键唯一 |
| E14 | 统一模态、退出、更新和设置保存生命周期 | 模态互斥与 Esc 顺序一致；安装中退出安全；设置保存合并；模型可释放 |
| E15 | 修复无障碍标签/键盘/拖动分区行/隐藏列与图标通知 | 分组标签与可见模式一致；resizer/表头键盘可达；拖拽几何一致；图标解析及时刷新 |
| E16 | 性能页历史序列对齐、资源顺序、NPU/资源分配与死代码清理 | 缺测各序列等长；隐藏资源顺序保留；单拍无重复资源构建 |
| E17 | 修复诊断候选/预算、启动影响/GPU 缺测与诊断线程模型 | `Hung` 候选可进入；null 指标不判 Low/0%；诊断准备不占 UI tick |

### 阶段 F：历史存储与查询

| 编号 | 任务 | 验收条件 |
|---|---|---|
| F01 | 统一时间区间和覆盖判据 | 热环与数据库边界一致 |
| F02 | 真实采样区间累计 | 突发负载和短进程结果正确 |
| F03 | 修复完整分钟聚合 | 分次与整批统计一致 |
| F04 | 单写者命令序列 | 写入、删除、维护顺序确定 |
| F05 | 优化复合键查询 | 复用现有索引并有实测收益 |
| F06 | 消除诊断 601 秒窗口问题 | 满足热层条件时避免 SQLite |
| F07 | 关注进程查询提前过滤 | 低占用关注进程不被 Top-N 排除 |
| F08 | 批量趋势查询 | 请求数有固定上限 |
| F09 | 评估完整分钟统计表 | 读写成本与存储预算可接受 |
| F10 | 完善迁移与恢复 | 旧数据库可读，历史数据保留 |
| F11 | 修复保留期活跃生命周期与 `end_utc` 合并 | 超期运行进程生命周期仍在；重新出现不会保留错误结束时间 |
| F12 | 修复写入队列背压/毒批/失败状态契约 | 丢弃返回明确结果并计量；单坏批不拖累整组；当前状态与累计计数分开 |
| F13 | 修复历史查询边界：旧数据删除、PID 0、6 次 COUNT、schema 版本 | 旧数据按键可删；查询集合一致；状态与 schema 可解释 |
| F14 | 补强导入完整性/资源配额/失败语义与本地清理覆盖 | 大包/损坏包/越界包拒绝；导入导出缓存可回收；失败结果结构化 |
| F15 | 历史页查询批次收敛与关注进程下推 | 请求数固定上限；低占用关注进程可见；趋势批量读取 |
| F16 | 修复热环与持久层进程集合一致性 | 相同查询范围与选项返回一致语义，差异可解释 |

### 阶段 G：内存与长期稳定性

| 编号 | 任务 | 验收条件 |
|---|---|---|
| G01 | 元数据队列全局限制 | 持续进程变动时容量有界 |
| G02 | 图标请求与批量通知 | 不占用整个元数据工作域 |
| G03 | 隔离长阻塞工作 | 转储和窗口拾取不阻塞普通查询 |
| G04 | 修复多 Worker 关闭 | 所有等待线程退出 |
| G05 | 修复 PID、设备、包缓存淘汰 | 长时间运行后集合稳定 |
| G06 | 设置保存合并与失败处理 | 最新设置可靠落盘 |
| G07 | 原生资源统一释放与计量 | 句柄和 GDI 资源稳定 |
| G08 | NativeAOT、实机与长期压力验证 | 必要门禁全部具备实际证据 |
| G09 | 设置保存单写者、不可变快照与退出刷新 | 并发更新不丢最新值；退出等待有界写入；失败可观察 |
| G10 | 诊断/CLI/MCP/规则生命周期与资源并发压力验证 | 单实例服务不因异常退出；取消和关闭不遗留任务/句柄；审计一致 |
| G11 | 原型与图标工具范围确认、孤立产物清理 | 正式构建不含原型路径；工具输出/文档与执行方式明确或归档 |
| G12 | 文档、ADR、指标规格、验证记录收口 | 所有改动有记录、指标有口径、门禁可失败、未验证项列表完整 |

### 14.1 关键依赖与并行边界

```text
A01/A02/A03 → A04 → 所有性能与竞态验证
A05 → 内存/工作集/GC 验收
A06 → 黄金截图和负对照测试可作为后续 UI 修复的门禁

B01/B02/B03 → 原生布局与签名信息单元/系统对照测试
B04 → B08（优先级回滚依赖真实 PriorityClass）
B05/B06/B07 → B08（唯一分组/树关系/稳定目标身份）
B09 → F03/F04/F12（历史删除与维护顺序必须统一）
B10/B14 → F11/F13/F14（范围、保留期与导入完整性）
B16 ↔ F15/G10（CLI 只读、脱敏与历史范围一致）

C01 → C02 → C03 → C12
C04 → C06 → C07；C08 → C04/C06
C05/C13 → 后续 UI 与历史消费者改造

D01–D05 → D09–D12 → F01/F02 → F03/F05/F09

E01/E02/E03 可先做低风险验证
E11 → E14/E15/E16
E04 → E05/E06
E09 → E16；F01 → F05/F07/F08/F15
A05 + F03 → F09（分钟统计表必须通过空间/写入预算）

G01–G07 → G08；G09/G10 与 E14/F12 同步验收
G12 随每个阶段更新，最终与 G08 一起收口
```

### 14.2 阶段退出条件

| 阶段 | 进入条件 | 退出条件（必须全部可验证） |
|---|---|---|
| A 基线 | 固定 `db3c346` 审计记录和当前工作树状态 | 所有测量脚本能区分成功/退化/缺测；原始数据与机器信息归档；每个核心缺陷有失败回归用例 |
| B 正确性与安全 | A 基线可复现；P0 用例已最小化 | SDK/原生结构原始字节测试通过；PID 复用/身份未知路径拒绝或正确降级；选择与命令目标一致；历史删除/导出与 CLI 输出测试通过；无新增运行时依赖 |
| C 采样与快照 | A04 计量可用；原始缓冲所有权测试先行 | 常规基础快照复制减少有 A/B 证据；超时/补发/关闭无数据竞争；UI 通知合并；在途快照与慢消费者有界；无旧映射归属 |
| D 数据源 | 可控伪数据源与真实设备测试入口就绪 | 每个来源的“Fresh/Late/Stale/Unavailable/Recovered”矩阵通过；真实 Windows 对照与 Win10/Win11 结果记录；缺测不显示真实 0 |
| E UI 性能 | 真实视口/DPI/渲染模式夹具可用；UI 等价断言具备 | 前台无主动阻塞 GC；UI 无同步文件 I/O；投影/绘制/文本/悬停/拖拽/无障碍/本地化回归通过；性能与内存达到目标或有书面接受依据 |
| F 历史 | 写入/保留/删除测试可注入故障与慢盘；数据格式决策已记录 | 聚合与原始统计在完整/分次/缺测/回拨边界一致；删除顺序确定；查询在真实 SQLite 与目标磁盘上达到预算；导入导出安全；旧库迁移可恢复 |
| G 收口 | 所有前述阶段均有对应验证记录 | 全量门禁、格式、漏洞审计、AOT、真实 D3D11/DPI、Win10/Win11、长期运行结果可复核；文档/ADR/验证记录齐全；未验证项明确 |

任何阶段不得用“测试通过但未覆盖目标场景”作为退出证据；所有新门禁应至少运行一次已知坏输入证明其能够失败。

## 15. 验收标准、测试矩阵与实施要求

保留项目硬目标，并增加更严格的目标（进阶目标需依据真实基线确认可行性）：

| 指标 | 硬目标 | 建议进阶目标 |
|---|---:|---:|
| 冷启动 | ≤400 ms | ≤300 ms |
| 热启动 | ≤150 ms | ≤100 ms |
| 页面切换 | ≤50 ms | ≤25 ms |
| 1000 行滚动 P95 | ≤16.7 ms | ≤8.33 ms |
| 1000 行排序 | ≤100 ms | ≤10 ms |
| 选中与键盘响应 | ≤16 ms | ≤8 ms |
| UI 刷新工作 P95 | ≤4 ms | ≤2 ms |
| 空闲 CPU | ≤0.2% 单核 | ≤0.1% 单核 |
| 空闲工作集 | ≤80 MB | ≤60 MB |
| 前台主动完整 GC | 0（建议） | 0 |
| 正常采样队列丢弃 | 0 | 0 |
| 长期内存增长 | 无持续增长 | 缓存稳定后平稳 |
| 同机回退 | 不超过 10% | 不超过 5% |

测试矩阵：100/300/1000/3000/5000 进程；频繁启动退出与 PID 复用；复杂进程树；连续滚动、跳转、排序、搜索、悬停冻结；列宽拖动与换位；详情和命令面板；CPU 逻辑核心、GPU 多引擎、磁盘、网络；10 分钟/1 小时/24 小时/7 天历史；超时、迟到、失败、积压、磁盘不足；暂停恢复、时间回拨、睡眠唤醒；启动、关闭、最小化、托盘恢复；100%/150%/200% DPI；软件渲染与实际 D3D11；Windows 10 22H2 与 Windows 11；Release 与 NativeAOT 真实产物。

测量方法：固定硬件、输入、版本与参数；先验证行为与数值等价；预热一次、正式至少五次；交替执行基线与候选；记录足够原始帧；报告 P50/P95/P99/最大值；对照 CPU、内存、GC、线程、数据年龄和画面延迟；性能回归单变量复查；保留负对照。

### 15.1 建议验证命令与证据归档

按项目既有门禁，每个阶段至少运行与改动面相关的完整门禁；性能/内存结论必须来自当前源码的新产物，不能引用旧 `bin/obj`、历史报告或旧黄金基线：

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english
dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/<tag>.json
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/<tag>
```

补充要求：

- 黄金截图比较必须使用显式本地基线和非空固定集合；空目录、全白/透明图或基线缺项不能判通过；结果和差异记录写入验证记录。
- 性能实验原始输出、数据集生成参数、机器信息、运行次数、P50/P95/P99、最大值、分配、GC、工作集、线程与句柄数据归档到 `artifacts/` 或项目允许的本地记录，不入库。
- 每个缺陷修复需附“修复前失败、修复后通过”的同一测试证据；涉及 Windows 原生布局/行为时，加入原始字节样本与实机对照。
- 功能等价验证先于性能比较；单变量改动后同机交替 A/B；如指标退化超出阈值或解释不清，回退并重查假设。
- `Entry_documents_do_not_embed_hardcoded_test_counts` 等既有门禁失败若存在，应在文档变更收口时先消除既有违规，再运行完整架构守卫，不以放宽/跳过守卫代替处理。

## 16. 暂不推荐的方案

| 方案 | 依据 |
|---|---|
| 全面改写 C++ 或 Rust | 主要问题在算法、生命周期、等待和数据搬运 |
| 更换 AwAUI | 应用层仍有大量优化空间 |
| 更换 SQLite | 现有数据库已展示显著 SQL 优化收益 |
| 全面改为非托管内存 | 需先证明托管堆是主要瓶颈并承担生命周期复杂度 |
| 全项目 SIMD 化 | 主要成本在数据关联、查询与界面准备 |
| 每个模块增加永久线程 | 增加驻留资源和调度成本 |
| 全面无锁化 | 部分现有锁承担所有权保护，需先测竞争 |
| 缓存全部计算结果 | 增加内存和失效维护成本 |
| 频繁主动 GC 压工作集 | 对交互尾延迟有风险 |
| 普遍降低采样频率 | 增加数据年龄，损害任务管理器体验 |
| 所有时段永久建立额外分钟统计表 | 高频进程轮换实验中额外空间达 +51.7% |

## 17. 风险、回滚策略与实施入口

主要风险与应对：

- **快照所有权改造影响界面生命周期**：先补等价与租约测试，按步骤小范围引入。
- **执行器队列满、饥饿或死锁**：领域隔离、有界队列、明确拒绝/合并策略、取消和关闭测试，禁止队列内同步等待同队列。
- **历史格式与删除顺序迁移**：先在临时数据库演练，保留旧数据可读与迁移回退。
- **性能优化改变视觉效果或数据新鲜度**：先做行为等价和值断言，更新黄金基线前人工审查。
- **激进架构变化收益不足**：每一步以同机 A/B 证明收益后推进；不达标保留低风险方案。

回滚原则：按任务/阶段独立提交并确保可单独回退；正确性/安全修复不得回退到数据丢失、假成功、假 0 或共享可变源；历史格式变更必须有迁移/恢复步骤；不删除用户数据或现有 `.wtrace`。原生布局/权限校验修复不得降级为宽松匹配；UI 优化不得以删除可访问性、自绘文本扫描或隐藏缺测为代价。

补充风险：

- **原生结构与平台差异**：按 SDK 对齐（IPv6/Restart Manager/WinTrust）后仍须用 32/64 位与 Win10/Win11 实机样本复核，禁止仅靠 `sizeof` 或单一机器通过。
- **诊断与 CLI/MCP 行为变化**：改为后台/只读/严格脱敏后，需同步兼容 CLI JSON 字段与 MCP 调用者；公开 DTO 变更按项目 API/兼容约束处理。
- **历史迁移与清理**：alter schema、统一写入器、聚合重算必须先在临时库演练并保留旧数据可读；失败只回退本轮 DB 变更，不覆盖用户原始数据库。
- **本地化/截图门禁**：严格数据字段不翻译、非空截图基线会增加既有测试维护成本，需逐张人工确认合法差异，禁盲改基线。

实施顺序入口：

```text
建立可信性能基线（A）
      ↓
Windows 原生数据与进程身份修复（B）
      ↓
命令安全和历史数据保护（B/F）
      ↓
消除 UI 阻塞和前台主动 GC（E）
      ↓
采样调度与快照所有权重构（C）
      ↓
稳定身份索引与增量视图（E/C）
      ↓
真实时间语义与 SQLite 查询优化（F）
      ↓
缓存、线程和内存收敛（G）
      ↓
NativeAOT、实机和长期压力验收（G）
```

## 18. 变更记录

| 版本 | 日期 | 说明 |
|---|---|---|
| v1.0 | 2026-12-27 | 初版：基于 `db3c346` 的独立全量重审总结 P0/P1/P2 缺陷、实验数据、目标架构、A–G 分阶段任务、验收矩阵与回滚约束；方案未实施 |
| v1.1 | 2026-12-27 | 依据 17 个分区审查记录补全：增加领域指标/设置、Windows 身份/服务/启动/更新/文件占用/托盘/等待链/蓝牙/频率等发现，历史保留期/背压/导入边界，诊断/CLI/MCP/确认审计，UI 本地化/无障碍/设置生命周期与测试可靠性缺口；补充 B11–B16、C11–C13、D09–D13、E13–E17、F11–F16、G09–G12 任务、依赖与阶段退出条件、验证命令和风险项；新增条目按“分区审查待复验”标注 |
