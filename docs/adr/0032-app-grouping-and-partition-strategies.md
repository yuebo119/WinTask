# ADR-0032：应用视图分组口径与分区策略可配置

- 状态：已接受（“排除拥有独立窗口的子进程”规则由 ADR-0037 修订为按进程树分组；身份优先级、Work Unit/包键与分区/模型缓存由 ADR-0050 统一重构）
- 日期：2026-12-23
- 关联：`src/WinTask.Domain/ProcessModels.cs`、`src/WinTask.Domain/Settings.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ProcessTablePainter.cs`、`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/Overlays.cs`、`tests/WinTask.Engine.Tests/ProcessGroupingTests.cs`

## 背景

WinTask 与同类任务管理器对同一台机器上的应用统计不一致：WinTask 旧规则按可执行文件名聚合（`ProcessGroupingMode.ExecutableName`），只有拥有可见窗口的 exe 组进入“应用”分区，其余进程逐个放在“后台进程”；同类任务管理器按应用进程树聚合（ZCode 14 个 `ZCode.exe` vs 进程树 40 个进程，排除 13 个 `conhost.exe`；Magpie 的 `magpie.exe`、`magpie-bun.exe`、`msedgewebview2.exe` 合并为 10 个），导致同一应用在两边显示不同的进程数与 CPU/内存。

用户要求：

1. 默认改为“应用身份 + 进程树（排除系统宿主和拥有独立窗口的子进程）”聚合，并在应用组展开处显示成员明细和归属原因；同时保留“按可执行文件名”作为可选口径。
2. 增加配置选项，可选择是否按“应用 / 后台应用 / 系统应用（Windows 进程）”分类统计，或去掉分类完全按应用统一统计；询问两种策略是否科学、有无缺陷。

## 决策

1. **两个正交设置**（`ProcessTableSettings`，`Normalize()` 校验非法值回退默认）：
   - `GroupingMode`：`AppIdentityTree`（默认）/ `ExecutableName`（旧口径）；
   - `PartitionMode`：`Sections`（默认：应用 / 后台进程 / Windows 进程分区）/ `Unified`（统一列表，不分区）。
   - 设置页新增“进程”分类（共 13 分类），两个 `ChoiceRow` 即时生效并持久化到 `settings.json`；树/列表视图仍逐进程显示，不受该设置影响。
   - 说明：用户提出的两种策略对应 `AppIdentityTree + Sections` 与 `AppIdentityTree + Unified`；两个维度正交后可额外得到 `ExecutableName × Sections/Unified` 兼容组合。相比写死两个互斥预设，正交配置避免“换了分组口径又被迫改变分区”的耦合，也便于测试与持久化迁移。
2. **应用身份 + 进程树算法**（`ProcessViewLogic.BuildTreeGrouping`）：
   - **应用入口**：拥有可见顶层窗口且非系统宿主的进程成为前台应用根，按 `GroupKeyOf`（可执行文件规范化组名）合并同一应用的多个窗口进程（`MainWindow`）。
   - **进程树归入**：从每个前台组的所有根沿有效父子链（校验 `StartTimeUtc` 父不晚于子，避免 PID 复用误连）遍历；同一应用身份的后代记 `SameExecutable`，其他应用身份的后代记 `ChildProcess`；每个进程只归入一个组（`consumed` 集合保证不重复）。
   - **排除边界**：系统宿主名单（`conhost`、`dllhost`、`RuntimeBroker`、`sihost`、`taskhostw`、`ctfmon`、`SearchIndexer`/`SearchProtocolHost`/`SearchFilterHost`、`spoolsv`、`audiodg`、`WmiPrvSE`、`svchost`、`dwm` 等，含带/不带 `.exe` 名称归一化）永不并入应用组，其子树不被吞并；拥有独立可见窗口且身份不同的子进程跳过，作为独立应用入口（`ChildApp` 类）；Explorer 为 shell 启动边界，只收同身份后代，不吞并由其启动的其他应用/后台进程。
   - **身份补挂**：所有前台组进程树遍历完成后再处理剩余同身份进程（先遍历、后补挂，保证结果不依赖快照行顺序），除非其祖先属于其他应用组（Explorer 边界例外）；这样 Explorer 启动的额外同 exe 后台进程仍可回到对应应用组。
   - **后台进程树**：剩余非系统宿主、无可见窗口的根进程收集其后代（跳过系统宿主/已消费/可见窗口子进程）；成员数 ≥2 形成后台组（根 `GroupRoot`，同身份后代 `SameExecutable`，异身份后代 `ChildProcess`），单成员保留普通行；组 key 冲突时追加 ` (PID)` / `#N`。
   - **汇总口径**：CPU/内存/磁盘/网络/GPU 仅累加有效值（`null` 不按 0 计入；全部缺失仍为 N/A）；电源使用情况取组内最高档；状态优先根进程，其次窗口成员；成员按当前排序稳定排序；搜索匹配组名/根时保留整组，否则只保留匹配成员并自动展开；折叠状态按组 key 保留。
   - **归属原因透明化**：`ProcessGroupReason`（`MainWindow`/`GroupRoot`/`SameExecutable`/`ChildProcess`/`SameIdentity`）随 `ProcessViewRow` 暴露；展开行在名称后显示短原因（如 `· 子进程`），`aria-label` 追加完整归属原因，详情 Sheet 显示组名与归属原因（子进程附父 PID），分组右键菜单与“复制分组信息”TSV（新增“归属原因”列）使用 `GetGroupMembers` 获取折叠状态下的完整成员；组操作（结束任务/结束进程树/切换窗口）对成员去重并保护关键进程。
3. **统一列表（Unified）**：仅移除“应用 / 后台进程 / Windows 进程”分区标题，所有组与独立行按同一排序规则排序；系统宿主与独立后台进程仍保留独立行，不合并 `svchost`，不合并互不相关的同名 `node.exe`/`python.exe`（它们属于各自进程树）。系统宿主/独立后台行在分区模式下仍按 `IsWindowsProcess`（名称名单 + System32/SysWOW64/WinSxS 路径）归入 Windows 进程；无路径元数据时只有明确名单命中才归入 Windows 分区，不会把所有后台进程误标为系统应用。
4. **兼容性**：`ExecutableName` 保留旧行为（按 exe 组名合并；单进程应用平铺；后台/Windows 逐行不合并）并支持同一 `PartitionMode`；`BuildView` 新参数带默认值，旧调用方/测试无需改动；设置缺失/非法值回退默认。

## 影响

- 默认应用视图的进程数/CPU/内存与进程树口径对齐；ZCode/Magpie 类多进程应用合并为应用组，组展开可看到每个成员的归属原因。
- 设置页从 12 分类变为 13 分类（新增“进程”）；命令面板设置分类同步增加“进程”。
- 新增/变更翻译、TSV 表头、详情字段与无障碍标签；English scan 覆盖新分类与说明。
- 设置持久化新增两个字段（`processTable.groupingMode`、`processTable.partitionMode`），向后兼容旧 `settings.json`（缺失时默认 `AppIdentityTree/Sections`）。

## 已知限制与取舍

- **应用身份粒度**：实时快照的 `GroupName` 由 `path`（若可用）或进程名去扩展名得到，`ProcessRowView` 不保证每个进程都持有完整路径（元数据懒加载）；因此同名的不同路径可执行文件（如两个不同目录的 `app.exe`）可能合并到同一应用组，属于“按应用身份（名称）”近似的已知限制。后续若全量路径元数据可用，可将应用身份扩展为规范化路径/发布者，而不改变树聚合算法与 UI 契约。
- **系统宿主名单**：`s_windowsProcessNames` 为显式名单，无法穷举所有第三方/系统服务宿主；不在名单且无窗口的后台进程按进程树进入后台组，不会被误并到某应用，但可能被归类为后台而不是 Windows 进程（可用 `Path` 的 System32 规则补充）。用户可在列表/树视图看到逐进程真相。
- **PID 复用**：父子链仅当父创建时间不晚于子时才采用；同一 tick 的极端竞态仍可能误判，进程快照的创建时间来自内核，正常环境不会出现。
- **窗口归属**：以 `HasVisibleWindow` 为独立窗口判定；无可见窗口的“托盘/后台应用”会按进程树归入后台组或独立行，不会因品牌身份被强行并入前台应用；拥有独立窗口的启动器子进程按设计拆分为独立应用（用户要求）。
- **统计可加性**：CPU 百分比跨进程求和为近似（各进程分母相同，可加和但受采样窗口/核心数影响）；GPU 百分比按进程最忙引擎求和同样为近似（同一 GPU 上不同进程可并发，合计可能超过 100%），文档与 UI 标注口径；内存 Private Working Set 求和可能不包含共享页（与旧口径一致）；电源使用情况取最高档而非求和（估算档位不适合相加）。
- **性能**：分组/树构建仅在快照、搜索、排序、分组/分区设置变化时重建并缓存（`AppModel.BuildViewRows`），不进入 16 ms 绘制循环；每快照一次 O(N) 分组 + 组内排序（N 为进程数，通常数百），对 1000 行合成数据测试与既有性能门禁无回退。

## 验证

- Engine：新增 `ProcessGroupingTests`（7 项）覆盖应用树合并/系统宿主排除/独立窗口子进程/Explorer 边界/归属原因/搜索折叠/统一分区/旧口径/后台树/N/A 求和/电源最高档/无效父子创建时间/行顺序无关/成员无重复无丢失。
- Domain/Storage：设置默认值、往返与非法值归一化。
- Headless：设置 → 进程分类渲染、点击切换统一列表与旧口径、`BuildViewRows` 分区标题消失/组保持、无障碍标签含归属原因。
- 验证记录见 `docs/wintask-0.3.0-verification.md` §3.18。
