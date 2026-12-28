# WinTask 指标口径实现级规格

**每个数字的定义、公式、数据源、采样窗口、缺失状态与展示规则**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.27（2026-12-27，GPU 进程显存归属契约：按 `(pid, luid)` 去重（同一适配器重复实例取最大值），不同 LUID 适配器之和为进程专用/共享显存，见验证记录 §61）；v1.26（2026-12-27，CPU 当前速度改取 PDH `Processor Information(_Total)` 的 `Processor Frequency × % Processor Performance ÷ 100`（与 Windows 任务管理器“速度”同源；逐核仍按 `group,cpu` 实例独立计算；详情字段改“当前频率 / 基准频率”）；内存组合条改为 使用中/已修改/备用/空闲 四个互斥段，新增 Modified/Standby/Free 指标（`SystemMemoryListInformation`），硬件保留保留在硬件字段不计入条内；见验证记录 §58）；v1.25（2026-12-27，System Idle Process 处理：PID 0 为内核空闲统计而非进程，`Cpu.ProcessCount`/展示进程计数/进程列表/历史/CLI/MCP 排除 PID 0；原始 `ProcessSnapshot` 保留 PID 0 行；空闲由 `100 − CPU 总利用率` 与性能图体现）；v1.24（2026-12-27，32 位进程识别与标识（ADR-0060）：优先 `IsWow64Process2`，句柄不可用回退真实映像 PE `Machine`/CLR `CorFlags`（IL-only AnyCPU 不猜测）；分组行按主程序/主进程位数标识、子行各自；名称列/详情统一 `32 位` 描边徽章）；v1.23（2026-12-27，指标准确性 M-01～M-06：GPU 整卡利用率按物理引擎跨进程求和后再取最忙引擎（LUID + `phys` + `eng` 身份，`engtype` 仅显示标签，每进程保持最忙单实例语义）；CPU 当前频率统一快照源（约 700 ms PDH，`max(3 × 700 ms, 2.5 s)` 新鲜度，过期/失败回退 `CallNtPowerInformation`，基准频率注册表→PDH→`MaxMhz` 解析一次）；磁盘百分比模式保留实际吞吐（表头仍为最忙磁盘活动时间）；网络全双工与多适配器容量说明；Wi-Fi 信号/共享显存/NVMe 仅实现（ATA SMART 未实现）注记；CPU 标准 % 明确按 `UserTime + KernelTime` 时间差；M-05 NPU 待 Win11 实机）；v1.22（2026-12-27，网络页 Wi-Fi 字段按 `IsWireless`/`HasWirelessStatus` 显隐、`FormatNetworkByteRate` 1000 进制字节速率副行、IPv6 单行显示、GPU/无线/电池/蓝牙性能资源可用性显隐；ADR-0055）；v1.21（2026-12-27，蓝牙仅开启显示与 PnP 电量，ADR-0054）；v1.19（2026-12-26，Wi-Fi 连接类型改由 Native Wifi API 读取当前连接 `dot11PhyType` 映射为 `802.11ac`/`802.11ax`/`802.11n` 等（失败/未连接回退 `Wi-Fi (802.11)`）；采样循环改为固定 1 s 截止时刻（扣除单拍采样耗时，超时立即重同步），采样线程优先级 Normal；性能页正常运行时间在实时模式下按快照时间戳外推到绘制时刻，避免高负载下秒数跳跃与滞后）；v1.18（2026-12-26，GPU 硬件保留显存对齐（ADR-0051）：驱动报告总量 `HardwareInformation.qwMemorySize` 按 128 MiB 物理颗粒向上对齐为标称容量后减 DXGI `DedicatedVideoMemory`；NVIDIA 8151→8192 MiB 得 293 MB，AMD 512 MiB 保持 26.2 MB）；v1.17（2026-12-26，分组边界补强（ADR-0050）：系统宿主边界要求 Windows 路径、清单未知时同包族多 AUMID 推断多应用包、强身份根优先用户会话（可见窗口仍最优先）、可见窗口单行归入应用、工具/owner/零尺寸窗口过滤且保留最小化窗口）；v1.16（2026-12-26，任务管理器对齐：系统内存“已缓存”改为 `Modified + ModifiedNoWrite + Standby（全部优先级）`（`SystemMemoryListInformation`，失败回退 `GetPerformanceInfo.SystemCache`）；“已压缩”读取 `Memory Compression` 进程工作集，无可压缩进程时为真实 0 MB；磁盘活动时间改为 `100 − % Idle Time`（不再用会随并发请求漂移的 `% Disk Time`）；磁盘容量取物理设备长度 `IOCTL_DISK_GET_DRIVE_GEOMETRY_EX`（回退卷总和）；类型按介质 SSD/HDD；页面文件解析 `ExistingPageFiles` 及无盘符 `PagingFiles`）；v1.15（2026-12-26，统一进程分组规则（ADR-0050）——身份优先级 Work Unit > 包/AUMID > 校验进程树 > 规范化完整路径+会话兜底；包/显式 AUMID 键统一为 `pkg:`/`aumid:`，Work Unit 由 PDH `Host Process ID`/`App Owner Process ID` 配对并校验存活 owner/冲突回退，关键进程 `IsProcessCritical` 入列；组模型每快照构建一次并复用投影，内部键与显示字段分离、折叠状态按行键迁移；分区按真实窗口/关键进程/系统路径/包用户应用/第三方路径判定）；v1.14（2026-12-26，打包应用窗口归属与包身份聚合（ADR-0048）：简化窗口归属由 ApplicationFrameWindow 子 CoreWindow PID 决定并排除 DWM cloaked 窗口；单应用包 `pfn:`/多应用包 `aumid:` 分组、包根优先级、纯文本显示名与 PNG Logo 回退，汇总/N/A/排序不变）；v1.13（2026-12-25，进程表分区折叠与全单元格资源色热图：分区标题可折叠并显示条目数+汇总值，搜索自动展开；CPU/CPU 工具/内存/磁盘/网络/GPU 所有资源单元格按四档阈值着色并采用对应资源主图色系；此前 v1.12：正常运行时间 `d:hh:mm:ss`；v1.11：0.4-016/ADR-0045 GPU 温度/核心与显存时钟改由 D3DKMT 性能数据采集；引擎名称规范化与序号排序；专用显存总量 = DXGI 专用 + 硬件保留（`qwMemorySize − DXGI DedicatedVideoMemory`）；DirectX 版本含 Feature Level；物理位置解析 PCI 总线/设备/功能；GPU 总内存与紧凑 `used/total` 显示；移除硬件详情 Sheet 口径；v1.10：每逻辑处理器实时频率公式（PDH `Processor Frequency × % Processor Performance / 100` 后台刷新、首拍回退总体平均）与速度/统计逐拍刷新、内存 `GetPerformanceInfo` 500 ms TTL 口径；v1.9：ETW IPv6、网络物理链路容量、统计栏不截断） |
| 产品 | WinTask（开发期统一名称；对外公开品牌待商业化前再评估） |
| 适用范围 | 0.1.0 全部指标；0.2.0/0.3.0 新增指标在本文件追加章节 |
| 关联文档 | `docs/wintask-architecture-design.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-task-list.md`、`docs/wintask-test-performance-plan.md` |
| 原则 | 标准口径默认；可解释、可对照、可验证；不可用不显示 0；估算必须标注 |

---

## 0. 通用规则

### 0.1 时间与采样

- 单调时钟（`QueryPerformanceCounter`/`QueryUnbiasedInterruptTime` 校验）；墙上时钟仅用于展示/历史索引。
- 前台采样间隔 1 s（0.2.0 起可配 **0.5/1/2/5 s**，默认 1 s）；后台/最小化 5 s；暂停刷新时保留最后快照并标记 `Stale`。前台定义为**窗口可见且未最小化**（被其他窗口遮挡或未激活仍按实时节拍采集与刷新，不降为后台）；仅最小化或隐藏到托盘进入后台间隔；从最小化/托盘恢复或切换间隔时立即唤醒采样循环并重排下一拍。
- 采样调度为固定截止时刻（ADR-0052）：下一拍在 `上一拍开始 + 间隔` 边界启动，自动扣除本拍采样耗时；单拍超过间隔时跳过错拍并重同步相位，不补拍、不追帧；每拍动态源使用常驻 worker（单飞邮箱、触发合并），源预算 `min(interval × 40%, 300 ms)`、发布截止 `min(interval × 50%, 400 ms)`；到截止用各源最新槽发布，迟到结果仅在 50 ms 合并窗口内补发一次；采样与源 worker 使用 Normal 优先级。
- 首个样本无前值：速率/百分比类显示 `—`（N/A），不显示 0。
- 源级时间与新鲜度（ADR-0052）：进程 CPU/磁盘与网络速率按源实际单调时间差计算（不再用协调器名义间隔）；超时、失败、暂停恢复与恢复首拍重置该源基线，首有效样本速率保持 N/A；每源默认 `StaleAfter = max(2 × expectedInterval, 2.5 s)`、`UnavailableAfter = max(4 × expectedInterval, 10 s)`；`Fresh` 表示本拍成功完成，`Stale` 表示保留上次真实值但本拍未完成/超过 StaleAfter，超过 UnavailableAfter 返回 N/A/`—`。源状态作为 `SourceSnapshotState` 侧挂元数据（不进入 CLI/MCP/历史 JSON）。
- 过期阈值：`now - sampleTimestamp > max(2 × interval, 2.5 s)` 标 `Stale`；仅在底部状态栏显示警示色 `数据过期` 并保留最后更新时间（状态栏实时指示器的 tooltip/aria 给出每源新鲜度与年龄，ADR-0035/0052），不显示进程页横幅、不改变旧值/行样式；暂停状态不计为 Stale；新快照到达自动清除；旧值只读展示、不伪造新值。
- 图表窗口默认 60 s；横轴右端为当前；缺测/源陈旧或不可用的拍留空，不插值、不复制上一拍冒充新值；恢复后自然接续。
- 蓝牙只读指标（§6.4）仅在性能页可见时按 TTL 2 s 刷新（`StaleAfter` 5 s、`UnavailableAfter` 10 s），不参与每拍快照 worker 集合。

### 0.2 指标状态

| 状态 | 含义 | UI 表现 |
|---|---|---|
| `Valid` | 标准口径，数据完整 | 正常数值 |
| `Estimated` | 由近似公式/回退源得出 | 数值 + 估算标记/tooltip |
| `Partial` | 部分源缺失（如部分 GPU 引擎） | 数值 + 部分标记 |
| `Stale` | 超过过期阈值 | 仅底部状态栏显示警示色 `数据过期` + 最后更新时间；旧值只读、不置灰行、不显示页面横幅 |
| `Unavailable` | 不支持/无权限/源失败 | `—` / N/A；不显示 0 |

### 0.3 单位、精度、排序、区域

- 容量：1024 进制（KB/MB/GB/TB），与 Windows 一致；显示单位按当前区域格式。
- 网络速率：1000 进制（bps/Kbps/Mbps/Gbps）。
- 百分比：1 位小数；内存/磁盘速率自适应单位；延迟 ms（1 位小数）；温度 °C（整数）。
- 资源显示模式（实际值 / 百分比）：百分比模式仅对内存与网络列启用（内存 = Private Working Set ÷ 物理总内存 × 100；网络 = 进程吞吐 ÷ 有效链路容量 × 100）；**磁盘列始终显示实际读+写吞吐（B/s）**，不因百分比模式改为百分比——磁盘没有稳定容量分母，单元格百分比与表头活动时间百分比不是同一物理量（见 §3.1/§3.2）；表头汇总口径不随单元格显示模式变化。
- 进程内存（0.2.0 起与 Windows 任务管理器一致）：始终以 **MB** 显示，1 位小数并按当前区域加千位分隔（如 `1,546.2 MB`）；系统内存 1 位小数 GB。
- GPU/PDH 就绪语义（ADR-0033）：PDH `GPU Engine` 必须在至少两次 `PdhCollectQueryData` 后读到有效样本（`CStatus == 0` 且有限值）才置 `GpuBatch.IsReady=true`；预热期或计数器不可用返回 `IsReady=false` 与空进程样本，进程 GPU 利用率/引擎/显存显示 `—`（不写 0）；就绪后映射中缺失的进程才是合法 0。CLI `performance` 在两拍后最多等待 3 秒直到磁盘活动率与 GPU 利用率就绪，超时仍保留 N/A。
- 进程状态标志（ADR-0033/0035/0060）：`状态` 列优先级 `已挂起 > 无响应 > 效率模式 > 正在运行`；`已挂起` 来自 NT 线程状态，`无响应` 来自 `IsHungAppWindow`（拥有可见顶层窗口的进程），`效率模式` 来自 `GetProcessInformation(ProcessPowerThrottling)`（Windows 10 回退 `NtQueryInformationProcess(ProcessPowerThrottlingState=77)`），`受保护` 来自 `GetProcessInformation(ProcessProtectionLevelInfo=7)`，`32 位` 优先来自 `IsWow64Process2`（`processMachine` 为 `IMAGE_FILE_MACHINE_I386=0x014c` 或 `ARMNT=0x01c4`）；句柄不可用/失败时对已解析真实映像回退读取 PE `Machine` 与 CLR `CorFlags`（I386/ARMNT 且 native 或 `32BITREQUIRED`/`32BITPREFERRED` 为 32 位，AMD64/ARM64/IA64 为非 32 位，IL-only AnyCPU 或路径不可得视为未知不标）；后台有界缓存刷新，命令成功后乐观回读并在 TTL 后由系统状态校正；无权限/未知不伪造为真。32 位标识在进程表名称列以统一 `32 位` 描边徽章显示、无障碍标签/悬停/详情同步；分组行按主程序/主进程位数标识，子行保留各自位数。
- 进程分组/分区（0.2.0 起，ADR-0032/0037/0048/0050）：
  - 身份优先级：`Work Unit 归属 > MSIX 包身份（PFN/AUMID） > 显式 AUMID > 校验后的进程树 > 规范化完整 exe 路径（+会话）兜底`。内部键统一为 `pkg:<PackageFamilyName>`、`aumid:<AUMID>`（多应用包或显式 AUMID）、`exe:<session>:<normalizedPath>`（规范化完整路径）与 `proc:<session>:<pid>:<creation>`（缺失路径安全单例）；内部键只用于折叠/选择/迁移，绝不进入显示字段或详情“分组”。
  - Work Unit：`PdhWorkUnitSource` 并行读取 PDH `\Work Unit(*)\Host Process ID` 与 `\Work Unit(*)\App Owner Process ID`，仅接受合法整数、host≠owner、唯一 host→owner（冲突/无效/自环实例忽略）；宿主与 owner 在当前快照均存活时 host 采用 owner 的最终身份键（`WorkUnitOwner`，owner 继续按包/显式 AUMID/路径/上游 Work Unit 解析，最多 8 跳且拒绝环），owner 退出/缺失/无效时回退宿主自身包/路径。`WorkUnitOwnerPid` 仅作诊断，不作为永久组键；源失败经预算/健康退避降级，不阻塞快照、不伪造 0。
  - 包身份（ADR-0048/0050）：单应用包 `pkg:`、多应用包 `aumid:`、仅显式 AUMID 的未打包应用 `aumid:`；AppxManifest 清单成功解析时其可见应用数为权威依据；清单不可用且未显式标记多应用时，同一快照内同包族出现 ≥2 个不同 AUMID 才推断为多应用包并按 `aumid:` 拆分（仅观察到一个 AUMID 时保守 `pkg:`）。系统宿主边界要求宿主名单命中且路径位于 Windows 目录下（路径缺失时保守按名单；Windows 目录外同名程序按普通程序处理），系统宿主不因包身份并入用户应用；打包父进程仅接纳包目录内普通后代；根原因 `MainWindow`/`GroupRoot`，其余成员 `PackageIdentity`/`AppUserModelId`/`WorkUnitOwner` 或同键 `SameExecutable`。
  - 受控进程树：有效父子链要求父存在、非自环、父创建时间不晚于子；Explorer 与系统宿主为边界；拥有真实可见窗口的根作为应用入口，同身份多根合并；强身份组根选择顺序为可见窗口 → 非 Session 0 用户会话（双方均无窗口时同样适用）→ 创建时间更早 → PID 更小；强身份后代不被父树吞并；普通后代跟随树根（`ChildProcess`/`SameExecutable`）；无窗口无强身份的独立后台树独立成组、不按 exe 名或相同路径全局合并（≥2 成员折叠，单成员平铺）；每个进程在任一模式只出现一次，结果不依赖行顺序、搜索、排序、折叠、分区或语言。
  - 可见窗口：DWM cloaked 排除；`ApplicationFrameWindow` 归属直接子 `Windows.UI.Core.CoreWindow` PID；`WS_EX_TOOLWINDOW` 且无 `WS_EX_APPWINDOW` 的工具窗口、无 `WS_EX_APPWINDOW` 且存在 owner 的附属窗口、非最小化且宽/高 ≤0 的零尺寸窗口不计为可见应用窗口；最小化窗口保留，`GetWindowRect` 失败时保守保留；快照可见窗口扫描与“切换窗口”查找共用同一过滤。
  - 组构建与缓存：`ProcessGroupingModel` 每份快照/分组模式只构建一次，搜索/排序/折叠/分区/语言只做投影；元数据或 Work Unit 到达导致组键变化时按 `ProcessKey` 迁移展开状态；`ExpandedGroups`/`section:*` 折叠状态在会话内保留。
  - 汇总：CPU/CPU 工具/内存/磁盘/网络/GPU 仅累加有效值（缺失不按 0；全部缺失为 N/A）；内存为成员 Private Working Set 求和；电源使用情况取组内最高档（不求和）；状态取主窗口/主程序成员；GPU 百分比跨进程求和为近似（同 GPU 可并发，合计可能 >100%）；CPU 跨进程求和亦为近似。组行 32 位标识取主程序/主进程（Primary，无效时回退 Root）的位数，主程序 32 位而含 64 位辅助进程的组显示 `32 位`，主程序 64 位带 32 位子进程的组不显示，子行各自标记。
  - 分区：应用=组内有真实可见窗口且非纯系统宿主树，或拥有真实可见窗口的单行（含带可见窗口的系统宿主单行，归入应用而非后台）；后台进程=其余进程（含无窗口打包应用、独立后台树与普通单行）；Windows 进程=无真实可见窗口且（`IsProcessCritical`、PID 0/4、核心宿主名单且位于 Windows 目录或路径缺失，或 System32/SysWOW64/WinSxS 系统路径），且不是带包身份的非系统宿主用户应用、Explorer 边界或第三方路径（路径存在时须位于 Windows 目录下）。可选统一列表只去掉“应用 / 后台进程 / Windows 进程”分区标题，不合并分组或改变归类；分区顺序固定为 应用 → 后台进程 → Windows 进程。
  - 分区折叠与汇总：三个分区标题可点击折叠/展开（`CollapsedGroups` 的 `section:apps` / `section:background` / `section:windows`），折叠时隐藏该分区全部条目，仅保留标题、条目计数与汇总值；分区标题汇总为各条目聚合值相加（CPU/CPU 工具/内存/磁盘/网络/GPU 仅累加有效值，电源取最高档）；搜索自动展开分区与匹配组。
  - 展开与搜索：组展开显示成员及归属原因（短标签：主窗口/后台主进程/同一程序/子进程/应用身份/Work Unit 归属/包身份/应用标识；详情/复制/无障碍为完整原因）；搜索匹配组名、根或主程序（如 `腾讯电脑管家`）时显示整组，否则只显示匹配成员并自动展开；成员按当前排序稳定排列。
  - 组标题/路径/图标/状态（ADR-0036/0037/0048）：取主程序 `ApplicationName` 优先、其次 `DisplayName`；普通用户会话树主程序为树根；Session 0 服务树含用户会话成员时按“非空标题 → 深度最小 → 与根 exe 名最长公共前缀 → 标题更短 → PID 更小”选主程序（如 `QQPCTray.exe → 腾讯电脑管家`），无匹配回退树根。包清单纯文本显示名与 PNG Logo 优先并保留回退；标题最终回退主程序文件基名，不取其他 helper 角色；子进程行保持自身角色。回退字形颜色使用显示派生 `IconColorKey`，不因内部组键变化而改变。
- **N/A/`—` 永远排在最后**（升序降序一致）；真实 0 与 N/A 严格区分。
- 排序稳定；每 1 s 重排；悬停/菜单打开冻结顺序。

### 0.4 数据源与权限

- 标准权限可读的源：NT 快照、CPU 周期、内存、PDH GPU/NPU/磁盘、PDH `Work Unit` 属主（Host/App Owner Process ID，失败降级回退）、进程关键标记 `IsProcessCritical`（复用查询句柄，失败按未知）、D3DKMT、SMBIOS、IP Helper、NVMe Health Log/ATA SMART 标准 IOCTL（可得时）、电池 IOCTL。
- 需要管理员/可选：ETW 每进程网络、ETW 进程生命周期、跨用户句柄/模块/WCT、服务/启动项写操作；磁盘 SMART 在设备/权限不支持时显示 `—` 与原因，不自动提权。
- 任何源失败：`SourceHealth` 记录错误并降级；不把失败当 0；权限不足优先显示 `—`/未知与状态栏提示，不伪造 0 或隐藏整列（用户可在列管理隐藏）。

---

## 1. CPU

### 1.1 标准 CPU%（默认列）

**公式**

```text
standardCpuPercent(process) =
    ΔprocessCpuTime / (Δwall × logicalProcessorCount) × 100
```

- `ΔprocessCpuTime`：进程用户态 + 内核态 CPU 时间差（100 ns 单位）。
- `Δwall`：两次采样单调时间差（秒）。
- `logicalProcessorCount`：系统逻辑处理器数（`GetSystemInfo`/`GetLogicalProcessorInformationEx`）。
- 结果范围 0–100（单进程最多占满全部逻辑处理器）；总和可略超 100（采样误差），UI 不强制归一。
- 主实现：NT `SystemProcessInformation` 的 `RawProcessSample.CpuTime100ns = UserTime + KernelTime`（100 ns 单位）差量 ÷（`Δwall` × N）× 100，`ProcessMetricsTracker` 直接使用该时间差；标准 CPU% 不使用 `CycleTime`（`CycleTime` 仅用于 §1.2 CPU Utility 近似列，未来若改用周期差量需单独立项）。
- 首个样本：`—`；进程创建不足一个采样周期：按实际存在时间计算或 `—`（标注）。

**单核视角（可选列/详情）**

```text
singleCorePercent = standardCpuPercent × logicalProcessorCount
```

- 100% = 一个逻辑处理器满载；范围 0–N×100%。

### 1.2 旧任务管理器 CPU Utility 对照列

**背景事实**：Windows 10 22H2 的 PDH `Process` 计数器没有每进程 `% Processor Utility`；`Processor Information(*)` 的 `% Processor Utility` 是整机/每逻辑处理器级。因此本列为**近似对照**，不是微软内部实现的精确复刻。

**公式**

```text
cpuUtilityApprox(process) =
    ΔcycleTime / (Δwall × logicalProcessorCount × baseFrequencyHz) × 100
```

- `ΔcycleTime`：进程 CPU 周期差（快照 `CycleTime`）。
- `baseFrequencyHz`：处理器基准频率（`Processor Information`/注册表/`CallNtPowerInformation`，需校验）。
- 结果可超过 100%（最高 N×100%），表示相对基准频率的折算利用率。
- 无周期数据时回退：

```text
cpuUtilityFallback = standardCpuPercent × (currentFrequencyHz / baseFrequencyHz)
```

- 状态：主公式 `Estimated`；回退 `Estimated` + tooltip“回退估算”；基准频率不可得 `Unavailable`。
- 列名/提示：`CPU Utility（旧 TM 对照，近似）`；tooltip 说明公式、基准频率、采样时间、非微软官方实现。本列是唯一使用快照 `CycleTime` 的路径，标准 CPU% 不使用 `CycleTime`。

### 1.3 CPU 速度与系统统计

| 指标 | 定义/来源 | 缺失 |
|---|---|---|
| 当前速度 | Windows 任务管理器同源：取 PDH `_Total` 实例 `Processor Frequency × % Processor Performance ÷ 100`；PDH 后台约 700 ms 采样，发布带时间戳不可变快照（`TotalMhz` 与逐核 `Values`）；仅当快照年龄 ≤ `max(3 × 700 ms, 2.5 s)` 时采用（来源 `Pdh`、状态 `Estimated`）；`_Total` 缺失时回退同快照逐核平均；过期/失败/无有效样本回退 `CallNtPowerInformation(ProcessorPowerInformation)` 平均 `CurrentMhz`（来源 `Win32`、状态 `Estimated`，逐核显示 `—`），不沿用陈旧 PDH 值；侧栏、统计卡、详情共用同一快照 | `—` |
| 每逻辑处理器实时频率 | 按实例 `group,cpu` 独立计算 `Processor Frequency × % Processor Performance ÷ 100`（经 `GetActiveProcessorCount` 映射逻辑索引），仅用于逐核卡片与图表，不作为系统总速度的算术平均；仅新鲜 PDH 快照提供逐核值，未就绪/过期单核不伪造数值（`coreFrequencies=null`） | `—` |
| 基准速度 | 静态处理器基准频率，进程生命周期内解析一次并复用：注册表 `~MHz` → PDH `Processor Frequency` 各实例平均 → `ProcessorPowerInformation.MaxMhz` 平均；`MetricSource` 按实际命中来源标记（`Registry`/`Pdh`/`Win32`） | `—` |
| 逻辑处理器/内核/插槽 | `GetLogicalProcessorInformationEx` + SMBIOS/注册表 | `—` |
| 虚拟化 | 固件/CPUID/系统信息 | `—` |
| L1/L2/L3 | 注册表/`GetLogicalProcessorInformationEx`/CPUID | `—` |
| 进程/线程/句柄 | 当前快照计数 | `—` |
| 正常运行时间 | `GetTickCount64`/系统启动时间；展示格式与 Windows 任务管理器一致 `d:hh:mm:ss`（如 `0:20:26:49`，英文同）；实时窗口（`LiveClock`/AutoRefresh）在绘制时按快照时间戳外推已过秒数，快照延迟或渲染延迟不再让时间显示停在旧值 | `—` |
| 指令集 | CPUID 支持位映射为 25 项 chips（按 CPU 实际能力显示） | 不可得时不显示该项 |
| C1/C2/C3 空闲状态 | 处理器电源/PDH 计数器提供的空闲状态占比/驻留；按逻辑处理器汇总 | 平台/权限不可得 `—` |
| NUMA 节点 | `GetNumaHighestNodeNumber`/`GetNumaNodeProcessorMaskEx` 与每节点利用率（按节点逻辑处理器平均） | 不支持隐藏/`—` |

- **CPU 当前速度语义**：系统“速度”与 Windows 任务管理器同源，取 `Processor Information(_Total)` 的 `Processor Frequency × % Processor Performance ÷ 100`（约 700 ms 采样；`_Total` 是聚合指标，不等于逐逻辑处理器实例的算术平均——实测本机 32 线程低载时逐核平均约 3.8 GHz，而 `_Total` 与任务管理器约 4.7 GHz）；逐核卡片使用各自 `group,cpu` 实例，与总速度不混用。tooltip/aria 与详情字段“当前频率 / 基准频率”统一使用同一快照 `CpuSystemMetrics.CurrentFrequencyMhz`/`BaseFrequencyMhz`，并标注“估算值、非有效时钟或硬件实际时钟”；硬件概览只保留静态 `BaseFrequencyMhz`，不再单独采样实时频率。
- **已知外部显示缺陷**：Windows 11 24H2/25H2/26H1/26H2 安装 2026-11-19 KB5132057 及之后更新后，任务管理器“速度”可能停在基准频率或固定低值（微软 Release Health 已确认）；WinTask 始终按 `_Total` 正常公式计算，不针对该缺陷改公式，也不以受影响的任务管理器“速度”作为对照基准。
- **外部对照口径**：用 PerfMon/PowerShell 读取 `\Processor Information(_Total)\% Processor Performance` 与 `\Processor Information(_Total)\Processor Frequency`，按 `频率 × 性能百分比 ÷ 100` 计算总速度，与 WinTask 快照对照容差为相对 ≤5% 或绝对 ≤150 MHz（同一时刻采样）；逐核卡片另以 `group,cpu` 实例逐核对照。CPU Utility 对照列仍见 §1.2。

### 1.4 热图档位

| 档位 | CPU%（进程/整机） |
|---|---|
| 低 | 0–<5 |
| 中 | 5–<25 |
| 高 | 25–<60 |
| 极高 | ≥60 |

- 展示口径（2026-12-25 更新，ADR-0045）：进程表每个资源单元格（CPU、CPU 工具、内存、磁盘、网络、GPU）均按数值档位着色，不再只渲染排序列；0/缺失不着色，正值按本节及各章四档阈值（低/中/高/极高）着色。色系取性能页对应资源主图色：CPU/CPU 工具 `#3b82f6`、内存 `#8b5cf6`、磁盘 `#10b981`、网络 `#f59e0b`、GPU `#06b6d4`；透明度按档位：浅色 0.07/0.12/0.19/0.28，深色 0.13/0.20/0.29/0.43，高对比 +0.05（上限 0.58）。档位按指标原始值分类（内存按 Private Working Set ÷ 物理总量，磁盘 B/s，网络 Mbps），与显示为实际值/百分比无关；分区/分组汇总行只显示数值不着色。颜色只改变视觉编码，不改变数值、排序稳定性或缺失语义。
- 图表悬停值（0.2.0 收尾）：读取绘图系列当前时间窗口内最近采样点的实际值（内存图表按使用率 × 物理总量换算为字节），相对时间按采样位置换算（如 `17 秒前`）；缺失点显示 `—`，不插值、不伪造 0；多系列图表同时显示各系列实际值。

---

## 2. 内存

### 2.1 进程内存（默认 Private Working Set）

| 指标 | 定义 | 来源 | 默认展示 |
|---|---|---|---|
| Private Working Set（私有工作集） | 进程独占、当前驻留物理内存 | 快照 `WorkingSetPrivateSize`；回退 `GetProcessMemoryInfo` | 默认列/默认详情 |
| Working Set（工作集） | 私有 + 共享驻留页 | 快照 `WorkingSetSize` | 可选列/详情 |
| Commit（提交） | 进程已提交虚拟内存（`PagefileUsage`/Private Bytes） | 快照 `PagefileUsage`/`PrivatePageCount` | 详情/可选列 |
| Private Bytes | 私有提交字节 | `GetProcessMemoryInfo`/快照 | 详情/可选列 |
| Shared | 共享工作集（工作集 − 私有工作集，近似） | 计算 | 详情，标注近似 |
| 内存优先级 | 进程内存优先级（1–5，1 最低、5 正常；Windows `MEMORY_PRIORITY_INFORMATION`） | `GetProcessInformation`/`SetProcessInformation`（0.2.0 高级操作） | 详情/操作 |

- 共享页不重复计入进程默认值；系统总量与进程 Private Working Set 求和不要求相等（正常）。
- 资源百分比模式进程内存 = `Private Working Set ÷ 物理总内存（GlobalMemoryStatusEx.ullTotalPhys）× 100`（clamp 0–100），tooltip/aria 注明分母为物理总内存。
- 缺失：`Unavailable` → `—`。

### 2.2 系统内存

| 指标 | 定义/公式 | 来源 | 缺失 |
|---|---|---|---|
| 物理总量 | 操作系统可用物理内存总量 | `GlobalMemoryStatusEx.ullTotalPhys` | `—` |
| 可用 | 当前可用物理内存 | `GlobalMemoryStatusEx.ullAvailPhys` | `—` |
| 使用中 | `物理总量 − 可用` | 计算 | `—` |
| 已压缩 | `Memory Compression`（或 `MemCompression`）进程工作集；压缩未启用/无该进程时真实为 0 | NT 进程快照 `WorkingSetSize`（与 `SystemMemoryListInformation`/`SystemStoreInformation` 同属系统级口径） | 无需压缩进程时显示 `0 MB`（与任务管理器一致），不显示 `—` |
| 已修改 | `(ModifiedPageCount + ModifiedNoWritePageCount) × pageSize` | `NtQuerySystemInformation(SystemMemoryListInformation)`（每次快照读取，标准权限） | `—` |
| 备用 | `Σ PageCountByPriority[0..7] × pageSize`（Standby 全部优先级） | 同上 | `—` |
| 空闲 | `(ZeroPageCount + FreePageCount) × pageSize` | 同上 | `—` |
| 已提交/上限 | `CommitTotal / CommitLimit`（`GetPerformanceInfo`） | `GetPerformanceInfo`（缓存 TTL 500 ms，每个 ≥500 ms 的真实采样节拍刷新） | `—` |
| 已缓存 | `Modified + ModifiedNoWrite + Standby（PageCountByPriority 全部优先级）`；`GetPerformanceInfo.SystemCache` 仅作查询失败回退 | `NtQuerySystemInformation(SystemMemoryListInformation)`（每次快照读取，标准权限） | `—` |
| 分页缓冲池 | `KernelPaged` | `GetPerformanceInfo`（同一 500 ms 缓存） | `—` |
| 非分页缓冲池 | `KernelNonpaged` | `GetPerformanceInfo`（同一 500 ms 缓存） | `—` |
| 速度/插槽/外形规格 | SMBIOS Type 17（可得时） | SMBIOS | `—` |
| 为硬件保留 | `固件物理总量（SMBIOS/GetPhysicallyInstalledSystemMemory） − OS 可用总量` | SMBIOS/API | `—` |
| 组合条分段 | 使用中/已修改/备用/空闲 四个互斥段：使用中 = 已用 − 已修改（已用 = 物理总量 − 可用），已修改 = Modified + ModifiedNoWrite，备用 = Standby 全部优先级，空闲 = Zero + Free；四段合计 OS 可见物理内存总量；硬件保留仅保留在硬件字段，不再放入组合条 | 计算/系统 API | `—`（缺项不绘制该段） |
| 内存插槽表 | 每插槽：容量、配置速率、最高速率、Rank、位宽、电压、型号、序列号（原始值读取；显示受“显示敏感信息”开关控制，关闭时统一 `已脱敏`）；来自 SMBIOS Type 17 | SMBIOS | 不可得字段 `—`；时序/温度不做 |

- “使用中”统计卡与任务管理器“使用中(已压缩)”对齐：使用中 = 总量 − 可用（含已修改页）；括号内为已压缩（任务管理器在同项压缩量为 0 时显示 `0 MB`，WinTask 使用 `FormatCompressedBytes` 同样显示 `0 MB`）；组合条将 `已修改` 单列后，组合条“使用中”段 = 已用 − 已修改，避免与 `已修改` 重复计数；四段合计划分 OS 可见物理内存；硬件保留仍在硬件字段。“已缓存”与任务管理器一致取 Modified + Standby（全部优先级），不取 `GetPerformanceInfo.SystemCache`（本机实测二者相差约 1 GB）。
- 内存列表（Modified/NoWrite/Standby/Zero/Free）与进程压缩工作集每快照读取一次 `SystemMemoryListInformation`（class 80，13 前置计数）；组合条按总量比例绘制四段，缺项显示 `—` 不伪造 0。
- 实时刷新（ADR-0041）：物理总量/可用每快照经 `GlobalMemoryStatusEx` 读取；`GetPerformanceInfo` 的提交/分页池缓存 TTL 500 ms，前台 1 s 采样逐拍更新，突发连续读取复用缓存以保证快照 P95 预算；内存列表与进程压缩工作集每快照读取；CPU/内存概览统计随每次快照重建，正常运行时间精确到秒。
- 进程内存热图：`Private Working Set ÷ 物理总量 × 100`，档位：<1 低、1–<5 中、5–<15 高、≥15 极高。

---

## 3. 磁盘

### 3.1 每进程磁盘

| 指标 | 定义 | 来源 |
|---|---|---|
| 读取/写入速率 | `ΔIoReadBytes / Δwall`、`ΔIoWriteBytes / Δwall` | 快照 `IoCounters` |
| 其他 I/O | `ΔIoOtherBytes / Δwall` | 快照 `IoCounters` |
| 读/写/其他 IOPS | `ΔReadCount / Δwall`、`ΔWriteCount / Δwall`、`ΔOtherCount / Δwall` | 快照 `IoCounters` |
| 合计速率 | 读 + 写 + 其他（详情展示；默认“磁盘”列显示读 + 写） | 计算 |

- 默认“磁盘”列、热图与电源估算采用 **读 + 写** 吞吐（B/s 自适应），与 Windows 任务管理器进程“磁盘”列常见的读写吞吐对照口径一致；Windows 未公开该列精确公式，WinTask 不宣称逐字节等同。
- **资源百分比模式（M-03 方案 B）**：磁盘列保留实际读+写吞吐（`FormatBytesPerSecond`），不显示百分比；磁盘没有稳定容量分母，不能把“进程吞吐 ÷ 全部物理盘吞吐合计”当作容量或活动时间份额，也不能用进程吞吐推算每进程磁盘活动时间（需要按进程归属 I/O 服务时间，超出当前标准权限数据源）。tooltip/aria/复制路径与单元格保持一致，列头 tooltip 说明“百分比模式仍显示实际吞吐；表头汇总为最忙磁盘活动时间”。
- 详情 Sheet 与复制详情显示分项：磁盘读取、磁盘写入、其他 I/O、总 I/O（读 + 写 + 其他）、读取 IOPS、写入 IOPS、其他 IOPS（`x.x /s`）；缺失项 `—`。
- 首个样本所有速率/IOPS 为 `—`；进程新建不足周期按实际时间或 `—`。
- 分组汇总的“磁盘”使用成员读 + 写吞吐（`DiskBytesPerSecond`）有效值求和；其他 I/O 与 IOPS 在单进程详情查看。

### 3.2 设备磁盘

| 指标 | 定义 | 来源 |
|---|---|---|
| 活动时间 % | `100 − % Idle Time`（即设备非空闲时间占比，clamp 0–100）；不使用 `% Disk Time`（服务时间之和会随并发请求数漂移） | PDH `PhysicalDisk(*)\% Idle Time`（与 `IOCTL_DISK_PERFORMANCE` 的 `1 − ΔIdle/ΔQueryTime` 同拍实测一致） |
| 平均响应时间 | 平均 I/O 延迟（读/写/总） | PDH `Avg. Disk sec/Transfer` 或 IOCTL |
| 读取/写入速度 | 设备级 B/s | PDH `Disk Read/Write Bytes/sec` |
| 队列长度 | 平均/当前队列 | PDH `Current Disk Queue Length`/IOCTL |
| 容量/已格式化/类型/系统盘/页面文件 | 容量取物理设备总长度（含未挂载的恢复/EFI/MSR 分区），回退已挂载卷总和；类型按介质 SSD/HDD（NVMe 为总线属性）；页面文件按 `ExistingPageFiles` 解析（无盘符 `PagingFiles` 如 `pagefile.sys 0 0` 归系统盘） | `IOCTL_DISK_GET_DRIVE_GEOMETRY_EX` / SetupAPI / 注册表 |
| 设备信息 | 固件/接口/PCIe/NVMe 版本/扇区/功能 chips | IOCTL/注册表/SetupAPI |
| 健康状态 | 剩余寿命 %（`100 − Percentage Used`，为厂商估算，clamp 0–100）、可用备用空间 %（`Available Spare` 原值）、温度 °C（NVMe Health Log，可得时；当前实现仅 NVMe，ATA SMART 未实现） | NVMe Health Log（当前仅 NVMe；ATA SMART 标准 IOCTL 未实现） |
| 累计读写/通电/不安全关机/介质错误 | 设备累计读取/写入字节、通电小时、不安全关机次数、介质错误计数（可得时；当前仅 NVMe Health Log，ATA SMART 未实现） | NVMe Health Log（当前仅 NVMe） |
| SMART 属性表 | NVMe 健康/SMART 属性 ID/名称/原始值/阈值/状态；十进制/十六进制切换；刷新按钮重读（当前仅 NVMe，ATA SMART 未实现） | NVMe Health Log（按设备支持；ATA SMART 未实现） |

- 活动时间 100% 不等于“满速”；UI 不显示“磁盘 100% = 满速”的误导文案。
- SMART/健康字段在设备/权限不支持或为虚拟盘/RAID/部分 USB 设备时显示 `—` 与原因，不自动提权、不伪造 0。
- 热图（进程磁盘）：0–<1 MB/s 低、1–<10 MB/s 中、10–<50 MB/s 高、≥50 MB/s 极高；设备活动时间：<10 低、10–<40 中、40–<80 高、≥80 极高。

---

## 4. 网络

### 4.1 每进程网络

| 指标 | 定义 | 来源 | 权限 |
|---|---|---|---|
| 发送/接收速率 | 按 PID 聚合 ETW `Microsoft-Windows-Kernel-Network` 字节差 ÷ Δwall；计入 IPv4/IPv6 的 TCP/UDP 数据发送与接收事件（10/11、26/27、42/43、58/59） | ETW | 管理员；标准权限不可用 → `—` + 状态栏源健康提示（不隐藏整列，用户可在列管理隐藏） |
| 连接数（0.2.0） | 该进程 TCP/UDP 端点计数 | `GetExtendedTcpTable`/`GetExtendedUdpTable` | 本用户标准；全量管理员 |

- 无法归属到存活 PID 的流量进入 `未知/未归属` 桶；不伪造 0。
- VPN/WFP/虚拟适配器场景：无法可靠归属时显示 `未知`，tooltip 说明。
- 回环流量：可归属时计入；不可归属时进未知桶。
- 防火墙/安全软件阻断：被丢弃的数据包不会到达 TCP/IP 数据发送/接收路径，因此目标进程没有可归属字节；当 ETW 源健康且批次为空时显示真实 `0.0 Kbps`（首拍无前值仍为 `—`），源不可用/无权限时显示 `—`，绝不伪造或把被阻断尝试计为流量。
- 权限不足：列显示 `—` + 状态栏源健康提示；不隐藏整列（用户可在列管理隐藏）。
- 百分比模式：进程网络占比 = 进程吞吐 Mbps ÷ 有效链路容量 Mbps × 100（clamp 0–100），与进程表头汇总共用同一容量分母；有效适配器优先取在线非虚拟物理适配器，无物理适配器时才回退虚拟适配器，避免物理+虚拟重复计数与虚拟高速链路稀释；容量不可用显示 `—`。**M-04 语义说明**：表头与进程网络百分比 tooltip/aria 注明“发送 + 接收合计 ÷ 在线物理适配器链路容量合计；全双工双向满载可能达到 100% 截断；多适配器按容量合计”，不拆分方向、不按 `max(发送,接收)` 另算；百分比列 tooltip/aria 的无障碍文本与数值口径一致。
- 表头汇总网络百分比：同一有效适配器集合的吞吐合计 ÷ 容量合计 × 100；首拍/任一选中适配器吞吐未测得时显示 `—`，不显示伪 0；`<10%` 时保留一位小数（正数 `<0.05%` 显示 `<0.1%`），`≥10%` 取整，避免 1 Gbps 链路下 2 Mbps 真实流量被四舍五入成 `0%`。
- 热图：0–<64 Kbps 低、64 Kbps–<1 Mbps 中、1–<10 Mbps 高、≥10 Mbps 极高。

### 4.2 整机/适配器网络

| 指标 | 定义 | 来源 |
|---|---|---|
| 适配器发送/接收 | 适配器字节差 ÷ Δwall | `GetIfTable2`/PDH Network Interface |
| 连接类型/名称/DNS/IPv4/IPv6 | 适配器信息；Wi-Fi 连接类型读取当前连接 PHY 类型并映射为 `802.11ac`/`802.11ax`/`802.11n`/`802.11be` 等 IEEE 名称，失败或未连接回退 `Wi-Fi (802.11)` | IP Helper API + Native Wifi API（同一 `WlanQueryInterface(wlan_intf_opcode_current_connection)` 结果同时给出 PHY/SSID/信号质量，标准权限） |
| Wi-Fi SSID | 当前连接 `DOT11_SSID.ucSSID[0..uSSIDLength]` 严格 UTF-8 有界解码；隐藏/NUL/控制字符/非法编码/空名返回 `—`（`Ssid=null`），不截断、不猜测。仅 `IsWireless=true` 且 `HasWirelessStatus=true` 的适配器在概览显示该行；以太网/虚拟适配器不显示 | Native Wifi API（与 PHY/信号同一次查询） |
| Wi-Fi 信号强度 | `wlanSignalQuality` 0–100%，未知/断开返回 `—`（`int?` null）；真实 0% 显示 `0%`；是 Windows Native Wifi API 的连接质量百分比，**不是 RSSI dBm**。仅 `IsWireless=true` 且 `HasWirelessStatus=true` 的适配器在概览显示该行；以太网/虚拟适配器不显示 | Native Wifi API（同上） |
| 无线标识与状态 | `IsWireless` = 接口类型 `IF_TYPE_IEEE80211 (71)`；`HasWirelessStatus` = 当前连接/PHY 解析成功（连接状态为 Connected 且 PHY 非 0）。无线性能卡仅 `HasWirelessStatus=true` 时显示；无活动适配器时不创建网络资源卡（无占位卡） | IP Helper API + Native Wifi API |
| DNS 名称 | `GetAdaptersAddresses` 的 `DnsSuffix`；缺失显示 `—` | IP Helper（5 s TTL 拓扑缓存） |
| 链路速度/物理地址/MTU/驱动版本/驱动日期 | 适配器信息 | IP Helper（`GetAdaptersAddresses`）/注册表（5 s TTL 拓扑缓存） |
| 吞吐量图与 tooltip | 发送/接收两条线，纵轴自适应 Kbps/Mbps；tooltip 同时显示 Mbps 与 KB/s（1 Mbps = 1000 Kbps；KB/s = Mbps × 125，按 1000 进制字节）；概览 `发送`/`接收` 保留原 Kbps/Mbps 主值，下方 `.wt-sr-alt` 及详情 `发送速度`/`接收速度` 显示 `MetricFormatter.FormatNetworkByteRate` 1000 进制字节速率（`B/s/KB/s/MB/s/GB/s`，1 Mbps = 125 KB/s；null→`—`，真实 0→`0 B/s`）；IPv6 概览/详情单行显示（不截断底层值，完整值保留在文本与 `title`） | 上述 |
| 流量统计 | 会话累计发送/接收字节/速率及字节速率（详情 `发送速率`/`接收速率` + `发送速度`/`接收速度`） | 适配器计数差/PDH |

- 多适配器分别列出；无适配器/无权限显示空状态或 N/A。
- 整机/适配器网络利用率（`NetworkUtilization`）= `(Σ发送 + Σ接收) ÷ Σ在线有效链路容量 × 100`（clamp 0–100），与进程网络百分比共用同一有效适配器集合与容量分母；存在在线物理适配器时排除虚拟/VPN，无物理适配器时回退虚拟。分母为合计链路容量，全双工链路上发送与接收可同时进行，双向合计可能提前达到 100% 并截断；多物理适配器按各自链路容量合计，单进程只走一张网卡时会显得比单链路占比低。这些语义在表头/统计与百分比 aria 中说明，不改变既有公式（M-04）。
- 热路径只每拍 `GetIfTable2` 读取计数器与 Wi-Fi 动态连接属性（PHY/SSID/信号共一次 `WlanQueryInterface`）；接口地址/前缀/DNS/驱动版本/过滤排序走 5 s TTL 拓扑元数据缓存（可配置 0–10 s，0 强制每拍刷新）；`InterfaceLuid`/`InterfaceIndex`/`OperStatus` 集合变化立即失效缓存。首次拓扑读取失败返回源失败（保留上次快照）而非空列表；已有缓存时保留上次有效元数据并标 `IsMetadataStale`（RT-02）。
- 网络利用率/进程网络百分比的容量分母只统计在线且链路速度 >0 的适配器；存在在线物理适配器时排除虚拟/VPN 适配器（它们通常与物理适配器重复计数且链路速度虚高）；没有在线物理适配器时回退到在线虚拟适配器。
- 每连接流量/时长为 0.2.0 连接详情字段：优先 ETW/系统扩展统计所得；不可得或标准权限不足显示 `—` 与原因，不以 0 代替。

---

## 5. GPU / NPU

### 5.1 GPU

| 指标 | 定义 | 来源 |
|---|---|---|
| 整机利用率 | 同物理引擎跨进程占用先求和（clamp 0–100），再取各引擎汇总值的最大值（最忙引擎），并显示引擎名；实例身份 = LUID + `phys` 序号 + `eng` 序号，`engtype` 仅作显示标签（同引擎跨进程共享份额必须相加后比较） | PDH `GPU Engine`/D3DKMT |
| 每进程利用率 | 该进程各引擎利用率的**最大值**（最忙引擎），显示引擎名；多 GPU 时显示最忙实例所在卡 `(GPU n)`；与整卡聚合不混用 | PDH `GPU Engine`（按 PID） |
| 引擎分项 | 各物理引擎跨进程汇总利用率（clamp 0–100），按 `eng_N` 序号稳定排序后展示；3D、Copy、Compute 0/1、Timer 0、Security 1、High Priority Compute/3D、Video JPEG 0、Video Decode 1、Video Codec 0 等（按驱动能力显示；PDH `engtype` 规范化显示名） | PDH `GPU Engine` |
| 专用 GPU 内存 | 进程/整机专用显存；进程值 = 该 PID 在各不同 LUID 适配器的 `GPU Process Memory\Dedicated Usage` 之和，同一 `(pid, luid)` 重复实例按最大值去重不相加；整机总量 = DXGI `DedicatedVideoMemory` + 硬件保留显存 | PDH `GPU Process Memory` / `GPU Adapter Memory` / DXGI |
| 共享 GPU 内存 | 进程/整机共享显存；进程值同专用显存按 `(pid, luid)` 去重后跨不同 LUID 求和；整机不重复计入专用 | 同上 |
| 驱动版本/日期 | 驱动类子键（经 `Enum\PCI` 的 VEN/DEV/SUBSYS/REV 精确匹配适配器，再经实例 `Driver` 映射到生效子键，避免同名旧驱动覆盖） | 注册表 |
| DirectX 版本 | D3D12 依次尝试 FL 12.2/12.1/12.0/11.1/11.0，失败再试 D3D11，输出 `12 (FL 12.1)` 这类字符串；软件适配器 `—` | D3D12/D3D11 能力探测 |
| 物理位置 | `Enum\PCI` 实例 `LocationInformation` 解析为 PCI 总线/设备/功能 | 注册表 |
| 硬件保留显存 | 标称物理显存 − DXGI `DedicatedVideoMemory`；标称 = 驱动报告 `HardwareInformation.qwMemorySize` 按 128 MiB 颗粒向上对齐（ADR-0051；本机 RTX 5060 Laptop 8151→8192 MiB 得 293 MB，AMD 610M 512 MiB 得 26.2 MB） | 注册表/DXGI |
| GPU 温度 | `D3DKMTQueryAdapterInfo(KMTQAITYPE_ADAPTERPERFDATA)` 的 `Temperature`（0.1 °C，1..2000 有效，0 或 >200 °C 视为缺测） | D3DKMT（标准权限） |
| 核心/显存频率 | `KMTQAITYPE_NODEPERFDATA` 节点 0 `Frequency` Hz 与 `KMTQAITYPE_ADAPTERPERFDATA` `MemoryFrequency` Hz 换算 MHz | D3DKMT |
| GPU 引擎表 | 各引擎利用率、说明；详情页展示 | PDH `GPU Engine` |
| 总 GPU 内存 | 专用总量 + 共享总量；已用 = 专用已用 + 共享已用（两者均可用时）；紧凑 `used/total` 显示（GB 一位小数、MB/KB 取整） | 计算/PDH/DXGI |

- 硬件保留显存 = 物理标称容量 − DXGI `DedicatedVideoMemory`；标称容量以驱动申报的 `HardwareInformation.qwMemorySize` 向上对齐到 128 MiB 颗粒得到（ADR-0051）。公开接口只暴露驱动可用量（DXGI/D3DKMT 均为 7899 MiB），无法直接取得内核 VidMm 的 8192 MiB 标称总量。
- 共享显存重复计入需提示：同一块共享系统内存可能同时出现在多个进程与整机统计中，不能与专用显存相加推导物理显存占用；**整机利用率不跨引擎求和**：`整机 GPU% = max_e clamp(Σ_process u(process,e), 0, 100)`（同引擎跨进程相加后再取最忙引擎）；`每进程 GPU% = max_e u(process,e)`，不能用进程最大值替代整卡（否则同引擎多进程时低报）。无 GPU/计数器未就绪时仍为 `—`，不伪造 0。
- 多 GPU：每张卡独立资源项（含核显 GPU 1，共享系统内存）；进程列默认显示所有卡中最忙引擎的最大值（tooltip 显示卡号/引擎）；按 GPU 编号排序（独显/核显按系统枚举顺序，标题含 GPU N）；不同 LUID/`phys`/`eng` 序号不合并，同序号不同 `engtype` 文本仍视为同一物理引擎。进程专用/共享显存按 `(pid, luid)` 去重（重复实例取最大值），不同 LUID 适配器的显存相加为进程总显存，禁止把同一适配器的多个 PDH 实例重复累加。
- GPU 温度/频率不可得 → `—`；CPU/主板温度不做；实测功耗瓦数不做（需要 GPU 厂商私有 SDK，不在依赖白名单；显示不可用说明）。
- 热图（进程/整机 GPU%）：0–<5 低、5–<25 中、25–<60 高、≥60 极高。

### 5.2 NPU

| 指标 | 定义 | 来源 |
|---|---|---|
| 利用率/引擎/内存 | 最忙引擎利用率、引擎名、内存；仅 Windows 11 2026+ 支持平台。当前实现取 `\NPU Engine(*)\Utilization Percentage` 所有实例最大值（clamp 0–100） | Windows NPU 性能计数器（能力探测） |
| 不支持 | `Unavailable` → 不显示资源项或显示 N/A 占位；不伪造 0 | — |

- **M-05 待验证**：`NPU Engine` 实例名是否含 `pid_` 并代表每进程份额尚未在本机验证（当前主机 Windows 10 19045 无 NPU）。若为 per-process 实例，需复用 M-01 的“同 NPU 物理引擎跨进程求和后再取最忙引擎”累加器；若实例本身已是每引擎汇总值，当前 `max` 保持正确。硬件验证前不修改代码，结论记录于 `wintask-0.4.0-verification.md`。

---

## 6. 电源与电池

### 6.1 进程电源使用情况（估算）

**语义**：5 档（非常低/低/中/高/非常高）；不显示瓦数；tooltip：“估算，基于 CPU/GPU/磁盘活动，非功耗测量”。

**公式（0.1.0 固定权重）**

```text
C = min(100, standardCpuPercent)                       // 0–100
G = min(100, perProcessGpuPercent)                     // 0–100
D = min(100, (readBytesPerSec + writeBytesPerSec) / (50 * 1024 * 1024) * 100)
score = 0.50 * C + 0.35 * G + 0.15 * D                 // 0–100
```

- 某分项不可用：在可用分项间按权重重新归一；全不可用 → `Unavailable`（`—`）。
- 档位：`<5` 非常低、`5–<20` 低、`20–<50` 中、`50–<80` 高、`≥80` 非常高。
- 状态 `Estimated`；趋势列（0.3.0）= 2 分钟滑动平均的档位。
- 权重与阈值写入代码常量并带版本；调整需更新本文件与测试基线。

### 6.2 电池

| 指标 | 定义 | 来源 | 缺失 |
|---|---|---|---|
| AC/充电状态 | 外接电源/充电/放电 | `GetSystemPowerStatus` | `—` |
| 电量 % | 当前电量/满充容量（或系统百分比） | `GetSystemPowerStatus`/电池 IOCTL | `—` |
| 设计容量/满充容量/当前容量 | 电池静态信息（mWh） | 电池 IOCTL | `—` |
| 健康度 | `满充容量 ÷ 设计容量 × 100` | 计算 | 无电池/不可得 `—` |
| 循环次数 | 电池循环计数（厂商暴露时） | 电池 IOCTL | 不可得 `—`，不虚报 |
| 电压 | 当前电池电压（mV → V 显示） | 电池 IOCTL | 不可得 `—` |
| 放电功率 | `电压 × 电流` 计算，标注估算；电量/放电功率双图（60 s） | 电池 IOCTL/`GetSystemPowerStatus` | 不可得 `—`；不伪造瓦数 |
| 化学成分/制造商/型号/序列号/预计剩余时间/电源计划 | 电池静态信息/系统电源状态（可得时） | 电池 IOCTL/系统 API/注册表 | 不可得 `—`；序列号脱敏 |
| 台式机 | 未检测到电池 | 能力探测 | 显示“未检测到电池”或隐藏 |

- 容量内部按 mWh 计算，UI 默认换算为 Wh 显示（1 Wh = 1000 mWh，保留 1 位小数）；电量百分比优先取系统 `BatteryLifePercent`，缺失时回退 `当前容量 ÷ 满充容量 × 100`；健康度 = 满充容量 ÷ 设计容量 × 100，缺失 `—`；两者均为系统/厂商报告的估算值，不伪造。
- NVMe 剩余寿命百分比为 `100 − Percentage Used`（clamp 0–100，厂商估算），可用备用空间百分比取 `Available Spare` 原值；当前实现仅支持 NVMe Health Log，ATA SMART 未实现。
- Wi-Fi 信号强度百分比为 `wlanSignalQuality` 0–100，不是 RSSI dBm；GPU 共享显存可跨进程重复计入，不与专用显存相加推导物理显存占用。
- “满充容量”与“完全充电容量”视为同一概念，UI 统一用“完全充电容量（满充）”。

### 6.3 整机电源（仅硬件详情可得项）

- 整机/GPU 实测功耗瓦数：当前不显示（需要厂商 SDK 或内核传感器，不在依赖白名单）；电池放电功率按 6.2 估算并标注。
- 温度：GPU 温度标准 API 可得时显示；CPU/主板/每核温度不做。

### 6.4 蓝牙只读指标（BT-03～BT-05，ADR-0053 / ADR-0054）

| 指标 | 定义 | 来源 | 缺失/降级 |
|---|---|---|---|
| 适配器存在 | `BluetoothAdapter.GetDefaultAsync()` 返回非空；性能页仅在 `IsPresent=true` **且** `RadioState=On` 时显示蓝牙资源卡/页面，`Off`/`Disabled`/`Unknown` 均隐藏（ADR-0054） | WinRT `BluetoothAdapter` | 异常/无适配器 → `IsPresent=false`，不伪造 |
| 无线电状态 | 读取 `Radio.State`（不调用 `RequestAccessAsync`/`SetStateAsync`/不订阅事件）；`On→已开启`、`Off→已关闭`、`Disabled→已禁用`、`Unknown→—` | WinRT `BluetoothAdapter.GetRadioAsync()`，失败回退 `Radio.GetRadiosAsync()` 首个 Bluetooth | 不可得 `Unknown`/`—` |
| 适配器名称/地址/制造商 | Win32 `BluetoothGetRadioInfo` 名称/地址/厂商号；无线电 Off/无句柄时地址回退 WinRT `BluetoothAddress`，名称/厂商保留同会话上次成功值或 `—`，不用主机名伪造；制造商按小型 `BTH_MFG_*` 映射，未知非保留值用稳定十六进制，0/0xFFFF 显示 `—` | Win32 `bthprops.cpl`（`LibraryImport`，句柄 finally 关闭）+ WinRT | 不可得 `—` |
| 可连接/可发现 | `BluetoothIsConnectable`/`BluetoothIsDiscoverable` 布尔值；仅无线电 `On` 时展示 `是/否`，`Off`/`Disabled`/未知/API 不可用显示 `—`（不猜“否”） | Win32 `bthprops.cpl` | 不可得/非 On → `—` |
| 已配对/已连接设备 | 经典 `BluetoothDevice.GetDeviceSelectorFromPairingState(true)` + BLE `BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)` 双 selector；`DeviceInformation.FindAllAsync(selector, props)` 仅请求 DeviceAddress/IsConnected/Bluetooth.Cod.Major/Bluetooth.Le.Appearance；不调用 `FromIdAsync` | WinRT Devices.Enumeration | 属性查询失败回退无属性列表；两路均失败/超时 → 源失败（保留上次成功值并退避） |
| 地址规范化/去重/排序 | 统一大写 `XX:XX:XX:XX:XX:XX`，缺失时从 `DeviceInformation.Id` 提取，仍无则为弱标识不与任何设备合并；同地址经典+LE 合并（经典有效 CoD Major 类别优先且 `IsLowEnergy=true`）；已连接优先，其次名称、再地址稳定排序 | 纯函数 `BluetoothFormat` | 无效地址/空名回退地址或“未知设备”，`IsConnected` 缺失保持 null |
| 设备类别 | CoD Major：4 音频、1 计算机、2 电话、3 网络、5 外设、7 可穿戴、其余其他；经典类别缺失/0 且为 LE 时归“其他 (BLE)”；不引入未验证细分 | AEP `Cod.Major` | 未知按上述规则降级，不猜测 |
| 已连接设备电量 | 仅 `IsConnected=true` 且 `RadioState=On` 时读取 PnP 设备属性 `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`（整数类型且原始值 0–100）；按 12 位十六进制地址 token 匹配 PnP 实例 ID；断开/未知连接设备保持 `null` 不展示旧值；不调用 GATT/`FromIdAsync`/连接/配对 | `cfgmgr32`（`CM_Get_Device_ID_ListW`/`CM_Locate_DevNodeW`/`CM_Get_DevNode_PropertyW`，`LibraryImport`，有界枚举） | 缺失/非法/错误类型/超界/非 On → `null`（UI `—`），不伪造 0% |
| 计数 | 已连接=已配对设备中 `IsConnected=true` 数量；已配对=设备列表数量；有效数据源无设备时为 0/0；未知/无缓存 `—` | 上述列表 | 不写伪 0 |

- 采集顺序约束（Windows 10 19045 实测，ADR-0054 扩大范围）：经典/LE 设备枚举（含 LE selector 计算）必须在 `BluetoothAdapter.GetDefaultAsync()`、`GetRadioAsync()`、`Radio.GetRadiosAsync()`、`BluetoothFindFirstRadio` 等适配器/无线电/Win32 调用之前，且 LE selector 在经典 `FindAllAsync` 之后计算，否则经典 `FindAllAsync(selector, string[] properties)` 会挂起；每次 WinRT 调用设置 2.5 s 超时，超时/异常按上述降级，不让蓝牙源无限挂起。
- 活跃/刷新策略：仅性能页可见（窗口可见且未最小化）时按 TTL 2 s 刷新，单飞并发合并，失败按指数退避（2/4/8/16/30 s 上限）并保留上次成功值至 `UnavailableAfter=10 s`，超过后返回 `Unavailable`；非活动态零 WinRT/Win32 调用。蓝牙不写历史、`.wtrace`、CLI/MCP JSON 或托盘；电量不进入 CLI/MCP 输出，`--bluetooth-probe` 仅额外输出电量计数与数值（不含设备名/地址）。

---

## 7. 硬件信息字段（当前实现；0.4-016 起无独立硬件详情 Sheet）

| 分组 | 字段 | 来源 | 缺失 |
|---|---|---|---|
| CPU | 型号/厂商/核心/线程/缓存/虚拟化/基准频率/指令集/C1-C3 空闲状态/NUMA（实时当前频率与逐核频率只来自快照 `CpuSystemMetrics`；硬件概览不单独读取当前频率） | CPUID/注册表/`GetLogicalProcessorInformationEx`/PDH/处理器电源信息 | `—`；指令集按能力显示 |
| 内存 | 总量/可用/已提交/缓存/组合条/插槽/类型/速度/外形规格/硬件保留/每插槽 Rank/位宽/电压/型号/序列号脱敏 | `GlobalMemoryStatusEx`/`GetPerformanceInfo`/SMBIOS | `—`；时序/温度不做 |
| GPU | 每卡型号/专用总量（含硬件保留）+共享显存/驱动版本/驱动日期/DirectX 版本（含 Feature Level）/物理位置（PCI 总线/设备/功能）/硬件保留显存/温度/核心与显存频率/引擎表 | DXGI/D3DKMT/PDH/注册表/D3D 能力探测 | `—`；实测瓦数不做 |
| 磁盘 | 型号/容量/类型（SSD/HDD/NVMe/SATA）/卷/系统盘/页面文件/设备信息/健康状态/SMART 属性表 | SetupAPI/IOCTL/注册表；NVMe Health Log/ATA SMART 标准 IOCTL | `—` 与原因；不自动提权 |
| 网络 | 适配器链路速度/IPv4/IPv6/物理地址/MTU/驱动版本/流量统计 | IP Helper/`GetIfTable2`/注册表 | `—` |
| 系统 | Windows 版本/Build/UEFI/Secure Boot/BIOS/主板 | 注册表/SMBIOS/固件变量 | `—` |
| 电池 | 见 6.2 | 电池 IOCTL/`GetSystemPowerStatus` | `—` |

- 后台采集不阻塞 UI；内存增量 ≤5 MB；缺失字段 `—`。性能页不再提供独立“硬件详情”按钮/Sheet（ADR-0045）；CPU/内存/GPU 等字段分别展示在对应页面统计区与页内 `详情` 视图。
- 明确不做：CPU/主板温度、每核温度、内存时序/温度、GPU 实测瓦数、厂商存储驱动查询、内核传感器/内核驱动；磁盘健康/SMART 在标准 IOCTL 可得时显示，否则 `—`。

### 7.1 启动影响与历史指标（0.3.0）

| 指标 | 定义 | 来源/口径 | 缺失 |
|---|---|---|---|
| 启动影响等级 | 启动项在登录后 0–120 s 的 CPU/磁盘/内存贡献综合评级（高/中/低/无）；阈值写入规则常量并带版本 | 历史帧 + ETW 生命周期 + 进程归因 | 无数据/未评估显示 `—` 并附原因说明（0.3.0 已接入登录时间线评估） |
| 上次 BIOS 所用时间 | 固件/系统报告的最近一次启动固件耗时（可得时） | 系统/事件日志/性能计数器能力探测 | 不可得 `—`，不伪造 |
| 历史 KPI | 各指标在所选范围的平均/峰值/最低（含 sparkline） | 历史帧聚合（1h/24h/7d） | 缺测留空不插值 |
| Top 进程趋势 | CPU 平均/峰值、内存峰值、网络（ETW 按 PID；未知 `—`）、趋势 sparkline、较上一时段平均 CPU 变化 | 温层 5 s 帧 + 分钟聚合 | 无归属 `—` |
| 历史聚合 | 默认保留 7 天；扩展保留至 30 天时超过 7 天按 1 分钟均值/极值/最高占用进程聚合；容量上限 2 GB（7 天典型 ≤1 GB） | 历史 writer/查询线程 | 无记录显示“无记录” |
| 事件时间线 | CPU 高/内存压力/磁盘慢/GPU 高/无记录等事件的阈值/持续时间/峰值/占用最高进程 | 规则引擎 | 不误报抖动；无事件显示空状态 |

---

## 8. 验证与容差

| 指标 | 对照工具 | 容差/判据 |
|---|---|---|
| 进程 CPU% | `Get-Counter`/Resource Monitor/任务管理器 | 相对误差 ≤5% 或绝对 ≤2 pp（取大者）；与旧 TM 对照列分别记录，不要求相等 |
| 内存 Private Working Set | `Get-Process`/任务管理器 | 相对 ≤2% 或 ≤2 MB |
| 系统内存使用中/可用 | `Get-Counter`/任务管理器 | 相对 ≤2% 或 ≤64 MB |
| 磁盘速率/活动时间 | Resource Monitor/`Get-Counter` | 速率相对 ≤10%；活动时间绝对 ≤5 pp |
| 网络速率 | Resource Monitor/`Get-Counter` | 相对 ≤10%（受采样窗口影响） |
| GPU 利用率/显存 | 任务管理器/GPU 厂商监控工具 | 利用率绝对 ≤5 pp；显存相对 ≤5% |
| 电池健康度/放电功率 | 电源报告/系统信息 | 容量相对 ≤3%；放电功率与系统报告/功耗计相对 ≤15%（标注估算）；循环次数不做强制对照 |
| 磁盘健康/SMART | 厂商工具/系统报告（可得时） | 健康状态/温度/剩余寿命与设备报告一致；不支持设备必须 `—` |
| CPU 指令集/C-State/NUMA | CPUID/系统信息/PDH | 指令集位映射正确；C-State/NUMA 不可得 `—` |
| 适配器信息 | 系统网络设置/`Get-Adapters` | 链路速度/MAC/MTU/IP 与系统一致；缺失 `—` |
| 缺失语义 | 故障注入 | 断源/无权限/超时后必须 `—`/Stale，不出现假 0 |

### 8.1 0.2.0 新增数据口径

- **服务**：状态/启动类型/PID/登录身份/路径/依赖与被依赖来自 SCM（`QueryServiceConfig`/`QueryServiceConfig2`/`EnumDependentServices`）；缺失字段 `—`；受保护服务不伪造删除成功。
- **启动项**：注册表 Run、启动文件夹、应用包与计划任务合并展示；启用状态来自 `StartupApproved` / 应用包 State；启动影响由 0.3.0 历史最近 `explorer.exe` 启动锚点评估登录后 0–120 s 的 CPU/内存/磁盘贡献（高/中/低），无样本显示 `—`/“未评估”。
- **连接**：`GetExtendedTcpTable`/`GetExtendedUdpTable` 枚举端点；无归属 PID 显示“未知”；每连接流量与时长未启用每连接 ETW 观测时显示 `—` 与原因，不伪造 0。
- **文件占用**：Restart Manager 与句柄扫描（卷序列号 + 文件 ID）合并去重；部分结果/超时/不可查路径明确标注，不伪造完整结果。
- **高级进程操作**：CPU 亲和性掩码、I/O 优先级（很低/低/正常/高/关键）、内存优先级（1–5）、CPU 集；按 `ProcessKey`（PID+创建时间）校验，权限不足返回结构化 `NeedsElevation`。

### 8.2 0.3.0 历史与只读接口口径

- **历史**：热层 600 帧（进程样本集合与温层一致：Top-20/40/全部 + 关注进程，按 5 s 温层节拍写入热环并同步记录持久帧标记；热/冷查询使用同一半开区间、过滤、排序与分桶规则，同窗口帧/进程/趋势结果一致；热环样本被截断时自动回退 SQLite）；温层 5 s 帧；超过 7 天按 1 分钟聚合（均值/极值/最高占用进程与每分钟 Top 20）；查询返回 `ResolutionMinutes`；缺测返回 null 不插值；容量上限默认 2 GB、保留 7/14/30 天可配；原始热环帧读取接口保留每个采样拍的 1 s 系统帧。
- **`.wtrace`**：ZIP 内 `manifest.json`（格式/Schema 版本、时间、脱敏标志、SHA-256、计数）与 `history.db`；默认脱敏命令行/用户名/路径；导入校验固定条目/版本/哈希后只读打开。
- **CLI/MCP**：JSON 字段口径同本文件；CLI `schemaVersion=1` 信封，MCP 只读 4 工具；默认脱敏，不输出命令行/账户/路径/连接地址；GPU/磁盘未就绪保持 null 而非 0。

- 所有验证脚本、原始数据、对照截图随版本归档（见测试计划）。
- 每个指标测试用例必须覆盖：首样本、正常、零值、缺失、过期、权限不足、进程退出、PID 复用（`ProcessKey`）。

---

## 9. 变更记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v1.0 | 2026-12-20 | 首版：CPU 标准/旧 TM 近似、内存全字段、磁盘/网络/GPU/NPU、电源估算、电池/硬件、单位/排序/验证 |
| v1.1 | 2026-12-20 | 实现就绪审计对齐：补 CPU 指令集/C-State/NUMA、内存组合条/插槽字段、磁盘健康/SMART、适配器信息、GPU 多卡/频率/引擎表/功耗不可用、电池扩展字段与 Wh 换算、启动影响/历史指标、验证容差与权限口径 |
| v1.2 | 2026-12-22 | 0.2.0 对齐：前台采样增加 0.5 s 选项；进程内存改为任务管理器一致的 MB 1 位小数/千位分隔；补充应用视图分区/折叠与内存求和口径、内存优先级 1–5 语义、高级操作指标说明 |
| v1.3 | 2026-12-23 | 应用视图分组口径与分区策略（ADR-0032）：默认应用身份 + 进程树，按 exe 名可选；分区/统一列表；系统宿主与独立窗口子进程排除、Explorer 边界、归属原因、N/A 与电源最高档汇总口径 |
| v1.4 | 2026-12-23 | 数据可靠性加固（ADR-0033）：GPU/PDH 两拍就绪语义与无数据不写 0；真实效率模式/受保护/无响应标志；Stale 状态栏/页面横幅/行置灰；每进程其他 I/O、总 I/O 与读/写/其他 IOPS；默认磁盘列读+写口径与任务管理器对照说明 |
| v1.5 | 2026-12-24 | ADR-0035：Stale 收敛为仅状态栏 `数据过期`（移除页面横幅与行置灰）；新增 32 位 WOW64 进程标志（`IsWow64Process2`）与进程表/详情徽章口径 |
| v1.6 | 2026-12-24 | ADR-0034/0036：进程友好名称与 `ApplicationName` 列；组标题/路径取主程序应用名，不从子进程角色或子 exe 描述回退 |
| v1.7 | 2026-12-24 | ADR-0037：默认按进程树分组（树内可见窗口子进程并入，保留 Explorer/系统宿主边界）；Session 0 服务树优先以用户会话主程序显示组标题/路径/图标/状态（如 `QQPCRTP` 树显示 `腾讯电脑管家`）；搜索主程序显示整组 |
| v1.8 | 2026-12-24 | 对齐 0.3.0 最终实现：Stale 状态表改为仅状态栏不置灰；启动影响改为已实现口径；补充历史/`.wtrace`/CLI/MCP 口径；同步最终实测数据 |
| v1.11 | 2026-12-25 | 0.4-016/ADR-0045：GPU 温度/核心与显存时钟 D3DKMT 采集、引擎名称规范化与序号排序、专用总量含硬件保留（`qwMemorySize − DXGI DedicatedVideoMemory`）、DirectX 版本含 Feature Level、物理位置 PCI 解析、GPU 总内存与紧凑 `used/total`、移除硬件详情 Sheet 口径 |
| v1.12 | 2026-12-25 | 0.4-016 后续细化：正常运行时间展示统一为 `d:hh:mm:ss` |
| v1.13 | 2026-12-25 | 进程表分区折叠与汇总（`section:*` 折叠状态、分区标题聚合指标、搜索自动展开）；全单元格资源色热图（各热力列按四档阈值与资源主图色系着色，取消仅排序列琥珀连续渐变）；WTM 应用/后台/Windows 分组口径对照说明 |
| v1.14 | 2026-12-26 | ADR-0048：UWP 窗口归属（ApplicationFrameWindow 子 CoreWindow PID、DWM cloaked 排除）；打包应用 `pfn:`/`aumid:` 分组、包根优先级、包显示名与 PNG Logo 回退，保留旧可执行文件名分组与既有汇总/排序口径 |
| v1.15 | 2026-12-26 | 统一进程分组（ADR-0050）：身份优先级 Work Unit/包/AUMID/受控进程树/规范化路径；`pkg:`/`aumid:`/`exe:`/`proc:` 内部键与显示分离；PDH Work Unit 属主并行源、存活 owner/冲突回退、`IsProcessCritical`、分区规则与模型缓存/状态迁移 |
| v1.16 | 2026-12-26 | 任务管理器数值对齐：内存“已缓存”= Modified + ModifiedNoWrite + Standby（`SystemMemoryListInformation`，回退 `SystemCache`）；“已压缩”= `Memory Compression` 工作集（无进程时 0 MB）；磁盘活动时间 = `100 − % Idle Time`；容量 = 物理盘长度；类型按介质 SSD/HDD；页面文件修复 `ExistingPageFiles`/无盘符 `PagingFiles` 解析 |
| v1.17 | 2026-12-26 | 分组边界补强（ADR-0050）：系统宿主边界要求宿主名单 + Windows 目录路径（缺失路径保守按名单，Windows 目录外同名程序按普通程序）；AppxManifest 清单已知以清单为准，未知时同包族 ≥2 个 AUMID 推断多应用包；强身份根选择可见窗口 → 非 Session 0 用户会话 → 创建时间 → PID；可见窗口单行（含系统宿主）归入应用；可见窗口过滤排除无 `WS_EX_APPWINDOW` 的工具/owner 附属窗口与非最小化零尺寸窗口，保留最小化窗口 |
| v1.18 | 2026-12-26 | GPU 硬件保留显存（ADR-0051）：对齐 Windows 任务管理器，标称物理显存 = `qwMemorySize` 向上对齐 128 MiB 颗粒，保留 = 标称 − DXGI `DedicatedVideoMemory`；RTX 5060 Laptop 由 252 MB 改为 293 MB，AMD 610M 保持 26.2 MB |
| v1.19 | 2026-12-26 | Wi-Fi 连接类型经 WLAN API 读取 PHY 类型（802.11ac 等）；采样循环固定截止时刻并扣除采样耗时、采样线程 Normal 优先级；性能页正常运行时间按快照时间戳外推至绘制时刻，解决高负载下秒数跳跃和滞后 |
| v1.20 | 2026-12-26 | Latest-Truth 采样与新鲜度（ADR-0052）：源预算/发布截止、常驻源 worker/单飞、无 barrier 最新值发布、源级时间戳/新鲜度/基线重置、曲线缺测留空；网络 5 s 拓扑 TTL 与接口变化失效；Wi-Fi SSID/信号强度/DNS 展示；蓝牙只读指标（TTL 2 s/StaleAfter 5 s/UnavailableAfter 10 s，ADR-0053） |
| v1.21 | 2026-12-27 | 蓝牙仅 `RadioState=On` 时显示（Off/Disabled/Unknown 隐藏，ADR-0054）；已连接设备 PnP 电量属性只读展示（0–100 整数，缺失 `null`→`—`，不调用 GATT/`FromIdAsync`）；采集顺序约束扩展为设备枚举先于适配器/Radio/Win32 调用 |
| v1.22 | 2026-12-27 | 网络页 Wi-Fi 字段行（以太网隐藏 SSID/信号强度）、`IsWireless`/`HasWirelessStatus`、`FormatNetworkByteRate` 1000 进制字速率副行（概览/详情）、IPv6 单行显示；性能资源可用性显隐：无线需状态可读、GPU 需利用率有效读数、电池需存在且电量可读、蓝牙需开启，无网络适配器不再显示占位卡（ADR-0055） |
| v1.23 | 2026-12-27 | 指标准确性 M-01～M-06：M-01 GPU 整卡利用率按 `(LUID, phys, eng)` 同物理引擎跨进程求和后取最忙引擎（每进程仍取最忙单实例，clamp 0–100）；M-02 CPU 频率统一快照源、约 700 ms PDH 采样、`max(3 × 700 ms, 2.5 s)` 新鲜度、过期/失败回退 `CallNtPowerInformation`、基准频率注册表→PDH→`MaxMhz` 解析一次、详情字段改“当前频率（平均）/ 基准频率”并移除硬件概览实时频率；M-03 磁盘百分比模式保留实际读写吞吐；M-04 网络全双工/多适配器语义说明；M-05 NPU 待 Win11 实机验证（当前保持 max）；M-06 修正 CPU 标准 % 实现文字、SMART 仅 NVMe、Wi-Fi 信号非 RSSI、共享显存可重复计入与对照容差 |
| v1.24 | 2026-12-27 | 32 位进程识别与标识（ADR-0060）：优先 `IsWow64Process2`，句柄失败回退真实映像 PE `Machine`/CLR `CorFlags`（IL-only AnyCPU 不猜测）；分组行按主程序位数标识、子行各自；名称列/悬停/无障碍/详情统一 `32 位` 描边徽章 |
| v1.25 | 2026-12-27 | 隐藏 System Idle Process（PID 0）：PID 0 仅表示内核空闲时间，不计入 `Cpu.ProcessCount`、进程列表/底栏/托盘计数、分组/分区汇总、历史 Top 进程/生命周期/事件顶级进程、CLI `processes` 与 MCP `list_processes`；原始 `ProcessSnapshot` 保留 PID 0 行用于空闲核算/图标，空闲比例由整机 CPU 利用率与性能图体现 |
| v1.26 | 2026-12-27 | CPU 当前速度改取 PDH `Processor Information(_Total)` 的 `Processor Frequency × % Processor Performance ÷ 100`（与 Windows 任务管理器“速度”同源；逐核卡片仍按 `group,cpu` 实例独立计算，详情字段改“当前频率 / 基准频率”）；内存组合条改为 使用中/已修改/备用/空闲 四互斥段（`已修改=Modified+ModifiedNoWrite`、`备用=Standby 全部优先级`、`空闲=Zero+Free`、`使用中=已用−已修改`），新增 `ModifiedBytes/StandbyBytes/FreeBytes`，硬件保留不计入条内 |
| v1.27 | 2026-12-27 | GPU 进程显存契约：按 `(pid, luid)` 去重（同一适配器重复 PDH 实例取最大值），不同 LUID 适配器显存相加为进程总显存，避免重复累加或漏算多适配器（验证记录 §61） |
