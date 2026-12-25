# ADR-0047：进程列表与树视图默认折叠、分区级联折叠

- 状态：已接受
- 日期：2026-12-26
- 关联：ADR-0032、ADR-0037、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.UI/AppModel.cs`、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`

## 背景

进程页切换到应用分组/树视图时，所有多进程应用分组和树节点默认展开，进程行过长、噪声大，用户需反复手动折叠才能得到概览。用户要求：

1. 默认状态：`应用` / `后台进程` / `Windows 进程` 三个大分区展开，但其中的多进程应用分组默认折叠；树视图有子节点的节点默认折叠。
2. 折叠大分区时，自动把该分区下所有应用分组的展开状态收起；再次展开该分区后，分区内应用分组仍保持折叠。
3. 保留搜索自动展开、当前会话内展开状态与现有指标/聚合/排序口径不变。

## 决策

1. **显式展开集合模型**：`ProcessViewLogic.BuildView` 增加可选参数 `expandedGroups`（`IReadOnlySet<string>?`）与 `expandedProcesses`（`IReadOnlySet<ProcessKey>?`）。传入非 null 集合时：
   - 应用/后台/Windows 分组仅在 `expandedGroups.Contains(groupKey)` 时展开，否则仅输出折叠的分组标题；
   - 树视图节点仅在 `expandedProcesses.Contains(key)` 时展开，否则仅输出节点自身；
   - 搜索状态（`query != null`）下仍强制展开分区、分组与树节点以显示匹配项。
   - 旧调用方（`expandedGroups`/`expandedProcesses` 为 null）继续按 `collapsedGroups`/`collapsedProcesses` 旧语义工作，避免破坏 Engine 既有测试与调用契约。
2. **默认状态**：`AppModel.UiState` 新增 `ExpandedGroups`（默认空集，大小写不敏感）与 `ExpandedProcesses`（默认空集）。三分区仍由 `CollapsedGroups` 控制，默认空集即展开；因此初始界面为三分区展开、全部应用分组折叠、树节点全部折叠。
3. **交互与级联**：
   - 用户点击普通分组/树节点时，`ToggleGroupCollapsed(groupKey)` 切换 `ExpandedGroups` 中的组 key；`ToggleProcessCollapsed(key)` 切换 `ExpandedProcesses` 中的节点 key（均为会话内 UI 状态，刷新/排序/切换视图保留）。
   - 用户点击分区标题（`section:apps` / `section:background` / `section:windows`）时，除切换该分区的 `CollapsedGroups` 状态外，通过 `CollectGroupKeysInSection` 收集该分区下当前分组 key，并全部从 `ExpandedGroups` 移除。因此**折叠分区时**内部展开组被收起，**再次展开分区时**内部应用仍处于折叠状态；其他分区不受影响。
   - `CollectGroupKeysInSection` 以“分区全展开、所有分组折叠”的 `ProcessViewLogic.BuildView` 结果遍历 `IsSection`/`IsGroup` 行，覆盖默认应用身份树、可执行文件名分组、分区与统一列表等设置组合。
4. **缓存与绘制**：`AppModel.BuildViewRows` 的视图缓存签名、`CaptureFreezeCriteria`/`FreezeCriteriaMatch` 加入两个新集合引用，确保折叠状态变化立即重建可见行；ProcessTable/ProcessTablePainter 原有的 `IsGroup`/`IsExpanded` 绘制路径不变，仅读取新的可见行结果。
5. **不改指标口径**：分组汇总值、分区汇总值、排序、搜索、多选/批量动作、电源最高档等均保持原实现；默认折叠只影响初始可见行集合与用户点击后的级联收起行为。

## 影响

- 首次打开进程页或切换视图（默认应用身份树/树/列表）时，长列表默认收敛为“三分区 + 折叠的应用分组”和“折叠的树节点”，减少初始行数；点开单个分组只显示该分组；搜索仍自动展开匹配项。
- 分区折叠/展开的行为变为幂等级联收起：无论分区当前是否折叠，点击分区标题都会清空该分区下所有 `ExpandedGroups`；重新展开后需要再次点击应用分组才能查看成员。
- 切换分组模式（应用身份树/可执行文件名）或分区模式（按类型分区/统一列表）保留同名 key 的会话内展开状态；旧 `CollapsedGroups`/`CollapsedProcesses` 字段与 Engine 旧重载语义保留兼容。
- 不涉及持久化数据、SQLite、网络或权限；不改变服务/启动/连接/历史页的行为。

## 验证

- 新增 Headless：
  - `ProcessPage_defaults_to_expanded_sections_with_collapsed_groups`：默认三分区展开、三组全折叠、无成员行；展开 `alpha` 后成员出现且其他组仍折叠。
  - `Collapsing_a_section_resets_nested_group_expansion_after_reopen`：在应用/后台/Windows 三分区分别展开组→点击分区折叠→组 key 从 `ExpandedGroups` 移除且行消失→再次展开分区仍折叠、无成员可见。
  - `Tree_view_defaults_collapsed_and_toggling_a_node_expands_one_level`：树视图默认有子节点节点折叠；展开父节点只显示一层且子节点仍折叠；逐层展开子节点；切换应用/树视图保留展开状态。
- 既有 Headless 测试更新：显式展开旧测试涉及的应用/后台/Windows 组（`msedge`、`magpie`、`QQPCRTP`、设置分组测试的所有初始组），保持原有断言目标不弱化。
- 串行全量 **311/311** 通过（Domain 20、Engine 105、Windows 集成 47、UI Headless 120、Architecture 19）；Release 构建 0 警告/0 错误、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过。
- 53 张黄金截图重生成至 `TestResults/golden-20261226-9`，人工查看 `processes-light-1240x800.png` 与 `processes-tree-1240x800.png`：三分区标题展开、`ZCode (3)`/`msedge (3)`/`powershell (2)` 默认折叠；树视图仅显示折叠的根节点。

## 未验证与后续

- 真实窗口中点击分区/分组/树节点的逐帧交互与滚动位置由 Headless 交互/断言与黄金截图验证，未用真实指针逐帧录屏测量。
- 展开状态仅保存在本次会话的 `UiState`（与既有行为一致），未新增跨重启持久化；如后续需要记住用户分组展开偏好，应单独评估设置 schema 与迁移。
- 0.4.0 其余未完成项（可访问性人工验收、空闲工作集 ≤80 MB、7 天 soak、外部哈希信誉查询、发布门禁）仍在推进。
