# ADR-0021：关于页重设计与更新交互

- 状态：已接受（2026-12-22 用户决定）
- 日期：2026-12-22
- 关联：ADR-0020、`docs/wintask-ui-ux-spec.md` §6、`src/WinTask.UI/Overlays.cs`、`src/WinTask.UI/ShellStyles.cs`、`src/WinTask.UI/AppModel.cs`、`tests/WinTask.GoldenShots/Program.cs`

## 背景

用户要求重新设计关于页面，要求专业、保留上一版关于页中有价值的元素，带上版权声明与相关声明，GitHub 链接可直接点击跳转；关于页的更新需检查 GitHub 仓库的 Release 页，发现新版本后可完成更新，并设计完整的更新流程。旧关于页把更新提示挤在品牌区文字中，更新状态只有一行字符串，缺少可用版本信息、进度、确认与安装入口；GitHub 仓库链接仅通过按钮打开，URL 文本本身不可点击。

## 决策

1. **保留并整理有价值元素**：品牌图标、名称、版本徽章、正式版徽章、简介、技术元信息、当前权限、版权、检查更新、复制脱敏诊断信息、退出 WinTask、GitHub/文档/问题反馈/发行版入口、QQ 交流群与复制群号、MIT 许可证弹窗、第三方组件与许可声明弹窗、日志目录与打开日志文件夹。
2. **分区卡片结构**：
   - **品牌头部**：图标、名称/版本/正式版徽章、简介、技术元信息、当前权限、`© 2026 WinTask contributors · MIT License`。
   - **版本与更新**（`GitHub Releases` 卡片）：状态徽章（未检查/检查中/已是最新/发现新版本/下载中/可安装/安装中/检查失败/不可用）、说明/状态文本、新版本卡片（版本、大小、发布说明摘要、下载并更新/发布说明按钮）、下载进度条与取消、就绪卡片（已签名/未签名说明、重启并更新）、底部检查更新与查看发行版。
   - **项目与支持**：GitHub 仓库标题行带可直接点击的 URL 链接（鼠标点击及 Enter/Space 键盘触发，`role=button` 与 `title`/`aria-label`），配套打开仓库/问题反馈/发行版/文档索引/快速开始/更新日志按钮与 QQ 交流群行。
   - **法律与声明**：许可证与版权声明（含查看许可证）、第三方组件与许可（含查看许可声明）、隐私与安全声明（默认离线、零遥测、无后台服务/内核驱动、仅手动检查/下载更新访问 GitHub Releases）。
   - **诊断与日志**：脱敏诊断信息复制、日志目录与打开按钮、退出 WinTask。
3. **更新交互**：检查更新仅手动触发；检查完成后显示状态与 toast；发现新版本时展示版本、大小与发布说明摘要，可点击“下载并更新”；下载中显示进度条与取消按钮；下载校验完成后显示就绪卡片，未签名包展示明确警告并要求点击“重启并更新”确认，已签名包显示已通过 Authenticode 校验；安装阶段退出并交给临时更新器；失败显示原因并保留当前版本。进度更新按 5% 节流避免频繁重绘。
4. **滚动与可访问性**：保留 `AboutPane` 独立可见滚动条、拖动/点击轨道与滚轮；所有新增按钮使用既有 `UiKit.Button` 键盘语义；链接锚点支持 Enter/Space；文本可换行不溢出；英文界面通过 `en.txt` 翻译表覆盖所有新增文案。
5. **测试与视觉基线**：Headless 测试覆盖关于页元素、GitHub 锚点属性、中英文切换与更新状态机（已是最新→发现新版本→下载→未签名确认→重启更新）；黄金截图更新 `about-1240x800.png` 并新增 `about-update-1240x800.png`（共 29 张）；`--check-english` 通过。

## 影响

- `src/WinTask.UI/Overlays.cs`、`ShellStyles.cs`、`AppModel.cs`、`Localization/en.txt`、`docs/wintask-ui-ux-spec.md`、`README.md`/`README.en.md`、`CHANGELOG.md` 与验证记录同步。
- 关于页状态保存在 `UiState`（`UpdatePhase/UpdateStatus/UpdateVersion/UpdateReleaseUrl/UpdateNotes/UpdateSizeBytes/UpdatePackagePath/UpdateSha256/UpdateIsSigned/UpdateProgressPercent`），由 `AppModel` 方法驱动，Headless 可注入 `IUpdateCoordinator` 测试。
- 新关于页与更新流程已随 2026-12-22 的 0.1.0 重发包含在 `v0.1.0` Release 的 `WinTask.exe` 中（用户要求以最新代码重新发布 0.1.0）。

## 备选与取舍

- **保留旧版单行更新提示**：无法承载版本、发布说明、进度、确认与安装状态；未采用。
- **在关于页内嵌浏览器/自定义 WebView 展示 Release 页**：增加运行时依赖与攻击面，且与单文件/离线原则冲突；改为系统浏览器打开链接并在应用内展示发布说明摘要。
- **自动后台检查更新**：违反默认离线/零遥测与手动更新原则；保持仅手动触发。
- **把许可证/第三方声明改为外链**：应用需离线可用，继续内嵌完整文本弹窗并保留仓库链接。
