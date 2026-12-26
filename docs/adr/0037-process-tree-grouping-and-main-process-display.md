# ADR-0037：按进程树分组与主程序显示选择

- 状态：已接受（树/身份优先级、包/Work Unit 与分区规则由 ADR-0050 扩展修订；主程序显示与 Session 0 选择保持不变）
- 日期：2026-12-24
- 关联：ADR-0032（修订其“排除拥有独立窗口的子进程”规则）、ADR-0036（扩展主程序显示来源）、`src/WinTask.Engine/ProcessViewLogic.cs`、`tests/WinTask.Engine.Tests/ProcessGroupingTests.cs`、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`

## 背景

用户在进程页展开腾讯电脑管家分组发现：

- 分组标题为 `QQPCRTP (4) QQPCTray.exe`，而主程序应为 `腾讯电脑管家`；展开后 `QQPCTray.exe` 的友好名是 `腾讯电脑管家`，`QQPCRTP.exe` 为原始名并标为“后台主进程”；
- 当时腾讯电脑管家实际有 5 个进程（`QQPCRTP`、`QQPCTray`、`MiniHomePagePro`、本地模型工具 `lmg`、`WeChatOCR`），但分组只显示 4 个；拥有独立可见窗口的 `MiniHomePagePro.exe` 被“排除拥有独立窗口的子进程”规则拆成了单独应用；
- 用户要求重新分析所有进程：都要按进程树分组，组名取应用程序的友好名称/主进程名。

根因：

1. ADR-0032 的默认分组在遍历时跳过 `child.HasVisibleWindow && !sameKey`，且后台树 `Collect` 跳过 `child.HasVisibleWindow`；进程树内带窗口的子进程因此被拆出应用组（QQ 管家 `MiniHomePagePro`、ZCode 的带窗口子进程等）。
2. `QQPCRTP.exe` 运行在 Session 0，标准权限 `OpenProcess`/路径/版本资源均不可读，元数据为空；原逻辑组标题只取进程树根，回退为 `QQPCRTP`，无法利用同树用户会话主程序 `QQPCTray.exe` 的友好名 `腾讯电脑管家`。

## 决策

1. **默认分组以进程树为准**：
   - 对每个进程沿有效父链（父创建时间不晚于子）定位应用树根：父进程缺失/无效、系统宿主（`services.exe`、`svchost.exe`、`conhost.exe`、`RuntimeBroker.exe` 等名单）或 Explorer shell 边界视为边界；边界后的非系统进程各自成为新树根。
   - 拥有可见窗口的树根按应用身份合并为前台应用组；其余同身份树附加到已存在的前台组，其余非系统树形成后台应用组（≥2 成员）或独立后台行。
   - 遍历树时包含所有后代，包括拥有独立可见窗口的不同 exe 子进程（仅跳过系统宿主与 Explorer 边界后的子进程）；组内只要有可见窗口成员即归入“应用”分区，否则归入“后台进程”/“Windows 进程”分区。Explorer 不吞并由其启动的应用，系统宿主不合并进应用组。
2. **组显示取主程序（`TreeGroup.Primary`）**：
   - 普通用户会话树：主程序为树根（保持 ADR-0036 的 `ApplicationName > DisplayName`、同可执行文件回退与主程序文件基名回退）。
   - Session 0 服务树（如 `QQPCRTP.exe`）含用户会话成员时：主程序从用户会话成员中选择，优先级为用户会话非空标题 → 距树根深度最小 → 可执行文件名与树根最长公共前缀（如 `QQPCRTP`/`QQPCTray`）→ 标题更短 → PID 更小；无匹配时回退树根。`QQPCRTP` 树的 `Primary` 为 `QQPCTray.exe → 腾讯电脑管家`。
   - 组标题、副标题/路径、图标查找键、组状态与右键分组菜单的显示来源使用 `Primary`；组聚合仍是全部成员求和，组键/原始 `Name`/`GroupName` 与系统树根保持不变（折叠键、命令、规则语义不破坏）。
   - 搜索命中组键、树根或 `Primary`（例如 `腾讯电脑管家`）时显示整组；子进程行继续使用自身 `DisplayName` 与归属原因（`页面渲染器`、`Bun`、`腾讯电脑管家-电脑实时状态` 等）。
3. **测试与文档同步**：原 ZCode 测试中带窗口的 `childapp.exe` 改为并入 ZCode 树（`ChildProcess`）；新增 `Service_tree_includes_windowed_child_and_uses_user_facing_main_process_name` 与 Headless `Service_tree_group_shows_friendly_main_process_name_and_includes_windowed_children` 覆盖 QQ 管家 5 进程、`腾讯电脑管家` 标题/路径/图标键、可见子进程归属与按组标题搜索整组。

## 影响

- QQ 管家在 `QQPCRTP`、`QQPCTray`、`MiniHomePagePro`、`lmg`、`WeChatOCR` 均运行时显示 `腾讯电脑管家 (5) QQPCTray.exe`，窗口打开时归入“应用”分区；`MiniHomePagePro` 不再拆成独立应用。
- 其他进程树内的带窗口子进程同样归属父应用树；Explorer 启动的其他应用与系统宿主仍按边界独立，不会合并成 `explorer` 巨组或 `services`/`svchost` 巨组。
- Session 0 服务树的可访问用户会话成员提供友好应用名与图标（如 `腾讯电脑管家`、`AMD External Events Client Module`）；元数据仍不可读且无用户会话成员的树保持原始名回退，不伪造名称。
- 兼容性：`ProcessGroupReason`/字段/API 不变；仅默认分组成员与组显示来源变化，原 `ExecutableName` 可选口径保持旧规则。

## 备选与取舍

- **仅特判腾讯电脑管家 / 进程名白名单**：不可维护且无法覆盖其他服务树+UI 进程结构；不采用。
- **把 Session 0 服务进程完全并入同应用用户进程/忽略父链**：QQPCRTP 是 services.exe 启动的独立服务树根；忽略系统宿主边界会把所有服务合并，采用根边界 + 主程序显示选择。
- **保留窗口子进程拆出规则，仅把 MiniHomePagePro 并入**：与用户“都要按进程树分组”要求不符且继续制造应用计数偏差；不采用。

## 验证

- Engine 96/96：更新 `App_identity_tree_groups_application_tree_and_excludes_only_system_and_shell_hosts`（`childapp.exe` 并入 ZCode，ZCode 4 成员/CPU 15/内存 240）、`Unified_partition_...`、`Tree_grouping_respects_collapse_and_search_filters_members`、`Grouping_membership_is_independent_of_snapshot_row_order`；新增 `Service_tree_includes_windowed_child_and_uses_user_facing_main_process_name` 覆盖 5 进程、标题/路径/图标键、可见窗口子进程与按组标题搜索整组。
- Headless 77/77：新增 `Service_tree_group_shows_friendly_main_process_name_and_includes_windowed_children`，断言进程表分组语义标签 `腾讯电脑管家 (QQPCTray.exe) 分组，5 个进程`，`MiniHomePagePro` 行在 `QQPCRTP` 分组内且不再单独成组。
- 真实系统快照探测：`QQPCRTP` 树含 `QQPCTray`、`MiniHomePagePro`（可见窗口）时组标题 `腾讯电脑管家`、路径/图标键取 `QQPCTray.exe`，进入“应用”分区；`lmg`/`WeChatOCR` 运行时共 5 成员。
- 详细结果见 `docs/wintask-0.3.0-verification.md` §3.24。
