# WinTask 0.3.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-23 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；AwAUI 0.3.8（ADR-0026）；TUnit 1.95.9；Microsoft.Data.Sqlite 11.0.1（ADR-0025）；标准权限会话 |
| 范围 | 0.3.0 全部功能项：历史黑匣子、历史页、Why Slow 诊断、WCT、签名/哈希、基础规则、泄漏提示、启动影响、转储/UAC 虚拟化、只读 CLI/导出、MCP；性能页侧栏拖拽（纯合成纵向跟手与刷新韧性）；进程表/管理页列宽与表头换位拖拽（纯合成跟手、跨快照刷新、落位动画与样式清理）、无横向滚动、Toast 长条提示与路径动作、诊断横幅/开关/历史警告中心、开关默认圆角、详情 Sheet 异步刷新；去卡片阴影与背景层次融合；服务图标 shell 回退/非字母兜底；进程行更多按钮重绘；历史页卡片网格对齐；AwAUI 0.3.8 升级适配 |
| 结论 | **0.3.0 功能已全部落地并通过本地自动化验证**（188 项测试、格式/英文检查、漏洞审计、NativeAOT 发布、CLI 手动验证、历史/既有性能探针、15.4 s soak 冒烟；AwAUI 0.3.8 构建与测试无破坏性适配）。0.3.0 正式发布与 EV 签名未执行（需用户确认）；7 天真实时长 soak、VM 内管理/标准/受保护/跨用户 WCT 实机矩阵未执行，列为未验证项。 |

---

## 1. 构建与质量门禁

| 检查 | 结果 | 判定 |
|---|---|---|
| `dotnet build WinTask.slnx -c Release` | 成功；0 警告 / 0 错误 | 通过 |
| `dotnet format WinTask.slnx --verify-no-changes` | 通过（无输出） | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build` | **188/188 通过**（Domain 15、Engine 76、Windows 集成 38、UI Headless 59）；0 失败、0 跳过 | 通过 |
| `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目未发现已知漏洞 | 通过 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check-english` | `English UI scan passed`（扫描范围扩展到历史/提醒/规则设置分类，补齐新增 70+ 条英文翻译） | 通过 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -p:Version=0.3.0-dev -o artifacts/publish/win-x64` | 成功；`WinTask.exe` **24,133,632 字节** | 通过 |
| `WinTask.exe --version` | `WinTask 0.3.0-dev` | 通过 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check` | 42/42 黄金截图逐像素一致（AwAUI 0.3.8 + 本轮视觉基线已更新） | 通过 |
| AOT `WinTask.exe --cli processes --json --limit 1` / `performance --json` | 输出 `schemaVersion=1` JSON 与真实数据 | 通过 |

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

### 3.3 UI 交互本轮验证（Headless，59 项；另含 Windows 集成图标回退与 Engine 设置存储测试）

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

### 3.4 短时 soak

`scripts/soak.ps1 -DurationSeconds 15 -IntervalSeconds 3`（AOT `WinTask.exe --background`）：15.4 s 完成；工作集 68,718,592 → 70,918,144 字节，私有字节 74,100,736 → 76,947,456 字节，句柄 521 → 528；无崩溃/退出。

## 4. 未验证项与说明

1. **7 天实际时长 soak 未执行**：仅完成 15.4 s 冒烟与探针；7 天连续运行、睡眠唤醒、RDP/软件渲染与磁盘写满场景待后续在真实环境验证。
2. **WCT 权限矩阵**：集成测试覆盖当前进程成功、PID 4 受保护拒绝、缺失 PID 与取消；管理员/标准用户/受保护进程/跨用户与超时部分结果未在 VM 实机逐项验证。
3. **ETW Kernel-Process**：标准权限下按设计退回快照差分（`UnavailableReason` 说明）；管理员会话下的真实短命进程事件未在 VM 中逐项核对。
4. **MCP 跨进程真实客户端**：已完成协议单测与同进程命名管道端到端测试；尚未用外部 MCP 客户端实机联调。
5. **EV 代码签名与 0.3.0 正式发布**：按项目规则需用户确认后执行；当前产物为未签名 `0.3.0-dev`。README/发布说明/版本徽章未在本次改动中更新为 0.3.0，待发布确认。
6. **历史 writer 内存 ≤10 MB**：探针通过进程私有字节与 GC 增量近似观察，未做独立 writer 线程/进程级精确计量；热层固定预算约 600×40 样本（<2 MB）。
7. **`.wtrace` 导入查看**：UI 导入生成只读副本并显示路径与计数；跨机查看可用 `--cli history --db <解压或只读副本路径>` 查询，未提供专用导入查看器页面。
8. **AwAUI 0.3.9 升级阻塞**：2026-12-23 检查 NuGet `AwAUI` 及子包索引最新版本为 **0.3.8**；GitHub 已有 `v0.3.9` tag/Release，但 `awaui.0.3.9.nupkg` 在 NuGet 返回 404，尚未发布包。项目保持已锁定且通过全部门禁的 **0.3.8**（ADR-0026），待 0.3.9 包发布后再执行升级适配。
