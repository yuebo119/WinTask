# WinTask

[![CI](https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg)](https://github.com/yuebo119/WinTask/actions/workflows/ci.yml)

**高性能、低延迟、低内存的 Windows 任务管理器替代品**  
C# 15 / .NET 11 NativeAOT · AwAUI + Shadcn · 单文件 `WinTask.exe` · MIT

> 开发期统一名称：**WinTask**。对外公开品牌、商标与商店名称待商业化前再评估。

## 当前状态

**0.1.0 发布候选已就绪（2026-12-22）：本地功能、自动化测试、管理员端到端、性能门禁（按 ADR-0014 跳过工作集与 72 h soak，VM 测试不做）与发布交付已完成；正式对外发布待 EV 证书签名与生产更新 URL/公钥注入。**

- 已实现（2026-12-22）：进程页（自绘 `ProcessTable` + 列式 SoA 快照、三视图、默认 8 列、热图、真实应用图标、详情 Sheet、多选批量与右键菜单）、性能页（CPU/内存/磁盘/过滤后的真实网络适配器/多 GPU/电池，资源列表迷你图在左/文字在右，左右分隔条可拖动并持久化，硬件/电池详情，960×600 单列自动高度滚动不重叠）、原生托盘（动态 CPU 图标、自定义悬停卡片、右键菜单）、热键/设置 7 分类/中英文 UI、动作与按次 UAC Helper、IFEO 安全策略、ETW 每进程网络（专用会话，不与共享 NT Kernel Logger 冲突）、更新验签与发布时注入机制、便携 ZIP 与 NSIS 安装包；AwAUI **0.3.3**（ADR-0012）；低分配采样与空闲内存收缩（ADR-0013）；Win11 Mica 恢复（Win10 纯色回退）；ADR-0005～0017（含无边框 WS_POPUP 窗口、标题栏拖动/双击、透明边缘缩放、命令面板居中与悬停后排序修复）。
- 自动化验证：Release 构建 0 警告、格式检查通过、**107/107 测试**（Domain 15、Engine/Storage 41、UI Headless 24、Windows 集成 27）、NativeAOT 单文件 **16.98 MiB（17,800,192 字节）**、AotSmoke、26 张黄金截图 `--check` 与 `--check-english` 通过；详见 [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md) 与 [docs/release-notes-0.1.0.md](docs/release-notes-0.1.0.md)。
- 性能现状（Win10 22H2 / 32 逻辑处理器 / 150% DPI）：跳转滚动 P95 **12.20 ms**（≤16.7 ms 通过）、平滑 P95 **2.39 ms**、排序 P95 **1.16 ms**、UI tick P95 **3.22–3.48 ms**（≤4 ms 通过）、热启动 P95 **75.2 ms**（≤150 ms 通过）、冷启动（清文件缓存模拟）软件 P95 **118.06 ms** / 默认 D3D11 P95 **125.86 ms**（≤400 ms 通过）；空闲工作集约 95.6–95.9 MB（按 ADR-0014 跳过 0.1.0 门禁，历史数据保留）。
- 管理员端到端（本机，按需 UAC）：UAC Helper 提权结束目标进程、IFEO 启用→接管 `taskmgr.exe`→恢复、ETW `Microsoft-Windows-Kernel-Network` 流量采集均通过；真实窗口 UIA（20 行/8 表头/命令面板）、中文文本输入、Narrator 启动与托盘悬停卡片已实测；NSIS 3.11 安装包本机静默安装/运行/卸载通过。
- 下一步：提供 EV 证书完成正式签名、注入官方 HTTPS 更新清单地址与 ECDSA 公钥后对外发布；干净基准机/VM 的工作集优化、72 h soak、Win11 Mica/200% DPI/IME 组合/Narrator 实读等按 0.1.x/0.2.0 后续补齐。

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
| [wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md) | 0.1.0 最终验证记录（107 测试、AOT、冷启动/热启动/UI tick、管理员端到端、无边框窗口/边缘缩放/性能分隔条/资源列表/960×600 排版/排序修复/UIA/托盘、发布交付与剩余外部项） |
| [release-notes-0.1.0.md](docs/release-notes-0.1.0.md) | 0.1.0 发布说明（功能、验证状态、已知限制、安装/卸载与更新） |
| [adr/README.md](docs/adr/README.md) | 架构决策记录（AwAUI/运行时、单 exe、历史/SQLite、发布门禁与 0.1.0 门禁调整、AwAUI 0.3.3、TUnit、列式 SoA/自绘 ProcessTable、渲染/内存基线、原生托盘与 ETW 加固） |

完整索引见 [docs/README.md](docs/README.md)。

## 交互原型与品牌资产

- [prototype/](prototype/README.md)：全功能高保真 HTML 交互原型（现代壳层、命令面板、六页面、响应式窗口、列宽/换位/Sheet/侧栏拖拽、统一数据表/Sheet/对话框），可直接用 Edge/Chrome 离线打开 `prototype/index.html`。
- [assets/branding/](assets/branding/README.md)：原创 **W-Pulse** 品牌图标（Windows 11 风格扁平化圆角方形 + 纯白 W 波形 + 扁平活性点；SVG 主稿、16–1024 px PNG、多尺寸 ICO、托盘单色资源与可复现生成脚本）。

## 构建与运行

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet publish tests/WinTask.AotSmoke -c Release -r win-x64 -p:PublishAot=true
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

发布打包（便携 ZIP、NSIS 安装包、SBOM、许可清单、发布说明、SHA-256；可选 EV 签名与更新通道注入）：

```powershell
# 使用已发布的 artifacts/publish/win-x64/WinTask.exe；-NsisPath 指向 makensis.exe 或所在目录
powershell -ExecutionPolicy Bypass -File scripts/release.ps1 -NsisPath "C:\tools\nsis-3.11\makensis.exe"

# 完整发布：重新 AOT 发布并嵌入更新通道配置、使用 EV 证书签名（可选时间戳）
powershell -ExecutionPolicy Bypass -File scripts/release.ps1 -Publish -NsisPath "..." `
  -UpdateChannelConfig local\update-channel.json -SigningCertThumbprint <EV证书指纹> -TimestampServer "http://timestamp.digicert.com"
```

更新通道密钥与签名清单见 `scripts/update-channel.ps1`（PowerShell 7）；冷启动测量见 `scripts/measure-cold-start.ps1`（管理员）。开发工具（可选）：AwAUI CLI 是开发/CI 便利层，不是构建必需；本机尚未安装，详见 `docs/awaui-dotnet11-technical-plan.md` 1.4 节。当前验证结果与剩余外部项见 [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md)。

## 贡献

见 [CONTRIBUTING.md](CONTRIBUTING.md)。安全问题请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开 issue。

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

---

## English overview

WinTask is a high-performance, low-latency Windows Task Manager replacement built with **C# 15 / .NET 11 NativeAOT + AwAUI (Shadcn)**. It targets Windows 10 22H2 x64 (19045) and Windows 11 23H2+, runs as a single `WinTask.exe` with standard privileges by default, uses per-action UAC elevation, no service or driver, offline by default, zero telemetry, and is MIT licensed.

**Status:** 0.1.0 release candidate (2026-12-22): core features, 107 tests, NativeAOT single-file build, cold/warm start and UI-tick gates, admin end-to-end (UAC Helper / IFEO / ETW), UIA and native tray hover card, and NSIS install/uninstall smoke are complete locally. Per ADR-0014, the idle working-set gate (measured ~96 MB), 72 h soak and VM testing are skipped for 0.1.0. Public release awaits EV code signing and production update URL/public-key injection. See [docs/README.md](docs/README.md) for the full document index (Chinese).
