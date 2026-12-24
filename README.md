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

WinTask 是一个用 C# 15 / .NET 11 编写的 Windows 任务管理器替代品：单个 `WinTask.exe` 约 27 MB，无需安装、默认标准权限、零遥测，把实时进程、性能监控、本地历史、卡顿诊断与只读自动化接口收进一个打开即用的小工具。

> **当前版本：0.3.0（2026-12-24 正式发布，未做 EV 代码签名，ADR-0038）。** 新增历史黑匣子与历史页、Why Slow 诊断、等待链、签名/哈希、规则、泄漏提示、启动影响、只读 CLI/MCP，以及单文件内嵌 SQLite、清理策略与启动更新检查。0.1.0–0.3.0 均未做 EV 代码签名，Windows 可能提示“未知发布者”。

## 界面

<p align="center">
  <a href="assets/readme/processes-light-1240x800.png"><img src="assets/readme/processes-light-1240x800.png" alt="进程页：自绘虚拟化进程表" width="49%" /></a>
  <a href="assets/readme/performance-cpu-1240x800.png"><img src="assets/readme/performance-cpu-1240x800.png" alt="性能页：CPU 概览与逻辑处理器" width="49%" /></a>
</p>
<p align="center"><sub>进程 · 应用 / 树 / 列表三视图与语义热图　　·　　性能 · CPU 概览、逻辑处理器与可解释统计</sub></p>

## 核心亮点

- **快而轻**：NativeAOT 单文件启动，热启动平均 **130 ms**（P95 **147 ms**）；1000 行进程表排序 P95 **1.25 ms**、平滑滚动 P95 **2.18 ms**、远距跳转 P95 **12.47 ms**；UI tick P95 **0.04–0.07 ms**。
- **诚实的数据**：缺失统一显示“—”，不伪造 0；CPU 采用标准口径 `Δ进程CPU时间 ÷ (ΔWall × 逻辑处理器数)`；GPU 取最忙引擎并显示引擎名；电源使用情况为 5 档语义估算。
- **看得懂、找得到根因**：应用身份 + 进程树分组、主程序友好名称、32 位徽章；Why Slow 规则诊断、等待链（WCT）、签名与 SHA-256、进程转储、UAC 虚拟化、泄漏提示与启动影响。
- **本地历史黑匣子**：单 WAL SQLite 保存 7 天历史（可配 14/30 天、2 GB 上限），支持事件时间线、Top 进程、回放、观察列表与 `.wtrace` 导出/只读导入。
- **默认安全、零遥测**：标准权限运行，需要管理员的动作按次请求 UAC 并即用即退；无常驻服务、无内核驱动、默认不联网（仅可配置的更新检查访问 GitHub Releases）；日志脱敏。
- **自动化友好**：只读 `--cli` 提供稳定 `schemaVersion=1` JSON 与 CSV/JSON/`.wtrace` 导出；可选只读 MCP 命名管道（默认关闭）。

## 功能全景

| 模块 | 已实现能力 |
|---|---|
| **进程与诊断** | 29 列完整列管理（显示/顺序/宽度持久化、表头拖拽换位、列宽拖动）；应用身份/进程树分组、可配置分区或统一列表；本地化友好名称、`svchost` 服务主机名、浏览器/Electron 子进程角色；32 位 WOW64 徽章；详情 Sheet（签名/哈希、等待链、UAC 虚拟化、转储、泄漏提示、窗口列表）；效率模式、优先级、亲和性、CPU 集、暂停/恢复、结束进程树、窗口操作与拾取、文件占用查询（Restart Manager + 句柄扫描兜底） |
| **性能监控** | CPU（总体/逻辑处理器/NUMA、内核时间叠加）、内存、磁盘（活动时间/吞吐/响应/队列，SMART 健康在设备支持时显示）、网络、多 GPU（引擎/显存）、NPU、电池（趋势与放电功率估算）；60/120/300 秒图表、悬停竖线与实际值、可拖动资源卡与侧栏、硬件/电池详情 Sheet |
| **服务 / 启动 / 连接** | SCM 服务枚举与启停/重启/暂停/恢复/启动类型/删除/转到进程/承载服务；启动项（Run 32/64、启动文件夹、应用包、计划任务）启停/删除与登录后 0–120 s 启动影响；IPv4/IPv6 TCP/UDP 连接、按应用分组与真实图标、隐藏系统连接、断开 IPv4 TCP |
| **历史黑匣子** | 1 s 热层内存环 + 5 s 温层写入；超过 7 天按分钟聚合（含每分钟 Top 20）；ETW/差分生命周期与脱敏命令行；CPU/内存/磁盘/GPU 事件与采样空档；历史页 1h/24h/7d、KPI 卡、趋势、事件时间线、Top 进程、诊断建议、回放与 `.wtrace` 导出/导入（自动切换只读副本） |
| **诊断与自动化** | 7 条本地确定性 Why Slow 规则（20 ms 预算）、证据跳转与提醒中心；等待链、签名/哈希、转储、UAC 虚拟化；基础规则（通配匹配优先级/效率模式，支持回滚）；泄漏提示；只读 CLI（`processes/performance/services/startup/history/diagnosis/version/export`）；MCP 只读接口（默认关闭） |
| **设置与体验** | 13 类设置（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于）；中文/英文、浅色/深色/高对比、强调色、减少动效；命令面板 `Ctrl+K`、全局热键、托盘统一状态卡片与自绘右键菜单；清理策略（启动/退出/定时/手动，严格白名单）；启动更新检查与回滚；单文件内嵌 SQLite 原生库校验释放 |

## 实测性能与质量

| 指标 | 实测结果 | 目标 / 说明 |
|---|---|---|
| 1000 行进程表排序 | 平均 0.77 ms，P95 **1.25 ms**，最大 2.48 ms | ≤100 ms |
| 1000 行平滑滚动 | P95 **2.18 ms**，最大 2.44 ms | ≤16.7 ms |
| 1000 行远距跳转 | P95 **12.47 ms**，最大 15.76 ms | ≤16.7 ms |
| 热启动（5 次探针，预热 4 次） | 平均 **130.3 ms**，P95 **146.9 ms** | ≤150 ms |
| UI tick | P95 **0.04–0.07 ms** | ≤4 ms |
| 历史查询（热层帧 / 7 天帧 / 24 h Top 进程） | 0.015 ms / 10 ms / 17 ms | ≤10 / ≤100 / ≤100 ms |
| 启动工作集（3 s 探针） | 114.2–119.9 MB，私有 73.2–76.1 MB | **≤80 MB 门禁未达标**，列为后续优化项 |
| 自动化测试 | **237/237**（Domain 20、Engine 96、Windows 集成 44、UI Headless 77） | 0 失败、0 跳过 |
| 界面回归 / 英文扫描 | **42/42** 黄金截图逐像素一致；2,145 条词条通过 | 0 容差 |
| 发布产物 | NativeAOT 单文件 **27,035,136 字节**（SHA-256 `a9c88180…`），SBOM 44 组件 | 无旁置 `e_sqlite3.dll` |

> 测试环境：Windows 10 22H2 x64（19045）、.NET SDK 11.0.101、32 逻辑处理器。完整 7 天 soak 未在发布前执行（仅完成 15.3 s 冒烟），VM 矩阵按 ADR-0014 不做；完整数据与未验证项见 [0.3.0 验证记录](docs/wintask-0.3.0-verification.md)。

## 技术架构

| 类别 | 方案 |
|---|---|
| 语言与运行时 | C# 15 / .NET 11（`net11.0`），NativeAOT 单文件发布；x64 首发、ARM64 后续 |
| UI 与渲染 | AwAUI 0.3.11 + Shadcn 组件体系 + Tailwind v4 + Lucide 图标；自研虚拟化 `ProcessTable`（DOM 表头 + 原生滚动 + `DrawingSurface` 自绘表体）与轻量 SVG/`DrawingSurface` 图表 |
| Windows 采集与互操作 | NT API、ETW、PDH、DXGI、IP Helper、SCM、Restart Manager；`LibraryImport` / `GeneratedComInterface` 源生成调用；不依赖 WMI、反射、`dynamic` 或 EF Core |
| 架构与数据流 | `Domain → Engine → Windows/Storage → UI → Desktop` 单向分层；列式 SoA 快照 + 池化不可变快照租约；UI 只读快照；命令异步经策略/权限管线；轻量 CQS |
| 存储与数据 | `System.Text.Json` 源生成设置（原子写/迁移/损坏回退）；历史使用单 WAL SQLite（Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0）；`.wtrace` 为 ZIP + SQLite + 清单；NativeAOT 单文件内嵌原生库并按 SHA-256 校验释放 |
| 权限与安全 | 默认标准权限 + 按次 UAC Helper（同一 exe 子模式）；命名管道 ACL、调用者校验与命令白名单；无常驻服务、无内核驱动、零遥测 |
| 测试与交付 | TUnit 1.95.10（Microsoft.Testing.Platform）、AwAUI Headless、GoldenShots 离屏截图、性能/启动探针、AotSmoke；GitHub Actions CI/Release；单文件 `WinTask.exe` + `SHA256SUMS.txt` + CycloneDX SBOM |

## 下载与运行

发布包见 [GitHub Releases](https://github.com/yuebo119/WinTask/releases)：

- **直接运行**：下载 `WinTask.exe`（NativeAOT 单文件）双击即可；无需安装，也不需要管理员权限。
- **校验**：用 `SHA256SUMS.txt` 核对 `WinTask.exe` 的 SHA-256；许可与第三方声明内嵌在“关于”页。
- **系统要求**：Windows 10 22H2 x64（19045）或更高，支持 Windows 11 23H2+。当前发布未做 EV 代码签名，Windows 可能提示“未知发布者”。
- **数据与卸载**：设置、日志与历史保存在 `%LOCALAPPDATA%\WinTask`；删除 `WinTask.exe` 即卸载。更新在关于页手动检查，或由设置 → 更新按延迟启动检查（默认开启，仅访问 GitHub Releases，校验 SHA-256/Authenticode，失败保留旧版并回滚）。

## 从源码构建

<details>
<summary><strong>开发者构建命令</strong></summary>

需要 .NET SDK 11.0.101（已在 `global.json` 固定）。

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## 已知限制与验证范围

- **未签名发布**：0.1.0–0.3.0 均未做 EV 代码签名；签名基础设施保留，提供证书后可签名发布。
- **长时稳定性**：7 天完整 soak 未在发布前执行（仅 15.3 s 冒烟）；VM 内 WCT 权限矩阵、管理员会话 ETW 短命进程与外部 MCP 客户端联调尚未实机验证。
- **内存门禁**：启动工作集 114.2–119.9 MB，高于 80 MB 空闲工作集门禁，需后续定位预取/缓存/UI 常驻开销。
- **不做内核能力**：0.1.0–0.3.0 不含内核驱动、CPU/主板温度或内存时序/温度等内核传感器；不引入常驻服务。

## 文档与社区

- [文档索引](docs/README.md) · [架构设计](docs/wintask-architecture-design.md) · [UI/UX 规范](docs/wintask-ui-ux-spec.md)
- [0.3.0 验证记录](docs/wintask-0.3.0-verification.md) · [0.3.0 发布说明](docs/release-notes-0.3.0.md) · [更新日志](CHANGELOG.md) · [架构决策记录](docs/adr/README.md)
- 遇到问题或有功能建议：[GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- 发现安全问题：请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开提交 issue
- 参与改进：先看 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [AGENTS.md](AGENTS.md)

### WinTask 交流群

QQ 群：**861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask 交流群二维码（群号 861701503）" width="220" />

## AI 声明

WinTask 的全部代码均由 AI 生成。当前 0.3.0 版本的全部代码由 DeepSeek V4.1 Flash 1214 生成；项目的需求定义、方案决策、代码审查、测试验证与发布管理由维护者负责。功能、性能与限制说明均以仓库中的验证记录、自动化测试和发布产物为准。

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

第三方组件许可声明：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
