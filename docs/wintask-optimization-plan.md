# WinTask 综合优化方案：实时采样、应用分组收尾、蓝牙只读页与数据新鲜度（v4.0）

| 项目 | 内容 |
|---|---|
| 文档版本 | v4.3（2026-12-27，v4.0 最优方案已实施；ADR-0054 蓝牙可见性/电量、ADR-0055 网络页与设备性能卡显隐） |
| 状态 | 已实施（2026-12-26）：RT-01～RT-09、GR-04、GR-05、BT-01～BT-05 落地；BT-06 自动化/探针/AOT/发布门禁已执行，Win11 实机与无线电开启硬件矩阵待物理环境；GR-01/02/03 按证据条件保持现状（仅只读探针/扩展缝），GR-06 待物理 Win11 环境；详细结果与未验证项见 [0.4.0 验证记录](wintask-0.4.0-verification.md) §41 |
| 目标版本 | 0.4.0 后续批次与 0.5.0；按 `0.x.0` 逐项叠加，`0.x.y` 仅处理缺陷/安全/小体验 |
| 合并来源 | [ADR-0050](adr/0050-win11-aligned-identity-and-tree-grouping.md)、[性能页蓝牙支持方案](wintask-bluetooth-plan.md)（两份均已改为跳转归档）；原优化方案 v3.0（本文件前身） |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[任务与验收表](wintask-task-list.md)、[历史优化任务清单](wintask-optimization-task-list.md)、[指标定义](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[安全与 IPC 设计](wintask-security-ipc-design.md)、[0.4.0 验证记录](wintask-0.4.0-verification.md)、[ADR 索引](adr/README.md) |
| 核心原则 | 最新真实数据优先；采样与 UI 解耦；单源故障隔离；不伪造 0、不插值；标准权限；零遥测；NativeAOT 与裁剪零警告；最小必要依赖 |
| 后续性能优化 | 2026-12-27 整体热路径优化（分组模型按身份重绑复用、应用视图去临时数组、进程表增量刷新/值键控渲染缓存、PDH/ETW/网络采集去分配）见 [ADR-0059](adr/0059-hot-path-reuse-incremental-ui-and-allocation-reduction.md) 与 [验证记录 §50](wintask-0.4.0-verification.md)；本方案 v4.0 任务清单保持已实施归档 |

---

## 0. 结论与最优建议

1. **实时采样（RT）是 P0 主工程。** 先落地 RT-01 的源级诊断与故障注入基线、RT-02 的网络热路径 TTL 缓存，再完成 RT-03～RT-06（源预算、常驻 worker、单飞邮箱、无 barrier 最新值发布、源级时间戳与真实速率），随后以 RT-07/RT-08 收口 UI 新鲜度与极端负载门禁；RT-09 作为低风险信息补齐可与核心并行，但与 RT-02 同改网络适配层时需要协调顺序。根本原因是当前每拍 `Task.WhenAll` 全局 barrier、全局 2000 ms 预算与每拍临时线程会让最慢源决定整份快照的发布时间，且单源耗时与速率无法按真实时间解释。
2. **分组剩余项按风险分级处理。** GR-04（Work Unit owner PID 复用竞态）与 GR-05（清单读取失败时的重试与可观测性）可立即实施；GR-01（`WS_EX_NOACTIVATE` 窗口过滤）与 GR-02（COM 窗口 AUMID）没有 Win11 实机差分证据前不直接改行为，先做只读探针与取证；GR-03（26H2 统一类别）只保留 `IApplicationGroupProvider` 扩展缝，等待公开、可验证的提供者；GR-06 在物理 Win11 23H2+ 环境到位后完成 UWP、多虚拟桌面、200% DPI、Narrator 与 IME 实机核验。
3. **蓝牙（BT）必须先过依赖与 AOT 闸门。** BT-01/B0 在正式工程与 `PublishAot` 发布物上验证 WinRT 投影、TFM、Radio、双 selector 与 AEP 属性数组封送；不通过就停止并回滚依赖改动，不引入手工 ABI、外部进程或未公开接口。通过后再按 BT-02/BT-05 骨架与 Headless、BT-03/BT-04 正式采集与按需缓存、BT-06 全门禁的顺序实施，并作为独立功能增量交付，不混入正确性修复提交。
4. **已落地项不回炉为优化任务。** 固定截止调度基础、`Task.Run` 清零、内存/磁盘/GPU 口径对齐、Wi-Fi PHY 类型、UWP/打包应用身份聚合、Catalog 校验与应用分组主体规则均为现状基线；7 天 soak 与空闲工作集低于 80 MB 已有人工实机确认记录，不再按旧 ADR 文本列为待办，但任何新增改动仍要按既有门禁复测。
5. **不制造“看起来实时”的假象。** 允许极端负载下单个源标旧或不可用并按截止发布；禁止以历史快照队列、插值曲线、旧值冒充新鲜或伪造 0 的方式掩盖延迟。

---

## 1. 合并范围、现状与总览

### 1.1 文档职责与归档关系

| 文档 | 合并后的职责 |
|---|---|
| [wintask-optimization-plan.md](wintask-optimization-plan.md)（本文件） | 唯一综合方案；包含实时采样与新鲜度、应用分组剩余项、只读蓝牙页、统一架构、实施顺序、验收与回滚 |
| [ADR-0050](adr/0050-win11-aligned-identity-and-tree-grouping.md) | 保留决策索引与跳转；完整规则摘要见本文件 §3.2，剩余收尾任务见 §6 |
| [wintask-bluetooth-plan.md](wintask-bluetooth-plan.md) | 保留合并说明与跳转；完整设计见本文件 §3.3、§7 |
| [wintask-optimization-task-list.md](wintask-optimization-task-list.md) | 历史任务清单，保留归档；仅用于追溯，不再作为最新任务来源 |

- 原 ADR-0050 的分组规则决策继续生效；其“未验证/延期”中的 7 天 soak 与空闲工作集门禁已由 [0.4.0 验证记录](wintask-0.4.0-verification.md) 中的人工实机结论关闭，其余项统一转入 §6 的 GR 任务跟踪。
- 原蓝牙方案 v2.0 的逐项审计结论全部保留在本文件中，不另行维护第二份规格。
- 历史 36 项优化总览已在原方案 v2.0/v3.0 审计中清理；本文件重新盘点后只保留当前仍未完成或需要条件触发的项，已在 §1.2 列出的实现不再重复立项。

### 1.2 已落地基线（不再作为优化任务）

**采样与异步基础**

- `SamplingCoordinator` 已具备固定截止时刻调度 `PlanNextTick`：按单调时钟绝对边界开始下一拍，扣除单拍采样耗时；错过的拍点重同步，不累计漂移、不补拍。
- 采样线程使用 `ThreadPriority.Normal`；性能页运行时间通过 `LiveClock` 按单调时间外推，不等待下一拍快照才更新相对时间。
- 全部 `Task.Run` 已清除，源码与测试由 `ArchitectureTests` 的 `Task_run_is_forbidden_in_source_and_tests` 守卫；同步 Win32/PDH/SQLite 适配器通过 `DedicatedAsync` 专用线程异步桥接，天然异步路径（管道、计时器、延迟、流）直接 await。
- 单源耗时基线（原方案记录的本机标准权限探针，仅作剩余优化的对照）：进程快照中位数 8.2 ms（最大 45.4 ms）、GPU 4.4 ms、磁盘 0.37 ms、网络 4.1 ms、Work Unit 0.16 ms、电池 0.02 ms；硬件信息 380.8～556.2 ms，属懒加载缓存源，不在每拍路径。后续必须在实施前重测并归档新基线。

**数据对齐（原任务管理器差异项已完成，保留为回归约束）**

- 已缓存内存改为经 `NtQuerySystemInformation(SystemMemoryListInformation=80)` 读取 Modified + ModifiedNoWrite + Standby 全部优先级，查询缓冲使用完整 22 个 `ulong`（176 字节）；已压缩内存按 `Memory Compression`/`MemCompression` 工作集读取，无该进程时显示 `0 MB` 而非未知。
- 磁盘活动时间改为 `100 - % Idle Time`；磁盘容量使用 `IOCTL_DISK_GET_DRIVE_GEOMETRY_EX` 的物理长度；NVMe 介质类型显示 SSD；页面文件根路径同时解析 `PagingFiles` 与 `ExistingPageFiles`。
- GPU 硬件保留显存按 128 MiB 颗粒对齐标称容量后减去 DXGI 专用显存（ADR-0051）；NVIDIA 实测 293 MiB、AMD 实测 26.2 MiB。
- WLAN 连接类型已通过本机 WLAN API 读取 PHY 类型并显示 `802.11ac`；Wi-Fi SSID、信号强度与 DNS 展示仍缺，归入 RT-09。
- 分组与身份规则见 §3.2；UWP/打包应用身份、Catalog 签名校验、窗口归属与分区规则均已实现。

**人工验证结论**

- 0.4.0 验证记录载明：7 天 soak 未发现问题；空闲工作集可降至 80 MB 以下，满足既有 ≤80 MB 空闲工作集门禁（未记录精确数值，不补写推测值）。
- 部分真实窗口体验（200% DPI、Narrator/NVDA、中文 IME、真实 Win11 多虚拟桌面与 UWP 窗口）仍缺物理机专项核验，归入 GR-06；不能以离屏/合成测试代替实机结论。

### 1.3 待优化项总览与优先级

| 编号 | 项 | 优先级 | 当前问题 | 最优建议摘要 | 主要依赖 |
|---|---|---|---|---|---|
| RT-01 | 源级诊断与故障注入基线 | P0 | 缺每源耗时/年龄/丢拍指标；无法先复现全局等待 | 先加分配有界计量与确定性注入夹具，再改架构 | 无 |
| RT-02 | 网络热路径 TTL 与拓扑缓存 | P1 | 每拍读接口/地址/驱动元数据，热路径偏重 | 每拍只读计数器；拓扑缓存 5～10 s，接口集合变化立即失效 | 与 RT-09 协调 |
| RT-03 | 源预算与发布截止 | P0 | 全局 2000 ms 预算大于 0.5/1 s 间隔；无强制发布截止 | 源预算 `min(interval×40%,300 ms)`，发布截止 `min(interval×50%,400 ms)` | RT-01 |
| RT-04 | 常驻源 worker 与单飞邮箱 | P0 | 每源每拍创建临时线程；慢源阻塞且无法隔离 | 动态源常驻专用线程、单飞、pending 合并、序号覆盖 | RT-03 |
| RT-05 | 无 barrier 最新值发布器 | P0 | `Task.WhenAll` 全局 barrier；最慢源决定整份快照 | 截止发布各源最新槽；迟到结果 50 ms 合并补发；只留最新快照 | RT-04 |
| RT-06 | 源级时间戳、状态与真实速率 | P0 | 全源共用拍时间戳；速率用协调器间隔 | 源内按实际单调时间差算速率；标 Fresh/Stale/Unavailable；失败重置基线 | RT-05 |
| RT-07 | UI 新鲜度与无积压消费 | P1 | 只有全局过期标记；迟到结果无法及时反映 | UI 只消费最新快照；按源状态/年龄展示；缺测留空不插值；遵循 ADR-0035 | RT-06 |
| RT-08 | 极端负载、0.5 秒档与探针门禁 | P0 | 无 100% CPU/IO 与故障注入验收证据 | 注入阻塞/永不返回/异常；受控压测 0.5 秒档；归档原始数据 | RT-03～RT-07 |
| RT-09 | Wi-Fi SSID、信号强度与 DNS 展示 | P1 | 只有 PHY 类型；SSID/信号/DNS 缺失 | 复用同一 `WlanQueryInterface` 结果读取 SSID/信号；补 UI 展示 | RT-02 协调 |
| GR-01 | `WS_EX_NOACTIVATE` 窗口过滤 | P2（条件） | 未过滤；缺少 Win11 差分证据 | 先只读探针取证，再决定是否按窄规则过滤 | 物理 Win11 环境 |
| GR-02 | COM 窗口属性 AUMID | P3（条件） | 仅用公开进程级 AUMID，窗口级路径暂缓 | 暂缓；仅当实机证明存在实质缺口才立 COM 专项 ADR | GR-06 证据 |
| GR-03 | 26H2 统一类别提供者 | P3（条件） | 只有 `IApplicationGroupProvider` 扩展缝 | 保留扩展缝，等待官方公开提供者，不逆向猜测 | 官方公开契约 |
| GR-04 | Work Unit owner PID 复用竞态加固 | P1 | PDH 读取与快照之间 owner PID 可能被复用 | 快照内校验 owner 创建时间不晚于 host；记录拒绝诊断 | 无 |
| GR-05 | 清单未知时的保守分组与重试 | P1 | 清单读取失败且只观测到一个 AUMID 时保持 `pkg:` | 保持保守语义；后台有限重试与负缓存 TTL；第二 AUMID 自动拆分 | 无 |
| GR-06 | Win11/UWP/多桌面/DPI/无障碍实机核验 | P1（待环境） | 未在真实 Win11 多桌面、UWP、200% DPI 等环境核验 | 物理 Win11 23H2+ 矩阵取证；差异写入验证记录；按证据修复 | 物理 Win11 环境 |
| BT-01 | B0 约束、依赖与 AOT 可行性闸门 | P0 闸门 | 无蓝牙代码；WinRT 约束未落到 ADR/守卫 | 写 ADR/守卫；最小 TFM/投影尝试；正式工程 + `PublishAot` 探针；失败即停 | 无（先做） |
| BT-02 | Domain/Engine 模型与可选采样接入 | P1 | 无蓝牙 Domain 模型/源接口 | 最小只读模型与 `IBluetoothSource` 可选缝，无 WinRT 引用 | BT-01 |
| BT-03 | Windows 蓝牙采集源 | P1 | 无采集实现 | WinRT 取适配器/Radio/双 selector/AEP，Win32 补名称/厂商/可连接/可发现；严格去重分类 | BT-01、BT-02 |
| BT-04 | 按需激活、TTL 缓存与单飞 | P1 | 无激活/TTL/失败状态机 | 仅性能页可见时刷新；TTL 2 s；单飞；非活动零 WinRT 调用 | BT-02、BT-03 |
| BT-05 | 性能页蓝牙只读 UI 与本地化 | P1 | 无蓝牙资源卡/页头/列表/统计 | 参考图结构；无图表、无概览/详情分段、无写操作；脱敏与中英文 | BT-02；BT-03 数据 |
| BT-06 | 蓝牙测试矩阵、AOT/性能门禁与收口 | P1 闸门 | 无蓝牙验证证据 | 单测/Headless/实机矩阵/AOT/性能/文档全门禁；独立回滚 | BT-01～BT-05 |

---

## 2. 依据、约束与保证边界

### 2.1 实时采样的设计约束对照

| 来源 | 调度与并发约束 | 对 WinTask 的直接启示 |
|---|---|---|
| Windows 任务管理器（微软文档、公开界面行为与设计对照） | `WM_TIMER` 为低优先级消息，计时器精度受系统时钟与消息循环影响；默认约 1 秒刷新，忙时合并拍点而非补播历史；性能图是固定 60 秒窗口覆盖绘制；GPU 页数据来自内核 VidMm/VidSch，速率类指标依赖计数器差值 | 采用固定截止拍点、忙时丢拍不补拍、最新值覆盖；但 WinTask 必须为慢源、隔离与源级新鲜度补齐比任务管理器更可解释的契约 |
| 调度隔离约束 | 独立采样源按固定节拍触发并记录真实经过时间；慢源不得阻塞其他源或 UI 通知路径；UI 仅接收通知后读取最新状态 | 固定节拍与执行耗时解耦、真实 elapsed 算速率、无负载通知 + UI 拉取最新状态；WinTask 使用常驻源 worker + 最新槽隔离慢源 |
| Windows PDH / PerfMon | 速率计数器至少需要两次采样，按两次真实时间戳计算；建议采样间隔至少 1 秒；格式化值内部保留前值 | 每个源自带前值与真实时间戳；源恢复/失败时重置基线，首拍不输出速率 |
| Windows ETW / WPR | 每处理器有界缓冲区；消费跟不上时丢事件并计数 `EventsLost` / `RealTimeBuffersLost`；实时缓冲有限，推荐 `FlushTimer` 调优 | ETW 适合进程/网络事件增量并暴露丢失统计，不作为“每秒快照必须完整”的骨架 |
| 超时与新鲜度约束 | 探测周期固定，超时预算小于间隔；超时即失败、不补采；样本携带时间戳，陈旧数据显式标记处理 | 超时预算必须小于刷新周期；宁可标陈旧也不伪造新鲜或补历史 |
| 采集与绘制解耦约束 | 采集与绘制同线程会互相拖慢并拉长周期；采样、发布与渲染需各自有界、互不阻塞 | 采集与绘制分离；WinTask 维持采样与 UI 解耦 |

提炼为 Latest-Truth 六原则：**固定节拍、单源单飞、慢源隔离、最新值发布、真实时间与来源、极端状态可解释降级**。

### 2.2 应用分组与蓝牙的公开接口依据

**应用分组**

- 依据公开只读接口与系统行为：PDH `\Work Unit(*)\Host Process ID` 与 `App Owner Process ID`、打包应用包族名/包全名/AUMID 与清单、`GetApplicationUserModelId`、`IsProcessCritical`、DWM cloaked/窗口样式/矩形、`ApplicationFrameWindow` 与 `Windows.UI.Core.CoreWindow` 归属、规范化完整路径和会话。
- ADR-0050 的规则目标是“最接近 Win11”，不是逐条复刻未公开实现；对公开接口无法证明的窗口过滤与 26H2 类别，采用保守回退、保留扩展缝并用 Win11 实机差分验证，不做逆向猜测。
- 不引入运行期反射、`dynamic`、WMI、EF、第三方身份识别库或新增服务/驱动。

**蓝牙（官方接口事实与原方案本地探针）**

| 事项 | 官方事实或已观察结果 |
|---|---|
| 桌面应用可用性 | `Windows.Devices.Bluetooth` 支持 Win32 桌面应用；未打包桌面应用无需 manifest 声明；打包应用需要 `bluetooth` capability |
| 经典接口与 BLE | `BluetoothFindFirstDevice` 不查找 BLE 设备；BLE 必须走 WinRT `BluetoothDevice`/`BluetoothLEDevice` 路径 |
| 只读 Radio | `Radio` 枚举与 `State` 读取无需 `RequestAccessAsync()`；权限只影响 `SetStateAsync` 等修改操作 |
| 原生架构 | `BluetoothAdapter.GetRadioAsync` 要求原生架构匹配；x64 发布物用 x64，ARM64 后续发布必须原生 ARM64 构建 |
| AEP 属性 | `DeviceInformation.FindAllAsync(selector, additionalProperties)` 可查询 `System.Devices.Aep.DeviceAddress`、`System.Devices.Aep.IsConnected`、`System.Devices.Aep.Bluetooth.Cod.Major`、`System.Devices.Aep.Bluetooth.Le.Appearance` |
| Win32 补充信息 | `BluetoothGetRadioInfo` 提供名称/地址/厂商编号；`BluetoothIsConnectable`/`BluetoothIsDiscoverable` 提供可连接/可发现状态，存在驱动/状态滞后可能 |
| 本机只读探针（Win10 19045 x64，标准用户） | `BluetoothAdapter.GetDefaultAsync()`、`GetRadioAsync()`、`GetRadiosAsync()` 可用；正式 csproj 下 `FindAllAsync(selector, properties)` 返回经典 2 个 + LE 1 个，按地址去重 2 个，`IsConnected=False`，与参考截图“0 已连接 / 2 已配对”一致；无线电 Off 时仍可枚举配对设备 |
| 已发现风险 | 文件式 C# 探针调用 `FindAllAsync(selector, string[] props)` 出现 `InvalidCastException 0x80004002`，正式 csproj 通过，B0 必须复验；无线电 Off 时 `BluetoothDevice.FromIdAsync` 报 `0x800710DF`、`BluetoothLEDevice.FromIdAsync` 抛 `NullReferenceException`，因此首版禁用 `FromIdAsync`；无线电开启后的连接状态、BLE 连接切换、休眠恢复仍需真机对照 |

官方参考：[Windows.Devices.Bluetooth Namespace](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth?view=winrt-26100)、[BluetoothAdapter](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothadapter?view=winrt-26100)、[BluetoothLEDevice](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothledevice?view=winrt-26100)、[Radio](https://learn.microsoft.com/en-us/uwp/api/windows.devices.radios.radio?view=winrt-26100)、[BluetoothFindFirstDevice](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice)、[Bluetooth functions](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-functions)、[Devices properties](https://learn.microsoft.com/en-us/windows/win32/properties/devices-bumper)。

### 2.3 硬约束与保证边界

- 默认标准权限；不新增常驻服务、内核驱动、WMI、管理员默认权限或第三方蓝牙库；零遥测；日志脱敏且不记录命令行、用户名、URL 参数、文件路径或蓝牙设备名/地址。
- 禁止 `Task.Run`；禁止运行期反射、`Type.GetType`、`dynamic`、EF Core、Newtonsoft、WMI/System.Management；JSON 使用 `JsonSerializerContext` 源生成；互操作用 `LibraryImport` 且声明仅放在 `src/WinTask.Windows/Interop/`；不修改 AwAUI 源码。
- WinRT 依赖仅在 BT-01 通过 ADR 与自动化守卫后允许存在于 `src/WinTask.Windows/Bluetooth/`；Domain/Engine/UI/Storage 与 Desktop 业务代码不得引用 WinRT 类型；禁止把 WinRT 对象带入 Domain 模型或跨层缓存。
- 保留现有 CLI/MCP JSON 兼容（`schemaVersion=1`）；新增源级时间戳/状态、蓝牙模型与诊断字段不得改变既有字段位置或既有外部契约；新增字段只在内部快照、UI 与本地诊断使用，外部扩展需另立 ADR。
- 性能门禁不回退：冷启动 ≤400 ms、热启动 ≤150 ms、切页 ≤50 ms、1000 行滚动 P95 ≤16.7 ms、排序 ≤100 ms、选中/键盘 ≤16 ms、UI tick ≤4 ms、空闲 CPU ≤0.2% 单核、空闲工作集 ≤80 MB（目标 60 MB）；测量采用同机预热 1 次 + 正式至少 5 次取 P95，原始数据随版本归档，缺数据或未执行不算通过。
- **保证边界**：Windows 用户态没有硬实时保证，同步驱动或内核调用可能无限阻塞。本方案不承诺“CPU/IO 100% 或驱动挂死时所有源必在 1 秒内返回”；严格保证的是：调度节拍不累计漂移、错拍不补、单源隔离、到发布截止必发布已有真实结果、慢源按真实年龄降级、旧结果不覆盖新结果、源恢复后重置基线并自动回到正常状态、UI 永不等待采样且不积压历史快照。

---

## 3. 统一目标架构

### 3.1 实时采样与最新真实数据（Latest-Truth）

#### 3.1.1 固定节拍调度与预算

- 独立调度线程按单调时钟维护 `nextDeadline = T0 + k × interval`；支持前台 0.5/1/2/5 秒与后台 5 秒、暂停与恢复；调度线程只发触发信号与拍序号，不执行源采样、历史写入或 UI 重绘。
- 时间预算采用统一公式，禁止按全局固定大超时兜底：
  - `sourceBudget = min(interval × 40%, 300 ms)`（1 秒档 300 ms；0.5 秒档 200 ms；2 秒及以上档 300 ms）。
  - `publishCutoff = min(interval × 50%, 400 ms)`（1 秒档 400 ms；0.5 秒档 250 ms；2 秒及以上档 400 ms）。
- 到 `publishCutoff` 必须发布：未完成源保留上次真实值与原始时间，覆盖 `Stale` 状态；从未成功或超过最大可接受年龄的源为 `Unavailable`。调度线程错过拍点时跳过已错过的拍并重新对齐当前时钟，不补拍、不连续追帧；记录 `DroppedTickCount` 与 `TickSlipMs`。
- `SamplingOptions.SourceBudgetMs` 的旧 2000 ms 语义仅作为内部测试/回滚字段保留，不再驱动新的每拍调度；新增策略不得通过 UI 配置暴露。

#### 3.1.2 源分级、TTL 与隔离边界

| 源层级 | 代表源 | 调度方式 | 约束与策略 |
|---|---|---|---|
| 核心每拍源 | Nt 进程快照（进程 CPU/内存/磁盘计数）、系统 CPU、系统内存 | 每拍 | 预算内完成；正常 P99 目标 < 50 ms；单源故障不阻塞发布 |
| 动态每拍源 | GPU、设备磁盘、适配器网络、Work Unit、电池 | 每拍（Work Unit 可按 1～2 秒） | 未达预算沿用上次真实值并标 `Stale`；下一拍继续，不积累在途任务 |
| 事件驱动源 | ETW 网络、ETW 进程生命周期 | 事件触发 | 不占每拍预算；保留事件丢失计数；无事件时按既有语义显示真实 0 或 N/A |
| 低频/静态源 | 硬件概览、SMBIOS、磁盘/网卡拓扑、驱动版本/日期、CPU 拓扑、地址/DNS 元数据 | TTL 5～30 秒或显式刷新 | 不进入每拍关键路径；接口上下线可提前失效；失败保留上次元数据并在诊断标记 |
| 按需/TTL 源（蓝牙） | 蓝牙适配器/Radio/设备列表 | 仅性能页可见时刷新，TTL 默认 2 秒 | 非活动态零调用；不复用每拍动态源的常驻 worker；通过缓存槽接入最新值发布 |

- 网络热路径：每拍只调用 `GetIfTable2` 读取计数器；`GetAdaptersAddresses`、驱动注册表、接口过滤/排序、WLAN 静态元数据走 5～10 秒拓扑/元数据缓存。由于每拍已经读取接口表，可比较 `InterfaceLuid`/`OperStatus` 集合变化触发缓存立即失效，避免额外轮询回调线程。
- GPU/磁盘：适配器与设备枚举只做一次；PDH 会话、D3DKMT 句柄常驻；磁盘/卷/设备元数据沿用 5 秒拓扑刷新；SMART/健康/温度维持独立低频路径；硬件信息保持懒加载后台缓存。
- 采样热路径禁止：每拍创建线程、注册表/文件系统/磁盘扫描、同步日志写入、历史数据库写入、UI 绘制、无界集合分配。

#### 3.1.3 源级样本契约、真实速率与新鲜度

```text
SourceSample<T> {
    Value,
    SourceSequence,                 // 源内单调递增序号
    SampledStartedAtMonotonic,     // 源内实际开始读数的单调时间
    SampledCompletedAtMonotonic,   // 源内实际完成的单调时间
    SampledAtUnixMs,               // 对应墙上时间，仅用于展示/对照
    Status: Fresh | Stale | Unavailable,
    ErrorCode,                     // 可选；预期失败映射 WinTaskError，异常只用于缺陷
    RefreshPolicy                  // 该源的期望周期/StaleAfter/UnavailableAfter
}
```

- 速率指标在源内计算：`Δcounter / (本次读取单调时间 - 上次成功读取单调时间)`，不再使用协调器名义拍间隔；PDH/GPU/网络/磁盘/进程 CPU 使用各自前值与真实时间戳。
- 源基准重置：超时、失败、暂停恢复、进程重建/PID 复用、源恢复或前次样本不完整时，重置该源前值与基准时间；首个有效样本的速率保持 `N/A`，不得拿坏基线出值。
- 新鲜度策略按源配置，默认 `StaleAfter = max(2 × expectedInterval, 2.5 s)`；超过 `UnavailableAfter` 后依赖该源的数值显示 `—`/N/A，不按 0 参与聚合或排序。蓝牙等按需源使用独立策略（建议 TTL 2 秒、`StaleAfter` 5 秒、`UnavailableAfter` 10 秒，最终在 BT-04 固化并由测试锁定）。
- 快照聚合只累加状态有效、未过期的成员；过期成员不按 0 求和；`N/A` 永远排在最后（升降序一致）；首拍速率保持 N/A。
- 源级新鲜度元数据优先作为快照的内部/侧挂状态（按快照序号关联，JSON 忽略或本地诊断专用），不改变既有 CLI/MCP 字段与顺序；适配 AOT JSON 源生成。

#### 3.1.4 无 barrier 最新值发布与 UI 消费

- 发布器不再等待全部源：每源完成时按序号仅写入自己的最新提交槽；到 `publishCutoff` 用各源最新槽合成不可变快照并发布。迟到源完成后在 50 ms 合并窗口内最多触发一次补充发布，不阻塞下一拍。
- 发布时复制/冻结需要发布的数据，发布后源 worker 不得再修改快照内对象；沿用 `ProcessColumns` + `SnapshotPool`/`SnapshotLease` 的池化不可变模型，最后持有者归还池。
- 序号规则：完成结果序号小于等于已发布序号则丢弃；旧结果永不覆盖新结果；同源同一时刻最多一个在途采样。
- `SnapshotStore` 只保留最新可用快照；UI 每次刷新只租用当前最新快照，渲染慢就丢帧，不建立历史快照队列。历史记录与持久化由独立后台消费者按自己的节奏读取已发布快照，不阻塞采样或 UI。
- 性能页/曲线按源时间戳落点；缺测留空，不插值；运行时间等相对值在绘制时按单调时间外推。UI 线程只做渲染与轻量格式化，不执行源采样、PDH、SQLite、注册表或文件扫描。
- UI 新鲜度契约遵循既有 ADR-0035，不恢复进程页过期横幅或整页置灰：正常数值外观不变；源级陈旧/不可用优先体现在状态栏/诊断面板/悬停详情/本地探针，超过最大可接受年龄的数值显示 `—`；曲线缺测留空。不要为每个源增加噪音式常驻徽章。

#### 3.1.5 极端状态行为契约

| 场景 | 必须表现 |
|---|---|
| CPU 100% | 调度器/源 worker 常驻专用线程，不依赖共享线程池；错拍跳过不补；每拍到截止发布已有结果；慢源标旧；UI 不被采样等待阻塞 |
| 磁盘 IO 100% | 每拍热路径不读写磁盘；拓扑/硬件/驱动元数据走 TTL；PDH/SQLite/磁盘慢调用只阻塞各自 worker；核心快照继续发布 |
| 单个内核/驱动调用挂起 | 源 worker 隔离；到发布截止发布并标旧/不可用；不创建新 worker 堆积、不无限重试；调用返回后下一拍恢复并重置基线 |
| 0.5 秒档 | 每拍动态源预算 200 ms、发布截止 250 ms；静态源不占每拍预算；未达预算辅助源按 TTL 降级或标旧 |
| 暂停/后台/最小化 | 保持前台 1 秒/后台 5 秒/暂停语义；恢复对齐下一截止，不补发暂停期间拍次 |
| UI 渲染慢 | 采样照常运行；UI 消费最新快照并丢弃中间帧；不出现历史样本积压或内存增长 |

#### 3.1.6 本地观测与诊断

- 每源记录：`SourceDurationMs`（P50/P95/P99）、`SourceStartLagMs`、`FreshAgeMs`、`TickSlipMs`、`DroppedTicks`、`CoalescedTriggers`、`StaleSourceCount`、`WorkerRestarts`，以及拒绝/重置原因计数。
- 通过现有本地诊断/`--probe-output` 输出摘要；零遥测；追加输出不得破坏既有探针字段。探针同时输出每源时间戳与状态，便于和任务管理器/`Get-Counter` 对照。

### 3.2 应用分组与身份规则（已落地基线）

以下规则来自 ADR-0050，已在现有实现中生效；本文件不再把它们重复列为实施任务，只列出后续扩展必须遵守的边界（剩余项见 §6）。

#### 3.2.1 身份优先级与内部键

```text
Work Unit 归属 > MSIX 包身份（PFN/AUMID） > 显式 AUMID > 校验后的进程树 > 规范化完整 exe 路径（+会话）
```

- **Work Unit**：`PdhWorkUnitSource` 读取 `\Work Unit(*)\Host Process ID` 与 `\Work Unit(*)\App Owner Process ID`，按实例名配对计数器的整数值，不信任实例名中的 owner 片段；仅接受有效整数 PID、`host != owner`、宿主唯一且无冲突 owner 的映射，忽略无效/非有限/越界/冲突/自环实例。Engine 在当前快照校验宿主与 owner 均存在、非系统宿主，沿 owner 链解析最终组键（最多 8 跳并拒绝环）；有效宿主使用 owner 的最终身份并记 `WorkUnitOwnerPid`；owner 退出、缺失、成环或无效时自动回退 host 自身包/路径身份，不永久缓存 owner PID。有效 Work Unit 可覆盖打包 host 的包身份；系统宿主不因 Work Unit/包身份与普通应用合并。
- **包身份**：单应用包键为 `pkg:<PackageFamilyName>`；多应用包且存在 AUMID 时用 `aumid:<AUMID>`；仅有显式 AUMID 的未打包应用也用 `aumid:<AUMID>`；查询失败返回空并回退后续优先级。`PackageManifestInfo.IsKnown` 区分已解析清单与读取失败；已知清单的 `IsMultiApp`（可见应用数 > 1）为权威。清单未知且未标记多应用时，当前快照内按包族名聚合同族 AUMID：出现 ≥2 个不同 AUMID 推断为多应用包并按 `aumid:` 拆分；只观察到一个 AUMID 时保守保持 `pkg:`；清单已知为单应用时不受推断影响。
- **路径兜底**：`PathKeyFor(path, sessionId)` 对新规范化完整路径生成 `exe:<session>:<normalizedPath>`；缺失路径时不得按同名进程全局合并，必要时分配 `proc:<session>:<pid>:<creation>` 单例回退键。
- **关键进程**：`WindowsProcessMetadataResolver` 在已有进程句柄上调用 `IsProcessCritical`，写入 `ProcessMetadata.IsCritical` 与 `ProcessFlags.Critical` 位；查询失败保持未知，不伪造 false/true。
- **列与缓存**：`ProcessColumns` 持有 `GroupKeys`、`IdentitySources`、`WorkUnitOwnerPids`；`ProcessMetricsTracker` 对规范化路径/包键使用驻留有界缓存。

#### 3.2.2 受控进程树、组构建与显示分离

- `ProcessViewLogic.ProcessGroupingModel` 对每份快照/分组模式只构建一次：
  1. 强身份（`pkg:`/`aumid:`/有效 Work Unit owner）相同者先归桶；系统宿主边界要求命中宿主名单且路径位于 Windows 安装目录下，路径缺失时保守按名称判定；Windows 目录外的第三方同名 exe 视为普通程序，可正常参与包/Work Unit/树分组。
  2. 根选择确定性：真实可见窗口优先 > 非 Session 0 用户会话优先 > 更早创建时间 > 更小 PID；强身份成员原因记为根/`PackageIdentity`/`AppUserModelId`/`WorkUnitOwner`，同键回退成员记 `SameExecutable`。
  3. 有效父子链要求父存在、非自环、父创建时间不晚于子、父不是系统宿主/Explorer shell 边界；强身份子进程不接入普通父树；打包父进程只能接入包目录内普通后代；Work Unit/AUMID 强根可带普通后代；普通后代跟随树根。
  4. 可见窗口入口按强身份/路径键合并，再遍历普通后代；后台树独立成组（`GroupRoot` / `SameExecutable` / `ChildProcess`），≥2 成员可折叠、单成员平铺；独立后台树之间不按 exe 名或相同路径全局合并；仅当已有可见应用组时，同路径后台树作为其后台成员归入。
  5. 系统宿主始终独立单行，不被吞并；循环/剩余行按单例兜底，保证每个进程只出现一次。
- 显示与内部键分离：标题/名称沿用 `ApplicationName > DisplayName > 文件基名` 与 Session 0 主程序选择；`pkg:`/`aumid:`/`exe:`/`proc:` 不写入 `Name`/`DisplayName`/`ApplicationName`/`GroupName`；详情“分组”显示友好标题；图标颜色键由显示名/旧包键推导，内部键变化不影响配色。
- 模型缓存与状态迁移：`AppModel` 以快照引用 + `GroupingMode` 缓存模型；搜索/排序/折叠/分区/语言切换只投影；新快照或切换分组方式才重建。`RefreshFromSnapshot` 用旧/新 `ProcessKey -> GroupKey` 映射迁移 `ExpandedGroups`，保留仍有效展开状态并移除失效键；分区 `section:*` 键保留在 `CollapsedGroups`。分组选择、右键、详情、导航与 `SelectionLogic.SelectGroup` 均走模型行键/成员查询。
- 分组聚合规则不变：CPU/CPU 工具/内存/磁盘/网络/GPU 只累加有效值；缺失不按 0；电源取最高档；全 32 位才标 32 位；N/A 永远排最后；搜索匹配组标题/根/主程序，否则只显示匹配成员并自动展开。

#### 3.2.3 窗口与分区规则

- 窗口归属沿用 ADR-0048：DWM cloaked 窗口排除；`ApplicationFrameWindow` 顶层可见窗口归属直接子 `Windows.UI.Core.CoreWindow` PID；普通 Win32 不变；`FindVisibleWindowForProcess` 返回顶层 frame HWND（按归属 PID 枚举）。
- `WindowsNative.IsVisibleAppWindow`：原始不可见或 cloaked 排除；`WS_EX_TOOLWINDOW` 且无 `WS_EX_APPWINDOW` 排除；无 `WS_EX_APPWINDOW` 且有 owner 的附属窗口排除；非最小化且矩形宽或高 ≤0 排除；最小化窗口保留；`GetWindowRect` 失败时保守保留。`WS_EX_NOACTIVATE` 与 COM 窗口属性 AUMID 留在 GR-01/GR-02。
- 分区：
  - **应用**：组内有真实可见应用窗口且非纯系统宿主树；可见窗口单行（包括带可见窗口的系统宿主单行）归入应用；
  - **Windows 进程**：无真实可见窗口，且满足 `IsProcessCritical`、PID 0/4、核心宿主名单（须位于 Windows 目录或路径缺失）或 System32/SysWOW64/WinSxS 系统路径，并且不是带包身份的非系统宿主用户应用、Explorer shell 边界或第三方路径（路径存在时须在 Windows 目录下）；
  - **后台进程**：其余进程（含无窗口打包应用、独立后台树、非系统宿主普通单行）；
  - **统一列表**：只移除分区标题，不改变分组、顺序与分类。
- 26H2 统一类别只在 Domain 预留 `IApplicationGroupProvider`/`ApplicationGroupAssignment` 扩展接口；当前无默认提供者，见 GR-03。

#### 3.2.4 扩展缝与兼容契约

- 公共契约扩展已生效：`ProcessGroupReason` 含 `WorkUnitOwner=6`、`PackageIdentity=7`、`AppUserModelId=8`；新增 `ProcessIdentitySource`、`ProcessFlags.Critical=1<<9`、`ProcessColumns`/`ProcessRow`/`ProcessRowView`/`ProcessMetadata` 的追加字段；旧 `ExecutableName` 分组、汇总、排序、折叠、搜索语义与旧调用方保持兼容。
- 内部组键变化不改变显示文本与图标颜色；黄金截图 55 张逐像素保持不变（按验证记录）。
- 任何分组修改必须先有可复现的输入/窗口/包样本与测试；不得用修改公共显示文本的方式掩盖身份错误。

### 3.3 蓝牙只读页架构

```text
WinTask.Domain（纯 DTO/枚举；无 WinRT）
  └─ BluetoothMetrics / BluetoothDeviceMetrics / BluetoothRadioState / BluetoothDeviceCategory
        ↑
WinTask.Engine（端口与采样协调；无 WinRT）
  ├─ IBluetoothSource（ReadAsync + SetActive）
  ├─ SamplingSources 末尾可选 Bluetooth 源
  ├─ SourceNames.Bluetooth / SourceHealthTracker
  └─ SamplingCoordinator 写入 SystemMetrics.Bluetooth
        ↑
WinTask.Windows/Bluetooth/（唯一允许 WinRT 的目录）
  └─ WindowsBluetoothSource
       ├─ WinRT：BluetoothAdapter / Radio / DeviceInformation
       └─ Win32 Interop：bthprops 名称/厂商/可连接/可发现（声明位于 Interop）
        ↑
WinTask.Desktop（组合根：同一实例注入 SamplingSources 与 AppModel 激活入口）
        ↑
WinTask.UI / PerformancePage（只消费快照，不接触 WinRT）
```

**最小 Domain 模型（建议直接采用）**

```csharp
public enum BluetoothRadioState { Unknown, Off, On, Disabled }

public enum BluetoothDeviceCategory
{
    Audio, Computer, Phone, Network, Peripheral, Wearable, Other, OtherLowEnergy
}

public sealed record BluetoothDeviceMetrics(
    string Name,
    string Address,                      // 规范化 XX:XX:XX:XX:XX:XX；UI 经 SensitiveDisplay
    BluetoothDeviceCategory Category,
    bool IsLowEnergy,
    bool? IsConnected);                  // 未知为 null，不伪造 false

public sealed record BluetoothMetrics
{
    public static BluetoothMetrics Unavailable { get; } = new();
    public bool IsPresent { get; init; } // 是否检测到默认蓝牙适配器；false 时性能页不显示资源卡
    public BluetoothRadioState RadioState { get; init; } = BluetoothRadioState.Unknown;
    public string? AdapterName { get; init; }
    public string? Address { get; init; }
    public string? Manufacturer { get; init; }
    public bool? Connectable { get; init; }
    public bool? Discoverable { get; init; }
    public IReadOnlyList<BluetoothDeviceMetrics> Devices { get; init; } = [];
}
```

- `SystemMetrics` 尾部追加 `public BluetoothMetrics Bluetooth { get; init; } = BluetoothMetrics.Unavailable;`；不移动或重排现有字段，不改变既有 JSON/历史兼容。
- 删除原方案中的 `BatteryPercent`、设备级 `IsPresent`/`IsPaired`、`ManufacturerId`、`IsClassicSupported`/`IsLowEnergySupported`、`RadioState.Unavailable`、`Imaging`/`Toy`/`Health` 类别。
- `IBluetoothSource : IDisposable` 提供 `ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken = default)` 与 `void SetActive(bool active)`；`SamplingSources` 尾部增加 `IBluetoothSource? Bluetooth = null`；`SourceNames.Bluetooth = "bluetooth"`；无蓝牙源时行为与当前版本完全一致。
- 蓝牙不扩展历史 SQLite、`.wtrace`、CLI/MCP schema、托盘或导出。
- **与 Latest-Truth 的集成**：蓝牙作为按需/TTL 源，不进入每拍动态源常驻 worker 集合。`ReadAsync` 立即返回最近缓存或 `Unavailable`；只有性能页可见且缓存到期时触发单飞后台刷新；刷新失败按健康状态退避并保留上次成功值到 TTL 上限，超过后返回 `Unavailable`/空字段；非活动态零 WinRT/Win32 调用。这样既不阻塞发布截止，也不增加常驻线程。
- **依赖与约束（详见 BT-01）**：WinRT 仅允许位于 `src/WinTask.Windows/Bluetooth/`；Domain/Engine/UI 不得引用；优先尝试 `net11.0-windows10.0.19041.0` 与稳定 SDK 投影，仅在实测必要时锁定官方 `Microsoft.Windows.CsWinRT`；若 NativeAOT 不可行，停止在 B0，不引入外部进程或未公开 ABI。
- **UI 结构**：性能页资源卡、页头与设备列表只读呈现；无电量/图表/RSSI/吞吐曲线；无“概览/详情”分段；完整规格见 BT-05。

### 3.4 跨方案实施依赖与协调点

1. **快照契约先后**：RT-06 先稳定源级样本/新鲜度元数据；BT-02 再基于同一快照扩展 `SystemMetrics.Bluetooth` 尾部字段，避免两个 ChangeSet 同时重排快照模型或相互覆盖测试夹具。
2. **UI 文件协调**：RT-07 与 BT-05 都修改 `PerformancePage.cs` 及 Headless/GoldenShots；先合入 RT-07 的新鲜度与无积压消费，再叠蓝牙页，减少同一文件冲突和重复截图。
3. **网络适配层协调**：RT-02（拓扑 TTL）与 RT-09（Wi-Fi SSID/信号）同改 `NetworkProbe.cs`/`WlanProbe.cs`；先定义统一缓存边界，再补字段，避免两套并行缓存。
4. **依赖与锁文件**：BT-01 对 TFM/包锁的改动会影响全解决方案；先在隔离分支完成 B0 闸门与 AOT 验证，待 RT-06 稳定后再合并依赖变更；禁止为省事引入预览版或未登记包。
5. **测试/截图/文档**：RT-08、GR-06、BT-06 复用同机性能探针、Headless 英文扫描与黄金截图；每一批整合后统一重生成并人工查看，不把历史截图当新产物证据。

---

## 4. 推荐实施顺序与阶段门

| 阶段 | 内容 | 进入条件 | 退出条件（缺一不算完成） |
|---|---|---|---|
| **阶段 0：采样核心（P0）** | RT-01 → RT-02（可并行）→ RT-03 → RT-04 → RT-05 → RT-06 → RT-07 → RT-08 | 现有基线与测试通过；先写 ADR（采样/新鲜度语义，编号按实施时索引顺延） | 故障注入证明单源阻塞不延迟发布；0.5 秒档无每拍线程；源级时间戳/状态/速率有测试；性能与既有门禁不回退；文档/验证记录完整 |
| **阶段 1：低风险并行项** | RT-09、GR-04、GR-05 | 阶段 0 的 RT-02 网络边界确定后做 RT-09；Engine 分组测试稳定即可做 GR-04/GR-05 | Wi-Fi 字段与对照记录；owner 复用拒绝测试；清单失败重试/保守规则测试；无新依赖/权限 |
| **阶段 2：分组取证与收尾** | GR-06 差分 → 按证据触发 GR-01/GR-02 → GR-03 仅保留扩展缝 | 物理 Win11 23H2+ x64 标准用户环境可用 | 实机矩阵、差异与未支持项写入验证记录；仅在有证据的项上改代码并带回归测试 |
| **阶段 3：蓝牙（独立功能增量）** | BT-01/B0 → BT-02 + BT-05 骨架（Headless 合成数据）→ BT-03 + BT-04 + 激活接线 → BT-05 收尾 + BT-06 全门禁 | BT-01 正式工程 AOT 探针通过；依赖/ADR 先合入或同批受审 | B0～B3 全部退出；无适配器/关闭/设备列表/计数/脱敏/无 WinRT 非活动态等矩阵通过；失败则停止并回滚依赖，不带病进 UI |
| **阶段 4：发布收口** | 全量测试、格式、英文扫描、漏洞审计、AOT 发布、性能冒烟、文档索引/链接守卫 | 以上改动已合并到任务分支 | 产出版本候选与验证记录；未验证项明确列出；不推迟、不掩盖 |

**最优排序理由**：阶段 0 解决“数据新不新、何时算旧”的根问题，直接决定后续 UI 与蓝牙数据的可信度；阶段 1 三项独立且收益明确；阶段 2 中 GR-01/GR-02/GR-03 缺少证据或公开契约，先写代码会扩大回归面；阶段 3 的 WinRT/TFM/AOT 是唯一可能影响整个解决方案构建与内存占用的高风险点，因此先用 B0 闸门淘汰不可行路线，再投入 UI 与采集实现。

---

## 5. 实时采样与数据新鲜度任务（RT-01～RT-09）

### RT-01 源级诊断与故障注入基线（P0）

- **现状与证据**：现有 `PerformanceMeters` 与探针主要覆盖快照/渲染级指标，缺少按源统计的耗时、开始延迟、新鲜年龄、丢拍、合并触发与拒绝原因；没有可重复的阻塞/永不返回/异常源夹具，无法在改架构前稳定复现当前全局等待。
- **最优建议**：先建立零遥测的本地源级观测与确定性故障夹具，保存改动前基线；观测路径采用固定容量结构，避免每拍创建字符串/列表或写日志。
- **实施要点**：
  - 在 `src/WinTask.Engine/PerformanceMeters.cs`、`SamplingCoordinator.cs`、`SourceHealthTracker.cs` 增加按源的无锁/低争用计数与直方图上限；探针输出通过 `src/WinTask.Desktop/Program.cs` 的 `--probe-output` 与 `CliRunner.cs` 本地输出，不进入遥测或默认日志。
  - 在 `tests/WinTask.Engine.Tests`、`tests/WinTask.Windows.IntegrationTests`、`tests/WinTask.UI.HeadlessTests` 新增测试源：固定耗时、随机延迟、阻塞 N 秒、永不返回、首次异常后恢复、取消响应；为源注入虚拟时钟，按拍记录开始/完成时间。
  - 先跑现有测试和 30 次源耗时探针，归档每源 P50/P95/P99 与快照发布间隔，作为后续 RT-02～RT-08 对照。
- **验收**：探针可输出每源 P50/P95/P99、开始延迟、新鲜年龄、丢拍与合并计数；注入测试在未改架构时能复现“单源慢/挂起拖住整份快照”的问题；新增观测不改变 CLI/MCP schema；既有测试通过。
- **风险与回退**：观测本身增加开销或分配，必须用分配/性能探针限制在预算内；诊断字段可独立关闭或回退，不允许改变采样行为来迁就观测。

### RT-02 网络热路径 TTL 与拓扑缓存（P1）

- **现状与证据**：`NetworkProbe.Enumerate` 每拍执行 `GetIfTable2`、`GetAdaptersAddresses` 与驱动注册表查询；虽然单次网络采样当前中位数约 4.1 ms，但在磁盘 IO 满载、驱动慢响应或 0.5 秒档下会把静态元数据开销带入每拍路径。拓扑与地址/DNS/驱动信息不需要每秒重查。
- **最优建议**：动态计数器每拍读取；静态拓扑/地址/驱动/过滤排序放入有界 TTL 缓存（默认 5 秒，可配置 5～10 秒）。因为每拍已读取接口表，直接用接口 LUID/OperStatus 集合与缓存快照比较；发现接口上下线/状态变化立即刷新，不添加轮询线程或回调。
- **实施要点**：
  - `src/WinTask.Windows/NetworkProbe.cs` 拆出“接口计数器枚举”和“接口元数据解析/缓存”两部分；缓存条目不可变，拷贝/构造后发布，避免跨线程共享可变对象。
  - `src/WinTask.Windows/NetworkMetricsSource.cs` 只组装结果；`DiskProbe.cs`/`DiskMetricsSource.cs` 保持 5 秒拓扑刷新并验证不被热路径绕过；`HardwareInfoSource.cs`、`PdhGpuSource.cs` 确认适配器枚举只做一次或走 TTL。
  - WLAN PHY/SSID/信号等动态字段与 RT-09 共用同一次 `WlanQueryInterface` 调用；驱动/名称等静态信息进入元数据缓存，SSID/信号按当前连接变化更新。
  - 拓扑获取失败时保留上次有效元数据并标记陈旧/错误类别，不能把失败写成空列表或 0；缓存容量按接口数量有界。
- **验收**：网络稳态源耗时下降且 P95 在预算内；接口上下线、禁用/启用、驱动信息变化能在 1 个 TTL 或接口集合变化后的下一拍反映；值与 `Get-Counter`/任务管理器同条件对照；无新线程、无注册表扫描进入每拍路径。
- **风险与回退**：TTL 过长导致拓扑变化短暂不显示；可把 TTL 降至 0 强制每拍刷新作为回滚开关，但默认保持缓存策略；缓存失效必须由测试覆盖。

### RT-03 源预算与发布截止（P0）

- **现状与证据**：`SamplingOptions.SourceBudgetMs` 默认 2000 ms，大于 1 秒与 0.5 秒间隔；预算在 `SamplingCoordinator` 读取路径中以全局超时方式使用，源超时只会取消等待，无法阻止同步调用继续占用线程；到截止没有强制发布契约。
- **最优建议**：采用 §3.1.1 的源预算与发布截止公式，将“等待超时”与“发布截止”分开：预算限制源完成目标，发布截止保证任何情况下都向 UI 提供已有真实值；过期/未完成源在快照中明确标 `Stale`/`Unavailable`。
- **实施要点**：
  - `src/WinTask.Engine/SamplingCoordinator.cs`（及新增的预算策略类型）为每源计算有效预算；保留旧 `SourceBudgetMs` 仅作为内部测试/回滚参数，禁止 UI 配置将其设回 2000 ms 覆盖新策略。
  - 可取消的异步源使用 `CancellationToken`；不可取消的同步原生调用交给常驻 worker（RT-04）隔离，协调器到期只停止等待并记录，不创建替代线程。
  - `PlanNextTick` 继续保持固定绝对截止；超拍时重同步，记录丢拍与 `TickSlipMs`；后台/暂停恢复不得触发补拍。
- **验收**：0.5/1/2/5 秒档的调度边界、超拍与发布截止有确定性测试；单个源阻塞 5 秒时其余源与快照在截止内发布；`SourceStartLagMs` 与丢拍符合目标；既有调度测试通过。
- **风险与回退**：预算过短可能让正常慢源频繁标旧，先在目标机用 RT-01 基线校准 P99 后固化默认；回退可恢复旧预算值，但不得以延长全局预算代替源隔离。

### RT-04 常驻源 worker 与单飞邮箱（P0）

- **现状与证据**：`SamplingCoordinator.ReadAsync` 当前为每源每拍调用 `DedicatedAsync.RunAsync` 创建临时线程；0.5 秒档下线程创建/销毁频繁，阻塞调用无法安全回收，且每源没有单飞/序号机制。这个过渡实现只用于消除 `Task.Run`，不能作为最终架构。
- **最优建议**：为每拍动态源建立常驻专用线程与单飞邮箱；源以序号提交触发，单源最多一个在途采样，新触发丢弃或合并为一次 pending；完成后写最新槽，序号过期直接丢弃。蓝牙/硬件等按需 TTL 源不建立常驻 worker，避免无谓线程与工作集开销。
- **实施要点**：
  - Engine 新增源 worker/mailbox 组件（可放在 `SamplingCoordinator.cs` 配套类型或独立 Engine 文件）；每个动态源一个具名后台线程，`IsBackground=true`，生命周期与协调器一致；线程循环使用事件/信号等待，禁止忙等自旋。
  - 槽字段：`Latest: SourceSample<T>?`、`InFlight`、`PendingTrigger`、`PendingSequence`、`SourceSequence`；触发时若在途只置 pending 一次；结果完成若序号小于等于已提交/已发布序号丢弃；异常与超时映射健康状态，不让 worker 线程崩溃。
  - 关闭顺序：先置停止信号并取消，再在有限预算内等待线程结束；阻塞调用无法强制终止时线程保持后台，不创建替代线程、不无限等待 UI；泄漏由测试与探针检测。`DedicatedAsync` 继续用于低频同步适配器/存储/管理操作，不再用于每拍源 fan-out。
  - 线程数在测量中应稳定为固定值（随可选源启用变化，不随拍数增长）；与 RT-05 发布器通过源槽交互，避免共享可变快照。
- **验收**：0.5 秒档连续运行无每拍线程创建/销毁（线程数稳定）；阻塞或永不返回源不阻止其他源完成与发布；恢复后下一拍回到 `Fresh` 并重置速率基线；`Task.Run` 仍为 0 且 ArchitectureTests 通过；内存与工作集无泄漏。
- **风险与回退**：常驻线程增加基础工作集/调度开销，需在 80 MB/UI tick 门禁下实测；某一版可回退到 `DedicatedAsync` 过渡实现（仅作回滚，不长期保留双路径），但不得退回 `Task.Run`。

### RT-05 无 barrier 最新值发布器（P0）

- **现状与证据**：`SamplingCoordinator.SampleOnceAsync` 使用 `Task.WhenAll(processTask, gpuTask, diskTask, networkTask, etwTask, batteryTask, workUnitTask)` 等待全部源才组装快照；最慢源决定整份快照发布时间。所有源共用快照拍时间戳，迟到源完成也不会在下一拍前反映。
- **最优建议**：发布器不等待所有源完成：按截止时刻基于各源最新提交槽构建不可变快照；迟到结果只在 50 ms 合并窗口内触发一次补充发布；旧序号不覆盖新值；`SnapshotStore` 始终只有最新可用快照。
- **实施要点**：
  - 在 `SamplingCoordinator.cs` 中拆分源调度与快照发布；新增按源版本/序号读取最新槽的聚合器；每拍在 `publishCutoff` 强制发布，未完成/失败源沿用上次真实值并附带状态与年龄。
  - 发布时对列表/列数据做冻结或复制（`NetworkAdapters`、GPU/磁盘列表、`ProcessColumns` 等），确保 worker 后续写入不影响已发布快照；沿用 `SnapshotPool`/`SnapshotLease` 与租约归还，不引入无界快照队列。
  - 迟到结果补发采用 50 ms 窗口合并；若下一拍截止先到，则下一拍快照直接包含最新槽，不再补发旧拍。首拍缺失源按 `Unavailable`/N/A 表示，不用默认 0 填满。
- **验收**：故障注入下单个源阻塞/抛异常/永不返回时，快照在 `publishCutoff` 内发布；快照序列单调递增，旧结果不覆盖新结果；多个迟到源同时返回最多一次合并补发；无快照池泄漏；UI 只读到最新快照。
- **风险与回退**：数据冻结复制可能增加分配，需复用池化结构并按指标验证；回退可临时保留旧发布路径作为单开关（仅回滚窗口），默认使用新发布器；不得以删除状态字段恢复旧行为。

### RT-06 源级时间戳、状态与真实速率（P0）

- **现状与证据**：快照只记统一拍时间；`ProcessMetricsTracker` 等使用协调器两次采样之间的名义间隔；CPU/GPU/网络/磁盘/Work Unit 的真实读数时刻可能相差数百毫秒到数秒；失败/暂停恢复后没有源级前值失效机制。
- **最优建议**：源内按实际单调时间差计算速率；每个源样本携带开始/完成时间与状态；失败、超时、暂停恢复、进程重建/PID 复用或源恢复时重置该源基线和首拍速率 N/A。源级元数据先作为快照侧挂/内部字段，保持 CLI/MCP `schemaVersion=1` 与历史读取兼容。
- **实施要点**：
  - 在 `src/WinTask.Domain/RawSamples.cs`、`SystemMetrics.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Windows/PdhGpuSource.cs`、`DiskMetricsSource.cs`、`NetworkMetricsSource.cs`、`PdhWorkUnitSource.cs` 中统一使用源时间戳；`ProcessMetricsTracker` 对每个 PID 结合创建时间识别复用，首次/重置样本返回 N/A。
  - 系统 CPU、进程 CPU/磁盘、GPU 引擎、网络吞吐、磁盘吞吐与 Work Unit 速率逐项核对公式；不再使用快照拍名义间隔代替源实际 elapsed。
  - 新鲜度策略类型与 `SourceSample<T>`/内部状态表放在 Engine/Domain 约定层；UI/诊断只读；不改变现有度量公式、单位、排序与 N/A 语义，新增信息仅用于来源追踪、年龄判断与降级。
  - 超时/失败源保留上次真实值至策略上限并标 `Stale`；超过 `UnavailableAfter` 显示 `—`/N/A，恢复首拍 N/A 再积累基线。
- **验收**：源级时间戳在快照中可追溯；与参考工具/实际时钟对照的速率误差在既有规格容差内；延迟/失败/恢复、进程退出与 PID 复用测试无坏基线、无伪造 0；CLI/MCP 兼容测试通过。
- **风险与回退**：改动面跨 Domain/Engine/Windows 多源，必须分小批合入并每批跑全量测试；源级字段可先内部启用再逐步供 UI 使用；出现计算争议时保留旧公式对照测试，不以改指标定义掩盖偏差。

### RT-07 UI 新鲜度与无积压消费（P1）

- **现状与证据**：UI 只有全局“数据过期”状态，无法解释单个源旧了多久；迟到结果完成不会在下一拍前立即反映；如果渲染耗时超过采样间隔，需要明确只消费最新快照而不是排队历史帧。既有 ADR-0035 明确过期提示只保留状态栏与 32 位徽章，不恢复进程页过期横幅或行置灰。
- **最优建议**：保持视觉克制，按源状态/年龄决定数值与曲线呈现，不新增噪音式常驻徽章；正常数值外观不变；陈旧但仍在可接受窗口内的真实值保留并可在状态栏/诊断/悬停详情查看来源年龄；超过 `UnavailableAfter` 的依赖值显示 `—`；曲线按源时间戳落点、缺测留空；渲染慢时跳过中间快照，绝不排队。
- **实施要点**：
  - `src/WinTask.UI/AppModel.cs`、`PerformancePage.cs`、`ShellPage.cs` 与状态栏/诊断界面读取 RT-06 提供的源状态侧挂信息；刷新/切换页面只获取最新 `SnapshotLease`；性能页的 `LiveClock` 正常运行时间外推保持。
  - 已存在的图表/迷你图/统计卡按数据源时间戳查表；缺失点留空，不重采样、不插值、不复制上一拍冒充新值；源恢复后自然接续。
  - 遵循既有 UI token/主题/高对比/减少动效；不修改 AwAUI；不引入每个源一个横幅或复杂浮层；如需要新增源级提示，优先放在状态栏详情/诊断悬停与本地探针，避免与 ADR-0035 冲突。
  - 补齐 Headless 用例：慢渲染只消费最新、源陈旧/恢复、缺测留空、`—` 与 N/A 排序、主题/窄窗；涉及永久视觉变化的黄金截图需人工逐张查看。
- **验收**：模拟慢渲染/慢源时 UI 只显示最新状态且无历史积压；陈旧/无权限/未完成值不伪装成 0；曲线缺测留空；UI tick ≤4 ms 与切页 ≤50 ms 门禁不回退；Headless/英文扫描/截图校验通过。
- **风险与回退**：过度提示会影响现有视觉与无障碍；新增源级提示可独立关闭/回退，基础数值与图表留空语义不受回退影响；不得通过隐藏陈旧标记来改善观感。

### RT-08 极端负载、0.5 秒档与探针门禁（P0）

- **现状与证据**：现有测试覆盖固定节拍与常规渲染，但缺少受控 CPU 100%、磁盘 IO 100% 与阻塞/永不返回源的系统化门禁；原方案的保证边界需要可重复的原始证据，不能只靠正常机器上的中位耗时。
- **最优建议**：把故障注入与负载脚本变成可重复的本地/CI 可行的验收资产；正常路径门禁与极端降级行为分开断言，原始探针数据随版本归档；不通过降低阈值或跳过环境取得绿灯。
- **实施要点**：
  - Engine/Headless/Windows 集成测试增加 5 秒阻塞、永不返回、异常、随机延迟、源恢复、0.5 秒连续运行测试；断言发布截止、其他源新鲜、无队列/线程/内存增长、陈旧与恢复状态、不伪造 0。
  - 压力脚本（位于测试/本地工具，避免常驻后台）在基准机施加受控 CPU 100% 与高磁盘 IO，同时运行采样探针、UI tick 与性能页刷新；记录每源 P50/P95/P99、丢拍、源开始延迟、发布延迟、线程数、工作集与 UI tick。
  - 更新 `docs/wintask-test-performance-plan.md` 与验证记录，明确极端压测的环境、持续时间、通过阈值与可重复命令；CI 无法稳定复现的负载项标记为基准机人工门禁，并保留原始数据与结论。
- **验收**：§8 验收矩阵全部满足；无伪造 0、无历史快照积压、无队列增长、无线程泄漏；既有启动/切页/滚动/排序/选中/UI tick/空闲 CPU/工作集门禁不回退；缺失数据或未执行项明确未通过。
- **风险与回退**：压力测试可能受机器背景任务影响，必须记录环境并同机对照；测试代码与探针可独立开关，但不得删除既有断言或把失败改为跳过；生产降级策略按 RT-03/RT-04 回滚。

### RT-09 Wi-Fi SSID、信号强度与 DNS 展示（P1）

- **现状与证据**：当前 `WlanProbe` 已通过 `WlanQueryInterface(wlan_intf_opcode_current_connection)` 读取 PHY 类型并显示 `802.11ac`；`NetworkAdapterMetrics` 已有 `DnsName` 字段，但性能页 Wi-Fi 详情/统计未展示 SSID、信号质量与 DNS 名称，与任务管理器同页信息不完整。
- **最优建议**：复用同一次当前连接查询读取 PHY、SSID 与信号质量，避免额外每秒打开句柄；SSID 按公开字节安全解码（空/无法解码显示 `—`，不伪造）；信号质量按 0～100% 展示；DNS 名称直接展示已读取字段；非 Wi-Fi、未连接或查询失败显示 `—` 且不写入 0。
- **实施要点**：
  - `src/WinTask.Windows/WlanProbe.cs` 扩展现有查询返回关联属性；`NetworkProbe.cs` 把 SSID/信号写入 `NetworkAdapterMetrics`（`DnsName` 已有）；`PerformancePage.cs` 在网络统计/详情 facts 中展示中英文词条；`Loc` 补 key；必要时更新 `wintask-metrics-spec.md` 对 Wi-Fi 字段的来源/缺失语义。
  - SSID 可能包含非 UTF-8 字节或隐藏网络：采用有界安全解码/转义策略，失败返回 null/`—`，不得截断成误导性名称；信号 0 与未知按 `int?`/null 区分（实际质量 0 可显示 0%，无连接显示 `—`）。
  - 不新增线程、权限或依赖；与 RT-02 的缓存边界保持一致：PHY/SSID/信号属于连接动态字段，不沿用 5 秒静态元数据缓存导致长时间不更新。
- **验收**：Win10/Win11 目标机性能页与任务管理器同拍对照（SSID/信号强度/DNS，允许采样时差）；非 Wi-Fi/断开/无权限回退正确；Headless 合成数据、英文扫描与黄金截图更新通过；无无效查询/句柄泄漏。
- **风险与回退**：不同驱动对信号质量/SSID 编码返回不一致，需在验证记录列出差异；仅增加可选字段与展示，异常时可直接回退 UI 展示，不影响现有 PHY 类型与网络吞吐指标。

---

## 6. 应用分组与窗口归属收尾任务（GR-01～GR-06）

### GR-01 `WS_EX_NOACTIVATE` 窗口过滤（P2，条件触发）

- **现状与证据**：`WindowsNative.IsVisibleAppWindow` 已过滤不可见/cloaked、无 `WS_EX_APPWINDOW` 的工具窗与有 owner 附属窗、非最小化零尺寸窗，并保留最小化窗口；`WS_EX_NOACTIVATE` 明确暂缓，因为缺少 Windows 11 任务管理器差分证据，贸然过滤可能隐藏 IME/屏幕键盘/托盘浮层/无激活面板等合法应用窗口。
- **最优建议**：先取证、不改默认行为。仅在物理 Win11 23H2+ 代表性应用中确认任务管理器不把某类 `WS_EX_NOACTIVATE` 窗口作为应用窗口展示，且过滤不会误伤仅含此类窗口的合法应用时，再以窄规则加入；不要单独以该样式作为唯一排除条件。
- **实施要点**：
  - 编写只读探针枚举顶层窗口样式、可见性、owner、矩形、进程 PID/路径、窗口标题与 DWM cloaked，对照任务管理器进程/应用视图；记录在验证文档，探针不进入产品运行路径。
  - 若证据支持，修改 `src/WinTask.Windows/WindowsNative.cs` 的 `IsVisibleAppWindow`，把条件与现有 tool/owner/appwindow/zero-size 规则组合，并通过 `WindowVisibilityFilterTests` 增加真实/合成风格矩阵；如需拆分辅助判断，保持单一入口、无 UI 线程阻塞。
  - 若证据不支持或存在合法误伤，保持现状并关闭该候选，不把“更接近参考截图”当理由强行过滤。
- **验收**：证据表覆盖 IME/屏幕键盘/托盘/右键浮层/最小化/owned/tool/零尺寸/普通应用；只有证据明确的组合被过滤；所有分组与窗口归属测试通过；黄金截图若受影响需逐张人工确认。
- **风险与回退**：误过滤导致应用从性能页/进程分组消失，风险高于保留一个多余窗口；新增条件可用单行回退并保留回归测试，禁止作为孤立开关长期存在。

### GR-02 COM 窗口属性 AUMID（P3，建议暂缓）

- **现状与证据**：当前显式 AUMID 使用公开 `GetApplicationUserModelId` 进程级接口；COM 窗口属性查询显式 AUMID 暂缓，原因是 COM 生命周期/线程套间、AOT 封送复杂度与窗口遍历开销均未验证，且可能引入 UI/采样线程阻塞风险。
- **最优建议**：**暂不实施**。先由 GR-06 证明存在“进程级 `GetApplicationUserModelId` 无法归属、且任务管理器能按窗口级 AUMID 正确归属”的实质缺口；没有证据不为理论完整性引入 COM。若立专项，必须单独扩展约束 ADR，并限制 COM 只在 `WinTask.Windows` 非 UI 线程的后台路径运行。
- **实施要点（仅专项获批后）**：
  - 先写只读探针在独立线程验证公开窗口属性存储读取 AUMID 的覆盖率、超时、句柄释放与 AOT 兼容性；不得在每拍热路径或 UI 线程调用。
  - 结果仅用于尚无法由包身份/Work Unit/进程 AUMID 解析的行；有界缓存按窗口句柄+进程创建时间校验，窗口销毁/切换时失效；失败回退现有优先级，不伪造身份。
  - 新增 ArchitectureTests 守卫确保 COM 引用不扩散到 Domain/Engine/UI，仅位于允许的 Windows 适配层；无新增第三方库、无运行期反射。
- **验收（若实施）**：探针证据、AOT/裁剪、标准权限、无 UI 卡顿、分组回归与真实 Win11 对照齐全；若任一不满足，维持暂缓并记录限制。
- **风险与回退**：COM 套间初始化错误、窗口关闭竞态、AOT 封送与内存增长；可整段回退到进程级 AUMID 与现有后缀兜底，不影响其他分组规则。

### GR-03 26H2 统一类别提供者（P3，条件触发）

- **现状与证据**：Domain 仅预留 `IApplicationGroupProvider`/`ApplicationGroupAssignment` 扩展接口，当前无默认提供者；不硬编码 Defender、不猜测未公开统一类别机制。现有应用/后台/Windows 分区由公开规则驱动。
- **最优建议**：保持扩展缝，等待公开、可验证的提供者/文档/系统元数据；在出现前不投入实现。若未来提供者可用，由 Windows 适配层实现接口，以能力探测决定启用，默认回退现有分区规则。
- **实施要点（条件满足时）**：补充公开契约来源与支持版本；为提供者设计失败/缺失/超时回退；保证不新增服务/驱动/后台常驻线程；添加 Domain/Engine 合同测试与 Win11 实机差异记录；更新 ADR。
- **验收**：有官方或可复现公开依据；无提供者时行为与当前版本完全一致；提供者失败不阻塞快照；测试覆盖缺失/部分/异常分类。
- **风险与回退**：OS 版本差异与未公开行为变化；接口可禁用或回退旧规则，不得将内部猜测写成分区默认值。

### GR-04 Work Unit owner PID 复用竞态加固（P1）

- **现状与证据**：PDH Work Unit 仅提供 Host/Owner PID，读取时刻与进程快照并非同一原子时刻；Engine 当前校验双方存在于当前快照、宿主唯一且 owner 无冲突，但 PID 若在 PDH 读取与快照之间被系统复用，可能把宿主映射到新的无关 owner 进程（仅凭 PID 无法从 PDH 获取 owner 创建时间）。
- **最优建议**：在不新增 API/权限的前提下，用快照已有的创建时间做单调性校验：仅在双方创建时间可用时接受 `owner 创建时间 <= host 创建时间` 的映射；一方创建时间缺失/未知时保留现有存在性与唯一性校验并保守回退或标记不确定，避免误归组。记录拒绝原因计数；仅当实机诊断仍显示碰撞时，再评估两拍稳定确认，不预先增加延迟。
- **实施要点**：
  - 在 Engine 的 Work Unit 映射校验处（`ProcessMetricsTracker.cs` / `ProcessGrouping.cs` 相关路径）加入创建时间约束与失败原因分类；不信任 PDH 实例名，不改变 Work Unit 优先级与 owner 链最多 8 跳规则。
  - 保留 `WorkUnitOwnerPid` 诊断字段用于追踪；拒绝映射时宿主回退自身包/路径身份，绝不保留错误 owner 缓存。
  - 单元测试覆盖 owner 比 host 晚创建（拒绝）、owner 更早（接受）、时间未知（保守策略）、owner 退出/成环、正常 WebView2 映射；Windows 集成/探针验证真实宿主仍正确归属。
- **验收**：合成 PID 复用场景不再误合并；正常 Work Unit 宿主保持原有分组；无安全/权限/依赖变化；测试覆盖拒绝原因与回退显示。
- **风险与回退**：若某些合法场景 owner 创建时间晚于 host（如特殊宿主启动顺序），单调校验会误拒绝；先以实机样本验证，若出现可解释反例则仅回退该校验并保留诊断，不用扩大为新的启发式。

### GR-05 清单未知时的保守分组与有限重试（P1）

- **现状与证据**：`PackageManifestInfo.IsKnown` 区分清单读取失败；清单未知且当前只观测到一个 AUMID 时无法证明多应用包，按保守规则保持 `pkg:`；出现第二个不同 AUMID 时自动拆分，清单已知为单应用则不受影响。该语义正确优先于尽早拆分，但读取失败可能永久停留在未知状态，且缺少重试/可观测性。
- **最优建议**：**保留保守分组语义**，仅增加后台有界重试（对失败结果做负缓存 TTL，推荐 30 秒量级，由测试校准）与缓存失效；解析成功后下份快照自然更新分组；不根据单个 AUMID 的名称或猜测提前拆分。这样既不误拆，也不让临时读取失败永久降级。
- **实施要点**：
  - 在 `WindowsProcessMetadataResolver.cs` 的清单解析路径增加失败状态与 TTL 重试，禁止在采样热路径做同步文件 I/O；缓存按 PackageFamilyName/包全名有界，包卸载/更新/过期时清除。
  - `ProcessGrouping.cs`/`ProcessMetricsTracker.cs` 继续使用 `IsKnown`/`IsMultiApp` 权威位与同族多 AUMID 推断；保持 `pkg:`/`aumid:` 规则与内部键不泄漏到显示文本。
  - 在诊断/测试中可观察清单未知与重试原因（不写敏感路径/内容到日志）；验证包更新后分组自动切换。
- **验收**：清单失败且仅一个 AUMID 仍为 `pkg:`；读取恢复为已知多应用后迁移到 `aumid:`；已知单应用不被推断拆开；第二个 AUMID 出现时立即拆分；无热路径 I/O、无缓存无界增长；现有分组/状态迁移测试通过。
- **风险与回退**：重试仍失败时保持保守，不伪造结果；TTL 重试可关闭或回退为仅首读；不得为了提前拆分而改变 `pkg:`/`aumid:` 权威规则。

### GR-06 Win11/UWP/多桌面/DPI/无障碍实机核验（P1，待环境）

- **现状与证据**：现有自动化与探针已覆盖分组规则、Work Unit 采样、窗口过滤合成逻辑与 359 项回归（历史记录）；未验证项包括真实 UWP `ApplicationFrameWindow → CoreWindow`、Win11 23H2+ 多应用包 Manifest 与 Catalog、其他虚拟桌面 cloaked 窗口、200% DPI/Narrator/IME 实机交互、真实 Win11 分组对照，以及 GR-01/GR-02 的窗口证据。当前无 Win11 物理测试环境。
- **最优建议**：在物理 Win11 23H2+ x64 与 Win10 22H2 参考机上执行固定矩阵，先取证后改代码；不把合成测试通过当作实机覆盖。差异写入验证记录并明确支持/不支持项，只有证据充分的差异才立项修复。
- **实施要点**：
  - 场景矩阵：单应用 UWP、多应用包（含 MANIFEST 读取失败模拟）、Work Unit/WebView2 宿主、第三方路径同名的系统宿主 exe、独立后台树、经典应用与系统宿主边界；普通/最小化/owned/tool/零尺寸/隐藏/`WS_EX_NOACTIVATE` 窗口；多虚拟桌面/切换后 cloaked 窗口；200% DPI、高对比、Narrator/NVDA、中文 IME；标准用户权限。
  - 对照方法：同一时刻记录任务管理器与 WinTask 的分组计数、成员归属、分区、应用可见性与主要指标；保存探针输出与截图/文字证据，敏感路径和用户信息脱敏。
  - 对确认的差异补最小回归测试（能合成则 Headless/Engine，窗口相关用 WindowsIntegration/探针）；不修改 AwAUI，不新增服务/驱动/VM 矩阵（遵循 ADR-0014 决策）。
- **验收**：矩阵场景逐项有结果与结论；未支持/差异项写入 0.4.0/后续版本验证记录；由矩阵触发的修复均带测试且无既有功能回归。
- **风险与回退**：环境不可用会阻塞实机结论，但不应阻塞已独立的 GR-04/05 与 RT 项；不将虚拟机或单一样本结果冒充完整矩阵；所有新增过滤保持可回退。

---

## 7. 蓝牙只读性能页任务（BT-01～BT-06）

> 本方案首版范围固定为：默认适配器、只读监控、Win32 桌面标准权限、无第三方蓝牙库/外部进程/管理员。所有后续独立机会（多适配器、电量/GATT、事件驱动 Watcher、设备详情/复制、RSSI/吞吐曲线）均不在首版，需各自 ADR、证据与测试。

### BT-01 B0 约束、依赖与 AOT 可行性闸门（P0 闸门）

- **现状与证据**：仓库当前无蓝牙代码；`WinTask.Windows.csproj` 为 `net11.0-windows`，尚无 WinRT 投影引用；`AGENTS.md`/架构守卫未允许 WinRT，也没有蓝牙专用目录白名单；原方案探针在文件式 C# 脚本出现 `InvalidCastException 0x80004002`，必须确认正式工程与 AOT 发布物可行；WinRT 引入 TFM/包锁变化会影响整个解决方案和发布体积。
- **最优建议**：把 B0 设为硬闸门，先在隔离分支完成约束变更、最小 TFM/投影尝试与正式工程 AOT 冒烟；只有适配器/Radio/双 selector/AEP 属性查询与 AOT 启动全部通过才进入业务实现，否则停止并回滚依赖，不手工拼 ABI、不引入外部进程。
- **实施要点**：
  - 写新增 ADR（编号按实施时 ADR 索引顺延，**不得复用已接受的 ADR-0051**），明确允许 WinRT 仅用于 `WinTask.Windows/Bluetooth/`，作为对“无新增运行期依赖”的窄例外；同步 `AGENTS.md`、架构文档与 `tests/WinTask.ArchitectureTests` 守卫：禁止 `Windows.Devices.*`/WinRT 类型出现在 Domain/Engine/UI/Storage/Desktop 业务代码，禁止在蓝牙目录外使用；保留 `LibraryImport` 仅位于 `WinTask.Windows/Interop/`。
  - 目标框架优先最小改动：先尝试 `net11.0-windows10.0.19041.0` + `TargetPlatformMinVersion=10.0.19041.0` + 可用稳定 Windows SDK 投影；仅当 AOT/属性数组封送/编译确实需要时显式固定官方 `Microsoft.Windows.CsWinRT` 稳定版本；不预设 26100、不锁定 preview；所有包变化走 `Directory.Packages.props` + `packages.lock.json`，还原使用 `--locked-mode` 并跑漏洞审计。
  - 正式工程/最小探针验证：`BluetoothAdapter.GetDefaultAsync()`、`GetRadioAsync()`（或 `Radio.GetRadiosAsync()` 回退）、经典/LE 双 selector `FindAllAsync(selector, string[] properties)`、AEP 属性读取、无线电 Off 行为；在正式工程执行 `PublishAot` 发布并冒烟 `--version`、启动、资源占用；记录 AOT 单文件字节数、SHA-256、启动与工作集，与冻结基线对比。
  - 官方 AOT 支持基线使用与锁定投影匹配的 CsWinRT/Windows SDK；避免跨 WinRT ABI 传自定义类型与复杂集合表达式，返回值立即转 Domain DTO；若 AOT 失败，停止并回滚依赖改动，不删除测试、不压制警告、不改用未公开接口。
- **验收**：ADR/AGENTS/架构守卫更新且守卫生效；正式工程构建 0 警告；`PublishAot` 冒烟可运行且适配器/Radio/属性查询在探针环境成功或可解释地无硬件；无反射/`dynamic`/`Task.Run`；包锁与漏洞审计通过；产物体积/启动/工作集记录完整。
- **风险与回退**：TFM/包升级可能影响所有项目或 AOT 体积；回滚步骤是撤销本轮 TFM/包/ADR/守卫改动并恢复锁文件；B0 失败不得进入 BT-02～BT-06，也不把 WinRT 扩散到其他层。

### BT-02 Domain/Engine 模型与可选采样接入（P1）

- **现状与证据**：无蓝牙 Domain 模型、无源接口与采样槽；引入蓝牙时若直接改快照字段顺序、历史/CLI schema 或允许 UI 引用 WinRT，会破坏兼容与分层。
- **最优建议**：只落地 §3.3 的最小只读 DTO 与 `IBluetoothSource` 可选端口；`SystemMetrics` 尾部追加、默认 `Unavailable`；无源时行为与当前版本一致；所有 WinRT 调用留在 BT-03 的 Windows 适配层。
- **实施要点**：
  - 按 §3.3 定义枚举、DTO 与 `IBluetoothSource`；在 `SamplingSources` 尾部添加可选参数 `IBluetoothSource? Bluetooth = null`，避免破坏现有构造调用；`SourceNames.Bluetooth = "bluetooth"` 接入 `SourceHealthTracker` 与可选源调度映射。
  - 在 `SystemMetrics` 尾部追加 `Bluetooth` 属性并更新 JSON 源生成上下文（如模型参与序列化）；不移动既有属性、不改历史 frame 与 CLI/MCP DTO；Domain/Engine 测试确认默认/不可用与无源行为。
  - 删除的冗余候选（电量、事件、配对字段等）不加入模型；确保结构体/记录无 WinRT 类型引用；Engine 不依赖 `WinTask.Windows`。
- **验收**：Domain/Engine 单元测试通过；无蓝牙源时所有既有快照/CLI/历史测试结果一致；架构守卫确认 WinRT 引用仅出现在允许目录；公共模型无冗余字段；后续 BT-05 可用合成模型独立做 UI。
- **风险与回退**：快照模型扩展可能影响 JSON 测试或内存布局；仅追加尾部字段并在无源时保持默认，必要时回退新增属性与可选参数即可恢复到当前行为。

### BT-03 Windows 蓝牙采集源（P1）

- **现状与证据**：`WinTask.Windows` 尚无蓝牙适配器；WinRT 可读 Radio 与 AEP 属性，Win32 `BluetoothGetRadioInfo`/`BluetoothIsConnectable`/`BluetoothIsDiscoverable` 补 WinRT 缺失字段；官方文档确认经典接口不覆盖 BLE，且 Radio 只读无需权限；本地只读探针已在 Win10 19045 验证基本路径，但 B0 仍需正式工程/AOT 复验。
- **最优建议**：采用 `src/WinTask.Windows/Bluetooth/WindowsBluetoothSource.cs` 作为唯一采集实现：适配器/Radio 与双 selector AEP 属性走 WinRT，名称/厂商/可连接/可发现走 Win32；只读、无设备连接副作用、异常都不泄漏句柄；首版不调用 `FromIdAsync`、不扫描、不配对、不查电量/RSSI。
- **实施要点**：
  - **适配器与 Radio**：`BluetoothAdapter.GetDefaultAsync()` 异常或 null 返回 `IsPresent=false`；`adapter.GetRadioAsync()` 失败时回退 `Radio.GetRadiosAsync()` 中首个 `Bluetooth` 类型；只读取 `State`，禁止 `RequestAccessAsync`/`SetStateAsync`，不订阅 `StateChanged`。Radio 状态映射 `On→已开启`、`Off→已关闭`、`Disabled→已禁用`、`Unknown→—`。
  - **Win32 补信息**：在 `WinTask.Windows/Interop/` 用 `LibraryImport` 声明 `BluetoothFindFirstRadio`、`BluetoothFindRadioClose`、`BluetoothGetRadioInfo`、`BluetoothIsConnectable`、`BluetoothIsDiscoverable` 等；取首个 radio 读取名称、地址、厂商编号并按 `BTH_MFG_*` 小型映射转换常见厂商（未知显示“未知”或稳定十六进制，不猜）；`finally` 中关闭句柄。无线电 Off/无句柄/调用失败时适配器地址可回退 WinRT `BluetoothAddress`，名称/厂商保留同会话上次成功值或 `—`，不用主机名伪造；可连接/可发现返回 `null` 显示 `—`，不猜 `否`。
  - **设备枚举**：使用经典 `BluetoothDevice.GetDeviceSelectorFromPairingState(true)` 与 BLE `BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)` 双 selector；`DeviceInformation.FindAllAsync(selector, properties)` 仅请求 4 个 AEP 属性：`System.Devices.Aep.DeviceAddress`、`System.Devices.Aep.IsConnected`、`System.Devices.Aep.Bluetooth.Cod.Major`、`System.Devices.Aep.Bluetooth.Le.Appearance`；不调用 `FromIdAsync`。
  - **规范化、去重、分类**：地址转大写冒号格式，无效时从 `DeviceInformation.Id` 解析，仍无则名称作为弱标识且不与其他设备合并；两路结果按规范化地址合并，同地址优先保留有效经典 `Cod.Major` 类别并令 `IsLowEnergy=true`；名称为空用地址或“未知设备”；`IsConnected` 缺失保持 `null`。类别按 CoD Major：4 Audio、1 Computer、2 Phone、3 Network、5 Peripheral、7 Wearable、其余 Other；经典类别缺失/0 且为 LE 时归 `OtherLowEnergy`（必要时按公开且已验证的 LE Appearance 映射，不引入未验证细分）；`Cod.Major=0` + LE `Appearance=0` 的本机设备显示 `其他 (BLE)`。
  - **排序与失败回退**：已连接优先，其次名称、再地址稳定排序，避免刷新跳动；属性查询失败退化为不带属性 `FindAllAsync` 的名称/地址列表或空列表并记录源健康，不能判断连接/类别时显示 `—`/`其他`；不伪造 0/false；不得调用 `FromIdAsync` 或建立设备连接。
  - **资源释放**：WinRT 对象（Radio/Adapter/DeviceInformation 结果）、Win32 查找/radio 句柄和列表引用及时释放（`using`/`Dispose`/`finally`）；单次采集失败只影响蓝牙源健康，不抛出到 UI/协调器。
- **验收**：单元解析/类别/去重/排序/失败回退测试；Win10 19045 标准用户探针验证无硬件、Radio Off/On、无设备/已配对/已连接、双模设备、无线电切换、敏感信息脱敏与原生日志脱敏；无 WinRT 类型泄漏到 Domain/Engine/UI；AOT 发布物验证通过。
- **风险与回退**：驱动对可连接/可发现与连接状态上报滞后或缺失；仅按 API 结果展示并记录限制，不跨源猜测。若采集源异常，可在 BT-04/组合根禁用蓝牙源并回到无蓝牙 UI；不保留写操作或 `FromIdAsync` 回退路径。

### BT-04 按需激活、TTL 缓存与单飞（P1）

- **现状与证据**：如果把蓝牙像核心源一样每拍无条件读取，即使用户不看性能页也会产生 WinRT/Win32 调用与句柄开销；采样协调器的并行任务与源预算会放大无谓成本。蓝牙是低频只读信息，不需要常驻线程或事件 Watcher。
- **最优建议**：完全按需激活：仅性能页可见时刷新（性能页内切换任意资源都保持激活，因为侧栏需显示计数），离开性能页调用 `SetActive(false)`；活动态缓存 TTL 默认 2 秒，单飞刷新，失败按健康降级；非活动态零 WinRT/Win32 调用，只返回最近缓存或 `Unavailable`。
- **实施要点**：
  - `WindowsBluetoothSource` 内部维护不可变 `BluetoothMetrics` 缓存、上次成功单调/墙上时间、TTL（默认 2 秒常量，可测试注入）、`_active` 标志、`Interlocked`/`SemaphoreSlim` 单飞门与取消/释放逻辑；首次激活立即触发一次刷新；命中未过期缓存直接返回；过期时若已有刷新在途，等待方直接返回缓存状态而不并发启动第二个调用。
  - 刷新走天然 WinRT 异步 API（不新增常驻线程、不 `Task.Run`、不在 UI/采样线程同步等待）；结果成功替换缓存并更新健康；失败记录 `SourceHealthTracker`、保留上次成功值到 TTL 上限，超过后返回 `Unavailable`/空字段；恢复后下一拍标 `Fresh`。
  - 在 `WinTask.Desktop` 组合根把同一 `IBluetoothSource` 实例注入 `SamplingSources` 与 `AppModel` 激活入口；`AppModel` 在进入/离开性能页以及页面可见性变化时调用 `SetActive(true/false)`；其他页面不刷新。与 RT-04/RT-05 共存：蓝牙不占用每拍 worker，`SamplingCoordinator` 读取返回缓存或不可用，不阻塞发布截止；若需要迟到缓存值立即反映，下一拍自然带入，不做 UI 队列。
  - 不写历史/导出/日志设备名或地址；不新增常驻线程、不订阅事件、不持久化缓存。
- **验收**：状态机单元测试覆盖非活动零调用、首次激活立即刷新、TTL 命中、TTL 过期单飞、并发触发只刷新一次、失败保留到上限后 `Unavailable`、恢复、释放取消；Desktop/AppModel 集成测试验证离开性能页后零调用与线程/句柄不增长；无 `Task.Run`。
- **风险与回退**：TTL 选择影响延迟与开销，先用 2 秒实测刷新 P95 与 CPU；超预算时调大 TTL 或退化为更低频，不在首版开启 DeviceWatcher；回滚只需移除蓝牙源/激活调用，不影响其他采样源。

### BT-05 性能页蓝牙只读 UI 与本地化（P1）

- **现状与证据**：现有 `PerformancePage` 已支持多种资源卡、页头、设备/统计卡、敏感信息显示与中英文；蓝牙无对应资源枚举/视图。参考截图只包含适配器/Radio/设备列表/底部统计，无电量、事件、曲线、详情或写操作。
- **最优建议**：新增独立 `Bluetooth` 资源类型，复用现有 Shadcn/AwAUI token 与布局规范，严格只读且不伪造缺失数据；**不显示概览/详情分段、不显示迷你图/图表、不显示写操作**；所有设备地址经 `SensitiveDisplay`，中英文词条齐全，960×600 窄窗无溢出。
- **实施要点**：
  - **侧栏资源卡**：新增 `PerformanceResourceKind.Bluetooth`，`Id="bluetooth"`，仅在 `IsPresent=true` 时加入资源列表，默认排在 Battery 之后并沿用现有排序/拖拽持久化、键盘 Alt+↑↓ 与 aria。卡片标题 `蓝牙`，副标题适配器名称或 `—`，数值 `{connected} 已连接 / {paired} 已配对`，使用蓝色强调；**不调用 `Charts.MiniChart`**，使用静态图标/强调瓦片，不伪造 0 曲线。
  - **页头与模式**：标题 `蓝牙`，右侧适配器名称；副标题 `已配对和已连接的设备`，右侧计数 `{connected} / {paired}`；`BuildHeader` 对 Bluetooth 跳过 `BuildPerfSeg`（无概览/详情分段）；`BuildMain` 始终显示概览，`PerfDetail` 不影响蓝牙，从蓝牙切回其他资源恢复其原有概览/详情状态；不显示 GPU 专属控件，标题/副标题沿用既有省略与间距。
  - **设备列表卡**：每行左侧状态圆点（已连接主题/成功强调，已断开 muted，未知弱化/空心）；名称粗体单行省略，提供完整 title/aria；次行 `{类别} | {地址}`，地址等宽字体并经 `SensitiveDisplay.Text` 脱敏；右侧状态 `已连接`/`已断开`/`—`。行高/悬停/选中沿用现有列表项；无连接/断开/配对/删除按钮和右键写操作；空态 `没有已配对或已连接的设备`；多设备时列表内部滚动，不撑破整页；aria-label 包含名称、类别、脱敏地址、连接状态。
  - **底部统计**（沿用性能页统计卡样式，两列）：左列 2×2 为 `已连接`、`已配对`、`可连接`、`可发现`；右列字段行为 `适配器名称`、`蓝牙地址`（脱敏）、`制造商`、`无线电状态`。有效数据源无设备时 `已连接=0`/`已配对=0`；未知/无缓存显示 `—`；无线电 `On→已开启`、`Off→已关闭`、`Disabled→已禁用`、`Unknown→—`；无线电 Off/Disabled 或 API 不可用时 `可连接`/`可发现` 显示 `—`（当前不猜 `否`；若未来 Win11 实机确认任务管理器显示 `否` 再按规格统一）。制造商按 BT-03 映射；不写伪 0。
  - **本地化与视觉**：`Loc` 新增中英文键，覆盖标题、副标题、设备计数、空态、类别、连接/断开、可连接/可发现、适配器字段、状态与未知值；复用 Shadcn token、浅/深色、高对比、减少动效、960×600 与英文扫描；不新增风格或修改 AwAUI。
- **验收（Headless/合成 `BluetoothMetrics`）**：`IsPresent=false` 不显示资源卡/相关视图；有适配器时侧栏/页头/设备行/统计正确；0 设备空态；1 连接/1 断开/1 未知排序稳定；无线电 Off/Disabled/Unknown 字段映射；类别 Audio/OtherLowEnergy/Other 文案；`SensitiveDisplay` 开关只影响地址；蓝牙页无概览/详情分段、无迷你图/无 ChartArea；960×600 无溢出；从蓝牙切到其他资源不污染 `PerfDetail`；英文扫描通过；若侧栏布局变化，重生成黄金截图并人工核对。
- **风险与回退**：不显示分段/图表可能不符合既有通用页布局假设，需以 Headless 断言锁定；蓝牙资源卡仅在适配器存在时出现，避免空占位；UI 分支与资源枚举可独立回退，无持久化/历史影响。

### BT-06 蓝牙测试矩阵、AOT/性能门禁与收口（P1）

- **现状与证据**：蓝牙尚未实现，也没有对应门禁；原方案探针暴露正式工程/文件式脚本差异、无线电 Off 时设备连接 API 异常、驱动状态滞后等风险；引入 WinRT/TFM 后必须验证 AOT、构建锁与性能不回退。
- **最优建议**：按单元、Headless、Windows 集成/实机、发布门禁四层验收；所有声明以正式工程/新产物实测为准，缺少硬件或未执行项明确记录；通过后再同步规格/ADR/验证记录，并保持整条链路可独立移除。
- **实施要点**：
  - 单元测试（无硬件）：类别映射（CoD Major/LE 回退/未知）、地址规范化/跨源去重/无效地址、排序（已连接优先、名称/地址稳定）、计数与 `—`/状态映射、源状态机（非活动零调用、激活刷新、TTL、单飞、失败保留/过期清空/恢复）、模型无冗余字段。
  - Headless/UI 测试：BT-05 全部用例，另测只读无额外操作、英文文案存在、窄窗/主题/高对比；黄金截图流程按现有方式更新并人工查看。
  - Windows 集成/实机矩阵（Win10 19045 x64 + 一个 Win11 23H2+，标准用户）：1) 无蓝牙硬件 `IsPresent=false` 无异常；2) 无线电关闭时 RadioState=Off 且已配对设备仍可枚举，连接/可连接/可发现按实际或 `—`；3) 无线电开启无设备 `0 已配对` 空态；4) 经典音频设备已配对未连接；5) BLE/双模设备去重与类别；6) 已连接经典/BLE 设备状态与计数更新；7) 无线电/连接/设备增删在 TTL 内更新；8) 非活动页面零蓝牙刷新、无异常 CPU/句柄增长；9) 关闭敏感信息显示脱敏、英文界面；10) 与任务管理器同拍对照并记录差异与未支持项；24H2/25H2 仅作可选抽查，不替代主力平台。
  - 发布门禁：`dotnet restore --locked-mode`、Release 构建、`dotnet format WinTask.slnx --verify-no-changes`、串行全量测试、英文扫描、漏洞审计、`PublishAot` 发布与冒烟、性能冒烟；记录 AOT 单文件字节数/SHA-256、冷/热启动、空闲 CPU/工作集、蓝牙激活态刷新耗时 P95，与冻结基线比较；失败停止发布并回滚 B0 依赖，不删测试/弱化断言。
  - 文档收口：更新 `wintask-ui-ux-spec.md`、`wintask-metrics-spec.md`（如新增指标字段）、`wintask-0.4.0-verification.md`、ADR/约束文档（AGENTS 与架构守卫）；B0 的预览版/包风险如适用必须记录；说明未验证项与已知差异。
- **验收**：§8 所有蓝牙相关门禁通过；B0 闸门与实机矩阵有证据；非活动态零 WinRT/Win32 调用可被测试或探针验证；整条蓝牙链路可按源/UI 分支独立回退；无历史/CLI/导出变更。
- **风险与回退**：硬件/驱动差异、Win11 实机缺失或 AOT 波动会阻塞对应结论；先由 BT-01/BT-04 隔离风险，失败回滚依赖或关闭可选源；不把不完整矩阵标记为通过。

---

## 8. 验证、性能门禁与验收矩阵

### 8.1 测试层级与验证原则

- **Domain/Engine/ViewLogic 单元（TUnit）**：分组规则、Work Unit 校验、源样本/速率/新鲜度、调度与预算、缓存状态机、蓝牙类别/去重/排序/激活状态机。
- **Windows 集成/探针**：真实系统内存/磁盘/GPU/网络/PHY/SSID/DNS、PDH Work Unit owner 校验、蓝牙适配器/Radio/设备枚举与句柄释放；探针为只读，不修改系统设置。
- **UI Headless 与 GoldenShots**：合成快照验证布局/文案/脱敏/空态/窄窗/主题/无障碍，英文扫描与黄金截图按现有流程更新并人工核对。
- **物理机人工门禁**：Win10 22H2、Win11 23H2+ 的窗口/UWP/多桌面/DPI/Narrator/IME/蓝牙硬件矩阵；受控 CPU/IO 压力测试；无数据、未执行或只有合成验证时不得标记通过。
- **纪律**：禁止删除测试、弱化断言、跳过测试或压制警告；架构测试继续强制 `Task.Run` 为零、`LibraryImport` 位置、AOT 禁止 API、文档链接/索引完整；新增 WinRT 后新增对应架构守卫。

### 8.2 统一验收矩阵

| 类别 | 验收项与阈值 |
|---|---|
| 正常 1 秒档 | 所有动态源 P99 < 300 ms；源开始延迟 P95 < 50 ms；丢拍 0；拍间隔抖动可解释 |
| 0.5 秒档 | 每拍动态源 P99 < 200 ms；发布截止 250 ms；无每拍线程创建；无队列增长；线程数稳定 |
| 故障注入 | 阻塞 5 秒、永不返回、抛异常、随机延迟源不阻塞其他源与发布；问题源标旧/不可用；恢复后 1～2 拍回到 `Fresh` 且首拍速率 N/A；无伪造 0 |
| CPU 100% | 固定拍点继续发布已有结果；核心源尽量保持新鲜；辅助源按预算标旧；UI 响应与 UI tick 门禁保持 |
| 磁盘 IO 100% | 每拍热路径无磁盘/注册表阻塞；核心快照继续；慢源隔离并标旧 |
| 数据真实性 | 首拍速率 N/A；超时/无权限/失败不写 0；源恢复重置基线；速率对照参考工具/时钟在规格容差内；缺失与真实 0 严格区分；N/A 排最后 |
| RT-09 Wi-Fi | SSID、信号质量、DNS 与任务管理器同拍对照（允许采样时差）；非 Wi-Fi/断开显示 `—`；无伪 0 |
| 兼容性 | CLI/MCP `schemaVersion=1` 字段保持；历史读取/导出兼容；ArchitectureTests 与全部串行测试通过；`Task.Run` 为 0 |
| 既有性能门禁 | 冷启动 ≤400 ms、热启动 ≤150 ms、切页 ≤50 ms、1000 行滚动 P95 ≤16.7 ms、排序 ≤100 ms、选中/键盘 ≤16 ms、UI tick ≤4 ms、空闲 CPU ≤0.2% 单核、空闲工作集 ≤80 MB（目标 60 MB） |
| 分组收尾 | GR-04/GR-05 单元与探针测试覆盖；GR-01/GR-02/GR-03 未获证据/公开契约前行为保持不变；GR-06 实机矩阵有记录；既有分组与显示契约不回归 |
| 蓝牙功能 | BT-05 全部 Headless 场景；Win10/Win11 实机 10 项矩阵；无适配器不显示资源卡；仅性能页可见时刷新，离开后零 WinRT/Win32 调用；标准权限、无写操作/扫描/事件 Watcher/GATT/FromIdAsync |
| 蓝牙性能/发布 | 激活态刷新 P95 记录；无新增常驻线程/句柄泄漏；`PublishAot` 冒烟；AOT 字节数/SHA、启动、CPU、工作集与冻结基线对照不回退；锁定还原与漏洞审计通过 |
| 文档/守卫 | ADR、规格、验证记录与 `docs/README.md`/ADR 索引同步；文档链接与索引守卫通过；未验证项明确列出 |

### 8.3 测量方法与归档

- 同机同配置、关闭无关后台任务；预热 1 次 + 正式至少 5 次取 P95；记录处理器/内存/OS 版本/构建配置/探针参数；原始数据随版本验证记录归档，不把历史数据当本次结果。
- 源级与 UI 级指标分开报告；受控负载测试记录实际 CPU/IO 压力方式与偏差；极端场景未稳定复现时写明限制，不删除失败证据。
- 性能门禁失败先定位根因，不以放宽阈值、删除断言、跳过测试或压制警告取得通过。

---

## 9. 风险、回滚与明确不做

### 9.1 主要风险与应对

| 风险 | 影响 | 应对/验证 |
|---|---|---|
| 常驻 worker 增加线程数/工作集 | 可能逼近 80 MB 工作集或增加调度开销 | 仅每拍动态源建常驻 worker；蓝牙/硬件不建常驻线程；用轻量邮箱与有界栈；实测线程数/工作集/启动 |
| 快照发布复制/池化引入分配或悬垂引用 | GC/内存增长或读到可变数据 | 发布时冻结/复制，沿用池化租约与归还测试；注入多源迟到/并发更新测试 |
| 提高采样线程优先级造成 CPU 争夺 | UI/系统响应下降 | 仅核心 worker 使用受控优先级并保持极短工作；100% CPU 压测对比 UI tick，不无限提升 |
| 源级时间戳模型跨层改动面大 | 与现有测试/CLI/历史不兼容 | 先内部侧挂元数据，保持既有 JSON 字段；分批合入，每批全量测试与探针基线对比 |
| UI 新鲜度标记破坏既有视觉/ADR-0035 | 视觉噪音、无障碍回归 | 正常外观不变；优先状态栏/诊断/悬停；源级提示可独立关闭；Headless/截图人工评审 |
| 阻塞源无法安全终止 | 关闭时等待或线程残留 | 后台线程隔离、有界等待、不创建替代线程、恢复重置基线；探针监控线程/句柄 |
| WinRT/TFM/CsWinRT 与 NativeAOT 不兼容 | 构建/发布失败或体积上涨 | BT-01 隔离分支先验证正式工程 `PublishAot`；失败即停并回滚；优先稳定投影与最小 TFM 改动 |
| 蓝牙硬件/驱动差异或 API 滞后 | 字段缺失、与任务管理器显示不同 | 未知显示 `—`、不猜值；实机矩阵记录差异；不调用 `FromIdAsync`/不写设备 |
| Win11/UWP/COM/26H2 证据不足 | 误过滤窗口或错误分组 | GR-01/02/03 先取证/等公开契约；默认不改行为；可回退；实机差异化记录 |
| PDH 与快照非原子导致 PID 复用 | 错误 owner 归组 | GR-04 创建时间约束与诊断；保留现有存在性/唯一性校验；测试覆盖 |
| 清单读取失败长期未知 | 过渡期内多应用包保持 `pkg:` | GR-05 保守语义优先、后台有限重试与负缓存；不猜测单 AUMID |
| 压力/实机环境不可用 | 部分验收无法完成 | 明确阻塞项与未验证项；不将合成结果冒充实机通过；其他独立任务不阻塞 |

### 9.2 回滚策略

- **RT**：RT-01 诊断可关闭；RT-02 TTL 可设 0 强制刷新；RT-03 仅回滚窗口恢复旧预算；RT-04 可回退到 `DedicatedAsync` 过渡实现（不得回退 `Task.Run`）；RT-05 可保留旧发布路径作短期回滚开关；RT-06 源级元数据可内部关闭而保留既有字段；RT-07 源级 UI 提示可关闭；RT-08 测试资产保留，生产降级策略按 RT-03/04 回退。
- **GR**：GR-01 新增过滤条件可单行回退并保留回归测试；GR-02 未立项即保持暂缓，若专项实施可整段移除 COM 路径；GR-03 仅扩展缝，无行为变化；GR-04 创建时间约束可单独回退，保留诊断；GR-05 重试 TTL 可关闭，保守分组规则不变；GR-06 仅证据与缺陷修复，无全局开关需求。
- **BT**：BT-01 不通过立刻回滚 TFM/包/ADR/守卫与锁文件；BT-02 可选源移除后 `SystemMetrics.Bluetooth=Unavailable`，行为回到当前版本；BT-03/04 可在组合根禁用/移除源；BT-05 资源与视图可独立移除；BT-06 失败停止发布并回滚依赖；全链路不修改历史表/导出/CLI/MCP schema。

### 9.3 明确不做项

- **全局**：不新增内核驱动、服务、WMI、厂商蓝牙库/外部进程、管理员默认权限、遥测或运行时第三方依赖；不引入运行时反射、`Type.GetType`、`dynamic`、EF Core、Newtonsoft、`Task.Run`；不修改 AwAUI；不跨平台实现/测试；不删除测试、弱化断言、跳过测试或压制警告。
- **实时采样不做**：不把 ETW 全量事件当每拍快照队列；不无限重试/不补拍/不追帧；不通过插值、复制旧值冒充新值或伪造 0 制造实时观感；不改变既有指标公式、单位、排序与 N/A 语义（除新增源级新鲜度元数据）；不默认管理员或用 `Task.Run` 替代专用 worker。
- **分组不做**：不逆向猜测 26H2 未公开类别；不默认引入 COM 依赖；不为“看起来更像任务管理器”过滤合法应用窗口；不改变既有显示/聚合/搜索契约；不使用运行期反射或新增服务。
- **蓝牙不做**：配对、取消配对、连接/断开、删除设备、开关无线电；附近设备发现/扫描/inquiry、BLE 广播 Watcher；厂商私有协议、电量/GATT、RSSI、吞吐曲线、信号图；蓝牙历史/导出/CLI/MCP schema 扩展；多适配器选择；事件驱动 Watcher/`FromIdAsync`；设备详情 Sheet/写操作确认流程；用主机名或伪 0 回退；把设备名/地址写入日志或遥测。

---

## 10. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-25 | 初版 36 项优化总览 |
| v1.1 | 2026-12-26 | 补充方案论证 |
| v1.2 | 2026-12-26 | 补充二次论证与分波次方案 |
| v2.0 | 2026-12-26 | 36 项审计重写：去除已实现/不合理项，仅保留 UWP 窗口归属与 Catalog 签名两项 |
| v2.1 | 2026-12-26 | 追加 §10 统一采样实时性与资源争用方案 |
| v3.0 | 2026-12-26 | 重写为完整最优方案：移除已落地项（UWP/Catalog/内存磁盘对齐/GPU 硬件保留/Wi-Fi PHY/固定节拍基础/`Task.Run` 清理）；整合任务管理器、系统计数接口（PDH/ETW）与同类监控工具的设计对照；保留实时采样与最新真实数据架构（RT-01～RT-08）与 Wi-Fi 信息补齐（RT-09）及完整验收/回滚 |
| 蓝牙 v1.0 | 2026-12-26 | 初版：基于 WinRT 放宽与只读探针，给出蓝牙数据模型、采集、UI、测试与阶段计划 |
| 蓝牙 v2.0 | 2026-12-26 | 逐项审计重写：按需激活/TTL、删除电量/GATT、`DeviceWatcher`/事件、`FromIdAsync` 回退、主机名回退、冗余字段、多适配器、未验证类别与 26100/preview 预设；明确蓝牙无概览/详情分段与无图表；补强 B0 AOT/依赖门禁、失败策略、验收定义 |
| v4.0 | 2026-12-26 | 三方案合一：将 ADR-0050 分组规则/收尾项、优化方案 v3.0、蓝牙方案 v2.0 合并为本文件；新增 GR-01～GR-06 与 BT-01～BT-06 详细任务；统一 Latest-Truth 架构、蓝牙按需源集成、测试/性能门禁、风险与回滚；原 ADR-0050 与蓝牙方案改为跳转归档并更新文档索引 |
| v4.1 | 2026-12-26 | 按最优方案实施记录：新增 ADR-0052（Latest-Truth 采样/新鲜度）与 ADR-0053（蓝牙只读页与 WinRT 窄例外）；RT-01～RT-09、GR-04/GR-05、BT-01～BT-05 落地，BT-06 自动化/探针/AOT 门禁执行；GR-01/02/03 保持现状、GR-06 与 Win11 蓝牙实机矩阵未验证并记入 0.4.0 验证记录 §41 |
| v4.2 | 2026-12-27 | 按用户要求新增 ADR-0054：蓝牙资源卡/页仅无线电开启（`RadioState=On`）时显示，Off/Disabled/Unknown 隐藏并自动回退；已连接设备展示 PnP 电量属性（0–100 只读，缺失 `—`，不调用 GATT/`FromIdAsync`，不扩展 CLI/MCP/历史/导出）；采集顺序约束更新为设备枚举先于适配器/Radio/Win32；记录与未验证项见 §43 |
| v4.3 | 2026-12-27 | 按用户要求新增 ADR-0055：以太网隐藏 SSID/信号强度（Wi-Fi 专属字段）、IPv6 单行显示、概览发送/接收下方与详情新增 1000 进制字节速率（保留原 Kbps/Mbps）、GPU/无线网卡/电池/蓝牙仅状态可读时显示性能卡并移除无适配器占位卡；记录与验证见 §44 |
