# WinTask 真实 GUI 内存与剩余优化验证记录（2026-12-28）

- 关联方案：[wintask-gui-memory-optimization-plan.md](wintask-gui-memory-optimization-plan.md)
- 关联决策：[ADR-0063](adr/0063-software-renderer-default-and-memory-baseline.md)、[ADR-0064](adr/0064-awaui-subpackage-and-style-governance.md)
- 环境：Windows 10 22H2 x64（10.0.19045）、Git Bash 工具 Shell、NativeAOT `win-x64`；Headless/性能基准为 `net11.0`。
- 说明：本记录区分“已执行并有数据”“部分执行/环境受限”与“未验证”，未验证项不写成通过。
- **用户书面确认（2026-12-28）**：用户明确选择“书面接受差异”，确认接受当前主机无法执行的未验证环境差异：Win11 23H2+ 实机（Mica/圆角/标题栏/托盘等）、管理员 ETW 实时流、100%/200% DPI 实机矩阵、当前构建 7 天新 soak、指定物理基准机（PT-Win10/PT-Win11）正式性能门禁。上述项目保留在 §5 未验证清单中，不作为已实测通过，G08/UI-10 按“已执行项完成 + 用户书面接受差异”收口。

## 1. 真实 GUI 探针（M0）

探针新增 `--probe-json`、`--probe-samples`、`--probe-seconds`、`--probe-tour[=basic|full]`、`--probe-skip-gc`、`--probe-trim`、`--probe-sample-ms`、`--software`/`--d3d`；输出 WS/私有/私有 WS/PeakWS/PeakPagefile/SharedCommit、GC/LOH/碎片、线程分类（source/worker/notify/other）、句柄/GDI/USER、模块 Top、渲染缓存、元数据/图标/热环计数、trim 前后六项、UI frame 指标与工作域队列计数；`StartupProbe` 支持外部 50 ms–60 s 定时采样与 JSONL；既有 key=value 字段保持兼容。

隔离数据目录 60 s 真实历史库副本矩阵（旧默认 D3D11 与 `--software` 同场景对照，`artifacts/m0/matrix-real/*.json`）：

| 场景（60 s，真实库副本） | WS MB | 私有提交 MB | 私有 WS MB | 峰值 WS MB | 线程 / 句柄 |
|---|---:|---:|---:|---:|---:|
| D3D11，不访问页面 | 171.1 | 152.5 | 91.0 | 172.8 | 64 / 1243 |
| D3D11，`--probe-tour=basic` | 210.0 | 204.0 | 119.8 | 213.1 | 66 / 1337 |
| 软件渲染，不访问页面 | 143.2 | 97.5 | 82.4 | 145.9 | 42 / 1037 |
| 软件渲染，`--probe-tour=basic` | 158.5 | 108.6 | 88.8 | 186.8 | 46 / 1126 |

空库对照（`artifacts/m0/matrix/*.json`）：D3D11 空库无巡检 170.7 / 151.1 MB；软件空库无巡检 141.2 / 95.3 MB。库文件 66.8 MB 不等于等量常驻内存；软件后端相对 D3D11 稳态节省约 28 MB WS、55–95 MB 私有提交、18–20 线程。探针完整性验证：`--probe-tour=full` 8 s 软件巡检成功（WS 135.0 MB、47 线程、峰值 152.5 MB、共享提交 55.9 MB）；trim 注入验证输出 `trimMeasured=true`，before WS 216.0→after 213.7 MB，private 161.4→157.4 MB，trimMs 8.9 ms，moduleCount 203。首次 D3D11 退出阶段出现过 `ObjectDisposedException: D3D11Swapchain` stderr 后 exit 0，后续运行未复现，列为待复核项。

### 10 分钟真实库长跑（最终默认软件 AOT、full 巡检）

- 产物：`artifacts/m0/long-final/`（report/samples 601 点，14 ms–600,028 ms）；数据目录含真实历史库副本（约 72.6 MB）；命令 `WinTask.exe --probe-tour=full --probe-seconds 600 --probe-no-gc --probe-sample-ms 1000`。
- 曲线：0 s WS 40.4 MB / private 21.6 MB；300 s WS 164.8 MB / private 121.1 MB；600 s WS 162.9 MB / private 120.0 MB；峰值 WS 187.5 MB / private 174.9 MB / sharedCommit 41.4 MB；最后 5 分钟 WS 161.2–166.4 MB、private 118.0–122.3 MB，无持续单调增长。
- 结束态：GC heap/live 15.5/15.5 MB、初始提交 39.3 MB、线程 44、句柄 1129、GDI 145、USER 79、CPU 平均 0.095%；trim 前后 161.7/118.6/97.5 MB 不变（`trimMeasured=true`，活动窗口策略未触发后台收缩）；`source.etw-network` 为 Unavailable/E_ACCESS_DENIED（标准权限预期），`source.pdh-workunit` 为 Stale/E_SOURCE_FAILED（本机 Win10 Work Unit PDH 不可用）。
- 说明：长跑使用 16:22 的中间 AOT 产物（之后仅调整本地化/蓝牙文案与测试，不改变内存路径），执行了默认软件路径的 10 分钟 full 巡检；未执行 D3D11 路径的 10–30 分钟长跑、10 s/60 s 全因子新产物复测与多语言/高 DPI 真实 GUI 长跑。

## 2. UI-06 性能页可复现基准

`WinTask.Performance --perf-page`（600 进程、300 点、2 磁盘、2 网络、2 GPU/6 引擎、电池、32 核、2 NUMA、蓝牙；真实 `ShellPage` + Headless 软件渲染）输出帧 avg/P95、分配、结构 Build 计数、资源构建耗时/分配 JSON；CI 增加 `--perf-page --iterations 3 --warmup 1` 冒烟（`artifacts/perf/perf-page-ci.json`）。

| 场景 | 运行 | Frame avg | P95 | Avg alloc | 参考 | 结论 |
|---|---|---:|---:|---:|---|---|
| CPU 概览 | `ui06-final5.json`（5 次正式 + 2 预热，独立运行） | 3.311 ms | 4.622 ms | 283,198 B | 约 4.36 ms / 306 KB | 时间 −24.1%，分配 −7.4%，优于参考 |
| 核心页 | `ui06-final5.json` | 9.973 ms | 10.900 ms | 866,219 B | 约 8.55 ms / 805 KB | 时间 +16.7%（>10%）、分配 +7.6% |

核心页时间回退说明：E09 为 32 张逻辑核图表接入真实时间戳数组/时间轴几何查找，带来额外时间开销；测试为单机软件渲染 5 次均值，较早独立运行 `ui06-initial.json` 为 8.0 ms/845 KB、噪声运行 `ui06-final7` 为 11.06 ms，说明主机波动与时间轴计算共同影响。分配仍在 10% 内，无布局/元素树增长（StructureBuildDelta=0）；该项列为物理基准机正式门禁复核项。更早 `ui06-initial.json`（5 次）CPU 3.536 ms/308,323 B、核心页 7.999 ms/845,232 B。

## 3. 逐项任务状态

| 编号 | 结果 | 代码与证据 |
|---|---|---|
| M0 | 完成（已执行部分；长跑仅软件路径） | 探针、外部采样、60 s 真实/空库矩阵、full tour、trim、10 分钟真实库长跑、追加 40–55 s D3D11 full tour（§5.2）；D3D11 10 分钟长跑/10 s 新产物复测未执行 |
| UI-06 | 完成 | `PerfPageProbe.cs`、`--perf-page`、CI smoke、JSON 指标与上述基准 |
| M1 | 完成 | 热环按实际样本分配/收缩/释放、warm accumulator 池化、metadata/icon 诊断；`Hot_ring_allocates...`；软件 vs D3D 稳态 A/B 见 §1 |
| M3 | 完成（30 分钟长跑未执行，10 分钟已执行） | 离开历史页释放页面负载（frames/compare/sparklines/replay）、共享小数据保留、SQLite `cache_size=-2048`/`wal_autocheckpoint=512`；历史页切换测试 |
| M2 | 完成（实机 D3D11 矩阵待复核） | 默认单线程软件渲染、`--software`/`--d3d`/`AWAUI_RENDERER` 兼容；ADR-0063；矩阵 A/B 见 §1；普通启动自动刷新修复见 §5.4 |
| M4 | 完成 | 渲染缓存 2/4/16/8/8 MB、元数据 1000/预取容量、图标 1024/160、热环/工作域/trim 探针计数与长跑曲线 |
| F15 | 完成 | 单请求并发查询 + 一次性提交、`HistoryPageProjection` 复用、sparkline 批量上限；`History_page_switch_runs_queries_off_ui_thread...` |
| F03 | 完成 | schema v3 frame/minute 加权 sum/weight、峰值、计数、首末时间、网络字节、完整桶 UPSERT；`F03_minute_aggregation...` 整批/拆批/合并测试 |
| E09 | 完成（Headless） | `TimelineRing` 时间戳/来源序号/质量、同戳补发原地更新、真实时间轴几何、TSV 时间列；3 项 E09 测试；黄金 75/75 逐像素一致 |
| E11 | 完成（定向测试+代码；高并发乱序未独立压测） | `RequestContext` 覆盖历史加载/回放、详情元数据、文件占用、下载、高级对话框；取消/关闭/代次校验 |
| F01 | 完成 | 真实热覆盖边界、`HotQueryEnabled` 回退开关、600 s 桶化与诊断 +1000 ms 窗口；`F01_hot_coverage...` |
| F02 | 完成 | 真实采样区间加权、峰值持久化、缺失/合并；随 F03 测试覆盖整批/拆批/缺测/网络字节 |
| C01 | 完成 | Read 前启动绝对预算、同步前缀计入、超预算 timeout 不发布成功、late cutoff 恢复；3 项 C01 测试 |
| C05 | 完成 | UI 最新版本独立通道（只带 sequence、合并、单线程派发、barrier）；`C05_latest_version_channel...` |
| G03 | 完成（慢转储/文件占用端到端压测未独立执行） | 15 工作域独立有界队列；RuleService 队列满返回 `RuleRunSummary.Error` 且 UI 提示；`Bounded_dispatcher_rejects_queue_full_fast_and_preserves_other_domains`、工作域诊断测试 |
| G02 | 完成 | `ProcessIconCache` 可取消 worker、Dispose 释放 Bitmap、Clear 不释放共享图片、请求队列上限；`ProcessIconCache_dispose_cancels_and_clear_drops_cached_entries` 等 7 项测试 |
| G07 | 完成（资源基线测量受限） | `WindowsPlatformServices` 逆序释放全部 IDisposable 适配器、幂等保护；`Platform_services_repeated_create_dispose_cycles_do_not_accumulate_threads`（`[NotInParallel]`，139/139 集成通过）、既有幂等测试；完整 GDI/句柄/ETW 回基线仅由探针快照/长跑间接验证 |
| E14 | 完成 | `ClearModals` 单一互斥入口（Legal 为 Settings 子对话框）、Esc 层级、更新中禁止关窗、安装取消与释放后不提交、设置快照保存/超时可见；`Modal_surfaces...`、`Update_install_in_flight...` |
| G06 | 完成 | `SettingsStore.FlushAsync`、慢盘注入、失败保留原文件；`JsonRuleStore` 归一化/大小/数量/坏路径统一 Result；Storage/Rules 新测试 |
| G09 | 完成 | 保存快照同步捕获、`FlushSettingsAsync` 有界、退出单路径刷新、释放租约/取消订阅/取消更新与占用查询；`Settings_flush...` |
| G10 | 完成（并发慢客户压力未独立执行） | CLI/MCP 协议、非白名单拒绝、超大行、管道客户端、超大行后重连恢复（`Mcp_pipe_server_rejects_oversized_line_and_reaccepts_next_client`）、规则生命周期/确认 nonce/审计测试；并发创建/Dispose 压力仅由 MCP/规则与模型释放测试覆盖 |
| E13 | 完成 | 模板孔位数据保护（版本/搜索/进程名数据不翻译，标签/单位继续嵌套翻译）、缓存有界/锁、语言扫描测试与唯一键守卫、`--check-english` 0 未翻译；`English_mode_localizes...` 与模板数据测试 |
| E15 | 完成 | 分组 ARIA 跟随百分比模式与可见列、表头 Enter/Space 排序、resizer Enter/Space 重置、Alt+Shift 左右移动列；既有 ARIA/键盘测试通过 |
| UI-08 | 完成（AOT 净体积未隔离） | 删除无引用 `Charts.CoreChart`/`Charts.MiniChart` 与 `FlushCoreSegment`；保留低频 `Charts.Area`/`Sparkline`/`CoreIndex` 并注明范围；黄金 75/75 与旧基线逐像素一致；总 AOT 因 M0 探针等新代码增长，未做单任务前后 AOT 隔离对比 |
| UI-09 | 完成（文档，未拆常量） | ADR-0064 与架构文档说明保留理由/“依赖存在不等于生产全量使用”；`ShellStyles.Css` 保持单常量并记录可选拆分条件 |
| UI-07 | 完成 | ArchitectureTests 新守卫：DrawingSurface 白名单、热路径禁元素树图表/SvgDocument.Parse、CoreIndex 白名单、负对照；ArchitectureTests 23/23 通过 |
| G08 | 完成（已执行项通过；未验证环境差异经用户书面接受） | Release/测试/格式/漏洞/AOT 冒烟与发布、工作单元 PDH、实体机 D3D11/150% DPI/中英文/浅深与高对比、10 分钟真实库长跑、实体机 Phase0 性能已执行；Win11 23H2+、管理员 ETW、100/200% DPI、当前构建 7 天新 soak、指定物理基准机正式门禁未执行，已按用户 2026-12-28 书面确认接受差异收口（见 §5） |
| UI-10 | 完成（当前主机 150% DPI 已实机核对；未验证环境差异经用户书面接受） | 本机实体机 Win10 22H2 + 真实 D3D11 + 150% DPI 下已截图核对进程表/悬停/详情/命令面板/性能/服务/启动/连接/历史/设置（深色中文、浅色高对比英文）；Win11 Mica/圆角/标题栏/托盘、100/200% DPI、高对比系统主题与 Narrator 未执行，已按用户 2026-12-28 书面确认接受差异收口（见 §5） |

## 4. 自动化验证结果

- Release 构建：`dotnet build WinTask.slnx -c Release --no-restore` → 0 警告 0 错误。
- 全量测试：`dotnet test --solution WinTask.slnx -c Release --no-build` → **617/617 通过，0 失败，0 跳过**：Domain 33/33、Engine 227/227、UI Headless 195/195（含新增 `Shell_page_forwards_root_frame_requests_to_native_redraw_hook`）、Architecture 23/23、Windows Integration 139/139。`Work_unit_ownership_and_critical_flag_probes_return_valid_values` 在确认本机 `\Work Unit(*)\Host Process ID` 可用（`typeperf` 与 `Get-Counter` 均返回有效实例）后单独 3/3 通过、全量通过；`Platform_services_repeated_create_dispose_cycles_do_not_accumulate_threads` 增加 `[NotInParallel]` 避免并行测试线程申请干扰后通过。此前一轮全量运行出现过一次 `History_export_and_import_toasts_offer_open_folder_action` 点击未触发，原样单测与后续全量均通过，按既有测试计时/输入抖动记录。
- 格式：`dotnet format WinTask.slnx --verify-no-changes --no-restore` → 通过。
- 黄金截图：新基线 `TestResults/golden-20261228-memory` 75 张；`--check TestResults/golden-20261228-final` → 75/75 逐像素一致（容差 0 px）；`--check-english` → 通过（0 未翻译中文）。
- 性能冒烟：`--list-order` 100/1000/3000 行 reuse 0.0446/0.3906/0.7344 ms（full 0.0595/0.8863/2.5899 ms）；`--snapshot-overlay` 300/1000/3000 行 overlay 租还 0.0022/0.0022/0.0031 ms、共享租约计数 33–203。
- 漏洞审计：`dotnet list WinTask.slnx package --vulnerable --include-transitive` → 所有项目无易受攻击包。
- AOT 冒烟：`WinTask.AotSmoke` 发布并运行 → `WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`。
- 桌面 AOT 发布：`artifacts/publish/win-x64-memory/WinTask.exe` **31,608,320 字节**，SHA-256 `6193beab3674441677e8a94de1d0ee65fbe6146b6877dca5cb4cb26d4dc25b57`；`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 返回 `ok=true`、`schemaVersion=1`；发布后已还原被 restore 重写的 7 个 `packages.lock.json`。相较上一收口 AOT 31,375,872 B 增长 232,448 B（+0.74%），主要来自 M0 真实 GUI 探针/外部采样与新增守卫代码；UI-08 单项 AOT 前后隔离对比未执行。
- 软件刷新修复后重新发布（§5.4）：`artifacts/publish/win-x64-memory/WinTask.exe` **31,609,856 字节**，SHA-256 `f47b71a27a1b32f1aeb316ccac2453fc555f090162c6781273edb569e7bb7c25`；`--version` 输出 `WinTask 0.3.0`，`--cli performance --json` 返回 `ok=true`、`schemaVersion=1`；发布后已还原 6 个 `packages.lock.json`。
- 未验证/限制：Win11 23H2+、管理员 ETW 实时流、100/200% DPI、当前构建 7 天新 soak、指定物理基准机正式性能门禁已由用户 2026-12-28 书面接受差异；其余未执行项：G03 慢转储/文件占用端到端压力、G10 高并发慢客户端压力、UI-08 单项 AOT 体积隔离对比。

## 5. 实机环境补充矩阵（G08 / UI-10，2026-12-28 追加）

### 5.1 主机事实（只读采集）

| 项 | 值 |
|---|---|
| 机型 | LENOVO 21U0（实体笔记本），AMD Ryzen 9 8945HX，32 逻辑处理器，31.3 GB 内存 |
| GPU / 显示 | NVIDIA GeForce RTX 5060 Laptop GPU + AMD Radeon 610M；2560×1600 @ 240 Hz |
| 系统 | Windows 10 Pro for Workstations 22H2，10.0.19045，x64 |
| 系统缩放 / DPI | `AppliedDPI=144`（150%）；DPI-aware 查询窗口物理像素 **1860×1200**，`GetDpiForWindow=144` |
| 权限 / UAC | 标准用户令牌（Media Integrity，Administrators 仅拒绝组）；`EnableLUA=1`、`ConsentPromptBehaviorAdmin=0`；未提权 |
| 虚拟化 | `HypervisorPresent=True`，`vmms` 服务停止，`Get-VM` 无可用虚拟机；无 Win11 镜像/环境 |
| Work Unit PDH | `typeperf "\Work Unit(*)\Host Process ID"` 与 `Get-Counter` 均可返回实例；WinTask 探针 `source.pdh-workunit.status=Fresh` |

### 5.2 真实 D3D11 / 150% DPI 探针记录

使用最终 AOT `artifacts/publish/win-x64-memory/WinTask.exe --d3d --probe-tour=full --probe-no-gc`、隔离 `%LOCALAPPDATA%`、真实历史库副本；报告与截图均在本机 `artifacts/real-gui/`（不入库）：

| 运行 | 时长 | 后端 | WS / 私有 / 私有 WS MB | 峰值 WS / 私有 MB | 线程 / 句柄 | 其他 |
|---|---:|---|---:|---:|---:|---|
| `d3d6-report.txt` | 40 s full tour | GPU (Direct3D 11) | 226.8 / 241.5 / 138.7 | 242.6 / 252.4 | 78 / 1380 | sharedCommit 69.3 MB、GC 42.5 MB、glyph 763 KB、ETW Unavailable(E_ACCESS_DENIED)、WorkUnit Fresh |
| `d3d3-report.txt` | 55 s full tour | GPU (Direct3D 11) | 229.7 / 236.1 / — | 235.3 / — | 72 / — | 同场景基线 |
| `d3d5-report.txt` | 50 s full tour | GPU (Direct3D 11) | 224.1 / 218.1 / — | 241.8 / — | 75 / — | 同场景基线 |
| `hc-report.txt` | 40 s full tour | GPU (Direct3D 11) | 222.6 / 226.0 / 134.1 | 232.4 / — | 75 / 1361 | 浅色 + 高对比 + 英文；mainToReady 24.75 ms、UI tick P95 0.07 ms |

D3D11 full tour（带详情/历史回放/设置 13 分类）在本机约 222–230 MB WS / 218–242 MB 私有提交，显著高于最终软件默认 10 分钟长跑的 162.9 MB WS / 120 MB 私有提交；与 M2 选择软件默认一致。

### 5.3 UI-10 实机核对（PrintWindow 目标窗口截图，避免抓取其他窗口）

截图目录：`artifacts/real-gui/shots-proc`（深色中文，进程交互）、`shots-ui`（深色中文，全页面）、`shots-dpi`（深色中文，150% 宽幅）、`shots-hc`（浅色+高对比+英文）。

- **进程页**：应用/后台分区、树/列表/应用分段、列头汇总、热图、32 位徽章、电源估算条、滚动条在 1860×1200 物理像素下完整显示，无横向滚动条/右侧裁切。
- **行悬停/详情/命令面板**：详情 Sheet 右缘完整、资源卡与身份区分隔清晰；命令面板 720 px 居中、搜索 `explorer` 结果与范围芯片完整。
- **性能页/服务/启动/连接/历史/设置**：CPU 概览主图/侧栏、服务表、启动项开关、连接列表、历史 KPI/事件时间线/Top 进程、设置刷新与外观分区均完整；浅色高对比英文下标签、边框、选中态、按钮焦点环清晰，中文数据（进程/服务名）保持原文。
- **已知实机观察**：浅色+高对比+英文 150% DPI 下，进程表状态列固定宽度 88 px 对 `Suspended` / `Efficiency mode` 显示省略号截断（完整值在详情/ARIA 仍有）；不阻塞本轮功能验证，列为后续 UI 细节项，未在本轮改列宽以免引起黄金基线整体漂移。
- **未执行**：Win11 23H2+ 的 Mica/圆角/标题栏/托盘与高刷实际观感；100%/200% DPI（系统缩放需改动用户显示设置）；管理员 ETW（需显式授权提权/独立管理员环境）；Narrator/IME 人工验收；7 天新 soak（已有 2026-12-26 用户实机 7 天 soak 结论，本轮新增改动后未重跑完整 7 天）；指定物理基准机（PT-Win10 4c/8GB 与 PT-Win11 8c/16GB）正式门禁。当前实体机补充 Phase0 性能（`artifacts/perf/phase0-physical-win10.json`，1000 行/30 次）：排序 P95 1.155 ms、跳转 P95 4.201 ms、平滑 P95 1.507 ms；仅作为非指定基准机参考，不替代官方门禁。

### 5.4 软件渲染普通启动自动刷新与交互帧修复（2026-12-28 后续缺陷）

- **现象（首轮修复前）**：87de8b8 切换默认软件渲染后，普通启动（无 probe tour）主窗口停在首帧：采样序号与 UI 刷新计数持续推进，但可见窗口的状态栏时间与 CPU/磁盘/网络数值不更新；`--d3d` 路径正常持续刷新。首轮修复（a1f7da4）在快照刷新时强制同步重绘后，数据每秒更新，但切页/交互仍要等到下一次 1 秒刷新才可见（实测 Ctrl+2 切页视觉延迟 542–846 ms），且每秒同步整窗重绘阻塞 UI 线程。
- **根因**：AwAUI 0.3.25 软件路径用 1×1 像素 `InvalidateRect` 哨兵请求帧；在当前 Win10 19045、150% DPI、无边框窗口下，外部实测该 1×1 区域不会及时产生 `WM_PAINT`，而 8×8 以上内部区域约 35 ms 内可见更新。UI 状态与重绘请求已生成，但呈现被拖到下一次快照刷新。
- **最终修复**：软件分支在 `DesktopBootstrap` 标记 `UseSoftwareRenderer`；`ShellPage.OnMount` 订阅 `UIRoot.FrameRequested`，回调 `RequestNativeRedraw`，由桌面组合根仅对可见且非最小化的软件窗口调用 `WinTask.Windows.WindowsWindowRedraw.Request` → `user32!InvalidateRect`（内部 8×8 像素区域，异步由消息循环合并 `WM_PAINT`）；移除 `RefreshFromSampler` 的每秒同步 `RedrawWindow(RDW_UPDATENOW)`。UI 层不直接 P/Invoke，D3D11 路径不执行该请求。另将 `host.FrameCompleted` 指标订阅移到 `ConfigureHost`（此前在 `OnFrameworkInitializationCompleted` 时 Host 尚未配置，导致 probe 的 UI layout/paint/frame 指标恒为 0）。
- **复验**：Release 非 AOT 与重新发布 AOT 普通启动（隔离 `%LOCALAPPDATA%`、150% DPI、1860×1200）间隔 3 s 的 `PrintWindow` 截图显示状态栏时间与指标持续变化：早先 19:08:18→19:08:24、19:12:05→19:12:11；修复后进程页 20:16:50→20:16:53（进程数 327→328，ZCode CPU/内存变化），History 状态栏 20:15:35→20:15:38。最终 AOT 切页视觉延迟实测 **27/16/33 ms**（修复前 542–846 ms）。12 s full tour probe 指标：`uiTickP95Ms=0.73`、`uiLayoutP95Ms=0.50`、`uiPaintP95Ms=0.81`、`ui.performancePageRefreshP95Ms=0.81`；15 s 空闲进程页 `ui.projectionP95Ms=17.42`（含启动/GC 离群样本，长跑基线 P95 约 2 ms）、`uiTickP95Ms=1.05`、`uiPaintP95Ms=1.04`。Release 构建 0 警告/0 错误、全量测试 **617/617 通过**、`dotnet format --verify-no-changes` 通过。
