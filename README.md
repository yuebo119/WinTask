# WinTask

**高性能、低延迟、低内存的 Windows 任务管理器替代品**  
C# 15 / .NET 11 NativeAOT · AwAUI + Shadcn · 单文件 `WinTask.exe` · MIT

> 开发期统一名称：**WinTask**。对外公开品牌、商标与商店名称待商业化前再评估。

## 当前状态

**0.1.0 规划中，尚未发布，也尚未创建解决方案脚手架。**

- 已完成：产品/竞品分析、技术方案、架构设计（Q1–Q14）、任务清单与验收表、UI/UX 设计规范、指标口径规格、测试与性能验证计划、安全与权限/IPC 设计、仓库基础文件。
- 下一步：Phase 0 工程脚手架 + 最小采集/快照/UI 垂直切片。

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
| [wintask-metrics-spec.md](docs/wintask-metrics-spec.md) | 指标口径实现级规格 |
| [wintask-test-performance-plan.md](docs/wintask-test-performance-plan.md) | 测试与性能验证计划 |
| [wintask-security-ipc-design.md](docs/wintask-security-ipc-design.md) | 安全与权限/IPC 设计 |

完整索引见 [docs/README.md](docs/README.md)。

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
