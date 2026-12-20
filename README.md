# WinTask

**高性能、低延迟、低内存的 Windows 任务管理器替代品**  
C# 15 / .NET 11 NativeAOT · AwAUI + Shadcn · 单文件 `WinTask.exe` · MIT

> 开发期统一名称：**WinTask**。对外公开品牌、商标与商店名称待商业化前再评估。

## 当前状态

**0.1.0 规划中，尚未发布，也尚未创建解决方案脚手架。**

- 已完成：产品/技术方案、架构设计（Q1–Q14）、任务清单（v1.4）、UI/UX/右键/布局拖拽规范、指标口径、测试与性能计划、安全设计、实现就绪审计与 ADR、全功能 HTML 原型（v6）与 W-Pulse 品牌图标、仓库基础文件。
- 下一步：`0.1-000` Phase 0 工程脚手架/CI/依赖锁定 → 最小采集/快照/UI 垂直切片（开始实现前需用户确认提交当前基线）。

## 目标

- 完全替代 Windows 任务管理器：进程、性能、服务、启动、连接、历史。
- 最低目标 Windows 10 22H2 x64（19045）；主力 Windows 11 23H2+；ARM64 后续。
- 0.1.0 首发：进程核心 + 性能页（含电池/硬件详情）+ 全部性能指标；服务/启动/连接在 0.2.0，历史/Why Slow/WCT/CLI 在 0.3.0。
- 默认标准权限 + 按次 UAC Helper；无常驻服务、无驱动；默认离线、零遥测；默认不替换任务管理器（设置可一键启用/恢复）。

## 文档

| 文档 | 内容 |
|---|---|
| [wintask-architecture-design.md](docs/wintask-architecture-design.md) | 架构设计（v2.3，Q1–Q14 决策） |
| [wintask-task-list.md](docs/wintask-task-list.md) | 任务清单与验收表（v1.3） |
| [wintask-technical-solution.md](docs/wintask-technical-solution.md) | 完整技术方案汇总 |
| [awaui-dotnet11-technical-plan.md](docs/awaui-dotnet11-technical-plan.md) | AwAUI + C#/.NET 11 技术方案（含 CLI/LLM 资源） |
| [wintask-ui-ux-spec.md](docs/wintask-ui-ux-spec.md) | UI/UX 设计规范（0.1.0 可施工级） |
| [wintask-context-menu-spec.md](docs/wintask-context-menu-spec.md) | 右键菜单规范（Windows 任务管理器逐页对照、菜单矩阵、版本归属） |
| [wintask-layout-and-drag-spec.md](docs/wintask-layout-and-drag-spec.md) | 窗口适配与拖拽交互规范（响应式断点、列宽/换位、Sheet/侧栏分隔线、键盘替代） |
| [wintask-metrics-spec.md](docs/wintask-metrics-spec.md) | 指标口径实现级规格 |
| [wintask-test-performance-plan.md](docs/wintask-test-performance-plan.md) | 测试与性能验证计划 |
| [wintask-security-ipc-design.md](docs/wintask-security-ipc-design.md) | 安全与权限/IPC 设计 |
| [wintask-implementation-readiness-audit.md](docs/wintask-implementation-readiness-audit.md) | 实现就绪审计（原型→任务追溯、可行性、统一决策、开工缺口） |
| [adr/README.md](docs/adr/README.md) | 架构决策记录（AwAUI/运行时、单 exe、历史/SQLite、发布门禁） |

完整索引见 [docs/README.md](docs/README.md)。

## 交互原型与品牌资产

- [prototype/](prototype/README.md)：全功能高保真 HTML 交互原型（现代壳层、命令面板、六页面、响应式窗口、列宽/换位/Sheet/侧栏拖拽、统一数据表/Sheet/对话框），可直接用 Edge/Chrome 离线打开 `prototype/index.html`。
- [assets/branding/](assets/branding/README.md)：原创 **W-Pulse** 品牌图标（SVG 主稿、16–1024 px PNG、多尺寸 ICO、托盘单色资源与可复现生成脚本）。

## 构建与运行

工程脚手架尚未创建；创建后将在此补充：

```powershell
# 规划中的目标命令（脚手架落地后生效）
dotnet build WinTask.slnx -c Release
dotnet test WinTask.slnx
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

开发工具（可选）：AwAUI CLI 是开发/CI 便利层，不是构建必需；详见 `docs/awaui-dotnet11-technical-plan.md` 1.4 节。

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。安全问题请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开 issue。

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

---

## English overview

WinTask is a high-performance, low-latency Windows Task Manager replacement built with **C# 15 / .NET 11 NativeAOT + AwAUI (Shadcn)**. It targets Windows 10 22H2 x64 (19045) and Windows 11 23H2+, runs as a single `WinTask.exe` with standard privileges by default, uses per-action UAC elevation, no service or driver, offline by default, zero telemetry, and is MIT licensed.

**Status:** planning (0.1.0 not released; no solution scaffold yet). See [docs/README.md](docs/README.md) for the full document index (Chinese).
