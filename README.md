# WinTask

**高性能、低延迟、低内存的 Windows 任务管理器替代品**  
C# 15 / .NET 11 NativeAOT · AwAUI + Shadcn · 单文件 `WinTask.exe` · MIT

> 开发期统一名称：**WinTask**。对外公开品牌、商标与商店名称待商业化前再评估。

## 当前状态

**0.1.0 开发中，尚未发布；核心功能与架构专项已实现，但仍受 G-01 空闲工作集门禁阻塞（≤80 MB），按 ADR-0008 方案 A 达标前不发布。**

- 已实现（2026-12-21）：进程页（自绘 `ProcessTable` + 列式 SoA 快照、三视图、默认 8 列、热图、真实应用图标、详情 Sheet、多选批量与右键菜单）、性能页（CPU/内存/磁盘/过滤后的真实网络适配器/多 GPU/电池，统计栏可拖动并持久化，硬件/电池详情）、托盘/热键/设置 7 分类/中英文 UI、动作与按次 UAC Helper、IFEO 安全策略、更新验签、便携打包脚本；AwAUI 升级到最新 **0.3.3**（ADR-0012；经 0.3.1 过渡并用 `--no-cache` 绕过旧 NuGet HTTP 索引缓存；保留显式组合根，不采用 `@inject`）；低分配采样与空闲内存收缩（ADR-0013）；ADR-0005～0013。
- 自动化验证：Release 构建 0 警告、格式检查通过、**100/100 测试**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 实机集成 23）、NativeAOT 单文件 **16.97 MiB（17,799,168 字节）**、AotSmoke、23 张黄金截图 `--check` 与 `--check-english` 通过；详见 [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md)。
- 性能现状（Win10 22H2 / 32 逻辑处理器 / 150% DPI / `--software` AOT）：跳转滚动 P95 **11.43–12.52 ms**（≤16.7 ms 通过）、平滑 P95 **2.26–2.96 ms**、排序 P95 **1.08–1.25 ms**、UI tick P95 **2.90–3.95 ms**（≤4 ms 通过）、热启动平均 73.40–85.10 ms / P95 **77.75–107.50 ms**（≤150 ms 通过）；空闲工作集 **93.7–99.5 MB**（稳定轮次 96.3–99.5 MB；活动窗口轮询 94.2–96.8 MB；默认 D3D11 117.6–125.4 MB），较 0.3.0 上轮下降约 12–13 MB，但本机仍**未达 ≤80 MB 门禁**（同机最小 AwAUI 窗口 80.5 MB，含第三方输入法注入约 30 MB；干净基准机/VM 复测仍必要）；真正冷启动 ≤400 ms、VM 矩阵、IME/Narrator/UIA、EV 签名/NSIS 实编、72 h soak 仍待验证。
- 下一步：在干净物理基准机/VM（无第三方输入法 TSF 注入）复测并解决工作集差距（AwAUI/渲染器基线与 D3D11 驱动资源、业务常驻项），复跑门禁；同时完成外部验证与发布交付资源，G-01 全项达标后才进入 0.1.0 发布流程。

## 目标

- 完全替代 Windows 任务管理器：进程、性能、服务、启动、连接、历史。
- 最低目标 Windows 10 22H2 x64（19045）；主力 Windows 11 23H2+；ARM64 后续。
- 0.1.0 首发：进程核心 + 性能页（含电池/硬件详情）+ 全部性能指标；服务/启动/连接在 0.2.0，历史/Why Slow/WCT/CLI 在 0.3.0。
- 默认标准权限 + 按次 UAC Helper；无常驻服务、无驱动；默认离线、零遥测；默认不替换任务管理器（设置可一键启用/恢复）。

## 文档

| 文档 | 内容 |
|---|---|
| [wintask-architecture-design.md](docs/wintask-architecture-design.md) | 架构设计（v2.4，Q1–Q14 决策） |
| [wintask-task-list.md](docs/wintask-task-list.md) | 任务清单与验收表（v2.4） |
| [wintask-technical-solution.md](docs/wintask-technical-solution.md) | 完整技术方案汇总 |
| [awaui-dotnet11-technical-plan.md](docs/awaui-dotnet11-technical-plan.md) | AwAUI + C#/.NET 11 技术方案（含 CLI/LLM 资源） |
| [wintask-ui-ux-spec.md](docs/wintask-ui-ux-spec.md) | UI/UX 设计规范（0.1.0 可施工级） |
| [wintask-context-menu-spec.md](docs/wintask-context-menu-spec.md) | 右键菜单规范（Windows 任务管理器逐页对照、菜单矩阵、版本归属） |
| [wintask-layout-and-drag-spec.md](docs/wintask-layout-and-drag-spec.md) | 窗口适配与拖拽交互规范（响应式断点、列宽/换位、Sheet/侧栏分隔线、键盘替代） |
| [wintask-metrics-spec.md](docs/wintask-metrics-spec.md) | 指标口径实现级规格 |
| [wintask-test-performance-plan.md](docs/wintask-test-performance-plan.md) | 测试与性能验证计划 |
| [wintask-security-ipc-design.md](docs/wintask-security-ipc-design.md) | 安全与权限/IPC 设计 |
| [wintask-implementation-readiness-audit.md](docs/wintask-implementation-readiness-audit.md) | 实现就绪审计（原型→任务追溯、可行性、统一决策、开工缺口） |
| [adr/README.md](docs/adr/README.md) | 架构决策记录（AwAUI/运行时、单 exe、历史/SQLite、发布门禁、AwAUI 0.3 升级、TUnit 测试栈、列式 SoA 与自绘 ProcessTable、渲染/内存基线） |

完整索引见 [docs/README.md](docs/README.md)。

## 交互原型与品牌资产

- [prototype/](prototype/README.md)：全功能高保真 HTML 交互原型（现代壳层、命令面板、六页面、响应式窗口、列宽/换位/Sheet/侧栏拖拽、统一数据表/Sheet/对话框），可直接用 Edge/Chrome 离线打开 `prototype/index.html`。
- [assets/branding/](assets/branding/README.md)：原创 **W-Pulse** 品牌图标（SVG 主稿、16–1024 px PNG、多尺寸 ICO、托盘单色资源与可复现生成脚本）。

## 构建与运行

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet publish tests/WinTask.AotSmoke -c Release -r win-x64 -p:PublishAot=true
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

开发工具（可选）：AwAUI CLI 是开发/CI 便利层，不是构建必需；本机尚未安装，详见 `docs/awaui-dotnet11-technical-plan.md` 1.4 节。当前验证结果与已知性能缺口见 [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md)。

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。安全问题请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开 issue。

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

---

## English overview

WinTask is a high-performance, low-latency Windows Task Manager replacement built with **C# 15 / .NET 11 NativeAOT + AwAUI (Shadcn)**. It targets Windows 10 22H2 x64 (19045) and Windows 11 23H2+, runs as a single `WinTask.exe` with standard privileges by default, uses per-action UAC elevation, no service or driver, offline by default, zero telemetry, and is MIT licensed.

**Status:** 0.1.0 in development (not released); solution scaffold, dependency locks, CI workflow, and Phase 0 verification are complete. See [docs/README.md](docs/README.md) for the full document index (Chinese).
