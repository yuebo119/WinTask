# 文档索引

> WinTask 的产品、架构、设计与验证文档，全部随仓库跟踪。

## 权威顺序

1. [wintask-architecture-design.md](wintask-architecture-design.md) — 架构与 Q1–Q14 决策
2. [wintask-task-list.md](wintask-task-list.md) — 版本范围与验收表
3. 专项规格：[UI/UX](wintask-ui-ux-spec.md)、[右键菜单](wintask-context-menu-spec.md)、[窗口与拖拽](wintask-layout-and-drag-spec.md)、[指标口径](wintask-metrics-spec.md)、[测试与性能](wintask-test-performance-plan.md)、[安全与 IPC](wintask-security-ipc-design.md)
4. [wintask-technical-solution.md](wintask-technical-solution.md) — 完整技术方案汇总
5. [awaui-dotnet11-technical-plan.md](awaui-dotnet11-technical-plan.md) — AwAUI + C#/.NET 11 技术方案
6. [adr/README.md](adr/README.md) — 架构决策记录

## 文档列表

| 文档 | 内容 |
|---|---|
| [wintask-architecture-design.md](wintask-architecture-design.md) | 架构总纲、执行域、SoA/租约、元数据、存储、UI、命令/权限、错误/背压、性能、AOT 与反模式 |
| [wintask-task-list.md](wintask-task-list.md) | 全局发布门禁、各版本任务与验收、跨版本验收场景库 |
| [wintask-technical-solution.md](wintask-technical-solution.md) | 技术栈、架构、采集、UI、历史与诊断、只读接口、权限、路线与风险 |
| [awaui-dotnet11-technical-plan.md](awaui-dotnet11-technical-plan.md) | AwAUI 能力与约束、Shadcn 组件栈、ProcessTable、性能与实施路线 |
| [wintask-ui-ux-spec.md](wintask-ui-ux-spec.md) | 壳层、设计 token、各页面布局、设置、交互、无障碍与动效 |
| [wintask-context-menu-spec.md](wintask-context-menu-spec.md) | 各页面右键菜单矩阵与平铺入口 |
| [wintask-layout-and-drag-spec.md](wintask-layout-and-drag-spec.md) | 窗口尺寸断点、重排、列与面板拖拽、键盘替代 |
| [wintask-metrics-spec.md](wintask-metrics-spec.md) | 指标定义、公式、数据源、采样、缺失语义、单位与排序；v1.27 明确 GPU 进程显存按 `(pid,luid)` 去重与跨适配器求和契约 |
| [wintask-test-performance-plan.md](wintask-test-performance-plan.md) | 测试分层、基准机、性能门禁、黄金截图、soak 与 CI |
| [wintask-security-ipc-design.md](wintask-security-ipc-design.md) | 威胁模型、权限模型、UAC Helper、IFEO、更新安全、日志与隐私 |
| [wintask-optimization-plan.md](wintask-optimization-plan.md) | 综合优化方案 v4.3（v4.0 最优方案已实施）：Latest-Truth 实时采样与新鲜度 RT-01～RT-09（ADR-0052）、分组收尾 GR-04/GR-05（GR-01/02/03/06 按条件/环境保持现状或待验证）、蓝牙只读页 BT-01～BT-05 与 WinRT 窄例外（ADR-0053）、蓝牙仅开启显示与已连接设备电量（ADR-0054）、网络页 Wi-Fi 字段/字节速率/IPv6 单行与设备性能卡可用性显隐（ADR-0055）；指标准确性 M-01～M-06 实施（§46）；实施结果与未验证项见 [0.4.0 验证记录](wintask-0.4.0-verification.md) §41～§46 |
| [wintask-deep-audit-optimization-plan.md](wintask-deep-audit-optimization-plan.md) | 全链路深审计与极致性能优化方案 v1.2（2026-12-27，已实施）：20 项根因（共享快照源并发、UI 刷新竞态、历史写入伪成功与容量清理、同步重 I/O、发布/历史/PID 归属一致性、快照池引用安全、数据搬运与 UI 热路径）及 AUD-00～AUD-24 分阶段任务清单、目标架构、验收矩阵与回滚约束；AUD-18/19/20/22/23 残余性能项已全部补齐（窗口状态事件缓存、GPU 显存 `(pid,luid)` 契约、排序/成员缓冲池化、aria-label 内容签名缓存、性能页骨架增量化与资源模型缓存），同机 A/B 与证据见 §7 与验证记录 §60～§61（ADR-0061） |
| [wintask-full-reaudit-optimization-plan.md](wintask-full-reaudit-optimization-plan.md) | 全量重审与极致性能优化方案 v1.1（2026-12-27，实施中）：基于 `db3c346` 重新读取全量源码并结合 17 个分区审查，补全领域指标/设置、Windows 原生互操作与身份/服务/文件/托盘/蓝牙/频率问题、诊断/CLI/MCP、历史保留期/背压/导入边界、UI 本地化/无障碍/生命周期及测试可靠性缺口，给出 A–G 阶段任务、依赖退出条件、验收矩阵与回滚约束 |
| [wintask-full-reaudit-task-list.md](wintask-full-reaudit-task-list.md) | 全量重审与性能优化可执行任务清单 v1.0（2026-12-27，实施中）：将方案 A–G 共 93 项任务展开为可勾选执行项，逐项列出依赖、涉及文件、执行步骤、验收条件与回滚约束，并提供阶段闸门、验证命令与证据模板；2026-12-28 已按实际实现更新完成/部分完成状态 |
| [wintask-full-reaudit-verification-2026-12-28.md](wintask-full-reaudit-verification-2026-12-28.md) | 全量重审 2026-12-28 实施验证记录：构建/格式/全量测试/漏洞审计/黄金截图/AOT 发布与性能冒烟结果、按阶段改动摘要、明确未验证与未完成项 |
| [wintask-drawing-surface-performance-plan.md](wintask-drawing-surface-performance-plan.md) | 高频渲染与 DrawingSurface 性能优化方案 v1.3（2026-12-27，已实施）：PERF-00 完整夹具归因与 PERF-01 原型四闸门结果、DrawingSurface 图表迁移与增量区域缓存（含详情逐字段绑定）、死代码清理与条件任务（PERF-06/07/10/11）结论、A/B 数据与残余（ADR-0062/§62）；契约见 ADR-0062 |
| [wintask-drawing-surface-task-list.md](wintask-drawing-surface-task-list.md) | DrawingSurface 与高频渲染优化任务清单 v1.0（已执行）：PERF-00～PERF-11 可勾选执行项、依赖/阶段闸门、验收/回滚与实施结果摘要（487 测试、新黄金 `golden-20261227-16` 75 张、AOT 31,089,664 B；详情已绑定、旧构建器已清理） |
| [wintask-ui-rendering-improvement-plan.md](wintask-ui-rendering-improvement-plan.md) | UI 渲染分层与改进方案 v1.0（2026-12-28，建议）：三层混合契约（AwAUI 元素树/本地 CSS、DrawingSurface 自绘、原生 GDI/软件光栅）与准入规则、现状实测量化证据；UI-01～UI-10 改进清单（规格纠偏与 ADR-0063、E09/E07/E08/E04/E05/E12/E13/E15 收口、可复现性能页基准入库、自绘结构守卫、历史页遗留 SVG 收敛、实机验证缺口） |
| [wintask-gui-memory-optimization-plan.md](wintask-gui-memory-optimization-plan.md) | 真实 GUI 内存与剩余优化方案 v1.2（2026-12-28，已实施）：统一优化方案，记录真实 GUI 与 Headless 实测基线、因果论证与取舍边界；复用并扩展现有 Desktop 探针，汇总 M0 探针、M1 启动懒加载瘦身、M2 渲染后端决策、M3 历史页与 SQLite 峰值治理、M4 缓存预算与内存压力回收、全量重审 18 项部分完成及 UI-06～UI-10 的优化内容、验收要点、必要性/价值、阶段闸门、验证矩阵和回滚约束；结果见 [验证记录](wintask-gui-memory-verification-2026-12-28.md) |
| [wintask-gui-memory-verification-2026-12-28.md](wintask-gui-memory-verification-2026-12-28.md) | 真实 GUI 内存与剩余优化 2026-12-28 验证记录：真实 GUI 探针矩阵、UI-06 性能页基准、30 项任务代码/测试/文档闭环、实体机 D3D11/150% DPI/高对比英文实机矩阵与未验证项（Win11、管理员 ETW、100/200% DPI、7 天 soak、指定基准机；用户 2026-12-28 书面接受差异） |
| [wintask-aot-memory-optimization-plan.md](wintask-aot-memory-optimization-plan.md) | NativeAOT 生产版内存优化方案 v1.0（2026-12-29，已实施）：基于 AOT/Release 真实探针与内存映射实测，拆分 GC/LOH、模块映像、共享映射、帧缓冲与原生堆；给出 AOT-M-01～AOT-M-12 可执行任务、退出性能页后的回收策略、渲染缓存/GC 调优、验证矩阵、目标与回滚约束；含 80 MB 总 WS 不可达的指标口径分析；结果见 [验证记录](wintask-aot-memory-optimization-verification-2026-12-29.md) |
| [wintask-aot-memory-optimization-task-list.md](wintask-aot-memory-optimization-task-list.md) | NativeAOT 生产版内存优化可执行任务清单 v1.0（2026-12-29，已完成）：AOT-M-01～AOT-M-12 的依赖、涉及文件、执行步骤、验收条件、回滚与证据模板，含阶段闸门、AOT 探针命令、状态汇总与完成证据 |
| [wintask-aot-memory-optimization-verification-2026-12-29.md](wintask-aot-memory-optimization-verification-2026-12-29.md) | NativeAOT 生产版内存优化实施验证记录（2026-12-29）：基线/最终探针对照、A/B 数据、模块归因、AwAUI 上游材料、门禁结果、残余与未验证项、最终 AOT 产物与回滚方式 |
| [wintask-metrics-accuracy-plan.md](wintask-metrics-accuracy-plan.md) | 百分比指标与 CPU 频率准确性优化方案 v1.1（已实施 M-01～M-04、M-06；M-05 待 Win11 NPU 实机）：M-01 GPU 同物理引擎跨进程求和、M-02 CPU 频率单一快照源与新鲜度回退、M-03 磁盘百分比模式保留实际吞吐、M-04 网络全双工/多适配器说明、M-06 规格同步；任务清单 T-01～T-13，结果见验证记录 §46 |
| [wintask-optimization-task-list.md](wintask-optimization-task-list.md) | 历史任务清单 v2.0（UWP/打包应用与 Catalog 两项已实现，保留归档）；最新优化任务见 [wintask-optimization-plan.md](wintask-optimization-plan.md) §4～§7 与 [wintask-metrics-accuracy-plan.md](wintask-metrics-accuracy-plan.md) |
| [wintask-bluetooth-plan.md](wintask-bluetooth-plan.md) | 性能页蓝牙支持方案 v2.0（已合并到 [wintask-optimization-plan.md](wintask-optimization-plan.md)，保留跳转归档；正文见综合优化方案 §3.3 与 §7；BT-01～BT-05 已实施并由 ADR-0054 修订为仅开启时显示与已连接设备电量，BT-06 实机矩阵待物理 Win11 环境） |
| [wintask-0.4.0-verification.md](wintask-0.4.0-verification.md) | 0.4.0 实现与发布准备验证记录（悬停详情卡、自然光石墨灰暗色主题与清晰边界、性能页 V18 视觉落地、GPU 页与任务管理器数据对齐、移除硬件详情 Sheet、分组行去底色、逻辑处理器实时频率网格、统计实时刷新、管理列表排序、统一模态框、单页滚动设置、MCP 完善、进程列表/树默认折叠与分区级联折叠、全页底栏权限徽标固定最右、标题栏版本标识浅色融合与更新态略深、右侧详情抽屉滑入/滑出与统一详情视觉、哑光陶土危险色、UWP/打包应用窗口归属与身份聚合、Catalog 签名补齐、命令面板统一全局搜索、统一应用分组规则（Work Unit/包/AUMID/受控进程树/规范化路径）、分组双击与详情诊断模块重做、屏幕拾取器准星图标与过时界面文案清理、性能侧栏最小窗口显示修复与统一分隔条拖拽、四数据页顶部工具栏与搜索框统一设计、性能侧栏迷你图当前值端点、进程列表自动宽度修复、设置更新说明合并与树节点双击折叠、提示框文字换行修复、用户实机确认 7 天 soak 与 <80 MB 空闲工作集、综合优化方案 v4.0 实施（RT/GR/BT，§41）、修复窗口未激活/被遮挡时实时采样与渲染刷新（§42）、蓝牙仅开启显示与已连接设备电量（ADR-0054，§43）、网络页 Wi-Fi 字段/字节速率/IPv6 单行与设备性能卡可用性显隐（ADR-0055，§44）、统一拖拽缩放约束与最小尺寸收紧（ADR-0056，`ResizeConstraints`、窗口 800×520、Sheet 320–640/30%–90%、侧栏 220–460、列最小宽度下调与管理表键盘/ARIA/Esc，§45）、指标准确性 M-01～M-06 实施（GPU 引擎跨进程聚合、CPU 频率单一快照源、磁盘百分比模式实际吞吐、网络说明与规格同步，§46）、AwAUI 0.3.11→0.3.25 升级与适配（锁文件同步、无破坏性 API 适配、黄金基线更新与 AOT 发布，ADR-0057/§47）、最小窗口 800×520 布局重设计（ADR-0058：性能左资源栏/右侧详情保持、概览纵向滚动不变形、详情两列瓦片、70 张黄金与 432 测试，§48）、冗余代码与文件清理（未引用文件/类型/方法/22 项旧样式与 AOT 复验，§49）、整体性能优化（ADR-0059：分组模型重绑复用、应用视图去临时数组、进程表增量刷新与值键控渲染缓存、PDH/ETW/网络采集去分配，434 测试/70 黄金逐像素一致，§50）、性能页左侧栏固定 64 px 卡片与稳定滚动条槽/缩放不漂移/溢出纵向滚动（§51）、进程图标真实路径解析与服务/虚拟进程图标补齐及路径去重（§52）、32 位进程识别回退（PE 头/CorFlags）与统一描边徽章（ADR-0060/§53）、32 位徽章专用贴近界面底色 token 与明暗/高对比同步（§54）、最小窗口 800×520 四数据页压缩为单行紧凑图标工具栏与历史 KPI 5 列单行、32 位徽章文字降对比（§55）、托盘悬停卡片与右键菜单去标题/图标/状态/底部说明并只保留三项实时指标（§56）、隐藏 System Idle Process（PID 0）并从进程列表/计数/历史/CLI/MCP 排除（§57）、CPU 速度对齐任务管理器 `_Total` PDH 口径（详情字段“当前频率 / 基准频率”）与内存组合条四段使用中/已修改/备用/空闲重设计（§58）、进程列表 32 位徽章缩小为 15 px/10 px/3 px 圆角（§59）、全链路深审计优化实施（ADR-0061：快照单写多读/租约、有界执行器、PID 0 采集边界、历史失败传播与容量清理、schema v2 网络间隔、ETW readiness/PID 复用、元数据锁外解析、本地化索引与零复制视图，§60）、自动化结果与未验证项）、性能页 DrawingSurface 图表迁移与增量区域缓存（ADR-0062：ChartPlotPainter/ChartStyleCache、PERF-00 完整夹具归因、A/B 19 场景、详情逐字段绑定、旧构建器清理、487 测试、黄金 `golden-20261227-16` 75 张、AOT 31,089,664 B，§62）；后续 0.4.0 全量重审/GUI 内存/AOT 内存优化与 2026-12-29 发布准备见 §63 与对应验证记录（最终全量测试全部通过（0 失败、0 跳过）、75 张黄金截图 `golden-20261229-release-0.4.0` 逐像素一致、AOT 31,709,184 字节 SHA-256 `78cbf63e…1ac4e1`、SBOM 42 组件） |
| [wintask-0.3.0-verification.md](wintask-0.3.0-verification.md) | 0.3.0 实现验证、实测数据、发布复验与未验证项 |
| [wintask-0.2.0-verification.md](wintask-0.2.0-verification.md) | 0.2.0 实现验证历史记录 |
| [wintask-0.1.0-verification.md](wintask-0.1.0-verification.md) | 0.1.0 实现验证历史记录 |
| [release-notes-0.4.0.md](release-notes-0.4.0.md) | 0.4.0 发布说明（只保留主要新增与改进；详细验证见验证记录） |
| [release-notes-0.3.0.md](release-notes-0.3.0.md) | 0.3.0 历史发布说明 |
| [release-notes-0.2.0.md](release-notes-0.2.0.md) | 0.2.0 历史发布说明 |
| [release-notes-0.1.0.md](release-notes-0.1.0.md) | 0.1.0 历史发布说明 |
| [adr/README.md](adr/README.md) | ADR 索引与模板 |

## 版本规则

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布；
- 发布说明（`docs/release-notes-X.Y.Z.md`）只保留“X.Y.Z 主要新增与改进”，使用初级程序员也能看懂的通俗简体中文、精简且面向用户描述变化；不要附加验证状态、测试计数或内部决策编号（这些记录在 `docs/wintask-X.Y.Z-verification.md`）。
