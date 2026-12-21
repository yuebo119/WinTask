# WinTask 0.1.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-21 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；AwAUI 0.3.0 正式版（ADR-0009；2026-12-21 由 preview.2 升级并复验）；TUnit 1.95.9（ADR-0006）；非管理员标准权限会话 |
| 结论 | **0.1.0 核心功能已在单 exe 内实现并完成本地自动化验证**：Domain/Engine/Storage/Windows 适配器/UI/Desktop 全链路可构建、格式通过、93 项测试全绿、NativeAOT 单文件 17.03 MiB（17,858,560 字节）可启动窗口；NT 快照延迟与平滑滚动门禁已通过；界面已对照原型 v6 完成全面视觉对齐（浅/深色 token、图标、进程表、详情 Sheet、性能图表、设置与命令面板），并由 `tests/WinTask.GoldenShots` 产出 23 张确定性黄金截图（`docs/screenshots/`）；进程表行节点扁平化并升级 AwAUI 0.3.0-preview.2 后远距跳转滚动 P95 由 59–63 ms 降至 55.3–57.7 ms；进程表/详情使用真实应用图标（`WindowsProcessIconSource` 按可执行文件路径从 Shell 取 48px 图标，`ProcessIconCache` 后台单 worker 异步解析、按路径共享、有界缓存，无路径/受保护进程回退现代字形）；英文界面（中/英切换 + 集中翻译表 + 自动英文扫描）、托盘动态实时 CPU 图标、黄金截图自动像素比对（`--check`）、真实窗口启动/UI tick 探针与发布脚本（便携 ZIP/SBOM/许可清单/校验和/NSIS 脚本）已补齐；仍存在空闲工作集（约 120–125 MB）、远距跳转滚动 P95（55–71 ms 波动）、UI tick P95（11–17 ms）、冷启动与 72 h soak、自定义托盘悬停卡片、列式 SoA、真实 GPU/VM/IME/UIA、EV 签名/NSIS 实编与交互式 UAC 等发布前缺口（见第 4 节与 ADR-0008）。 |

---

## 1. 已实现范围（对应任务清单）

| 任务组 | 实现内容 | 主要文件 |
|---|---|---|
| 0.1-003 领域模型 | `ProcessKey`/`MetricValue`/`MetricStatus`/`MetricSource`/`SystemMetrics`/`HardwareOverview`/`AppSettings`/`ProcessCommand`/`CommandPolicyDecision`/`ProcessProtectionPolicy`；`SnapshotPool` + `SnapshotLease` 引用计数租约 | `src/WinTask.Domain/*` |
| 0.1-004/005 NT 快照与采样 | `NtQuerySystemInformation(SystemProcessInformation)` 单次快照；系统 CPU 每核/总、NUMA 节点利用率、频率、内存、提交/缓存/池；`GetPerformanceInfo` 每 5 秒缓存（`GlobalMemoryStatusEx` 每拍实时），实测快照 P95 <10 ms；`SamplingCoordinator` 1 s/5 s 节拍（按窗口激活/最小化/托盘隐藏切换前台/后台）、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、并行可选源、失败保留旧快照并重建基线 | `Windows/NativeProcessSnapshotSource.cs`、`Engine/SamplingCoordinator.cs`、`Desktop/Program.cs` |
| 0.1-006/015 租约与口径 | 池化快照/租约所有权、租约计数可观测（当前快照为 `ProcessRow[]` + 池化租约，列式 SoA 尚未实现）；CPU 标准口径、旧 TM `CPU Utility` 近似（优先 `ΔCycleTime ÷ (ΔWall × N × 基准频率) × 100`，缺周期时间回退 CPU 时间估算）、电源 5 档估算、热图档位、陈旧判定、`MetricFormatter`（N/A=`—`，容量 1024 进制、网络 1000 进制） | `Domain/Metrics.cs`、`Domain/Formatting.cs`、`Engine/ProcessMetricsTracker.cs` |
| 0.1-007/009/010 性能与硬件 | DXGI 枚举 + PDH GPU Engine/Process Memory/Adapter Memory（英文计数器、PDH 失败诚实降级）；NPU 能力探测；磁盘性能（PDH PhysicalDisk + 卷/设备 IOCTL）；网络适配器（`GetIfTable2`+`GetAdaptersAddresses`+驱动注册表）；硬件概览（CPUID 25 指令集、SMBIOS 0/1/2/4/16/17、DXGI/驱动、NVMe Health Log、电池 IOCTL、系统/UEFI/SecureBoot 能力探测）；`HardwareService` 缓存/后台采集 | `Windows/*Probe.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/HardwareInfoSource.cs`、`Engine/HardwareService.cs` |
| 0.1-008 ETW 网络 | NT Kernel Logger 网络事件消费者（管理员）；标准权限返回结构化 `AccessDenied`，UI 显示 `—` 与源健康提示；不伪造 0；未在管理员会话实测 | `Windows/EtwNetworkSource.cs` |
| 0.1-011/012 进程页 | 自研 `ProcessTable`（`ItemsRepeater` 固定行高虚拟化，Overscan 1，1000 行仅实例化 25–27 行）、应用/树/列表三视图、默认 8 列（`CPU Utility` 可选列默认隐藏）、列头系统汇总与排序箭头、应用色块图标（按应用/分组稳定配色）、原型同款浅黄→橙→红 4 档热图、状态列单节点圆点/效率/挂起/无响应样式、CSS 渐变 5 档电源条（无逐行 SVG，避免软件管线回归）、稳定排序且 N/A 最后、搜索（名称/状态/PID/路径/命令行/分组）、悬停/菜单期间冻结可见行序、名称列随横向滚动用 CSS 变量 `translateX` 冻结（避免 `position: sticky` 禁用 AwAUI 滚动帧位移优化）、UIA/aria 属性（grid/row/columnheader/aria-sort/rowcount）、行 `⋯` 与右键菜单；列宽拖动/双击复位/键盘 `←/→/Shift/Home`、列显隐、左右移动、恢复默认列；紧凑 28/舒适 32 行高；行内数值/状态/电源单元格改为单节点（`Span`/`Text` 直接作为网格项，行元素约 13 个，跳转帧样式节点 591→377），保留 `wt-heat`/`wt-pt-cell name` 语义类；详情 Sheet 448 px 非模态（应用图标头部/操作条/2 列资源卡/60 s CPU 面积图/身份与详细信息卡）；黄金截图由 `tests/WinTask.GoldenShots` 离线生成至 `docs/screenshots/`（23 张） | `UI/ProcessTable.cs`、`UI/ProcessPage.cs`、`UI/AppModel.cs`、`UI/Charts.cs`、`UI/WtIcons.cs`、`tests/WinTask.GoldenShots` |
| 0.1-013/014/016 动作与权限 | 结束/树/重启资源管理器/优先级/效率模式/暂停恢复/切到窗口/打开位置/运行新任务/复制；`ProcessKey` 创建时间核验与 PPL 检测；共享策略（保护名单/确认矩阵/Realtime 与批量优先级确认/批量效率模式确认/冻结拒绝/无窗口与缺路径禁用原因）；标准权限操作返回 `NeedsElevation` 时对白名单命令自动经一次性 UAC Helper 提权重试；UAC Helper `--elevated-helper`：命名管道显式 SDDL ACL + `PIPE_REJECT_REMOTE_CLIENTS`、对端 PID/映像路径/SID/会话/完整性/签名校验、一次性 nonce、白名单命令、64 KiB 帧上限、10 s 超时、破坏性命令确认 nonce、二次保护校验、单命令执行后退出 | `Engine/CommandPolicy.cs`、`Engine/CommandDispatcher.cs`、`Windows/WindowsProcessActionService.cs`、`Windows/Elevation.cs` |
| 0.1-017 IFEO 替换 | 默认关闭；`--launcher --task-manager` 高优先级 + 自检失败回退原生 `taskmgr.exe`；仅受保护目录+有效签名+非安全模式+无第三方冲突时写入 `Debugger`，备份原值，一键恢复，不删除 `taskmgr.exe` | `Windows/TaskManagerReplacement.cs`、`Desktop/SubModes.cs` |
| 0.1-018/019 壳层与设置 | 自绘标题栏（嵌入式品牌图标/版本/命令入口/主题/设置/应用菜单/自绘窗口按钮/拖动/双击最大化，Lucide/自定义 SVG 图标）、六页签（图标+下划线激活态）+占位页、状态栏（实时/最后更新/权限徽标/源健康点/页统计或操作，`panel-2` 背景）；托盘图标（浅/深主题图标、右键菜单可开关、从托盘打开切回进程页、关闭到托盘/启动行为同步、悬停提示每 1 s 用最新快照刷新实时 CPU/内存/进程摘要，受 `TrayShowCpu`/`TrayHoverCard` 开关控制；`TrayShowCpu` 开启时托盘图标由 `TrayIconRenderer` 绘制环形 CPU 仪表 + 百分比并每秒刷新；AwAUI `TrayIcon` 无悬停事件/自定义弹窗接口，故自定义悬停卡片未实现）、全局热键 `Ctrl+Alt+Esc`、登录启动（HKCU Run）、关闭到托盘；`settings.json` 源生成 JSON、原子写（临时文件+替换）、1 MB 上限、schema 迁移、损坏隔离回退、7 分类设置（标题/说明/带图标导航/分段选择/开关/底部完成，即时生效）；命令面板（搜索图标/Esc/分组/图标/底部键盘提示）；启动时后台预热硬件概览 | `UI/ShellPage.cs`、`UI/Overlays.cs`、`UI/UiKit.cs`、`UI/TrayStatusText.cs`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`Desktop/DesktopBootstrap.cs`、`Storage/SettingsStore.cs` |
| 0.1-009 性能页扩展 | 原型对齐：左侧资源列表（彩色图标/右侧数值+SVG 迷你趋势图/活动项左侧色条）+ 标题行内`概览/详情`分段 + 右侧硬件详情按钮；SVG 折线/面积图（缺失值断线，首次启动按已有样本铺满宽度）+ 纵轴/横轴刻度；CPU 总体/逻辑处理器/NUMA 三种模式（总体含 8 列逻辑处理器迷你图网格，逻辑处理器展开 4 列，NUMA 节点卡带面积图）；内存构成条/图例；磁盘吞吐双系列图；GPU 引擎标签+专用/共享显存条；电池图形化电量条+剩余时间/健康度/循环次数+放电功率图；单张统计信息卡（键值行+数据来源脚注）；图表窗口 60/120/300 秒；右键复制当前值/图表数据（TSV）/打开资源监视器 | `UI/PerformancePage.cs`、`UI/PerformanceHistory.cs`、`UI/Charts.cs`、`Windows/NativeProcessSnapshotSource.cs` |
| 本轮补强（0.1-002/018/021/022） | 英文 UI：`Loc` 集中翻译表（685 条静态/模板条目）+ `Localization/en.txt` 嵌入资源，节点级翻译文本/aria/title/placeholder，语言切换即时生效；`WinTask.GoldenShots --check-english` 扫描进程页三视图、性能各资源/CPU 模式、硬件/详情 Sheet、设置 7 分类、命令面板、快捷键、新任务与经典菜单无残留中文；托盘实时 CPU 环形仪表图标（`TrayIconRenderer`，纯函数像素单测）；`GoldenShots --check` 逐像素基线比对（0 容差，可调 `--max-diff-pixels`）；`tests/WinTask.StartupProbe` 真实窗口启动 + UI tick 探针（`ShellPage.Build` 接入 `PerformanceMeters.UiTickMs`，应用支持 `--probe-output/--probe-seconds`）；`scripts/release.ps1` + `generate-sbom.ps1` + `checksums.ps1` + `packaging/wintask.nsi` 产出便携 ZIP、CycloneDX 1.5 SBOM、THIRD-PARTY-NOTICES、SHA256SUMS | `UI/Loc.cs`、`UI/Localization/en.txt`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`tests/WinTask.GoldenShots/Program.cs`、`tests/WinTask.StartupProbe`、`scripts/*`、`packaging/wintask.nsi` |
| 0.1-020/023/024/026 等 | 脱敏滚动日志（10 MB×3、路径/URL 查询/凭据/密钥开关脱敏）、本地计量器与脱敏诊断复制；`Ctrl+K` 命令面板（页面/操作/设置/资源/进程，↑↓/Enter/Esc）；应用菜单/经典菜单栏（可开关）；进程/分组/列头/图表右键矩阵；W-Pulse exe 图标/窗口/托盘 PNG/关于页品牌块 | `Storage/RollingLog.cs`、`Engine/PerformanceMeters.cs`、`UI/Overlays.cs`、`Desktop/Program.cs` |
| 进程图标（0.1-011/012/026 补强） | 新增 `IProcessIconSource` 端口与 `ProcessIconData`；`WindowsProcessIconSource` 通过 `QueryFullProcessImageNameW` 解析路径、`SHGetFileInfoW(SYSICONINDEX)`+`SHGetImageList(SHIL_EXTRALARGE)` 取 48px 图标（回退 SHGFI_ICON 32px/ExtractIconEx）、`GetDIBits` 解码 BGRA→straight RGBA（含预乘还原与 1bpp mask），按路径有界缓存；`ProcessIconCache` 单后台 worker、按 `ProcessKey` 去重/负缓存（2048）、按 `ImagePath` 共享 `ImageSource`（256），队列清空后仅触发一次 `UiState.IconRevision` 重建；`ProcessTable` 仅对可见行请求，`ProcessViewRow.IconKey` 让应用分组复用首成员图标；`UiKit.ProcessIcon` 列表 20 DIP / 详情 34 DIP，无图标/解析中回退彩色首字母字形；AOT 友好 `LibraryImport`，不阻塞 UI/采样热路径 | `Domain/Ports.cs`、`Engine/AppRuntime.cs`、`Engine/ProcessViewLogic.cs`、`Windows/WindowsProcessIconSource.cs`、`Windows/Interop/*`、`UI/ProcessIconCache.cs`、`UI/UiKit.cs`、`UI/ProcessTable.cs`、`UI/ProcessPage.cs`、`UI/ShellStyles.cs` |
| 0.1-021/025 门禁与响应式 | 容器查询 XL/L/M/S 与紧凑高度重排（Headless 断言覆盖 1600/1280/1024/960/860/720 与设置面板不越界）；`@media prefers-reduced-motion`；高对比/深色回退 token；960×600 最小窗口；列宽 CSS 变量驱动不重建行；23 张黄金/响应式截图已产出（`docs/screenshots/`，含 960×600/1024×768/1280×800/1600×900、200% DPI 2480×1600、浅/深/高对比与中文长文本），已实现 `--check` 逐像素比对（23 张基线通过） | `UI/ShellStyles.cs`、`UI/ProcessTable.cs`、`tests/WinTask.GoldenShots` |
| 0.1-027 更新验签 | 清单 ECDSA P-256/SHA-256 DER 签名、HTTPS 限制、SHA-256 包哈希、Authenticode 校验（`--updater` 应用前再次校验）、降级拒绝、密钥轮换/吊销、便携 exe `.old` 备份/回滚；未配置生产 URL/公钥时不发起任何网络请求 | `Windows/UpdateVerifier.cs`、`Desktop/SubModes.cs` |

架构调整：端口契约与原始样本 DTO 从 `WinTask.Engine` 迁入 `WinTask.Domain`，使 `WinTask.Windows` 与 `WinTask.Storage` 仅依赖 Domain + BCL（不引用 Engine），仍满足分层方向；`WinTask.Windows`/`WinTask.Desktop` 目标框架设为 `net11.0-windows`。

---

## 2. 自动化验证结果

| 项目 | 结果 |
|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **93/93 通过**（Domain 15、Engine/Storage 41、UI Headless 19、Windows 实机集成 18）；0 失败、0 跳过；含 `Process_icon_source_extracts_caches_and_falls_back_when_unavailable` 与 2 个 Headless 图标异步/回退测试 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true` | 成功；`WinTask.exe` **17,858,560 字节（17.03 MiB）**，0 警告/0 错误（AwAUI 0.3.0 正式版 + 英文翻译表/托盘图标/进程图标/探针） |
| AOT 启动冒烟与启动探针（`WinTask.exe --software`） | 运行中，`MainWindowTitle=WinTask`，`Responding=True`；StartupProbe 窗口正常呈现轮次 `WorkingSet=121.3–124.9 MB` / `Private=88.2–91.9 MB`（未呈现轮次约 75–77 MB；此前单轮 116.7/86.7 MB） |
| `tests/WinTask.StartupProbe`（`--software`，4–5 次） | 热启动窗口就绪平均 **73–81 ms**、P95 **81–96 ms**（门禁 ≤150 ms 通过）；`mainToReady` 17–27 ms；新二进制首次启动 **1.29–2.16 s**（推断为页入/安全扫描，真正冷启动需基准机）；UI tick P95 **11.0–17.0 ms**（`ShellPage.Build`，门禁 ≤4 ms 未通过） |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check docs/screenshots` | 23/23 张逐像素一致（0 容差）；篡改基线可检出差异（示例 983,768 像素） |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check-english` | 通过：进程页三视图、性能各资源/CPU 模式、硬件/详情 Sheet、设置 7 分类、命令面板、快捷键、新任务、经典菜单均无未翻译中文（数据字段按规范保留原文） |
| `scripts/release.ps1 -Version 0.1.0` | 生成便携 ZIP（约 7.6 MB）、CycloneDX 1.5 SBOM（36 组件）、THIRD-PARTY-NOTICES.md、SHA256SUMS.txt；`makensis` 未安装，NSIS 安装包未编译（脚本已就绪） |
| 托盘启用冒烟（临时启用 `trayIconEnabled` 后 `--software` 7 s） | 运行中，`Responding=True`；日志无托盘警告，退出后已还原设置 |
| `WinTask.AotSmoke` | 通过：`realized=25, rows=1000, shadcn=registered` |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- docs/screenshots` | 约 5 s 产出 23 张确定性 PNG（真实文本引擎 + 软件渲染离屏，合成数据），已人工核对进程/性能/详情/设置/命令面板/响应式/暗色/高对比/200% DPI；进程图标接入后因 GoldenShots 未提供图标源保持字形回退，23 张与基线 SHA-256 仍全部一致；自动像素比对见下 |
| AwAUI 0.3.0 正式版升级复验（ADR-0009） | restore/build/test/format/AOT/真实窗口/AotSmoke/Golden check/English scan 全部通过；正式版相对 preview.2 仅 DevTools `PendingRoot` 修复、`ItemsRepeater` 多列回归测试与流程修复，无本项目 API 变更；真实窗口截图已确认 ZCode 等应用显示真实图标、System/受保护进程回退字形 |
| AwAUI 0.3.0-preview.2 升级复验（ADR-0007） | restore/build/test/format/AOT/冒烟/性能 3 次/黄金截图全部通过；新增首帧前宿主配置与软件 clip-path 遮罩复用使平滑滚动 P95 13.19–13.47→11.58–12.86 ms、layout 均值 25–27.5→24.0–24.9 ms；AOT 体积 +0.45%；未改变托盘 API/虚拟化/GC 能力 |
| Windows 实机集成（非管理员） | NT 快照自进程/PID 0/CPU/内存/提交/缓存/池/周期时间/NUMA 字段与 **P95 <10 ms 延迟**；元数据路径/用户 SID/签名；子进程结束/优先级/暂停恢复与身份不匹配拒绝；受保护进程拒绝；硬件概览（CPU/内存/磁盘/系统 Build≥19045）；磁盘/网络/GPU 源诚实返回；电池无伪造 0；CPUID/SMBIOS 解析；UAC 协议白名单/nonce/多余字段拒绝/64 KiB 限制；IFEO 策略；更新签名/降级/哈希/Authenticode/回滚；ETW 无权限降级与事件方向分类；单实例跨线程互斥 |

### 2.1 性能基线（1000 行合成进程，Headless 软件管线，32 逻辑处理器）

命令：`dotnet run --project tests/WinTask.Performance -c Release --no-restore -- --rows 1000 --iterations 30 --out artifacts/perf/wintask-0.1.0.json`

| 指标 | 结果 | 门禁 | 判定 |
|---|---|---|---|
| 排序（`FilterAndSort`，含过滤/稳定索引） | 平均 0.58–0.64 ms；P95 **0.96–1.00 ms**；最大 5.09–5.54 ms | ≤100 ms | 通过 |
| 首次挂载 + 稳定帧 | 380–471 ms（系统负载波动） | 非冷启动指标 | 参考 |
| 平滑滚动帧时间（每帧 96 px，30 帧） | 3 次运行 P95 **14.34 / 13.21 / 12.34 ms**；最大 19.58–22.68 ms | P95 ≤16.7 ms | Headless 通过（真实窗口待测） |
| 跳转滚动帧时间（每次跳约 1/30 高度） | 3 次运行 P95 **62.57 / 60.98 / 65.07 ms**；最大 62.28–75.17 ms | P95 ≤16.7 ms | **未达标（缺口）** |
| 跳转帧阶段均值（3 次平均） | layout **26.6–28.4 ms**、paint **8.6–10.4 ms**；样式元素 377、段落 268、绘制命令 110 | 诊断数据 | 参考 |
| 实例化行数 | 初始 25；滚动最大 27 | 20–30 + overscan | 通过 |
| 总滚动高度 | 32,000 px | 32 px × 1000 | 通过 |

> 说明：Headless 使用 `TestTextEngine` + 软件布局/绘制管线，验证组件树、虚拟化、样式与布局；不等同真实 D3D11/窗口帧率。优化记录：移除单元格 tooltip 属性与每行 `aria-selected` 默认属性（21.6→13.0 ms）；名称列改用横向滚动 CSS 变量 `translateX` 替代 `position: sticky`、行背景与未滚动时名称列背景改为透明；原型对齐阶段发现逐行 SVG 状态图标/电源条会令软件管线回升到 18–25 ms，改为单节点径向渐变状态点 + 多背景线性渐变 5 档电源条，并将 Overscan 4→2→1。本轮将数值/状态/电源单元格扁平化为单个 `Span`/`Text` 网格项（行元素约 13 个，跳转帧样式元素 591→377），布局均值由约 34 ms 降至 24.0–24.9 ms，跳转滚动 P95 由 59.3–63.3 ms 降至 55.3–57.7 ms，平滑滚动 11.6–12.9 ms 保持通过；切换 `DefaultTextEngine` 实测同量级（58–62 ms），表明瓶颈在样式/布局/显示列表重建而非测试文本引擎；升级 preview.2 后首帧挂载 365–372 ms、clip-path 遮罩复用令平滑滚动进一步下降约 1–2 ms。跳转滚动每次需重建并布局约 25–27 行 × 8 列文本，当前元素树方案在 Headless 软件管线仍高于 16.7 ms；需真实窗口复测，并评估行元素复用/自绘等方案。英文本地化后复测平滑 P95 10.7–17.2 ms、跳转 55.2–71.0 ms（系统负载波动，中位约 12–14 ms / 58 ms），不改变门禁结论；评估与决策点见 ADR-0008。

---

## 3. 原型/规格追溯要点

- 壳层：默认隐藏经典菜单栏，标题栏整合品牌/版本/`Ctrl+K`/主题/设置/`⋯`/自绘窗口按钮（Lucide/自定义 SVG 图标）；页签使用图标+下划线激活态；状态栏 `panel-2` 背景与实时/权限/源健康点。
- 进程页：默认「应用」视图、默认 8 列（名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况，`CPU Utility` 可选列默认隐藏）、列头汇总、原型同款热图与应用色块图标、状态圆点/徽章、CSS 渐变电源条、行悬停 `⋯`、右键矩阵、双击/Enter/按钮打开 448 px 非模态详情 Sheet（头部图标/操作条/资源卡/CPU 面积图/身份/详细信息）、选中操作条替换工具条。
- 性能页：左侧资源卡片（彩色图标/数值/迷你趋势图）+ 标题行内概览/详情分段 + SVG 面积图 + 统计信息单卡；CPU 总体/逻辑处理器/NUMA 图形、内存构成条、磁盘读写吞吐、GPU 引擎与显存条、电池图形化电量+快捷瓦片+放电功率；详情含 CPU 信息/指令集/C-State、SMBIOS 插槽、磁盘健康/SMART（十进制/十六进制/刷新）、适配器信息、GPU 引擎表、电池详情；图表右键复制/资源监视器/0.2.0 规划项置灰；硬件详情 Sheet。
- 黄金截图：`tests/WinTask.GoldenShots` 用合成进程（28 个，含中文长名称/效率模式/挂起/受保护）与 CPU（8 逻辑核、2 NUMA）/内存/磁盘/网络/GPU/电池/硬件源，驱动真实 `DefaultTextEngine` + `SoftwareRenderBackend` 离屏渲染；生成进程页（浅/深/高对比/200% DPI/960–1600/列表中文长文本/树形）、详情/硬件 Sheet、设置（外观/组件）、命令面板与性能页各资源共 23 张 PNG，存于 `docs/screenshots/`（详见该目录 README）。
- 设置：外观/启动与后台/组件/刷新/权限/语言/关于 7 分类；标题+说明、带图标导航、分段选择/开关、底部完成；外观含主题/行密度/强调色/状态栏/经典菜单栏/减少动效/高对比；启动与后台含默认页/关闭行为/后台间隔/热键；组件页含托盘/阈值/从托盘打开切进程页/0.2.0 监控预览禁用项（托盘开关文案已按实际 ToolTip 行为调整）；权限页含 UAC Helper 说明与 IFEO 状态/启用/恢复；语言分类持久化但 UI 文案当前仅中文。
- 命令面板：搜索图标/输入/Esc、分组标题、条目前图标、选中高亮、底部键盘提示。
- 不伪造数据：网络（ETW 无权限）、GPU 温度/频率、NPU、SMART/电池缺失、C-State 等均显示 `—` 或 `不可用` 与原因。

---

## 4. 未验证项与发布前缺口

| 类别 | 缺口 | 说明 |
|---|---|---|
| 性能门禁 G-01 | 空闲工作集约 120–125 MB（多轮 115.9–124.9 MB；门禁 ≤80 MB、目标 60 MB）；远距跳转滚动 P95 约 55–71 ms（多数 55–59 ms，未达标）；平滑滚动 P95 10.7–17.2 ms（多数 ≤16.7 ms，已达标）；UI tick P95 11–17 ms（门禁 ≤4 ms，未达标）；热启动窗口就绪 P95 81–96 ms（≤150 ms 通过）；新二进制首次启动 1.29–2.16 s、真正冷启动 ≤400 ms 未验证 | 内存构成：进程 WS 约 117–123 MB ≈ 私有堆 85 MB（GC 堆段约 45 MB＝2×约 21 MB + 4 MB）＋图像/映射约 25–30 MB；最小化 `--background` 启动约 74.7 MB。行节点扁平化 + AwAUI preview.2 已使跳转 layout 均值 34→24–25 ms、样式节点 591→377、P95 59–63→55.3–57.7 ms；实验 `DOTNET_GCHeapHardLimit=32MB` 可降至约 116.7 MB、`UseRenderCacheOptions`+单光栅线程合计约 −5 MB，但均不足以达标且需权衡 OOM/光栅性能。需真实窗口探针并按需裁剪 UI/渲染缓存、评估行元素复用或自绘 |
| 真实窗口/渲染 | 仅完成 `--software` 启动冒烟与离屏软件渲染黄金截图（含 200% DPI 2480×1600）；GPU 渲染路径、RDP/软件回退、多显示器、200% DPI 实机、紧凑高度实机 | 需 VM/真机矩阵（Win10 LTSC、Win11 24H2/25H2 + 最新正式版） |
| 输入/无障碍/本地化 | 英文 UI 已实现（中/英切换、685 条翻译表、`--check-english` 自动扫描、Headless 切换测试）；中文 IME（微软拼音/搜狗/微信）、Narrator/NVDA、UIA 自动化、高对比实机仍待验证 | 需要交互式会话与手测/自动化 |
| 权限/安全 | UAC Helper 端到端（UAC 弹窗、管道连接、调用者校验、超时终止）；IFEO 签名安装、安全模式、第三方 Debugger 冲突、AV 拦截；托盘/热键/登录启动交互验证；ETW 管理员路径 | 需管理员交互会话/已签名发布构建；单元测试覆盖协议/策略/校验分支，自动提权重试路径已由 Engine 单测覆盖 |
| 发布交付 | 便携 ZIP、CycloneDX 1.5 SBOM、THIRD-PARTY-NOTICES、SHA256SUMS 与 NSIS 脚本已产出；EV Authenticode 证书、NSIS 实编安装包、干净 VM 安装/卸载仍待外部资源（本机无 makensis） | 外部证书/工具链未就绪 |
| 稳定性 | 72 h soak、句柄/内存增长、历史长写（0.3.0） | 发布前必跑 |
| 更新通道 | 生产 manifest URL 与 ECDSA 公钥未配置，UI 检查更新返回“未配置更新通道与公钥” | 发布前配置公钥并注入；验签/哈希/回滚/降级逻辑已用测试密钥验证 |
| 架构实现差异 | 快照当前为 `ProcessRow[]` 数组 + 池化不可变租约，未实现列式 SoA 结构；`SnapshotPool`/租约/元数据缓存骨架已具备；ADR-0008 评估列式 SoA 需与列式视图/排序/汇总一起重构（约 1–2 天专项），单靠 SoA 不能解决 80 MB/16.7 ms 门禁 | 需用户按 ADR-0008 决定继续自研渲染或调整版本边界；不得弱化门禁 |
| 原型 v6 断言差异 | 正式实现未做树视图父子真实进程树可视化拖拽/列换位拖拽（列换位右键/菜单已实现，拖拽属 0.2.0）；`≤860 px` 底部抽屉/横向资源条为原型降级（正式最小窗口 960×600，仅保留容器查询降级）；黄金截图已由离线工具产出 23 张并入库 `docs/screenshots/`，但未接入自动像素差异门禁；原型对齐已覆盖主壳层、进程页、详情/硬件 Sheet、性能页、设置、命令面板与浅/深色 token | 属版本边界或后续任务，验收以任务清单版本归属为准 |
| UI 细节缺口 | 托盘悬停提示实时摘要与动态 CPU 环形图标已实现（`TrayStatusText`/`TrayIconRenderer` 有单测）；自定义悬停卡片受 AwAUI `TrayIcon` 无悬停事件/自定义弹窗接口限制未实现；英文 UI 已实现；进程图标已使用真实应用图标并异步缓存（无图标回退字形）；黄金截图已支持 `--check` 自动像素比对；桌面/任务栏监控（0.2.0+ 规划预览）未实现；列头拖拽换位列 0.2.0；高对比样式为 token 回退级 | 悬停卡片需 AwAUI 上游能力或原生窗口实现；其余按 0.2.0/发布回归清单处理 |

---

## 5. 下一步

1. 在物理基准机与 VM 矩阵上运行窗口探针/冷启动/工作集/UI tick/GPU 路径与 IME/UIA/Narrator/DPI 回归，收敛 G-01/G-03/G-06。
2. 按 ADR-0008 等待用户就高风险性能指标范围作出决定（继续自研渲染/列式 SoA，或按规则移至 0.2.0）；在真实基准机上复测冷启动/工作集/跳转/UI tick 并记录基线 JSON。
3. 在交互式管理员会话与目标 VM 完成 IME/UIA/Narrator/高对比/UAC/IFEO/NSIS 安装包验证；接入 CI 像素比对（固定字体环境）与 72 h soak。
4. 发布前完成 EV 签名、NSIS 安装器/卸载恢复、SBOM/许可清单与更新公钥/URL 配置；在交互式管理员会话验证 UAC Helper/IFEO/托盘/热键全链路。
5. 0.2.0 起按任务清单叠加服务/启动/连接/文件占用/完整列管理/Sheet 与侧栏拖拽/窗口操作；0.3.0 叠加 SQLite 历史、Why Slow、WCT、CLI/JSON 与 `.wtrace`。
