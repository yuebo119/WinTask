# ADR-0036：应用组标题以主程序应用名为准

- 状态：已接受（主程序显示来源与进程树成员规则由 ADR-0037 扩展）
- 日期：2026-12-24
- 关联：ADR-0034（修订其同 stem 资源描述与分组标题聚合规则）、`src/WinTask.Domain/DisplayNames.cs`、`src/WinTask.Domain/ProcessModels.cs`、`src/WinTask.Domain/ProcessColumns.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.Engine/SelectionLogic.cs`、`src/WinTask.UI/UiKit.cs`

## 背景

用户对比 WinTask 与 同类任务管理器 截图发现：

- ZCode 进程组标题显示 `页面渲染器 (96) ZCode.exe`，而应用应叫 `ZCode`，不是某个渲染器角色；
- Magpie 进程组标题显示 `Bun (11) magpie.exe`，而主程序叫 `magpie`，不是子进程 `magpie-bun.exe` 的资源描述 `Bun`。

根因有两处：

1. `ProcessFriendlyName.Clean` 会把与可执行文件名去 `.exe` 后相同的 `FileDescription`/`ProductName` 当作无意义值丢弃。`ZCode.exe` 的资源描述正是 `ZCode`，`magpie.exe` 正是 `magpie`，导致主进程 `DisplayName`/`ApplicationName` 为空，进程行回退原始 exe 名。
2. `ProcessViewLogic.AggregateTree`（以及旧 `ExecutableName` 路径的 `Aggregate`）在主进程元数据尚未就绪时，会按当前排序遍历任意成员并取第一个非空 `DisplayName`；CPU 更高的渲染器（`页面渲染器`）或 `magpie-bun.exe`（`Bun`）先命中，于是组标题变成子进程角色或子进程 exe 描述，且 `Path` 与标题可能来自不同成员。

## 决策

1. **保留与 exe stem 同名的资源描述**：
   - `ProcessFriendlyName.Clean` 仍拒绝空值、与完整进程名（含 `.exe`）相同、以及泛化值 `Application`；不再拒绝与去扩展名 stem 相同的值。
   - `ZCode.exe → ZCode`、`magpie.exe → magpie`；没有版本资源的程序仍回退原始 exe 名，原始 `Name` 身份保持不变。
2. **元数据暴露角色无关的应用名**：
   - `ProcessRow`/`ProcessColumns` 追加尾部可选字段 `ApplicationName`（来自 `ProcessMetadata.ApplicationName`，不含浏览器/Electron 子进程角色），由 `ProcessMetricsTracker` 写入、`UiKit.MergeMetadata` 合并。
   - 进程行继续显示 `DisplayName`（含角色，如 `页面渲染器`、`Bun`、`GPU 进程`）；搜索与 type-ahead 同时匹配 `ApplicationName`/`DisplayName`/原始名。
3. **组标题与路径取自主程序身份**：
   - 应用身份树分组标题以 `TreeGroup.Root`（可见窗口主进程或后台树根）为首选来源：优先 `ApplicationName`，其次根 `DisplayName`；根元数据暂缺时，只从与根共享可执行文件身份（`GroupKeyOf` 相同）的成员补 `ApplicationName`/`Path`，且仅从 `MainWindow`/`GroupRoot` 同身份成员补 `DisplayName`。
   - 仍未得到标题时回退主进程文件基名（`Grouping.NameFor(root.Name, root.Path)`，如 `ZCode`、`magpie`）；绝不采用不同 exe 子进程的 `DisplayName` 或 `Path`（如 `magpie-bun.exe` 的 `Bun`）。
   - 旧 `ExecutableName` 分组以可见窗口成员/主成员为首选，遵循同一规则；单应用平铺行使用 `ApplicationName > DisplayName > 回退基名`；聚合行同时把 `DisplayName` 与 `ApplicationName` 设为应用标题，`Name`/`GroupName`/`GroupKey` 保持原始 exe 身份。
   - 搜索过滤只命中子进程时，组标题仍取根身份；子进程展开行继续显示各自角色与归属原因。

## 影响

- 进程页分组标题在元数据到达前后稳定显示主程序应用名：`ZCode`（`ZCode.exe`）、`magpie`（`magpie.exe`）、`Microsoft Edge`（`msedge.exe`）等；不再闪现/停留于 `页面渲染器` 或 `Bun`。
- 子进程行仍显示 `页面渲染器`、`GPU 进程`、`Bun` 等角色，归属原因可追溯；`Zh-CN`/English 资源名称跟随 OS 安装语言。
- 兼容性：新增字段均为尾部可选参数/列数组；历史、CLI JSON、规则、命令、保护策略、设置格式不变；连接页原有 `ApplicationName` 逻辑保持不变。
- 性能：标题/路径选择只在视图构建时对组成员做少量字符串比较，不新增 I/O；`ApplicationName` 列沿用固定数组存储与快照池化复制。

## 备选与取舍

- **仅修 `Clean` 不放宽聚合来源**：能修复 ZCode/magpie 的常规时序，但主进程元数据迟到或搜索只命中子进程时仍可能短暂采用子进程角色；不采用。
- **放弃元数据主程序名、统一显示原始 exe 基名**：可见 `ZCode`/`magpie`，但会丢失 `Microsoft Edge`、`Windows 资源管理器` 等本地化应用名与连接页一致性；不采用。
- **为分组单独异步解析主程序路径版本资源**：增加额外 I/O 与状态机；现有预取元数据已包含 `ApplicationName`，仅需修正选择规则；不采用。

## 验证

- Domain：`File_description_matching_executable_stem_keeps_main_application_name` 覆盖 `ZCode`/`magpie`/渲染器/`magpie-bun → Bun`。
- Engine：`Group_titles_use_main_application_name_not_child_roles` 覆盖主进程元数据缺失、角色-only 子进程、搜索只命中子进程、主进程元数据到达、`ApplicationName` 优先与旧 `ExecutableName` 分组；`Sampling_coordinator_prefetches_metadata_for_grouping_and_columns` 断言 `ApplicationName` 列。
- Headless：`Group_headers_use_main_program_name_instead_of_child_descriptions` 断言进程表分组语义标签为 `ZCode (ZCode.exe) 分组` 与 `magpie (magpie.exe) 分组`，子进程行保留 `Bun`。
- 真实解析器核对：本机 `ZCode.exe → ZCode`、`magpie.exe → magpie`、`magpie-bun.exe → Bun`、`msedgewebview2.exe → Microsoft Edge WebView2` 与渲染器/Gpu/网络/存储角色。
- 详细结果见 `docs/wintask-0.3.0-verification.md` §3.23。
