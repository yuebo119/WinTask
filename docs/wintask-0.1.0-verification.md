# WinTask 0.1.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-21 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；AwAUI 0.3.0-preview.1（ADR-0005）；TUnit 1.95.9（ADR-0006）；非管理员标准权限会话 |
| 结论 | **0.1.0 核心功能已在单 exe 内实现并完成本地自动化验证**：Domain/Engine/Storage/Windows 适配器/UI/Desktop 全链路可构建、格式通过、78 项测试全绿、NativeAOT 单文件 16.7 MiB 可启动窗口；仍存在工作集、跳转滚动、真实 GPU/VM/签名/交互式 UAC 等发布前验证缺口（见第 4 节）。 |

---

## 1. 已实现范围（对应任务清单）

| 任务组 | 实现内容 | 主要文件 |
|---|---|---|
| 0.1-003 领域模型 | `ProcessKey`/`MetricValue`/`MetricStatus`/`MetricSource`/`SystemMetrics`/`HardwareOverview`/`AppSettings`/`ProcessCommand`/`CommandPolicyDecision`/`ProcessProtectionPolicy`；`SnapshotPool` + `SnapshotLease` 引用计数租约 | `src/WinTask.Domain/*` |
| 0.1-004/005 NT 快照与采样 | `NtQuerySystemInformation(SystemProcessInformation)` 单次快照；系统 CPU 每核/总、频率、内存、提交/缓存/池；`SamplingCoordinator` 1 s/5 s 节拍、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、并行可选源、失败保留旧快照并重建基线 | `Windows/NativeProcessSnapshotSource.cs`、`Engine/SamplingCoordinator.cs` |
| 0.1-006/015 租约与口径 | 池化快照/租约所有权、租约计数可观测；CPU 标准口径、旧 TM `CPU Utility` 近似、电源 5 档估算、热图档位、陈旧判定、`MetricFormatter`（N/A=`—`，容量 1024 进制、网络 1000 进制） | `Domain/Metrics.cs`、`Domain/Formatting.cs`、`Engine/ProcessMetricsTracker.cs` |
| 0.1-007/009/010 性能与硬件 | DXGI 枚举 + PDH GPU Engine/Process Memory/Adapter Memory（英文计数器、PDH 失败诚实降级）；NPU 能力探测；磁盘性能（PDH PhysicalDisk + 卷/设备 IOCTL）；网络适配器（`GetIfTable2`+`GetAdaptersAddresses`+驱动注册表）；硬件概览（CPUID 25 指令集、SMBIOS 0/1/2/4/16/17、DXGI/驱动、NVMe Health Log、电池 IOCTL、系统/UEFI/SecureBoot 能力探测）；`HardwareService` 缓存/后台采集 | `Windows/*Probe.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/HardwareInfoSource.cs`、`Engine/HardwareService.cs` |
| 0.1-008 ETW 网络 | NT Kernel Logger 网络事件消费者（管理员）；标准权限返回结构化 `AccessDenied`，UI 显示 `—` 与源健康提示；不伪造 0；未在管理员会话实测 | `Windows/EtwNetworkSource.cs` |
| 0.1-011/012 进程页 | 自研 `ProcessTable`（`ItemsRepeater` 固定行高虚拟化，1000 行仅实例化 28–33 行）、应用/树/列表三视图、默认 8 列、列头系统汇总、4 档热图+电源 5 档徽章、稳定排序且 N/A 最后、搜索（名称/状态/PID/路径/命令行/分组）、冻结顺序字段由 `ProcessViewLogic` 提供、UIA/aria 属性、行 `⋯` 与右键菜单；列宽拖动/双击复位/键盘 `←/→/Shift/Home`、列显隐、左右移动、恢复默认列；紧凑 28/舒适 32 行高；详情 Sheet 448 px 非模态（资源/60 s CPU 迷你图/身份/元数据懒加载/详细操作） | `UI/ProcessTable.cs`、`UI/ProcessPage.cs`、`UI/AppModel.cs` |
| 0.1-013/014/016 动作与权限 | 结束/树/重启资源管理器/优先级/效率模式/暂停恢复/切到窗口/打开位置/运行新任务/复制；`ProcessKey` 创建时间核验与 PPL 检测；共享策略（保护名单/确认矩阵/Realtime 确认/冻结拒绝/无窗口与缺路径禁用原因）；UAC Helper `--elevated-helper`：命名管道显式 SDDL ACL + `PIPE_REJECT_REMOTE_CLIENTS`、对端 PID/映像路径/SID/会话/完整性/签名校验、一次性 nonce、白名单命令、64 KiB 帧上限、10 s 超时、破坏性命令确认 nonce、二次保护校验、单命令执行后退出 | `Engine/CommandPolicy.cs`、`Engine/CommandDispatcher.cs`、`Windows/WindowsProcessActionService.cs`、`Windows/Elevation.cs` |
| 0.1-017 IFEO 替换 | 默认关闭；`--launcher --task-manager` 高优先级 + 自检失败回退原生 `taskmgr.exe`；仅受保护目录+有效签名+非安全模式+无第三方冲突时写入 `Debugger`，备份原值，一键恢复，不删除 `taskmgr.exe` | `Windows/TaskManagerReplacement.cs`、`Desktop/SubModes.cs` |
| 0.1-018/019 壳层与设置 | 自绘标题栏（品牌/版本/命令入口/主题/设置/应用菜单/窗口按钮/拖动/双击最大化）、六页签+占位页、状态栏（实时/最后更新/权限/源健康/页统计或操作）；托盘/全局热键 `Ctrl+Alt+Esc`/登录启动（HKCU Run）/关闭到托盘；`settings.json` 源生成 JSON、原子写（临时文件+替换）、1 MB 上限、schema 迁移、损坏隔离回退、7 分类设置与即时生效 | `UI/ShellPage.cs`、`UI/Overlays.cs`、`Desktop/Program.cs`、`Storage/SettingsStore.cs` |
| 0.1-020/023/024/026 等 | 脱敏滚动日志（10 MB×3、路径/URL 查询/凭据/密钥开关脱敏）、本地计量器与脱敏诊断复制；`Ctrl+K` 命令面板（页面/操作/设置/资源/进程，↑↓/Enter/Esc）；应用菜单/经典菜单栏（可开关）；进程/分组/列头/图表右键矩阵；W-Pulse exe 图标/窗口/托盘 PNG/关于页品牌块 | `Storage/RollingLog.cs`、`Engine/PerformanceMeters.cs`、`UI/Overlays.cs`、`Desktop/Program.cs` |
| 0.1-021/025 门禁与响应式 | 容器查询 XL/L/M/S 与紧凑高度重排；`@media prefers-reduced-motion`；高对比/深色回退 token；960×600 最小窗口；列宽 CSS 变量驱动不重建行 | `UI/ShellStyles.cs`、`UI/ProcessTable.cs` |
| 0.1-027 更新验签 | 清单 ECDSA P-256/SHA-256 DER 签名、HTTPS 限制、SHA-256 包哈希、Authenticode 校验、降级拒绝、密钥轮换/吊销、便携 exe `.old` 备份/回滚；未配置生产 URL/公钥时不发起任何网络请求 | `Windows/UpdateVerifier.cs` |

架构调整：端口契约与原始样本 DTO 从 `WinTask.Engine` 迁入 `WinTask.Domain`，使 `WinTask.Windows` 与 `WinTask.Storage` 仅依赖 Domain + BCL（不引用 Engine），仍满足分层方向；`WinTask.Windows`/`WinTask.Desktop` 目标框架设为 `net11.0-windows`。

---

## 2. 自动化验证结果

| 项目 | 结果 |
|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **78/78 通过**（Domain 15、Engine/Storage 39、UI Headless 9、Windows 实机集成 15）；0 失败、0 跳过 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true` | 成功；`WinTask.exe` **17,486,336 字节（16.7 MiB）**，0 警告/0 错误 |
| AOT 启动冒烟（`WinTask.exe --software`，5 s） | 运行中，`MainWindowTitle=WinTask`，`Responding=True`；`WorkingSet=120.2 MB`（另一次 6 s 观测 121.6 MB / Private 89.4 MB） |
| `WinTask.AotSmoke` | 通过：`realized=28, rows=1000, shadcn=registered` |
| Windows 实机集成（非管理员） | NT 快照自进程/PID 0/CPU/内存字段；元数据路径/用户 SID/签名；子进程结束/优先级/暂停恢复与身份不匹配拒绝；受保护进程拒绝；硬件概览（CPU/内存/磁盘/系统 Build≥19045）；磁盘/网络/GPU 源诚实返回；电池无伪造 0；CPUID/SMBIOS 解析；UAC 协议白名单/nonce/多余字段拒绝/64 KiB 限制；IFEO 策略；更新签名/降级/哈希/Authenticode/回滚；ETW 无权限降级；单实例跨线程互斥 |

### 2.1 性能基线（1000 行合成进程，Headless 软件管线，32 逻辑处理器）

命令：`dotnet run --project tests/WinTask.Performance -c Release --no-restore -- --rows 1000 --iterations 30 --out artifacts/perf/wintask-0.1.0.json`

| 指标 | 结果 | 门禁 | 判定 |
|---|---|---|---|
| 排序（`FilterAndSort`，含过滤/稳定索引） | 平均 0.60 ms；P95 **1.01 ms**；最大 5.18 ms | ≤100 ms | 通过 |
| 首次挂载 + 稳定帧 | 333.8 ms | 非冷启动指标 | 参考 |
| 平滑滚动帧时间（每帧 96 px，30 帧） | P95 **13.02 ms**；最大 20.62 ms | P95 ≤16.7 ms | Headless 通过；真实窗口待测 |
| 跳转滚动帧时间（每次跳约 1/30 高度） | P95 **65.39 ms**；最大 69.41 ms | P95 ≤16.7 ms | **未达标（缺口）** |
| 实例化行数 | 初始 28；滚动最大 33 | 20–30 + overscan | 通过（略超 overscan 目标） |
| 总滚动高度 | 32,000 px | 32 px × 1000 | 通过 |

> 说明：Headless 使用 `TestTextEngine` + 软件布局/绘制管线，验证组件树、虚拟化、样式与布局；不等同真实 D3D11/窗口帧率。优化记录：移除单元格 tooltip 属性与每行 `aria-selected` 默认属性后，平滑滚动 P95 由 21.6 ms 降至 13.0 ms。跳转滚动每次重排约 28–33 行、每行含热图/徽章/语义单元格，软件管线成本偏高；需在真实渲染路径复测并针对大跳转做行复用/布局缓存优化。

---

## 3. 原型/规格追溯要点

- 壳层：默认隐藏经典菜单栏，标题栏整合品牌/版本/`Ctrl+K`/主题/设置/`⋯`/自绘窗口按钮；保留经典菜单栏开关（`文件/选项/查看/帮助`）。
- 进程页：默认「应用」视图、默认 8 列（名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况）、列头汇总、热图与 5 档电源估算、行悬停 `⋯`、右键矩阵、双击/Enter/按钮打开 448 px 非模态详情 Sheet、选中操作条替换工具条。
- 性能页：左侧资源列表（CPU/内存/每磁盘/每适配器/每 GPU/电池/NPU 条件）+ 概览/详情二级视图；60 秒图表 + 统计卡；详情含 CPU 信息/指令集/C-State、SMBIOS 插槽、磁盘健康/SMART（十进制/十六进制/刷新）、适配器信息、GPU 引擎表、电池详情；图表右键复制/资源监视器/0.2.0 规划项置灰；硬件详情 Sheet。
- 设置：外观/启动与后台/组件/刷新/权限/语言/关于 7 分类；外观含主题/行密度/强调色/状态栏/经典菜单栏/减少动效/高对比；权限页含 UAC Helper 说明与 IFEO 状态/启用/恢复；组件页含托盘/阈值/0.2.0 监控预览禁用项。
- 不伪造数据：网络（ETW 无权限）、GPU 温度/频率、NPU、SMART/电池缺失、C-State 等均显示 `—` 或 `不可用` 与原因。

---

## 4. 未验证项与发布前缺口

| 类别 | 缺口 | 说明 |
|---|---|---|
| 性能门禁 G-01 | 空闲工作集 120.2 MB（门禁 ≤80 MB、目标 60 MB）；跳转滚动 P95 65.4 ms；冷启动 ≤400 ms、UI tick ≤4 ms 尚未用 ETW 窗口探针实测 | 需真实 D3D11/窗口探针（PT-Win10/PT-Win11）、按需优化渲染与启动路径、GC/池化与行复用 |
| 真实窗口/渲染 | 仅完成 `--software` 启动冒烟；GPU 渲染路径、RDP/软件回退、多显示器、200% DPI、紧凑高度实机 | 需 VM/真机矩阵（Win10 LTSC、Win11 24H2/25H2 + 最新正式版） |
| 输入/无障碍 | 中文 IME（微软拼音/搜狗/微信）、Narrator/NVDA、UIA 自动化、高对比实机、英文 UI 文案 | 需要交互式会话与手测/自动化；当前 UI 文案为中文 |
| 权限/安全 | UAC Helper 端到端（UAC 弹窗、管道连接、调用者校验、超时终止）；IFEO 签名安装、安全模式、第三方 Debugger 冲突、AV 拦截；托盘/热键/登录启动交互验证；ETW 管理员路径 | 需管理员交互会话/已签名发布构建；单元测试覆盖协议/策略/校验分支 |
| 发布交付 | EV Authenticode 证书、NSIS/WiX 安装器、SBOM、许可清单、发布说明、校验和、干净 VM 安装/卸载 | 外部证书/工具链未就绪；已产出 NativeAOT 单文件便携产物 |
| 稳定性 | 72 h soak、句柄/内存增长、历史长写（0.3.0） | 发布前必跑 |
| 更新通道 | 生产 manifest URL 与 ECDSA 公钥未配置，UI 检查更新返回“未配置更新通道与公钥” | 发布前配置公钥并注入；验签/哈希/回滚/降级逻辑已用测试密钥验证 |
| 原型 v6 断言差异 | 正式实现未做树视图父子真实进程树可视化拖拽/列换位拖拽（列换位右键/菜单已实现，拖拽属 0.2.0）；性能页逻辑处理器/NUMA 图形为 0.2.0 置灰项；`≤860 px` 底部抽屉/横向资源条为原型降级（正式最小窗口 960×600，仅保留容器查询降级） | 属版本边界或后续任务，验收以任务清单版本归属为准 |
| UI 细节缺口 | 名称列粘性冻结为性能权衡暂时移除（保留表格内部横向滚动与列宽管理）；托盘悬停卡片未实现（仅托盘图标/悬停文字/菜单/单击双击）；英文 UI 文案、桌面/任务栏监控（0.2.0+ 规划预览）未实现；列头拖拽换位列 0.2.0；高对比样式为 token 回退级 | 0.2.0 与发布前回归清单处理 |

---

## 5. 下一步

1. 在物理基准机与 VM 矩阵上运行窗口探针/冷启动/工作集/UI tick/GPU 路径与 IME/UIA/Narrator/DPI 回归，收敛 G-01/G-03/G-06。
2. 针对工作集与跳转滚动做专项优化（减少软件管线重排、行模板缓存/复用、启动路径裁剪、GC 配置），并记录基线 JSON。
3. 发布前完成 EV 签名、NSIS 安装器/卸载恢复、SBOM/许可清单与更新公钥/URL 配置；在交互式管理员会话验证 UAC Helper/IFEO/托盘/热键全链路。
4. 0.2.0 起按任务清单叠加服务/启动/连接/文件占用/完整列管理/Sheet 与侧栏拖拽/窗口操作；0.3.0 叠加 SQLite 历史、Why Slow、WCT、CLI/JSON 与 `.wtrace`。
