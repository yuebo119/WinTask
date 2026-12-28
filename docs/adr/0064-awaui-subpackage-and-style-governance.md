# ADR-0064：AwAUI 子包保留理由与本地样式治理

- 状态：已接受（2026-12-28）
- 日期：2026-12-28
- 关联：[wintask-gui-memory-optimization-plan.md](../wintask-gui-memory-optimization-plan.md) UI-09、[wintask-architecture-design.md](../wintask-architecture-design.md)、ADR-0011、ADR-0027、ADR-0057、ADR-0062

## 背景

`WinTask.UI` 引用了 AwAUI 组合包及 `AwAUI.Markup`、`AwAUI.Shadcn`、`AwAUI.Tailwind`、`AwAUI.Icons.Lucide`，但生产界面主要使用本地 `ShellStyles.Css` 与根节点语义属性，不调用 `UseShadcnTheme()` 加载完整生成样式。依赖存在不等于生产全量使用，若不说明保留原因，后续容易误删子包或误以为页面运行着完整 Shadcn/Tailwind 主题。

## 决策

1. **保留 `AwAUI` 运行时与组件原语**：窗口、输入、元素树、`DrawingSurface`、`Platform`（剪贴板、文件选择等）、`Svg`、`AwAUI.Headless` 测试与 `AwAUI.Desktop.App` 组合根均依赖同一锁定版本（0.3.25，ADR-0057）。
2. **保留 `AwAUI.Markup`**：项目现有 `.awaui` 标记在构建期编译，`AwAUIMarkupBuiltInNamespaces=none` 由 ArchitectureTests 守卫，不影响 AOT。
3. **保留 `AwAUI.Shadcn`/`AwAUI.Tailwind`**：保留 Shadcn 单一组件栈语义与主题兼容性、以及 `Styles/app.css` 的编译期 Tailwind 源；生产默认不加载完整生成主题（`UseShadcnTheme()` 未调用），视觉由 `ShellStyles.Css` 本地 token 与根节点 `data-aw-theme/base/accent` 属性驱动（ADR-0011）。若未来移除子包，必须同时验证组件栈/主题属性/构建期样式不回归并更新本 ADR。
4. **保留 `AwAUI.Icons.Lucide`**：矢量图标数据由该包提供并被 `WtIcons` 引用。
5. **样式治理**：`ShellStyles.Css` 保持单一全局样式源；可选拆分为 `const string` 片段再拼接时必须在编译期完成并验证拼接结果与当前字节一致。本次未拆分（保持现有已验证的常量字符串与 GoldenShots 逐像素基线），不增加运行时开销。
6. 依赖清单继续由 `Directory.Packages.props`、`packages.lock.json` 与 ArchitectureTests 守卫；新增或移除任何 AwAUI 子包须写 ADR 并重跑黄金/AOT。

## 影响

- “依赖存在不等于生产全量使用”成为明确文档结论；审查者不会把未调用 `UseShadcnTheme()` 误判为遗漏。
- 样式仍为本地 `ShellStyles.Css`；后续 UI 组件优先复用 AwAUI 原语（DrawingSurface、Platform、Svg），不引入第二套组件栈。

## 备选与取舍

- **移除 `AwAUI.Shadcn`/`AwAUI.Tailwind`**：会削弱既有锁定的 Shadcn 组件栈边界并影响构建期样式/升级路径，收益仅为少量包元数据；未采用。
- **拆分 `ShellStyles.Css` 为多个编译期常量**：可读性收益有限，反而增加字节拼接回归风险；本次保留单常量并记录可选后续项。
