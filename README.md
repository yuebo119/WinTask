<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="96" height="96" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>更快、更清楚、更诚实的 Windows 任务管理器。</strong></p>
  <p>看进程、找卡顿、查资源占用——一个打开就顺手的小工具。</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask"><img src="assets/branding/wintask-badge.svg" alt="WinTask 0.4.0" /></a>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <a href="https://awaui.com"><img src="assets/branding/awaui-badge.svg" alt="AwAUI 0.3.25" /></a>
    <a href="https://github.com/yuebo119/WinTask/releases"><img src="https://img.shields.io/badge/release-0.4.0-2563EB?style=flat-square&logo=github&logoColor=white" alt="0.4.0" /></a>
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

WinTask 是一个用 C# 15 / .NET 11 编写的 Windows 任务管理器替代品：单个 `WinTask.exe` 约 31 MB，无需安装、默认标准权限、零遥测，把实时进程、性能监控、本地历史、卡顿诊断与只读自动化接口收进一个打开即用的小工具。

> **当前版本：0.4.0（2026-12-29 完成发布准备，未做 EV 代码签名，ADR-0065）。** 在 0.3.0 基础上带来统一行悬停详情卡、自然光石墨灰暗色主题、性能页 V18 与 GPU 页对齐、统一应用分组规则、全局搜索中心、DrawingSurface 图表与默认软件渲染、GUI 与 NativeAOT 内存优化及默认应用视图/统一列表等改进；详见 [0.4.0 发布说明](docs/release-notes-0.4.0.md)。

## 界面

<p align="center">
  <a href="assets/readme/processes-light-1767x1205.png"><img src="assets/readme/processes-light-1767x1205.png" alt="进程页：应用树分组、资源热图与 32 位徽章" width="49%" /></a>
  <a href="assets/readme/performance-cpu-logical-1767x1205.png"><img src="assets/readme/performance-cpu-logical-1767x1205.png" alt="性能页：逻辑处理器实时利用率、频率与总览统计" width="49%" /></a>
</p>
<p align="center"><sub>进程 · 应用 / 树 / 列表三视图、应用分组与资源热图　　·　　性能 · 逻辑处理器实时利用率与频率、总览统计</sub></p>

## 核心亮点

- **启动快、响应快**：NativeAOT 单文件发布；热启动平均 **120.6 ms**（P95 **125.4 ms**）；1000 行进程表排序 P95 **1.11 ms**、平滑滚动 P95 **1.59 ms**、远距跳转 P95 **4.63 ms**；性能页 600 进程/300 s CPU 概览 UI 帧平均 **3.83 ms**；UI tick P95 **0.04–0.07 ms**。
- **看得懂、找得到根因**：统一应用分组（Work Unit、MSIX 包/AUMID、受控进程树、规范化路径）、默认应用视图 + 统一列表、主程序友好名称与 32 位徽章、行悬停详情卡；Why Slow 规则诊断、等待链、签名与 SHA-256、进程转储、泄漏提示与启动影响。
- **本地历史黑匣子**：单 WAL SQLite 保存 7 天历史（可配 14/30 天、2 GB 上限），后台并行加载、事件时间线、Top 进程、回放、观察列表与 `.wtrace` 导出/只读导入。
- **轻量而克制**：默认软件渲染 + DrawingSurface 自绘图表；真实历史库 10 分钟内存由约 260–270 MB 工作集降至 **162.9 MB**（约 −38%）；NativeAOT 空闲 60 s 工作集 144.3–145.7 MB / 私有 99.8–101.6 MB。
- **默认安全、零遥测**：标准权限运行，需要管理员的动作按次请求 UAC 并即用即退；无常驻服务、无内核驱动、默认不联网（仅可配置的更新检查访问 GitHub Releases）；日志脱敏。
- **自动化友好**：只读 `--cli` 提供稳定 `schemaVersion=1` JSON 与 CSV/JSON/`.wtrace` 导出；可选只读 MCP 接口（同用户命名管道，默认关闭）。

## 功能全景

| 模块 | 已实现能力 |
|---|---|
| **进程** | 29 列完整列管理（显示/顺序/宽度持久化、表头拖拽换位、列宽拖动、自动宽度）；默认应用视图 + 统一列表（折叠分组、分区级联折叠、树节点/分组双击折叠）；Work Unit/包身份/受控进程树/规范化路径统一分组；本地化友好名称、服务主机名、浏览器/Electron 子进程角色与真实图标；32 位（WOW64）徽章；行悬停详情卡；详情 Sheet（签名/哈希、等待链、转储、泄漏提示、窗口）；效率模式、优先级、亲和性、CPU 集、暂停/恢复、结束进程树、窗口操作与拾取、文件占用查询 |
| **性能** | 性能页 V18（800×520 起自由缩放、资源栏流式缩放、全宽统计块、悬停实际值）；CPU（总体/逻辑处理器/NUMA、实时频率）、内存组合四段、磁盘（活动时间/吞吐/响应/SMART）、网络（Wi-Fi PHY/SSID/信号/字节速率/IPv6）、多 GPU 页（2×2 引擎卡片、多/单引擎、历史图、温度/时钟）、电池、蓝牙只读页；DrawingSurface 自绘动态图表与 60/120/300 秒历史 |
| **服务 / 启动 / 连接** | 统一列排序与虚拟化列表、悬停详情卡；服务启停、重启、暂停/恢复、启动类型、删除、转到进程与承载服务；启动项启停/删除与登录后 0–120 s 启动影响；IPv4/IPv6 TCP/UDP 连接、按应用分组与真实图标、隐藏系统连接、断开 IPv4 TCP |
| **历史** | 1 秒内存缓冲 + 5 秒批量落盘；超过 7 天按分钟聚合（含每分钟 Top 20）；进程启停生命周期（ETW/快照差分，命令行脱敏）；CPU/内存/磁盘/GPU 事件与采样空档；历史页 1h/24h/7d、后台并行加载、KPI、趋势、事件时间线、Top 进程、诊断建议、回放、`.wtrace` 导出/导入 |
| **诊断与自动化** | 7 条本地确定性 Why Slow 规则（20 ms 预算）、证据跳转与提醒中心；基础规则（通配匹配优先级/效率模式，可回滚）；泄漏提示；只读 CLI（`processes/performance/services/startup/history/diagnosis/version/export`）；MCP 只读接口（默认关闭，6 个白名单工具） |
| **设置与体验** | 13 类设置（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于）单页滚动；中文/英文、自然光石墨灰浅/深/高对比、强调色、减少动效；`Ctrl+K` 全局搜索中心（页面/操作/设置/进程/服务/启动/连接/历史/规则）；全局热键、托盘状态卡片与自绘右键菜单；标题栏版本胶囊更新闭环；清理策略（启动/退出/定时/手动，严格白名单）；单文件内嵌 SQLite 原生库校验释放 |

## 实测性能与质量

| 指标 | 实测结果 | 目标 / 说明 |
|---|---|---|
| 1000 行进程表排序 | 平均 0.72 ms，P95 **1.11 ms**，最大 3.18 ms | ≤100 ms |
| 1000 行平滑滚动 | P95 **1.59 ms**，最大 2.01 ms | ≤16.7 ms |
| 1000 行远距跳转 | P95 **4.63 ms**，最大 17.61 ms（单次离群） | ≤16.7 ms |
| 热启动（5 次启动探针） | 首轮 177.0 ms；预热后 4 次平均 **120.6 ms**、P95 **125.4 ms** | ≤150 ms |
| UI tick | P95 **0.04–0.07 ms** | ≤4 ms |
| 性能页 UI 帧（600 进程/300 s，5 次 + 1 预热） | CPU 概览平均 3.83 ms / P95 6.47 ms / 335 KB；32 核逻辑页平均 8.39 ms / P95 8.53 ms / 734 KB | 结构/资源重建无增长；正式门禁以物理基准机为准 |
| 历史查询（热层帧 / 7 天帧 / 24 h Top 进程） | 0.015 ms / 10 ms / 17 ms | ≤10 / ≤100 / ≤100 ms |
| 空闲内存（AOT 60 s，隔离数据） | WS **144.3–145.7 MB**、私有 **99.8–101.6 MB**、PrivateWS **84.6–86.0 MB**；性能页返回 WS 147.3 MB | 总 WS **≤80 MB 门禁未达标**，已记录差异接受 |
| 自动化测试 | 0.4.0 发布准备时全部通过（0 失败、0 跳过） | 分项目计数见 [验证记录](docs/wintask-0.4.0-verification.md) |
| 界面回归 / 英文扫描 | 0.4.0 发布准备时 75 张黄金截图逐像素一致，UI 英文扫描全部通过 | 0 容差；计数见验证记录 |
| 发布产物 | NativeAOT 单文件 **31,709,184 字节**（SHA-256 `78cbf63e…1ac4e1`，见 Release `SHA256SUMS.txt`），SBOM 42 组件 | 无旁置 `e_sqlite3.dll` |

> 测试环境：Windows 10 22H2 x64（19045）、.NET SDK 11.0.101、32 逻辑处理器、150% DPI、标准权限、默认软件渲染。2026-12-26 用户实机确认 200% DPI/高对比/长提示文本与 7 天 soak 未发现问题（未记录具体数值，最终构建未重跑完整 7 天 soak）；最终候选 5 次启动探针 P95 125.4 ms、15 s soak 冒烟（实际 20.3 s）通过；VM 矩阵按 ADR-0014 不做；完整数据与未验证项见 [0.4.0 验证记录](docs/wintask-0.4.0-verification.md) §63。

## 技术架构

| 类别 | 方案 |
|---|---|
| 语言与运行时 | C# 15 / .NET 11（`net11.0`），NativeAOT 单文件发布；x64 首发、ARM64 后续 |
| UI 与渲染 | AwAUI 0.3.25（本地 Shadcn 风格样式 + 构建期 Tailwind 样式生成 + 自研线条图标）；自研虚拟化 `ProcessTable`（DOM 表头 + 原生滚动 + `DrawingSurface` 自绘表体）；性能页与历史页趋势图、迷你图统一使用 `DrawingSurface` 自绘（线宽随斜率变化的统一墨线风格 + 增量区域缓存）；默认软件渲染（`--d3d` 可选 Direct3D 11） |
| Windows 采集与互操作 | NT API、ETW、PDH、DXGI、IP Helper、SCM、Restart Manager；`LibraryImport` 源生成调用；不依赖 WMI、反射、`dynamic` 或 EF Core |
| 架构与数据流 | `Domain → Engine → Windows/Storage → UI → Desktop` 单向分层；列式 SoA 快照 + 池化不可变快照租约 + 共享基础快照叠加列；UI 只读快照；命令异步经策略/权限管线；轻量 CQS |
| 存储与数据 | `System.Text.Json` 源生成设置（原子写/迁移/损坏回退）；历史使用单 WAL SQLite（Microsoft.Data.Sqlite 11.0.1 + SQLite 3.55.0）；`.wtrace` 为 ZIP + SQLite + 清单；NativeAOT 单文件内嵌原生库并按 SHA-256 校验释放 |
| 内存治理 | 受控回收策略（`WT_MEMORY_RECLAIM`）、离页释放页面组件/状态、渲染缓存预算、硬件源按需初始化（DXGI 快路径/无电池跳过 SetupAPI/无蓝牙跳过 WinRT）、GC `ConserveMemory=5`；真实 GUI 与 AOT 内存矩阵见验证记录 |
| 权限与安全 | 默认标准权限 + 按次 UAC Helper（同一 exe 子模式）；命名管道 ACL、调用者校验与命令白名单；无常驻服务、无内核驱动、零遥测 |
| 测试与交付 | TUnit 1.95.10（Microsoft.Testing.Platform）、AwAUI Headless、GoldenShots 离屏截图、性能/启动探针、AotSmoke；GitHub Actions CI/Release；单文件 `WinTask.exe` + `SHA256SUMS.txt` + CycloneDX SBOM |

## 下载与运行

发布包见 [GitHub Releases](https://github.com/yuebo119/WinTask/releases)：

- **直接运行**：下载 `WinTask.exe`（NativeAOT 单文件）双击即可；无需安装，也不需要管理员权限。
- **校验**：用 `SHA256SUMS.txt` 核对 `WinTask.exe` 的 SHA-256；许可与第三方声明内嵌在“关于”页。
- **系统要求**：Windows 10 22H2 x64（19045）或更高，支持 Windows 11 23H2+。当前发布未做 EV 代码签名，Windows 可能提示“未知发布者”。
- **数据与卸载**：设置、日志与历史保存在 `%LOCALAPPDATA%\WinTask`；删除 `WinTask.exe` 即卸载，残留数据需手动删除该目录。更新在关于页手动检查，或由设置 → 更新按延迟启动检查（默认开启，仅访问 GitHub Releases，校验 SHA-256/Authenticode，失败保留旧版并回滚）。

## 从源码构建

<details>
<summary><strong>开发者构建命令</strong></summary>

需要 .NET SDK 11.0.101（已在 `global.json` 固定）。

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

</details>

## 已知限制与验证范围

- **未签名发布**：0.1.0–0.4.0 均未做 EV 代码签名；签名基础设施保留，提供证书后可签名发布。
- **内存门禁**：最终 AOT 空闲 60 s 总工作集 144.3–145.7 MB、私有 99.8–101.6 MB，高于 ≤80 MB 总 WS 门禁；当前 `AwAUI + NativeAOT + 软件渲染` 架构下不可达，已按用户选择保留口径并记录差异接受；默认软件渲染下 D3D11 为可选后端（内存显著更高）。
- **长时稳定性**：2026-12-26 用户实机确认 7 天 soak 未发现问题（未记录数值），最终 2026-12-29 构建未重跑完整 7 天；外部 MCP 客户端联调、Win11 实机、管理员会话实时 ETW 与 100–200% DPI 实机等沿用未验证记录。
- **无障碍与后续项**：Narrator/NVDA 与中文 IME 人工验收仍待补充；外部哈希信誉查询（0.4-006）未纳入本版，移至 0.5+ 候选。
- **不做内核能力**：0.1.0–0.4.0 不含内核驱动、CPU/主板温度或内存时序/温度等内核传感器；不引入常驻服务。

## 文档与社区

- [文档索引](docs/README.md) · [架构设计](docs/wintask-architecture-design.md) · [UI/UX 规范](docs/wintask-ui-ux-spec.md)
- [0.4.0 验证记录](docs/wintask-0.4.0-verification.md) · [0.4.0 发布说明](docs/release-notes-0.4.0.md) · [更新日志](CHANGELOG.md) · [架构决策记录](docs/adr/README.md)
- 遇到问题或有功能建议：[GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- 发现安全问题：请按 [SECURITY.md](SECURITY.md) 私下报告，不要公开提交 issue
- 参与改进：先看 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [AGENTS.md](AGENTS.md)

### WinTask 交流群

QQ 群：**861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask 交流群二维码（群号 861701503）" width="220" />

## AI 声明

WinTask 的全部代码均由 AI 生成。当前 0.4.0 版本的全部代码由 DeepSeek V4.1 Flash 1214 生成；项目的需求定义、方案决策、代码审查、测试验证与发布管理由维护者负责。功能、性能与限制说明均以仓库中的验证记录、自动化测试和发布产物为准。

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

第三方组件许可声明：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
