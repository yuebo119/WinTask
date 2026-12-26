# ADR-0050：统一应用分组规则（Work Unit、包身份、受控进程树与规范化路径）

- 状态：已接受（2026-12-26；合并归档，不改变既有决策）
- 归档说明：本 ADR 的规则正文、实现基线与后续收尾项已合并到 [综合优化方案 v4.0](../wintask-optimization-plan.md) 的 §3.2（已落地规则基线）与 §6（GR-01～GR-06 剩余项）。本文件只保留决策索引与跳转，不再单独维护。
- 关联：ADR-0032、ADR-0036、ADR-0037、ADR-0047、ADR-0048、ADR-0049、`src/WinTask.Domain/ProcessModels.cs`、`src/WinTask.Domain/Ports.cs`、`src/WinTask.Domain/ProcessColumns.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessGrouping.cs`、`src/WinTask.Engine/SelectionLogic.cs`、`src/WinTask.Windows/PdhWorkUnitSource.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessPage.cs`、`tests/WinTask.Engine.Tests/ProcessGroupingRulesTests.cs`、`tests/WinTask.Engine.Tests/WorkUnitSamplingTests.cs`

## 决策摘要

统一应用分组身份优先级固定为：`Work Unit > MSIX 包身份（PFN/AUMID） > 显式 AUMID > 校验后的进程树 > 规范化完整 exe 路径（+会话）`。内部组键 `pkg:`/`aumid:`/`exe:`/`proc:` 与显示字段分离；系统宿主保持在 Windows 目录边界内独立单行；可见应用窗口过滤、应用/后台/Windows 分区、受控进程树、关键进程与模型缓存按统一规则执行。完整规则、实现边界、验证证据与剩余收尾项均见综合优化方案 v4.0。

## 影响与验证

- 决策继续有效；对 ADR-0032/0037/0048 的修订关系保持不变，公共契约扩展与既有兼容性结论不变。
- 验证与未验证项已随合并转入综合优化方案 v4.0 §1.2（已由后续验证关闭的 soak/工作集项）与 §6（GR-01～GR-06）；后续变更按该方案与既有测试守卫执行。
- 任何与本摘要或综合优化方案冲突的旧文本以综合优化方案 v4.0 为准，并应通过正式的 ADR 更新记录变更。
