# ADR-0001：AwAUI、.NET 与依赖基线锁定

- 状态：已接受（AwAUI 版本与预览策略部分由 ADR-0005 更新）
- 日期：2026-12-20
- 关联：`docs/awaui-dotnet11-technical-plan.md`、`docs/wintask-task-list.md` 0.1-000、`docs/wintask-test-performance-plan.md`

## 背景

AwAUI 处于 0.x：稳定版 0.2.26 与 0.3.0-preview.1 的包组合/API 存在差异（`AwAUI.Desktop.App` 仅 0.3 预览；`ShadcnTheme` 调用方式存在版本差异）。项目必须锁定版本、保持 AOT 友好并避免被预览 API 绑定。

## 决策

- 发布与 0.1.0 基线锁定 **AwAUI 0.2.26 稳定版**；0.3 稳定版发布后经独立评审与回归再升级，不追预览。
- 语言/运行时：**C# 15 / .NET 11（`net11.0`，`runtime-async=on`）**；本机 SDK 11.0.101 已安装；`global.json` 固定 11.0.101 + `rollForward latestFeature`。
- 所有包版本由 `Directory.Packages.props` 集中管理，并启用 `packages.lock.json` 锁定恢复；具体补丁版本在 `0.1-000` 首次恢复/构建验证后写入并提交。
- `awaui` CLI 仅作为开发/CI 便利层（格式化/诊断/调试），**不是构建硬依赖**；本机当前未安装，Phase 0 可选安装并固定版本。
- 主题/组件只用公共 API 与 Shadcn 语义 token；不修改 AwAUI 源码；版本差异封装在组合根/Compat 层。
- 禁止运行期反射、`dynamic`、`Type.GetType`、EF Core、Newtonsoft、WMI、运行期代码生成；使用源生成（System.Text.Json、CsWin32、`GeneratedComInterface`、`LibraryImport`）。

## 影响

- 同步 `docs/awaui-dotnet11-technical-plan.md`、`docs/wintask-technical-solution.md`、任务清单 0.1-000。
- Phase 0 必须验证：0.2.26 包组合、`ShadcnTheme` API、NativeAOT 发布、Headless 运行、`awaui check` 可选门禁。
- 若 .NET 11 STS 或 Win10 22H2 支持出现阻断，另立 ADR 评估 .NET 10 LTS 回退，不在实现中静默切换。

## 备选与取舍

> 后续变更（2026-12-20）：ADR-0005 按用户要求与 `AGENTS.md` §4 将 AwAUI 基线升级到 **0.3.0-preview.1**；本 ADR 的 .NET 11、集中版本管理、锁文件、AOT/裁剪与禁用反射等其余约束继续有效。

- 使用 0.3.0-preview.1：API 更新但可能变动，不用于发布基线；仅可在独立 spike 中评估。
- 回退 .NET 10 LTS：更稳但偏离已确认技术栈；保留为风险应对，不默认采用。
- 使用 AwAUI.其他UI风格：组件过多、双设计系统，不采用。
