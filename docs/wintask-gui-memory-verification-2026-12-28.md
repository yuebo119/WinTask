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
- **实机观察（已在 §6 修复）**：浅色+高对比+英文 150% DPI 下，进程表状态列固定宽度 88 px 对 `Suspended` / `Efficiency mode` 显示省略号截断（完整值在详情/ARIA 仍有）；本轮先保留列宽以免引起当轮黄金基线漂移，后续在 §6 将默认/最小宽度调整为 128/112 DIP 并补充回归测试与黄金基线。
- **未执行**：Win11 23H2+ 的 Mica/圆角/标题栏/托盘与高刷实际观感；100%/200% DPI（系统缩放需改动用户显示设置）；管理员 ETW（需显式授权提权/独立管理员环境）；Narrator/IME 人工验收；7 天新 soak（已有 2026-12-26 用户实机 7 天 soak 结论，本轮新增改动后未重跑完整 7 天）；指定物理基准机（PT-Win10 4c/8GB 与 PT-Win11 8c/16GB）正式门禁。当前实体机补充 Phase0 性能（`artifacts/perf/phase0-physical-win10.json`，1000 行/30 次）：排序 P95 1.155 ms、跳转 P95 4.201 ms、平滑 P95 1.507 ms；仅作为非指定基准机参考，不替代官方门禁。

### 5.4 软件渲染普通启动自动刷新与交互帧修复（2026-12-28 后续缺陷）

- **现象（首轮修复前）**：87de8b8 切换默认软件渲染后，普通启动（无 probe tour）主窗口停在首帧：采样序号与 UI 刷新计数持续推进，但可见窗口的状态栏时间与 CPU/磁盘/网络数值不更新；`--d3d` 路径正常持续刷新。首轮修复（a1f7da4）在快照刷新时强制同步重绘后，数据每秒更新，但切页/交互仍要等到下一次 1 秒刷新才可见（实测 Ctrl+2 切页视觉延迟 542–846 ms），且每秒同步整窗重绘阻塞 UI 线程。
- **根因**：AwAUI 0.3.25 软件路径用 1×1 像素 `InvalidateRect` 哨兵请求帧；在当前 Win10 19045、150% DPI、无边框窗口下，外部实测该 1×1 区域不会及时产生 `WM_PAINT`，而 8×8 以上内部区域约 35 ms 内可见更新。UI 状态与重绘请求已生成，但呈现被拖到下一次快照刷新。
- **最终修复**：软件分支在 `DesktopBootstrap` 标记 `UseSoftwareRenderer`；`ShellPage.OnMount` 订阅 `UIRoot.FrameRequested`，回调 `RequestNativeRedraw`，由桌面组合根仅对可见且非最小化的软件窗口调用 `WinTask.Windows.WindowsWindowRedraw.Request` → `user32!InvalidateRect`（内部 8×8 像素区域，异步由消息循环合并 `WM_PAINT`）；移除 `RefreshFromSampler` 的每秒同步 `RedrawWindow(RDW_UPDATENOW)`。UI 层不直接 P/Invoke，D3D11 路径不执行该请求。另将 `host.FrameCompleted` 指标订阅移到 `ConfigureHost`（此前在 `OnFrameworkInitializationCompleted` 时 Host 尚未配置，导致 probe 的 UI layout/paint/frame 指标恒为 0）。
- **复验**：Release 非 AOT 与重新发布 AOT 普通启动（隔离 `%LOCALAPPDATA%`、150% DPI、1860×1200）间隔 3 s 的 `PrintWindow` 截图显示状态栏时间与指标持续变化：早先 19:08:18→19:08:24、19:12:05→19:12:11；修复后进程页 20:16:50→20:16:53（进程数 327→328，ZCode CPU/内存变化），History 状态栏 20:15:35→20:15:38。最终 AOT 切页视觉延迟实测 **27/16/33 ms**（修复前 542–846 ms）。12 s full tour probe 指标：`uiTickP95Ms=0.73`、`uiLayoutP95Ms=0.50`、`uiPaintP95Ms=0.81`、`ui.performancePageRefreshP95Ms=0.81`；15 s 空闲进程页 `ui.projectionP95Ms=17.42`（含启动/GC 离群样本，长跑基线 P95 约 2 ms）、`uiTickP95Ms=1.05`、`uiPaintP95Ms=1.04`。Release 构建 0 警告/0 错误、全量测试 **617/617 通过**、`dotnet format --verify-no-changes` 通过。

## 6. 剩余缺口收敛补充（2026-12-29，当前主机可执行项）

环境同 §5.1：Windows 10 22H2 19045 x64、150% DPI、标准权限；`%LOCALAPPDATA%` 隔离到 `artifacts/evidence/<case>/`，真实历史库为 `artifacts/m0/data-real/history/history.sqlite`（69.27 MB）的独立副本；探针产物在 `artifacts/evidence/`（不入库）。说明：§2 与 §4 的 617 项测试计数为 2026-12-28 历史节点；本节为最终源码新产物结果。

### 6.1 M1 单变量 A/B（历史开关）

同条件 48 s 真实 GUI 软件渲染 full tour，仅 `history.enabled` 不同（`m1-on` vs `m1-off`）：

| 运行 | WS MB | 私有 MB | 私有 WS MB | 峰值 WS MB | sharedCommit MB | 线程 | hotRing 数组/容量 | warm 池 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 历史开启 | 212.3 | 165.0 | 144.1 | 216.0 | 56.9 | 49 | 8 / 182 | 19 |
| 历史关闭 | 186.7 | 139.0 | 118.7 | 199.0 | 41.3 | 50 | 0 / 0 | 0 |
| 差值（关闭 − 开启） | −25.6 | −26.0 | −25.4 | −17.0 | −15.6 | +1 | — | — |

结论：关闭历史时热环数组与 warm accumulator 池完全不分配（0），单变量稳态 WS/私有提交下降约 25–26 MB；开启历史在 48 s full tour 仍持有约 26 MB 历史记录/页面峰值（部分为 tour 刚结束尚未进入空闲回收）。另做过 15 s 空闲短跑（`m1-idle-on/off`），热环数组同样为 0 与 3/60 的差异，但短跑受启动/GC 波动影响 WS 为 147.1 vs 154.3 MB，不作内存定论。单变量 A/B 证据与热环惰性分配测试（`Hot_ring_allocates_sample_slots...`）一致。

### 6.2 M2 真实 GUI 软件 vs D3D11 交互指标

同条件 48 s full tour（`--probe-no-gc --probe-sample-ms 500`），历史库副本均启用：

| 指标 | 软件（`m1-on`） | D3D11（`m2-d3d`） | 差值 |
|---|---:|---:|---:|
| WS / 私有 / 私有 WS MB | 212.3 / 165.0 / 144.1 | 228.6 / 240.7 / 140.0 | +16.3 / +75.7 / −4.1 |
| 峰值 WS / 峰值私有 MB | 216.0 / 178.8 | 241.0 / 250.2 | +25.0 / +71.4 |
| sharedCommit MB | 56.9 | 85.0 | +28.1 |
| 线程 / 句柄 | 49 / — | 76 / — | +27 |
| UI tick P95 / layout P95 / paint P95 ms | 0.10 / 0.91 / 0.73 | 0.06 / 1.88 / 0.88 | — |
| UI build P95 / publishToUi P95 / dataAge P95 ms | 0.10 / 0.64 / 0.99 | 0.06 / 0.59 / 1.52 | — |
| 平均进程 CPU %（全逻辑处理器=100%） | 0.632 | 0.481 | −0.151 |

交互帧工作耗时（UI tick/layout/paint/build）双后端均远低于 16.7 ms 预算；`framePresentP95Ms` 在空闲巡检中包含 1 s 采样间隔（362.9 vs 999.8 ms），不能当作 FPS。D3D11 交互帧渲染耗时略高、layout P95 约高 1 ms，但仍为毫秒级；内存代价约 +76 MB 私有提交、+27 线程。保留默认软件渲染（ADR-0063），D3D11 继续可选并已验证启动/巡检/冒烟。

**D3D11 10 分钟真实库长跑**（`m3-d3d-long`，`--d3d --probe-tour=full --probe-seconds 600 --probe-no-gc --probe-sample-ms 1000`，601 点）：0 s WS 43.7 MB / 私有 23.2；60 s 222.2 / 215.0；300 s 263.1 / 280.6；600 s 279.3 / 286.7；峰值 WS 287.8 / 峰值私有 309.4 MB；末尾 5 分钟 WS 261.5–287.2 MB、私有均值 282.9 MB；结束 GC heap/live 58.9/58.9 MB、LOH 35.6 MB、碎片 36.5 MB、提交 106.8 MB、线程 75、句柄 1436、GDI 165；`memoryTrimCount=19`（`trimMs=0.8`）、UI tick P95 0.11 ms、平均 CPU 0.156%。结论：D3D11 长跑稳态显著高于软件默认（历史软件 10 分钟为 162.9 MB WS / 120 MB 私有），且 60→600 s 仍缓慢抬升，未完全平台化；D3D11 10 分钟不纳入默认路径，作为已知后端差异保留，默认软件路径的 10 分钟基线仍稳定。

### 6.3 M3 SQLite PRAGMA A/B、页面卸载与长跑

`WinTask.Performance --history-pragma --db <真实库副本> --iterations 6 --out artifacts/perf/m3-pragma-ab.json`：

| 读连接 `cache_size` | avg ms | P95 ms | 帧行/进程行 | 说明 |
|---:|---:|---:|---:|---|
| -512 KiB | 473.985 | 614.493 | 24522 / 20 | 最小缓存，P95 偏高 |
| -2048 KiB | 407.349 | 427.979 | 24522 / 20 | 现值，P95 −30.3% |
| -8192 KiB | 351.732 | 402.040 | 24522 / 20 | P95 仅再 −6.1%，占 4× 缓存 |

WAL `wal_autocheckpoint`（48,000 行写入，独立临时库）A/B：

| 页阈值 | 写入耗时 ms | 最终 WAL 字节 | 说明 |
|---:|---:|---:|---|
| 128 | 320.79 | 568,592 | 写入慢约 59% |
| 512 | 201.65 | 2,146,552 | 现值，WAL 约 2 MiB 有界、接近最快 |
| 1024 | 171.58 | 4,243,632 | WAL 翻倍；512 为约 2 MiB 有界与写入耗时的平衡点 |
| 2048 | 174.40 | 8,454,272 | WAL 约 8 MiB，无额外收益 |

页面卸载（`m4-cycle`，45 s、3 轮 History→Performance→Processes 页面循环，历史库启用）：WS 在历史页首轮峰值 202.4 MB（私有 181.4），离开历史页后 8–12 s 的 171–172 MB 降至 14 s 的 164.0 MB（私有 133.4→116.0），之后到 45 s 稳定在 163.6–165.5 MB / 私有 115.3–118.0 MB；GC heap 在 18–32 MB 间锯齿波动，末点 164.4 / 116.0 MB。配合 `History_page_switch_runs_queries_off_ui_thread_releases_page_payload_and_reloads_on_return` 校验离开历史页清空 frames/compare/replay、返回重载。结论：页面专属大负载离开即释放，稳态无单调增长；活动窗口不强制 GC（§6.4）。

### 6.4 M4 切页循环与 trim

`m4-cycle`（软件，45 s，3 轮切页循环，`--probe-trim`）：稳态 WS 163.6–165.5 MB、私有 115.3–118.0 MB，无持续增长；`memoryTrimCount=2`、`memoryTrimMs=0.0`（退出 trim `workingSetBeforeTrimMb=164.4 / after=164.4`，before/after private 116.0/116.0，活动窗口不阻塞 GC 的既有策略）；图标/元数据/热环计数在全巡检后保持预算内（`metadataCacheCount=317`、`iconProcessCount=30`、`iconPathCount=31`、`hotRingAllocatedArrays=9`、`warmAccumulatorPool` 316 池上限 2048）。核心页降采样：`ChartPlotPainter.PaintCore` 将 300 点窗口按像素宽度 `maxPoints=clamp(ceil(width),48,180)` 分桶保留 min/max 极值，桶内含缺测即断线不插值（`E09_dense_core_series_is_downsampled_without_losing_peaks_or_gaps`）；`--perf-page` 分配 818.6→739.3 KB（−9.7%），黄金基线重生成 75/75 通过。

### 6.5 UI-06 核心页复测（当前主机含后台负载）

`WinTask.Performance --perf-page --scenarios cpu,cores --iterations 5 --warmup 1`（`artifacts/perf/ui06-gap-strip.json`，当前主机有 ZCode/python 后台负载，绝对时间为非指定基准机参考）：

| 场景 | Avg ms | P95 ms | Avg alloc B | 参考 | 结论 |
|---|---:|---:|---:|---|---|
| CPU 概览 | 4.921 | 8.259 | 310,082 | 约 4.36 ms / 306 KB | 分配 +1.3%、时间 +12.9%（后台负载） |
| 核心页 | 10.015 | 10.288 | 739,250 | 约 8.55 ms / 805 KB | 分配 −8.2%、时间 +17.1%（后台负载；同代码降采样前 8.73 ms/818.6 KB） |

结构/资源重建仍为 0 增长（`StructureBuildDelta=2` 仅为页面选择/初始化窗口，`ResourceBuildDelta=4`），无布局漂移；降采样与 Loc 标记扫描去除数组分配已降低分配。正式性能门禁仍以物理基准机为准，本节只给出当前主机可执行实测。

### 6.6 其余缺口代码/测试收口

- **E13**：`Loc` 数据边界标记（`Data/Protected/Ui`）、缓存键加入语言/敏感/视图版本、ARIA 缓存上下文签名与敏感掩码、模板缓存键 `(Text,English)`；`E13_*` 4 项回归（含并发缓存上限、try/finally 语言恢复、服务/启动数据原样、ARIA 缓存）。`StripMarkers`/转义改为逐字符扫描避免 `IndexOfAny` 数组分配。
- **E15**：分组 ARIA 跟随百分比模式与可见列、表头 Enter/Space 排序、Alt+Shift 左右移动、resizer Tab/键盘/拖拽 ARIA 实时更新与 Escape 恢复、分区行/数据行共享拖拽偏移和跳列（Painter 诊断计数 + 像素断言）；`E15_*` 4 项。
- **C01/F01/F02/E09**：新增 budget token 截止与取消可观测、inflight dispose 有界竞争；热环 0/600/601 s、稀疏间隔、源/设备缺测与真实 0；不同采样间隔/缺失段/峰值与 `.wtrace` 导出合并等价（修复 `.wtrace` 导出漏拷 frames 聚合列的缺陷）；E09 变间隔/暂停恢复/补发原地更新、DPR 1/1.5/2 几何映射、缺测像素断言与核心降采样极值测试。
- **G02**：`ProcessIconCache` 增加代次（Clear 后晚到结果不回流）、工作域队列满后安全复位 pending/worker 并允许下一帧重建、Bitmap 归属由生命周期测试覆盖；`G02_*` 2 项 + 既有 7 项。
- **G03/G10/G07/G06/G09**：15 工作域队列满统一映射 `WorkQueueFullException → E_BUSY`，Windows 适配器及 `CommandDispatcher`/元数据/图标路径全链路；MCP 硬超时/队列满/异常/并发客户端/空闲超时/幂等 Dispose/异常后恢复；`WindowsPlatformServices` 逆序逐项释放/异常隔离/失败重试/资源计数基线与 GDI/USER/线程/ETW 循环回收；`SettingsStore.FlushAsync` + `WinTask.SettingsExitProbe` 跨进程慢写退出回读；对应测试均纳入全量 647 项。
- **状态列**：`ProcessColumnLayout` 状态列默认 128 / 最小 112 DIP（`docs/wintask-layout-and-drag-spec.md` v1.32），`Status_column_widths_fit_english_high_contrast_badges_at_150_percent_dpi` 覆盖英文高对比徽章与 800/960/1240/1860 布局不缩到不可读；黄金基线 `TestResults/golden-20261229-gap-closure` 75/75。

### 6.7 自动化门禁与最终产物

- Release 构建：`dotnet build WinTask.slnx -c Release --no-restore` → **0 警告 / 0 错误**。
- 全量测试（串行模块）：**647/647 通过**（Domain 33、Engine 236、Windows Integration 146、UI Headless 209、Architecture 23；0 失败 0 跳过）。历史首次含并行噪声运行中 `Wait_chain...` 与 `Nt_snapshot_latency...` 各出现 1 次超时/延迟抖动，单测与后续全量均通过，按主机负载噪声记录，未改断言。
- 格式：`dotnet format WinTask.slnx --verify-no-changes --no-restore` → 通过。
- 黄金截图：新基线 `TestResults/golden-20261229-gap-closure` 75 张，`--check` → **75/75 逐像素一致（容差 0 px）**；`--check-english` 通过。
- 依赖漏洞：`dotnet list WinTask.slnx package --vulnerable --include-transitive` → 17 个项目均无易受攻击包（含新增 `WinTask.SettingsExitProbe`）。
- AOT 冒烟：`WinTask.AotSmoke` 发布并运行 → `WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`。
- UI-08 单项 AOT 隔离（固定 HEAD `e1bb535` 两个干净 `git worktree`，A 不含已删方法、B 仅在 `Charts.cs` 恢复 `CoreChart/MiniChart/FlushCoreSegment`）：两者 `WinTask.exe` 均为 **31,609,856 字节，差值 0 B**（SHA-256 因构建标识不同：A `68dbccb779f265f05015aea9e38cd64c2f348b63dd94d48abc13279029eb6b65`，B `8b6eac9a7989f475b063ecde94d02b3ac0023d01d1da16ddfc878c7e9cb965c7`）；证明死代码已完全裁剪、删除不增体积。
- 最终桌面 AOT：`artifacts/publish/win-x64-gap-closure-final/WinTask.exe` **31,666,688 字节**，SHA-256 `2a50d7381f61ebfb5a7fd31d9c8dba645367ef3829da733f7ad29496231cee0f`；`--version` → `WinTask 0.3.0`，`--cli performance --json` 返回 `ok=true`、`schemaVersion=1`；发布后还原 7 个被 restore 重写的 `packages.lock.json`（新 `tests/WinTask.SettingsExitProbe/packages.lock.json` 保留）。
- 未验证项（环境/授权边界不变）：Win11 23H2+ 实机与 Mica/圆角/标题栏、管理员 ETW 实时流、100%/200% DPI 实机、7 天新 soak、指定物理基准机正式门禁；D3D11 10 分钟长跑已在本机执行并记录（见 §6.2），其缓慢抬升作为后端观察保留，不改 AwAUI 源码、不改默认软件决策。

### 6.8 图表数值墨迹与进程分组收尾（2026-12-29）

- **图表统一墨迹**：`ChartPlotPainter` 将主图/次系列、迷你图/次系列、逻辑核心图统一接入 `InkProfile` 与 `ChartColors.BuildStrokeRamp`/`InkEmphasis`：33 级渐变墨色阶梯同时驱动明暗与透明度（浅色高值加深、暗色高值提亮），平方根感知映射同时驱动线宽（主图 1.30–3.00、次系列 1.15–2.55、迷你图 1.10–2.45/1.00–2.10、核心图 1.00–2.15）与端点大小；分块 `DrawPolyline` 按块内均值+25% 峰值取级（主/次 16、迷你 8、核心 4，块数不超过边数/2），保留空值断线、真实 0、单点、降采样极值与迷你图右缘贴边；端点改为基线色光晕（0.08–0.42）+ 渐变内核，修正高值迷你图右边缘像素覆盖，原极值裁切测试继续通过。新增 `Chart_stroke_ramp_and_emphasis_are_monotonic_and_theme_aware`、`Area_chart_ink_thickness_and_brightness_respond_to_value`，图表测试 13/13。
- **进程分组实现审查与优化**：按 ADR-0050 与综合优化方案 v4.0 规则核对后修复/加固：`ProcessRowView.IsFromSameSnapshot` + `ProcessGroupingModel.MatchesRows` 校验外部模型与行快照一致，`BuildView` 不再把陈旧模型投影到新行；`TreeGroupingModel.ByKey` 与 `usedKeys` 将组查找/内部键查重降为 O(1)；单宿主 WorkUnit 延迟提升，可见 owner 可将其并入同一组并正确遍历 owner 子进程；已有多宿主 WorkUnit 组在 owner 加入时补遍历子树；后台单行/系统宿主/无路径单例分配确定性唯一内部键（按 PID 排序），合成兼容行保留普通显示组标签，修复单行与后台组共享基础键导致 `SelectGroup` 多选串组；`GroupKeyOf` 缺失路径回退 `proc:<session>:<pid>:<creation>` 内部键。新增 7 项分组回归（陈旧模型、独立后台单行、共享身份选根、单/多宿主 WorkUnit 与 owner 子进程、后台单行/组选择隔离、系统宿主/无路径唯一键与顺序不变性），分组规则测试 20/20、Engine 全量 243/243。
- **验证**：Release 构建 0 警告/0 错误；串行模块全量测试 **656/656 通过**（Domain 33、Engine 243、Windows Integration 146、UI Headless 211、Architecture 23；并行运行中历史页删除异步等待出现 1 次超时抖动，单测与串行全量通过，未改断言）；`dotnet format --verify-no-changes` 通过；新黄金基线 `TestResults/golden-20261229-chart-grouping` **75/75 逐像素一致（0 px）**，`--check-english` 与 `--self-test` 通过；漏洞审计 17 项目均无易受攻击包；`WinTask.AotSmoke` 通过；桌面 AOT `artifacts/publish/win-x64-chart-grouping/WinTask.exe` **31,684,096 字节**，SHA-256 `7d0b63ddbef69e85492c12cf58e932ba7a88c32a5a30667a468bd26e87b4ed98`，`--version` 输出 `WinTask 0.3.0`、`--cli performance --json` 返回 `ok=true`/`schemaVersion=1`。UI-06 本机复测（5 次+1 预热，当前主机后台负载）CPU 概览 5.083 ms/367,170 B、核心页 10.976 ms/803,368 B（较早同代码一轮 4.215 ms/367,157 B、8.815 ms/803,171 B；分配较上轮 310,082/739,250 B 增加约 18%/8.7%，来自分块折线的命令/路径记录，耗时与结构重建无回退，PaintMs 约 2.5–3.0/6.3–7.6 ms；正式门禁仍以物理基准机为准）。
- **env 父进程现象**：当前主机无 `WinTask.exe`/`env.exe` 运行，仅 `explorer.exe` PID 3700。此前 M1–M4 隔离探针由 Git Bash 通过 `env LOCALAPPDATA=... WinTask.exe` 启动，因此这些临时探针/长跑的父 PID 为 `env`；通过 Explorer 启动的 GUI 当时父 PID 为 explorer.exe（24024），该 Explorer 进程随后退出后 Windows 保留创建时的 ParentProcessId，旧进程树记录会指向已不存在的父 PID。WinTask 无自我重父/启动 env 的逻辑；使用 Explorer/开始菜单启动即可保持正常 Explorer 父子关系。

### 6.9 默认应用视图与统一列表分区及内存复测（2026-12-29）

- **默认视图与分区**：按用户要求保持 `ProcessTableSettings.ViewMode` 与 `UiState.ViewMode` 默认 `ProcessViewMode.Apps`，并将 `ProcessTableSettings.PartitionMode` 默认改为 `ProcessPartitionMode.Unified`；`Settings.Normalize` 对非法视图/分区回退到 `Apps`/`Unified`。进程页首次启动为应用视图 + 统一列表分区：默认按统一分组规则显示分组行（初始折叠），不显示“应用/后台进程/Windows 进程”分区标题；仍保留应用/树/列表切换及设置中的分组方式/列表分区切换。设置页分组说明更新为默认应用视图与统一列表分区并同步英文翻译；旧设置中显式保存的值保持不变，当前用户配置已设为 `viewMode=0`、`partitionMode=1`。`ProcessPage_defaults_to_expanded_sections_with_collapsed_groups` 断言默认 Apps/Unified、无分区标题且有分组行，再显式切回 Sections 验证原三分区/折叠断言；应用视图测试显式设置 `ViewMode=Apps`，分区测试显式设置 `PartitionMode=Sections`；`AppModel_hover_freeze` 期望视图构造同步传入设置中的分组/分区模式，不弱化断言。
- **验证**：Release 构建 0 警告/0 错误；串行模块全量测试 **656/656 通过**（Domain 33、Engine 243、Windows Integration 146、UI Headless 211、Architecture 23；一次全量运行中 Engine 出现 6 项瞬时失败，单独重跑 243/243 与随后全量 656/656 均通过）；`dotnet format --verify-no-changes`、`--check-english`、`--self-test` 通过；新黄金基线 `TestResults/golden-20261229-apps-unified` **75/75 逐像素一致（0 px）**，`processes-light-1240x800.png` 已核对为应用视图 + 统一列表（工具栏“应用”选中、无分区标题、分组行折叠显示）。最终桌面 AOT `artifacts/publish/win-x64-apps-unified/WinTask.exe` **31,684,096 字节**，SHA-256 `5033c3184e9a2557a5f48d402e690a4c10cc379f9a73f77a8835fc819a054477`；与图表/分组版 31,684,096 B 相同，较 §6.7 收口 AOT 31,666,688 B +17,408 B（+0.055%）。`--version` 输出 `WinTask 0.3.0`。
- **最近一轮内存 A/B（旧 `win-x64-gap-closure-final` vs `win-x64-default-list` 同源码对照构建）**：同机 20 s 软件渲染、不巡检、隔离 `%LOCALAPPDATA%`、相同真实历史库副本（70 MB）、相同列表视图设置（用于隔离图表/分组代码差异；最终 `win-x64-apps-unified` 仅默认值与提示文案不同）；旧/新分别为 WS **148.4 / 148.1 MB**（−0.3）、私有提交 **108.7 / 108.1 MB**（−0.6）、私有 WS **88.8 / 89.2 MB**（+0.4）、峰值 WS **150.6 / 149.7 MB**（−0.9）、共享提交 55.9 / 55.9 MB、强制 GC 后 WS 146.6 / 146.3 MB、GC 堆 28.8 / 29.3 MB、GC 存活 12.1 / 12.2 MB、LOH 2.9 / 2.6 MB、线程 48 / 47、GDI 145 / 145、模块 116 / 114。结论：图表墨迹、分组修复与默认视图/分区调整对稳态内存影响小于 1 MB（噪声级），本轮不是内存优化；体积仅增 17.4 KB（+0.055%）。
- **整体内存优化收益（§1、§6.1–§6.5 历史对照）**：优化前真实历史库实例运行十余分钟约 260–270 MB WS / 247–257 MB 私有提交、峰值 278.1 MB WS；最终默认软件 full tour 10 分钟长跑 600 s 为 **162.9 MB WS / 120.0 MB 私有提交**（末 5 分钟 WS 161.2–166.4、私有 118.0–122.3；峰值 187.5 / 174.9 MB），WS 降低约 **100 MB（约 −38%）**、峰值降低约 **90 MB（约 −32%）**、私有提交降低约 **130 MB（约 −52%）**（不同运行时长/巡检条件，仅作整体量级对照）。分项实测：60 s 矩阵 D3D11→默认软件 184.6/172.8 MB→149.6/100.8 MB（−35 MB WS / −72 MB 私有提交 / −19 线程）；48 s full tour 软件相对 D3D11 私有提交 −75.7 MB、线程 −27；历史关闭相对开启 WS/私有提交 −25.6/−26.0 MB；离开历史页后稳态约 163.6–165.5 MB WS / 115.3–118.0 MB 私有提交。
- **最终 GUI 实机**：通过 Explorer 启动 `win-x64-apps-unified\WinTask.exe`（PID 13892，启动时父进程 `explorer.exe`，该临时 Explorer 随后退出），运行约 24 s 外部采样：WS **152.6 MiB**、私有提交 **103.4 MiB**、46 线程、1142 句柄；当前配置为 `viewMode=0`（应用）、`groupingMode=0`（统一分组）、`partitionMode=1`（统一列表）。该值为当前用户真实配置/历史库的正常启动值，受打开页面与历史数据影响，不等同于隔离探针。
