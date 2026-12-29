# Changelog

本文件记录 WinTask 的重要变更。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本遵循项目规则：

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。

## [0.4.0] - 2026-12-29（发布准备完成，未签名待授权，ADR-0065）

> 状态：0.4.0 发布准备完成（2026-12-29，未做 EV 代码签名，ADR-0065）；正式发布由 tag `v0.4.0` 触发 Release 工作流重新构建并校验；推送/tag 待单独授权。总 WS ≤80 MB 门禁未达标、0.4-004 人工无障碍验收与 0.4-006 外部哈希信誉查询未完成等按 ADR-0065 与验证记录 §63 如实记录。

### Added / 界面、搜索与设置（2026-12-24 至 2026-12-26）

- **统一行悬停详情卡（0.4-001）**：进程/服务/启动/连接（含连接分组）仅在名称列/名称单元格悬停触发，跟随鼠标并边缘翻转/夹取，180 ms 延迟 + 120 ms 淡入 + 100 ms 淡出；进程卡显示应用名 (exe)+PID/成员数、完整路径折行、用户·状态标记与搜索命中原因（不显示 CPU/内存）；管理卡显示关键字段与完整路径/命令；进程表 `DrawingSurface` 自绘、管理表预构建卡片样式切换，零重建、不改 `State<T>`；离开/滚动/卸载隐藏，支持深浅色中英文。
- **暗色主题与视觉系统（0.4-002/0.4-013/0.4-015，ADR-0039/0041/0042/0044）**：暗色统一为自然光石墨灰五级层 `#1e1e20/#212123/#2b2b2d/#343437/#3d3d40`、文字 `#ededf0/#d4d4d9/#a9a9b1/#85858e`、边框/分隔/悬停/选中/主色同步，顶部 3.5% 漫射高光与柔和阴影，对比度与中性灰层级自动化断言；自绘进程表/图表提示框/托盘与任务栏覆盖层同步；分组行去底色；哑光陶土危险色与底栏权限徽标融入状态栏。
- **性能页 V18、GPU 与数据对齐（0.4-014/0.4-016，ADR-0043/0045）**：资源栏流式缩放与按需滚动、无页面滚动自由缩放；CPU 与全部概览资源统一底部全宽统计块、动态数值 400/`--wt-fg2`、页头型号、悬停实际值提示；逻辑处理器均衡列网格、轮廓编号、实时频率（后台 PDH）与 3 条参考线；内存 WTM 2×3 与组合四段；CPU 速度对齐任务管理器 `_Total` 口径；GPU 2×2 引擎卡片/每卡下拉/多单引擎模式、三张历史图、温度与显存时钟、DirectX/Feature Level、硬件保留显存按 128 MiB 对齐（ADR-0051）；移除硬件详情 Sheet；细节含网络橙蓝竖线、主图刻度、端点留白与增长率、侧栏迷你图贴边/当前值端点、最小窗口 800×520 布局（ADR-0056/0058）等。
- **全局搜索中心（0.4-018，ADR-0049）**：`Ctrl+K` 720 px 两行结果、11 范围芯片、清除按钮、分组/计数/空态/键盘提示；覆盖页面、操作、13 设置分类与 46 设置项、性能资源、全部进程、服务、启动、连接、历史 Top/事件/警告与规则；多词 AND 相关性与 Top-K 有界，后台预热，脱敏显示。
- **管理页与设置**：服务/启动/连接统一列排序（0.4-009）；统一模态框与重做选择列弹窗（0.4-010）；单页滚动设置 13 分类 + scroll-spy（0.4-011）；统一四数据页顶部工具栏与搜索框（0.4-025）；设置更新说明合并、提示框换行、进程树双击折叠（0.4-028/0.4-029）；标题栏版本胶囊更新闭环、托盘悬停卡/右键菜单精简、任务栏图标三态；0.4-021 过时/内部口径文案清理；0.4-027 自动宽度修复。

### Added / 分组、身份与诊断（2026-12-26 至 2026-12-27）

- **统一应用分组规则（0.4-019，ADR-0050）**：身份优先级 Work Unit 归属 > MSIX 包/AUMID > 显式 AUMID > 校验后的进程树 > 规范化完整 exe 路径（+会话）；`PdhWorkUnitSource` 并行源与健康退避、`IsProcessCritical`；`ProcessGroupingModel` 每快照构建并复用投影，组键变化按 `ProcessKey` 迁移展开状态；内部键与显示/详情/复制分离；后续补强单/多宿主 Work Unit、后台单行/系统宿主/无路径确定性唯一键、陈旧模型校验与 O(1) 查组。
- **UWP/打包应用与 Catalog 信任（0.4-017，ADR-0048）**：`ApplicationFrameWindow → 子 CoreWindow PID` 窗口归属与 DWM cloaked 过滤；公开包身份、Manifest/PNG 有界解析；`pkg:`/`aumid:` 分组与包根优先级；共享 Catalog 文件信任校验器（内嵌优先、SHA-256→SHA-1、无效内嵌不降级），更新/IFEO/提权保持 embedded-only。
- **详情诊断重做与分组交互（0.4-020）**：分组行/树节点双击展开/折叠（500 ms 追踪、单击仍选中）；详情拆为只读“文件签名与校验”与“诊断与排障”（只读等待链、需确认的转储/历史观察），移除 UAC 虚拟化入口与含糊文案；隐私“显示敏感信息”开关全链路脱敏。
- **数据与指标修正**：PID 0（System Idle Process）隐藏并排除计数/搜索/历史/CLI/MCP；32 位识别回退 PE 头/CorFlags 与统一徽章（ADR-0060）；GPU 进程显存 `(pid,luid)` 去重与跨适配器求和；蓝牙仅无线电开启显示、已连接设备电量（ADR-0053/0054）；网络页 Wi-Fi 字段/字节速率/IPv6 单行与设备卡显隐（ADR-0055）；GPU 硬件保留显存对齐（ADR-0051）；Latest-Truth 无 barrier 发布与源级新鲜度（ADR-0052）。

### Changed / 稳定、性能、内存与渲染（2026-12-27 至 2026-12-29）

- **历史与交互修复**：历史页 SQLite 读取移出 UI 线程、后台并行查询与 Top 进程两阶段查询（`ix_samples_minute_pid`，ADR-0046）；默认折叠与分区级联折叠（ADR-0047）；窗口未激活/被遮挡时恢复实时采样与渲染刷新；`UIRoot.FrameRequested` 异步 `InvalidateRect` 重绘（切页 542–846→16–33 ms）；统一拖拽缩放约束与最小窗口 800×520（ADR-0056/0058）。
- **全链路深审计与热路径（ADR-0059/0061）**：共享基础快照与叠加列、有界执行器与工作域、历史失败传播/容量清理/schema v2 网络间隔、ETW readiness 与 PID 复用、元数据超时/锁外解析、本地化零复制视图、窗口状态 WinEvent 缓存；进程表增量刷新与值键控渲染缓存、分组模型重绑复用、PDH/ETW/网络去分配、详情逐字段绑定、列表顺序复用。
- **DrawingSurface 图表与默认软件渲染（ADR-0062/0063）**：性能页动态图表迁移到 AwAUI 0.3.25 `DrawingSurface` 自绘（`ChartPlotPainter`/`ChartStyleCache`/增量区域缓存/叶子区域组件），旧 SVG 构建器清理，10 场景 UI 帧耗时 −57%~−75%、分配 −86%~−92%；历史页按需 SVG 恢复迁移前自渲染外观并加 PCHIP 节点平滑与统一数值墨迹；默认软件渲染、保留 `--d3d`；AwAUI 升级至 0.3.25（ADR-0057）与子包治理（ADR-0064）。
- **真实 GUI 内存治理**：页面卸载释放、虚拟化、缓存预算、SQLite PRAGMA 调优（`cache_size=-2048`/`wal_autocheckpoint=512`）、共享快照与列表顺序复用；真实历史库 10 分钟软件 full tour 由约 260–270 MB WS / 247–257 MB 私有降至 162.9 MB WS / 120.0 MB 私有（约 −38% WS / −52% 私有）。
- **NativeAOT 内存优化（AOT-M-01～M-12）**：受控回收策略（`WT_MEMORY_RECLAIM`）、离页释放组件/状态、渐变行缓存预算 4 MB、硬件概览 DXGI 快路径/无电池跳过 SetupAPI/无蓝牙跳过 WinRT、GC 参数维持 `ConserveMemory=5`；最终 idle 60 s WS 144.3–145.7 MB / 私有 99.8–101.6 MB / PrivateWS 84.6–86.0 MB，性能页返回 147.3/101.4/86.0 MB，切页循环 157.7–158.0/111.4/95.6–96.0 MB，全页巡检 181.0/132.9/117.3 MB（未达 P0，AwAUI 保留缓存/LOH）；UI tick P95 0.05–0.07 ms；总 WS ≤80 MB 门禁按用户 2026-12-29 选择保留口径并记录差异接受。
- **默认列表视图与收尾**：进程页默认应用视图 + 统一列表分区；图表数值墨迹与分组收尾（656 测试）、用户 2026-12-26 实机确认 200% DPI/高对比/长提示文本、7 天 soak 无问题与空闲工作集可降至 80 MB 以下（未记录具体数值，最终构建未重跑完整 soak）。
- **依赖**：AwAUI 0.3.11 → 0.3.25（ADR-0057）；TUnit 1.95.10、SQLite 3.55.0、`Microsoft.Data.Sqlite` 11.0.1 保持不变；无新增其他运行时依赖。
- **验证（2026-12-29 发布准备）**：Release 构建 0 警告/0 错误；锁定还原与格式通过；**667/667 测试通过**（Domain 33、Engine 251、Windows 集成 146、UI Headless 214、Architecture 23；0 失败 0 跳过）；`--check-english`、`--self-test` 通过；黄金新基线 `TestResults/golden-20261229-release-0.4.0` **75/75 逐像素一致**（相对上一基线仅标题栏版本标识像素变化）；漏洞审计 17 项目无已知漏洞；AotSmoke 通过；发布候选（构建于 `b2b19ec`）`WinTask.exe` **31,709,184 字节** SHA-256 `78cbf63e32644d70b2944f43692021b358fc8a3a618650c91c3615ccaa1ac4e1`、SBOM 42 组件、`--version` 输出 `WinTask 0.4.0`、`--cli version/performance` 通过；性能探针排序 P95 1.107 ms / 平滑 1.593 ms / 跳转 4.629 ms；性能页 CPU 概览 3.831 ms / 32 核逻辑页 8.388 ms；5 次启动探针首轮 133.9 ms、预热 4 次平均 158.5 ms / P95 179.4 ms（主机并发负载下 windowReady 高于 ≤150 ms 门禁，同源候选早前一轮 120.6/125.4 ms 通过；`mainToReady` 52.7–74.8 ms、UI tick P95 0.05–0.06 ms），15 s soak 冒烟（实际 20.3 s）工作集 73.7→78.6 MB、私有 50.3→53.1 MB、无崩溃；Windows Server 2022/旧版 Win10 兼容：私有工作集计数 EX2 不可用时回退 PDH、Work Unit 计数器不可用时降级空成功、CI 单测串行执行。未验证/待补：Narrator/NVDA/中文 IME 人工验收、0.4-006 外部哈希信誉查询（移至 0.5+）、EV 签名、Win11/管理员 ETW/100–200% DPI/指定基准机、最终构建 7 天 soak 重跑；详见 `docs/wintask-0.4.0-verification.md` §63 与 ADR-0065。

## [0.3.0] - 2026-12-24（未签名正式发布，ADR-0038）

> 状态：0.3.0 已于 2026-12-24 未签名正式发布（ADR-0038）；完整 7 天 soak 未在发布前执行，作为未验证项记录。

### Fixed / 修复（按进程树分组与主程序显示，2026-12-24，ADR-0037）

- **按进程树分组**：默认应用身份树改为按有效父链确定应用树根；系统宿主与 Explorer shell 仍为边界，但树内拥有独立可见窗口的不同 exe 子进程不再拆出（如腾讯电脑管家 `MiniHomePagePro.exe`、ZCode 树内带窗口子进程）；组内存在可见窗口成员即归入“应用”分区；前台同身份树合并、后台树/独立行与折叠键语义保持不变。
- **主程序显示选择**：`TreeGroup.Primary` 在普通用户会话树取树根；Session 0 服务树（如 `QQPCRTP.exe`，标准权限无法读取路径/版本资源）含用户会话成员时按“非空标题 → 距根深度最小 → 与树根 exe 名最长公共前缀 → 标题更短 → PID 更小”选主程序（`QQPCTray.exe → 腾讯电脑管家`）；组标题/路径/图标/状态使用 `Primary`，搜索命中主程序显示整组；腾讯电脑管家组显示 `腾讯电脑管家 (5) QQPCTray.exe`，子进程行保持自身角色。原始树根/组键/规则与命令语义不变。
- **验证**：Domain 20/20、Engine 96/96、Windows 集成 44/44、UI Headless 77/77（合计 **237/237**）；更新 `App_identity_tree_groups_application_tree_and_excludes_only_system_and_shell_hosts`（`childapp.exe` 并入 ZCode，4 成员/CPU 15/内存 240），新增 `Service_tree_includes_windowed_child_and_uses_user_facing_main_process_name` 与 Headless `Service_tree_group_shows_friendly_main_process_name_and_includes_windowed_children`（断言 `腾讯电脑管家 (QQPCTray.exe) 分组，5 个进程`、`MiniHomePagePro` 归属 QQ 组）；`--check-english` 2,145 条、42/42 黄金截图逐像素一致、格式/漏洞审计通过；AOT `WinTask.exe` **27,035,136 字节**（无旁置 `e_sqlite3.dll`），AotSmoke 与 AOT CLI 冒烟通过。

### Fixed / 修复（主程序应用名与分组标题，2026-12-24，ADR-0036）

- **主程序应用名**：`ProcessFriendlyName.Clean` 不再丢弃与可执行文件 stem 同名的 `FileDescription`/`ProductName`（`ZCode.exe → ZCode`、`magpie.exe → magpie`），无版本资源程序仍回退原始 exe 名。
- **组标题取主程序**：`ProcessRow`/`ProcessColumns` 追加尾部可选 `ApplicationName`（不含子进程角色）并接入指标列、元数据合并、搜索与 type-ahead；应用身份树与旧 `ExecutableName` 分组标题/路径优先取根/主进程 `ApplicationName > DisplayName`，根元数据暂缺时仅从同可执行文件身份成员补全，最终回退主程序文件基名（`ZCode`、`magpie`），不再采用 `页面渲染器`、`Bun` 等子进程角色或子 exe 描述；搜索仅命中子进程时标题仍取根身份；子进程行保留各自角色显示。原始 `Name`/`GroupName`/`GroupKey`、规则、命令与连接页逻辑不变。
- **验证**：Domain 20/20、Engine 95/95、Windows 集成 44/44、UI Headless 76/76（合计 **235/235**）；新增 `File_description_matching_executable_stem_keeps_main_application_name`、`Group_titles_use_main_application_name_not_child_roles`、`Group_headers_use_main_program_name_instead_of_child_descriptions`；真实解析器探测 `ZCode.exe → ZCode`、`magpie.exe → magpie`、`magpie-bun.exe → Bun`；`--check-english` 2,145 条、42/42 黄金截图逐像素一致、Release 0 警告、格式/漏洞审计通过；AOT `WinTask.exe` **27,023,360 字节**（无旁置 `e_sqlite3.dll`），AotSmoke 与 AOT CLI 冒烟通过。

### Changed / 优化（仅状态栏过期提示与 32 位进程标识，2026-12-24，ADR-0035）

- **过期提示收敛**：按用户要求移除进程页“数据已过期 · 显示上次成功采样，等待采样恢复”横幅、`ProcessTable.DataStale` 属性/比较/传递与行文本置灰，移除 `.wt-stale-banner` 样式与未使用翻译词条；保留 `AppModel.DataStale` 与 `ShellPage` 定时刷新，仅在底部状态栏未暂停且超过 `max(2×interval, 2.5 s)` 时显示警示色 `数据过期` 与 `最后更新`，新快照/暂停自动恢复 `实时`/`已暂停`。
- **32 位进程标识**：后台 `ProcessFlagProbe` 复用已校验创建时间的进程句柄调用 `IsWow64Process2`（`IMAGE_FILE_MACHINE_I386=0x014c` / `ARMNT=0x01c4` 视为 32 位），经 `ProcessFlagState`/`RawProcessSample.Is32Bit`/`ProcessFlags.Is32Bit`/`ProcessRow.Is32Bit` 贯通；进程表名称列在主标题后绘制紧凑 `32 位`（英文 `32-bit`）圆角徽章并预留宽度，分组仅当全部成员为 32 位时标记，无障碍标签与详情头部徽章同步；不可打开句柄/查询失败视为未知不标，不冒充 64 位。
- **黄金截图测试修正**：`GoldenShots` 为 `AppRuntime` 设置与采样器一致的 `TimeProvider`，修正状态栏新鲜度显示；本地基线重建后 42/42 逐像素一致。
- **验证**：AOT `WinTask.exe` **27,019,776 字节**（无旁置 `e_sqlite3.dll`）；分项目 **232/232 测试通过**（Domain 19、Engine 94、Windows 集成 44、UI Headless 75；新增 `SysWOW64\ping.exe`/`System32\ping.exe` 32 位检测集成测试、Headless 仅状态栏过期测试与详情 32 位徽章断言）；`--check-english` 2,145 条通过；Release 0 警告、格式与漏洞审计通过；`WinTask.AotSmoke` 与 AOT CLI 冒烟通过。

### Added / 优化（进程友好名称、浏览器子进程角色与连接页应用图标，2026-12-24，ADR-0034）

- **友好名称（ADR-0034）**：新增 `ProcessFriendlyName` 纯解析器，优先显示本地化 `FileDescription` / `ProductName`（如 `Windows 资源管理器`、`Windows PowerShell`、`桌面窗口管理器`、`截图工具`、`腾讯电脑管家-实时防护服务`）；`svchost.exe` 通过 15 s TTL 的 SCM PID→服务显示名轻量索引显示 `服务主机: <服务名>`；Chromium/Electron 子进程按 `--type`、`--extension-process`、`--service-worker`、`--utility-sub-type` 显示中文/英文角色（页面渲染器、GPU 进程、网络服务、存储服务、音频服务、数据解码服务、扩展进程、服务工作进程等）；浏览器主进程保留应用名；原始 exe 名保留在数据/规则/命令中。
- **元数据与标准权限回退**：`ProcessMetadata` 增加 `FileDescription`/`ProductName`/`DisplayName`/`ApplicationName`；版本资源按路径缓存；`IProcessMetadataResolver` 增加带 `processName` 重载，`OpenProcess` 被拒绝时对服务主机/系统目录同名系统 exe 回退版本资源与路径，标准权限下 svchost/dwm 等也可显示友好名与真实图标路径。
- **进程表/详情/搜索**：`ProcessRow`/`ProcessColumns` 追加可选 `DisplayName`；分组标题/聚合/单应用平铺行继承友好名与路径（exe 身份/GroupKey 不变）；名称单元格显示“友好名 + muted exe + 归属原因”，分组标题显示“友好名 (N) exe”；无障碍标签、详情 Sheet（含 `可执行文件` 行）、复制 TSV/详情文本、名称排序与 type-ahead 同步支持友好名。
- **连接页**：`ConnectionInfo` 追加 `ProcessDisplayName`/`ProcessApplicationName`，`LoadConnectionsAsync` 用预取元数据丰富路径/名称；进程列显示应用名 + `exe · 路径` 副标题，详情显示应用名/进程角色/可执行文件；按“路径 + 应用名”分组并显示分组图标，避免同一 svchost 不同服务混组。
- **图标链路**：`ProcessIconCache` 记录尝试路径，无路径失败在元数据回填路径后自动重试；分组聚合携带根路径，连接列表/分组/详情均解析真实应用图标；图标路径缓存扩至 160；保留 PE 图标提取与 shell 图标回退、字形兜底。
- **验证**：AOT `WinTask.exe` **27,018,240 字节**（无旁置 `e_sqlite3.dll`）；分项目 **231/231 测试通过**（Domain 19、Engine 94、Windows 集成 43、UI Headless 75）；新增 Domain 名称解析测试、Engine 分组/连接名称测试、集成真实 explorer/svchost 本地化描述与服务主机测试、Headless 图标路径重试与端到端名称/连接测试；`--check-english` 2,145 条通过；42/42 黄金截图逐像素一致；Release 0 警告、格式与漏洞审计通过；AotSmoke 与 AOT CLI 冒烟通过。

### Fixed / 优化（数据可靠性加固：P0–P2 审计缺陷完整修复，2026-12-23，ADR-0033）

- **P0 GPU 预热伪 0% / PDH 就绪**：`PdhGpuSource` 要求至少两次成功 PDH 收集且 Engine 计数器读到有效样本（`CStatus == 0` 有限值）才置 `IsReady=true`；预热/计数器缺失返回 `IsReady=false` 与空进程映射，`ProcessMetricsTracker` 保持 GPU 利用率为 N/A（不把空映射写成 0%）；CLI `performance` 两拍后最多等待 3 秒直到磁盘活动率与 GPU 利用率就绪，超时保留 N/A。实测 AOT CLI 返回真实 GPU 利用率/磁盘活动率，首拍集成断言 `IsReady=false`。
- **P1 真实进程标志**：新增 `ProcessFlagCache`/`ProcessFlagProbe`（有界队列 1024、后台单任务、可见 TTL 2.5 s / 普通 8 s、失败 15 s 退避、缓存上限 2048），NT 快照热路径只读缓存；校验创建时间防 PID 复用；受保护经 `ProcessProtectionLevelInfo(7)`，效率模式经 `GetProcessInformation(ProcessPowerThrottling=4)` 并在 Windows 10 回退 `NtQueryInformationProcess(ProcessPowerThrottlingState=77)`；命令成功后乐观回读、TTL 后后台校正；无响应在既有 `EnumWindows` 中调用 `IsHungAppWindow`；状态优先级 `已挂起 > 无响应 > 效率模式 > 正在运行`，状态列/详情/右键勾选同步真实标志。实测 AOT CLI 识别到真实效率模式进程，集成测试验证 ping 子进程效率模式开关回读。
- **P1 元数据有界后台预取**：`ProcessMetadataService.RequestPrefetch` 在每拍列构建后入队（上限 512、去重、可见窗口/CPU≥1% 热行优先、失败 30 s 退避），后台解析后下一拍快照填充 Path/CommandLine/UserName/UserSid/Publisher/Signature；`Grouping.NameFor`/`IsWindowsProcess` 使用真实路径，修正 Windows 进程分组偏差；`WindowsProcessMetadataResolver` 按路径缓存发布者/签名（上限 256）并移除每进程 `EnumWindows`（窗口状态由 NT 快照提供）。
- **P2 Stale 状态接入**：`AppModel` 用 `MetricFormulas.IsStale(now, timestamp, interval)` 驱动 `UiState.DataStale`，`ShellPage` 定时器调用 `TickFreshness`（无新快照也能标记，暂停不计过期）；状态栏警示色 `数据过期` + `最后更新`，进程页“数据已过期 · 显示上次成功采样，等待采样恢复”横幅，`ProcessTable.DataStale` 行文本置灰；新快照到达自动清除。
- **P2 每进程 I/O 口径补齐**：新增其他 I/O 与读/写/其他 IOPS 计算及 `ProcessRow`/`ProcessColumns` 可选字段；默认“磁盘”列/热图/电源保持读+写吞吐（与任务管理器常见对照口径一致，文档说明其未公开精确公式）；详情 Sheet 与复制详情显示读/写/其他、总 I/O（读 + 写 + 其他）与三项 IOPS；同步 `docs/wintask-metrics-spec.md` §3.1。
- **验证**：AOT `WinTask.exe` **26,961,920 字节**（无旁置 `e_sqlite3.dll`）；分项目 **221/221 测试通过**（Domain 15、Engine 92、Windows 集成 41、UI Headless 73），新增覆盖 PDH 首拍不就绪、真实效率模式/保护标志、元数据预取、Stale 状态栏/横幅/恢复、其他 I/O/IOPS/无响应状态；`--check-english` 2,143 条通过；42/42 黄金截图逐像素一致；Release 0 警告、格式与漏洞审计通过；AotSmoke 与 AOT CLI 冒烟通过。

### Added / 优化（应用视图分组口径与分区策略，2026-12-23）

- **应用分组（ADR-0032）**：默认改为“应用身份 + 进程树”聚合（可见窗口非系统宿主作为应用入口并按身份合并；沿有效父子链归入同身份/异身份后代；系统宿主、拥有独立可见窗口的其他应用、Explorer 启动边界不合并；剩余非系统进程树 ≥2 成员形成后台应用组）；保留“按可执行文件名”可选口径；组汇总仅累加有效数值、电源取组内最高档、成员按当前排序稳定排列；展开成员显示归属原因（主窗口/后台主进程/同一可执行文件/子进程树），详情 Sheet、无障碍标签、分组右键复制 TSV（新增“归属原因”列）同步，折叠组仍可获取完整成员执行操作。
- **分区与设置**：设置页新增“进程”分类（13 分类），可选择“应用身份 + 进程树（推荐）/ 按可执行文件名”与“应用 / 后台 / Windows 分区 / 统一列表（不分区）”；统一列表只去掉分区标题、不强行合并不相关进程（系统宿主与独立后台仍独立行）；设置即时生效并持久化，非法值归一化回默认。
- **设计说明**：两种策略对应“应用身份 + 进程树 × 分区/统一列表”，拆为正交两项配置以便自由组合并兼容旧口径；已记录限制（同 basename 不同路径可能合并、系统宿主为显式名单、CPU/GPU 跨进程求和为近似、电源档位取最高不求和）。
- **实测与验证**：AOT `WinTask.exe` **26,914,816 字节**；分项目 **216/216 测试通过**（Domain 15、Engine 89 含新增 `ProcessGroupingTests` 7 项与设置测试、Windows 集成 40、UI Headless 72 含新增设置切换/归属原因测试）；`dotnet test --solution ... --max-parallel-test-modules 1` 汇总 215/216（既有自转储测试偶发失败，单独/分项目集成 40/40 通过，与本改动无关）；Release 0 警告、格式/英文扫描/漏洞审计通过、42/42 黄金截图逐像素一致、AotSmoke 与 AOT CLI 冒烟通过。

### Added / 优化（清理策略配置、启动更新检查与更新流程加固，2026-12-23）

- **清理策略配置（ADR-0030）**：设置页新增“清理”分类，可配置清理时机（启动时（推荐）/退出时/启动与退出时/定时清理/仅手动）、残留判定时间（10 分钟/1 小时/24 小时/7 天）、定时清理间隔（1/6/24 小时）、清理旧版 SQLite 原生库开关，并提供“立即清理”与清理逻辑说明；启动清理改为窗口就绪后约 1.5 s 在后台线程执行（不阻塞启动），退出/定时/手动清理均在后台/退出路径执行；`LocalDataCleanup` 加锁串行化并保持严格白名单（仅精确临时文件名与仅含自有文件的旧哈希目录）。
- **启动更新检查（ADR-0031）**：设置页新增“更新”分类；默认启动后延迟 15 秒（可选 5/15/30/60 秒）在后台查询 GitHub Releases 最新稳定版本，发现新版本弹出全局提醒浮层，可选择“下载并更新”或“取消”（取消记住版本，同一版本下次启动不再自动提醒，仍可手动检查）；下载显示进度条与百分比并支持取消；校验完成后提示“重启并更新”或“稍后”；启动检查失败保持静默；仅访问 GitHub Releases，不发送遥测或设备标识，可在设置关闭。
- **更新流程加固**：移除新版本启动时提前删除 `WinTask.exe.old`（保留回滚备份直到健康检查通过）；更新器等待父进程退出 15 秒后校验哈希/签名，任何早期或替换失败自动重启旧版本；启动新版本后 5 秒健康窗口（存活或 ExitCode 0 视为成功并删除 `.old`，否则回滚并重启旧版）；下载前校验 `Version`/`TagName` 稳定 SemVer 一致与资产 URL tag 归属。
- **实测**：AOT `WinTask.exe` **26,742,784 字节**；全新 `%LOCALAPPDATA%` 实测默认启动清理在后台清理 1 个过期临时文件（窗口就绪后约 1.6 s，`mainToReadyMs=50–90 ms`），仅手动保持文件不自动删除，退出时策略在退出前清理；真实 `--updater` 自替换端到端 `updater_exit=0`、目标哈希一致、`.old`/包清理、新进程正常响应。
- **验证**：Release 0 警告、**207/207 测试通过**（Domain 15、Engine 81、Windows 集成 40、UI Headless 71；`--max-parallel-test-modules 1`）、格式/英文扫描/漏洞审计通过、42/42 黄金截图逐像素一致、AotSmoke 与 CLI 冒烟通过。

### Fixed（NativeAOT 单文件内嵌 SQLite 原生库，2026-12-23）

- **问题修复**：0.3.0 引入 SQLite 后，NativeAOT 发布目录额外生成 `e_sqlite3.dll`，仅复制 `WinTask.exe` 运行历史功能报 `TypeInitializationException`，破坏单文件交付承诺；NativeAOT 不支持 `IncludeNativeLibrariesForSelfExtract`（仅 CoreCLR 单文件打包器支持）。
- **改动**：`WinTask.Storage` 构建时内嵌当前 RID 的 `e_sqlite3.dll` 资源；新增 `SqliteNativeLoader` 在打开历史库前优先使用开发/测试旁置原生库，单文件运行时校验 SHA-256 后释放到 `%LOCALAPPDATA%\WinTask\native\<sha256>\e_sqlite3.dll` 并用 `NativeLibrary.Load` 预加载，损坏文件自动重写，加载失败返回结构化错误并降级；`WinTask.Desktop` 的 AOT 发布目标移除旁置 `e_sqlite3.dll`；新增 `LocalDataCleanup` 启动清理（严格白名单）：只删除超过 1 小时的 `settings.json.tmp-<32 位小写十六进制 GUID>` / `rules.json.tmp-<guid>`、`e_sqlite3.dll.<guid>.tmp` 与仅含自有文件的旧 64 位十六进制哈希目录（跳过重解析点、子目录/额外文件时整体不删，占用/失败忽略，清理计数仅写入本地日志）（ADR-0029）。新增 Storage 回归测试断言内嵌 PE 原生库资源与启动清理行为（含近似文件名与含额外文件目录保留）。
- **实测**：仅复制 `WinTask.exe` 到临时目录、全新 `%LOCALAPPDATA%`，`--cli history` 返回 `ok:true` 且释放 DLL 哈希与 SQLite 3.55.0 一致；破坏释放文件后可自动恢复；`--software` 启动探针可正常创建 `history.sqlite`；预置合法旧临时文件/旧哈希目录/含额外文件旧目录/近似文件名后启动清理计数为 3 个临时文件与 1 个旧目录，近期文件、用户文件与近似文件名全部保留。AOT `WinTask.exe` **26,633,728 字节**（原 24,573,952，+约 2.0 MB）；预热轮启动工作集 63.9 MB / 私有 34.6 MB、热启动约 105–109 ms，与 ADR-0028 基线一致。
- **验证**：Release 0 警告、203/203 测试通过（Engine 80，含新增测试；使用 `--max-parallel-test-modules 1`）、格式/英文扫描/漏洞审计通过、42/42 黄金截图逐像素一致、AotSmoke 与 CLI 冒烟通过。

### Fixed / 性能（标签切换与管理表内存优化，2026-12-23）

- **根因**：页面卸载后 `ScrollController._element` 仍持有旧滚动元素，`ShellPage` 字段又长期持有页面组件，导致服务/启动/连接/关于页的整棵元素树无法回收；管理表全量 DOM 渲染且每秒随快照重建；`ShellPage` 顶层读取快照导致壳层/工具栏每拍重建；GC 提交堆高水位持续抬升。
- **优化**：页面卸载释放滚动控制器引用并恢复滚动偏移；新增 `ManagementVirtualizer` 虚拟化服务/启动/连接表（可见行 + 6 行 overscan + spacer，保持滚动范围）；拆分 `StatusBarView`/`DetailSheetHost`/`ProcessToolbarView` 避免壳层每拍重建；页面切换后 2.2 s 去抖收缩 + 活跃期每累计 28 MB 分配触发 `TrimMemory + aggressive GC`；`LeakDetector` 样本窗口按需增长并复用集合。新增 Headless 虚拟化滚动回归测试（ADR-0028）。
- **实测**：启动工作集软件 62.7–68.3 MB（原 105–107 MB）、D3D11 90.6–91.6 MB（原 128–130 MB）；全标签巡检峰值 91.3 MB 工作集 / 56.1 MB 私有（原 225.7 MB / 218.1 MB），`gcLive` 47.4→14.9 MB，`shapeCache` 1024→24，图标条目 356→72；空闲 40 s 62.9→76.1 MB（原 112.8→129.8 MB）。热启动平均 111.5 ms（软件）/116.9 ms（D3D11），均 ≤150 ms 门禁。
- **验证**：Release 0 警告、201/201 测试通过（Headless 68）、格式/英文扫描/漏洞审计通过、42/42 黄金截图逐像素一致、NativeAOT 24,573,952 字节、AotSmoke 与 CLI 冒烟通过。

### Changed（依赖升级与全局性能优化，2026-12-23）

- **依赖升级**：AwAUI 0.3.8 → **0.3.11**（ADR-0027，全子包与锁文件同步）、TUnit 1.95.9 → **1.95.10**、原生 SQLite 3.53.4 → **3.55.0**（`WinTask.Storage` 显式引用）；`Microsoft.Data.Sqlite` 11.0.1 与 `SQLitePCLRaw` 3.0.5 保持最新；漏洞审计无已知漏洞。测试期传递包 ApplicationInsights/DiaSymReader 受 TUnit/Microsoft.Testing.Platform 2.5.3 约束未跨主版本覆盖，已在 ADR-0027 记录。
- **采样与启动延迟**：GPU/磁盘 PDH 首次注册异步化（首拍不阻塞，N/A 不伪造 0，后台就绪后自动恢复）；独立源并行读取与同步快路径；进程快照查询/解析统一固定在同一个 `fixed` 作用域修复潜在 GC 指针悬空；快照事件驱动 UI 刷新替代最多 200 ms 轮询。首采样从约 595 ms/62–71 ms 降至约 39 ms，稳态约 4.4 ms，快照 P95 从约 550 ms 降至约 17 ms；UI tick P95 约 0.05–0.07 ms。
- **UI/绘制/分配优化**：视图行与可见列缓存、顺序映射惰性化与值类型键；隐藏列幽灵/提示节点精简；热列最大值与单元格文本缓存；元数据快照缓存；跟踪器/网络/性能历史集合复用；`MetricFormatter` 改用 `string.Create` 单次格式化；源健康快照固定规范顺序消除并行采样顺序抖动；新增 GPU 未就绪不伪造 0 的 Engine 回归测试。
- **验证**：Release 构建 0 警告、200/200 测试通过（Domain 15、Engine 78、Windows 集成 40、UI Headless 67）、格式检查通过、`--check-english` 通过、42/42 黄金截图逐像素一致、NativeAOT 24,548,864 字节、AotSmoke 与 CLI 进程/性能冒烟通过；软件渲染热启动平均约 108.0 ms（P95 113.0 ms）、D3D11 约 103.3 ms（P95 103.6 ms），空闲工作集约 106–107 MB（软件）/129–130 MB（D3D11）。空闲工作集绝对值未降低（+1–2 MB 波动），仍主要受 AwAUI/字体栈与运行时私有提交约束。

### Added（0.3.0）

- **历史黑匣子**：`Microsoft.Data.Sqlite` 11.0.1（ADR-0025）单库 WAL（`frames`/`process_samples`/`process_samples_minute`/`process_lifecycle`/`events`/`meta`），单写线程 + 有界队列 + 预编译批量事务；10 分钟 1 秒热层内存环（600 帧 × Top 40）与 5 秒温层（Top 20/40/全部，可加观察名单）；默认保留 7 天、可配 14/30 天与 2 GB 上限，超过 7 天按分钟聚合（CPU/GPU 均值与极值、内存/磁盘/网络/电池、每分钟 Top 20 进程）；生命周期采用 ETW Kernel-Process（管理员可用时）与快照差分合并，命令行脱敏；阈值事件（CPU 高/内存压力/磁盘慢/GPU 高/采样空档）带持续时间和冷却去抖。
- **历史页与 `.wtrace`**：1 小时/24 小时/7 天范围、5 张 KPI 卡（平均/峰值/最低 + sparkline）、指标切换与上一时段对比、事件时间线、Top 进程（趋势 sparkline、CPU 变化箭头、峰值/内存/网络缺失 `—` 说明）、诊断建议卡、回放与关闭、右键菜单（查看详情/复制/观察/导出/删除进程历史），`.wtrace` ZIP（manifest + SQLite + 版本 + SHA-256，默认脱敏）导出与只读导入；历史设置分类（启用、保留、Top 范围、聚合、事件、泄漏提示、MCP、观察列表、立即清理、清除全部）。
- **Why Slow 诊断**：确定性本地规则引擎（单轮 20 ms 预算、超时标部分结果）覆盖 CPU 饱和（区分短时/持续）、内存压力、磁盘慢（延迟/队列/吞吐与 System 元数据 I/O 说明）、GPU/NPU 瓶颈（最忙引擎与类型）、等待链挂起、泄漏提示、网络带宽；`DiagnosisStrip` 最多 3 卡、证据可点击跳转、可关闭，进程页与历史页展示。
- **WCT / 签名 / 高级诊断**：`OpenThreadWaitChainSession`/`GetThreadWaitChain` 结构化节点与超时/权限错误，进程详情展示等待链树并可点击节点跳转；WinVerifyTrust 签名状态/签名者与 SHA-256 哈希按需读取；进程转储（MiniDumpWriteDump，确认路径、不自动重试）与 UAC 文件虚拟化查询/切换（确认与回退）；泄漏提示忽略/恢复；基础持久规则（按名称/路径通配设置优先级/效率模式，CRUD/启停/导入导出/启动应用/计数/回滚）；启动页登录后 0–120 秒启动影响（高/中/低/— 与证据）。
- **只读 CLI / 导出 / MCP**：`WinTask.exe --cli processes|performance|services|startup|history|diagnosis|export`，稳定 `schemaVersion=1` JSON 信封与退出码，默认脱敏；CSV/JSON/`.wtrace` 流式导出与覆盖确认；MCP 只读同用户命名管道（默认关闭，白名单工具，请求大小/超时/范围上限与显式拒绝）。
- **界面调整**：性能页侧栏资源卡拖拽增加跟手抬升/缩放、相邻卡片让位与落位 FLIP 过渡（尊重减少动效）；资源卡悬停底色加深、选中浅蓝变浅；历史页启用并移除 0.3.0 占位标记；托盘悬停改为唯一统一状态卡片（品牌标题 + 实时/已暂停/数据过期状态、CPU/内存/进程三行与进度条、详情与底部提示），移除系统原生提示以避免双显示；进程表拖拽表头时表头与列表内容实时预览列顺序（兄弟表头平滑让位、按 Esc 取消恢复），松手才提交并持久化，修复隐藏列存在时拖放落点偏移；进程表与服务/启动/连接列表的列宽拖拽改为实时跟手预览并自动适配视口，去掉横向滚动条、表头与内容共用列宽模板、松手持久化宽度并支持双击复位；警告/错误等提示统一为底部居中长条横幅（带图标、自动隐藏）；进程页诊断警告改为全宽横幅（严重度色条/徽章、标题+置信度+摘要、证据胶囊与操作/关闭按钮，纵向堆叠而非并排方块）；性能页资源卡拖拽改用 `VisualProps` 纯合成纵向跟手、不做横向位移，跨 1 秒快照刷新保持拖拽状态与指针捕获，松手落位后自动清理位移/背景/阴影恢复正常显示；导出/导入 `.wtrace` 成功横幅提供“打开所在文件夹”按钮（定位文件并自动关闭横幅）；历史页卡片统一网格：KPI 等高、趋势/时间线与 Top 进程/诊断侧栏共用 340 px 右列、行高对齐、卡片内部滚动；所有开关恢复 Shadcn 默认 36×20 胶囊圆角与 16 px 滑块；修复详情 Sheet 异步加载的签名/等待链/UAC 虚拟化状态不刷新（`DetailSheetPanel` 补齐 props adopt）。全局 UI 收口：主卡片去除投影改用低调边框/背景层次，性能页侧栏与主区共用背景并保留细分隔线；进程表头换位改为 `VisualProps` 纯合成跟手 + 150 ms 无过冲让位 + 跨刷新恢复 + 落位收敛与样式清理；服务图标增加 `SHGetFileInfoW` 系统图标回退与非字母 Server 兜底图标；进程行更多按钮重绘为 24×24 圆角图标按钮；诊断横幅全宽堆叠、按钮横向平铺，头部增加“显示横幅”开关与“历史警告”跳转；新增 `设置 → 提醒`（诊断横幅/警告 Toast 开关、清空历史）与有界本地历史警告（诊断+警告/错误 Toast，50 条，支持跳转证据）；进程页诊断横幅精简为最多 3 条单行全宽横幅（严重度徽章/标题/单行摘要/关键跳转按钮/关闭，移除置信度与次级详情行），超过 3 条切换为最多 10 个单行标题紧凑块 + `⋯` 更多入口（点击打开提醒中心查看全部报警）；关闭诊断横幅与警告/错误 Toast 会同步关闭 `设置 → 提醒` 的对应开关（诊断横幅全局关闭、警告/错误 Toast 停用），重新开启即统一恢复；历史页 Top 进程与历史警告卡片统一 460 px 高度并内部滚动，历史警告支持悬停 tip 显示完整内容，事件时间线点击回放会同步图表回放标记、高亮当前事件并切换 Top 进程为回放时刻数据，修复回放卡被压缩错位，暗色模式历史滚动条统一细滚动条样式；AwAUI 升级至 **0.3.8**（ADR-0026，全子包与锁文件同步，无破坏性适配；0.3.9 暂未发布到 NuGet）。
- **体验补强（2026-12-23 第四轮）**：历史页 `.wtrace` 导入后自动切换查看只读副本（只读 SQLite，无 `-wal`/`-shm` 写入；标题显示“导入副本 · 只读”与数据时间），新增“返回实时历史/追踪最新”按钮与来源徽章（本机历史 · 实时/回放中），导入副本下管理本机历史的清空/删除/保留动作给出只读提示；更新流程支持 `0.3.0-dev` 比较稳定版、关于页下载进度条与百分比文本、SHA-256/Authenticode 校验后显示“重启并更新”、更新器替换旧版并在新版启动存活后删除 `.old`（启动兜底清理）；设置页修复经典菜单层级与高度（不再被内容/遮罩遮挡）、减少动效关闭 CSS 过渡与拖拽落位动画、强调色贯穿 CSS token 与进程表调色板、桌面/任务栏监控为真实 GDI 悬浮卡片与紧凑监控条、MCP 设置即时启停；托盘右键菜单改为与悬停卡片统一视觉的自绘 GDI 卡片（品牌头、圆角、悬停/危险态、Esc/方向键/Enter），托盘恢复最小化窗口状态。
- **视觉交互细节（2026-12-23 第五轮）**：历史页底栏默认高度提升到 820 px，Top 进程完整显示 20 行且右侧历史警告同高；历史警告行增加自定义浮动 tip（仅标题+完整摘要纯文本，无按钮/跳转信息，自动夹取位置）；关于页 Hero 图标改为矢量 SVG 品牌标并移除位图白边/阴影；设置页左侧导航改用与内容同色系的低反差表面、细分隔线与柔和激活态；进程列表表头加高到 42 px、字号加大、加底部边框并采用浅灰表头背景与配套悬停色；黄金截图重建核对。
- **交互与动效统一（2026-12-23 第六轮）**：历史警告悬浮提示改为卡片左侧纯文字气泡（标题+完整摘要，无按钮/跳转信息，不遮挡列表）；进程列拖动支持表头/整列跟随指针、越界跟踪与松手落位，取消恢复；重写列宽拖动算法使所有列按指针方向自然增宽/收窄且 Name 列不突变塌缩，修复连续拖动误触双击自适应；应用/后台分组标题行去掉深色横行，改为无填充 + 细分隔线的轻量分组标题；统一全局动效 token（120/160/180 ms 与两种缓动），主要控件与重排动画统一风格，菜单/Toast/数据刷新保持即时；减少动效开关同时归零 CSS token 并跳过代码落位动画。
- **表头与气泡收口（2026-12-23 第七轮）**：进程表头加高到 54 px 并采用 Windows 任务管理器式两行布局（汇总值在上、列标题与排序箭头在下，列间细竖线），底部只留一条浅色边框并去掉分组标题行顶线避免重叠加深；点击列边界不再误触排序、拖动后的点击抑制自动释放；历史警告气泡宽度独立设为 320 px 并修复长文本溢出，鼠标移出警告行即自动隐藏。
- **全列交互与动效统一（2026-12-23 第八轮）**：进程列表所有列（含名称列）均可点击表头排序、拖动表头换位、拖动边界调整宽度，修复根指针捕获后点击表头不排序的问题；新增无边框窗口任务栏点击切换（活动时最小化、最小化时恢复、后台时激活）；统一页面切换与弹层入场动效并保留“减少动效”总开关（关闭所有关键帧/过渡/代码落位动画），菜单/Toast/数据刷新保持即时。
- **列宽方向与表头收敛（2026-12-23 第九轮）**：修正列宽拖动方向——拖动列右边界时左边界固定、右边界跟随指针，右侧列吸收/让位，松开后显式列宽精确恢复不再回弹；恢复表头/边界指针捕获目标并保留表根兜底，列管理列表按当前列顺序展示；表头字体改为较轻的 500/600 字重与柔和灰阶 token，避免过粗过深。
- **关于页链接与菜单勾选（2026-12-23 第十轮）**：关于页 GitHub 仓库地址改为右侧对齐的链接胶囊并约束最大宽度/单行省略，修复偏移与越界；经典菜单勾选标记从 Unicode 文本改为 Lucide 矢量勾选图标并统一占位宽度。
- **设计系统统一审查（2026-12-23 第十一轮）**：基于 42 张黄金截图全局审视并统一视觉规范——服务/启动/连接/历史表头统一浅灰表头带、细分隔线与 500 字重；浮层阴影/遮罩/抬升/控件焦点环沉淀为浅深色 token；对话框 10 px、卡片 8 px、内层磁贴 6 px、控件 6 px 圆角收敛；移除关于页按钮 25/26 px 高度特例并统一标题/数字字重；补齐交互控件统一 `:focus-visible` 与输入焦点环过渡。
- **关于页链接胶囊（2026-12-23）**：GitHub 地址胶囊默认背景与所在卡片统一为 `--wt-surface` 且无可见边框，仅在鼠标悬停时显示主色浅底反馈。

- **全项目中英文界面审计（2026-12-23）**：逐项扫描 UI/引擎/Windows/存储/桌面中所有用户可见中文，`en.txt` 扩充至 2,065 条并清理重复/过时项；新增语境限定翻译修复“启动/应用/进程/禁用”等同词多义误译，移除泛化模板改为片段组合翻译，补齐历史/诊断/确认/规则/详情诊断/剪贴板/托盘监控/更新/错误与 CLI 输出英文；英文布局适配设置导航与对话框宽度、服务/启动/连接列宽与表格省略号、详情统计换行；CLI 新增 `--lang zh|en|system`，MCP 工具描述改英文；扩展 `--check-english` 覆盖历史导入/回放/诊断/警告/规则/确认等状态并新增英文剪贴板 Headless 测试。
## [0.2.0] - 2026-12-23（未签名正式发布，ADR-0024）

### Added

- **采样与列表体验对齐 Windows 任务管理器**：前台采样增加 **0.5 秒**选项（设置/应用菜单/经典菜单/工具条循环切换，重启保留）；进程内存统一以 **MB 1 位小数 + 千位分隔**显示（如 `1,546.2 MB`）；应用视图改为“应用 / 后台进程 / Windows 进程”分区，多进程应用折叠显示 `(N)` 与合计、单进程应用平铺、后台/Windows 进程不再按 exe 合并，搜索自动展开匹配分组；支持列表字母/数字键 type-ahead 定位选中（连续输入前缀、重复字母循环、自动滚动到可见区）。
- **移除覆盖搜索框的选中操作条**：工具栏与搜索框始终可见；多选批量动作进入 Win11 风格右键菜单（结束任务/效率模式/暂停恢复/优先级/复制/取消选择），状态栏保留已选数量；进程右键菜单重构为无标题头圆角分组菜单，新增“窗口操作”子菜单与高级操作入口。
- **服务页（0.2.0）**：SCM 服务枚举（名称/PID/状态/启动类型/保护/描述/组/登录身份/路径/依赖与被依赖），10 s 自动/手动刷新，搜索与状态筛选，启动/停止/重启/暂停/恢复（受保护服务风险确认、权限不足引导管理员重启），启动类型修改，删除服务（二次确认、受保护/自身硬拒绝），转到进程，svchost 详情显示承载服务，复制名称/信息/详情。
- **启动项页（0.2.0）**：HKCU/HKLM Run（32/64 位视图）、用户/所有用户启动文件夹（内置 `.lnk` 解析）、应用包启动任务、非 Microsoft 计划任务（登录/开机触发器）枚举；6 列展示、状态/位置筛选、行内开关与批量启用/禁用（禁用确认）、删除（注册表值/移到回收站/计划任务；应用包仅禁用）、失效项标注、发布者/签名本地读取、详情 Sheet；启动影响显示“未评估”。
- **连接页（0.2.0）**：IP Helper 枚举 IPv4/IPv6 TCP/UDP 端点并按 PID 归属，8 列 + `v6` 标记，2 s 自动/手动刷新，搜索与协议/状态筛选，隐藏系统连接开关，列表/按应用分组（分组与折叠持久化），断开 IPv4 TCP（确认 + `SetTcpEntry`，IPv6/UDP 置灰说明），转到进程/结束进程/详情 Sheet（流量/时长不可得显示 `—` 与原因），复制地址/连接信息。
- **文件占用查询（0.2.0）**：进程页拖入文件/文件夹、工具条/应用菜单/命令面板入口；Restart Manager 优先、批量失败二分隔离；`--file-handle-scan` 单文件 exe 辅助子模式做句柄扫描兜底（按卷序列号+文件 ID 匹配硬链接/目录后代、过滤非磁盘对象、15 s 超时终止、流式部分结果）；结果支持转到进程/结束进程/复制与明确的部分/超时/不可查提示。
- **完整进程表（0.2.0）**：列扩展至 29 列；列选择对话框（分类/搜索/全选/清空/自动宽度/恢复默认/上下移动）；资源值实际值/百分比切换；列显示/顺序/宽度持久化且旧设置中新列默认隐藏；表头 6 px 阈值拖拽换位（幽灵标签/2 px 插入线/Esc 取消/抑制误排序）、右键左右移动/重置列宽/自动宽度、`Alt+Shift+←/→`；双击列宽分隔条自适应；详情 Sheet 可拖拽 360–640 px（≤860 px 底部抽屉 40–90%），补全详情字段、窗口列表与操作、高级设置入口与复制详情。
- **窗口操作与拾取（0.2.0）**：任务栏窗口枚举/置前/还原/最小化/最大化/关闭（句柄+PID+创建时间校验，关闭确认）；原生置顶十字准星窗口拾取并定位进程。
- **高级进程操作与内核时间（0.2.0）**：CPU 亲和性、I/O 优先级、内存优先级、CPU 集设置对话框（`ProcessKey` 校验、受保护进程置灰、权限不足提示）与右键快捷子菜单；CPU 总利用率图叠加内核时间并持久化，性能图表右键可切换。
- **桌面/任务栏监控设置与阈值（0.2.0）**：设置开关持久化；托盘活性点按偏高/严重阈值着色（不改变进程表热图）。
- **管理页键盘定位与应用图标（0.2.0 收尾）**：服务、启动、连接列表统一支持字母/数字 type-ahead（前缀累积、重复字母循环、1 s 窗口、跳过不可见行、自动滚动到可见区）与 `↑/↓/PageUp/PageDown/Home/End` 导航；服务按 `ImagePath`、启动项按 `TargetPath`/命令、连接按 `OwnerKey`/`ProcessPath` 解析真实应用图标（`ProcessIconCache.GetOrRequestByPath` 合成稳定键、按路径共享位图），无法解析时回退字母字形；新增 `ManagementIconPath` 纯逻辑提取可执行路径。
- **性能页侧栏与图表（0.2.0 收尾）**：资源列表加宽至默认 340 px（L 304 / M 276，可拖 256–460 px）并加高卡片（迷你图 100×58、名称/当前值在上、副标题换行允许）；每张资源卡可整卡拖动调整顺序（6 px 阈值、插入位置高亮、`Alt+↑/↓` 键盘替代），按稳定资源 id 持久化到 `PerformanceSettings.ResourceOrder`，选中跟随被拖资源；GPU 资源卡直接显示显卡型号；图表改用浅深自适应中性网格、动态上限取整（网络/磁盘/放电功率）与最新点双环标记。
- **性能电池页重设计（0.2.0 收尾）**：移除与整体不协调的大号电池图形，改为与其它资源一致的主图卡：0–100% 剩余电量趋势图 + 4 枚紧凑指标卡（预计剩余时间/放电功率（估算）/健康度/循环次数）+ 放电功率趋势图（估算，60 秒窗口）；右侧统计卡保留完整字段。
- **右键菜单精简与自动避让（0.2.0 收尾）**：`ContextMenuView` 布局后测量并自动向下/向上、向左/右翻转，仅允许纵向滚动、禁止横向滚动，长标签换行；移除菜单内全部 0.3.0 占位项与重复子项（进程菜单精简为 详情/切换到窗口/结束任务/结束进程树/重新启动资源管理器/暂停恢复/效率模式/设置优先级…/窗口操作…/高级操作…/复制/打开文件位置；优先级、窗口操作、服务启动类型改为紧凑二级菜单；服务/启动/连接仅显示当前可用动作；性能图表移除重复的图形模式分组）。
- **选中行样式统一（0.2.0 收尾）**：管理页表格修正为 `--wt-sel` 背景 + 2.5 px 主色左侧指示条（与自绘进程表 palette 同值），高对比度追加 2 px 主色外框；性能资源卡选中、命令面板选中项与设置导航选中项统一使用同一 token/指示条。
- **管理员重启修复（0.2.0 收尾）**：点击“以管理员身份重启”先保存设置并触发系统 UAC；新实例带 `--elevated-restart` 启动并等待旧实例释放单实例互斥锁后接管（保留单实例保护），旧实例仅在新进程成功创建后退出；取消 UAC 时继续运行并提示“已取消管理员权限请求”。
- **视觉与体验重设计（0.2.0 收尾第二轮）**：修复夜间模式列表滚动条仍为纯白——全局统一 6 px overlay 细滚动条并设置 `scrollbar-color: var(--wt-scroll-thumb) transparent`（浅色 `rgba(23,28,38,0.24)`、深色 `rgba(255,255,255,0.22)`）；重写浅/深色主题为分层灰底（浅色 `chrome #e7eaf0 / bg #eef0f4 / muted #e8ebf0 / card #fbfcfd / surface #f3f5f8 / elevated #ffffff`；深色 `chrome #0b0d11 / bg #111419 / muted #151920 / card #191d25 / surface #222731 / elevated #1e232c`），标题栏/菜单栏/标签栏/状态栏统一 `--wt-chrome`；主卡片/按钮/输入框/内嵌小卡/状态徽章去边框改背景层次与阴影，仅浮层保留低对比边框，表格行使用极淡 `--wt-line`；全局字体栈改为 `"Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif`，字号统一整数 px + `-webkit-font-smoothing: subpixel-antialiased`，新增 `TextEngineFactory` 显式字体族并恢复软件渲染原生字形栅格化以适配 ClearType；进程表行图标加大至 24 px（紧凑 22 px）、列表/详情 24/40 px、Lucide 图标整体 +2；按 CPU/内存/磁盘/网络/GPU 排序时仅对排序列绘制整格琥珀渐变（非分区行最大值归一化、`t = ratio^0.78`；浅色 `rgba(245,166,35,18..200)`、深色 `8..56`、高对比 `20..110`），未排序列只显示数值文本；新增 `processes-sorted-memory-1240x800.png` 黄金截图。
- **交互与细节优化（0.2.0 收尾第三轮）**：性能资源卡缩小至 68 px/迷你图 88×50/内边距 9×10，拖动阈值 6→3 px、按下缓存卡片矩形、源卡跟随指针并抬升、指针捕获绑定卡片，排序更利落；侧栏宽度拖动时 `.wt-res-text` 固定 196 px、卡片最小 312 px，文字不缩放不重排，窄于卡片时由右侧主区裁切覆盖；全局圆角统一调小（12→8、14→10、10→7、9→6、8→6、7→5、6→4、5→4、4→3），`WindowOptions.CornerPreference=RoundSmall`（Win11）并新增 `WindowsWindowCorners` 在 Win10 通过 `SetWindowSubclass`+DPI 感知 `SetWindowRgn` 保持 6 px 克制外圆角；标题栏命令面板长条改为主题按钮左侧的图标按钮并带提示，移除旧 `.wt-cmd-trigger`；新增 `.wt-tip` 悬停/焦点提示覆盖标题栏图标、窗口按钮与标签页（标签提示 `进程 (Ctrl+1)`…`历史 (Ctrl+6)`），补充英文翻译；新增 `ChartAreaView` 为全部性能主图表、NUMA 卡片、磁盘传输与电池放电功率子图提供悬停竖线、数据点与时间/实际值圆角浮层（零重建 paint-only），修复图表宿主 flex 宽度溢出；进程表头新增悬停高亮、完整列标题浮层（PID 显示“进程 ID”）与列宽拖动全高竖线；标题栏单击/双击改用 4 px 拖动阈值 + 系统双击时间/距离双判据，移动后才进入 `BeginDragMove`，避免误最大化；新增 `performance-memory-hover-1240x800.png` 黄金截图。
- **中性配色校准（0.2.0 收尾第四轮）**：参考同类任务管理器截图的 `#F9F9F9` 主背景、`#F3F3F3` 次级面板与中性灰分隔线，浅色主题改为 `bg #f4f4f5` / `chrome #f0f0f1` / `muted #eeeeef` / `card #fafafa` / `surface #f3f3f4`，文字 `#1b1c22/#3b3c42/#6a6b72`，边框 `#dcdcde/#e7e7e9`；行分隔 `--wt-line` 与进程表 `BorderSubtle` 改为纯中性黑 alpha（去掉蓝调）；选中 `--wt-sel` 由 `#e3edff` 淡化为 `#edf2fb`，主色 `#2563eb` 柔和为 `#3b82f6`，悬停/列宽手柄/阴影同步去蓝；热图暖琥珀保留与同类任务管理器暖色热图一致；同步进程表自绘 palette 与全部浅色黄金截图。
- **表格内部行去边框（0.2.0 收尾第五轮）**：进程表自绘移除每行底部 1 px 分隔线与分组行顶部线（普通/高对比均不绘制内部行边框）；管理页 `.wt-mt-row` 与详情/统计/键值/信息/快捷键/窗口/设置字段行移除 `border-bottom`，详情卡标题下边线移除；表格内部行不再显示边框或分隔颜色，仅用背景/悬停/选中态区分。
- **依赖与文档**：AwAUI 0.3.3 → **0.3.6**（ADR-0022）；新增 0.2.0 架构 ADR-0023；任务清单/指标/UIUX/右键菜单/布局/测试计划/README/第三方声明与 SBOM 同步；黄金截图新增服务右键菜单、按内存排序渐变与内存图表悬停并更新至 42 张；`scripts/soak.ps1`。

### Changed

- 0.2.0 版本号（`AppRuntime.Version`/CLI `--version`/发布脚本默认值/第三方声明）；NativeAOT 单文件发布验证通过。
- `dotnet test`：144 项测试通过（Domain 15、Engine/Storage 51、UI Headless 45、Windows 集成 33；新增管理页 type-ahead/图标、性能资源拖动排序、电池重设计、右键菜单翻转、设置 ResourceOrder 往返、滚动条主题与暗色像素渲染、标题栏命令图标/标签提示、表头悬停/列宽竖线、图表悬停、侧栏固定文字宽度、标题栏拖动/双击纯逻辑、表格行无边框断言等测试）。
- 黄金截图 42/42 逐像素一致；`--check-english` 通过；性能探针排序 P95 1.34 ms、平滑 2.28 ms、跳转 10.83 ms（预算内）；NativeAOT `WinTask.exe` 20,579,328 字节（19.63 MiB）。

### Notes

- 0.2.0 于 2026-12-23 正式发布（未签名，ADR-0024）；Windows 可能提示“未知发布者”/SmartScreen，更新流程对未签名包要求用户确认；EV 证书可用后再签名发布。
- 新增 `scripts/soak.ps1` 并完成 6.4 s 冒烟；完整 72 h soak 未在发布前执行，作为未验证项记录（ADR-0024），需在发布后/候选机补跑；VM 矩阵按 ADR-0014 不做。

## [0.1.0] - 2026-12-22

### Added（本地验证见 `docs/wintask-0.1.0-verification.md`；含 2026-12-22 重发）

- 0.1.0 重发（2026-12-22，ADR-0020/0021）：以最新主分支代码重新构建并发布 0.1.0；Release 顶层仅发布 `WinTask.exe`（NativeAOT 单文件）与 `SHA256SUMS.txt`（1 条校验和）；0.1.0 包含新的关于页设计、GitHub Releases 更新流程与单文件发布模型；自动化 109/109 测试、29 张黄金截图、AOT 单文件 17,745,920 字节。
- 关于页重设计（2026-12-22，ADR-0021）：专业化分区卡片（品牌/版本/发布通道/权限/版权、GitHub Releases 更新、项目与支持、法律与声明、诊断与日志）；GitHub 仓库地址与 Release/文档链接可直接点击跳转；完整版权声明、MIT 许可证与第三方组件许可（MIT/ISC 全文）弹窗、隐私与安全声明（默认离线/零遥测/仅手动检查更新访问 GitHub Releases）；更新卡片显示检查状态、版本/大小/发布说明摘要、下载进度、未签名确认与“重启并更新”。
- GitHub Releases 手动更新流程（2026-12-22，ADR-0020）：`WindowsUpdateCoordinator` 固定官方仓库 `yuebo119/WinTask`，请求 `releases/latest` 并校验 HTTPS/仓库/资产 URL；仅接受正式稳定版本且拒绝降级；要求 `WinTask.exe` 与 `SHA256SUMS.txt` 资产并解析 SHA-256、与 GitHub 资产 `digest`（如有）交叉校验；下载限定 256 MB、校验大小/PE 头/SHA-256/Authenticode（已签名须有效，未签名标记并需用户确认）；更新器由当前 exe 的临时副本运行，等待旧进程退出后替换 `WinTask.exe` 并保留 `.old` 备份，启动失败自动回滚；移除旧 manifest 更新通道配置与 `scripts/update-channel.ps1`；新增 4 项集成测试与 Headless 更新流程测试（总计 109 项）。

- 工程脚手架：`WinTask.slnx`、6 个 `src` 项目、5 个 `tests` 项目、`global.json`、`Directory.Build.props`、`Directory.Packages.props`、全部 `packages.lock.json`、`.github/workflows/ci.yml`。
- Phase 0 验证（AwAUI 0.3.0-preview.1 预览版）：Shadcn/Tailwind/Markup 最小壳与 Headless 测试；虚拟化 `ProcessTable`（1000 行仅实现 28–33 行）；NativeAOT 冒烟 `WinTask.AotSmoke.exe`（7.35 MiB）与 Desktop `WinTask.exe`（12.0 MiB）发布/启动；性能探针 `WinTask.Performance`。
- 协作规则：`AGENTS.md` §3.1 任务进行中的自动提交规则（用户 2026-12-20 授权；推送/发布仍需单独授权）。
- 规划文档：架构设计 v2.4、任务清单 v1.4、技术方案 v1.2、AwAUI + .NET 11 技术方案 v1.2、UI/UX 规范 v1.1、右键菜单规范 v1.0、窗口适配与拖拽规范 v1.0、指标口径规格 v1.1、测试与性能验证计划 v1.1、安全与权限/IPC 设计 v1.1、实现就绪审计报告 v1.0、ADR 0001–0004。
- 全功能高保真 HTML 原型（v6）：现代壳层、命令面板、六页签（后四为 0.2.0/0.3.0 规划预览）、性能概览/详情、服务/启动/连接/历史预览、设置 7 分类、响应式窗口、列宽/列换位/Sheet/侧栏拖拽、右键菜单矩阵、W-Pulse 品牌图标。
- 品牌资产：`assets/branding/`（SVG 主稿、构建必需 PNG/ICO/托盘资源与生成脚本；其余尺寸与预览图由 `.gitignore` 排除，按需本地生成）。
- 仓库基础文件：README、MIT LICENSE、CONTRIBUTING、SECURITY、docs 索引、issue/PR 模板、`.editorconfig`、`.gitattributes`、`AGENTS.md`。
- 0.1.0 收口（2026-12-22，ADR-0015）：**原生托盘宿主 `WindowsTrayIcon`**——自建隐藏宿主窗口 + `Shell_NotifyIconW` 托盘图标 + 原生右键菜单 + GDI 双缓冲悬停卡片（显示 CPU/内存/进程数，跟随深浅主题与 DPI，悬停显示/移出隐藏，`WM_TASKBARCREATED` 重建）；修复 AwAUI `TrayIcon` 无悬停事件/自定义弹窗限制（G-02/0.1-018）；**Win11 Mica 恢复**（`OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)` 使用 `WindowBackdrop.Mica`，Win10 保持纯色回退；0.1-002）；**ETW 网络源改用专用实时会话 `WinTask-Network` + `Microsoft-Windows-Kernel-Network` 提供程序**（不再依赖共享 NT Kernel Logger；修正 `PROCESS_TRACE_MODE_EVENT_RECORD=0x10000000`、事件分类 10/42 发送、11/43 接收、属性填充与残留会话清理）；**网络适配器硬件优先排序修复**（物理在虚拟之前）；**更新通道配置注入**（`UpdateChannelConfig` 读取可选嵌入 `WinTask.Windows.UpdateChannel.json`，`-p:WinTaskUpdateChannelConfig` 发布时注入；`scripts/update-channel.ps1` 生成 ECDSA P-256 密钥/配置/签名清单）；**发布脚本增强**（`release.ps1 -Publish/-UpdateChannelConfig/-SigningCertThumbprint/-TimestampServer/-NsisPath`、Authenticode 签名校验、NSIS 实编、顶层发布资产与 `SHA256SUMS.txt`；NSIS 64 位注册表视图/全用户快捷方式/RELEASE-NOTES/版本资源）；新增 `tests/WinTask.ElevationProbe`、`scripts/measure-cold-start.ps1`；发布说明 `docs/release-notes-0.1.0.md`。
- 界面交互修复（2026-12-22，ADR-0016）：主窗口改用 `WindowDecorations.ExtendClientArea` + `Resizable=true`，标题栏根 `data-window-region="caption"`、窗口按钮 `minimize/maximize/close` 命中区，恢复系统原生标题栏拖动、双击最大化/还原、系统菜单、边缘/四角缩放与 Snap Layouts 命中；`ShellPage` 订阅 `Window.StateChanged`，最大化时图标由单方框切换为重叠窗口 `WtIcons.Restore` 并同步“最大化/还原”aria 与提示；标题栏入口改为独立“命令面板”按钮（Command 图标 + Ctrl K），进程页搜索框成为唯一搜索输入；性能页新增左侧资源列表分隔条（188–360 px，默认 XL 252/L 224/M 200，`PerformanceSettings.SidebarWidth` 持久化，双击/Home/Enter 复位），统计栏分隔条补齐双击复位并统一键盘步长 ±16/48 px；`ShellPage` 复用 `ProcessPage`/`PerformancePage` 实例使拖动状态跨每秒快照刷新存活；响应式断点对齐原型（≤1079 概览单列+工具栏换行、≤860 横向资源条）；新增 `WtIcons.Command/Restore` 与英文翻译，重新生成 23 张黄金截图。
- 0.1.0 收口验证（2026-12-22）：Release 构建 0 警告、格式通过、**106/106 测试**（Domain 15、Engine/Storage 41、UI Headless 23、Windows 集成 27）、NativeAOT 单文件 `WinTask.exe` **17,875,456 字节（17.05 MiB）**、AotSmoke、23/23 黄金截图 `--check` 与 `--check-english`；性能：排序 P95 1.16 ms、平滑 2.39 ms、跳转 12.20 ms；**冷启动（清文件缓存 + 中完整性直启，1 预热 + 5 次）软件 P95 118.06 ms / D3D11 P95 125.86 ms**（≤400 ms）、热启动 P95 75.2 ms（≤150 ms）、UI tick P95 3.22–3.48 ms（≤4 ms）；管理员端到端：UAC Helper 提权结束目标进程、IFEO 启用→接管 taskmgr→恢复、ETW 管理员采集流量均通过；真实窗口验证窗口缩放/双击最大化/还原图标、托盘悬停卡片、性能页双分隔条长拖动、UIA（20 行/8 表头/Ctrl+K/中文文本输入）、Narrator 进程启动；NSIS 安装包实编（本机静默安装/运行/卸载冒烟通过）；SBOM 36 组件、校验和验证通过、自签证书验证签名流程 Valid。按 ADR-0014 跳过工作集/72 h soak/VM 测试；EV 证书与生产更新 URL/公钥待外部资源。
- 发布前界面修复（2026-12-22，ADR-0017）：主窗口改回无边框 `WindowDecorations.None`（`WS_POPUP`）+ `Resizable=true`，结构上消除用户反馈的顶部原生黑色标题栏；标题栏空白区应用内调用 `BeginDragMove`、450 ms 内二次按下切换最大化，8 个透明边缘/四角命中层调用 `BeginDragResize`，窗口按钮保留 `minimize/maximize/close` 命中区与 Snap Layouts 语义；标题栏“命令面板”按钮绝对居中（204/176/148 px）；性能页资源行改为左侧 68×38 迷你面积图（新增 `Charts.MiniChart`，固定量程/缺失断线/网络双系列）+ 右侧完整名称/当前值/副标题；图表/电池/核心/概览块改 `flex: 1 0 auto` 禁止压缩、≤1079 px 单列概览 `flex: none` + 统计卡按内容高度（整页主区滚动），图表头/图例/快捷瓦片允许换行，960×600 GPU/电池/CPU 页无重叠裁切；进程排序修复：`AppModel` 悬停状态改为单 `_hoveredKey` + `ClearRowHover()`，仅排序/搜索/视图/折叠条件未变时冻结，显式列头排序始终生效；`ProcessTable` 记录实际 `_hoverKey` 并处理行 key 变化；验证：**107/107 测试**（UI Headless 24）、NativeAOT `WinTask.exe` **17,883,648 字节（17.06 MiB）**、26/26 黄金截图（新增 CPU/GPU/电池 960×600）`--check` 与 `--check-english`、真实窗口拖动/各边与角缩放/双击最大化/还原/最小化/关闭/命令面板居中/悬停后排序/960×600 GPU 与电池页全部通过。
- 图标优化（2026-12-22）：W-Pulse 品牌图标改为 Windows 11 风格扁平化设计——圆角方形蓝色底（Azure `#3B8EF5` → Cobalt `#2563EB` 轻微同色系渐变）+ 纯白 W 波形（92/1024 等宽圆头描边）+ 右上角扁平翡翠绿 `#34D399` 活性点，移除高光、斜纹、内描边、投影、多色紫渐变与活性点外圈；NSIS 安装器/卸载器通过 `Icon`/`UninstallIcon` 使用新 `wintask.ico`（`release.ps1` 传入绝对路径）；重新生成全部 PNG/ICO/预览图与 26 张黄金截图；NativeAOT `WinTask.exe` **17,799,168 字节（16.97 MiB）**，107/107 测试、`--check`、`--check-english`、格式与 Release 构建通过；发布包重新构建。
- 依赖升级（2026-12-21，ADR-0012）：AwAUI 家族 `0.3.0` → `0.3.1` → **`0.3.3`**（最终锁定最新可用 NuGet 版本）；过程中 0.3.2 未上 NuGet、0.3.3 初次检查仅部分子包可下载；待 0.3.3 全部子包发布后，因 NuGet 客户端 HTTP 缓存中的旧 `index.json` 仍报 `NU1102`，使用 `dotnet restore WinTask.slnx --force-evaluate --no-cache` 成功还原并同步 6 个锁文件。0.3.1 含只读文本选区/高亮、`Popup` 锚点修复、Win32 `BeginDragMove/BeginDragResize` 物理屏幕坐标修复；0.3.2 含无反射 `@inject`/`[Inject]` DI、组件观察者/服务提供者优化（本项目保留显式组合根，不采用 DI 重构）；0.3.3 含 Android FrameClock 修复与 `UIRoot` 跨线程 dispatch 加固；无破坏性变更，无业务代码改动。
- 内存二次优化（2026-12-21，ADR-0013）：**低分配采样**——`PdhGpuSource` 改用可复用原生 scratch + UTF-16 span 无分配实例名解析/常量引擎类型/复用字典，单次读取分配从约 1.2–1.5 MB 降至约 5–8 KB；`NativeProcessSnapshotSource` 精确数组两遍构建、持久化进程/CPU/频率缓冲、PID 名称缓存、可见 PID 集合复用，稳态分配约 61–65 KB/采样；`DiskMetricsSource`/`PdhUtil` 复用 PDH 缓冲并缓存磁盘拓扑 5 秒；**空闲内存收缩**——启动后约 2 s 与失活/最小化后（仅非活动）执行 `Host.TrimMemory(aggressive:true)` + 紧凑激进 GC（约 13.7 ms），csproj 声明 `System.GC.ConserveMemory=5`/`RetainVM=false`；`StoragePaths` 优先 `LOCALAPPDATA` 环境变量；文本/图标/视图缓存上限收敛（文本 256、整形 1024、图标 96/128/1024、视图 512）；`PerformanceMeters` 新增 UI/表构建/表绘制/刷新/采样分域分配计数与探针输出。
- 架构专项（2026-12-21，ADR-0010）：**列式 SoA 快照与视图**——新增 `ProcessColumns`/`ProcessRowView`/`ProcessRowCollection`，快照直接写列缓冲，`ProcessViewLogic`/`SelectionLogic`/`Protection`/`CommandPolicy` 列式路径，UI 双缓冲列视图刷新边界零 `ProcessRow[]` 分配（命令/详情/菜单边界单行物化）；**自绘 `ProcessTable`**——DOM 表头 + 原生滚动容器 + 视口 `DrawingSurface` 绘制可见行 + 64 槽语义镜像，`ProcessTablePainter` 提供热图/状态/电源条/真实图标绘制与文本缓存（本轮由 512 收敛为 256）；滚动/悬停只 `InvalidatePaint` 不重建元素树。
- 性能页过滤与统计栏拖拽（2026-12-21）：过滤 WAN Miniport 等伪网络适配器（保留可用虚拟适配器并标注“虚拟”）、隐藏 `Microsoft Basic Render Driver` 等软件 GPU（优先真实硬件，无硬件不回退伪造）；右侧统计栏支持鼠标拖动/键盘 `←/→/Shift/Home/Enter`/双击复位（230–420 px，默认 294，`PerformanceSettings.StatsWidth` 持久化），窄屏单列堆叠并隐藏分隔条。
- 渲染/内存基线优化（2026-12-21，ADR-0011）：生产不加载完整生成版 Shadcn/Tailwind 样式表（保留根节点语义属性，本地 `ShellStyles` 提供样式）；渲染缓存预算（glyph 2 MB / raster 4 MB / GPU 16/8/8 MB）；软件回退单光栅线程与受控字形缓存；`WindowBackdrop.None`；快照池容量 4；硬件采集改为进入性能页按需触发；电池采样走 `GetSystemPowerStatus` 快讯路径、完整电池信息按需读取；进程图标改 `PrivateExtractIconsW` 直接读 48 px PE 资源（回退 `ExtractIconExW`，移除 Shell 图标栈）；UI tick 探针排除首个热身样本并扩展 GC/层/缓存诊断。
- 领域/指标：`ProcessKey`/`MetricValue` 状态语义、`SnapshotPool`+`SnapshotLease` 引用计数租约、CPU 标准口径与旧 TM `CPU Utility` 近似、电源 5 档估算、热图档位、单位/N/A 格式化、保护名单、命令/策略/设置/硬件模型。
- Engine：`SamplingCoordinator`（1 s/5 s、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、失败保留旧快照）、`SnapshotStore`、`ProcessMetricsTracker`、Apps/Tree/List 视图、列宽/列序/选择/汇总、`CommandPolicy`/`CommandDispatcher`、`ProcessMetadataService`、`HardwareService`、`PerformanceMeters`。
- Storage：`settings.json` 源生成 JSON、原子写、1 MB 上限、schema 迁移、损坏隔离回退；脱敏滚动日志（10 MB×3）。
- Windows 适配器：NT 快照/系统 CPU 每核与 NUMA/内存提交缓存池/周期时间（`GetPerformanceInfo` 5 秒缓存满足快照 P95 ≤10 ms）；DXGI + PDH GPU/NPU；磁盘性能/NVMe 健康；IP Helper 网络；电池 IOCTL；SMBIOS/CPUID/硬件概览；按需元数据；进程动作（结束/树/优先级/效率/暂停恢复/切到窗口/打开位置/运行新任务/重启资源管理器；权限不足返回 `NeedsElevation`）；ETW 网络（无权限诚实降级）；UAC Helper 命名管道+SDDL+多因素校验+白名单+nonce（白名单命令遇 `NeedsElevation` 自动按次提权重试）；IFEO 安全策略；单实例；更新清单 ECDSA P-256/SHA-256 验签/哈希/Authenticode（`--updater` 应用前复核）/回滚。
- UI/Desktop（原型 v6 对齐）：`WtIcons`/`Charts` 引入与原型同源的 Lucide 风格 SVG 图标与轻量面积/迷你趋势图；浅/深色 token 对齐原型（window-bg/panel/panel-2/border/subtle/hover/selected/heat 浅黄→橙→红/成功/警告/危险）；标题栏图标与 44 px 窗口按钮、六页签图标+下划线激活态、状态栏 `panel-2` + 实时/权限/源健康点；进程页三段化工具栏（图标/搜索框/Ctrl F/列/运行新任务/暂停/间隔）、应用色块图标（稳定配色）、状态圆点/徽章、热图紧凑胶囊、CSS 多背景渐变 5 档电源条（无逐行 SVG）、表头汇总+排序箭头、悬停/选中态、默认 8 列（`CPU Utility` 可选列默认隐藏）、Overscan 1（实例化 25–27 行）、448 px 详情 Sheet 重构（应用图标头部/操作条/2 列资源卡/60 s CPU 面积图/身份与详细信息卡）；性能页重构（资源卡片侧栏、标题行内概览/详情分段、SVG 面积图与坐标轴、CPU 总体 8 列逻辑核网格/逻辑处理器 4 列展开/NUMA 卡、内存构成条、磁盘吞吐双图、GPU 引擎与显存条、电池图形化电量+快捷瓦片+放电功率、单张统计信息卡、硬件后台预热）；设置对话框标题/图标导航/描述/分段选择/开关/底部完成；命令面板搜索图标/分组/条目图标/底部键盘提示；托盘（浅深主题图标/菜单开关/从托盘打开切进程页）、热键/登录启动、窗口激活/最小化驱动前台 1 s/后台 5 s 采样、批量优先级菜单与批量效率确认、子模式（`--elevated-helper`/`--launcher`/`--cli`/`--updater`）、响应式容器查询（1600/1280/1024/960/860/720 Headless 断言）与高对比/深色回退。
- 原型对齐补强：进程表数值/状态/电源单元格扁平化为单节点网格项（行元素约 13 个，跳转帧样式节点 591→377，layout 均值 34→25–28 ms，跳转 P95 59–63→55.8–58.4 ms）；托盘悬停提示每 1 s 刷新实时 CPU/内存/进程摘要（`TrayStatusText` + 单测，受 `TrayShowCpu`/`TrayHoverCard` 控制）；`tests/WinTask.GoldenShots` 使用真实 `DefaultTextEngine` + `SoftwareRenderBackend` 离屏生成 23 张确定性黄金截图至 `docs/screenshots/`（浅/深/高对比/200% DPI/960–1600/中文长文本/详情/硬件/性能/设置/命令面板）；性能探针新增跳转帧阶段均值（layout/paint/样式元素/段落/命令）。
- 依赖升级（2026-12-21）：AwAUI 家族 `0.3.0-preview.2` → **0.3.0 正式版**（ADR-0009；相对 preview.2 仅 DevTools `PendingRoot` 修复、`ItemsRepeater` 多列回归测试与发布流程修复，无本项目 API 变更）；同步锁定全部 `packages.lock.json`。
- 进程图标：新增 `IProcessIconSource` 与 `WindowsProcessIconSource`（现由 `PrivateExtractIconsW` 直接读取 48 px PE 图标资源，回退 `ExtractIconExW`，HICON→RGBA 含预乘/掩码处理，按路径有界缓存）；`ProcessIconCache` 后台单 worker 异步解析、按 `ProcessKey` 去重/负缓存、按路径共享位图，仅可见行请求，队列清空后单次 `IconRevision` 刷新；应用分组复用首成员图标，详情 Sheet 显示 34px 图标，无图标/受保护进程回退彩色首字母字形（现代显示，不伪造、不阻塞热路径）。
- 0.1.0 收敛补强：中英文界面切换（`Loc` 节点级翻译 + 685 条翻译表嵌入资源 + `--check-english` 自动扫描，Headless 含切换用例）；托盘实时 CPU 环形仪表图标（`TrayIconRenderer` 像素单测）；`GoldenShots --check` 自动像素比对（0 容差/可调阈值）；`tests/WinTask.StartupProbe` 启动/UI tick 探针与 `PerformanceMeters.UiTickMs` 接入；`scripts/release.ps1`、`generate-sbom.ps1`、`checksums.ps1` 与 `packaging/wintask.nsi`（便携 ZIP/SBOM/许可清单/SHA-256；NSIS 未实编）；ADR-0008 记录 G-01 评估与待决策项。
- 验证（2026-12-21 内存二次优化与 AwAUI 0.3.3 后）：Release 构建 0 警告、格式通过、**100/100 测试**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 实机集成 23，含 4 项 GPU 实例名解析测试）；NativeAOT 单文件 `WinTask.exe` **17,799,168 字节（16.97 MiB）**；排序 P95 **1.08–1.25 ms**；Headless 平滑滚动 P95 **2.26–2.96 ms**、跳转滚动 P95 **11.43–12.52 ms**（最大 11.99–12.91 ms）、实例化/绘制 24–25 行；StartupProbe（`--software` AOT，AwAUI 0.3.3 两轮各 5 次，刷新未暂停）热启动窗口就绪平均 **83.25–85.10 ms** / P95 **102.61–107.50 ms**、UI tick P95 **2.92–3.95 ms**、工作集 **93.7–99.5 MB**（稳定轮次 96.3–99.5 MB）/ 私有 65.3–68.1 MB；活动窗口轮询软件 2 s 94.2 → 5 s 95.5 → 8 s 96.8 MB（12 s 探针 99.5 MB / 私有 68.5 MB）；默认 D3D11 活动窗口 2 s 117.6 → 5 s 119.3 → 8 s 121.3 MB（12 s 探针 125.4 MB / 私有 119.3 MB）；GC 存活 9.4–9.6 MB、空闲收缩约 13.7–16.3 ms；黄金截图 23/23 逐像素一致、`--check-english` 通过；真实窗口验证 150% DPI 下真实应用图标、列表/图标正常刷新、性能页 7 资源、统计栏分隔条拖动 294→354 px 并持久化。
- 已知缺口（2026-12-21 基线；2026-12-22 收口状态见上方条目）：空闲工作集未达 ≤80 MB（软件 93.7–99.5 MB、D3D11 117.6–125.4 MB），按 ADR-0014 在 0.1.0 跳过并保留数据；真正冷启动、管理员端到端（UAC/IFEO/ETW）、托盘悬停卡片、NSIS 实编与安装卸载、UIA/中文文本/Narrator 启动已于 2026-12-22 补齐；剩余外部项为 EV 证书签名、生产更新 URL/公钥、干净 VM/实机 200% DPI/IME 组合/Narrator 实读，以及 72 h soak（移至 0.2.0）。

### Changed

- 单文件发布模型（2026-12-22，ADR-0020）：GitHub Release 顶层仅发布 NativeAOT 单文件 `WinTask.exe` 与 `SHA256SUMS.txt`（1 条校验和）；不再发布 NSIS 安装包与便携 ZIP；移除 `packaging/wintask.nsi`；CycloneDX SBOM（36 组件）与第三方许可声明归档为 CI 构建产物（`artifacts/release/sbom/`）；`release.ps1` 显式注入 `-p:Version` 以保证文件/产品版本与发布版本一致；0.1.0 重发以最新主分支构建的 `WinTask.exe` 替换 Release 资产并刷新 `SHA256SUMS.txt` 与 Release 正文。
- 关于页与本地化：新增/更新全部关于页与更新状态中英文文案，`--check-english` 通过；新增 `about-update-1240x800.png` 黄金截图（29 张）。
- 文档体验（2026-12-22）：中英文 README 重新精简设计——减少表格和术语堆叠，改为“它能帮你做什么 / 用起来顺手的细节 / 现在能做什么 / 下载与运行 / 质量与验证”的清晰叙事；源码构建折叠展示；保留核心截图、验证要点、文档入口与中文版 QQ 群二维码（英文版不含）。
- 关于页与法律文档（2026-12-22）：关于页重设计为专业化卡片布局（保持标准设置弹窗尺寸，内容区使用独立可见滚动条并支持滚轮/拖动/点击轨道滚动；品牌/版本/发布通道/权限/版权、检查更新/复制脱敏诊断信息/退出、GitHub 与文档入口、QQ 交流群、许可证、第三方组件、日志目录）；将 `LICENSE` 与根目录 `THIRD-PARTY-NOTICES.md` 嵌入 UI 资源，离线弹窗展示完整 MIT 许可证、第三方组件清单与 MIT/ISC 许可文本并支持复制全文；`generate-sbom.ps1` 同步输出含许可全文的第三方声明；新增 `about-1240x800.png` 与 `about-third-party-1240x800.png` 黄金截图，测试 108/108、黄金截图 28/28。
- 界面与文档打磨（2026-12-22）：托盘图标与应用/安装器图标统一为同一 W-Pulse 图形（移除独立单色托盘标记；实时 CPU 改为活性点绿/琥珀/红分档，保留百分比提示）；README 中英文同步重设计，截图统一使用 1240×800 等比例双栏排版并设置 `width="49%"` 防变形；图标原始底稿恢复跟踪（SVG、1024 底稿、预览板、ICO、256/128、统一托盘 32 px），其余实验尺寸继续忽略。
- 仓库内容治理（2026-12-22）：将产品与工程分析文档纳入版本管理并重写为脱敏版本（对齐 C# 15 / .NET 11 NativeAOT + AwAUI 架构与 0.1.0 范围）；清理文档、界面文案与原型演示数据中的第三方项目名称、外部来源与本机路径；非必要品牌生成 PNG（图标尺寸阶梯、托盘尺寸阶梯、预览图）改为忽略并由 `.gitignore` 排除；保留 README 截图与 26 张黄金截图基线、交付必需图标与中文 README 群二维码。
- 依赖升级（2026-12-21）：AwAUI 家族 `0.3.0-preview.1` → **0.3.0-preview.2**（ADR-0007；新增首帧前宿主配置、软件渲染 clip-path 遮罩跨帧复用、`OnDoubleClick`/IME 组合/剪贴板/选区事件等；不改变 Windows 托盘 `TrayIcon`、虚拟化与 GC 能力）；复验 88/88 测试、格式通过、AOT 16.93 MiB、平滑滚动 P95 11.58–12.86 ms、跳转 55.34–57.71 ms、黄金截图 23 张与升级前 SHA-256 全部一致；风险：预览版 API 仍可能调整，升级须重跑验证。
- 依赖升级（2026-12-20）：AwAUI 家族升级并锁定到最新预览版 **0.3.0-preview.1**（ADR-0005；风险：预览 API 仍可能变动，升级须重跑构建/测试/AOT/性能复验）；`WinTask.Desktop` 改用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 入口组合，启动迁移到零配置 `AwAppBuilder` + `UseShadcnTheme()` + `Application.CreateMainView()/ConfigureMainWindow()`。
- 测试栈迁移（2026-12-20）：三个测试项目从 xUnit + Microsoft.NET.Test.Sdk 迁移到 **TUnit 1.95.9** + Microsoft.Testing.Platform（ADR-0006）；移除 `xunit`、`xunit.runner.visualstudio`、`Microsoft.NET.Test.Sdk`，测试改用 `[Test]` 与 `await Assert.That(...)` 流式断言，保持全部 15 个用例与同等断言判据；`global.json` 启用 `test.runner = Microsoft.Testing.Platform`，CI 使用 `dotnet test --solution WinTask.slnx`。
- 依赖升级复验：Release 构建 0 警告 / 0 错误、15/15 测试（TUnit/MTP）、格式检查、漏洞审计通过；AOT 冒烟与 Desktop NativeAOT 发布/启动通过；性能探针复测（排序 P95 0.99 ms、平滑滚动 P95 5.31 ms、跳转滚动 P95 28.57 ms、Desktop 工作集 98.7 MB）。
- 构建修复（2026-12-22）：修复 AOT 发布把 `Microsoft.DotNet.ILCompiler` 与 RID 节点写入 `packages.lock.json`、导致 `dotnet restore --locked-mode` 报 NU1004 的问题；修复后锁定还原、Release 构建、108 项测试与 28 张黄金截图复验通过。

### Notes

- 0.1.0 正式发布（2026-12-22）：按 ADR-0014 用户决定跳过空闲工作集门禁（实测约 95.6–95.9 MB）与 72 h soak、不做 VM 测试；正式发布包未做 EV 代码签名、未注入生产更新通道（“检查更新”不联网，Windows 可能提示未知发布者）；其余本地验证与发布交付见 `docs/wintask-0.1.0-verification.md`。
- 产品与工程分析文档已纳入版本管理（v2.0 已去除第三方项目与外部来源描述）。
- 原型/CDP 断言是设计验证，不替代 AwAUI.Headless/产品测试。
- 历史 Phase 0 缺口记录：Desktop 工作集 98.7 MB、远距跳转滚动 P95 28.57 ms、GPU 渲染路径/冷启动未测；后续由 0.1.0 各轮实现与验证记录替代，详见 `docs/wintask-0.1.0-verification.md`。
