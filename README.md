<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="96" height="96" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>更快、更清楚、更诚实的 Windows 任务管理器。</strong></p>
  <p>看进程、找卡顿、查资源占用——一个打开就顺手的小工具。</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask"><img src="assets/branding/wintask-badge.svg" alt="WinTask 0.3.0" /></a>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <a href="https://awaui.com"><img src="assets/branding/awaui-badge.svg" alt="AwAUI 0.3.11" /></a>
    <a href="https://github.com/yuebo119/WinTask/releases"><img src="https://img.shields.io/badge/release-0.3.0-2563EB?style=flat-square&logo=github&logoColor=white" alt="0.3.0" /></a>
    <a href="#下载与运行"><img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 | 11" /></a>
  </p>
  <p>
    <a href="https://dotnet.microsoft.com/download/dotnet/11.0"><img src="https://img.shields.io/badge/.NET-11-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 11" /></a>
    <a href="https://learn.microsoft.com/dotnet/csharp/whats-new/csharp-15"><img src="https://img.shields.io/badge/C%23-15-239120?style=flat-square" alt="C# 15" /></a>
    <a href="https://learn.microsoft.com/dotnet/core/deploying/native-aot/"><img src="https://img.shields.io/badge/NativeAOT-single%20file-334155?style=flat-square" alt="NativeAOT single file" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-22C55E?style=flat-square&logo=opensourceinitiative&logoColor=white" alt="MIT" /></a>
  </p>
  <p><strong>简体中文</strong> · <a href="README.en.md">English</a></p>
</div>

WinTask 是一个用 C# 写的 Windows 任务管理器替代品。它只有一个 `WinTask.exe`，大约 27 MB，不用安装、不需要管理员权限，零遥测、不采集任何使用数据，可在设置中配置启动时检查更新。

> **当前状态：0.3.0 已实现并通过本地发布前验证（发布说明已准备，等待授权发布）；最新 GitHub Release 仍为 0.2.0。** 历史黑匣子与历史页、Why Slow 诊断、等待链、签名/哈希、规则、泄漏提示、启动影响、只读 CLI/MCP、单文件内嵌 SQLite 与更新检查均已包含；0.3.0 与 0.1.0/0.2.0 均未做 EV 代码签名，Windows 可能提示未知发布者；关于页与设置 → 更新支持检查 GitHub Releases 并校验更新（启动检查可配置）。

## 界面

<p align="center">
  <a href="assets/readme/processes-light-1240x800.png"><img src="assets/readme/processes-light-1240x800.png" alt="进程页：自绘虚拟化进程表" width="49%" /></a>
  <a href="assets/readme/performance-cpu-1240x800.png"><img src="assets/readme/performance-cpu-1240x800.png" alt="性能页：CPU 概览与逻辑处理器" width="49%" /></a>
</p>
<p align="center"><sub>进程 · 应用 / 树 / 列表三视图与语义热图　　·　　性能 · CPU 概览、逻辑处理器与可解释统计</sub></p>

## 你可以用它做什么

**找到“电脑为什么卡”。** 打开就能看到每个进程占了多少 CPU、内存、磁盘、网络和显卡。点一下表头排序，或者直接搜索进程名、PID、命令行；鼠标停在行上时会暂时冻结排序，不会出现“刚要点就被刷新走”的情况。

**不只是看，还能立即处理。** 结束卡死的程序或整棵进程树、切换效率模式、调整优先级、暂停后恢复、打开文件所在位置。结束关键系统进程前会有确认和保护，减少误操作。

**看清整台机器的状态。** 性能页把 CPU、内存、磁盘、网络、每块显卡和电池分开呈现：总体曲线、每个逻辑处理器的负载、GPU 引擎和显存、磁盘健康（设备支持时）等。窗口变窄时会自动换行重排，不会挤在一起或互相遮挡。

**安静、克制，默认安全。** 标准权限即可运行；需要管理员的操作会按次请求 UAC，用完即退。没有后台服务，没有内核驱动，没有广告，也没有遥测。读不到的数据明确显示为“—”，不会用 0 冒充。

## 用起来顺手的细节

- **快捷键和命令面板**：按 `Ctrl+K` 输入“性能”“设置”或进程名即可跳转；`Ctrl+F` 直接在进程页搜索。
- **像原生应用一样操作窗口**：标题栏可拖动、双击最大化，四边和四角都能缩放；Windows 11 使用 Mica 材质，Windows 10 自动回退为纯色。
- **小窗口也保持整齐**：最小支持 960×600；性能页资源列表把迷你图放在左边、文字放在右边，内容再长也能看清。
- **统一的图标与状态提示**：应用与托盘使用同一枚 W-Pulse 图标；托盘开启 CPU 提示时，只改变右上角小圆点的颜色，不改变图标本身。
- **看得舒服**：支持中文/英文、浅色/深色/高对比主题；缺失数据统一显示“—”，图表在缺样处断开，不编造曲线。

## 现在能做什么

| 页面 | 0.3.0 已实现 | 后续版本 |
|---|---|---|
| 进程 | 友好名称与真实应用图标、应用身份/进程树分组与可配置分区、32 位徽章、29 列完整列管理与拖拽换位、详情/窗口操作、窗口拾取、高级操作、文件占用 | 持续改进 |
| 性能 | CPU/内存/磁盘/网络/多 GPU/电池/NPU，内核时间叠加、概览/详情、硬件与电池详情、图表悬停竖线与实际值 | 持续改进 |
| 设置与托盘 | 命令面板、13 类设置、托盘统一状态卡片与热键、中英文、三套主题、0.5 s 采样、桌面/任务栏监控、更新与清理策略 | 持续改进 |
| 服务 / 启动 / 连接 | 服务启停/启动类型/删除/转到进程；启动项枚举与启停/删除、启动影响；TCP/UDP 连接分组、应用图标与断开 IPv4 TCP | 持续改进 |
| 历史 | 7 天本地历史黑匣子（SQLite WAL，可配 14/30 天与 2 GB）、趋势/事件时间线/Top 进程/诊断、回放、观察列表、`.wtrace` 导出与只读导入 | 持续改进 |
| 诊断与自动化 | Why Slow 诊断、等待链、签名/哈希、进程转储、UAC 虚拟化、规则、泄漏提示、只读 CLI 与导出、MCP 只读接口（默认关闭） | 持续改进 |

## 技术栈

| 类别 | 技术选型 |
|---|---|
| 语言与运行时 | C# 15 / .NET 11（`net11.0`），NativeAOT 单文件发布；x64 首发、ARM64 后续 |
| UI 与渲染 | AwAUI 0.3.11 + Shadcn 组件体系 + Tailwind v4 + Lucide 图标；自研虚拟化 `ProcessTable`（DOM 表头 + 原生滚动 + `DrawingSurface` 自绘表体）与 SVG/`DrawingSurface` 轻量图表 |
| Windows 采集与互操作 | NT API、ETW、PDH、DXGI、IP Helper、SCM、Restart Manager；通过 `LibraryImport` 与 `GeneratedComInterface` 源生成调用，不依赖 WMI / `System.Management` |
| 架构与数据流 | `Domain → Engine → Windows/Storage → UI → Desktop` 单向分层；列式 SoA 快照 + 池化不可变快照租约；轻量 CQS；UI 不直接 P/Invoke |
| 配置与存储 | `System.Text.Json` 源生成设置（原子写、版本迁移、损坏回退）；历史存储使用单 WAL SQLite（Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0），NativeAOT 单文件内嵌原生库并按 SHA-256 校验释放 |
| 权限与安全 | 默认标准权限 + 按次 UAC Helper（同一 `WinTask.exe` 子模式）；命名管道 ACL 与命令白名单；无常驻服务、无内核驱动、零遥测 |
| 测试与工具链 | TUnit 1.95.10（Microsoft.Testing.Platform）、AwAUI Headless、GoldenShots 离屏黄金截图、性能/启动探针、NativeAOT 冒烟测试 |
| 构建与发布 | .NET SDK 11.0.101（`global.json` 固定）、`packages.lock.json` 依赖锁定、GitHub Actions CI/Release、单文件 `WinTask.exe` + `SHA256SUMS.txt` + CycloneDX SBOM |

## 下载与运行

发布包在 [Releases](https://github.com/yuebo119/WinTask/releases) 页面：

- **直接运行**：下载 `WinTask.exe`（NativeAOT 单文件），双击即可使用；无需安装，也不需要管理员权限。
- **校验**：对比 `SHA256SUMS.txt` 中 `WinTask.exe` 的 SHA-256；许可与第三方组件声明内嵌在应用“关于”页中。

系统要求：Windows 10 22H2 x64（19045）或更高版本，也支持 Windows 11 23H2+。0.1.0、0.2.0 与 0.3.0 均未做 EV 代码签名，Windows 可能提示“未知发布者”。

<details>
<summary><strong>从源码构建（给开发者）</strong></summary>

需要 .NET SDK 11.0.101（已在 `global.json` 固定）。

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## 质量与验证

WinTask 不靠“感觉”判断快不快、准不准。每次发布前会运行 232 项自动化测试、42 张逐像素比对的界面截图，并检查 NativeAOT 单文件构建、依赖漏洞和隐藏密钥。

实际用起来也很轻：单文件约 27 MB，冷启动约 0.12 秒（0.1.0 实测），热启动约 0.10–0.14 秒（0.3.0 实测），打开上千行进程表排序也只要约 1 毫秒。你可以在设置 → 更新配置启动后延迟检查（默认开启，可关闭），也可在关于页随时手动检查；检查仅访问 GitHub Releases 获取版本与 `SHA256SUMS.txt`，发现新版本可下载或取消，下载后校验 `WinTask.exe` 与代码签名（如有）；未签名构建需要确认后才会重启并安装，失败保留当前版本并支持回滚。0.3.0 已完成 232 项自动化测试、42 张黄金截图与 15.4 秒 soak 冒烟；完整 7 天稳定性测试未在发布前执行；虚拟机矩阵按 ADR-0014 不做；完整数据与未验证项见 [0.3.0 验证记录](docs/wintask-0.3.0-verification.md)。

## 更多文档

- [文档索引](docs/README.md)
- [架构设计](docs/wintask-architecture-design.md) · [UI/UX 规范](docs/wintask-ui-ux-spec.md)
- [0.3.0 验证记录](docs/wintask-0.3.0-verification.md) · [0.3.0 发布说明](docs/release-notes-0.3.0.md) · [0.2.0 验证记录](docs/wintask-0.2.0-verification.md) · [0.1.0 验证记录](docs/wintask-0.1.0-verification.md) · [更新日志](CHANGELOG.md)
- [品牌资产](assets/branding/README.md) · [交互原型](prototype/README.md) · [架构决策记录](docs/adr/README.md)

## 社区与反馈

- 遇到问题或有功能建议：[GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- 发现安全问题：请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开提交 issue
- 想参与改进：先看 [CONTRIBUTING.md](CONTRIBUTING.md) 和 [AGENTS.md](AGENTS.md)

### WinTask 交流群

QQ 群：**861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask 交流群二维码（群号 861701503）" width="220" />

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

第三方组件许可声明：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
