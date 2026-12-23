# WinTask 0.3.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-23（发布准备复验与最终发布复验 2026-12-24） |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；AwAUI 0.3.11（ADR-0027）；TUnit 1.95.10；Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0（ADR-0025/ADR-0027）；标准权限会话 |
| 范围 | 0.3.0 全部功能项：历史黑匣子、历史页、Why Slow 诊断、WCT、签名/哈希、基础规则、泄漏提示、启动影响、转储/UAC 虚拟化、只读 CLI/导出、MCP；性能页侧栏拖拽、进程表/管理页列宽与表头换位拖拽、历史页卡片网格对齐、Toast/诊断横幅/历史警告中心、详情 Sheet 异步刷新、13 分类设置、应用身份分组/进程树分组与主程序应用名（ADR-0032/0036/0037）、友好名称与连接页图标（ADR-0034）、仅状态栏过期提示与 32 位徽章（ADR-0035）、数据可靠性加固（ADR-0033）、单文件内嵌 SQLite/清理策略/更新检查（ADR-0029–0031） |
| 结论 | **0.3.0 功能已全部落地并通过最终发布复验，2026-12-24 未签名正式发布（ADR-0038）**：最终源码（含 ADR-0036/0037 主程序应用名与按进程树分组修复）分项目 **237/237 测试通过**（Domain 20、Engine 96、Windows 集成 44、UI Headless 77）、42/42 黄金截图、`--check-english` 2,145 条、漏洞审计无已知漏洞、AotSmoke 通过；`scripts/release.ps1 -Version 0.3.0 -Publish` 产出 NativeAOT 单文件 `WinTask.exe` **27,035,136 字节** / SHA-256 `7cba8567db0013ec658e75d703fd948da79be9d35be3246afe8dcd65a01f7f76` / SBOM 44 组件，`--version` 与 CLI `version` 输出 0.3.0，隔离目录成功释放并加载 `e_sqlite3.dll`；性能探针排序 P95 1.254 ms / 平滑 2.184 ms / 跳转 12.467 ms，启动探针预热平均 130.3 ms / P95 146.9 ms（≤150）、UI tick P95 0.04–0.07 ms，15.3 s soak 冒烟完成。EV 代码签名未执行；7 天真实时长 soak、VM 内管理/标准/受保护/跨用户 WCT 实机矩阵未执行；最终候选启动工作集 114.2–119.9 MB / 私有 73.2–76.1 MB，仍高于 80 MB 空闲工作集门禁，列为已知未达标项。 |

---

## 1. 构建与质量门禁

| 检查 | 结果 | 判定 |
|---|---|---|
| `dotnet build WinTask.slnx -c Release` | 成功；0 警告 / 0 错误 | 通过 |
| `dotnet format WinTask.slnx --verify-no-changes` | 通过（无输出） | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --max-parallel-test-modules 1` | 分项目运行 **237/237 通过**（Domain 20、Engine 96、Windows 集成 44、UI Headless 77；含 §3.23 主程序应用名与 §3.24 按进程树分组修复）；`--solution` 顺序运行历史曾出现既有自转储集成测试 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 偶发 `dump.IsSuccess=false`/挂起（见 §3.16、§3.18、§3.19、§3.22、§3.23、§3.24 与 §4），单项目重跑 44/44 通过 | 分项目通过（已知既有测试波动） |
| `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目未发现已知漏洞 | 通过 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check-english` | `English UI scan passed`（扫描范围扩展到历史页/导入只读副本/回放/诊断横幅与历史警告/确认对话框/规则/详情诊断/右键菜单/设置全部分类/经典菜单；词条 2,145 条） | 通过 |
| `scripts/release.ps1 -Version 0.3.0 -Publish`（NativeAOT 单文件） | 成功；`WinTask.exe` **27,035,136 字节**，SHA-256 `7cba8567…f7f76`，发布目录/发布包无旁置 `e_sqlite3.dll`（ADR-0029） | 通过 |
| `WinTask.exe --version` | `WinTask 0.3.0` | 通过 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check` | 42/42 黄金截图逐像素一致（本地视觉基线已按新增“进程”设置分类、成员归属后缀与详情 I/O/IOPS 字段更新） | 通过 |
| AOT `WinTask.exe --cli processes --json --limit 1` / `performance --json` / `help --lang en` | 输出 `schemaVersion=1` JSON 与真实数据；中英文帮助与错误消息正常 | 通过 |

## 2. 0.3.0 功能验证对照

| 任务 | 验证结果 |
|---|---|
| 0.3-001 SQLite WAL Schema | `SqliteHistoryStore.TryOpen` 建表（`frames`/`process_samples`/`process_samples_minute`/`process_lifecycle`/`events`/`meta`）、`PRAGMA user_version=1`、WAL + `synchronous=NORMAL`；测试覆盖写入/查询、关闭重开 WAL 恢复、损坏文件返回 `E_HISTORY_CORRUPT` 不崩溃 |
| 0.3-002 热层内存环 | `HotHistoryRing` 固定 600 帧 × 40 样本；测试验证 650 帧后丢弃最旧 50 帧；探针平均查询 0.015 ms（帧）/ 2.15 ms（Top 进程聚合），均 ≤10 ms（单次最大 284.8 ms 为首次 JIT/GC 抖动） |
| 0.3-003 温层 5 秒写 | `HistoryRecorder` 每 5 秒入队帧 + Top-N/观察进程；单写线程批量事务、缓存预编译语句；探针 7 天 120,960 帧 + 24 h Top-20 样本写入耗时 594 ms，采样线程仅非阻塞入队 |
| 0.3-004 保留与清理 | `ApplyRetentionAsync` 默认 7 天、14/30 天、2 GB 上限按天裁剪；测试验证旧行删除、超过 7 天聚合、7 天策略清除 20 天前数据；`HistoryStatus.LastError`/`DroppedWrites` 暴露失败与背压 |
| 0.3-005 分钟聚合 | 超过 7 天保留时按 1 分钟聚合 `frames(resolution=1)` 与每分钟 Top 20 `process_samples_minute`；查询返回 `ResolutionMinutes` 并在 UI 回放卡与历史页脚标注精度 |
| 0.3-006 生命周期 | `EtwProcessLifecycleSource`（Kernel-Process 启动/停止事件，管理员可用时）与快照差分合并；`process_lifecycle` 分离 Unix ms 与 `ProcessKey` FILETIME；命令行经 `SensitiveDataRedactor` 脱敏；测试覆盖记录、结束时间、按进程删除 |
| 0.3-007 查询 API | `IHistoryStore` 异步只读查询（帧分桶 ≤ `MaxPoints`、进程聚合 Top、样本序列、生命周期、事件、状态）；支持 `CancellationToken`；缺测返回 null 不插值；探针 7 天帧查询 11 ms、24 h 进程查询 19 ms（≤100 ms） |
| 0.3-008 历史页 UI | KPI 5 卡（平均/峰值/最低 + sparkline）、指标切换、范围 1h/24h/7d、上一时段对比、趋势图、事件时间线、Top 进程（趋势 sparkline、CPU 变化箭头、峰值/内存/网络 `—` 说明）、诊断建议卡、回放与关闭、右键菜单（查看详情/复制/观察/导出/删除）、导出/导入；Headless 测试验证渲染与交互 |
| 0.3-009 进程观察 | `WatchProcessAsync`/`UnwatchProcessAsync` 写入 `HistorySettings.WatchedProcesses`（上限 50）、Recorder 保证观察进程进入温层样本；历史页“仅观察”筛选与详情 Sheet 观察按钮；Headless 测试覆盖 |
| 0.3-010 历史事件 | `HistoryEventDetector` 集中阈值与持续时间（CPU 85%/5 s、内存 90%/10 s、磁盘 25 ms+80% 活动/5 s、GPU 90%/10 s、空档 30 s）、120 s 冷却；测试覆盖单点抖动不误报、冷却抑制、四类事件与空档事件 |
| 0.3-011 `.wtrace` | ZIP 内 `manifest.json`（format/schema 版本、时间、脱敏标志、SHA-256、计数）+ `history.db`；默认脱敏命令行/路径/用户名；测试覆盖导出→导入、哈希校验、版本不兼容拒绝（`E_HISTORY_INCOMPATIBLE`）、不覆盖已存在文件 |
| 0.3-012 历史设置 | 设置新增“历史”分类：启用/关闭、保留 7/14/30 天、Top 20/40/全部、超过 7 天聚合、事件、泄漏提示、MCP、观察列表取消、恢复忽略泄漏提示、状态/占用/最早/最新、刷新、立即清理与聚合、导出/导入、清除全部（确认）；Headless 测试覆盖 |
| 0.3-013 历史性能/内存 | 见第 3 节探针；7 天典型库（帧 + 24 h Top-20）6,086,928 字节；`PrivateBytesDelta` 探针显示 0（写入完成并 GC 后）；不阻塞采样由异步单写线程与非阻塞队列保证 |
| 0.3-020..029 Why Slow | `DiagnosisEngine` 纯本地确定性；规则 ID/版本/阈值集中；7 条规则 + 20 ms 预算（超时跳过并标记部分）；`DiagnosisUi` 最多 3 卡、严重度排序、证据跳转、可关闭；测试覆盖 8 类场景（CPU 持续/短时、内存压力、磁盘慢/高活动低延迟、GPU 引擎与软件适配器忽略、等待链死锁、泄漏/网络归属未知、确定性/预算、泄漏检测窗口） |
| 0.3-030..032 WCT | `WindowsWaitChainProbe` 调用 `OpenThreadWaitChainSession`/`GetThreadWaitChain`（修正真实签名仅 ThreadId、状态枚举 0–9）；结构化节点与 `E_WCT_ACCESS_DENIED`/`E_WCT_TIMEOUT`/`E_PROCESS_GONE`；进程详情展示等待链并可点击节点跳转 PID；集成测试覆盖当前进程成功、PID 4 受保护拒绝、缺失 PID、取消 |
| 0.3-040 签名/哈希 | `WindowsSignatureService`：WinVerifyTrust + `WTHelperProvDataFromStateData` 签名者名称 + SHA-256 流式哈希；无路径/不可读返回结构化说明显示 `—`；集成测试验证哈希长度 64、有效签名签名者非空 |
| 0.3-041 基础规则 | `JsonRuleStore`（原子写 `rules.json`、源生成 JSON、字符串枚举）+ `RuleService`（CRUD/启停/导入导出、通配匹配、应用到当前进程/启动时、成功/权限不足/失败计数、回滚上次成功改动、上限 100）；设置新增“规则”分类编辑器；Engine 测试覆盖持久化/应用/权限计数/回滚/导入 |
| 0.3-042 泄漏提示 | `LeakDetector` 有界窗口（默认 60 样本、上限 2000 进程）按首尾四分之一均值增长与持续性判定句柄 ≥500、子进程 ≥10、残留内存 ≥256 MB；测试覆盖单点高峰不误报、持续增长触发、忽略键过滤；详情 Sheet 展示提示与忽略按钮，设置可恢复 |
| 0.3-043 启动影响 | `StartupImpactService` 用历史中最近 `explorer.exe` 启动作为登录锚点，查询 0–120 s 进程聚合，按 CPU/内存/磁盘阈值分 High/Medium/Low，无样本 N/A；Engine 测试覆盖 High/Low/Unknown 与无历史失败；启动页影响列与详情 Sheet 显示等级与证据 |
| 0.3-044 转储/UAC 虚拟化 | `WindowsProcessDiagnosticsService`：MiniDumpWriteDump（校验身份/路径/不覆盖/失败清理/不重试）与令牌 `TokenVirtualizationEnabled` 查询/设置（权限不足结构化）；集成测试覆盖当前进程转储成功且文件非空、重复路径 `E_FILE_EXISTS`、缺失目录、PID 4 拒绝、虚拟化查询；详情 Sheet 操作带确认，`DetailSheetPanel` 补齐 props adopt 后异步签名/等待链/虚拟化结果实时刷新（Headless 测试覆盖） |
| 0.3-050 只读 CLI | `WinTask.exe --cli processes|performance|services|startup|history|diagnosis`，`--json` 输出固定 `schemaVersion=1` 信封与退出码；手动验证 processes/performance/services/diagnosis/history JSON 与错误参数；无 UI 启动 |
| 0.3-051 导出 CLI | `--cli export history --format csv|json|wtrace --output ... [--overwrite] [--no-redact]` 与 `export diagnosis --format csv|json`；默认脱敏、存在文件未传 `--overwrite` 返回 `E_FILE_EXISTS`；手动验证 CSV 行、JSON/`.wtrace` 生成与 SHA-256 返回；输出按行写入临时文件后原子替换 |
| 0.3-052 MCP 只读 | `McpProtocol`（JSON-RPC 2.0：initialize/ping/tools/list/tools/call；白名单 `list_processes`/`get_performance`/`query_history`/`get_diagnosis`；未知工具/方法、非法范围、超时、超大请求显式拒绝）+ `McpPipeServer`（`PipeOptions.CurrentUserOnly`，1 客户端，64 KB 行上限）；默认关闭，设置开启后下次启动监听；测试覆盖协议白名单与同进程管道端到端 |
| 0.3-053 门禁 | 本记录第 1–3 节；未引入服务/驱动/内核传感器；性能门禁既有探针不回退（排序 P95 1.35 ms、平滑 P95 1.84 ms、跳转 P95 14.45 ms，均 <16.7 ms）；本轮 UI 列宽拖拽/Toast/开关/详情刷新均有 Headless 回归断言 |

## 3. 性能探针

### 3.1 历史探针（`dotnet run --project tests/WinTask.Performance -c Release -- --history`）

| 指标 | 实测 | 目标 |
|---|---|---|
| 热层帧查询平均 / 最大 | 0.015 ms / 0.026 ms | ≤10 ms |
| 热层 Top 进程聚合平均 / 最大 | 0.90 ms / 8.68 ms | ≤10 ms |
| 7 天（120,960 帧 + 24 h Top-20 进程）写入 | 271 ms（后台批量） | 不阻塞采样 |
| 7 天帧查询（分桶 600 点） | 10 ms | ≤100 ms |
| 24 h Top 进程查询 | 17 ms | ≤100 ms |
| 7 天事件查询 | 1 ms | — |
| 典型库大小 | 6,144,608 字节 | 7 天典型 ≤1 GB |
| 写入完成并 GC 后私有字节增量 | 0 字节（探针测量值） | writer 内存 ≤10 MB（未单独隔离测量，见未验证项） |

### 3.2 既有探针（`dotnet run --project tests/WinTask.Performance -c Release`）

1000 行（本轮干净复测，32 逻辑处理器环境）：排序平均 0.90 ms / P95 1.31 ms；表格跳转 P95 13.00 ms / 最大 15.87 ms；平滑 P95 1.74 ms / 最大 2.55 ms；初始实现 24 行、最大 25 行；滚动相位样式元素 48.1（移除无横向滚动时的多余样式覆写后较此前 54.03 降低）。连续复测存在机器负载抖动（异常值跳转 P95 达 18.80–29.52 ms、排序 P95 10.14 ms），正常负载下与 0.2.0 基线一致（G-01 未回退）。

### 3.3 UI 交互本轮验证（Headless，65 项；另含 Windows 集成图标回退、托盘自绘菜单/监控组件与 Engine 设置存储测试）

- **列宽拖拽与无横向滚动**：进程表 960×800 断言 `ScrollController.MaxOffset.X == 0`；拖拽 CPU 列宽 +46 px 实时跟手（列宽变化与指针位移误差 ≤4 px），松手才写入 `ColumnWidths`，拖拽名称列同理；启动页发布者列 +40 px 实时跟手且 `Settings.Tables.Startup` 松手后才提交、行单元格与表头同宽；服务/连接页复用 `ManagementColumnResize` 与 `TableColumnLayout`（格线 0.5 px 舍入余量吸收子像素溢出，MaxOffset.X 为 0）。
- **性能页资源卡拖拽**：源卡使用 `Element.SetVisualOverride(VisualProps.Identity { TranslateY })` 纯合成跟手，仅纵向位移、不做横向移动；模拟 1 秒快照刷新期间透传拖拽状态、重捕获指针并重建刷卡样式，卡片继续跟手；松手后断言 `HasVisualOverride == false`、无 `transform`/`background`/`box-shadow` 内联覆盖、无 `dragging` 类，卡片位置不重叠且顺序持久化。
- **进程表头换位拖拽**：表头 DOM 始终保持持久列序（预览列序通过视觉偏移实现），被拖表头使用 `VisualProps.TranslateX` 纯合成跟手，兄弟列 150 ms 无过冲缓动让位；跨快照刷新后恢复拖拽偏移/兄弟偏移/指针捕获；落位后 FLIP 收敛且断言所有表头无视觉覆盖、无 `transform`/`background`/`box-shadow` 残留。
- **Toast 长条横幅与路径动作**：警告提示渲染为 `wt-toast warning`，含前置 `.wt-ico` 图标，宽度大于 600 px（横向长条而非小方块），`ShowToast` 按 Info/Success 3600 ms、Warning/Error 6000 ms、带动作 9000 ms 自动清除；历史导出/导入 .wtrace 的横幅包含 `wt-toast-action`“打开所在文件夹”按钮，点击后通过 `OpenFileLocation` 定位实际文件并关闭横幅（Headless 以临时文件验证导出/导入两条路径）。
- **开关默认圆角**：全项目 `.wt-switch` 统一为 Shadcn 默认 36×20 px 胶囊（`border-radius: 999px`），滑块 16 px（`left: 2px` / 展开 `18px`），覆盖设置、规则编辑器、列选择、启动页、文件占用与启动管理页。
- **去阴影与背景融合**：`--wt-shadow-card: none`，主卡片改用 1 px `--wt-border-subtle` 边框与背景层次区分；性能页侧栏与主区共用 `--wt-bg`，保留 1 px 分隔线；资源卡选中态移除外部阴影；黄金截图重新生成本地基线。
- **服务图标**：`WindowsProcessIconSource` 在 PE 图标缺失时回退到 `SHGetFileInfoW` 系统图标（`svchost.exe` 集成测试断言返回非空位图）；服务列表在图标尚未解析/无路径时渲染统一 Server 图标而非字母占位（Headless 断言两行 fallback）。
- **进程行更多按钮**：应用名单元格悬停/选中时绘制 24×24 圆角图标按钮（`palette.CardBg` + 细边框 + 3 个 3.5 px 圆点），与项目图标按钮风格一致；点击命中区调整为 `width-32..width-4`。
- **详情 Sheet 异步刷新**：`DetailSheetPanel` 实现 `PropsEqual`/`AdoptProps`，签名者/SHA-256/UAC 虚拟化/等待链在后台加载完成后无需关闭重开即可刷新；Headless 测试覆盖等待链节点、转储与虚拟化确认流程。
- **进程页诊断横幅与提醒中心**：`DiagnosisUi.BuildStrip(..., banner: true)` 为全宽横幅，严重度色条/徽章、标题/置信度/摘要、证据胶囊与说明行、横向平铺操作按钮行与关闭按钮；头部提供“显示横幅”开关与“历史警告”跳转。诊断提醒与警告/错误 Toast 记入持久化有界历史（50 条，`AppSettings.Diagnosis.History`），`设置 → 提醒` 可查看/跳转/清空并分别关闭横幅或警告 Toast；Headless 测试覆盖开关、横幅隐藏、历史保留、跳转目标、Toast 开关与静默记录；Engine 测试覆盖历史往返与归一化上限。
- **历史页统一网格**：KPI 5 卡等高；趋势图卡与事件时间线卡同高且同底；Top 进程卡与历史警告卡统一 460 px 高、同宽（右列 340 px）、同底且内部滚动；Headless 断言左右列边缘、卡片宽度与行底对齐误差 ≤1.5 px、卡片高度 >420 px。Top 进程卡显示更多行；诊断侧栏改为持久化“历史警告”列表（无数据时给出说明），每行悬停 `title` 提供完整报警内容；事件时间线点击回放后 Headless 断言图表回放标记、当前事件高亮、Top 进程切换为回放时刻数据，回放卡 `flex:none` 不再被压缩错位；暗色历史滚动容器纳入统一细滚动条规则。
- **进程页诊断横幅分级与关闭同步**：≤3 条显示单行精简全宽横幅（严重度徽章/标题/单行摘要/关键跳转按钮/关闭）；>3 条切换为最多 10 个单行标题紧凑块与 `⋯` 更多块，点击紧凑块或更多块打开提醒中心查看全部报警（Headless 用 12 条诊断验证 10 块 + 1 更多、历史 12 条与提醒中心打开）。关闭诊断横幅会关闭 `ShowBanners` 并同步 `设置 → 提醒`；关闭警告/错误 Toast 会关闭 `ShowToastWarnings`，重新开启即恢复横幅显示（Headless 验证关闭、静默记录与重新开启）。

### 3.5 体验补强第四轮（2026-12-23）

- **历史导入与来源切换**：新增 `SqliteHistoryStore.TryOpenReadOnly` 与 `AppRuntime.OpenHistoryCopy`，导入 `.wtrace` 时把数据库副本规范为 DELETE 日志模式，只读打开不生成 `-wal`/`-shm`（Engine 测试 `Read_only_imported_copy_queries_without_writing_wal_or_schema` 断言语义与零侧文件）；导入成功后自动打开只读副本并切换到历史页，显示“导入副本 · 只读”徽章、文件名与最早/最新数据时间，按跨度选择 1h/24h/7d 范围；新增“返回实时历史/追踪最新”按钮并替换“本机历史 · 实时/回放中”徽章；导入副本下清空、按进程删除与立即清理给出只读提示而不误操作本机历史。Headless `History_import_switches_to_imported_copy_and_can_return_to_live` 覆盖导入副本展示、来源标签、只读阻断与返回本机实时数据。
- **软件更新链路**：`UpdateVerifier.TryParseCurrentVersion` 接受 `0.3.0-dev` 等预发布当前版本（同主版本稳定版可升级）；`WindowsUpdateCoordinator` 下载进度 1% 粒度回报，关于页“下载中”渲染进度条与 `NN%` 文本；下载完成后校验大小、PE 头、SHA-256 与 Authenticode 策略，状态转 `Ready` 并显示“重启并更新”；`UpdaterRunner` 等待旧进程退出后替换目标 exe、启动新版并等待 1.5 s，新版存活即删除 `.old`，启动失败则回滚并启动旧版；正常启动时兜底清理遗留 `.old`。集成测试覆盖 `0.3.0-dev` → `0.3.0` 更新判断与哈希/篡改拒绝；Headless 覆盖下载中 50% 进度、Ready 与重启动作。
- **设置页逐项核查**：修复经典菜单栏下拉层 `max-height: calc(100vh - 48px)` 与打开时 `.wt-menubar` 的 `z-index: 70`，避免菜单被内容区/遮罩裁切；`ShellPage` 根节点输出 `data-wt-accent`、`data-wt-reduce-motion`、`data-wt-classic-open`，`ShellStyles` 为靛蓝/青/玫红提供浅色与深色强调色 token，`ProcessTablePalette` 同步选中/主色，`ProcessTable` 拖拽落位与 `PerformancePage` 资源落位在减少动效时跳过，CSS 全局禁用过渡/动画；桌面监控与任务栏监控由 `WindowsMonitorOverlay` 实际渲染置顶 GDI 卡片/紧凑监控条并按阈值着色，`Program` 动态创建/销毁；MCP 只读接口设置改为即时启停；托盘与监控的深色判断支持“跟随系统”。Headless `Appearance_settings_apply_accent_motion_and_classic_menu_layer` 与 Windows 集成 `Monitor_overlay_creates_desktop_and_taskbar_windows` 覆盖。
- **托盘统一设计**：右键菜单替换为自绘 GDI 卡片窗口（`WinTaskTrayMenu`），与悬停卡片共用浅/深背景、细边框、圆角、品牌 W 图块与字体层次；条目 34 px 高、悬停高亮、危险项（退出）红色态、分隔线、Esc/上下方向键/Enter 键盘操作与失焦自动关闭；点击托盘“打开/退出”与最小化窗口恢复路径补全 `WindowState.Normal`；`Tray_icon_host_creates_icon_and_hover_window` 集成断言自绘菜单窗口可见、点击调用与关闭。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；192/192 测试通过；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致。

### 3.6 视觉与交互细节打磨（2026-12-23）

- **历史页底栏高度与 20 行 Top 进程**：`--wt-hist-bottom-h` 由 460 px 提升至 820 px，Top 进程卡与右侧历史警告卡继续共用同一网格行高；Headless `HistoryPage_default_bottom_fits_twenty_top_processes_and_matches_warning_height` 填入 20 个进程断言卡片高度 ≥800 px、左右两卡高度一致、第 20 行底边不超过表格可见底边。
- **历史警告悬浮提醒**：历史页右侧每条警告行改为自定义浮动 tip（`.wt-warn-history-tip`，位于卡片内绝对定位、深/浅色主题与弹层阴影统一），仅显示标题与完整摘要纯文本，不包含按钮/跳转信息，也不再叠加原生 `title` 提示；指针进入行时显示并自动在上/下方夹取位置避免溢出卡片。Headless `HistoryPage_warning_row_hover_shows_floating_text_tip_without_actions` 通过真实指针移动验证显示、完整文本与无跳转词；设置页提醒中心仍保留原生 title 作为键盘/无障碍补充。
- **关于页矢量图标**：新增 `WtIcons.BrandMark` 矢量 SVG 与 `UiKit.BrandMark`，关于页 Hero 图标由 128 px 位图改为矢量渲染并移除 `box-shadow`，消除透明边缘缩放产生的白边/背景差；重新生成黄金截图核对。
- **设置页导航配色统一**：`.wt-settings-nav` 背景由 `--wt-muted` 改为 `--wt-card` 并增加 1 px `--wt-line` 右侧分隔；激活项使用 `--wt-primary-soft` 与加粗文字，浅/深色下与内容区保持同色系、低反差区分。
- **进程列表表头**：表头高度 36→42 px（含底部 1 px 边框共 43 px），字号 12→13 px、字重 550/600，`--wt-table-head` 浅灰 `#f3f3f4`/深色 `#1c212a` 与 `--wt-table-head-hover` 悬停态，底部边框 `1px solid var(--wt-border)` 分隔内容；拖拽插入标记高度与表头提示位置同步更新，无横向滚动与拖拽测试保持通过。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；194/194 测试通过；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.7 交互与动效统一（2026-12-23）

- **历史警告气泡提醒**：历史页右侧警告的悬浮提示改为位于警告卡片左侧的纯文字气泡（`right: calc(100% + 10px)`、296 px 宽、右侧小三角指向行、圆角/边框/浅阴影），仅显示标题与完整摘要文本，无按钮/跳转信息，不遮挡右侧警告列表；卡片改为 `overflow: visible` 允许气泡浮在 Top 进程区域上方，位置按行中心自动夹取。Headless 断言气泡在卡片左侧显示且文本完整。
- **进程列表列拖动**：表头拖动改为在表根元素捕获指针并提供表根 `OnPointerMove/Up/Cancel` 兜底，鼠标移出表头区域仍持续跟踪；拖动期间除表头跟手外，`ProcessTablePainter` 将被拖动列的全部可见单元格以 `DragColumnOffsetX` 跟随指针绘制在最上层（含不透明行背景与左右边框），其他列实时让位到落位槽，松手提交 `MoveColumnTo`；取消 `Esc` 后强制重算当前视口布局恢复列宽位置。新增当前快照刷新与越界拖动/取消测试。
- **列宽拖动重写**：`ProcessTableLayout.Compute` 新增 `ApplyDrag` 算法：从当前有效列宽基线出发，向右拖动即增加、向左即减少，拖动列严格跟随指针增量；非 Name 列变宽优先吸收 Name 列弹性宽度，Name 达最小后按比例收缩其余数据列；Name 列边界拖动对称收缩/扩展其余列；所有可见列（含 Name/状态/CPU/内存/磁盘/网络/GPU/电源等）均可拖动；拖动后重置双击自适应计时，避免连续拖动被误判为双击自适应。Headless 新增方向/Name 不塌缩/多列与根指针越界测试。
- **应用/后台分组行**：`ProcessTablePalette` 新增 `SectionBg = CardBg`，分组标题行不再填充深色 `Muted` 横行；改为无填充（与行背景一致）+ 顶部内缩 1 px `BorderSubtle` 分隔线 + `Fg2` 标签，保留应用组行的极浅 `GroupBg` 层级，视觉接近 Windows 任务管理器的轻量分组标题。
- **统一动效与减少动效**：新增全局动效 token `--wt-motion-fast: 120ms`、`--wt-motion-base: 160ms`、`--wt-motion-layout: 180ms`、`--wt-ease-standard: cubic-bezier(0.2,0,0,1)`、`--wt-ease-out: cubic-bezier(0.22,1,0.36,1)`；表头/资源卡重排统一 180 ms ease-out，开关/滚动条/卡片与通用交互控件统一 120–160 ms；菜单、Toast、页面切换、图表刷新、行悬停绘制保持即时。`data-wt-reduce-motion="true"` 与 `prefers-reduced-motion` 将三段时长归零并保留全局 `transition/animation: none`，代码侧表头/资源拖动让位与落位 FLIP 在减少动效下直接跳过，拖动仍跟手且位置即时生效。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；196/196 测试通过；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.8 表头任务管理器风格与警告气泡收口（2026-12-23）

- **表头重做**：进程表头高度提升到 54 px（含 1 px 底部边框共 55 px），改为 Windows 任务管理器式两行布局：带系统汇总的列上方 16 px 粗体汇总值、下方 13 px 列标题与排序箭头（DOM 顺序仍为标题在前以保持既有可访问性与测试语义）；列间加入 13 px 内缩的 1 px 竖向分隔线；表头底部只保留一条 `--wt-border-subtle` 细线并移除分组标题行顶部分隔线，避免表头/内容边框重叠加深。
- **拖动/排序/列宽交互**：表头拖动、排序与列宽边界分工明确：拖动表头整列跟随指针、点击表头排序、拖动边界调整列宽；列宽边界增加点击阻止避免拖动后误触排序；拖动/取消后的点击抑制在布局帧后自动释放，避免下一次表头点击被吞；列宽继续按指针左右方向自然增减（上一节算法）。
- **历史警告气泡**：提示框宽度调整为 320 px 独立气泡（不再与原卡片同尺寸），标题/摘要使用更高优先级规则覆盖全局 `white-space: nowrap`，长文本按宽度完整换行不溢出；页面级指针移动/离开与列表/行离开共同驱动隐藏，鼠标移出当前警告行即关闭提示，不再常驻。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；196/196 测试通过（Headless 66）；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.9 全列交互、任务栏切换与统一动效（2026-12-23）

- **全列排序/换位/列宽**：`ProcessColumnLayout.NormalizeOrder`/`MoveColumn` 与 `AppModel.MoveColumnTo` 移除名称列锁定，所有可见列（含名称列）均可点击表头排序、拖动表头换位、拖动边界调整宽度；表头点击排序改为在 `EndColumnDrag` 的无拖动分支显式 `ToggleSort`，不再依赖指针捕获后的 Click 合成，避免捕获根元素后点击排序失效；列菜单与列管理对话框同步允许名称列移动。`ProcessTable` 按 Name 当前实际位置计算折叠箭头/更多按钮命中区，`ProcessTablePainter` 移除冻结名称列假设，按列顺序绘制全部列与拖动列覆盖层。Headless 新增全列点击排序、Name 拖动换位测试。
- **任务栏点击切换**：新增 `WindowsWindowBehavior` 子类化主窗口处理 `WM_SYSCOMMAND`：`SC_MINIMIZE` 显式 `ShowWindow(SW_MINIMIZE)`、`SC_RESTORE` 恢复最小化窗口，补齐无 `WS_MINIMIZEBOX` 的无边框窗口“点击活动任务栏图标最小化、再次点击恢复”的行为；`SingleInstanceGuard.ActivateExistingWindow` 同步实现前台点击最小化/最小化恢复/后台激活三态，保持常规窗口切换逻辑。集成测试创建真实 Win32 窗口验证 `SC_MINIMIZE`→Iconic 与 `SC_RESTORE`→恢复。
- **统一动效与总开关**：新增页面切换入场（淡入 + 3 px 上移 160 ms）、弹层入场（遮罩淡入 120 ms + 对话框 6 px/0.985 缩放淡入 160 ms）；仅在真实自动刷新会话且未开启“减少动效”时触发，首开识别避免每次数据刷新重复播放；菜单/Toast/数据刷新/行绘制保持即时。`减少动效` 开关作为统一总开关：CSS token 归零 + keyframes 禁用 + 代码侧列表重排/落位动画跳过；设置说明与英文翻译同步更新。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；198/198 测试通过（Headless 66、Windows 集成 40）；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致。

### 3.10 列宽方向修正与表头视觉收敛（2026-12-23）

- **列宽拖动方向修正**：重写 `ProcessTableLayout.ApplyDrag`，拖动列右边界时左侧所有列（含名称列）位置与宽度固定、被拖列右边界严格跟随指针，空间由右侧列按比例吸收/让位；列收缩后右侧列保持宽度、末尾留白，不再反向推动被拖列左边界。新增显式列宽布局模式（所有可见列都持久化宽度后精确恢复，含名称列），松开后不因名称列自动填充导致列位回弹；`ApplyColumnWidths`/`OnResizePointerUp` 同步持久化名称列宽度。Headless 断言拖动时左边界固定、名称列不变、宽度随指针方向变化。
- **指针捕获恢复**：表头拖动捕获目标恢复为表头单元格、列宽拖动恢复为边界手柄，表根级 `OnPointerMove/Up/Cancel` 仍保留为表内兜底，解决真实窗口中根节点捕获与点击/拖动事件不一致的问题；表头点击排序在无拖动的抬起路径显式触发并保留列管理对话框按当前列顺序展示。
- **表头字体收敛**：新增 `--wt-table-head-fg`/`--wt-table-head-strong` token（浅色 `#5b5c65`/`#3f4048`，深色 `#98a1b2`/`#c7cedb`），列标题 13 px/500、汇总值 15 px/600，降低过粗过黑与整体不协调感；表头浅灰底保持 `#f4f4f5`。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；198/198 测试通过（Headless 66、Windows 集成 40）；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.11 关于页仓库链接与经典菜单勾选图标（2026-12-23）

- **关于页 GitHub 地址对齐**：项目卡片头部改为不换行 flex，`.wt-about-anchor` 改为右侧对齐的轻量链接胶囊（`margin-left:auto`、最大宽度 62%、24 px 高、圆角 6 px、默认背景与卡片同为 `--wt-surface` 且无可见边框，仅悬停显示主色浅底、单行省略），链接边缘与卡片内容右边界对齐，不再越出内边距或基线错位。
- **经典菜单勾选图标**：`BuildMenuItems` 的勾选项由 Unicode `✓` 文本改为 `WtIcons.Check` 矢量图标（14 px，Lucide 几何），占位宽度同步 14 px；移除未使用的 `.wt-menu-item.checked::before` 文本伪元素，修复菜单勾选标记渲染变形/过小问题。Headless 断言视图菜单勾选项均为 `.wt-ico.wt-menu-check` 且不含 `✓` 文本。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；198/198 测试通过（Headless 66、Windows 集成 40）；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.12 全局视觉设计系统统一审查（2026-12-23）

- **审查范围**：基于重新生成的 42 张黄金截图做全局对照（进程/性能/服务/启动/连接/历史配色、详情 Sheet、硬件 Sheet、设置/关于/法律、命令面板、列选择/高级设置、右键菜单、960×600/1024×768/1280×800/1600×900/200% DPI/暗色/高对比）。确认主色、语义色/热图、深浅/高对比、动效 token 与基础卡片语言已统一；发现并修复管理页表头、半径、浮层阴影、按钮尺寸、字重分级、焦点态六处不一致。
- **表格体系统一**：服务/启动/连接 `.wt-mt-head` 由白底 36 px 改为与进程表一致的浅灰表头带 `--wt-table-head`、38 px 高、1 px `--wt-border-subtle` 底部边框、12 px/500 `--wt-table-head-fg`、列间内缩竖向细分隔线与悬停色；历史页表头同步为浅灰表头带 + 细分隔线 + 12 px/500；卡片标题统一 13 px/600、统计卡标题 12→13 px。
- **圆角/阴影/遮罩规范**：定义 `--wt-shadow-control`、`--wt-shadow-lift`、`--wt-shadow-sheet`、`--wt-shadow-sheet-bottom`、`--wt-scrim`、`--wt-scrim-soft`、`--wt-focus-ring`（浅/深色各一套）；对话框/设置/命令面板/法律文档统一 10 px 圆角与 `--wt-shadow-pop`，卡片 8 px，内层磁贴/列表块 6 px，按钮/输入/搜索/下拉/图标按钮 6 px，菜单/命令项 5 px；Sheet、Toast、列幽灵、开关/分段控件与资源卡抬升阴影全部接入 token，遮罩统一 `--wt-scrim`（命令面板用 soft）。
- **控件与字体层级**：主按钮/小按钮统一 24 px 高、12 px 字（移除关于页 25/26 px 特例）；按钮字重 500，分段/选项激活字重 600；关于卡片/发布标题、行标题统一 600 字重；`wt-kv-value` 数字统一等宽数字；法律文档标题统一 15 px/650；列管理列表增加底部留白。
- **交互反馈统一**：按钮/图标按钮/标签/菜单项/导航/命令项/分段/选项/管理行/历史行/输入搜索补齐统一 `:focus-visible` 2 px 主色内描边与颜色过渡；输入框/下拉框 focus 统一主色边框 + 3 px 主色柔环；关于页仓库链接胶囊圆角统一 6 px。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；198/198 测试通过（Headless 66、Windows 集成 40）；`GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致。

### 3.13 全项目中英文界面审计与专业翻译（2026-12-23）

- **审计范围**：逐项扫描 `WinTask.UI` / `WinTask.Engine` / `WinTask.Windows` / `WinTask.Storage` / `WinTask.Desktop` 中用户可见中文字符串，覆盖六页签与全部弹层/Sheet/菜单、设置全部分类、关于/法律/快捷键/新任务、历史页实时/导入只读副本/回放/观察、诊断横幅与历史警告、确认对话框、规则编辑与回滚、服务/启动/连接/文件占用、进程详情诊断（签名/哈希/等待链/UAC 虚拟化/窗口/承载服务/泄漏提示）、剪贴板 TSV/详情、托盘与桌面/任务栏监控、更新状态、CLI 输出与 MCP 工具描述。
- **翻译体系完善**：`en.txt` 从 1,248 条扩充至 2,065 条，清理重复与过时条目，统一“cancelled→canceled”等拼写与术语；修复同词多语境误译（`启动` 导航 Startup vs 动作 Start、`应用` Apply vs Apps、`进程` 单复数、服务启动类型 Disabled vs 按钮 Disable），新增 `Loc.T(text, context)` 语境限定翻译；移除会误拆长句的泛化模板，改为按片段翻译组合文本（诊断标题/摘要 aria、历史事件、行 aria、规则摘要等）；剪贴板 TSV/详情逐字段本地化；补充引擎诊断/历史事件/规则/启动影响、Windows 操作结果与错误、Storage 历史错误等英文。
- **英文布局适配**：设置对话框加宽至 780 px、导航 194 px 以完整显示 “Startup & background”；服务/启动/连接列默认宽度按英文标签调整并保留用户拖拽/持久化；管理表单元格文本增加省略号容器，修复 “Automatic (Delayed Start)”、描述与组列文字溢出/碰撞；详情统计副文本允许换行；英文模式 42 张黄金截图核对无截断错位。
- **CLI 与 MCP**：`--cli` 新增 `--lang zh|en|system`（默认跟随系统），帮助、查询表格、错误、诊断/历史文本与 JSON 可读字段按语言输出；MCP 工具描述改为专业英文。
- **门禁**：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；199/199 测试通过（Headless 67，新增 `English_mode_localizes_clipboard_exports_and_context_labels` 与 CLI `--lang` 解析断言）；扩展 `GoldenShots --check-english` 通过；42/42 黄金截图重建并逐像素一致；NativeAOT 发布与冒烟、CLI 中英文命令验证通过。

### 3.14 依赖升级与全局性能优化（2026-12-23）

- **依赖升级**：AwAUI 0.3.8 → **0.3.11**（全部子包与锁文件同步）、TUnit 1.95.9 → **1.95.10**、`WinTask.Storage` 显式引用原生 `SQLite` **3.55.0**（传递自 `Microsoft.Data.Sqlite` 11.0.1 的 3.53.4 → 3.55.0）；`SQLitePCLRaw` 3.0.5、`Microsoft.Data.Sqlite` 11.0.1 为当前最新；`dotnet list package --vulnerable --include-transitive` 全项目无已知漏洞；测试期传递包约束见 ADR-0027 §未验证项。
- **采样首拍与稳态**：`PdhGpuSource`/`DiskMetricsSource` 首次 PDH 会话注册改为后台初始化，首拍返回拓扑/适配器并保持 N/A（GPU `IsReady=false` 时进程 GPU 指标不伪造 0），后台就绪后自动恢复；`SamplingCoordinator` 独立源并行读取与同步快路径。临时源探针：进程首拍 25.1 ms/稳态约 4 ms、网络首拍 17 ms/稳态约 4–5 ms、磁盘首拍 14.2 ms/稳态 0.1 ms、GPU 首拍 7.4 ms/稳态 0 ms；完整采样首拍 62–71 ms → **约 39 ms**（改造前含磁盘 PDH 阻塞为约 595 ms），稳态 8–10 ms → **约 4.4 ms**；AOT 探针 `snapshotP95Ms` 从约 550 ms 降至 **16.7–18.2 ms**。
- **内存安全修复**：`NativeProcessSnapshotSource` 查询与解析合并到同一 `fixed` 作用域，避免并行采样引起 GC 移动缓冲区后内核写入的 `UNICODE_STRING` 指针悬空；修复前 AOT 启动探针 5 次中 3 次间歇性 Access Violation，修复后连续多轮启动/探针无崩溃。
- **UI 与刷新**：`ShellPage` 订阅采样发布事件并投递到 UI 调度器（去除最多 200 ms 轮询延迟）；`AppModel` 缓存视图行/可见列、顺序映射惰性化与值类型键；`ProcessTable` 仅构建可见列幽灵/提示节点；`ProcessTablePainter` 热列最大值与单元格文本缓存；`ProcessMetadataService.Snapshot()` 复用版本化字典；`SourceHealthTracker.SnapshotAll()` 按规范源顺序排序以消除并行读取导致的健康顺序抖动；`PerformanceHistory`/`NetworkMetricsSource`/`ProcessMetricsTracker` 复用集合；`MetricFormatter` 改用 `string.Create`。新增 Engine 测试 `Metrics_tracker_keeps_gpu_na_until_source_is_ready_then_reports_ready_zero`。
- **AOT 启动探针（最终产物，`tests/WinTask.StartupProbe`，3 s）**：
  - `--software` 5 次：热启动平均 **108.0 ms** / P95 **113.0 ms**（新产物首次启动受系统扫描影响约 1.67 s，随后预热轮次 102.7–113.0 ms；最终产物复测 106.5–140.5 ms，受系统负载波动但均 ≤150 ms 门禁）；`mainToReady` 约 47.7–69.0 ms；UI tick P95 **0.05–0.07 ms**；工作集 106.3–107.3 MB、私有约 69–71 MB（详细探针 106.9 MB / 70.8 MB；`gcLive` 10.3 MB）。
  - 默认 D3D11 3 次：热启动平均 **103.3 ms** / P95 **103.6 ms**；工作集 129.4–130.4 MB；UI tick P95 0.05–0.06 ms（单轮出现 3.62 ms 抖动）。
  - 对比 0.3.11 优化前基线：快照 P95 约 550 ms → 约 17 ms；首采样约 595 ms → 约 39 ms；稳态采样约 9 ms → 约 4.4 ms；热启动 P95 在 103.6–140.5 ms 区间波动（基线 102.9–112.0 ms，均在 ≤150 ms 门禁内）；工作集与基线 105.3–105.6 MB / 128.3–128.6 MB 持平略增 1–2 MB（未降低，见未验证项 8）。
- **性能探针（`tests/WinTask.Performance`，1000 行/30 次）**：排序平均 0.891 ms / P95 1.316 ms / 最大 5.989 ms；表格挂载 398.8 ms；跳转帧 P95 **13.067 ms** / 最大 17.77 ms（基线 P95 14.041 ms）；平滑帧 P95 2.372 ms / 最大 2.525 ms；`JumpPhases` Style 1.497 ms / Layout 0.368 ms / Paint 2.612 ms / Commands 39；跳转帧与绘制阶段较基线（14.041 ms / 3.125 ms）改善，排序/平滑/挂载在噪声范围内。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**201/201 测试通过**（Domain 15、Engine 78、Windows 集成 40、UI Headless 68）；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致；`dotnet list package --vulnerable --include-transitive` 无已知漏洞；NativeAOT 发布 `WinTask.exe` **24,573,952 字节**；`WinTask.AotSmoke` 通过；AOT CLI `processes --json --limit 5`、`performance --json` 退出码 0 且输出 `schemaVersion=1` 真实数据。

### 3.15 标签切换与管理表内存优化（2026-12-23，ADR-0028）

- **现象复现**：用户预览进程切换标签后工作集 **225.7 MB** / 私有 **218.1 MB**（初始约 105–107 MB）；脚本化全标签 AOT 巡检 `gcLive` 47.4 MB、`Element` 10,730、`Fiber` 9,304、`ScrollController` 7,760、`shapeCache` 1024、`iconProcessCount` 356。
- **根因定位（CoreCLR 转储 + `gcroot`）**：
  1. `ServicesPage`/`StartupPage`/`ConnectionsPage`/`AboutPane` 的持久 `ScrollController` 在页面卸载后仍持有旧滚动元素；AwAUI `ScrollController._element` 保留整棵旧 Element/RenderBox/LayoutNode/TextLayout/行闭包树（服务/连接约 300/850 行），是切页后内存不回落的主因。
  2. 管理表把全部行渲染为完整 DOM，并在每秒快照 tick / 连接 2 秒刷新时整表重建；图标请求覆盖全部服务/连接路径。
  3. `ShellPage.BuildCore` 顶层读取 `Snapshot.Value`，每个快照 tick 重建整个壳层、状态栏、工具栏、详情宿主与页面载体；即使存活对象不大，持续约 1 MB/s 分配使 GC 提交堆抬升（空闲 40 s 工作集 112.8→129.8 MB）。
  4. `LeakDetector` 每进程立即分配 60 个样本数组并在每轮诊断新建字典/集合。
- **修复**：
  - 页面卸载时替换 `ScrollController`、解除事件订阅并在重新挂载时恢复滚动偏移；清理 `PerformancePage`/`HistoryPage` 的临时元素引用。
  - 新增 `ManagementVirtualizer`：服务/启动/连接页只挂载可见行 + 6 行 overscan（固定 32 px 行高 + 上下 spacer 保持滚动范围），连接页按分组/折叠结果扁平化；`ManagementScrollKey` 先纳入窗口再 `ScrollIntoView`；新增 Headless 测试 `ServicesPage_virtualizes_large_lists_and_recycles_rows_on_scroll`（240 行）。
  - `ShellPage` 顶层不再读取快照；拆出 `StatusBarView`、`DetailSheetHost`（详情关闭时不读取快照）、`ProcessToolbarView`（仅在 UI/诊断变化时重建）；调色板打开时才读取快照。
  - 页面切换后 2.2 s 去抖收缩 + 每 15 s 检查、自上次收缩累计分配 ≥28 MB 时触发 `TrimMemory + aggressive GC`。
  - `LeakDetector` 样本数组 8→60 按需增长、复用字典/集合、每轮清理退出进程窗口。
- **实测（最终 AOT `WinTask.exe` 24,573,952 字节）**：
  - `StartupProbe --software` 5 次：工作集 **62.7–68.3 MB**（原 105–107 MB），热启动平均 111.5 ms / P95 118.8 ms，UI 壳层 tick P95 0.04 ms。
  - `StartupProbe` 默认 D3D11 3 次：工作集 **90.6–91.6 MB**（原 128–130 MB），热启动平均 116.9 ms / P95 127.3 ms，UI 壳层 tick P95 0.05 ms。
  - 全标签巡检（`--probe-tour`，42 s，外部 300 ms 采样）：峰值 **91.3 MB 工作集 / 56.1 MB 私有**（原 225.7 MB / 218.1 MB）；结束时 86.0 MB / 50.5 MB；`gcLive` **14.9 MB**（原 47.4 MB）、`shapeCache` 24（原 1024）、`iconProcessCount` 72（原 356）、`memoryTrimCount` 7。
  - 空闲进程页 40 s：工作集 62.9→76.1 MB（峰值 75.0 MB；优化前同场景 112.8→129.8 MB）；收缩后 80.6 MB / 44.9 MB 私有（最小化测试）。
  - CoreCLR 转储：`ScrollController` 7,760→108、`Element` 10,730→196；旧页面元素树已释放。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**201/201 测试通过**（Domain 15、Engine 78、Windows 集成 40、UI Headless 68）；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致；NativeAOT 发布 24,573,952 字节；AotSmoke 与 CLI 冒烟通过。

### 3.16 NativeAOT 单文件内嵌 SQLite 原生库（2026-12-23，ADR-0029）

- **问题**：0.3.0 引入 SQLite 后 NativeAOT 发布目录出现旁置 `e_sqlite3.dll`；仅复制 `WinTask.exe` 打开历史库会因找不到原生库报 `TypeInitializationException`，破坏单文件交付承诺。NativeAOT 不支持 CoreCLR 单文件打包器的 `IncludeNativeLibrariesForSelfExtract`（.NET 团队明确未为 AOT 实现），SQLite 包也未提供 Windows 静态库。
- **实现**：`WinTask.Storage.csproj` 通过 `SQLite` 包的 `GeneratePathProperty` 内嵌对应 RID 的 `e_sqlite3.dll`（`win-x64`，预留 `win-arm64`）为 `WinTask.Storage.Native.e_sqlite3.dll`；新增 `SqliteNativeLoader`：开发/测试输出优先加载旁置或 `runtimes/<rid>/native` 原生库；单文件运行时计算内嵌资源 SHA-256，释放到 `%LOCALAPPDATA%\WinTask\native\<sha256>\e_sqlite3.dll`（临时文件写入 + 校验 + 原子替换，复用同哈希文件，损坏自动重写），再 `NativeLibrary.Load` 预加载，使 SQLitePCLRaw 的 `DllImport("e_sqlite3")` 命中已加载模块；加载失败返回结构化失败并降级历史功能。`WinTask.Desktop` 的 AOT 发布目标从 `ResolvedFileToPublish` 移除旁置 `e_sqlite3.dll`。
- **启动清理（严格白名单）**：新增 `LocalDataCleanup.RunOnStartup()`，在 GUI 启动时仅清理 WinTask 自有精确命名：根目录超过 1 小时的 `settings.json.tmp-<32 位小写十六进制 GUID>` / `rules.json.tmp-<32 位小写十六进制 GUID>`；`native` 各哈希目录内超过 1 小时的 `e_sqlite3.dll.<32 位小写十六进制 GUID>.tmp`；以及 `native` 下 64 位小写十六进制旧哈希目录（仅当为普通目录、不含子目录/重解析点且只含 `e_sqlite3.dll` 或上述临时文件时逐个删除文件再删空目录，遇到意外内容整体跳过）。`native` 根或子目录为重解析点时跳过；占用/无权限时忽略并下次重试；清理数量写入启动日志，失败不阻塞启动。新增 Engine 测试覆盖 1 小时阈值、旧哈希目录删除、当前/非哈希/含额外文件或子目录的目录保留，以及近似文件名（非 GUID、非目标前缀、大写、非法 native 临时名）全部保留。
- **验证（最终 AOT `WinTask.exe` 26,633,728 字节）**：
  - 发布目录无 `e_sqlite3.dll`；exe 较此前 24,573,952 字节增加约 2.0 MB（对应 `e_sqlite3.dll` 2,048,512 字节、资源对齐与清理代码）。
  - 仅复制 `WinTask.exe` 到临时目录、全新 `%LOCALAPPDATA%`：`--cli history --db <历史库> --json --range 1h` 返回 `ok:true`，释放 `native/5b003f2b.../e_sqlite3.dll`，SHA-256 与 NuGet `SQLite` 3.55.0 原生库一致；人为破坏释放文件后再次运行自动恢复正确哈希并查询成功，无 `.tmp` 残留。
  - 同条件 `--software --probe-output ... --probe-seconds 4` GUI 启动探针退出码 0，`mainToReadyMs=40.78–78.00 ms`，生成 `history.sqlite`、释放原生库，日志无历史库错误；`StartupProbe --exe artifacts/publish/win-x64/WinTask.exe --runs 2 --probe-seconds 3 --app-args "--software"` 预热轮工作集 63.9 MB / 私有 34.6 MB、热启动 104.7–109.1 ms（首轮含首次释放/建库为 114.0 MB），与 ADR-0028 基线一致。
  - 启动清理实测（独立 exe + 全新 `%LOCALAPPDATA%`）：预置 2 小时前合法 `settings.json.tmp-<guid>` / `rules.json.tmp-<guid>`、10 分钟前合法临时文件、旧哈希目录 `native/aaa…/e_sqlite3.dll`、含 `user-note.txt` 的旧哈希目录 `native/bbb…`、当前哈希目录内过期/最近/非法 native 临时文件与 `user-note.txt`、以及 `settings.json.tmp-not-a-guid` / `notes.tmp-<guid>` / 大写 GUID 近似文件。启动后日志 `已清理过期临时文件 3 个、旧原生库目录 1 个`：仅 2 个合法根目录临时文件、1 个过期 native 临时文件与 `aaa…` 目录被删除；近期文件、含额外文件的 `bbb…` 目录、当前目录内 `e_sqlite3.dll`/用户文件与所有近似文件名均保留，`settings.json` 无影响，当前 `e_sqlite3.dll` 重新释放成功。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**203/203 测试通过**（Domain 15、Engine 80 含 `Storage_embeds_sqlite_native_library_for_single_file_release` 与 `Startup_cleanup_removes_stale_temp_files_and_obsolete_native_versions`、Windows 集成 40、UI Headless 68；使用 `--max-parallel-test-modules 1`）；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致；AotSmoke 与 CLI 冒烟通过。默认跨模块并行运行时既有自转储集成测试 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 出现一次 `MiniDumpWriteDump` 失败/挂起，单独运行与顺序模块运行稳定通过；该测试与本改动无关、未修改。

### 3.17 清理策略配置、启动更新检查与更新流程加固（2026-12-23，ADR-0030/ADR-0031）

- **清理策略（ADR-0030）**：
  - 设置页新增“清理”分类：清理时机（启动时（推荐）/退出时/启动与退出时/定时清理/仅手动）、残留判定时间（10 分钟/1 小时/24 小时/7 天）、定时清理间隔（1/6/24 小时，仅定时显示）、清理旧版 SQLite 原生库开关、立即清理按钮；说明严格白名单（仅 `settings.json.tmp-<GUID>`、`rules.json.tmp-<GUID>`、`e_sqlite3.dll.<GUID>.tmp` 与仅含自有文件的旧哈希目录）、不触碰历史/导出/导入/设置/日志/其他用户文件、后台执行与失败跳过，并提示策略/阈值修改在下一次对应时机生效。
  - 调度：启动清理改为窗口就绪后 1.5 s 在后台线程执行（不再位于启动关键路径）；退出清理在 `RunGui` finally；定时清理由每 15 s 检查的定时器在达到间隔后后台执行；手动清理通过 `AppRuntime.LocalDataCleanup` 后台执行并 Toast 提示数量；`LocalDataCleanup` 内部加锁串行化，非法/非正阈值回退 1 小时。
  - 实测（AOT 独立 exe + 全新 `%LOCALAPPDATA%` 预置 2 小时前合法 `settings.json.tmp-<guid>`）：
    - 默认启动（`OnStartup`）：文件被清理，日志 `cleanup: 已清理过期临时文件 1 个、旧原生库目录 0 个`（在窗口就绪后约 1.6 s 的后台任务中完成），`mainToReadyMs=89.79 ms`；
    - 仅手动（`trigger=4`）：文件保持 `KEPT`、无自动清理日志，`mainToReadyMs=50.62 ms`；
    - 退出时（`trigger=1`）：运行期间保持，进程退出前清理并写日志，`mainToReadyMs=50.22 ms`。
  - 结论：启动清理在后台执行且不在窗口就绪路径中，不会造成启动卡顿；实际清理毫秒级完成。
- **启动更新检查与提醒（ADR-0031）**：
  - 新增设置 → 更新：启动后检查更新（默认开启）、启动检查延迟（5/15/30/60 秒，默认 15 秒）、关闭后仍可手动检查；明确仅访问 GitHub Releases、不发送遥测/设备标识。
  - 窗口就绪后按延迟启动一次性定时器（probe 模式跳过），到点且设置开启时调用 `CheckForUpdatesOnStartupAsync()`；发现新版本打开更新提醒浮层：Available（下载并更新/取消，取消记住 `DismissedVersion`，同版本下次启动不再自动提醒）、Downloading（进度条与百分比/取消下载）、Ready（签名/未签名说明、重启并更新/稍后）、Failed（重试下载/关闭）、Installing；Esc 可关闭；Taken/手动检查不弹提醒。
  - Headless 测试新增 `Startup_update_check_prompts_download_progress_and_restart`、`Startup_update_cancel_remembers_dismissed_version_and_manual_check_has_no_prompt`，覆盖提醒、50% 进度、取消下载、重启/稍后、取消记住版本与手动检查。
- **更新流程审查与加固（ADR-0031）**：
  - 移除 `Program.Main` 启动时提前删除 `WinTask.exe.old`；`.old` 只在更新器健康检查通过后删除，保障新版本启动早期失败时可回滚。
  - `UpdaterRunner.Apply`：等待父进程 15 s → 校验哈希与签名策略 → 替换；任何早期/替换失败在 `launchTarget` 时重启旧版本；成功后等待新版本 5 s：存活或正常退出（ExitCode 0）视为成功并清理 `.old`，否则回滚并重启旧版。
  - `WindowsUpdateCoordinator.DownloadUpdateAsync` 增加 `Version`/`TagName` 稳定 SemVer 一致性与资产 URL tag 归属校验；既有 SHA256SUMS/资产 digest/大小/PE/SHA-256/Authenticode 策略保持不变。
  - 真实 AOT 更新器自替换端到端（临时目录复制当前 `WinTask.exe` 为目标与包，运行 `WinTask.exe --updater <pkg> --target <target> --sha256 <hash> --wait-pid 0`）：`updater_exit=0`，目标 exe 哈希与包一致（`0e948f98…`），`.old` 与包均已清理，替换后 WinTask 窗口响应正常（随后测试关闭进程）。
  - 测试：Windows 集成新增版本/tag 不一致拒绝与早期校验失败不改目标断言；Headless/Engine 覆盖见上；English scan 扩展 cleanup/update 设置、定时清理选项与更新提醒各状态（Available/Downloading/Ready/Failed）均无未翻译中文。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**207/207 测试通过**（Domain 15、Engine 81、Windows 集成 40、UI Headless 71；使用 `--max-parallel-test-modules 1`）；`GoldenShots --check-english` 通过；42/42 黄金截图逐像素一致（本地基线已更新新增设置导航与 About 文案）；AotSmoke 与 CLI 冒烟通过。

### 3.18 应用视图分组口径与分区策略（2026-12-23，ADR-0032）

- **背景**：WinTask 与 同类任务管理器 应用统计不一致（ZCode 14 个 `ZCode.exe` vs 进程树 40 个进程排除 13 个 `conhost.exe`；Magpie 拆分 `magpie.exe`/`magpie-bun.exe`/7 个 `msedgewebview2.exe`），根因是 WinTask 旧规则按可执行文件名聚合、同类任务管理器 按应用进程树聚合。
- **实现**：
  - `ProcessTableSettings` 新增 `GroupingMode`（默认 `AppIdentityTree`；可选 `ExecutableName`）与 `PartitionMode`（默认 `Sections`：应用/后台进程/Windows 进程；可选 `Unified` 统一列表），`Normalize()` 对非法枚举回退默认并持久化；设置页新增“进程”分类（13 分类）提供两个 ChoiceRow 与归属规则/统一列表说明，即时生效。
  - `ProcessViewLogic` 新增确定性树分组：可见窗口非系统宿主作为应用入口并按身份合并（`MainWindow`）；沿有效父子链（父创建时间不晚于子）遍历后代（同身份 `SameExecutable` / 异身份 `ChildProcess`），排除系统宿主名单（`conhost`、`RuntimeBroker`、`svchost` 等，带/不带 `.exe` 归一化）、拥有独立可见窗口且身份不同的子进程与 Explorer 启动边界；所有前台组遍历完成后再补挂剩余同身份进程（祖先属于其他应用组时不补挂，Explorer 边界例外）；剩余非系统进程树 ≥2 成员形成后台组（`GroupRoot`/`SameExecutable`/`ChildProcess`），否则独立行；组 key 冲突追加 ` (PID)`/`#N`；组汇总仅累加有效数值（缺失不按 0）、电源取最高档、成员按当前排序稳定排列；搜索匹配组名/根保留整组，否则只保留匹配成员并展开；折叠状态保留。
  - `ProcessGroupReason` 接入视图/UI：展开成员行名称后显示短原因（如 `· 子进程`），无障碍标签追加完整归属原因，详情 Sheet 显示分组与归属原因（子进程附父 PID），分组菜单/结束进程树/复制 TSV 通过 `GetGroupMembers` 使用折叠状态下的完整成员（TSV 新增“归属原因”列）；旧 `ExecutableName` 口径保留并支持统一列表。
  - 英文翻译新增该分类、选项、说明、原因与 TSV 表头；`GoldenShots --check-english` 分类扫描新增 `process`。
- **设计结论（回答两种策略是否科学）**：用户提出的两种显示策略对应“应用身份 + 进程树 × 分区/统一列表”；拆为两个正交设置比写死两个互斥预设更科学：分组口径与是否分区互不耦合，且可与保留的 `ExecutableName` 自由组合。统一列表只去掉分区标题，不强行合并不相关进程（系统宿主与独立后台仍独立行），每个进程只出现一次。已知缺陷/限制：应用身份基于可执行文件规范化组名（实时快照路径元数据懒加载，同 basename 不同路径可能合并）；系统宿主为显式名单（未列出的服务宿主进入后台组/独立行）；CPU/GPU 跨进程求和为近似（GPU 同卡并发合计可能 >100%）；电源使用情况取组内最高档而非求和；父链依赖创建时间校验 PID 复用。
- **测试与验证**：
  - Engine 新增 `ProcessGroupingTests` 7 项（应用树合并/系统宿主与独立窗口子进程排除/Explorer 边界/统一列表/折叠搜索/旧口径/后台树/N/A 求和与电源最高档/无效父子创建时间/行顺序无关/归属原因与成员完整性）；Storage 新增分组/分区设置默认值、往返与非法值归一化测试。Engine 89/89（原 81）、Domain 15/15。
  - Headless 新增 `Settings_process_grouping_and_partition_choices_update_apps_view_and_reasons` 覆盖“进程”设置分类渲染、点击切换统一列表与按可执行文件名、`BuildViewRows` 分区标题消失/组保持、无障碍标签含归属原因；Headless 72/72（原 71）。
  - Windows 集成 40/40 单独重跑通过；`dotnet test --solution ... --max-parallel-test-modules 1` 汇总 215/216：既有自转储集成测试 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 偶发 `dump.IsSuccess=false`（本次未修改该测试）；分项目合计 216/216。
  - Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 退出码 0；`dotnet list package --vulnerable --include-transitive` 全部项目无已知漏洞；`GoldenShots --check-english` 通过；本地黄金基线重建后 `--check docs/screenshots` **42/42 逐像素一致**（0 容差）。
  - AOT 发布 `WinTask.exe` **26,914,816 字节**（较 26,742,784 增加 172,032 字节；发布目录无旁置 `e_sqlite3.dll`）；AotSmoke 通过（realized=24, rows=1000）；AOT CLI `processes --json --limit 3`、`performance --json`、`version --json` 均 `ok:true` 真实数据；完成后 `dotnet restore --force-evaluate --no-cache` 还原锁文件。

### 3.19 数据可靠性加固：P0–P2 审计缺陷完整修复（2026-12-23，ADR-0033）

- **P0 GPU 预热伪 0% / PDH 就绪**：
  - 根因：`PdhGpuSource` 会话初始化后第一次 `PdhCollectQueryData` 缺少有效 Engine 样本仍返回 `IsReady=true` 与空进程映射，`ProcessMetricsTracker` 把空映射解释为所有进程 0；CLI 单次 performance 仅等待两次固定采样，PDH 未完成两拍时 GPU/磁盘活动率为 null。
  - 修复：`PdhGpuSource` 记录成功收集次数，要求 `_collectCount >= 2` 且 `ReadEngineCounter` 读到至少一个 `CStatus == 0` 的有限值时 `IsReady=true`；预热/计数器缺失返回 `IsReady=false` 与空进程样本（适配器有效显存仍可显示），`ProcessMetricsTracker` 保持 GPU 利用率为 N/A，不在未就绪时写 0；`CliRunner` 两拍后最多等待 3 秒（200 ms 间隔）直到磁盘活动率与 GPU 利用率就绪，超时保留 N/A。
  - 实测：集成测试 `PdhGpuSource` 首拍 `IsReady=false` 且 `Processes` 为空；非 AOT 与 AOT CLI `performance --json` 均返回真实 GPU 利用率（如 1.05% / 0.45%，引擎 3D）与磁盘活动率（如 2.13%）、响应时间、队列与读写速率；`processes --json` 全量 370/335 进程 GPU 字段为合法数值（引擎就绪后的真实 0/非 0）。
- **P1 真实进程标志（效率模式/受保护/无响应）**：
  - 新增 `ProcessFlagCache` + `ProcessFlagProbe`：NT 快照热路径读缓存（有界 1024 队列去重、后台单任务、可见进程 TTL 2.5 s / 普通 8 s、失败 15 s 退避、缓存上限 2048）；查询校验创建时间防 PID 复用，`IsHandleProtected`（class 7）读取 PPL 保护，效率模式优先 `GetProcessInformation(ProcessPowerThrottling=4)`，Windows 10 上该查询返回 `ERROR_INVALID_PARAMETER` 时回退 `NtQueryInformationProcess(ProcessPowerThrottlingState=77)`（同一状态结构，`StateMask & 1`）；`WindowsProcessActionService.SetEfficiencyMode` 成功后乐观缓存回读，TTL 到期由后台校正（实测内核状态有短暂异步生效延迟，立即回查可能仍旧值）。
  - 无响应在既有 `EnumWindows` 遍历中对可见窗口调用 `IsHungAppWindow` 获取 hung PID；新增 `RawProcessSample.IsHung`、`ProcessFlags.Hung`，状态优先级 `已挂起 > 无响应 > 效率模式 > 正在运行`；`ProcessMetricsTracker` 写入真实 `IsProtected`/`IsEfficiencyMode`/`IsHung` 与 `ProcessFlags`，状态列/详情/右键勾选读取真实标志。
  - 实测：集成测试 `Process_flags_reflect_efficiency_mode_and_protection_on_a_spawned_child` 在 ping 子进程上执行效率模式开关，直接查询（class 77 回退）与下一次 `NativeProcessSnapshotSource` 快照均读到 `IsEfficiencyMode=true/false`、`IsProtected=false`；AOT CLI `processes --json` 实测 370 个进程中识别到 2 个真实效率模式进程、3 个已挂起进程（此前全部显示正在运行）。
  - 未验证：真实 GUI 进程被冻结窗口触发“无响应”的端到端场景未自动化制造（`IsHungAppWindow` 在窗口枚举中同步调用，状态映射由 Engine 测试覆盖）；无法以 `PROCESS_QUERY_LIMITED_INFORMATION` 打开的极端 PPL 进程保持未知 false，依赖硬保护名单与动作前实时校验。
- **P1 元数据有界后台预取**：
  - `ProcessMetadataService.RequestPrefetch(ProcessColumns,count)` 在每拍列构建后调用（上限 512、去重、可见窗口/CPU≥1% 热行优先、失败 30 s 退避）；`SamplingCoordinator` 传入 `ProcessColumns`；后台单任务调用解析器，写入缓存后下一拍快照填充 Path/CommandLine/UserName/UserSid/Publisher/Signature，`Grouping.NameFor` 与 `IsWindowsProcess` 随之获得真实路径；`WindowsProcessMetadataResolver` 按路径缓存发布者/签名（上限 256），并移除每进程 `EnumWindows`（`HasVisibleWindow` 保留 null 由 NT 快照提供）。
  - 实测：Engine 新增 `Metadata_prefetch_fills_columns_without_detail_and_prioritizes_visible_and_hot_rows` 与 `Sampling_coordinator_prefetches_metadata_for_grouping_and_columns`，验证无需 `OpenDetail` 即可在下一拍快照得到路径/命令行/用户/发布者/签名并正确分类 System32 进程为 Windows 进程；Windows 集成 `Process_metadata_resolves_self_identity_path_and_user` 仍通过（路径/用户/SID/签名/身份校验）。
- **P2 Stale 状态接入**：
  - `UiState.DataStale` 由 `AppModel` 用 `MetricFormulas.IsStale(now, snapshot.TimestampUnixMs, sampler.IntervalMilliseconds)` 计算；`ShellPage` 200 ms 定时器调用 `TickFreshness`（无新快照时也能标记），暂停不计过期；状态栏显示警示色 `数据过期` 并保留 `最后更新`；新快照到达自动清除。（2026-12-24 按用户要求移除进程页横幅与行置灰，收敛为仅状态栏提示，见 §3.21/ADR-0035。）
  - 实测：Headless 新增 `Stale_snapshot_marks_status_bar_and_process_page_and_clears_on_recovery`（手动推进时间 6 秒触发过期 → 状态栏/横幅/DataStale → 新采样后清除并恢复“实时”）；黄金截图基线已同步时间戳来源以反映真实新鲜状态。
- **P2 每进程 I/O 口径补齐**：
  - `ProcessMetricsTracker` 新增其他 I/O 与读/写/其他 IOPS 速率（`PreviousCounters` 记录读/写/其他操作计数），`ProcessRow`/`ProcessColumns` 追加 `OtherBytesPerSecond`、`ReadOperationsPerSecond`、`WriteOperationsPerSecond`、`OtherOperationsPerSecond`（可选尾部参数/数组，兼容旧调用与历史）；默认“磁盘”列/热图/电源保持读+写吞吐（文档说明 Windows 任务管理器未公开该列精确公式，WinTask 不宣称逐字节一致）；详情 Sheet 与复制详情显示读/写/其他、总 I/O（读 + 写 + 其他）与三项 IOPS。
  - 实测：Engine 新增 `Metrics_tracker_reports_other_io_iops_and_hung_efficiency_status` 验证首拍 N/A、第二拍其他字节/三项 IOPS/总速率与真实状态标志；Headless 详情断言包含其他 I/O、总 I/O 与读取 IOPS；`GoldenShots --check-english` 与 42/42 黄金截图通过。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 退出码 0；**分项目 221/221 测试通过**（Domain 15、Engine 92、Windows 集成 41、UI Headless 73）；再次尝试 `dotnet test --solution ... --max-parallel-test-modules 1` 仍触发既有自转储集成测试挂起（180 s 超时后清理测试宿主；未修改该测试）；`GoldenShots --check-english`（2,143 条）通过；本地黄金基线重建后 `--check docs/screenshots` **42/42 逐像素一致**；`dotnet list package --vulnerable --include-transitive` 全部项目无已知漏洞；AOT 发布 `WinTask.exe` **26,961,920 字节**（发布目录无旁置 `e_sqlite3.dll`，较上版 26,914,816 +47,104 字节）；`WinTask.AotSmoke` 通过；AOT CLI `performance --json`、`processes --json --limit 400`、`version --json` 均返回 `ok:true` 真实数据；发布后 `dotnet restore --force-evaluate --no-cache` 还原锁文件。

### 3.20 进程友好名称、浏览器子进程角色与连接页应用图标（2026-12-24，ADR-0034）

- **背景与根因**：WinTask 进程表一直使用 NT 快照原始映像名（`explorer.exe`/`powershell.exe`/`dwm.exe`/`svchost.exe`/`msedge.exe`），没有使用 PE 版本资源的本地化 `FileDescription`/`ProductName`；命令行虽已预取但未解析 Chromium/Electron 的 `--type` 角色；连接页只显示 `ProcessName`，原始快照路径为 null；图标缓存首次无路径解析失败后永久缓存空结果，连接分组行无图标。同类任务管理器 截图中的“文件资源管理器 / 桌面窗口管理器 / 截图工具 / 腾讯电脑管家-实时防护服务 / 页面渲染器 / GPU 进程 / 网络服务 / 存储服务”等即对应本地化版本资源与命令行角色。
- **实现**：
  - 新增 Domain `ProcessFriendlyName` 纯函数：`FileDescription` 优先、`ProductName` 回退（过滤空/等于 exe 名/泛化 “Operating System”），`svchost.exe` 显示“服务主机: 服务显示名”（多服务带数量），Chromium/Electron 子进程按 `--type` / `--extension-process` / `--service-worker` / `--utility-sub-type` 输出中英文角色（页面渲染器/GPU 进程/网络服务/存储服务/音频服务/数据解码服务/跟踪服务/代理解析服务/打印服务/证书验证服务/媒体服务/扩展进程/服务工作进程/崩溃处理程序/沙箱进程/插件进程/Broker 进程/子进程），主浏览器进程保留应用名；语言跟随 Windows 安装 UI 语言，与 OS 资源一致。
  - `ProcessMetadata` 追加 `FileDescription`/`ProductName`/`DisplayName`/`ApplicationName`；`WindowsProcessMetadataResolver` 版本资源按路径缓存（上限 256），`ServicePidNameIndex` 单次 `EnumServicesStatusExW` 构建 15 s TTL 的 PID→服务显示名映射；`IProcessMetadataResolver` 增加带 `processName` 重载，预取队列携带进程名；标准权限 `OpenProcess` 被拒绝时对服务主机/系统目录同名可执行文件做版本资源与路径回退（不做任意路径猜测）。
  - `ProcessRow`/`ProcessColumns` 追加可选 `DisplayName`；Tracker 写入预取结果；`ProcessViewLogic` 分组聚合/单应用平铺行继承 `DisplayName`/`Path`（保留 `Name`/`GroupName`/`GroupKey` 原始身份），搜索/名称排序/type-ahead 匹配友好名；`ProcessNameUi` 统一主标题 + muted exe 提示规则；进程表画布、`aria-label`、详情 Sheet（标题/副标题/“可执行文件”行）、复制 TSV 与详情文本、连接列表/详情/分组均显示友好名与真实图标；连接按“路径+应用名”分组（带图标），`None` 兼容旧分组键。
  - 图标：`ProcessIconCache` 记录尝试路径，无路径失败在元数据回填路径后自动重试（相同路径不重复），路径缓存与源缓存扩至 160；分组聚合携带根成员 `Path`；连接页用元数据路径/OwnerKey 解析图标；保留 `PrivateExtractIconsW → ExtractIconExW → SHGetFileInfoW` 回退与字形兜底。
- **实测与验证**：
  - Domain 新增 `DisplayNameTests` 4 项（FileDescription/ProductName/泛化拒绝、服务主机中英文、全部浏览器角色与主进程/非 Chromium 不误判、开关解析）；Domain 19/19。
  - Engine 新增 DisplayName 预取列断言、分组标题/排序/搜索测试、连接应用名标题/过滤/分组测试；Engine 94/94。
  - Windows 集成新增 `Process_metadata_resolves_localized_descriptions_and_service_host_names` 与 `Service_pid_name_index_and_metadata_fallback_resolve_svchost_service_host_names`，真实 `explorer.exe`/`svchost.exe` 在标准权限下解析到本地化描述或“服务主机: ...”名称与路径；集成 43/43。
  - Headless 新增 `ProcessIconCache_retries_missing_icon_when_executable_path_arrives` 与 `Friendly_names_roles_icons_and_connection_enrichment_work_end_to_end`（进程语义标签含 `Windows 资源管理器 (explorer.exe)`、`GPU 进程 (msedge.exe)`；详情含可执行文件；连接列表/详情显示 Microsoft Edge、进程角色、服务主机名、腾讯电脑管家与 exe/路径副标题；分组图标与路径请求验证）；Headless 75/75。
  - 真实系统版本资源核对：`explorer.exe` FileDescription “Windows 资源管理器”、`powershell.exe` “Windows PowerShell”、`dwm.exe` “桌面窗口管理器”、`SnippingTool.exe` “截图工具”、`QQPCRTP.exe` “腾讯电脑管家-实时防护服务”、`msedge.exe` “Microsoft Edge”、`WinTask.exe` “WinTask”。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**分项目 231/231 通过**；`GoldenShots --check-english` 2,145 条通过；本地黄金基线按详情“可执行文件”行与连接分组图标重建后 `--check docs/screenshots` **42/42 逐像素一致**；AOT 发布 `WinTask.exe` **27,018,240 字节**（无旁置 `e_sqlite3.dll`，较上版 26,961,920 +56,320 字节）；`WinTask.AotSmoke` 与 AOT CLI `version/performance` 冒烟通过；发布后 `dotnet restore --force-evaluate --no-cache` 还原锁文件。

### 3.21 仅状态栏过期提示与 32 位进程标识（2026-12-24，ADR-0035）

- **过期提示精简**：移除 `ProcessPage` 顶部“数据已过期 · 显示上次成功采样，等待采样恢复”横幅、`ProcessTable.DataStale` 属性/属性比较/传递、`ProcessTablePainter` muted 行调色板切换与 `.wt-stale-banner` 样式/未用翻译词条；保留 `AppModel.DataStale` 与 `ShellPage` 定时 `TickFreshness`，仅底部状态栏在未暂停且超过 `max(2×interval, 2.5 s)` 时显示警示色 `数据过期` + `最后更新`，暂停不计过期，新快照或无状态恢复后自动回到 `实时`/`已暂停`。旧值保持原样、不改行样式。
- **32 位进程标识**：
  - `ProcessFlagState` 追加 `Is32Bit`；后台 `ProcessFlagProbe.TryQuery` 复用已校验创建时间的进程句柄调用 `IsWow64Process2`（`processMachine` 为 `IMAGE_FILE_MACHINE_I386=0x014c` 或 `ARMNT=0x01c4` 视为 32 位 WOW64；失败/句柄不可用为未知 false）；`RawProcessSample` 追加 `Is32Bit`，`ProcessMetricsTracker` 写入 `ProcessFlags.Is32Bit`，`ProcessRow`/`ProcessRowView` 暴露 `Is32Bit`；`ProcessViewLogic` 聚合行仅当全部成员为 32 位时标记。
  - 进程表名称列在主标题后绘制紧凑 `32 位` / `32-bit` 圆角徽章并预留 46 px 避免长名称挤掉徽章，随后显示分组计数/exe 提示/归属原因；无障碍 `aria-label` 追加 `32 位`；详情 Sheet 头部增加 `32 位` 徽章；连接页不增加位数列/徽章。
- **测试与验证**：
  - Engine 94/94（指标测试断言 `RawProcessSample.Is32Bit` → `ProcessFlags.Is32Bit` / `Is32Bit`；并继续覆盖友好名/聚合/分组）。
  - Windows 集成 44/44：新增 `Process_flag_probe_detects_32_bit_wow64_and_64_bit_processes`，分别启动 `SysWOW64\ping.exe` 与 `System32\ping.exe`，断言前者 `Is32Bit=true`、后者 `false`。
  - Headless 75/75：过期测试改为 `Stale_snapshot_marks_status_bar_only_and_clears_on_recovery`（断言状态栏警示 `数据过期`、无 `.wt-stale-banner`、无旧横幅文案、新快照恢复 `实时`）；名称端到端测试断言 32 位进程无障碍标签含 `32 位`、详情头部显示 `32 位` 徽章。
  - `GoldenShots` 补正 `AppRuntime.TimeProvider = time`，修正本地黄金基线的状态栏新鲜度显示；重建后 `--check docs/screenshots` **42/42 逐像素一致**（0 容差）；`--check-english` 2,145 条通过。
- **门禁**：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；分项目 **232/232 测试通过**（Domain 19、Engine 94、Windows 集成 44、UI Headless 75）；漏洞审计无已知漏洞；AOT 发布 `WinTask.exe` **27,019,776 字节**（无旁置 `e_sqlite3.dll`，较上版 27,018,240 +1,536 字节）；`WinTask.AotSmoke` 与 AOT CLI `version` 冒烟通过；发布后 `dotnet restore --force-evaluate --no-cache` 还原锁文件。

### 3.22 发布准备复验（2026-12-24）

- **版本定版与单一来源**：`AppRuntime.DefaultVersion = "0.3.0"`（`AppRuntime.Version` 默认取该值）；`CliRunner`（`version --json`/文本）、`SubModes`（`--version`/帮助）与 `scripts/release.ps1`、`scripts/generate-sbom.ps1` 统一引用/默认 0.3.0；`.github/workflows/release.yml` 版本校验改为检查 `DefaultVersion`。`THIRD-PARTY-NOTICES.md` 标题更新为 0.3.0 并补齐与 SBOM 一致的组件清单（含 `AwAUI.Headless`、`Microsoft.Data.Sqlite.Core`、`Microsoft.DotNet.ILCompiler`、`Microsoft.NET.ILLink.Tasks` 与 4 个 `SQLitePCLRaw.*` 子包）。
- **发布文档**：新增 `docs/release-notes-0.3.0.md`；`CHANGELOG.md` 立 `[0.3.0] - 2026-12-24（发布准备，未签名待授权）` 段；`README.md`/`README.en.md` 徽章与功能表、`SECURITY.md`、`docs/README.md`、`docs/wintask-task-list.md` 同步为 0.3.0 发布准备状态。
- **门禁复跑**：`dotnet build WinTask.slnx -c Release --no-restore --no-incremental` 成功，0 警告 / 0 错误；`dotnet format WinTask.slnx --verify-no-changes --no-restore` 通过；分项目测试 **232/232 通过**（Domain 19、Engine 94、Windows 集成 44、UI Headless 75；0 失败、0 跳过；集成测试首次运行命中既有自测 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 的已知偶发 `dump.IsSuccess=false`，单项目重跑 44/44 通过）；`GoldenShots --check-english` 通过；本地黄金基线按标题栏/关于页 0.3.0 与第三方声明更新重建后 `--check docs/screenshots` **42/42 逐像素一致**（0 容差）；`dotnet list package --vulnerable --include-transitive` 全部项目无已知漏洞；`WinTask.AotSmoke` 通过（`realized=24, rows=1000, theme-tokens=local`）。
- **NativeAOT 发布候选**：`scripts/release.ps1 -Version 0.3.0 -Publish` 成功；`WinTask.exe` **27,020,800 字节（25.77 MiB）**，SHA-256 `448f7b1b2d7ccd2ee6e5981a84c64636d3c42245af8389018dab8bf3503bd391`（候选构建，正式发布由 tag 重新构建，校验和会随提交变化）；`FileVersion=0.3.0.0`、`ProductVersion=0.3.0+0fec522`；`--version` 输出 `WinTask 0.3.0`；`--cli version --json` 输出 `version=0.3.0`；`--cli processes --json --limit 1` 返回 `schemaVersion=1` 真实数据；发布目录/发布包均无旁置 `e_sqlite3.dll`；仅复制 exe 到临时目录 + 全新 `%LOCALAPPDATA%` 运行 2 s 软件探针，成功释放 `native/5b003f2b.../e_sqlite3.dll`、创建 `history.sqlite`/`settings.json`/日志；SBOM 44 组件；发布后 `dotnet restore WinTask.slnx --force-evaluate --no-cache` 还原被 AOT 发布改写的锁文件。
- **性能探针（1000 行、30 次）**：排序平均 0.949 ms / P95 **1.358 ms** / 最大 6.278 ms；表格挂载 418.9 ms；远距跳转 P95 **15.263 ms** / 最大 17.293 ms（P95 ≤16.7 达标）；平滑帧 P95 2.376 ms / 最大 2.628 ms；实例化 24/25 行、末行可达；跳转阶段 Style 1.512 ms / Layout 0.382 ms / Paint 2.818 ms / Commands 39。
- **启动探针（发布候选，5 次 `--software`）**：首轮 `windowReady` 182.5 ms；预热 4 次 114.6 / 134.4 / 107.0 / 108.1 ms，平均 **116.0 ms**、P95 **134.4 ms**（≤150）；`mainToReady` 54.2–63.4 ms；UI tick P95 **0.04–0.05 ms**（≤4）；工作集 **119.1–119.7 MB**、私有 **75.7–76.3 MB**（8 s 软件探针 122.5 MB；5 s 默认 D3D11 120.5 MB）。**与 ADR-0028 基线（软件启动 62.7–68.3 MB）相比回退约 50 MB 且高于 80 MB 空闲工作集门禁**，诊断为已知未达标项（待后续定位预取/缓存/UI 常驻开销），不声称已通过。
- **soak 冒烟**：`scripts/soak.ps1 -DurationSeconds 15 -IntervalSeconds 3`（发布候选 `--background`）15.4 s 完成；工作集 77,901,824 → 80,781,312 字节，私有 77,058,048 → 78,778,368 字节，句柄 659 → 717；无崩溃/退出。
- **说明**：复验期间工作区出现的应用分组标题相关源码改动随后单独提交为 `3e5266e`、`c079019`（§3.23/§3.24、ADR-0036/0037）并纳入 0.3.0；最终发布候选与门禁以此后 §3.25 为准。0.3.0 发布授权与最终执行见 §3.25 与 ADR-0038。

### 3.23 主程序应用名与分组标题修复（2026-12-24，ADR-0036）

- **问题与根因**：截图显示 ZCode 分组标题为 `页面渲染器 (96) ZCode.exe`、Magpie 分组为 `Bun (11) magpie.exe`。根因为两处叠加：
  1. `ProcessFriendlyName.Clean` 将“等于可执行文件去 `.exe` 后 stem”的资源描述过滤掉；`ZCode.exe` 的 `FileDescription`/`ProductName` 恰为 `ZCode`，`magpie.exe` 恰为 `magpie`，主进程 `DisplayName`/`ApplicationName` 因此为空。
  2. `ProcessViewLogic.AggregateTree`/`Aggregate` 在主进程元数据未就绪时遍历任意成员取第一个非空 `DisplayName`（按排序先是高 CPU 的渲染器或 `magpie-bun.exe`），组标题遂变成子进程角色 `页面渲染器` / 子 exe 描述 `Bun`，且 `Path` 与标题可能跨成员拼接。
- **实现**：
  - `ProcessFriendlyName.Clean` 仅拒绝空值、与完整进程名（含 `.exe`）相同与泛化 `Application`，保留与 stem 同名的资源描述；`ZCode.exe → ZCode`、`magpie.exe → magpie`；无资源程序仍回退原始 exe 名。
  - `ProcessRow`/`ProcessColumns` 追加尾部可选 `ApplicationName`（来自 `ProcessMetadata.ApplicationName`，不含 Chromium/Electron 子进程角色）；`ProcessMetricsTracker` 写入，`UiKit.MergeMetadata` 合并；搜索、名称排序与 type-ahead 纳入 `ApplicationName`/`DisplayName`/原始名。
  - `ProcessViewLogic` 组标题/路径改为主程序身份：`TreeGroup.Root` 的 `ApplicationName > DisplayName`；根元数据暂缺时只从同 `GroupKeyOf`（同可执行文件身份）成员补 `ApplicationName`/`Path`，且只从 `MainWindow`/`GroupRoot` 同身份成员补 `DisplayName`；最终回退 `Grouping.NameFor(root.Name, root.Path)`（`ZCode`、`magpie`），不再采用不同 exe 子进程（`magpie-bun.exe` 的 `Bun`）或角色-only 子进程的 `DisplayName`；搜索仅命中子进程时标题仍取根身份。旧 `ExecutableName` 分组与单应用平铺行遵循相同主成员规则；聚合行同步设置 `DisplayName`/`ApplicationName` 为应用标题，原始 `Name`/`GroupName`/`GroupKey` 不变。
  - 子进程行继续显示各自角色（`页面渲染器`、`GPU 进程`、`Bun` 等）与归属原因；UI 绘制/无障碍/详情/连接页复用既有 `ProcessNameUi`，无需改版式或翻译。
- **测试与验证**：
  - Domain 20/20：新增 `File_description_matching_executable_stem_keeps_main_application_name`（`ZCode`/`magpie`/渲染器/`magpie-bun → Bun`）。
  - Engine 95/95：新增 `Group_titles_use_main_application_name_not_child_roles`（主进程元数据暂缺、角色-only 子进程、搜索仅命中子进程、主进程元数据到达、`ApplicationName` 优先、旧 `ExecutableName` 分组）；元数据预取测试断言 `ApplicationName` 列。
  - Headless 76/76：新增 `Group_headers_use_main_program_name_instead_of_child_descriptions`，断言进程表分组语义标签为 `ZCode (ZCode.exe) 分组` 与 `magpie (magpie.exe) 分组`，子进程行保持 `Bun`。
  - Windows 集成 44/44（首次运行遇到既有偶发自转储测试 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 失败，单项重跑通过；未修改该测试）。
  - 真实解析器探测（标准权限）：`ZCode.exe` 主进程 `ApplicationName/DisplayName = ZCode`、同 exe 渲染器 `页面渲染器`、GPU/网络/音频/代理解析/崩溃处理角色；`magpie.exe = magpie`、`magpie-bun.exe = Bun`、`msedgewebview2.exe = Microsoft Edge WebView2`（GPU/网络/存储/页面渲染/崩溃处理）；`zcode-runtime-host.exe` 无版本资源保持原始名。
  - `dotnet format WinTask.slnx --verify-no-changes` 通过；`GoldenShots --check-english`（2,145 条）与 `--check docs/screenshots` **42/42 逐像素一致**（无视觉布局变化）；漏洞审计全部项目无已知漏洞。
- **门禁**：Release 构建 0 警告/0 错误；Release 测试 **235/235 通过**（Domain 20、Engine 95、Windows 集成 44、UI Headless 76）；AOT 发布 `WinTask.exe` **27,023,360 字节**（无旁置 `e_sqlite3.dll`，较发布准备候选 27,020,800 +2,560 字节）；`WinTask.AotSmoke` 通过（`realized=24, rows=1000`）；AOT CLI `version --json`、`processes --json --limit 1`、`performance --json`、`help --lang en` 冒烟通过；仅复制 exe 到隔离目录并指向全新 `%LOCALAPPDATA%` 后台运行 3 s，成功释放校验后的 `native/<sha256>/e_sqlite3.dll` 并创建 `history/history.sqlite`（含 WAL/SHM），无崩溃。
- **说明**：§3.22 的发布准备候选构建于 `ee4d362`，不含本次修复；正式打 tag 前需在包含本提交的最终 commit 上重新运行 `scripts/release.ps1 -Version 0.3.0 -Publish`、更新候选 SHA-256/SBOM 并复跑隔离单文件冒烟。

### 3.24 按进程树分组与主程序显示选择（2026-12-24，ADR-0037）

- **问题与根因**：截图显示腾讯电脑管家组标题 `QQPCRTP (4) QQPCTray.exe` 且少 1 个进程（应为 5 个）。实测当前进程树为 `services.exe → QQPCRTP.exe (Session 0, 标准权限路径/版本资源不可读) → QQPCTray.exe (Session 1, 腾讯电脑管家) → MiniHomePagePro.exe (Session 1, 可见窗口)`；同时 `lmg`/`WeChatOCR` 为同树子进程。
  1. ADR-0032 原规则跳过 `child.HasVisibleWindow && !sameKey`，后台树 `Collect` 也跳过可见窗口子进程，导致 `MiniHomePagePro.exe` 被拆成独立应用，QQ 组仅剩 4 个。
  2. 组标题只取树根 `QQPCRTP.exe`，其元数据不可读，回退原始名 `QQPCRTP`，无法使用用户会话主程序 `QQPCTray.exe` 的友好名 `腾讯电脑管家`。
- **实现**：
  - `ProcessViewLogic.BuildTreeGrouping` 重构为按有效父链确定树根：系统宿主（`services`/`svchost`/`conhost`/`RuntimeBroker` 等）与 Explorer shell 为边界；可见窗口树根按应用身份合并为前台组；其余同身份树附加前台组，其余非系统树形成后台组或单行；树内所有后代（含独立可见窗口的不同 exe 子进程）并入同一树，仅跳过系统宿主与 Explorer 边界后的子进程。`AddMember` 在任意成员可见窗口时把 `TreeGroup.IsWindowApp` 置真，使 QQ 管家窗口可见时进入“应用”分区；Explorer 边界与系统宿主规则保持。
  - `TreeGroup.Primary`：普通用户会话树取树根；Session 0 服务树含用户会话成员时按“非空标题 → 距根深度最小 → 与树根 exe 名最长公共前缀 → 标题更短 → PID 更小”选择主程序，`QQPCTray.exe` 以 `腾讯电脑管家` 胜出。组标题/路径/图标键/状态/右键菜单显示来源改用 `Primary`；`ResolveTreeGroupIdentity` 以主程序 `ApplicationName > DisplayName` 与同身份回退解析，最终回退主程序基名；搜索命中组键、树根或 `Primary` 均显示整组。组键/树根/原始 `Name` 与命令语义保持不变。
  - 原 ZCode 测试中带窗口的 `childapp.exe` 改按新规则并入 ZCode 组（`ChildProcess`，4 成员 / CPU 15 / 内存 240）；新增 Engine `Service_tree_includes_windowed_child_and_uses_user_facing_main_process_name` 与 Headless `Service_tree_group_shows_friendly_main_process_name_and_includes_windowed_children`。
- **测试与验证**：
  - Domain 20/20；Engine 96/96；Windows 集成 44/44；Headless 77/77（合计 **237/237**）。Headless 断言 `腾讯电脑管家 (QQPCTray.exe) 分组，5 个进程`、`MiniHomePagePro` 在 `QQPCRTP` 组内且不再单独成组。
  - 真实快照探测：QQ 树含 `QQPCRTP`、`QQPCTray`、`MiniHomePagePro`（可见窗口）时组标题 `腾讯电脑管家`、路径/图标键 `QQPCTray.exe`、归入“应用”分区；`lmg`/`WeChatOCR` 存在时共 5 成员；其他 Session 0 服务树（`LenovoVantageService`、`atiesrxx` 等）也从用户会话成员获得友好显示名。
  - `dotnet format WinTask.slnx --verify-no-changes` 通过；`GoldenShots --check-english`（2,145 条）与 `--check docs/screenshots` **42/42 逐像素一致**；漏洞审计无已知漏洞。
- **门禁**：Release 构建 0 警告/0 错误；AOT 发布 `WinTask.exe` **27,035,136 字节**（无旁置 `e_sqlite3.dll`，较 §3.23 27,023,360 +11,776 字节）；`WinTask.AotSmoke`（`realized=24, rows=1000`）与 AOT CLI `version`/`processes`/`performance` 冒烟通过。
- **说明**：§3.22 发布准备候选（`ee4d362`）不含本次与 §3.23 修复；正式打 tag 前需在最终提交上重新运行 `scripts/release.ps1 -Version 0.3.0 -Publish` 并更新 SHA-256/SBOM。

### 3.25 最终发布复验（2026-12-24，0.3.0 正式发布）

- **基线与门禁**：基于包含 ADR-0036/0037 修复的最终提交（`c079019` + 本发布状态同步提交），`dotnet restore WinTask.slnx --locked-mode` 还原成功；`dotnet build WinTask.slnx -c Release --no-restore --no-incremental` 0 警告 / 0 错误；`dotnet format WinTask.slnx --verify-no-changes --no-restore` 通过；分项目测试 **237/237 通过**（Domain 20、Engine 96、Windows 集成 44、UI Headless 77；0 失败、0 跳过）；`GoldenShots --check docs/screenshots` **42/42 逐像素一致**、`--check-english` 通过；`dotnet list WinTask.slnx package --vulnerable --include-transitive` 全部 15 个项目无已知漏洞；`WinTask.AotSmoke` 通过（`realized=24, rows=1000, theme-tokens=local`）。
- **发布候选产物**：`scripts/release.ps1 -Version 0.3.0 -Publish`（因本机有旧预览实例占用默认输出目录，使用 `-PublishDir artifacts/publish/win-x64-030`）成功；`WinTask.exe` **27,035,136 字节（25.79 MiB）**，SHA-256 `7cba8567db0013ec658e75d703fd948da79be9d35be3246afe8dcd65a01f7f76`；`FileVersion=0.3.0.0`、`ProductVersion=0.3.0+c079019`；`--version` 输出 `WinTask 0.3.0`，`--cli version --json` 返回 `version=0.3.0`，`--cli processes --json --limit 1` 返回 `schemaVersion=1` 真实数据；发布目录无旁置 `e_sqlite3.dll`；SBOM 44 组件；仅复制 exe 到临时目录 + 全新 `%LOCALAPPDATA%` 执行 `--cli history --db <历史库> --json --range 1h` 返回 `ok:true` 并释放校验后的 `native/5b003f2b.../e_sqlite3.dll`；发布后 `dotnet restore WinTask.slnx --force-evaluate --no-cache` 还原锁文件，工作区保持干净。
- **性能探针（1000 行、30 次）**：排序平均 0.766 ms / P95 **1.254 ms** / 最大 2.480 ms；表格挂载 389.1 ms；远距跳转 P95 **12.467 ms** / 最大 15.760 ms（≤16.7 达标）；平滑帧 P95 2.184 ms / 最大 2.439 ms；实例化 24/25 行、末行可达；跳转阶段 Style 1.368 ms / Layout 0.344 ms / Paint 2.527 ms / Commands 39。
- **启动探针（发布候选，5 次 `--software`）**：首轮 `windowReady` 172.4 ms；预热 4 次 142.3 / 115.9 / 146.9 / 116.3 ms，平均 **130.3 ms**、P95 **146.9 ms**（≤150）；`mainToReady` 54.0–59.1 ms；UI tick P95 **0.04–0.07 ms**（≤4）；工作集 **114.2–119.9 MB**、私有 **73.2–76.1 MB**。与 ADR-0028 基线（62.7–68.3 MB）相比仍回退约 50 MB，且高于 80 MB 空闲工作集门禁，继续列为已知未达标项。
- **soak 冒烟**：`scripts/soak.ps1 -DurationSeconds 15 -IntervalSeconds 3`（发布候选 `--background`）15.3 s 完成；工作集 77,357,056 → 80,998,400 字节，私有 78,491,648 → 80,314,368 字节，句柄 658 → 716；无崩溃/退出。
- **发布执行**：按 ADR-0038 同步正式发布状态（`CHANGELOG.md`、`README.md`/`README.en.md`、`SECURITY.md`、任务清单、文档索引、ADR-0038），提交 `main` 并推送 annotated tag `v0.3.0`（消息 `0.3.0`），由 `.github/workflows/release.yml` 复用 CI 验证、`production` 审批后重新构建并创建 GitHub Release（正文 `docs/release-notes-0.3.0.md`，资产 `WinTask.exe` + `SHA256SUMS.txt`）。正式发布产物由 tag 重新构建，校验和以 Release 的 `SHA256SUMS.txt` 为准。
- **CI 适配修复**：首次 tag 触发的 CI 在 `WinTask.Windows.IntegrationTests` 挂起；定位到 `Process_diagnostics_queries_virtualization_and_creates_validated_dump` 自转储在 GitHub windows-2022 Runner 上死锁，改为转储派生 `ping.exe` 子进程（断言不变，更贴近产品转储其他进程的用法）；随后串行运行后暴露 `Tray_icon_callback_message_shows_hover_through_message_loop` 在并行窗口/托盘测试间互相干扰，为 4 个窗口/托盘集成测试加 `[NotInParallel]`。修复提交 `8d30b87`、`77af48d` 后 main CI 通过（237/237、英文扫描、漏洞审计、AotSmoke、Desktop NativeAOT、性能冒烟），再更新 tag `v0.3.0` 指向包含修复的最终提交并重新触发 Release 工作流。上述改动仅涉及集成测试，不改变发布候选产品二进制。

### 3.4 短时 soak

`scripts/soak.ps1 -DurationSeconds 15 -IntervalSeconds 3`（AOT `WinTask.exe --background`）：15.4 s 完成；工作集 68,718,592 → 70,918,144 字节，私有字节 74,100,736 → 76,947,456 字节，句柄 521 → 528；无崩溃/退出。

## 4. 未验证项与说明

1. **7 天实际时长 soak 未执行**：仅完成 15.3 s 冒烟与探针；7 天连续运行、睡眠唤醒、RDP/软件渲染与磁盘写满场景待后续在真实环境验证（ADR-0038 已记录）。
2. **WCT 权限矩阵**：集成测试覆盖当前进程成功、PID 4 受保护拒绝、缺失 PID 与取消；管理员/标准用户/受保护进程/跨用户与超时部分结果未在 VM 实机逐项验证。
3. **ETW Kernel-Process**：标准权限下按设计退回快照差分（`UnavailableReason` 说明）；管理员会话下的真实短命进程事件未在 VM 中逐项核对。
4. **MCP 跨进程真实客户端**：已完成协议单测与同进程命名管道端到端测试；尚未用外部 MCP 客户端实机联调。
5. **EV 代码签名与 0.3.0 正式发布**：0.3.0 已于 2026-12-24 按 ADR-0038 未签名正式发布（推送 `main` 与 annotated tag `v0.3.0`，由 Release 工作流构建并创建 GitHub Release）；未做 EV 代码签名，Windows 可能提示未知发布者；若后续提供 EV 证书可签名发布。
6. **历史 writer 内存 ≤10 MB**：探针通过进程私有字节与 GC 增量近似观察，未做独立 writer 线程/进程级精确计量；热层固定预算约 600×40 样本（<2 MB）。
7. **`.wtrace` 导入查看**：UI 导入生成只读副本并显示路径与计数；跨机查看可用 `--cli history --db <解压或只读副本路径>` 查询，未提供专用导入查看器页面。
8. **空闲工作集门禁**：ADR-0028 后软件渲染启动 62.7–68.3 MB、空闲 40 s 76.1 MB、D3D11 启动 90.6–91.6 MB；空闲已低于 80 MB，但全标签巡检峰值 91.3 MB 仍高于 80 MB。**2026-12-24 最终发布候选复测**：3 s 启动探针工作集 114.2–119.9 MB / 私有 73.2–76.1 MB，较 ADR-0028 基线回退约 50 MB，高于 80 MB 门禁；15.3 s soak 结束工作集 81.0 MB / 私有 80.3 MB。需在后续版本定位元数据预取/缓存/UI 常驻开销，不声称该门禁已通过。
9. **测试传递依赖未跨主版本升级**：`Microsoft.ApplicationInsights` 2.23.0、`Microsoft.DiaSymReader` 2.2.10、`Microsoft.Extensions.DependencyModel` 10.0.10 由 TUnit 1.95.10 / Microsoft.Testing.Platform 2.5.3 约束；不随 WinTask.exe 分发，已在 ADR-0027 记录。
10. **SQLite 原生库释放边界**：已验证全新/已存在/被破坏的释放文件恢复与独立运行；`%LOCALAPPDATA%` 不可写、多版本并发释放、旧哈希目录被其他进程占用（延迟重试）与杀毒软件拦截场景未实机验证，释放失败时历史功能按设计降级并记录日志。释放文件未随 exe 签名，但加载前校验内嵌 SHA-256。
11. **测试并行稳定性**：`dotnet test --solution` 默认跨模块并行时，既有自转储集成测试（`MiniDumpWriteDump`）出现失败/挂起；最新分项目运行 Domain 20/20、Engine 96/96、Windows 集成 44/44、UI Headless 77/77 全部通过（合计 237/237，见 §3.24）。该问题与本轮改动无关，未调整测试。
12. **更新生产路径边界**：真实 GitHub Releases 跨版本发布（tag/资产上传、网络代理/限流）与 EV 签名更新未在当前未签名开发构建上端到端验证；启动定时检查在真实 GUI 中的自动触发由代码与 Headless 测试覆盖（probe 模式按设计跳过网络检查）；更新器失败自动重启旧版的诊断路径由代码审查/集成断言覆盖，尚未用损坏包在真实 GUI 上演练。真实 `--updater` 自替换与哈希校验已端到端通过。
13. **清理定时策略**：`Periodic` 策略的 1 小时级真实等待未实机运行；启动/手动/退出策略与后台执行已实测，清理统计仅计数。
14. **数据可靠性边界**：真实窗口无响应（`IsHungAppWindow`）未在自动化测试中制造冻结窗口；极端 PPL 进程无法打开句柄时 `IsProtected` 保持 false（硬保护名单与动作前校验兜底）；元数据预取在后台异步完成，启动最初 1–数秒内可选列仍可能显示 `—`（随后自动填充，无数据不伪造）；内存/CPU 开销未做独立长期 soak 测量，预取队列/标志缓存有界（512/1024 项，TTL 与失败退避）。
15. **名称/图标边界**：`FileDescription`/浏览器子进程角色语言跟随 Windows 安装语言（非应用 UI 语言），与 OS 资源/任务管理器一致；浏览器/Electron 子进程角色依赖可读命令行，无版本资源且非浏览器子进程的程序回退原始 exe 名；无句柄权限且不在系统目录的受保护/跨权限进程保留原 exe 名与字形图标；UWP/MSIX 应用图标仍通过 exe/shell 图标提取，未解析 Appx 清单资源；服务主机映射仅用于 `svchost.exe`，其他服务进程优先使用自身版本资源；`System Idle Process` 等无路径伪进程保持原始名与字形图标。
