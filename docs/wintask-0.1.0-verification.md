# WinTask 0.1.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-21 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；150% DPI；AwAUI **0.3.3**（ADR-0012；经 0.3.1 过渡，0.3.3 NuGet 完整发布后用 `--no-cache` 还原）；TUnit 1.95.9（ADR-0006）；非管理员标准权限会话 |
| 结论 | **0.1.0 核心功能与架构专项已实现并完成本地自动化验证，但未达到发布条件**：列式 SoA 快照 + 自绘 `ProcessTable`（ADR-0010）、伪网络适配器/软件 GPU 过滤与性能页统计栏拖拽、渲染/内存基线优化（ADR-0011）、AwAUI **0.3.3** 升级（ADR-0012）与低分配采样/空闲内存收缩（ADR-0013）已完成；Release 构建、格式检查、**100/100 测试**、NativeAOT 单文件 **17,799,168 字节（16.97 MiB）**、AotSmoke、23 张黄金截图 `--check` 与 `--check-english` 均通过；1000 行远距跳转 P95 **11.43–12.52 ms**（≤16.7 ms 通过）、UI tick P95 **2.92–3.95 ms**（≤4 ms 通过）、热启动窗口就绪 P95 **102.61–107.50 ms**（平均 83.25–85.10 ms，≤150 ms 通过）；空闲工作集为 **93.7–99.5 MB**（`--software` `StartupProbe` 多轮 5 次；稳定轮次 96.3–99.5 MB；活动窗口轮询 94.2–96.8 MB，12 s 探针 99.5 MB；默认 D3D11 117.6–125.4 MB），**仍高于 G-01 ≤80 MB 门禁**（本机第三方输入法注入约 30 MB + AwAUI 基线；干净基准机/VM 复测仍是必要证据），真正冷启动 ≤400 ms 及外部 VM/设备/签名/NSIS/soak 验证仍待资源。按用户 2026-12-21 决定（ADR-0008 方案 A），**达标前 0.1.0 不发布**，未弱化任何门禁。 |

---

## 1. 已实现范围（对应任务清单）

| 任务组 | 实现内容 | 主要文件 |
|---|---|---|
| 0.1-003 领域模型 | `ProcessKey`/`MetricValue`/`MetricStatus`/`MetricSource`/`SystemMetrics`/`HardwareOverview`/`AppSettings`/`ProcessCommand`/`CommandPolicyDecision`/`ProcessProtectionPolicy`；`SnapshotPool` + `SnapshotLease` 引用计数租约 | `src/WinTask.Domain/*` |
| 0.1-004/005 NT 快照与采样 | `NtQuerySystemInformation(SystemProcessInformation)` 单次快照；系统 CPU 每核/总、NUMA 节点利用率、频率、内存、提交/缓存/池；`GetPerformanceInfo` 每 5 秒缓存（`GlobalMemoryStatusEx` 每拍实时）；`SamplingCoordinator` 1 s/5 s 节拍（按窗口激活/最小化/托盘隐藏切换前台/后台）、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、并行可选源、失败保留旧快照并重建基线；快照池容量 4；低分配采样（ADR-0013）：精确数组两遍构建、持久化进程/CPU/频率缓冲、PID 名称缓存、可见窗口 PID 集合复用、GPU/磁盘 PDH 无分配解析与拓扑缓存、分域分配计量器 | `Windows/NativeProcessSnapshotSource.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/PdhUtil.cs`、`Engine/SamplingCoordinator.cs`、`Engine/PerformanceMeters.cs`、`Desktop/Program.cs` |
| 0.1-006/015 租约、列式 SoA 与口径 | **列式 SoA**：`ProcessColumns` 按字段分数组存储、`ProcessSnapshot` 持有列缓冲 + `Count`、`ProcessRowView` readonly struct 轻量视图、`ProcessRowCollection` 只读列集合；`ProcessMetricsTracker.BuildColumns` 直写列缓冲，`BuildRows` 仅作测试/合成兼容；`ProcessViewLogic`/`SelectionLogic`/`Protection`/`CommandPolicy` 列式路径 + 命令/详情/菜单边界单行物化 `ProcessRow`；UI `SnapshotView.Rows` 使用双缓冲 `ProcessColumns`（刷新零 `ProcessRow[]` 分配）；CPU 标准口径、旧 TM `CPU Utility` 近似、电源 5 档估算、热图档位、陈旧判定、`MetricFormatter`（N/A=`—`，容量 1024 进制、网络 1000 进制） | `Domain/ProcessColumns.cs`、`Domain/Snapshot.cs`、`Engine/ProcessMetricsTracker.cs`、`Engine/ProcessViewLogic.cs`、`UI/AppModel.cs` |
| 0.1-007/009/010 性能与硬件 | DXGI 枚举 + PDH GPU Engine/Process Memory/Adapter Memory（英文计数器、PDH 失败诚实降级；**无分配 UTF-16 span 实例名解析 + 原生复用 scratch 缓冲**，单次调用分配约 5–8 KB）；NPU 能力探测；磁盘性能（PDH PhysicalDisk + 卷/设备 IOCTL，**拓扑缓存 5 秒 + 可复用 PDH 缓冲**）；网络适配器（`GetIfTable2`+`GetAdaptersAddresses`+驱动注册表），过滤 WAN Miniport 等伪适配器（硬件接口/媒体连接/可用地址规则，保留可用虚拟适配器并标注“虚拟”）；GPU 过滤 `Microsoft Basic Render Driver` 等软件适配器（有硬件 GPU 时隐藏）；硬件概览（CPUID 25 指令集、SMBIOS 0/1/2/4/16/17、DXGI/驱动、NVMe Health Log、电池 IOCTL、系统/UEFI/SecureBoot 能力探测）；`HardwareService` 缓存/后台按需采集（不随启动预热） | `Windows/*Probe.cs`、`Windows/NetworkProbe.cs`、`Windows/DxgiAdapters.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/HardwareInfoSource.cs`、`Engine/HardwareService.cs` |
| 0.1-000 基线（AwAUI 0.3.3） | `AwAUI` 家族 `0.3.0 → 0.3.1 → 0.3.3`（ADR-0012）：0.3.1 只读文本选区/高亮、Popup 锚点修复、Win32 标题栏拖拽物理屏幕坐标修复（自绘标题栏调用 `HostWindow.BeginDragMove()` 直接受益）；0.3.2 无反射 DI/组件观察者/服务提供者优化（本仓库保留显式组合根，不采用 `@inject`/`[Inject]`）；0.3.3 Android FrameClock 修复与 `UIRoot` 跨线程 dispatch 加固；NuGet HTTP 缓存旧索引导致初次 0.3.3 还原 `NU1102`，用 `dotnet restore --force-evaluate --no-cache` 成功还原并更新 6 个锁文件 | `Directory.Packages.props`、`packages.lock.json`、`Desktop/Program.cs` |
| 0.1-008 ETW 网络 | NT Kernel Logger 网络事件消费者（管理员）；标准权限返回结构化 `AccessDenied`，UI 显示 `—` 与源健康提示；不伪造 0；未在管理员会话实测 | `Windows/EtwNetworkSource.cs` |
| 0.1-011/012 进程页 | **自绘 `ProcessTable`**（ADR-0010）：DOM 表头（列标题/系统汇总/排序箭头/列宽拖动/键盘/右键菜单/`columnheader` 语义）+ 原生滚动容器（`ScrollController` + 透明占位块）+ 视口 `DrawingSurface` 绘制可见行 + 64 槽语义镜像（`part=item`、`aria-posinset/setsize/selected`、完整 `aria-label`）；滚动/悬停只 `InvalidatePaint` 不重建元素树；`ProcessTablePainter` 绘制冻结名称列、行背景/悬停/选中/分组、语义热图胶囊、状态点/徽章、5 档电源条、真实应用图标与彩色首字母字形回退，256 项文本布局 FIFO 缓存（ADR-0013）；应用/树/列表三视图、默认 8 列（`CPU Utility` 可选列默认隐藏）、稳定排序 N/A 最后、搜索、悬停/菜单冻结可见行序、UIA/aria、行 `⋯` 与右键菜单；列宽拖动/双击复位/键盘 `←/→/Shift/Home`、列显隐/移动/恢复默认列；紧凑 28/舒适 32 行高；详情 Sheet 448 px 非模态（应用图标头部/操作条/资源卡/60 s CPU 面积图/身份与详细信息卡）；黄金截图 23 张 | `UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`、`UI/ProcessPage.cs`、`UI/AppModel.cs`、`UI/ProcessIconCache.cs`、`tests/WinTask.GoldenShots` |
| 0.1-013/014/016 动作与权限 | 结束/树/重启资源管理器/优先级/效率模式/暂停恢复/切到窗口/打开位置/运行新任务/复制；`ProcessKey` 创建时间核验与 PPL 检测；共享策略（保护名单/确认矩阵/Realtime 与批量优先级确认/批量效率模式确认/冻结拒绝/无窗口与缺路径禁用原因）；标准权限操作返回 `NeedsElevation` 时对白名单命令自动经一次性 UAC Helper 提权重试；UAC Helper `--elevated-helper`：命名管道显式 SDDL ACL + `PIPE_REJECT_REMOTE_CLIENTS`、对端 PID/映像路径/SID/会话/完整性/签名校验、一次性 nonce、白名单命令、64 KiB 帧上限、10 s 超时、破坏性命令确认 nonce、二次保护校验、单命令执行后退出；批量/树命令列式读取并在命令边界物化目标 | `Engine/CommandPolicy.cs`、`Engine/CommandDispatcher.cs`、`Windows/WindowsProcessActionService.cs`、`Windows/Elevation.cs`、`UI/AppModel.cs` |
| 0.1-017 IFEO 替换 | 默认关闭；`--launcher --task-manager` 高优先级 + 自检失败回退原生 `taskmgr.exe`；仅受保护目录+有效签名+非安全模式+无第三方冲突时写入 `Debugger`，备份原值，一键恢复，不删除 `taskmgr.exe` | `Windows/TaskManagerReplacement.cs`、`Desktop/SubModes.cs` |
| 0.1-018/019 壳层与设置 | 自绘标题栏（品牌/版本/命令入口/主题/设置/应用菜单/自绘窗口按钮/拖动/双击最大化）、六页签+占位页、状态栏（实时/最后更新/权限徽标/源健康点/页统计或操作）；托盘图标（浅/深主题图标、右键菜单开关、从托盘打开切进程页、关闭到托盘/启动行为同步、悬停提示实时 CPU/内存/进程摘要、`TrayShowCpu` 时 `TrayIconRenderer` 每秒重绘 CPU 环形仪表；AwAUI `TrayIcon` 无悬停事件/自定义弹窗接口，自定义悬停卡片未实现）、全局热键 `Ctrl+Alt+Esc`、登录启动（HKCU Run）；`settings.json` 源生成 JSON、原子写、1 MB 上限、schema 迁移、损坏隔离回退、7 分类设置；命令面板（搜索/分组/图标/Esc/底部键盘提示）；硬件概览改为进入性能页按需采集 | `UI/ShellPage.cs`、`UI/Overlays.cs`、`UI/UiKit.cs`、`UI/TrayStatusText.cs`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`Storage/SettingsStore.cs` |
| 0.1-009 性能页扩展 | 左侧资源列表（CPU/内存/磁盘/单个以太网/多 GPU/电池/NPU 条件；彩色图标/数值+迷你趋势图/活动色条）+ 标题行概览/详情分段 + 硬件详情按钮；右侧统计信息卡与可拖动分隔条（`PerformanceSettings.StatsWidth`，230–420 px，默认 294，支持鼠标拖动/键盘 `←/→/Shift/Home/Enter`/双击复位与持久化；容器宽度 ≤1079 时单列堆叠并隐藏分隔条）；SVG 折线/面积图（缺失断线）、CPU 总体/逻辑处理器/NUMA 三模式、内存构成条、磁盘吞吐双图、GPU 引擎与显存条、电池图形化电量/剩余时间/健康/循环/放电功率图；图表 60/120/300 秒；右键复制当前值/图表数据（TSV）/打开资源监视器 | `UI/PerformancePage.cs`、`UI/PerformanceHistory.cs`、`UI/Charts.cs`、`Domain/Settings.cs`、`Windows/BatteryProbe.cs` |
| 本轮补强（0.1-002/018/021/022） | 英文 UI：`Loc` 集中翻译表 + `Localization/en.txt` 嵌入资源，节点级翻译文本/aria/title/placeholder；`WinTask.GoldenShots --check-english` 扫描无残留中文；托盘实时 CPU 环形图标（像素单测）；`GoldenShots --check` 逐像素基线比对（0 容差）；`tests/WinTask.StartupProbe` 真实窗口启动/UI tick 探针（扩展输出 GC、后端、层、缓存、UI tick 统计）；`scripts/release.ps1` + `generate-sbom.ps1` + `checksums.ps1` + `packaging/wintask.nsi` 产出便携 ZIP、CycloneDX SBOM、THIRD-PARTY-NOTICES、SHA256SUMS | `UI/Loc.cs`、`UI/Localization/en.txt`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`tests/WinTask.GoldenShots`、`tests/WinTask.StartupProbe`、`scripts/*`、`packaging/wintask.nsi` |
| 0.1-020/023/024/026 等 | 脱敏滚动日志（10 MB×3、路径/URL 查询/凭据/密钥开关脱敏）、本地计量器与脱敏诊断复制；`Ctrl+K` 命令面板（列式进程搜索）；应用菜单/经典菜单栏；进程/分组/列头/图表右键矩阵；W-Pulse exe 图标/窗口/托盘 PNG/关于页品牌块；渲染/内存基线优化（ADR-0011）：生产不加载完整生成版 Shadcn/Tailwind CSS、渲染缓存预算、软件回退单光栅线程、无 Mica 背景、按需硬件与电池快讯路径；空闲内存收缩（ADR-0013）：启动后约 2 s 与失活/最小化后（仅非活动）执行 `Host.TrimMemory(aggressive:true)` + 紧凑激进 GC（约 13.7 ms），`System.GC.ConserveMemory=5`/`RetainVM=false`，`StoragePaths` 优先 `LOCALAPPDATA` 环境变量 | `Storage/RollingLog.cs`、`Storage/StoragePaths.cs`、`Engine/PerformanceMeters.cs`、`UI/Overlays.cs`、`UI/ShellStyles.cs`、`Desktop/Program.cs`、`Desktop/DesktopBootstrap.cs`、`Windows/BatteryProbe.cs` |
| 进程图标（0.1-011/012/026 补强） | 新增 `IProcessIconSource` 端口与 `ProcessIconData`；`WindowsProcessIconSource` 通过 `QueryFullProcessImageNameW` 解析路径、`PrivateExtractIconsW` 直接读取 48 px PE 图标资源（回退 `ExtractIconExW`）、`GetIconInfo`/`GetDIBits` 解码 BGRA→straight RGBA，按路径有界缓存；`ProcessIconCache` 单后台 worker、按 `ProcessKey` 去重/负缓存、按 `ImagePath` 共享位图，队列清空后单次 `IconRevision` 刷新；自绘表仅对可见行请求，分组复用首成员图标；详情 Sheet 34 px 图标，无图标/受保护进程回退字形；移除 `SHGetFileInfoW`/`SHGetImageList`/`ImageList_GetIcon` 与 Shell 扩展栈加载 | `Domain/Ports.cs`、`Engine/AppRuntime.cs`、`Engine/ProcessViewLogic.cs`、`Windows/WindowsProcessIconSource.cs`、`Windows/Interop/*`、`UI/ProcessIconCache.cs`、`UI/ProcessTablePainter.cs`、`UI/ProcessPage.cs` |
| 0.1-021/025 门禁与响应式 | 容器查询 XL/L/M/S 与紧凑高度重排（Headless 断言覆盖 1600/1280/1024/960/860/720 与设置面板不越界）；`@media prefers-reduced-motion`；高对比/深色 token；960×600 最小窗口；自绘表冻结名称列与内部横向滚动；23 张黄金/响应式截图（960×600/1024×768/1280×800/1600×900、200% DPI 2480×1600、浅/深/高对比与中文长文本）；`--check` 23/23 通过；AwAUI 0.3.3 升级（ADR-0012）后全量复验通过 | `UI/ShellStyles.cs`、`UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`、`tests/WinTask.GoldenShots` |
| 0.1-027 更新验签 | 清单 ECDSA P-256/SHA-256 DER 签名、HTTPS 限制、SHA-256 包哈希、Authenticode 校验（`--updater` 应用前再次校验）、降级拒绝、密钥轮换/吊销、便携 exe `.old` 备份/回滚；未配置生产 URL/公钥时不发起任何网络请求 | `Windows/UpdateVerifier.cs`、`Desktop/SubModes.cs` |

架构调整：端口契约与原始样本 DTO 位于 `WinTask.Domain`，`WinTask.Windows`/`WinTask.Storage` 仅依赖 Domain + BCL；快照与视图已切换为列式 SoA（ADR-0010）；`WinTask.UI` 仅依赖 Domain/Engine 视图模型与 AwAUI，自绘表通过 `DrawingSurface` 绘制，无 P/Invoke。

---

## 2. 自动化验证结果

| 项目 | 结果 |
|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **100/100 通过**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 实机集成 23）；0 失败、0 跳过；含列式快照/视图、自绘表语义行重建唯一性、滚动不重建、图标位图缓存/字形回退、统计栏宽度持久化、GPU PDH 实例名无分配解析 4 项单测 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true` | 成功；`WinTask.exe` **17,799,168 字节（16.97 MiB）**，0 警告/0 错误（AwAUI 0.3.3 + 自绘表 + 本地样式 + 直接 PE 图标 + 低分配采样/空闲收缩） |
| `tests/WinTask.StartupProbe`（`--software` AOT，AwAUI 0.3.3 两轮各 5 次，`artifacts/probe-033-final2.json`、`probe-033-final.json`；刷新未暂停） | 最新一轮（`final2`）：热启动窗口就绪 65.41–102.61 ms，平均 **83.25 ms**、P95 **102.61 ms**；首轮 65.41 ms（非真正冷启动）；UI tick P95 **3.02 / 3.08 / 3.23 / 3.28 / 3.42 ms**；工作集 **96.3–99.5 MB**、私有 65.3–68.1 MB。上一轮（`final`）：平均 85.10 ms、P95 107.50 ms；UI tick 2.92–3.95 ms；工作集 93.7–98.6 MB。热启动与 UI tick 均通过门禁；工作集 **未通过 ≤80 MB 门禁**（较 0.3.0 上轮 108.6–111.2 MB 下降约 12 MB） |
| 活动窗口补充测量（AwAUI 0.3.3，刷新未暂停，`artifacts/measure-033-soft.txt`、`033-soft.png`） | 软件路径轮询 2 s 94.2 → 5 s 95.5 → 8 s 96.8 MB；12 s 探针 99.5 MB / 私有 68.5 MB；GC 存活 9.6 MB、提交约 13.8 MB；空闲收缩 1 次（16.3 ms）；UI tick P95 3.23 ms；20 个图标、列表正常刷新；截图已核对 |
| 默认 D3D11 后端活动窗口（`artifacts/measure-033-hw.txt`） | `backend=GPU (Direct3D 11)`；轮询 2 s 117.6 → 5 s 119.3 → 8 s 121.3 MB；12 s 探针 125.4 MB / 私有 119.3 MB；UI tick P95 3.26 ms；线程 44–45；较 0.3.0 上轮 138.1 MB 下降约 13 MB，仍 **未通过 ≤80 MB 门禁** |
| AOT 启动冒烟（`WinTask.exe --software`） | 运行中，`MainWindowTitle=WinTask`，`Responding=True`；真实窗口截图确认应用图标、过滤后的资源列表与统计栏分隔条 |
| `WinTask.AotSmoke` | 通过：自绘表 1000 行虚拟化、滚至末行 `aria-posinset=1000` 可见、无反射主题 token；`realized` 约 24–25 行 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check docs/screenshots` | 23/23 张逐像素一致（0 容差）；篡改基线可检出差异 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check-english` | 通过：进程页三视图、性能各资源/CPU 模式、硬件/详情 Sheet、设置 7 分类、命令面板、快捷键、新任务、经典菜单均无未翻译中文（数据字段按规范保留原文） |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- docs/screenshots` | 约 5 s 产出 23 张确定性 PNG（真实文本引擎 + 软件渲染离屏，合成数据），已人工核对进程/性能/详情/设置/命令面板/响应式/暗色/高对比/200% DPI；合成数据无真实图标源，图标用例由 Headless/集成测试与真实窗口覆盖 |
| 真实窗口补充验证（150% DPI，`--software`） | 进程页：344 个进程、真实应用图标、8 列完整显示、名称冻结与滚动条正常；性能页：7 个资源（CPU/内存/磁盘/单个“以太网”/GPU 0/GPU 1/电池），无 WAN Miniport 伪适配器与 Microsoft Basic Render Driver；真实鼠标拖动分隔条 294 → 354 px，`%LOCALAPPDATA%\WinTask\settings.json` 的 `performance.statsWidth=354` 持久化，UIA 分隔条名称更新为“当前 354 像素” |
| `scripts/release.ps1` | 便携 ZIP、CycloneDX SBOM、THIRD-PARTY-NOTICES、SHA256SUMS 脚本已就绪；本机无 `makensis`，NSIS 安装包未编译（需外部工具链与 EV 证书后重跑） |
| 托盘启用冒烟 | 运行中，`Responding=True`；日志无托盘警告；设置已还原 |
| Windows 实机集成（非管理员） | NT 快照自进程/PID 0/CPU/内存/提交/缓存/池/周期时间/NUMA 字段与延迟；元数据路径/用户 SID/签名；子进程结束/优先级/暂停恢复与身份不匹配拒绝；受保护进程拒绝；硬件概览（CPU/内存/磁盘/系统 Build≥19045）；磁盘/网络/GPU 源诚实返回；网络伪适配器过滤与 GPU 软件适配器过滤断言；电池无伪造 0；CPUID/SMBIOS 解析；UAC 协议白名单/nonce/多余字段拒绝/64 KiB 限制；IFEO 策略；更新签名/降级/哈希/Authenticode/回滚；ETW 无权限降级与事件方向分类；单实例跨线程互斥 |

### 2.1 性能基线（1000 行合成进程，Headless 软件管线，32 逻辑处理器）

命令：`dotnet run --project tests/WinTask.Performance -c Release --no-restore -- --rows 1000 --iterations 20 --out artifacts/perf/final-033.json`（前此 `final-4/3/2/1.json` 见括号）

| 指标 | 结果 | 门禁 | 判定 |
|---|---|---|---|
| 排序（`FilterAndSort`，含过滤/稳定索引） | 平均 0.76 ms；P95 **1.25 ms**；最大 5.12 ms（前几轮 P95 1.08–1.24 ms） | ≤100 ms | 通过 |
| 首次挂载 + 稳定帧 | 383.02 ms（前几轮 349.97–399.27 ms） | 非冷启动指标 | 参考 |
| 平滑滚动帧时间（每帧 96 px，30 帧） | P95 **2.39 ms**；最大 2.98 ms（前几轮 2.26–2.96 ms） | P95 ≤16.7 ms | Headless 通过（真实窗口帧率待基准机） |
| 跳转滚动帧时间（每次跳约 1/30 高度） | P95 **12.15 ms**；最大 12.85 ms（前几轮 11.43–12.52 ms） | P95 ≤16.7 ms | **通过（Headless）** |
| 跳转帧阶段均值 | Style 1.41 ms、Layout 0.45 ms、Paint 2.98 ms；样式元素 41.45、段落 0、绘制命令 41 | 诊断数据 | 参考 |
| 实例化/绘制行数 | 初始 24；最大 25 | 20–30 + overscan | 通过 |
| 总滚动高度 | 32,000 px；末行语义行可见 | 32 px × 1000 | 通过 |

> 说明：Headless 使用 `TestTextEngine` + 软件布局/绘制管线，验证组件树、自绘表、虚拟化、样式与绘制；不等同真实 D3D11 帧率。自绘表把跳转路径从元素树重建（原 layout 24–28 ms + paint 9–10 ms + 协调/样式）改为仅 24–25 行绘制（layout 0.43–0.47 ms、paint 2.78–3.00 ms、样式约 41 元素），跳转 P95 从 55–71 ms 降至约 10.4–12.5 ms；平滑滚动从 11.6–12.9 ms 降至约 2.1–3.0 ms。真实窗口探针（`--software`）UI tick P95 从 11–17 ms 降至 2.90–3.95 ms、热启动平均 73.40–85.10 ms / P95 77.75–107.50 ms；低分配采样与空闲内存收缩（ADR-0013）把软件路径活动工作集从 108.6–111.2 MB 降至约 94–105 MB（`StartupProbe` 93.7–99.5 MB，稳定轮次 96.3–99.5 MB），D3D11 从 138.1 MB 降至约 118–125 MB，但本机仍高于 80 MB 门禁（第三方输入法注入约 30 MB + AwAUI 基线；同机最小 AwAUI 窗口 80.5 MB）。评估与决策见 ADR-0008/0010/0011/0012/0013。

---

## 3. 原型/规格追溯要点

- 壳层：默认隐藏经典菜单栏，标题栏整合品牌/版本/`Ctrl+K`/主题/设置/`⋯`/自绘窗口按钮；页签图标+下划线激活态；状态栏 `panel-2` 背景与实时/权限/源健康点；移除 Mica 与完整生成版 Shadcn CSS 加载（ADR-0011），主题由本地 token 渲染。
- 进程页：默认「应用」视图、默认 8 列（名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况，`CPU Utility` 可选列默认隐藏）、列头汇总、语义热图、状态点/徽章、5 档电源条、行悬停 `⋯`、右键矩阵、双击/Enter/按钮打开 448 px 非模态详情 Sheet、真实应用图标与字形回退；自绘表仅绘制可见行（初始约 24 行），DOM 保留表头与语义行镜像，UIA 可读取行位置/集合大小/选中/汇总值。
- 性能页：资源卡片侧栏（过滤伪适配器与软件 GPU，保留真实硬件优先与虚拟/软件标注）+ 标题行概览/详情 + 右侧统计信息卡（可拖动分隔条 230–420 px，默认 294，持久化；窄屏单列）+ SVG 面积图 + 各资源详情卡；电池实时指标与硬件信息合并；硬件概览按需后台采集。
- 黄金截图：`tests/WinTask.GoldenShots` 用合成进程（28 个，含中文长名称/效率模式/挂起/受保护）与 CPU（8 逻辑核、2 NUMA）/内存/磁盘/网络/GPU/电池/硬件源，驱动真实 `DefaultTextEngine` + `SoftwareRenderBackend` 离屏渲染；生成进程页（浅/深/高对比/200% DPI/960–1600/列表中文长文本/树形）、详情/硬件 Sheet、设置（外观/组件）、命令面板与性能页各资源共 23 张 PNG，存于 `docs/screenshots/`（详见该目录 README）。
- 设置：外观/启动与后台/组件/刷新/权限/语言/关于 7 分类；标题+说明、带图标导航、分段选择/开关、底部完成；外观含主题/行密度/强调色/状态栏/经典菜单栏/减少动效/高对比；启动与后台含默认页/关闭行为/后台间隔/热键；组件页含托盘/阈值/从托盘打开切进程页/0.2.0 监控预览禁用项；权限页含 UAC Helper 说明与 IFEO 状态/启用/恢复；语言分类持久化，中/英文界面可切换。
- 命令面板：搜索图标/输入/Esc、分组标题、条目前图标、选中高亮、底部键盘提示；进程条目来自列式快照。
- 不伪造数据：网络（ETW 无权限）、GPU 温度/频率、NPU、SMART/电池缺失、C-State 等均显示 `—` 或 `不可用` 与原因。

---

## 4. 未验证项与发布前缺口

| 类别 | 缺口 | 说明 |
|---|---|---|
| 性能门禁 G-01 | **空闲工作集未达标**：`--software` 93.7–99.5 MB（`StartupProbe`，稳定轮次 96.3–99.5 MB；活动窗口轮询 94.2–96.8 MB，12 s 探针 99.5 MB）、默认 D3D11 117.6–125.4 MB（门禁 ≤80 MB、目标 60 MB）；真正冷启动 ≤400 ms 未验证 | 已通过：跳转 P95 11.43–12.52 ms、平滑 P95 2.26–2.96 ms、排序 P95 1.08–1.25 ms、UI tick P95 2.90–3.95 ms、热启动平均 73.40–85.10 ms / P95 77.75–107.50 ms。较 0.3.0 上轮软件 108.6–111.2 MB、D3D11 138.1 MB 分别下降约 12–13 MB（ADR-0013）。构成诊断：同机最小 AwAUI + `ShellStyles` AOT 窗口约 80.5 MB（本地诊断、未入库；含 Sogou 输入法 TSF 注入，其镜像+私有堆估计约 30 MB+）；当前应用仅比最小基线高约 16–18 MB；采样分配从约 18–19 MB/10 s 降至约 3.4–3.6 MB/10 s，GC 存活 9.4–9.6 MB。需在干净物理基准机/VM 按同条件复测（尤其无第三方输入法注入环境）并评估框架/D3D11 驱动基线；不得弱化门禁，0.1.0 不发布（ADR-0008/0010/0011/0012/0013） |
| 真实窗口/渲染 | 已完成 Win10 150% DPI `--software` 真实窗口功能/拖拽/图标验证；D3D11 仅探针工作集，未做视觉/帧率对照；RDP/软件回退、多显示器、200% DPI 实机、Win11 24H2/25H2 实机、Win10 LTSC 2021 验证未做 | 需 VM/真机矩阵（Win10 LTSC、Win11 24H2/25H2 + 最新正式版） |
| 输入/无障碍/本地化 | 英文 UI 已实现（中/英切换、集中翻译表、`--check-english`、Headless 切换测试）；中文 IME（微软拼音/搜狗/微信）、Narrator/NVDA、UIA 自动化、高对比实机仍待验证 | 需要交互式会话与手测/自动化；自绘表语义行镜像已提供 UIA 属性但未做 Narrator 实机朗读 |
| 权限/安全 | UAC Helper 端到端（UAC 弹窗、管道连接、调用者校验、超时终止）；IFEO 签名安装、安全模式、第三方 Debugger 冲突、AV 拦截；托盘/热键/登录启动交互验证；ETW 管理员路径 | 需管理员交互会话/已签名发布构建；单元测试覆盖协议/策略/校验分支，自动提权重试路径已由 Engine 单测覆盖 |
| 发布交付 | 便携 ZIP、CycloneDX SBOM、THIRD-PARTY-NOTICES、SHA256SUMS 与 NSIS 脚本已产出；EV Authenticode 证书、NSIS 实编安装包、干净 VM 安装/卸载仍待外部资源（本机无 makensis） | 外部证书/工具链未就绪；最终发布前需用最终二进制重生成 SBOM/校验和 |
| 稳定性 | 72 h soak、句柄/内存增长、历史长写（0.3.0） | 发布前必跑 |
| 更新通道 | 生产 manifest URL 与 ECDSA 公钥未配置，UI 检查更新返回“未配置更新通道与公钥” | 发布前配置公钥并注入；验签/哈希/回滚/降级逻辑已用测试密钥验证 |
| 架构实现差异 | 列式 SoA 与自绘 `ProcessTable` 已完成（ADR-0010）；AwAUI 已升级到最新 **0.3.3**（ADR-0012；经 0.3.1 过渡并用 `--no-cache` 绕过 NuGet 旧索引缓存）；空闲工作集仍受 AwAUI/渲染器基线、第三方输入法注入与 D3D11 驱动资源影响 | 继续在干净基准机定位工作集；不弱化门禁；按 ADR-0008 方案 A 达标前 0.1.0 不发布 |
| 原型 v6 断言差异 | 正式实现未做树视图父子真实进程树可视化拖拽/列换位拖拽（列换位右键/菜单已实现，拖拽属 0.2.0）；`≤860 px` 底部抽屉/横向资源条为原型降级（正式最小窗口 960×600，仅保留容器查询降级）；黄金截图已由离线工具产出 23 张并入库，已接入 `--check` 自动像素比对 | 属版本边界或后续任务，验收以任务清单版本归属为准 |
| UI 细节缺口 | 自定义托盘悬停卡片受 AwAUI `TrayIcon` 无悬停事件/自定义弹窗接口限制未实现；托盘实时摘要与动态 CPU 环形图标已实现；桌面/任务栏监控（0.2.0+ 规划预览）未实现；高对比样式为 token 回退级 | 悬停卡片需 AwAUI 上游能力或原生窗口实现；其余按 0.2.0/发布回归清单处理 |

---

## 5. 下一步

1. 在干净物理基准机与 VM 矩阵（无第三方输入法 TSF 注入）上复跑 `StartupProbe`（软件/D3D11、真实冷启动、工作集、UI tick）、性能探针与 72 h soak，确认工作集差距中框架基线、D3D11 驱动模块与业务常驻项各自占比；当前同机最小 AwAUI 窗口即 80.5 MB，应用本体的软件路径为 93.7–99.5 MB（稳定轮次 96.3–99.5 MB；活动轮询 94.2–96.8 MB），需干净环境证据；在 80 MB 门禁达标前 0.1.0 不发布。
2. 完成 Win10 LTSC 2021 / Win11 24H2/25H2 VM 与真实多显示器/RDP/200% DPI/IME/Narrator/UIA/高对比实机回归；记录候选构建与原始数据。
3. 在交互式管理员会话验证 UAC Helper/IFEO/托盘/热键全链路；发布前完成 EV 签名、NSIS 实编与卸载恢复、最终 SBOM/许可清单/校验和与更新公钥/URL 配置。
4. 0.2.0 起按任务清单叠加服务/启动/连接/文件占用/完整列管理/Sheet 与侧栏拖拽/窗口操作；0.3.0 叠加 SQLite 历史、Why Slow、WCT、CLI/JSON 与 `.wtrace`。
