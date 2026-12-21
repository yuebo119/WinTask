# 文档索引

> 本目录包含 WinTask 的产品、架构、设计与验证文档。  
> **不入 Git 库的本地调研文档**：`docs/wintask-ultimate-analysis.md`（已在 `.gitignore` 排除，本地保留）。

## 权威顺序

1. `wintask-architecture-design.md` — 架构与 Q1–Q14 决策
2. `wintask-task-list.md` — 版本范围与验收表
3. 专项规格：`wintask-ui-ux-spec.md`、`wintask-context-menu-spec.md`、`wintask-layout-and-drag-spec.md`、`wintask-metrics-spec.md`、`wintask-test-performance-plan.md`、`wintask-security-ipc-design.md`
4. `wintask-technical-solution.md` — 完整技术方案汇总
5. `awaui-dotnet11-technical-plan.md` — AwAUI + C#/.NET 11 技术方案（含 CLI/LLM 资源）
6. `wintask-implementation-readiness-audit.md` — 实现就绪审计（原型→任务追溯、可行性、开工缺口）
7. `adr/` — 架构决策记录（AwAUI/运行时、单 exe、历史/SQLite、发布门禁）
8. 本地调研（不入库）：`wintask-ultimate-analysis.md`

## 文档列表

| 文档 | 版本 | 内容 |
|---|---|---|
| [wintask-architecture-design.md](wintask-architecture-design.md) | v2.4 | 架构总纲、Q1–Q14、执行域、SoA/租约、元数据、存储、UI、命令/权限、错误/背压、性能、AOT、反模式 |
| [wintask-task-list.md](wintask-task-list.md) | v2.3 | 全局门禁 G-01～G-08、0.1.0/0.2.0/0.3.0 任务与验收、SC-01～SC-14 |
| [wintask-technical-solution.md](wintask-technical-solution.md) | v1.3 | 完整技术栈、架构、采集、UI、历史、权限、性能、路线、风险 |
| [awaui-dotnet11-technical-plan.md](awaui-dotnet11-technical-plan.md) | v1.3 | AwAUI 评估、Shadcn 选型、CLI/LLM 资源、ProcessTable、性能、路线 |
| [wintask-ui-ux-spec.md](wintask-ui-ux-spec.md) | v1.1 | 0.1.0 可施工级 UI/UX：壳层、token、进程页、性能页、设置、交互、无障碍 |
| [wintask-context-menu-spec.md](wintask-context-menu-spec.md) | v1.0 | Windows 任务管理器逐页右键菜单对照、WinTask 各页菜单矩阵、平铺入口与版本归属 |
| [wintask-layout-and-drag-spec.md](wintask-layout-and-drag-spec.md) | v1.0 | 窗口模型、960–1280+ 断点重排、列宽/列换位/Sheet/侧栏拖拽、键盘替代与验收 |
| [wintask-metrics-spec.md](wintask-metrics-spec.md) | v1.1 | 指标定义/公式/数据源/采样/缺失/单位/排序/验证 |
| [wintask-test-performance-plan.md](wintask-test-performance-plan.md) | v1.1 | 测试分层、物理基准机、P95/回归门禁、黄金截图、soak、CI |
| [wintask-security-ipc-design.md](wintask-security-ipc-design.md) | v1.1 | 威胁模型、权限模型、UAC Helper IPC/白名单、IFEO、更新、日志、0.2/0.3 预留 |
| [wintask-implementation-readiness-audit.md](wintask-implementation-readiness-audit.md) | v1.0 | 实现就绪审计：原型→任务追溯矩阵、可实现性/降级、统一决策、Phase 0 缺口与开工结论 |
| [wintask-phase0-verification.md](wintask-phase0-verification.md) | v1.0 | Phase 0 工程验证记录：脚手架/依赖锁/CI、AwAUI 0.3.0-preview.1/Shadcn Headless、ProcessTable 1000 行、AOT 发布与启动冒烟、性能基线与缺口 |
| [wintask-0.1.0-verification.md](wintask-0.1.0-verification.md) | v1.2 | 0.1.0 实现验证记录：功能范围、自动化测试 100/100、列式 SoA + 自绘 ProcessTable、AwAUI 0.3.1、低分配采样/空闲内存收缩、AOT 单文件、真实窗口/探针/性能基线、工作集门禁缺口与发布前未验证项 |
| [adr/README.md](adr/README.md) | v1.5 | ADR 索引与模板（0001 AwAUI/运行时、0002 单 exe、0003 历史/SQLite、0004 发布门禁/平台、0005 AwAUI 0.3 预览升级、0006 TUnit 测试栈、0007 AwAUI 0.3.0-preview.2 升级、0008 G-01 性能门禁评估、0009 AwAUI 0.3.0 正式版与进程图标、0010 列式 SoA 与自绘 ProcessTable、0011 渲染与内存基线优化、0012 AwAUI 0.3.1 升级、0013 低分配采样与空闲内存收缩） |

## 版本规则

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。
