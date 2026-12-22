<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="104" height="104" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>打开即用的 Windows 任务管理器，也是说清原因的轻量诊断台</strong></p>
  <p>原生性能 · 单文件 · 标准权限 · 无服务/无驱动 · 默认离线 · 零遥测</p>
  <p>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg?branch=main&style=flat-square" alt="CI" /></a>
    <img src="https://img.shields.io/badge/.NET-11.0-512BD4?style=flat-square" alt=".NET 11" />
    <img src="https://img.shields.io/badge/NativeAOT-single%20exe-2563EB?style=flat-square" alt="NativeAOT" />
    <img src="https://img.shields.io/badge/AwAUI-0.3.3-0EA5E9?style=flat-square" alt="AwAUI 0.3.3" />
    <img src="https://img.shields.io/badge/Windows-10%2022H2%20%7C%2011-0078D4?style=flat-square" alt="Windows 10 22H2 | Windows 11" />
    <img src="https://img.shields.io/badge/License-MIT-22C55E?style=flat-square" alt="MIT License" />
  </p>
  <p><strong>简体中文</strong> · <a href="README.en.md">English</a></p>
</div>

> **0.1.0 发布候选**
> 本地功能、108 项测试、NativeAOT 单文件、性能门禁与安装包验证已完成；正式发布待 EV 代码签名与生产更新通道注入。按 ADR-0014，0.1.0 跳过空闲工作集、72 h soak 与 VM 测试。

WinTask 用 **C# 15 / .NET 11 NativeAOT + AwAUI** 重做 Windows 任务管理器：单个 `WinTask.exe`，约 **17.8 MB**，打开快、滚动稳、数字诚实，默认不打扰系统。

## 为什么选择 WinTask

| | |
|---|---|
| **快，而且稳** | 列式 SoA 快照 + 池化不可变租约 + 自绘虚拟化进程表。冷启动 P95 **118 ms**，热启动 **75 ms**；1000 行排序 **1.16 ms**、平滑滚动 **2.39 ms**、UI tick **3.2–3.5 ms**。 |
| **原生 Windows 体验** | 无边框自绘标题栏与透明边缘缩放，Win11 Mica（Win10 纯色回退），Snap Layouts 命中区，960×600–1600×900 响应式布局；应用、安装器与托盘共用同一 W-Pulse 图标。 |
| **完整的进程与性能视图** | 应用/树/列表三视图、8 列、名称冻结、列头汇总、语义热图、详情 Sheet、多选批量与右键菜单；CPU/内存/磁盘/网络/多 GPU/电池/NPU，逻辑核、NUMA、SMART、硬件详情与可拖分隔条。 |
| **默认安全与隐私** | 标准权限运行，按次 UAC Helper；无服务、无驱动；默认离线、零遥测；IFEO 默认关闭且一键恢复；更新清单 ECDSA P-256 + SHA-256 + Authenticode 验签。 |
| **诚实且可验证** | 0、N/A、估算与过期严格区分，缺样图表断开不插值；108/108 测试、28/28 黄金截图、gitleaks、依赖漏洞审计、AOT 冒烟与 NSIS 安装/卸载验证。 |

## 界面

<p align="center">
  <a href="docs/screenshots/processes-light-1240x800.png"><img src="docs/screenshots/processes-light-1240x800.png" alt="进程页：自绘虚拟化进程表" width="49%" /></a>
  <a href="docs/screenshots/performance-cpu-1240x800.png"><img src="docs/screenshots/performance-cpu-1240x800.png" alt="性能页：CPU 概览与逻辑处理器" width="49%" /></a>
</p>
<p align="center"><sub>进程 · 应用 / 树 / 列表三视图与语义热图　　·　　性能 · CPU 概览、逻辑处理器与可解释统计</sub></p>

<p align="center">
  <a href="docs/screenshots/performance-gpu-1240x800.png"><img src="docs/screenshots/performance-gpu-1240x800.png" alt="性能页：GPU 引擎与显存" width="49%" /></a>
  <a href="docs/screenshots/processes-dark-1240x800.png"><img src="docs/screenshots/processes-dark-1240x800.png" alt="深色主题进程页" width="49%" /></a>
</p>
<p align="center"><sub>性能 · GPU 引擎、显存与硬件详情　　·　　深色主题 · 同一套清晰的信息层级</sub></p>

<p align="center"><sub>截图由确定性合成数据生成，不含本机信息；更多尺寸与状态见 <a href="docs/screenshots/README.md">截图说明</a>。</sub></p>

## 核心能力

| 能力 | 说明 |
|---|---|
| **进程管理** | 应用/树/列表三视图；默认 8 列、名称冻结、列宽拖动、列头汇总、语义热图、排序与搜索；详情 Sheet、多选批量、右键菜单矩阵、结束进程树、优先级、效率模式、暂停/恢复、运行新任务；系统关键进程硬保护。 |
| **性能视图** | CPU、内存、磁盘、网络、多 GPU、电池、NPU；60/120/300 秒图表；逻辑处理器与 NUMA；GPU 引擎/显存；磁盘 SMART；电池双图；资源列表左图右字，窄窗口自动单列滚动不重叠。 |
| **壳层与个性化** | 居中命令面板（`Ctrl+K`）、应用菜单/经典菜单、7 分类设置、托盘图标与悬停卡片、全局热键 `Ctrl+Alt+Esc`、中英文界面、浅/深/高对比主题、双可拖分隔条。 |
| **默认安全** | 标准权限；按次 `--elevated-helper`（命名管道 + 多重调用者校验 + 命令白名单 + 一次性 nonce）；无服务/无驱动；默认离线、零遥测；IFEO 可逆；手动更新验签。 |
| **工程品质** | C# 15 / .NET 11 NativeAOT 单文件；无运行期反射、`dynamic`、EF Core 或 WMI；锁文件还原、AOT/裁剪警告清零；SBOM、SHA-256 与可复现打包脚本；应用内关于页内嵌完整 MIT 许可证与第三方许可声明。 |

## 版本范围

| 模块 | 0.1.0（当前发布候选） | 后续 |
|---|---|---|
| 进程 | 三视图、8 列、汇总、热图、排序/搜索、详情 Sheet、多选批量、右键菜单 | 0.2.0 完整列管理与拖拽换位 |
| 性能 | 7 类资源、概览/详情、双分隔条、硬件/电池详情、SMART | 持续增强 |
| 壳层 | 命令面板、菜单、7 分类设置、托盘/热键、中英文、三主题 | 0.2.0 桌面/任务栏监控 |
| 服务 / 启动 / 连接 | 占位页（标注 0.2.0） | 0.2.0 |
| 历史 | 占位页（标注 0.3.0） | 0.3.0 |

## 快速开始

### 直接使用

- **便携版**：解压 `wintask-0.1.0-win-x64-portable.zip` 后运行 `WinTask.exe`，无需安装或管理员权限。
- **安装包**：运行 `WinTask-0.1.0-setup.exe`（NSIS），默认安装到 `%ProgramFiles%\WinTask`，创建开始菜单快捷方式与卸载项。
- 发布包见 [Releases](https://github.com/yuebo119/WinTask/releases)；当前为发布候选，产物尚未签名，正式发布待 EV 证书与生产更新通道配置。

### 从源码构建

环境要求：Windows 10 22H2 x64（19045）或 Windows 11 23H2+，.NET SDK 11.0.101（`global.json` 固定）；构建安装包另需 NSIS 3.11。

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64
```

完整发布打包（便携 ZIP、NSIS、SBOM、许可清单、SHA-256；可选 EV 签名与更新通道注入）：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/release.ps1 -Publish -NsisPath "C:\Program Files (x86)\NSIS\makensis.exe"
```

## 验证与指标

| 项目 | 结果 |
|---|---|
| 测试 | **108/108 通过**（Domain 15 · Engine/Storage 41 · UI Headless 25 · Windows 集成 27） |
| 视觉回归 | **28/28** 黄金截图逐像素一致（0 容差）+ 英文 UI 扫描通过 |
| 启动 | 冷启动 P95 **118.06 ms**（软件）/ **125.86 ms**（D3D11）；热启动 P95 **75.2 ms** |
| 交互 | UI tick P95 **3.22–3.48 ms**；1000 行排序 **1.16 ms**、平滑滚动 **2.39 ms**、远距跳转 **12.20 ms** |
| 产物 | NativeAOT `WinTask.exe` **17,846,272 字节（17.02 MiB）**；NSIS 5,933,456 字节；便携 ZIP 7,689,086 字节 |
| 已知边界 | 0.1.0 按 ADR-0014 跳过空闲工作集/72 h soak/VM 测试；EV 签名与生产更新 URL/公钥待外部注入 |

完整数据、历史基线与未验证项见 [0.1.0 验证记录](docs/wintask-0.1.0-verification.md)。

## 架构一览

- **单文件多模式**：`WinTask.exe` 同时承载 GUI、`--elevated-helper`、`--launcher`、`--cli` 与 `--updater`。
- **单向数据流**：`Domain → Engine → Windows/Storage → UI → Desktop`；全量快照为骨架 + ETW 增量 + 元数据按需；UI 不直接 P/Invoke。
- **高性能数据路径**：列式 SoA 快照 + 池化不可变租约；前台 1 s / 后台 5 s 采样；NT API、ETW、PDH、DXGI、SMBIOS 与电池类 API；历史使用 SQLite WAL（0.3.0）。
- **现代渲染**：AwAUI 0.3.3 + Shadcn + Tailwind v4 + Lucide；DOM 表头 + 原生滚动 + `DrawingSurface` 自绘进程表，SVG 面积/迷你图。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/README.md](docs/README.md) | 完整文档索引 |
| [架构设计](docs/wintask-architecture-design.md) | 数据流、分层与 Q1–Q14 决策 |
| [UI/UX 规范](docs/wintask-ui-ux-spec.md) | 壳层、页面、交互与无障碍 |
| [布局与拖拽](docs/wintask-layout-and-drag-spec.md) | 窗口模型、断点、分隔条与列宽 |
| [指标口径](docs/wintask-metrics-spec.md) | 指标定义、单位与缺失语义 |
| [0.1.0 验证](docs/wintask-0.1.0-verification.md) / [发布说明](docs/release-notes-0.1.0.md) | 测试、性能、交付与已知限制 |
| [ADR](docs/adr/README.md) | 架构决策记录（0001–0017） |
| [品牌资产](assets/branding/README.md) / [原型](prototype/README.md) | W-Pulse 图标系统与 HTML 交互原型 |

## 社区与贡献

- 缺陷与功能建议：[GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- 安全问题：请勿公开 issue，按 [SECURITY.md](SECURITY.md) 私下报告
- 参与贡献：见 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [AGENTS.md](AGENTS.md)

### WinTask 交流群

QQ 群号：**861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask 交流群二维码（群号 861701503）" width="240" />

## 许可

[MIT](LICENSE) © 2026 WinTask contributors

第三方组件许可声明：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
