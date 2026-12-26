# WinTask 优化方案（审计后保留计划）

**对原 36 项优化建议逐项审计：去除已实现项与不合理项，仅保留经代码、规格与本机实测证明成立的优化项**

| 项目 | 内容 |
|---|---|
| 文档版本 | v2.1（2026-12-26，追加 §10 统一采样实时性与资源争用方案；原 §2/§3/§4 保留项与 §5 去除项审计结论不变，§2.1 中 E01/E02 的“无缺口”判断由 §10 修订） |
| 状态 | 审计后规划稿 + 采样架构追加方案待评审；实施前补 ADR-0052、同步指标规格与验证记录 |
| 适用范围 | 0.4.0 后续批次与 0.5.0 及以后；遵循 `0.x.0` 逐项叠加、`0.x.y` 仅修复与安全 |
| 关联文档 | [架构设计](wintask-architecture-design.md)、[任务与验收表](wintask-task-list.md)、[优化任务清单](wintask-optimization-task-list.md)、[指标定义](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[安全与 IPC 设计](wintask-security-ipc-design.md)、[ADR 索引](adr/README.md) |
| 原则 | 证据优先、先规格后实现；默认标准权限；不伪造 0、不插值；性能优先、功能分层；纯本地零遥测；NativeAOT 与裁剪零警告 |

---

## 0. 审计结论摘要

- 对原 [wintask-optimization-plan.md](wintask-optimization-plan.md) v1.2 的 **36 项优化建议**逐项对照当前 HEAD 源码、现有规格/ADR、验证记录与本机实测结果。
- **去除 33 项**：其中 **11 项已由当前实现或既有工程机制覆盖**（E01/E02/E03/E05/E06/E07、D07、Q01–Q04），**22 项不合理**（含部分已实现项中与现行指标定义/更新决策冲突的剩余部分，以及无实测问题、依赖未公开接口、副作用或维护成本过高、超出核心目标的项）。
- **并入 1 项**：原 OPT-P01 的窗口判定过度设计整体去除，仅把与 UWP 直接相关的“窗口归属”小范围并入原 OPT-P02。
- **保留 2 项**：
  1. **UWP / 打包应用窗口归属与身份聚合**（修订自原 OPT-P02 + OPT-P01 保留子集）；
  2. **Windows Catalog 签名校验补齐**（修订自原 OPT-E04，本机已实测复现误报）。
- 原 36 项逐项处置见 [§5](#5-去除项审计记录36-项逐项)；保留项充分论证见 §3、§4；可执行任务见 [wintask-optimization-task-list.md](wintask-optimization-task-list.md)。

---

## 1. 审计范围、方法与判据

### 1.1 范围与基线

- 被审计对象：原优化方案 v1.2 的 36 个 OPT 编号（P01–P10、D01–D11、E01–E07、U01–U04、Q01–Q04），以及对应任务清单与论证文字。
- 当前基线：仓库 HEAD `372203f`（提交序列包含已落地的进程分区头汇总/折叠 `53eb042`、版本胶囊更新闭环 `4a59107` 等）。
- 审计方式：只读检查 `src/WinTask.*` 当前源码、`docs/` 现行规格/ADR/验证记录、README 实测基线；在 Win10 19045 本机执行只读探针验证签名行为（§4.1）。

### 1.2 证据分级

| 级 | 含义 | 用法 |
|---|---|---|
| E1 | 仓库内直接证据（源码、规格、ADR、验证记录可复核） | 可直接判定“已实现”“与规格冲突”或“缺口存在” |
| E2 | 公开系统接口/官方行为说明 + 本机只读实测 | 可证明行为差异；跨系统/机型仍需复验 |
| E3 | 推断、个别经验或未实测假设 | 不作为保留理由；必须补 PoC 才可升级 |

### 1.3 保留判据（五项须同时满足）

1. **存在可复现的问题**：当前行为与既定目标或 Windows 系统事实有可验证偏差，有源码或实测证据（不得仅凭“别的产品这样做”）。
2. **根因明确且方案直接消除根因**：不是靠改展示或叠加近似规则掩盖。
3. **在硬约束内可行**：仅 `WinTask.Windows/Interop` 的 `LibraryImport`、无新增运行时依赖/WinRT/WMI/内核驱动、AOT 无反射、默认标准权限、零遥测。
4. **不破坏现行规格与门禁**：不推翻已文档化且验证过的指标定义，不引入权限或隐私副作用，性能/内存/句柄/线程门禁不回退。
5. **收益与成本/风险相称**：成本可估算、可测试、可回退，且有明确的验收判据。

任一条件不满足即为“去除：不合理”；若当前代码/既有机制已覆盖目标行为则为“去除：已实现”。

---

## 2. 审计发现总览

### 2.1 已实现或已具备的项（去除依据，E1）

| 原编号/领域 | 当前实现证据 | 审计结论 |
|---|---|---|
| 进程分区头汇总/折叠（原 P06 的一部分） | `ProcessViewLogic.SectionHeader` 已汇总 CPU/CPU 工具/内存/磁盘/网络/GPU/电源；`EmitItems`/`AppendSection` 支持 `collapsedGroups` 折叠；`docs/wintask-metrics-spec.md` 已写明分区折叠与汇总、组状态取主程序/主窗口成员、组电源取最高档；测试与提交 `53eb042` | 已实现；剩余改动与现行指标定义冲突（详见 §5） |
| 首屏采样与后台源初始化（原 E01） | `src/WinTask.Desktop/Program.cs` 在窗口创建前创建并启动 `WinTask-Sampler` 线程，采样源并行 fan-out、单源 2000 ms 预算；`PdhGpuSource` 首次 PDH 初始化在后台 `Task.Run`，不阻塞采样；`HardwareService`/`HardwareInfoSource` 为按需懒加载并缓存；`ProcessMetadataService` 有界后台预取 | 不成立（已实现） |
| 慢变源缓存/预算（原 E02） | `SamplingCoordinator` 源级超时 + `SourceHealthTracker` 失败退避；`CpuFrequencySampler` 独立定时器；`HardwareInfoSource` 缓存；`ProcessMetadataService` 重试/清理 TTL；`PdhGpuSource` 复用 PDH 会话与引擎缓存；`WindowsNative`/ETW 源已有独立生命周期 | 无实测缺口，不成立 |
| 缓存/有界资源（原 E03 大部分） | `ProcessMetadataService` 预取队列容量上限 512、失败重试 30 s、过期清理 300 s；`WindowsProcessIconSource` LRU 上限淘汰；历史/图表环形缓冲固定容量；`PdhGpuSource` 引擎/适配器表复用；无实测泄漏 | 已实现；无需新增通用治理项 |
| 系统调用与句柄复用（原 E05） | `NativeProcessSnapshotSource` 每拍单次 `NtQuerySystemInformation`，元数据默认读取走异步缓存；Windows 适配器普遍使用 `SafeHandle`/`try-finally`；ETW/PDH/GDI 句柄集中释放 | 已实现（现有代码规范） |
| 自身工作集修剪（原 E06） | `Program.cs` 已有 `_memoryTrimTimer` + `ApplyIdleTrim` + `TrimMemory(aggressive: true)` + GC.Collect 空闲修剪路径；探针 `--probe` 已输出工作集/私有/GC 前后对比 | 已实现，不再重复 |
| 性能门禁（原 E07） | `.github/workflows/ci.yml` 已有构建、格式、串行全量测试、英文扫描、漏洞审计、AOT 冒烟/发布、性能冒烟（1000 行 `tests/WinTask.Performance`）；`docs/wintask-test-performance-plan.md` 定义全部门禁 | 既有工程机制，非新优化项 |
| 电池/磁盘细节字段（原 D07 大部分） | `BatteryProbe` 已实现设计容量/满充容量/循环次数/健康度/预计剩余时间/序列号；`DiskProbe`/`HardwareInfoSource` 已实现 NVMe 健康日志、SMART 温度/通电时长/属性解析 | 已实现；剩余 Wi‑Fi SSID 等无需求，不立项 |
| 更新手动下载/重启闭环（原 U01 一部分） | 标题栏版本胶囊已支持下载进度、重启更新与更新器自动替换（`4a59107`）；`UpdateVerifier` 有 SHA-256/签名检查/`.old` 回滚；`UpdateSettings` 仅检查开关/延迟/忽略版本 | 完成度已满足“默认离线、手动更新验签”既定决策；自动下载/自动更新与该决策冲突（见 §5） |
| 规格/测试/验证机制（原 Q01–Q04） | `docs/wintask-metrics-spec.md`、UI/UX 规格、ADR、验证记录、分层测试、`WinTask.ArchitectureTests` 守卫已存在且在 CI 执行 | 属既有工程流程，不作为独立优化项；相关要求已并入保留项任务验收 |

### 2.2 保留项数量与缺失证据的关系

审计后只保留 2 项，并非遗漏，而是原方案中：
- 多项数据源/体验建议来自“其他工具的功能清单”，缺少 WinTask 自身的**问题证据**（无用户症状、无实测对比、无指标缺口）；按判据 1 不能作为优化项。
- 多项触及**既定产品决策或现行指标定义**（手动更新/默认离线、无真实瓦数、组状态取主程序/电源取最高档、分区按名单与系统路径等）；按判据 4 不能成立。
- 多项在**当前源码中已实现或已由现有机制覆盖**；按判据 1 去除，避免重复建设。
- 高成本/高风险项（WSL、SRUM 未公开导出、蓝牙移除、内存清理、电源模式、Explorer 右键等）不满足判据 3–5，去除。

---

## 3. 保留项一：UWP / 打包应用窗口归属与身份聚合

**修订关系**：保留原 OPT-P02 的核心（UWP/打包应用身份与聚合），并入已去除的 OPT-P01 中经筛选的窗口归属子集。原 P01 的 owner/工具窗/NOACTIVATE/ghost/窗口 band/脱离标题匹配等大量规则均**不再保留**（理由见 §5）。

### 3.1 问题与证据（E1）

1. **窗口归属仅按 PID 近似**：`src/WinTask.Windows/WindowsNative.cs` 的 `FillWindowStates`/`EnumWindowStateCallback` 只以 `IsWindowVisible` + `GetWindowThreadProcessId` 收集 PID，并直接产生 `HasVisibleWindow`。UWP 顶层窗口由 `ApplicationFrameWindow` 承载，其窗口 PID 可能是宿主而非实际应用进程，内部 `CoreWindow` 才属于应用进程；同时 DWM cloaked 的隐藏/挂起窗口仍可能具备可见标志。
2. **应用身份仅按 exe 名**：`src/WinTask.Engine/ProcessMetricsTracker.cs` 的 `Grouping.NameFor` 只取路径去扩展名或 exe 基名；`src/WinTask.Engine/ProcessViewLogic.cs` 与 `src/WinTask.Domain` 中没有 `PackageFullName`、AUMID、沉浸式标志或包聚合键。单应用包被拆成宿主多行、多应用包无法按 AUMID 拆分，是当前可复现的归属错误。
3. **UWP 图标与名称未解析包资源**：`docs/adr/0034-friendly-process-names-and-app-icons.md` 与 `docs/wintask-0.3.0-verification.md` 记录“UWP/MSIX 应用图标仍通过 exe/shell 图标提取，未解析 Appx 清单资源”；当前 `ProcessRowView`/`ProcessRow` 也没有包身份字段。
4. **后果**：Windows 内置/商店应用在进程页无法按应用正确聚合与命名，应用/后台分区、进程数、资源汇总与原生任务管理器出现可观察偏差；这直接违背产品“应用视图按应用身份聚合、可对照原生任务管理器”的核心目标（现行指标规格 §进程分组与用户既定 Q4/Q7/Q8 目标）。

### 3.2 根因与方案（最小充分范围）

根因是“把窗口归属等同于顶层窗口 PID”且“把应用身份等同于可执行文件名”。方案只补齐这两项事实，不重写现有分组/分区体系：

**A. UWP 窗口归属（仅公开、最小规则）**
- `EnumWindows` 中遇到 `ApplicationFrameWindow`：枚举其子窗口找到不同于帧窗口 PID 的 `CoreWindow` 所属 PID，把可见窗口归属到该应用进程；`ApplicationFrameHost.exe` 不再因此获得假的应用窗口。
- 使用 `DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, ...)` 排除 cloaked 窗口（如挂起/虚拟桌面隐藏的窗口），避免把不可见窗口算作应用入口。
- **不保留**原 P01 的 owner/工具窗/NOACTIVATE/ghost 映射/`GetWindowBand`/脱离 CoreWindow 的 AUMID/标题回退等规则：它们依赖未公开接口或更大维护面，且当前无 WinTask 实测证据表明需要；仅做与本项直接相关的上述最小归属。
- 窗口扫描结果保持现有 `(visiblePids, hungPids)` 接口，新增窗口归属时保持同一快照内窗口枚举一次；`HasVisibleWindow` 现有消费方（分组、分区、搜索）兼容，不新增绘制热路径开销。

**B. 打包应用身份与聚合**
- 新增公开 API 采集（仅 `src/WinTask.Windows/Interop` 的 `LibraryImport`）：`GetPackageFullName`、`GetApplicationUserModelId`、`IsImmersiveProcess`；包身份结果走现有元数据缓存/有界预取路径（按 `ProcessKey` 键），不放入每拍主采样循环。不引入 WinRT（`Windows.ApplicationModel`）接口。
- 分组键仅适用于有包身份的进程：
  - 单应用包：`pfn:<PackageFamilyName>`（从 `PackageFullName` 推导 `Name_PublisherId`）；
  - 多应用包：`aumid:<AUMID>`（当同包中不同非辅助 AUMID 多于一个，或可读的 `AppxManifest.xml` 可见应用数 > 1）；
  - 包内根进程优先顺序：有可见窗口（按 A 归属后的结果）> 非系统宿主 > 创建时间更早 > PID 更小；打包进程只挂包根，不进入普通血缘聚合。
  - 无包身份进程继续使用现有 `Grouping.NameFor` 与 `AppIdentityTree`/`ExecutableName` 逻辑；**保留**已有 `ExecutableName` 与 `Unified` 设置、Session 0 主程序选择、归属原因等全部行为。
- 包显示名与图标：仅当包安装目录可读时解析 `AppxManifest.xml` 的显示名/Logo 路径并缓存；不可读/解析失败严格回退现有 `DisplayName`/shell 图标，不伪造、不因权限拒绝报错。**不保留**旧方案中的 `notepad.exe` 排除特例（无合理依据）及其他逆向特例。
- 数据边界：manifest 解析限制文件大小/节点数/应用数；包元数据缓存按 `ProcessKey` 清理并设有上限；失败返回空值回退。

### 3.3 可行性、备选与成本

| 维度 | 论证 |
|---|---|
| 接口公开性 | `GetPackageFullName`/`GetApplicationUserModelId`/`IsImmersiveProcess`/`GetPackagePathByFullName` 为公开 Win32 API；`ApplicationFrameWindow` 子窗口枚举、`DwmGetWindowAttribute(DWMWA_CLOAKED)` 为公开行为；不依赖 `user32` 未公开序号、`GetWindowBand`、ghost 映射等 |
| 约束内实现 | 新声明只放 `src/WinTask.Windows/Interop`，`LibraryImport` 源生成、固定布局结构体；无反射/动态/WinRT/新运行时依赖；元数据解析在后台线程，预览/属性访问不进入绘制循环 |
| 权限与降级 | 默认标准权限；受保护进程/拒绝访问/无 manifest 时保持现有 exe 名、图标与分组，不显示假数据；不提升权限、不修改系统设置 |
| 性能 | 包身份查询只在元数据预取/缓存未命中执行；窗口归属复用每拍已有的一次 `EnumWindows`；不新增每拍进程句柄打开；验收要求 600 进程快照 P95 ≤10 ms、空闲 CPU/工作集门禁不回退 |
| 备选否决 | ① 不解析包身份（维持现状）：UWP 应用继续误分组/误命名，不能解决已复现偏差；② 使用 WinRT `PackageManager`：违反零 WinRT/无额外投影约束；③ 扩展完整“大类判定链 + 关键进程表 + 反逆向特例”的重方案：无 WinTask 实测证据且与现行分类规格冲突，已整体去除 |
| 成本/收益 | 中等成本和低权限风险，换取 Windows 内置/商店应用的应用行、名称、图标、计数与分区正确性；保留现有分组选项与回退，无破坏性默认迁移 |

### 3.4 验收与退出条件

- **测试**：窗口归属（`ApplicationFrameWindow` 子 PID、DWM cloaked 排除、普通窗口行为不变）；包身份（PFN/AUMID 推导、单/多应用包、辅助宿主、manifest 缺失/不可读、权限拒绝回退、缓存上限）；分组与显示（包聚合根、标题/图标回退、旧 `AppIdentityTree`/`ExecutableName`/`Unified`/Session 0/归属原因回归、搜索与折叠）；性能（快照耗时、空闲 CPU、工作集、句柄/线程）与 Headless/黄金截图（仅可见 UI 变化时）。
- **实机**：Win10 19045 与 Win11 23H2+ 抽样（设置/照片/计算器/Store 应用、多应用系统包、最小化挂起场景），对比原生任务管理器的应用行数量、标题与成员，差异可逐条解释为权限回退或规则定义。
- **退出/回滚**：若目标机包 API 或窗口归属无法稳定工作，则保持现有 exe 身份/窗口逻辑并仅对可用部分启用；任何性能门禁回退则回退该变更；`ExecutableName` 旧模式与包身份回退路径必须通过测试。

---

## 4. 保留项二：Windows Catalog 签名校验补齐

**修订关系**：保留原 OPT-E04 的核心；实际探测已排除“无需实现”的可能（存在可复现误报）。

### 4.1 实测证据（E2，本机 Win10 19045）

- 当前 `src/WinTask.Windows/WindowsSignatureService.cs` 的 `VerifyAuthenticode`：以 `WINTRUST_ACTION_GENERIC_VERIFY_V2`、`UnionChoice = WTD_CHOICE_FILE`、`ProvFlags = 0x1000 | 0x10` 调用 `WinVerifyTrust`；返回 `TRUST_E_NOSIGNATURE (0x800B0100)` 时映射为“未签名”；代码中没有 `CryptCATAdmin*` 目录签名路径。
- 本机只读探针（同参数调用 `WinVerifyTrust`）：
  - `kernel32.dll`、`win32u.dll` 返回 `0x00000000`（有效）；
  - `notepad.exe`、`cmd.exe` 返回 `0x800B0100`（无签名）；
  - 独立签名查询显示 `notepad.exe`、`cmd.exe` 的签名类型为 **Catalog**、状态 **Valid**。
- 结论：存在 **catalog 签名的有效 Windows 可执行文件被当前服务判为“未签名”** 的真实误报；根因是只做内嵌 Authenticode 验证，没有目录签名回退。该结论需在 Win11 23H2+ 复验，但该缺陷本身可由公开 Catalog API 方案直接根治。

### 4.2 方案（最小正确性修复）

- 在 `src/WinTask.Windows/Interop` 增加 `wintrust.dll` 的 `LibraryImport` 声明：`CryptCATAdminAcquireContext2`、`CryptCATAdminReleaseContext`、`CryptCATAdminCalcHashFromFileHandle2`（按需兼容旧接口）、`CryptCATAdminEnumCatalogFromHash`、`CryptCATCatalogInfoFromContext`、`CryptCATAdminReleaseCatalogContext`（全部公开 Win32 API）。
- `WindowsSignatureService` 流程调整为：
  1. 现有 PE 头/文件可读性检查（先判断是否存在安全目录/是否 PE，避免对非 PE 做无谓哈希）；
  2. 先沿用 `WinVerifyTrust` 验证内嵌 Authenticode；成功 → Signed，明确篡改/不可信 → Invalid；
  3. 仅当结果为 `TRUST_E_NOSIGNATURE`（或等效无内嵌签名）时，按 Catalog 路径校验：计算文件 SHA-256（并在需要时兼容 SHA-1）哈希 → 枚举匹配目录 → 用目录上下文验证（`WinVerifyTrust` 的 `WTD_CHOICE_CATALOG` 或 `CryptCATAdmin` 校验流程）→ 有效则 Signed，枚举不到则 Unsigned，验证失败则 Invalid/Unknown；
  4. 结果继续通过现有 `SignatureInfo`/`ISignatureService` 返回，不改变 UI 字段名称与颜色语义；签名者名称不可得时保持可空。
- 调用发生在现有 `GetAsync` 的后台任务中（`Task.Run`），不阻塞 UI/采样线程；可用现有按需详情/签名请求路径；新增文件级短时缓存或按请求去重需有上限并可清除（若实现），不得引入无界字典/常驻句柄。
- 约束：不引入 PowerShell/external 进程、不引入 WinRT、不新增依赖；无需管理员权限；所有句柄/目录上下文用 `try/finally` 或 `SafeHandle` 释放。

### 4.3 备选与否决

| 备选 | 否决理由 |
|---|---|
| 继续只依赖现有 `WinVerifyTrust` | 本机实测证明 catalog 签名文件会被误判为未签名（§4.1） |
| 调用 `Get-AuthenticodeSignature` / 外部进程 | 引入进程启动延迟、输出解析脆弱，违反无新外部依赖与性能优先 |
| 显示“未知”而不校验 Catalog | 仍无法给出真实签名状态，属数据不完整；有公开 API 可直接解决 |
| 引入 WinRT 包/证书 API | 违反无 WinRT 约束，且无必要 |

### 4.4 验收与退出条件

- **测试**：catalog 签名样本（本机 `notepad.exe`、`cmd.exe`，Win10 19045/Win11 23H2+ 可用样本）由“未签名”变为“有效/已签名”；内嵌签名有效样本保持已签名；无签名文件（新建非 PE/未签名 PE 副本）为未签名；篡改文件/无效签名为无效；非 PE/不可访问文件走现有回退；重复调用缓存/句柄释放与并发调用测试。
- **性能/资源**：单次详情签名查询不阻塞 UI；哈希/目录校验仅在请求路径执行，无新增常驻线程/无句柄或目录上下文泄漏；不改变采样/空闲 CPU/工作集门禁。
- **退出/回滚**：若 `CryptCATAdmin*` 在目标系统不可用或校验结果不稳定，保留现有 `WinVerifyTrust` 结果并把 Catalog 结果标为不可用，不把未验证文件标为有效；实现可独立回退（仅移除 Catalog 分支）。

---

## 5. 去除项审计记录（36 项逐项）

**汇总**：保留 2 项（P02、E04）；并入 1 项（P01 → P02 窗口归属子集）；去除 33 项（已实现或既有机制覆盖 11 项；不合理 22 项）。原编号不连续保留，仅作审计追溯。

| 原编号 | 名称 | 处置 | 依据与理由（对应判据） |
|---|---|---|---|
| OPT-P01 | 严格可见窗口判定 | **并入 P02** | 原规则中 owner/工具窗/NOACTIVATE/ghost/`GetWindowBand`/脱离标题匹配等过度逆向且部分依赖非公开接口；仅保留“ApplicationFrameWindow→子 CoreWindow PID + DWM cloaked 排除”作为 UWP 窗口归属最小子集并入保留项一 |
| OPT-P02 | UWP / 打包应用身份与聚合 | **保留（修订）** | 缺口有源码/ADR/验证记录证据（§3.1）；范围收窄为窗口归属 + 公开包身份 + 打包分组/显示回退；去除 Notepad 特例与完整大类链扩展 |
| OPT-P03 | 应用/后台/Windows 大类判定链 | **去除：不合理** | 现行指标规格已明确“Windows 分区按宿主名单与 System32/SysWOW64/WinSxS 路径判定”、应用以可见窗口根及其树为准；无 WinTask 实测偏差证据；完整链（14 项手工表、SCM 父进程投票、PickerHost/Sidebar 旧特例）维护成本高且易随系统版本失效；不作变更 |
| OPT-P04 | 服务宿主友好组标题与多服务计数 | **去除：不合理** | 33 项硬编码本地化服务组名表维护成本高、收益有限；服务详情 Sheet 已展示 svchost 承载服务；无用户需求证据；不符合判据 1/5 |
| OPT-P05 | 窗口/服务子行展开与角色名 | **去除：不合理** | 窗口与承载服务已在详情 Sheet 呈现；把非进程行加入虚拟化进程表会扩大交互/无障碍/键盘/性能回归面；无需求证据；判据 1/5 不满足 |
| OPT-P06 | 组级聚合与状态补齐（原“分区头汇总”） | **去除：已实现/不合理** | 分区头资源汇总与整类折叠已实现（`SectionHeader`/`EmitItems`，`53eb042`，`docs/wintask-metrics-spec.md` 已记录）；剩余“组状态聚合/组电源重算”与现行指标定义（状态取主程序/主窗口成员、电源取组内最高档）冲突，修改无证据且影响已验证测试；保持现状 |
| OPT-P07 | 特殊进程与 DPC/ISR 伪进程 | **去除：不合理** | 引入 DPC/ISR 周期 API、伪进程与总量重算，涉及指标定义/CLI/历史/操作白名单多处变更；无用户需求或实测偏差；判据 1/4/5 不满足 |
| OPT-P08 | 搜索匹配与整组保留语义 | **去除：不合理** | 默认“任一成员命中即展示整组”会降低搜索精确度；当前“过滤命中成员并自动展开”属现有验证行为；无需求证据，改变默认反而可能造成回归；保持现状 |
| OPT-P09 | 组标题窗口/开始菜单友好名 | **去除：不合理** | 需 Shell 属性 COM 解析与窗口缓存；仅影响少数缺版本资源的应用标题；收益/成本不匹配且无需求；判据 5 不满足 |
| OPT-P10 | 进程操作与自动化小增量 | **去除：不合理** | 重启进程/文件属性非核心需求；写 `RunMRU` 注册表属系统侧写入，收益低、维护与兼容成本高；判据 1/5 不满足 |
| OPT-D01 | D3DKMT 纯 WDDM 每进程 GPU/NPU | **去除：不合理** | 现行 GPU 页已按 ADR-0045 与任务管理器对齐（PDH 引擎/显存 + D3DKMT 温度/时钟）；PDH 首次初始化已在 `PdhGpuSource` 后台执行，不存在需切换的实测阻塞；`D3DKMTQueryStatistics` 的驱动/系统差异风险高、无实测缺陷；判据 1/4/5 不满足 |
| OPT-D02 | ETW 每进程磁盘 I/O 与 DNS | **去除：不合理** | 需管理员 ETW 会话、DNS 事件涉及隐私与大量字段解析，现有 I/O 定义已在指标规格中记录；无用户需求/偏差证据；管理员依赖与性能门禁风险高；判据 1/3/5 不满足 |
| OPT-D03 | 单进程实时监控页 | **去除：不合理** | 依赖被去除的 D02；新增管理员页面与大量 UI/测试面，现有详情 Sheet、历史回放、Why Slow、等待链已覆盖诊断需求；无需求证据；判据 5 不满足 |
| OPT-D04 | SRUM 应用历史 | **去除：不合理** | 依赖 `srumapi.dll` 未公开导出与未文档化记录结构，跨版本脆弱；新增整页数据/隐私面且无需求；判据 3/5 不满足 |
| OPT-D05 | Energy Meter Interface 功耗 | **去除：不合理** | 与现行指标规格“不显示实测瓦数”冲突；依赖设备固件/V2 通道与 AC 条件，收益有限；判据 1/4 不满足 |
| OPT-D06 | 蓝牙状态、设备与电量 | **去除：不合理** | 核心任务管理器/性能监控之外的功能扩张；需要设备/移除权限与确认路径，无需求；判据 1/5 不满足 |
| OPT-D07 | Wi‑Fi 当前连接与电池/磁盘字段 | **去除：已实现** | 电池设计/满充容量、循环、健康、预计剩余时间/序列号已在 `BatteryProbe`；NVMe 健康/SMART 温度等已在 `DiskProbe`/`HardwareInfoSource`；剩余 Wi‑Fi SSID 等非核心且无需求；不立项 |
| OPT-D08 | 启动项来源扩展 | **去除：不合理** | 启动页已覆盖 Run、启动目录、打包启动、计划任务（与任务管理器启动应用范围一致）；服务已有独立页面；扩展服务/驱动/Winlogon/IFEO/AppInit/BootExecute 增加权限与注册表风险且无需求；判据 1/3/5 不满足 |
| OPT-D09 | 系统内存列表清理 | **去除：不合理** | 清 Standby/Working Set 有副作用（后续 I/O 抖动）、需管理员与提权流程，与性能优先相抵触且无需求；判据 3/5 不满足 |
| OPT-D10 | 电源计划/电源模式切换 | **去除：不合理** | 超出任务监控核心；需系统电源写操作与权限/策略差异，无需求；判据 1/5 不满足 |
| OPT-D11 | WSL 2 进程监控 | **去除：不合理** | 需跨系统 Linux agent、root 部署、AF_HYPERV 与独立安全评审，成本/风险不匹配；此前已决定不进入当前范围 |
| OPT-E01 | 首屏快路径与异步硬件发现 | **去除：已实现** | `Program.cs` 在窗口前启动采样线程；`PdhGpuSource` 后台初始化；`HardwareService`/`HardwareInfoSource` 懒加载缓存；`SamplingCoordinator` 源并行 + 2000 ms 预算；无新增缺口 |
| OPT-E02 | 慢变数据分级刷新与变更检测 | **去除：已实现/无证据** | 已有源级预算/超时/健康退避、`CpuFrequencySampler` 定时器、`HardwareInfoSource` 缓存、`ProcessMetadataService` TTL、PDH 会话缓存；没有实测显示需要新增 TTL/变更检测，按判据 1 去除 |
| OPT-E03 | 缓存与有界资源管理 | **去除：已实现** | `ProcessMetadataService` 队列上限 512/重试/过期清理；`WindowsProcessIconSource` LRU 上限；固定大小历史/图表环形缓冲；现有采样缓存有界；无泄漏或增长证据 |
| OPT-E04 | 异步签名校验与 Catalog 兜底 | **保留（修订）** | 本机实测证明 catalog 签名文件被误报未签名（§4.1）；保留为最小正确性修复（公开 `CryptCATAdmin*` 回退 + 测试），不引入额外后台架构/UI 改造 |
| OPT-E05 | 系统调用与句柄复用 | **去除：已实现** | 每拍单次 `NtQuerySystemInformation`；元数据异步缓存；句柄 `SafeHandle`/`try-finally`；PDH/GPU 会话缓存与集中释放；现有代码已遵循 |
| OPT-E06 | 自身工作集修剪与空闲内存治理 | **去除：已实现** | `Program.cs` 已存在 `_memoryTrimTimer`/`ApplyIdleTrim`/`TrimMemory(aggressive)`/GC 空闲修剪与工作集探针；不需要重复实现 |
| OPT-E07 | 新增能力性能与回归门禁 | **去除：现有机制** | CI 已包含格式、串行全量测试、英文扫描、漏洞审计、AOT 冒烟/发布、性能冒烟；`wintask-test-performance-plan.md` 已定义门禁；验证要求并入保留项任务验收 |
| OPT-U01 | 更新行为分级与更新提示 | **去除：部分已实现/其余不合理** | 标题栏版本胶囊手动下载/进度/重启更新/更新器替换已实现（`4a59107`）并有校验与回滚；自动下载/自动更新档位与既定“默认离线、手动更新验签”决策冲突，无新需求；不改变更新模型 |
| OPT-U02 | 更新代理与镜像传输 | **去除：不合理** | 代理/镜像扩大网络信任与配置面；现有官方 GitHub/SHA-256/签名校验与手动更新已足够；无需求证据；判据 3/5 不满足 |
| OPT-U03 | 设置项增量 | **去除：不合理** | 字节单位制/导航页显示/托盘指标/图表配色/字体等属个性化扩展，无需求证据、增加设置与测试维护面；当前设置 13 分类已满足核心使用 |
| OPT-U04 | 文件占用 Explorer 右键集成 | **去除：不合理** | 写 HKCU Shell 键增加清理/滥用与兼容面，文件占用页已可用；无需求；判据 5 不满足 |
| OPT-Q01 | 内部一致性规则库 | **去除：现有流程** | 规格/ADR/备注已有且持续维护；仅为保留项补必要规则说明与测试即可，不单独立项 |
| OPT-Q02 | 测试矩阵扩展 | **去除：现有流程** | 已有分层测试、合成快照、Headless、黄金截图、集成与 CI 门禁；保留项按现有测试体系补测试，不另立通用优化项 |
| OPT-Q03 | 本地化资源与配置结构 | **去除：现有流程** | 当前双语资源与源生配置已满足 0.4 范围；扩展语言/资源重组无需求（已决定不纳入 0.4，属范围外）；暂不立项 |
| OPT-Q04 | 测量、开关与回滚 | **去除：现有流程** | 验证记录、性能/工作集探针、CI 门禁、ADR/回退流程已存在；保留项按现有流程验收，不再作为独立优化项 |

---

## 6. 反方质疑与回应（审计论证）

| 质疑 | 回应 |
|---|---|
| 36 项只保留 2 项，是否遗漏了有价值的优化？ | 每项均按五项判据逐条核查（§5 列出依据）；原方案多数来自其他工具功能清单或未验证假设，没有 WinTask 的缺陷/需求证据。保留项均有 E1/E2 直接证据，去除项可按恢复条件单独立项，不是永久否定 |
| 为什么把原 P03 大类规则也去除？它不是任务管理器对齐的核心吗？ | 现行指标规格已明文定义分区分类（名单 + System32/SysWOW64/WinSxS 路径）并通过既有测试；没有 WinTask 与原生任务管理器的实测偏差证据。原方案引入 14 项路径表、SCM 推导、PickerHost/Sidebar 等硬编码/逆向规则，维护风险高且可能破坏已验证行为，按判据 1/4/5 去除 |
| 原 P06 组状态/组电源为什么去除？ | 分区头汇总与折叠已实现；组状态取主程序/主窗口成员、电源取组内最高档是现行指标规格的明确规则，已有测试与文档验证；改成其他聚合规则属于需求变更而非无争议优化，且无用户证据，保持现状 |
| 只补 UWP 与 Catalog 两项，是否风险最低？ | UWP 缺口的根因是窗口归属与身份键缺失，改动限定在公开 API + 现有元数据/分组路径，保留旧模式/回退；Catalog 是已复现的签名误报，公共 `CryptCATAdmin*` 回退不改变 UI 与权限；两项均可测试、可回退、无新依赖，风险显著低于数据源/系统操作大项 |
| 为什么不做 D3DKMT GPU/NPU 与 ETW 文件/DNS？ | 当前 GPU 数据（PDH+D3DKMT，ADR-0045）已与任务管理器对齐、初始化已后台化；ETW 文件/DNS 需管理员且涉及隐私/新指标定义；均无实测缺陷或用户需求，不满足判据 1/4/5 |
| 为什么不做更新代理/自动更新？ | 既定决策为默认离线、手动检查/更新验签；版本胶囊已完成手动下载/重启/更新器替换与校验回滚；引入镜像/自动档位扩大信任面与配置复杂度且无需求 |
| 工作集未达 80 MB 门禁，为什么去除 E06/资源治理项？ | 空闲修剪、GC、缓存/有界队列机制已在代码中（Program.cs/ProcessMetadataService/图标 LRU/固定缓冲）；原 E06/E03 没有提供新的问题证据或方案；应在实际测量发现剩余构成后再单独立项，而不是重复已有机制 |
| 去除项如何恢复？ | 任一项出现可复现缺陷/明确需求，且满足保留判据五项（含 ADR、隐私/权限评审、基线与退出条件）时可重新立项；本审计不归档证据以外的实现承诺 |

---

## 7. 工程约束、优先级与实施顺序

### 7.1 硬约束（保留项实施必须满足）

- 仅 `src/WinTask.Windows/Interop` 使用 `LibraryImport` 源生成；禁止 `DllImport`、运行期反射、`dynamic`、WinRT、WMI、内核驱动与新增运行时依赖。
- 默认标准权限；不新增提权路径；不写 HKLM/系统设置；MCP 保持只读；纯本地零遥测。
- 数据真实性：缺测/权限拒绝/不可用显示 `—` 与原因，不伪造 0；不记录敏感字段。
- 规格先行：UWP 窗口归属/包身份/聚合规则与 Catalog 校验行为更新 `wintask-metrics-spec.md`（如需）与相关 ADR/规格；UI 可见变化先更新 UI 规格与无障碍文案。
- 性能/内存门禁不回退：既有 CI 与性能计划中的冷/热启动、切页、1000 行滚动、排序、UI tick、空闲 CPU、空闲工作集 80 MB、快照耗时等要求保持；每项改动提供同机基线对比与回退。

### 7.2 优先级与顺序

| 顺序 | 保留项 | 优先级 | 依赖 | 说明 |
|---|---|---|---|---|
| 1 | 保留项一：UWP / 打包应用窗口归属与身份聚合 | P1 | 规格/ADR 与测试夹具先行 | 直接修正 Windows 应用归属与聚合；先做窗口归属与包身份采集，再改分组与显示，保留回退 |
| 2 | 保留项二：Windows Catalog 签名校验补齐 | P1 | 独立（可与项一并行，各自 ADR/测试） | 已复现签名误报的正确性修复；改动集中 `WindowsSignatureService` 与 Interop |

任务拆分、改动位置、步骤、验收与验证命令见 [wintask-optimization-task-list.md](wintask-optimization-task-list.md)。

---

## 8. 风险与待验证清单

| 项 | 待验证内容 | 验证阶段 |
|---|---|---|
| UWP 包 API | `GetPackageFullName`/`GetApplicationUserModelId`/`IsImmersiveProcess`/`GetPackagePathByFullName` 在 Win10 19045 与 Win11 23H2+ 标准权限下对普通/UWP/受保护进程的可读性、失败码与回退 | 保留项一实现前 PoC / 集成测试 |
| UWP 窗口归属 | `ApplicationFrameWindow` 子 `CoreWindow` PID 枚举、DWM cloaked 标志、最小化/挂起 UWP 的窗口表现；多显示器/虚拟桌面场景 | 保留项一实机抽样 |
| Manifest/图标 | 包目录 `AppxManifest.xml` 与 Logo 资源在目标机是否可读；解析失败/权限拒绝回退；多应用包与辅助宿主识别 | 保留项一测试 |
| 分组兼容 | 包聚合键（PFN/AUMID）与现有 `AppIdentityTree`、Session 0 主程序、旧 `ExecutableName`/`Unified`、搜索/折叠/归属原因的回归 | 保留项一回归测试 |
| Catalog 签名 | 更多 catalog 签名样本（不同 Win10/Win11 版本）、SHA-256/SHA-1 目录兼容、并发/缓存与性能 | 保留项二测试 + 目标机复验 |
| 性能/资源 | 窗口枚举/元数据解析/签名校验对首拍、稳态采样、空闲 CPU、工作集、句柄/线程的影响 | 每项完成后门禁对比 |
| 规格一致性 | 新增规则文档化后索引/链接守卫、无外部未授权符号数据、指标规格与实现一致 | 每项完成与发布前 |

---

## 9. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-25 | 初版 36 项优化总览 |
| v1.1 | 2026-12-26 | 补充 §10 方案论证 |
| v1.2 | 2026-12-26 | 补充 §11 二次论证与最优方案（Wave 1–4） |
| v2.0 | 2026-12-26 | 方案审计重写：36 项逐项对照源码/规格/本机实测；去除 33 项（已实现/不合理）、并入 1 项（P01 窗口归属子集并入 P02）；仅保留 2 项（UWP/打包应用窗口归属与身份聚合、Catalog 签名校验补齐）并补充充分论证、验收与待验证清单；任务清单同步重写为仅含保留项任务 |
| v2.1 | 2026-12-26 | 追加 §10 统一采样实时性与资源争用方案：记录全局 barrier/预算/时间戳等缺口与实测，定义固定节拍、源级常驻 worker、单飞邮箱、源级时间戳/陈旧状态、分级 TTL、极端 CPU/IO 降级与验收门禁；同步记录禁止 `Task.Run` 的异步边界清理 |

---

## 10. 追加方案：统一采样实时性与资源争用治理（2026-12-26）

> 本节是 2026-12-26 用户提出的统一采样设计要求，独立于 §2 原 36 项审计结论；§2.1 中 E01「首屏快路径与异步硬件发现」与 E02「慢变数据分级刷新」的“无缺口”判断以本节为准修订。实施前补 ADR-0052 并同步 `docs/wintask-metrics-spec.md`、任务清单与验证记录。

### 10.1 目标、约束与保证边界

- **目标**：前台间隔 0.5/1/2/5 秒可配；每拍在绝对时间边界启动；正常条件所有动态源远低于间隔完成；CPU 100%、磁盘 IO 100%、单个源阻塞等极端条件下，核心数据继续按最小延迟发布，慢源真实降级，不拖住整拍或其他源，恢复后自动回到正常节拍。
- **硬约束**：默认标准权限；不新增服务/内核驱动/运行时依赖；不写 HKLM；NativeAOT/裁剪零警告；零遥测；来源与权限不可得显示 `—`，真实 0 与 N/A 严格区分；不插值。
- **保证边界**：Windows 用户态没有硬实时保证，同步 PDH/驱动/内核调用可能被系统或驱动无限阻塞；本节不承诺“任何情况下所有调用必在 1 秒返回”。可以严格保证：调度节拍不累计漂移、错拍跳过不补拍、单源隔离、每拍在发布截止时刻必发布、每个数值携带真实采样时间与状态、超时显示旧/不可用而非伪造新值或 0、迟到结果不阻塞后续拍。

### 10.2 当前实现基线与缺口（2026-12-26）

- **已落地**（`ae51cd1` 及本轮 `Task.Run` 清理）：采样循环改为固定截止时刻 `PlanNextTick`（扣除单拍采样耗时，超时重同步）；采样线程优先级 `Normal`；性能页正常运行时间在实时窗口按快照时间戳外推到绘制时刻；全部 `Task.Run` 清除并通过 ArchitectureTests 守卫，同步 Win32/PDH/SQLite 调用统一经 `DedicatedAsync` 专用后台线程桥接为 Task/ValueTask，天然异步的管道、定时器、延迟直接 await。
- **源耗时实测**（本机 Win10 19045，标准权限，单项重复采样）：进程快照中位数 8.2 ms（最大 45.4 ms）、GPU 4.4 ms（最大 9.1 ms）、磁盘 0.37 ms（最大 9.9 ms）、网络 4.1 ms（最大 17.5 ms）、Work Unit 0.16 ms（最大 2.7 ms）、电池 0.02 ms；硬件信息 380.8–556.2 ms 但属于懒加载缓存源，不在每拍路径。窗口探针 12/20 秒 `uiTickP95Ms=0.06`、`snapshotP95Ms` 221–226 ms（含冷启动首拍）。
- **缺口**：
  1. `SamplingCoordinator.SampleOnceAsync` 仍使用全局 `Task.WhenAll` barrier，最慢源决定整份快照发布；一个同步源阻塞会无限推迟全部数据。
  2. `SamplingOptions.SourceBudgetMs` 默认 2000 ms，大于 1 秒甚至 0.5 秒间隔；同步源无法取消；超时没有源级隔离、旧值年龄和状态。
  3. `SamplingCoordinator.ReadAsync` 当前用 `DedicatedAsync` 为每个源每拍新建临时线程（过渡实现）；高频 0.5 秒下线程创建/销毁较多，阻塞源线程无法安全回收，缺少常驻源 worker 与单飞控制。
  4. 所有源共享快照拍时间戳；速率计算使用协调器两次 `SampleOnceAsync` 之间 `deltaSeconds`，与各源实际读取时刻可能相差数百毫秒至数秒；源级旧值没有独立年龄。
  5. `NetworkProbe.Enumerate` 每拍执行 `GetIfTable2`、`GetAdaptersAddresses` 与驱动注册表查询，适配器拓扑/地址/驱动元数据未做 TTL 缓存；磁盘拓扑已有 5 s 刷新、GPU 适配器只枚举一次，可统一分级。
  6. UI 仅有全局 `数据过期`；无法显示某个源较旧而其他源仍新鲜，迟到源完成也不会在下一拍前立即反映。

### 10.3 统一架构

#### 10.3.1 固定节拍调度器

- 独立调度线程按单调时钟维护 `nextDeadline = T0 + k × interval`；间隔 0.5/1/2/5 秒。Windows 高精度可等待计时器或等价 `TimeProvider` 截止等待，禁止忙等自旋。
- 每拍只向各源 worker 发触发信号与拍序号，不执行源采样、不做阻塞等待、不做重计算。
- 下一拍在绝对截止时刻触发；若调度线程本身误拍，跳过错过拍次并重新对齐当前时钟，不补拍、不连续追帧、不排队；记录 `DroppedTickCount` 与 `TickSlipMs`。
- 源预算：`sourceBudget = min(interval × 40%, 300 ms)`；发布截止：`publishCutoff = min(interval × 50%, 400 ms)`。1 秒间隔为 300 ms/400 ms；0.5 秒间隔为 200 ms/250 ms。到 `publishCutoff` 必须发布一次，把尚未返回的源标记为旧值或不可用。

#### 10.3.2 源级常驻 worker 与单飞邮箱

- 每个动态源一个常驻专用线程（进程快照、GPU、磁盘、网络、Work Unit、电池），不使用线程池与每拍临时线程；静态/事件源走独立 TTL 或事件路径。
- 每个源最多一个采样在途；新触发只置 `PendingTrigger` 位并与旧触发合并。结果写入源级最新提交槽（单槽覆盖，不排队）；越慢越不堆样本。
- 源 worker 持有本源的上一拍计数与上一拍实际采样时间，速率计算在源内完成；源阻塞只阻塞自己，调度器与其他源不受影响。
- 源线程不写日志文件、不做历史落库、不直接操作 UI；所有发布由发布器在协调器完成。

#### 10.3.3 源分级与刷新策略

| 源层级 | 示例 | 节拍 | 策略与预算 |
|---|---|---|---|
| 核心每拍源 | Nt 进程快照（含进程 CPU、内存、磁盘计数）、系统 CPU、系统内存 | 每拍 | 预算内完成；正常 P99 目标 < 50 ms；单源故障不阻塞发布 |
| 动态每拍源 | GPU、设备磁盘、适配器网络、Work Unit、电池 | 每拍（Work Unit 可降级为 1–2 秒） | 源预算内未完成用上次真实值并标旧；下一拍继续尝试 |
| 事件驱动源 | ETW 网络、ETW 进程生命周期 | 事件触发，不占每拍预算 | 事件到达即更新源槽；无事件按既有规则显示真实 0 或 N/A |
| 低频/静态源 | 硬件概览、SMBIOS、磁盘/网卡拓扑、驱动版本/日期、CPU 拓扑、地址/DNS | TTL 5–30 秒或显式刷新 | 永不进入每拍关键路径；适配器变化/设备热插拔可触发提前刷新；硬件仍为懒加载缓存 |

- **网络热路径**：每拍只读 `GetIfTable2` 计数器；`GetAdaptersAddresses`、驱动注册表、WLAN PHY/SSID 查询、接口过滤与排序走拓扑缓存（默认 TTL 5–10 秒），接口上下线事件可提前失效缓存。
- **GPU/磁盘**：适配器枚举只做一次；PDH 会话与 D3DKMT 句柄常驻；磁盘/卷/设备元数据沿用 5 秒拓扑刷新，健康/SMART/温度等慢查询保持独立低频路径。
- **硬件**：保持后台懒加载与缓存，不因用户打开性能页阻塞首屏或采样。

#### 10.3.4 源级样本契约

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

- 真值时间取源读取时刻（单调时钟），墙上时间只做显示；速率类指标在源内用 `本次读取时间 − 上次成功读取时间` 计算，不采用调度拍间隔。基准样本失效（超时、失败、恢复）时重置该源前值，首个有效超出样本保持 N/A，不沿用坏基线。
- 新鲜阈值：`age > max(2 × 该源间隔, 2.5 s)` 标 `Stale`；超过源最大可接受年龄显示 `—` 或保持旧值并明确标注年龄。超时/无权限/失败不得写 0。
- 快照聚合读取各源最新提交槽；同一快照中不同源可保留各自时间戳与状态，禁止用快照拍时间伪装旧值的新鲜度。聚合只累加有效且未过期成员；过期成员不按 0 处理，沿用 N/A 排序规则。

#### 10.3.5 无 barrier 发布与 UI 消费

- 发布器从各源最新提交槽构建不可变快照写入 `SnapshotStore`（现有只保留最新一份的语义）；发布器不等待全部源。
- 每拍在 `publishCutoff` 发布；若慢源在本拍发布后完成，可触发合并的迟到发布，50 ms 窗口内只允许一次，避免多源同时返回引起 UI 连续重建；下一拍前也能看到最新结果。
- UI 只消费最新快照，渲染慢于采样时直接跳至最新，不积压旧帧；曲线按源时间戳落点，错拍/缺测留空，不插值。
- 正常运行时间/相对时间在绘制时由单调时间/快照时间戳外推（`LiveClock` 已有）；UI 只读快照，不执行任何源采样、PDH、SQLite 或注册表查询。
- CLI `performance`/MCP 等对外输出保持现有 schema 字段兼容；内部快照携带源级时间戳/状态，必要的新鲜度信息通过诊断/UI 暴露，不破坏既有 JSON 字段。

### 10.4 极端状态行为

| 场景 | 必须满足的行为 |
|---|---|
| CPU 100% | 调度器与源 worker 为常驻专用线程，优先于共享线程池排队；采样线程优先级按源分级（核心源 Normal，必要时短时提升），错拍跳过不补；每拍仍按截止时刻发布已有结果，慢源标旧；UI 线程不被采样等待阻塞 |
| 磁盘 IO 100% | 每拍热路径不读磁盘/不枚举文件系统；拓扑、硬件、注册表、驱动元数据走 TTL；PDH/SQLite/磁盘异常调用由各自 worker 隔离，其他源与核心快照继续 |
| 单个内核/驱动调用挂起 | 源 worker 被隔离；发布器按 `publishCutoff` 继续发布并标该源旧值，超过最大年龄标不可用；不创建新 worker 堆积、不无限重试；调用返回后下一拍自动恢复 |
| 0.5 秒最短间隔 | 每拍动态源预算 200 ms、发布截止 250 ms；静态/拓扑/硬件源不进入每拍预算；正常 P99 必须低于预算，否则按源级降频/标旧策略处理 |
| 暂停/后台/最小化 | 现有 1 秒前台/5 秒后台/暂停语义保持；前台恢复立即对齐下一截止，不补发暂停期间拍次 |
| 采集自身开销 | 无每拍新线程创建、无每拍新对象爆炸、无无界队列；所有提交槽固定单槽；线程数固定为 1 调度 + 1 发布 + 动态源 worker 数以内 |

### 10.5 观测与验收门禁

- 每个源新增本地诊断计数：`SourceDurationMs` 的 P50/P95/P99、`SourceStartLagMs`（拍点到实际开始）、`FreshAgeMs`、`TickSlipMs`、`DroppedTicks`、`CoalescedTriggers`、`StaleSourceCount`、`WorkerRestarts`。仅写入本地探针/日志，零遥测。
- 验收条件：
  1. 正常 1 秒间隔：所有动态源 P99 < 300 ms，拍开始偏差 P95 < 50 ms，丢拍 0；0.5 秒间隔：每拍动态源 P99 < 200 ms。
  2. 故障注入（阻塞 5 秒、永不返回、抛异常）：其他源与核心快照仍按拍发布，问题源显示旧/不可用，UI tick 不退化，无 0 伪造。
  3. CPU 100% 与磁盘高负载（受控压力脚本）下：核心源持续新鲜，辅助源状态与年龄可观察；恢复正常后 1–2 拍内回到 Fresh；无队列堆积与内存增长。
  4. 逐项数据与 `Get-Counter`/任务管理器/现有规格容差一致；既有性能门禁（冷/热启动、切页、1000 行滚动、排序、UI tick、空闲 CPU、工作集 80 MB）不回退。
  5. 架构测试持续禁止 `Task.Run`；源 worker/调度器使用固定专用线程或异步等待，不引入共享线程池排队。

### 10.6 分阶段落地与回滚

| 阶段 | 内容 | 依赖 | 回滚/验收 |
|---|---|---|---|
| S1（低风险，先做） | 源级耗时/延迟/年龄诊断；网络拓扑缓存与 TTL；预算按间隔缩放；增加故障注入测试夹具 | 无 | 独立提交；性能与现有测试不回退；预算变化可配置关闭 |
| S2（核心） | 常驻源 worker、单飞邮箱、无全局 barrier 发布器；移除每拍 `DedicatedAsync` 临时线程；`Task.Run` 清理后的异步边界继续由架构测试守卫 | S1 | 保留现有快照输出字段与首拍 N/A 语义；分源灰度/特性开关可回退旧串行路径（仅作为回滚，不长期保留双实现） |
| S3（真实性契约） | 源级时间戳/状态、源内速率前值、迟到合并发布、UI 旧值/年龄提示与曲线缺口 | S2 | CLI schema 兼容测试；过期不伪造 0；旧版快照消费接口保持编译兼容 |
| S4（极端验证与门禁） | 0.5 秒、CPU 100%、磁盘高负载、阻塞源测试；探针门禁与性能验收；更新指标规格/ADR-0052/验证记录 | S1–S3 | 全部验收通过后收口；未通过项按源回退策略并记录 |

- **不采用**：在 UI 线程同步执行源调用、每拍为每个源新建线程池任务、用 `Task.Run` 重新包装同步调用、用无界队列缓冲旧采样、用插值掩盖漏测、用 0 表示超时/无权限。
- **待验证/风险**：常驻线程数量与栈虚拟内存对工作集影响需在 80 MB 门禁下实测；worker 优先级提升对 100% CPU 前台竞争的副作用需测量；无限阻塞的 worker 只能隔离不能强杀，需定义最大年龄与恢复后重新建基线；0.5 秒间隔与 80 MB 空闲工作集、UI tick 4 ms 门禁需同机基线验证；Win10 19045 与 Win11 23H2+ 均需复验。
