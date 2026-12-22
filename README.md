<div align="center">
  <img src="assets/branding/wintask-icon-256.png" width="112" height="112" alt="WinTask" />
  <h1>WinTask</h1>
  <p><strong>高性能、低延迟、低内存的 Windows 任务管理器替代品</strong></p>
  <p>
    <a href="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml"><img src="https://github.com/yuebo119/WinTask/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
    <img src="https://img.shields.io/badge/.NET-11.0-512BD4" alt=".NET 11" />
    <img src="https://img.shields.io/badge/NativeAOT-single%20exe-2563EB" alt="NativeAOT" />
    <img src="https://img.shields.io/badge/AwAUI-0.3.3-0EA5E9" alt="AwAUI 0.3.3" />
    <img src="https://img.shields.io/badge/Windows-10%2022H2%20%7C%2011-0078D4" alt="Windows 10 22H2 | Windows 11" />
    <img src="https://img.shields.io/badge/License-MIT-22C55E" alt="MIT License" />
  </p>
  <p>简体中文 | <a href="README.en.md">English</a></p>
</div>

> **0.1.0 发布候选（2026-12-22）**  
> 本地功能、107 项测试、NativeAOT 单文件、性能门禁与安装包验证已完成；正式发布待 EV 代码签名与生产更新通道注入。  
> 按 ADR-0014，0.1.0 跳过空闲工作集 ≤80 MB、72 h soak 与 VM 测试。

WinTask 用 **C# 15 / .NET 11 NativeAOT + AwAUI (Shadcn)** 重新实现 Windows 任务管理器：自绘虚拟化进程表、实时性能图表、原生托盘悬停卡片与系统级安全边界，全部打包为单个 `WinTask.exe`；默认标准权限、无服务、无驱动、默认离线、零遥测。

## 为什么选择 WinTask

| | |
|---|---|
| **快，不卡顿** | 列式 SoA 快照 + 池化不可变租约 + `DrawingSurface` 自绘虚拟化进程表；1000 行排序 P95 **1.16 ms**、平滑滚动 P95 **2.39 ms**、UI tick P95 **3.22–3.48 ms**。 |
| **原生 Windows 体验** | 无边框 `WS_POPUP` 自绘标题栏、Win11 Mica（Win10 纯色回退）、Snap Layouts 命中区、托盘动态 CPU 图标与悬停卡片、扁平化 W-Pulse 图标、960×600–1600×900 响应式布局。 |
| **完整进程管理** | 应用/树/列表三视图、默认 8 列、名称冻结、系统汇总、语义热图、非模态详情 Sheet、多选批量、右键菜单矩阵、结束进程树/优先级/效率模式/暂停恢复/运行新任务。 |
| **深度性能视图** | CPU/内存/磁盘/网络/多 GPU/电池/NPU；60/120/300 秒图表、CPU 逻辑核与 NUMA、内存构成、GPU 引擎/显存、磁盘 SMART、硬件详情；资源列表迷你图在左、文字在右，窄窗口自动单列滚动不重叠。 |
| **默认安全与隐私** | 标准权限运行；按次 UAC Helper（命名管道 + 多重调用者校验）；无服务/无驱动；默认离线、零遥测；IFEO 默认关闭且可一键恢复；更新清单 ECDSA P-256 + SHA-256 + Authenticode 验签。 |
| **可验证的工程质量** | C# 15 / .NET 11 NativeAOT 单文件；**107/107** 测试、**26/26** 黄金截图、AOT 冒烟、依赖漏洞审计、CI（gitleaks + 构建 + 格式 + 测试 + 英文扫描 + 性能冒烟）。 |

## 界面截图

<table>
  <tr>
    <td align="center"><img src="docs/screenshots/processes-light-1240x800.png" alt="进程页" /><br/><sub>进程页 · 自绘虚拟化表格</sub></td>
    <td align="center"><img src="docs/screenshots/performance-cpu-1240x800.png" alt="性能页" /><br/><sub>性能页 · CPU 概览</sub></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/screenshots/performance-gpu-960x600.png" alt="960×600 GPU 页面" /><br/><sub>960×600 · GPU 页面</sub></td>
    <td align="center"><img src="docs/screenshots/processes-dark-1240x800.png" alt="深色主题" /><br/><sub>深色主题</sub></td>
  </tr>
</table>

更多截图与说明见 [docs/screenshots/README.md](docs/screenshots/README.md)。

## 功能范围

| 页面 / 能力 | 当前状态（0.1.0） | 后续版本 |
|---|---|---|
| 进程 | 应用/树/列表三视图、8 列、列头汇总、热图、排序/搜索、列宽拖动、详情 Sheet、多选批量、右键菜单 | 0.2.0 完整列管理与拖拽换位 |
| 性能 | CPU/内存/磁盘/网络/GPU/电池/NPU、概览/详情、双可拖分隔条、硬件/电池详情、SMART | 持续增强 |
| 壳层与个性化 | 居中命令面板（`Ctrl+K`）、应用菜单/经典菜单、7 分类设置、托盘/热键、中英文、浅/深/高对比主题 | 0.2.0 桌面/任务栏监控 |
| 服务 / 启动 / 连接 | 占位页（标注 0.2.0） | 0.2.0 |
| 历史 | 占位页（标注 0.3.0） | 0.3.0 |

## 快速开始

### 使用发布包

- **便携版**：解压 `wintask-0.1.0-win-x64-portable.zip` 后直接运行 `WinTask.exe`，无需安装或管理员权限。
- **安装包**：运行 `WinTask-0.1.0-setup.exe`（NSIS），默认安装到 `%ProgramFiles%\WinTask`，创建开始菜单快捷方式与卸载项。
- 发布包见 [Releases](https://github.com/yuebo119/WinTask/releases)；当前 0.1.0 为发布候选，产物尚未签名，正式发布待 EV 证书与生产更新通道配置。

### 从源码构建

环境要求：Windows 10 22H2 x64（19045）或 Windows 11 23H2+，.NET SDK 11.0.101（由 `global.json` 固定）；构建安装包另需 NSIS 3.11。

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

## 技术架构

- **单 exe 多子模式**：`WinTask.exe` 同时承载 GUI、`--elevated-helper`、`--launcher`、`--cli` 与 `--updater`。
- **单向数据流**：全量快照为骨架 + ETW 增量 + 元数据按需；分层 `Domain → Engine → Windows/Storage → UI → Desktop`，UI 不直接 P/Invoke。
- **高性能数据路径**：列式 SoA 快照 + 池化不可变租约；后台 5 s / 前台 1 s 采样；PDH、DXGI、标准 IOCTL、ETW、SMBIOS 与电池类 API。
- **现代渲染**：AwAUI 0.3.3 + Shadcn + Tailwind v4 + Lucide；自绘 `ProcessTable` 与 SVG 面积/迷你图。
- **AOT 优先**：无运行期反射、无 `dynamic`、无 EF Core/WMI；锁文件还原、AOT/裁剪警告清零、NativeAOT 单文件发布。

## 验证与指标

| 项目 | 结果 |
|---|---|
| 测试 | **107/107 通过**（Domain 15 · Engine/Storage 41 · UI Headless 24 · Windows 集成 27） |
| 视觉回归 | **26/26** 黄金截图逐像素一致（0 容差） + 英文 UI 扫描通过 |
| 启动 | 冷启动（清文件缓存模拟）P95 **118.06 ms**（软件）/ **125.86 ms**（D3D11）；热启动 P95 **75.2 ms** |
| 交互 | UI tick P95 **3.22–3.48 ms**；1000 行排序 **1.16 ms**、平滑滚动 **2.39 ms**、远距跳转 **12.20 ms** |
| 产物 | NativeAOT `WinTask.exe` **17,800,192 字节（16.98 MiB）**；NSIS 5,923,578 字节；便携 ZIP 7,672,836 字节 |
| 已知边界 | 0.1.0 按 ADR-0014 跳过空闲工作集/72 h soak/VM 测试；EV 签名与生产更新 URL/公钥待外部注入 |

完整数据、历史基线与未验证项见 [docs/wintask-0.1.0-verification.md](docs/wintask-0.1.0-verification.md)。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/README.md](docs/README.md) | 完整文档索引 |
| [架构设计](docs/wintask-architecture-design.md) | 单向数据流、Q1–Q14 架构决策 |
| [UI/UX 规范](docs/wintask-ui-ux-spec.md) | 壳层、页面、交互、无障碍 |
| [布局与拖拽规范](docs/wintask-layout-and-drag-spec.md) | 窗口缩放、960–1600 断点、分隔条/列宽 |
| [指标口径](docs/wintask-metrics-spec.md) | CPU/内存/GPU/磁盘/网络/电源定义与缺失语义 |
| [安全与 IPC 设计](docs/wintask-security-ipc-design.md) | UAC Helper、IFEO、更新验签、日志脱敏 |
| [0.1.0 验证记录](docs/wintask-0.1.0-verification.md) | 测试、性能、管理员端到端与发布交付 |
| [0.1.0 发布说明](docs/release-notes-0.1.0.md) | 功能、安装/卸载、已知限制 |
| [ADR 索引](docs/adr/README.md) | 架构决策记录（ADR-0001～0017） |
| [交互原型](prototype/README.md) / [品牌资产](assets/branding/README.md) | HTML 原型与 W-Pulse 扁平化图标 |

## 社区与交流

- 缺陷与功能建议：[GitHub Issues](https://github.com/yuebo119/WinTask/issues)
- 安全问题：请勿公开 issue，按 [SECURITY.md](SECURITY.md) 私下报告
- 参与贡献：见 [CONTRIBUTING.md](CONTRIBUTING.md) 与 [AGENTS.md](AGENTS.md)

### WinTask 交流群

QQ 群号：**861701503**

<img src="assets/community/qq-group-861701503.png" alt="WinTask 交流群二维码（群号 861701503）" width="260" />

## 贡献与许可

欢迎提交 Issue 和 PR。提交前请运行本地测试与格式检查，安全边界变更请同步文档与测试。

[MIT](LICENSE) © 2026 WinTask contributors
