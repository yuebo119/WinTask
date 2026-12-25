# ADR-0049：命令面板升级为统一全局搜索中心

- 状态：已接受
- 日期：2026-12-26
- 关联：ADR-0032、ADR-0034、ADR-0037、ADR-0048、`src/WinTask.UI/PaletteSearch.cs`、`src/WinTask.UI/PaletteCatalog.cs`、`src/WinTask.UI/Overlays.Palette.cs`、`src/WinTask.UI/AppModel.Palette.cs`、`src/WinTask.UI/ShellStyles.cs`、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`

## 背景

原顶部命令面板（`Ctrl+K`）仅按子串匹配页面、少量操作、13 个设置分类、性能资源与前 16 个进程，无法从统一入口搜索服务、启动项、连接、历史进程/事件/警告、持久规则与具体设置项；结果只有单行标题，缺少上下文、分类范围、结果数量与空态指引，且每次打开只展示同一组内容。用户要求全面重新设计该搜索入口：尽可能覆盖所有可搜索对象、统一视觉与交互、保持高效快速。

## 决策

### 1. 统一入口与范围模型

- 顶部命令按钮 / `Ctrl+K` 仍打开命令面板；`OpenPalette` 清空查询、回到“全部”范围并触发后台数据预热，关闭/切换页面时重置。
- 新增 `PaletteScope` 11 项：`全部`、`页面`、`操作`、`设置`、`性能`、`进程`、`服务`、`启动项`、`连接`、`历史`、`规则`。范围与结果分组一一对应；范围芯片可点击，`Tab`/`Shift+Tab` 在输入框内循环切换范围。
- 新增 `PaletteQuery`：查询最多取 256 字符、按空白拆分为最多 8 个去重词项；要求所有词项命中（AND）；评分对标题/主身份字段加权，精确匹配 > 前缀 > 词边界 > 包含，并对完整短语命中加分。搜索同时匹配中文原文与当前语言文本及中英文关键词。
- 结果收集采用有界 `PaletteTopHits`（每组先保留得分最高的 Top-K，仅对入选结果构造标题/上下文/Action 闭包）；全量范围合并后最多展示 80 条并保持“得分降序 → 分组顺序 → 来源顺序”的确定性排序；分组标题显示未截断的命中总数，底部在有截断时显示“显示前 X / 共 N 项”。

### 2. 可搜索数据范围

| 分组 | 来源与字段 | 主要动作 |
|---|---|---|
| 页面 | 6 个页签标题/说明/中英文关键词/快捷键 | 切换到对应页面 |
| 操作 | 55 项全局命令：运行新任务、暂停/继续刷新、立即刷新、设置、窗口拾取、文件占用、列显示、服务管理器/资源监视器、检查更新、快捷键、3 套主题、3 个视图切换、2 种行密度、2 种资源值显示、4 档刷新间隔、列宽/列重置、4 个排序命令、状态栏/经典菜单/减少动效/高对比度/置顶开关、提醒中心/刷新诊断/复制脱敏诊断/日志目录、历史刷新/清理/导出/导入/清除、立即清理、规则新建/应用/回滚/导入/导出、许可证/第三方许可/关于/退出 | 关闭面板并执行命令 |
| 设置 | 13 个设置分类 + 46 个具体设置项（标题、说明、中英文关键词；沿用设置页文案与本地化） | 打开对应设置分类；具体设置项直接定位到所属分类 |
| 性能 | `PerformancePage.BuildResources(..., includeSeries:false)` 生成的 CPU、内存、每磁盘、每网卡、每 GPU、电池、NPU 资源（标题、副标题、型号、当前值、CPU 硬件型号与中英文关键词） | 切到性能页并按资源 ID 选中对应资源（含按设置排序后的索引重定位） |
| 进程 | 当前快照全部进程：友好标题、原始名、应用名、PID（查询含数字时参与匹配）、路径、命令行、用户名、发布者、组名、状态中英文、GPU 引擎、包分组键 | 切到进程页、展开/选中并定位该进程，再打开详情 Sheet |
| 服务 | `Services` 全部服务：显示名、服务名、描述、组、状态（中英文）、启动类型、延迟启动、PID、路径、账户、受保护 | 切到服务页并打开服务详情 Sheet |
| 启动项 | `StartupItems` 全部项：名称、发布者、命令、位置详情/类型/作用域（中英文）、状态、目标/文件/计划任务路径、包族名 | 切到启动页并打开启动项详情 Sheet |
| 连接 | `Connections` 全部端点：应用/显示名/进程名/路径、本地/远端地址、本地/远端端口、PID、协议、状态（中英文）；显示遵循“显示敏感信息”脱敏 | 切到连接页并打开连接详情 Sheet |
| 历史 | 已加载的 `HistoryTopProcesses`、`HistoryEvents`、`WarningHistory`：进程名/PID/统计、事件标题/说明/类型/严重级别/ Top 进程、警告标题/摘要/来源/规则 ID/进程名 | Top 进程清除回放并切到历史页按进程名筛选；事件执行 `ReplayHistoryAsync`；警告执行 `OpenWarningHistoryEntry` |
| 规则 | `Runtime.Rules.Rules` 的规则名称、匹配方式、模式、动作、启用状态 | 打开设置 → 规则分类 |

- **后台预热**：`OpenPalette` 在 UI 线程之外请求已具备数据源的服务（10 s TTL）、启动项、连接（2 s TTL）、历史（会话首次）、规则（会话首次）、诊断与硬件概览；各加载器保留原有 in-flight 去重与状态更新，规则首次加载完成后递增 `PaletteDataRevision` 让面板刷新。无数据源（测试/空环境）时跳过或保持已有状态，不阻塞 UI。

### 3. 界面与交互重做

- 面板宽 `min(720px, 94%)`、最大高 `min(82vh, 680px)`、`14px` 圆角与 `--wt-elevated`/`--wt-border-subtle`/`--wt-shadow-pop`；头部 56 px：搜索图标、输入框（新占位符“搜索页面、操作、设置、进程、服务、启动项、连接与历史…”）、查询非空时的清除按钮、`Esc` 键帽。
- 头部下方为 `--wt-surface` 范围芯片栏；激活范围使用 `--wt-sel` 与 600 字重，带图标与 `aria-pressed`；支持横向滚动但隐藏滚动条。
- 结果列表为滚动区域；分组标题左侧为本地化分组名、右侧为命中数量；每行 46 px 两行结构：30 px 图标容器、标题（13 px/550）、上下文副标题（11.5 px muted）、右侧元信息（快捷键 / PID / 状态 / 当前值 / 时间）；保持与现有 Shadcn/Tailwind token、明暗主题、高对比一致；行带 `aria-selected`，不额外拼接触发本地化扫描的动态 `aria-label`。
- 空态区分“当前分类暂无内容”与“没有匹配结果”，给出搜索字段提示；底部统一显示键盘提示（`↑↓` 选择、`Tab` 切换分类、`Enter` 打开、`Esc` 关闭）与结果计数/截断提示。
- 键盘：`↑/↓` 移动选择（循环）、`Enter` 执行/打开、`Esc` 关闭、`Tab`/`Shift+Tab` 切换范围；鼠标点击范围或结果；输入框在打开、清除与切换范围后通过 `PaletteFocusRevision` 重新聚焦。
- 命令执行前先关闭面板；结果随底层 State 变化（服务/启动/历史/警告/硬件等异步到达）自动重建，无需关闭重开。

### 4. 性能与隐私约束

- 仅为有界 Top-K 入选项构造显示文本和闭包；进程/服务/启动/连接/历史/规则扫描使用零额外字符串分配的字段匹配（端口/PID 仅在查询含数字时格式化）；性能资源使用 `includeSeries:false` 跳过历史曲线数组分配。
- 查询解析、词项数、单组 Top-K、总展示数均设上限；无新增数据库、索引服务、线程或依赖；不改变采样线程或周期。
- 显示层遵循 `SensitiveDisplay`：连接端点与路径在关闭“显示敏感信息”时脱敏；文本/副标题不展示未授权的路径/命令/账户；搜索匹配沿用各页面既有搜索字段口径（页面过滤本身即可匹配这些字段），不新增外部数据或日志字段。

## 影响

- 顶部搜索从“页面/常用操作/分类级设置/资源/前 16 进程”的浅层命令列表升级为覆盖本应用所有主要本地数据源和操作的统一搜索中心；原有 `Ctrl+K` 打开、`↑/↓`、`Enter`、`Esc`、点击结果、点击遮罩关闭等行为保持兼容。
- `UiState` 新增 `PaletteScope`/`PaletteFocusRevision`/`PaletteDataRevision`；`Overlays.BuildPaletteItems` 返回两行 `PaletteItem`（新增 Subtitle/Meta/Icon/Score/Order），`Overlays.BuildPaletteResult` 额外提供分组命中总数供头部/底部计数。不改变进程/管理/历史页各自搜索框行为。
- 打开面板可能触发一次后台数据加载（服务/启动/连接/历史/规则/诊断/硬件），全部为本地已有数据源且不阻塞 UI；关闭面板不清空已加载数据。
- 新增 `PaletteSearch.cs`/`PaletteCatalog.cs`/`Overlays.Palette.cs`/`AppModel.Palette.cs`，不新增 NuGet 包、不修改 AwAUI 源码、不使用运行期反射/`dynamic`。

## 备选与取舍

- **不引入独立搜索服务/反向索引库**：数据量（进程通常数百、连接通常数百至数千、服务数百、历史事件上限 200）适合单次有界扫描；避免新依赖、同步缓存失效与 AOT 体积，先以 Top-K 扫描满足性能。
- **不做模糊拼写纠错/拼音展开**：确定性 OrdinalIgnoreCase 子串+多词 AND +字段权重即可覆盖中英文与路径/PID/端口；保持结果可解释与可复现，避免模糊匹配噪声。
- **不把所有设置项做成整页跳转高亮**：设置项结果定位到所属分类即可满足入口；设置页仍为单页滚动 + scroll-spy，不引入额外滚动锚点协议。
- **不保留固定 16 条进程限制**：改为有界 Top-K 但覆盖全部进程字段；未匹配进程不构造显示对象，避免 N 行 DOM/字符串爆炸。

## 验证

- Headless 新增 4 项：`Global_search_palette_redesign_has_scopes_rich_rows_and_empty_states`（范围芯片/两行行结构/空态/清除按钮）、`Global_search_palette_searches_all_process_fields_and_navigates_with_keyboard`（全量进程、PID/路径/多词/用户名、范围隔离、点击进程打开详情、Tab/方向键/Enter）、`Global_search_palette_searches_services_startup_connections_history_warnings_and_rules`（全部新数据源与点击导航/范围过滤）、`Global_search_palette_scans_1000_processes_with_bounded_results_and_low_latency`（1000 进程在全量范围下仅渲染 32 条并报告总数 999，平均构建 <100 ms 守卫）。
- 串行全量 **328/328** 通过（Domain 20、Engine 108、Windows 集成 52、UI Headless 129、Architecture 19）；`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；性能探针 30 次排序 P95 **1.2922 ms**、平滑 **2.1819 ms**、跳转 **15.0482 ms**；NativeAOT `WinTask.exe` **27,732,480 字节**，SHA-256 `839649e5a3f116914a2aabc6fe940ddc6f30a99da6fe9de4292bc9911ec4e0b3`；55 张黄金截图（新增 `palette-search` 与 `palette-process-search`），与上一轮仅 `palette-1240x800.png` 不同。
- 未验证项：真实窗口下 200% DPI/高对比/Narrator 的长查询与连续键盘体验未实机逐帧验证；未对 SQLite 200 条历史事件加载后搜索的极端连接/服务规模做物理机基准（自动化覆盖 1000 进程与固定上限）；其余 0.4.0 未完成项见验证记录 §5。
