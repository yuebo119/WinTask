# 文档索引

> 本目录包含 WinTask 的产品、架构、设计与验证文档，全部随仓库跟踪。

## 权威顺序

1. `wintask-architecture-design.md` — 架构与 Q1–Q14 决策
2. `wintask-task-list.md` — 版本范围与验收表
3. 专项规格：`wintask-ui-ux-spec.md`、`wintask-context-menu-spec.md`、`wintask-layout-and-drag-spec.md`、`wintask-metrics-spec.md`、`wintask-test-performance-plan.md`、`wintask-security-ipc-design.md`
4. `wintask-technical-solution.md` — 完整技术方案汇总
5. `awaui-dotnet11-technical-plan.md` — AwAUI + C#/.NET 11 技术方案与 CLI 说明
6. `wintask-implementation-readiness-audit.md` — 实现就绪审计（原型→任务追溯、可行性、开工缺口）
7. `adr/` — 架构决策记录（AwAUI/运行时、单 exe、历史/SQLite、发布门禁）
8. `wintask-ultimate-analysis.md` — 产品与工程分析（已去除第三方项目与外部来源描述）

## 文档列表

| 文档 | 版本 | 内容 |
|---|---|---|
| [wintask-architecture-design.md](wintask-architecture-design.md) | v3.0 | 架构总纲、Q1–Q14、执行域、SoA/租约、元数据、存储、UI、命令/权限、错误/背压、性能、AOT、反模式（含 13 分类设置、ADR-0032–0038） |
| [wintask-task-list.md](wintask-task-list.md) | v3.12 | 全局门禁 G-01～G-08（含 ADR-0014 的 0.1.0 门禁调整）、0.1.0 发布与重发（单文件发布模型/关于页重设计/GitHub Releases 更新流程）、0.2.0 全部任务与收尾改进及 2026-12-23 未签名发布（ADR-0024）、0.3.0 任务验收与 2026-12-24 未签名发布（ADR-0038）、SC-01～SC-14 |
| [wintask-technical-solution.md](wintask-technical-solution.md) | v1.4 | 完整技术栈、架构、采集、UI、历史、权限、性能、路线、风险 |
| [awaui-dotnet11-technical-plan.md](awaui-dotnet11-technical-plan.md) | v2.1 | AwAUI 能力与约束、Shadcn 单一组件栈、CLI、ProcessTable、性能、路线（当前 AwAUI 0.3.11，ADR-0027） |
| [wintask-ultimate-analysis.md](wintask-ultimate-analysis.md) | v2.0 | 产品与工程分析：问题定义、需求空间、产品原则、度量口径、架构与路线图 |
| [wintask-ui-ux-spec.md](wintask-ui-ux-spec.md) | v1.15 | 可施工级 UI/UX：无边框壳层、命令面板、token、进程页/管理页/性能页、窄窗口重排、13 分类设置、仅状态栏过期提示、32 位进程徽章、IOPS/其他 I/O 详情、本地化应用/服务/浏览器子进程名称、按进程树分组、应用组标题取主程序应用名、连接页应用图标、视觉与交互细节、无障碍 |
| [wintask-context-menu-spec.md](wintask-context-menu-spec.md) | v1.3 | Windows 任务管理器逐页右键菜单对照、WinTask 各页菜单矩阵、精简与自动翻转、平铺入口与版本归属 |
| [wintask-layout-and-drag-spec.md](wintask-layout-and-drag-spec.md) | v1.3 | 窗口模型（无边框 WS_POPUP + 应用拖动/双击 + 透明边缘缩放层）、960–1280+ 断点重排、列宽/列换位/Sheet/侧栏拖拽、资源卡拖动排序、右键菜单避让、键盘替代与验收 |
| [wintask-metrics-spec.md](wintask-metrics-spec.md) | v1.7 | 指标定义/公式/数据源/采样/缺失/单位/排序/验证（按进程树分组、分区/统一列表、组标题主程序应用名与 Session 0 主程序选择、归属原因、Stale 仅状态栏提示、32 位进程标志、其他 I/O/总 I/O/IOPS 口径） |
| [wintask-test-performance-plan.md](wintask-test-performance-plan.md) | v1.2 | 测试分层、物理基准机、P95/回归门禁、黄金截图、soak、CI；冷启动清缓存测量、ADR-0014 门禁调整与 0.2.0 验证进展 |
| [wintask-security-ipc-design.md](wintask-security-ipc-design.md) | v1.2 | 威胁模型、权限模型、UAC Helper IPC/白名单、IFEO、GitHub Releases 更新安全（ADR-0020）、日志、0.2/0.3 预留 |
| [wintask-implementation-readiness-audit.md](wintask-implementation-readiness-audit.md) | v1.0 | 实现就绪审计：原型→任务追溯矩阵、可实现性/降级、统一决策、Phase 0 缺口与开工结论 |
| [wintask-phase0-verification.md](wintask-phase0-verification.md) | v1.0 | Phase 0 工程验证记录：脚手架/依赖锁/CI、AwAUI 0.3.0-preview.1/Shadcn Headless、ProcessTable 1000 行、AOT 发布与启动冒烟、性能基线与缺口 |
| [wintask-0.1.0-verification.md](wintask-0.1.0-verification.md) | v1.12 | 0.1.0 正式发布与重发验证记录：2026-12-22 收口 + 发布前界面修复 ADR-0017 + 扁平化图标 + 关于页与法律文档重设计 + 正式版关于页/发布文案 + 锁文件锁定还原修复 + 发布资产精简 ADR-0019 + 0.1.0 重发单文件发布/GitHub Releases 更新流程/关于页重设计 ADR-0020/0021（历史基线 108/108 测试、AOT 17,852,416 字节、28 张截图、NSIS 安装卸载；0.1.0 重发 109/109 测试、AOT 17,745,920 字节、29 张黄金截图含 `about-update-1240x800.png`、单文件 `WinTask.exe` + `SHA256SUMS.txt` 发布验证、更新流程集成/Headless 测试）、冷启动/热启动/UI tick、UAC/IFEO/ETW 管理员端到端、未签名发布与剩余外部项 |
| [wintask-0.2.0-verification.md](wintask-0.2.0-verification.md) | v1.0 | 0.2.0 实现验证记录：服务/启动/连接/文件占用/完整进程表/窗口与高级操作、AwAUI 0.3.6、收尾改进、视觉重设计与配色校准、144 项测试、42 张黄金截图、AOT 20,579,328 字节、性能探针、发布前复验及未验证项；2026-12-23 未签名正式发布（ADR-0024） |
| [wintask-0.3.0-verification.md](wintask-0.3.0-verification.md) | v1.14 | 0.3.0 实现验证记录：历史黑匣子、历史页、诊断、WCT、签名哈希、规则、泄漏提示、启动影响、转储与 UAC 虚拟化、只读 CLI/MCP、**分项目 237 项测试**、AwAUI 0.3.11（ADR-0027）、性能与内存优化（ADR-0028）、单文件 SQLite 与清理策略（ADR-0029/0030）、更新检查与加固（ADR-0031）、应用分组/分区（ADR-0032）、数据可靠性加固（ADR-0033）、进程友好名称与真实图标（ADR-0034）、仅状态栏过期提示与 32 位徽章（ADR-0035）、主程序应用名与分组标题修复（ADR-0036）、按进程树分组与主程序显示选择（ADR-0037）、最终发布复验与未验证项；2026-12-24 未签名正式发布（ADR-0038） |
| [release-notes-0.1.0.md](release-notes-0.1.0.md) | v1.7 | WinTask 0.1.0 正式版（重发）发布说明：单文件下载与校验、功能（新版关于页与 GitHub Releases 更新流程）、验证状态、已知限制（未签名/单文件分发）、升级/回滚/卸载说明 |
| [release-notes-0.2.0.md](release-notes-0.2.0.md) | v1.2 | 发布说明（WinTask 0.2.0，未签名，ADR-0024）：新增与改进（管理页/文件占用/完整进程表/视觉与交互）、验证状态 |
| [release-notes-0.3.0.md](release-notes-0.3.0.md) | v1.3 | WinTask 0.3.0 发布说明（未签名，ADR-0038）：历史黑匣子/诊断/CLI/MCP、进程表与界面（含主程序应用名、按进程树分组与主程序显示）、性能可靠性与交付改进、验证状态与未验证项 |
| [adr/README.md](adr/README.md) | v1.26 | ADR 索引与模板（0001–0013 + 0014 0.1.0 发布门禁调整、0015 0.1.0 收口、0016 窗口缩放与界面交互修复、0017 无边框窗口/资源列表/响应式排版/排序冻结修复、0018 0.1.0 未签名正式发布、0019 发布资产精简、0020 单文件发布与 GitHub Releases 更新流程、0021 关于页重设计与更新交互、0022 AwAUI 0.3.6 升级、0023 0.2.0 管理页面与完整进程表、0024 0.2.0 未签名发布与 72 h soak 记录、0025 0.3.0 历史黑匣子、诊断引擎与只读接口、0026 AwAUI 0.3.8 升级与全局 UI 收口、0027 AwAUI 0.3.11 升级与性能优化、0028 标签切换与管理表内存优化、0029 NativeAOT 单文件内嵌 SQLite 原生库、0030 本地数据清理策略配置与后台调度、0031 启动更新检查与更新流程加固、0032 应用视图分组口径与分区策略、0033 数据可靠性加固、0034 进程友好名称与真实图标、0035 过期提示仅保留状态栏与 32 位进程标识、0036 应用组标题以主程序应用名为准、0037 按进程树分组与主程序显示选择、0038 0.3.0 未签名发布与 7 天 soak 记录） |

## 版本规则

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。
