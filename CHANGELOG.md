# Changelog

本文件记录 WinTask 的重要变更。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本遵循项目规则：

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。

## [Unreleased]

### Added

- 工程脚手架：`WinTask.slnx`、6 个 `src` 项目、5 个 `tests` 项目、`global.json`、`Directory.Build.props`、`Directory.Packages.props`、全部 `packages.lock.json`、`.github/workflows/ci.yml`。
- Phase 0 验证（AwAUI 0.3.0-preview.1 预览版）：Shadcn/Tailwind/Markup 最小壳与 Headless 测试；虚拟化 `ProcessTable`（1000 行仅实现 28–33 行）；NativeAOT 冒烟 `WinTask.AotSmoke.exe`（7.35 MiB）与 Desktop `WinTask.exe`（12.0 MiB）发布/启动；性能探针 `WinTask.Performance`；记录见 `docs/wintask-phase0-verification.md`。
- 协作规则：`AGENTS.md` §3.1 任务进行中的自动提交规则（用户 2026-12-20 授权；推送/发布仍需单独授权）。
- 规划文档：架构设计 v2.4、任务清单 v1.4、技术方案 v1.2、AwAUI + .NET 11 技术方案 v1.2、UI/UX 规范 v1.1、右键菜单规范 v1.0、窗口适配与拖拽规范 v1.0、指标口径规格 v1.1、测试与性能验证计划 v1.1、安全与权限/IPC 设计 v1.1、实现就绪审计报告 v1.0、ADR 0001–0004。
- 全功能高保真 HTML 原型（v6）：现代壳层、命令面板、六页签（后四为 0.2.0/0.3.0 规划预览）、性能概览/详情、服务/启动/连接/历史预览、设置 7 分类、响应式窗口、列宽/列换位/Sheet/侧栏拖拽、右键菜单矩阵、W-Pulse 品牌图标。
- 品牌资产：`assets/branding/`（SVG 主稿、16–1024 PNG、多尺寸 ICO、托盘单色资源、预览与生成脚本）。
- 仓库基础文件：README、MIT LICENSE、CONTRIBUTING、SECURITY、docs 索引、issue/PR 模板、`.editorconfig`、`.gitattributes`、`AGENTS.md`。

### Changed

- 依赖升级（2026-12-20）：AwAUI 家族升级并锁定到最新预览版 **0.3.0-preview.1**（ADR-0005；风险：预览 API 仍可能变动，升级须重跑构建/测试/AOT/性能复验）；`WinTask.Desktop` 改用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 入口组合，启动迁移到零配置 `AwAppBuilder` + `UseShadcnTheme()` + `Application.CreateMainView()/ConfigureMainWindow()`。
- 测试栈迁移（2026-12-20）：三个测试项目从 xUnit + Microsoft.NET.Test.Sdk 迁移到 **TUnit 1.95.9** + Microsoft.Testing.Platform（ADR-0006）；移除 `xunit`、`xunit.runner.visualstudio`、`Microsoft.NET.Test.Sdk`，测试改用 `[Test]` 与 `await Assert.That(...)` 流式断言，保持全部 15 个用例与同等断言判据；`global.json` 启用 `test.runner = Microsoft.Testing.Platform`，CI 使用 `dotnet test --solution WinTask.slnx`。
- 依赖升级复验：Release 构建 0 警告 / 0 错误、15/15 测试（TUnit/MTP）、格式检查、漏洞审计通过；AOT 冒烟与 Desktop NativeAOT 发布/启动通过；性能探针复测（排序 P95 0.99 ms、平滑滚动 P95 5.31 ms、跳转滚动 P95 28.57 ms、Desktop 工作集 98.7 MB）。

### Notes

- 0.1.0 尚未发布；`0.1-000` 工程脚手架与 Phase 0 基线已完成，下一步从 `0.1-001` 开始。
- 本地调研文档 `docs/wintask-ultimate-analysis.md` 不进入 Git 仓库。
- 原型/CDP 断言是设计验证，不替代 AwAUI.Headless/产品测试。
- Phase 0 已知缺口：Desktop 工作集 98.7 MB（发布门禁 80 MB）、远距跳转滚动 P95 28.57 ms（门禁 16.7 ms）、GPU 渲染路径/真实窗口冷启动未测，列入 0.1.0 优化与验证；0.1.0 发布前评估 AwAUI 0.3 稳定版。

## [0.1.0] - 未发布

### Planned

- 单 `WinTask.exe`（NativeAOT）壳、单实例、托盘/热键可选、关窗默认退出。
- 现代壳层（默认隐藏经典菜单栏，标题栏命令面板 `Ctrl+K` + `⋯` 应用菜单 + 经典菜单开关）+ 设置 7 分类 + 响应式窗口（最小 960×600）。
- 进程页三视图（应用/树/列表）、默认 8 列（含电源估算）、详情 Sheet、多选批量动作、右键菜单矩阵、核心列宽拖动/复位。
- 性能页（CPU/内存/磁盘/网络/GPU 多卡含核显/电池/NPU 条件显示）+ 概览/详情 + 硬件/电池详情（含标准 IOCTL 可得 SMART/健康）。
- 六页签（进程/性能可用；服务/启动/连接/历史为占位）+ 底部状态栏。
- W-Pulse 品牌图标；标准权限 + 按次 UAC Helper；替换任务管理器默认关闭；手动更新验签；EV 签名；默认离线；zh/en。
- 全部性能门禁 G-01～G-08。
