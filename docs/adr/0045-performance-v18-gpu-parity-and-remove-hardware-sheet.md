# ADR-0045：性能页 V18 视觉落地、GPU 页与 Windows 任务管理器数据对齐、移除硬件详情 Sheet

- 状态：已接受
- 日期：2026-12-25
- 关联：docs/wintask-ui-ux-spec.md §4、docs/wintask-metrics-spec.md §5/§7、docs/wintask-layout-and-drag-spec.md §2/§3、docs/wintask-task-list.md 0.4-016、docs/wintask-0.4.0-verification.md §12；延续 ADR-0043/0044

## 背景

1. 性能页在 ADR-0043/0044 后仍保留旧信息架构：左侧“资源 N 项”表头、10/12 px 大圆角、常驻分隔线与拖拽竖线、CPU 逻辑处理器模式显示“N 个 · 60 秒窗口”而非实时利用率、核心小图带横向参考线、统计标题与数据混在同一张卡里、右侧统计字号/层级偏散。用户围绕性能页连续评审 V1–V18，最终确认 `local/design/performance-redesign-v18.html` 为定稿。
2. 用户确认 GPU 页方案 `local/design/performance-gpu-redesign.html`，并要求“Windows 自带任务管理器有的 GPU 数据 WinTask 都要有”。现状缺少：GPU 温度实时采集（`GpuAdapterMetrics.TemperatureCelsius` 恒为不可用）、核心/显存时钟、每引擎 60 秒历史、专用/共享显存历史、GPU 总内存、DirectX Feature Level（`DirectXVersion` 硬编码 `"12"`）、物理位置（读取了不存在的类键值）、为硬件保留的显存、GPU 引擎名称规范化与稳定排序。
3. 用户明确要求去掉“硬件详情”按钮及点击显示详情 Sheet 的整个功能。

## 决策

### 1. 性能页 V18 视觉与布局（CPU / 内存 / 磁盘 / 网络 / 电池 / NPU）

- **统一圆角与层级**：外层面板 8 px、内嵌瓦片（资源迷你图、逻辑核心卡、统计数据卡、NUMA 卡、快捷指标卡）6 px、控件/分段 4 px；页面背景、标题栏、标签栏、状态栏统一画布色；左侧资源栏透明融入画布；右侧主面板使用 `--wt-card`（暗色 `#2b2b2d` + 顶部漫射 sheen，浅色 `--wt-elevated`）圆角 8 px；每个图表仍保留自身 `--wt-surface`（暗色 `#343437`）瓦片背景。
- **左侧资源栏**：去掉“资源 N 项”表头；默认宽 316 px（`PerformanceSettings.DefaultSidebarWidth`，`ProcessColumnLayout.PerformanceSidebarWidth` 统一返回 316）；资源卡高 66 px、内边距 6×8、圆角 6 px、列表间距 2 px；迷你图 88×50 贴边无内边距、无参考线、竖向渐变描边与填充（暗色填充顶部 0.45）；选中行 `--wt-res-sel` + 2 px 主色左条。
- **页头**：`CPU` + `概览/详情` 分段在左，CPU 型号单行右对齐（`padding-right: 6px` 与下方 NUMA 按钮右边缘对齐，Headless 断言 <2 px）；移除“硬件详情”按钮；GPU 页页头为 `GPU` + 分段在左，右侧两行显示显卡型号与 `GPU N · 温度`。
- **主区**：主面板内边距 12×16×14；`概览` 两栏 `minmax(0,1fr) 10px var(--wt-perf-stats-w, 336px)`，统计默认宽 336 px（`PerformanceSettings.DefaultStatsWidth`）；图表区直接铺在主面板上，不再套独立卡片；两条分隔线默认完全透明，仅在拖拽/键盘聚焦时显示 1 px 主色线（`--wt-splitter-active`）。
- **CPU 主指标**：总体/NUMA 模式显示 `% 利用率` 标签 + 30 px 大数字；逻辑处理器模式隐藏标签，大数字仍显示总体实时利用率，鼠标悬停大数字显示 `N 秒内的利用率 %` 提示（`wt-metric-tip`，窄栏隐藏）；主图保留 3 条水平参考线（25/50/75%），核心小图去掉全部横向参考线，仅保留竖向渐变曲线。
- **逻辑处理器网格**：宽布局 4 列 × 82 px 行高、gap 8、圆角 6、`--wt-surface` 卡、内边距 7×8×6；顶行编号（10.5 px/650）、实时频率（10 px muted）、利用率（10.5 px/650）；网格区 `flex: 1` 纵向滚动。
- **统计信息**：`统计信息` 标题（13 px/600 `--wt-fg2`）移到数据卡外的主面板背景上，底边与左侧 NUMA 按钮底边对齐（`margin-top: 15px`，标题下边距 14 px）；数据卡为 `--wt-surface` 圆角 6 px、内边距 14×16×12，顶部与首行逻辑核心卡顶部对齐、底部与网格容器底部对齐；CPU 动态 6 行（利用率/速度/进程/线程/句柄/正常运行时间，标签 13 px muted、数值 13.5 px/500 `--wt-fg` 右对齐不截断），`硬件信息` 小标题（11 px/550，上边距 20 px）+ 8 个硬件行（基准速度/插槽/内核/逻辑处理器/虚拟化/L1/L2/L3 缓存，标签 12.5 px、数值 13 px/500 `--wt-fg2`）；移除数据来源脚注。
- **窄栏（容器 ≤1079 px）**：统计区停靠到主面板下方成为同面板内的宽数据卡；核心网格 8 列 × 74 px；CPU 统计卡内部为 `minmax(0,1.15fr) 320px` 两列（左动态指标 6 列网格：利用率/速度 span 3、进程/线程/句柄 span 2、uptime 整行；右硬件列），隐藏 `硬件信息` 小标题与主指标提示；≤860 px 资源栏转为顶部横向滚动条。
- **其他资源**：保留既有内存组合条、磁盘吞吐子图、电池趋势与放电功率子图；图表区透明铺在主面板，子块/统计卡沿用 V18 瓦片样式；`概览/详情` 详情视图保持信息卡网格。

### 2. GPU 页（对齐 Windows 任务管理器）

- **概览布局**：全宽主面板，不再使用右侧统计列。依次为：
  1. 引擎选择器（`3D ▾` 样式按钮 + 绝对定位下拉菜单，列出当前适配器全部引擎及其实时利用率，选中高亮；点击外部/按 Esc 关闭；选中状态存 `UiState.GpuEngineName/GpuEngineAdapter`）+ 选中引擎当前利用率（21 px/650）+ 60/120/300 秒引擎利用率曲线（0–100%，3 条水平参考线）。
  2. `专用 GPU 内存利用率` 标题 + `7 / 512 MB` 容量文本 + 显存已用曲线（0..专用总量，青色 `#06b6d4`）。
  3. `共享 GPU 内存利用率` 标题 + `0.0 / 15.6 GB` + 共享显存已用曲线（紫色 `#8b5cf6`）。
  4. 底部极简统计两栏（`minmax(0,1.25fr) 340px`，gap 34）：左列大指标 `利用率 / 专用 GPU 内存 / GPU 内存 / 共享 GPU 内存 / GPU 温度`（24 px/650）；右列键值 `驱动程序版本 / 驱动程序日期 / DirectX 版本 / 物理位置 / 为硬件保留的内存`（12.5 px/600）。
- **历史**：`PerformanceHistory` 新增每 GPU 专用/共享显存已用与每引擎利用率环形缓冲；缺失样本保留空档、不插值；引擎列表变化时新引擎左侧补空、消失引擎补 null 保持时间对齐。
- **资源栏 GPU 项**：标题显示显卡型号；副标题 `GPU N · 最忙引擎 · 温度 · 专用 used/total`（紧凑单位格式，如 `7/512 MB`、`1.1/7.7 GB`、`0.0/15.6 GB`）。

### 3. GPU 数据管道补齐

- **温度 / 时钟**：新增 `GpuPerfProbe`，通过 `D3DKMTOpenAdapterFromLuid` + `D3DKMTQueryAdapterInfo` 读取 `KMTQAITYPE_ADAPTERPERFDATA`（62，64 字节：`Temperature` 为 0.1 °C、`MemoryFrequency` Hz）与 `KMTQAITYPE_NODEPERFDATA`（61，56 字节，节点 0 `Frequency` Hz）；温度 0 或 >200 °C 视为不可用；适配器句柄按 LUID 缓存并在 `PdhGpuSource.Dispose` 关闭。仅使用标准权限用户态 API，不引入驱动/服务/厂商 SDK。
- **引擎名称与排序**：解析 PDH 实例名中的 `eng_N` 作为排序序号；`engtype` 作为实例名最后一个 token 读取到结尾（保留 `jpeg_decode_0` 等内嵌下划线）；规范化显示名（`compute 0 → Compute 0`、`high priority 3d → High Priority 3D`、`video jpeg 0 → Video JPEG 0`、`video codec 0 → Video Codec 0`、`videodecode → Video Decode`、`jpeg_decode_0 → JPEG Decode 0`、`ofa_0 → OFA 0`、`security_1 → Security 1`、`vr → VR` 等），按引擎序号稳定排序。
- **驱动 / 位置 / 硬件保留**：`DxgiAdapters` 增加 `SubSysId`/`Revision` 与 `EnumerateForHardware()`；`HardwareInfoSource` 通过 `Enum\PCI` 实例的 `VEN/DEV/SUBSYS/REV` 精确匹配 DXGI 适配器，再经实例 `Driver` 值映射到当前生效的驱动类子键（避免同名旧驱动子键覆盖），读取驱动版本/日期、`LocationInformation`（解析为 `PciBus/PciDevice/PciFunction`）与 `HardwareInformation.qwMemorySize`。`HardwareReservedBytes = qwMemorySize − DXGI DedicatedVideoMemory`（正数时），专用显存总量显示为 `DXGI 专用 + 硬件保留`，与 Windows 任务管理器一致（本机 AMD Radeon 610M：485.76 MB + 26.24 MB = 512 MB）。
- **DirectX 版本 / Feature Level**：新增 `GpuFeatureLevelProbe`，在硬件信息后台线程按 `12.2 → 12.1 → 12.0 → 11.1 → 11.0` 尝试 `D3D12CreateDevice`，失败再尝试 `D3D11CreateDevice`，输出 `12 (FL 12.1)` 这类字符串；不支持的软件适配器保持 `—`。
- **GPU 总内存**：`GPU 内存` 已用 = 专用已用 + 共享已用（两者均可用时），总量 = 专用总量（含硬件保留）+ 共享总量；`FormatMemoryPair` 统一紧凑 `used/total` 显示（GB 一位小数、MB/KB 取整）。

### 4. 移除硬件详情 Sheet

- 删除性能页“硬件详情”按钮、`AppModel.OpenHardwareSheetAsync/CloseHardwareSheet`、`UiState.HardwareSheetOpen`、`PerformancePage.BuildHardwareSheet`、`DetailSheetHost` 硬件分支、命令面板“打开硬件详情”项与 Esc 关闭分支；保留 `概览/详情` 分段与页面内详情视图、`EnsureHardwareAsync` 后台硬件采集（CPU/内存/GPU 统计与详情仍需静态硬件信息）。`tests/WinTask.GoldenShots` 移除 `hardware-sheet-1240x800.png` 与英文扫描 `hardware-sheet` 状态。

## 影响

- 性能页默认侧栏 316 px、统计栏 336 px（原 340/294）；`PerformanceSettings` 上下限保持 256–460 / 230–420。
- 新增公开数据字段（向后兼容，默认 null/不可用）：`GpuHardwareInfo.PciBus/PciDevice/PciFunction/HardwareReservedBytes`；`GpuAdapterMetrics` 的温度/时钟字段开始由 `PdhGpuSource` 填充；`MetricFormatter.FormatMemoryPair` 为纯函数新增。
- 移除“硬件详情”入口与 Sheet；其他页面 Sheet/详情不受影响。
- 自动化：新增 `PerformancePage_gpu_overview_shows_task_manager_data_and_engine_menu`、`PerformancePage_cpu_overview_uses_v18_layout_alignment_and_statistics_hierarchy`、`FormatMemoryPair`、`NormalizeEngineType`、`ParsePciLocation`、内嵌下划线 engtype 解析等测试；黄金截图 53 张（新增 `performance-gpu-engines-1240x800.png`、`performance-gpu-dark-1240x800.png`，移除 `hardware-sheet-1240x800.png`）。
- 真机验证（本机 Windows 10 19045，AMD Radeon 610M + NVIDIA RTX 5060）：AMD 驱动 `32.0.21045.35002`、日期 `2026-12-10`、`12 (FL 12.1)`、PCI 总线 5/设备 0/功能 0、专用 512 MB、共享 15.6 GB、硬件保留 26.2 MB、温度 83–85 °C、引擎顺序 `3D/Copy/Compute 0/Compute 1/Timer 0/Security 1/High Priority Compute/High Priority 3D/Video JPEG 0/Video Decode 1/Video Codec 0` 与任务管理器一致；NVIDIA 引擎规范化后为 `3D/Video Decode/Copy/Security/Video Encode/OFA 0/JPEG Decode 0/VR`。

## 备选与取舍

- **用 WMI/厂商 SDK 读 GPU 温度与功耗**：项目规则禁止 WMI；厂商 SDK 不在依赖白名单且需要额外分发，不采用。D3DKMT 性能数据为标准权限用户态 API，温度/时钟直接可得；功耗字段（0.1% 占比）无瓦数语义，不展示。
- **硬件保留显存改由 WDDM 段信息推导**：Win10 19045 的 `D3DKMT_QUERYSTATISTICS` 段信息不含 WDDM 2.9 的 `SegmentProperties`，且各段 CommitLimit 与任务管理器口径不一致；驱动注册表 `qwMemorySize − DXGI DedicatedVideoMemory` 在本机与任务管理器 26.2 MB 完全吻合，且为只读标准注册表。
- **保留硬件详情 Sheet 作为 GPU 详情入口**：用户明确要求移除整个功能；GPU 页已直接展示任务管理器全部 GPU 字段，详情页保留页内 `概览/详情`。
- **统计宽度保持 294 px**：与 V18 原型 336 px 对齐列不匹配，改为 336 px 并保留拖拽调整能力。

## 后续细化（2026-12-25，按用户截图反馈）

1. **主图瓦片背景与统计卡顶部对齐**：概览网格改为共享两行布局（`grid-template-areas: "head splitter title" "body splitter stats"`）：页头（`% 利用率`、大数字、分段控件/图例）位于第 1 行，图表体位于第 2 行；主图绘图区 + 横轴包进 `.wt-chart-tile`（`--wt-surface`、圆角 6 px、内边距 12×14×10），与右侧 `.wt-stats-card` 同色同顶边；瓦片不包含“总体/逻辑处理器/NUMA”行；逻辑处理器网格与 NUMA 卡保留各自瓦片背景，核心网格首行仍与统计卡顶对齐。`统计信息` 标题在第 1 行右列，底边继续与 NUMA 按钮底边对齐。
2. **窄栏停靠统计仿 Windows 任务管理器排版**：≤1079 px 统计卡停靠下方时，左侧动态指标用标签 12 px + 大数值（利用率/速度 24 px、进程/线程/句柄 20 px、正常运行时间 17 px），保持 6 列网格（跨度 3/3、2/2/2、整行）；右侧硬件列 12.5/13 px。左右两列同卡高 stretch 且 `space-between` 分布，顶部与底部均对齐；隐藏 `硬件信息` 小标题。8 列核心卡在窄栏隐藏频率文本，避免 `0 · 55.4%` 截断，仅保留编号与利用率。
3. **验证**：Headless 91（新增 `PerformancePage_docked_statistics_match_task_manager_typography_and_edge_alignment`，并扩展 V18 测试断言瓦片不含头部/分段行、与统计卡顶对齐且背景为 `--wt-surface`）；全量 280/280、格式/英文扫描通过；黄金截图 54 张（新增 `performance-cpu-logical-1024x768.png`，重生成全部性能页并人工查看整体/逻辑/内存/960×600/1024×768）；AOT `WinTask.exe` 27,360,256 字节，SHA-256 `4690a226e461220f527ef39833223a0bd9102f156bd585f1286aa509277cc752`，版本与 CLI 冒烟通过。

## 后续细化二（2026-12-25，按用户截图反馈）

1. **主面板与资源栏/画布同背景**：`.wt-perf-main` 由 `--wt-elevated`（浅色白）/ `--wt-card #2b2b2d`+sheen（暗色）改为与左侧资源栏、页面画布一致的 `var(--wt-bg)`（浅色 `#f4f4f5`、暗色 `#212123`），去掉主面板独立底色与顶部高光；数据瓦片继续使用 `--wt-surface`（暗色 `#343437`，浅色 `#f3f3f4` 仅作极轻层次）。
2. **CPU `% 利用率` 统一改为悬停提示**：总体、逻辑处理器、NUMA 三种模式均不再显示常驻标签；鼠标悬停在 30 px 大数值上时显示提示——总体/NUMA 显示 `% 利用率`，逻辑处理器显示 `N 秒内的利用率 %`。图表瓦片与统计卡顶部对齐随之在总体模式下也成立（页头高度与逻辑模式一致）。
3. **统计区对齐与时间格式**：`FormatUptime` 改为 Windows 任务管理器同款 `d:hh:mm:ss`（如 `0:20:26:49`、`1:00:00:45`）；窄栏停靠统计右侧硬件列表改为 `96px + 1fr` 两列，数值左对齐与 WTM 截图一致；动态指标与硬件列继续 stretch + `space-between` 顶/底对齐；`.wt-sr-label` 取消省略号/裁切，保证 `正常运行时间` 等标签完整显示。
4. **验证**：Headless 91（更新总体模式提示断言、悬停提示 `% 利用率`、无可见 CPU 标签、窄栏硬件列对齐与主面板 `--wt-bg` 断言、uptime `0:01:00:00/01`）；全量 280/280、格式与英文扫描通过；黄金截图 54 张重生成并人工查看浅/暗总体、浅色逻辑 1240×800 与 1024×768 窄栏停靠；AOT `WinTask.exe` 27,360,256 字节，SHA-256 `25990a553ee8ed827b65629cfeed3d222ae7b4300adc649dfb96db658b1d1a35`。

## 后续细化三（2026-12-25，按用户要求统一性能页悬停提示与统计格式）

1. **所有概览资源统一悬停指标提示**：`BuildChartHead` 删除常驻 `.wt-metric-label`（CPU/内存/磁盘/网络/电池/NPU 均不再在 30 px 大数值上方显示小标签）；每个页头的 `.wt-metric-line` 内改为 `.wt-metric-value` 包裹 `.wt-metric-big` + `.wt-metric-tip`，提示绝对定位在 `left: calc(100% + 10px)` 并垂直居中，随大数值实际宽度右移，不遮挡 `7.0 GB / 16.0 GB` 等长数值；鼠标悬停 `.wt-metric-line` 时显示。提示文案：CPU 总体/NUMA `% 利用率`、逻辑处理器 `N 秒内的利用率 %`；内存 `使用中 / 总容量`；磁盘 `活动时间`；网络 `吞吐量 · 接收 + 发送`；电池 `剩余电量 · 状态`；NPU `利用率`。窄栏仍隐藏提示。GPU 页保留已验收的独立引擎选择器 + 三图 + 极简统计布局。
2. **所有概览资源统计卡统一两段结构**：`BuildStatsCard` 改为统一的动态指标 `wt-stat-rows` + `硬件信息` 小标题 `wt-hw-caption` + 硬件字段 `wt-hw-rows`，卡片加资源类 `is-cpu/is-memory/is-disk/is-network/is-battery/is-npu`。CPU 保持原有 6 动态 + 8 硬件；内存动态 7 行（使用中/已压缩/可用/已提交·上限/已缓存/分页缓冲池/非分页缓冲池）+ 硬件 4 行（速度/已用插槽/外形规格/为硬件保留）；磁盘动态 4 行（活动时间/平均响应/读取速度/写入速度）+ 硬件 6 行（容量/可用/类型/系统磁盘/页面文件/模型）；网络动态 2 行（发送/接收）+ 硬件 6 行（适配器名称/连接类型/IPv4/IPv6/链路速度/MTU）；电池动态 5 行（状态/剩余电量/放电功率（估算）/当前容量/预计剩余时间）+ 硬件 5 行（电压/设计容量/满充容量/健康度/循环次数）；NPU 动态 1 行（利用率）+ 硬件 2 行（引擎/内存）。正常宽度沿用统一 `.wt-stat-row` / `.wt-hw-row` 排版。
3. **窄栏停靠统计统一格式**：≤1079 px 时所有 `.wt-stats-card` 共用同一网格：左侧动态大数值网格（CPU 6 列并保留 3/3、2/2/2、整行跨度；内存 3 列且 `已提交 / 上限` 跨 2 列；磁盘/电池 2 列；网络/NPU 单列），右侧 300 px 硬件列（`96px + minmax(0,1fr)` 左对齐）；数值字号统一 `dyn-xl 24 px / dyn-lg 20 px / dyn-uptime·dyn-compact 17 px`，标签 12 px；内存缓冲池与电池状态使用 17 px 紧凑档避免相邻列贴连；左右列同高 stretch + `space-between`，顶部与底部对齐（Headless 断言 <1.5 px）。
4. **验证**：Headless **93**（新增 `PerformancePage_overview_hover_tips_and_statistics_sections_are_unified` 覆盖内存/磁盘/网络/电池的悬停提示文案、锚定父级、悬停可见与位于大数值右侧、两段行数与 CSS；新增 `PerformancePage_docked_statistics_share_unified_layout_across_resources` 覆盖 1024×768 下四类资源的左右分栏、顶/底对齐与数值不溢出网格）；全量 **282/282**（Domain 20、Engine 103、Windows 集成 47、UI Headless 93、Architecture 19）、Release 0 警告、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；54 张黄金截图重生成并人工查看正常宽度各资源与 1024×768 窄栏停靠；AOT `WinTask.exe` **27,360,768 字节**，SHA-256 `b8856b53f0de1572f2c741f9a9b95e75080b36113ff5094aaf71b6856c14bb8c`，`--version` 与 `--cli performance --json` 冒烟通过。

## 后续细化四（2026-12-25，按用户反馈优化分段按钮选中态并恢复逻辑小图参考线）

1. **全局分段控件选中态统一**：`.wt-seg` 轨道由 `--wt-surface` 改为 `--wt-muted`（浅色 `#eeeeef` / 暗色 `#303033`），让轨道在页面背景上可见；`.wt-seg-btn.active` 由纯白/浮起块（`--wt-elevated` + `--wt-fg`）改为与左侧选中资源卡一致的 `--wt-res-sel` 背景（浅色 `#f4f8fe` / 暗色 `#344457`）+ `--wt-primary-hover` 主色文字（浅色 `#2563eb` / 暗色 `#9dc1ff`）+ 600 字重 + `--wt-shadow-control`，非选中保持 `--wt-muted-fg`、悬停转 `--wt-fg`；高对比模式选中项使用 `--wt-fg` 文字 + 2 px `--wt-primary` 内描边。全局覆盖进程视图分段、管理页分段、性能页 `概览/详情` 与 `总体/逻辑处理器/NUMA`、历史指标分段，避免 CPU 页纯白选中块与灰底页面割裂。
2. **逻辑处理器小图恢复水平参考线**：`Charts.CoreChart` 在渐变定义之后、曲线之前恢复 25/50/75% 3 条水平参考线（`<line>` ×3，`vector-effect="non-scaling-stroke"`；暗色 `#8c8c94` opacity `0.13`，浅色 `#94a3b8` opacity `0.11`），不绘制竖线；曲线仍保留竖向渐变描边、渐变面积与缺失断线。小图重新具备 0–100% 利用率刻度参照与重点，避免无参考线时看不出曲线含义。
3. **验证**：Headless **94**（`PerformancePage_switches_cpu_modes_and_renders_memory_composition` 增加 `逻辑处理器` 选中项与分段控件 CSS 断言；新增 `PerformancePage_logical_processor_charts_draw_three_horizontal_reference_lines` 在 1240×800 软件渲染帧中采样首张核心小图背景区域，确认恰好出现 3 条水平参考线暗行）；全量 **283/283**（Domain 20、Engine 103、Windows 集成 47、UI Headless 94、Architecture 19）在 `--maximum-parallel-tests 1` 下通过（默认并行运行 Engine 诊断计时测试出现偶发 25 ms 预算抖动，单项目与串行重跑均通过，未改引擎测试）、Release 0 警告、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；54 张黄金截图重生成并人工查看浅/暗逻辑处理器网格与进程/性能页分段选中态；AOT `WinTask.exe` **27,361,792 字节**，SHA-256 `ec42a30915b0314ae1f0a0b80c1c7b888f5111de43e8249316ff3aa061d4b858`，`--version` 与 `--cli performance --json` 冒烟通过。

## 后续细化五（2026-12-25，分段选中态回归中性、移除硬件信息标题、WTM 停靠统计、无滚动自由缩放与侧栏精简）

1. **分段控件选中态再校准（修订后续细化四第 1 点）**：用户反馈蓝色主色选中态“更突出”、浅色 `--wt-res-sel` 背景仍接近亮白。新增语义 token `--wt-seg-active`（浅色 `#e6e7ea` / 暗色 `#3d3d40`），`.wt-seg` 轨道保持 `--wt-muted`，`.wt-seg-btn.active` 改为 `background: var(--wt-seg-active); color: var(--wt-fg); font-weight: 600;`——取消蓝色文字、纯白/`--wt-elevated` 亮块与投影，选中项呈中性灰胶囊；高对比模式保留 `--wt-fg` + 2 px 主色内描边。
2. **移除 `硬件信息` 小标题**：`BuildStatsCard` 不再输出 `.wt-hw-caption` 节点；动态指标与硬件字段改为 `margin-top: 14px` 间距分组（窄栏为 0，由网格 gap 分组），同步删除 `.wt-hw-caption` CSS 规则与全部资源统计卡（CPU/内存/磁盘/网络/电池/NPU）。
3. **图表下方统计全面模仿 Windows 任务管理器 CPU 页**：≤1079 px 停靠时 `.wt-stats-card` 改为透明无背景/圆角/内边距（`padding: 2px 2px 0; background: transparent; border-radius: 0`），直接铺在主面板画布；左动态网格与右硬件列 `grid-template-columns: minmax(0, 1.35fr) minmax(220px, 268px)`、`gap: 14px 28px`。动态标签 13 px/400、数值统一 22 px/400（取消 650 加粗与 24/20/17 分级；`dyn-compact` 的 17 px 仅用于内存缓冲池/电池状态等长文本）、行间距 `gap: 3px`；硬件列标签 13 px/400、数值 13.5 px/400 `--wt-fg`、行 `94px + 1fr`、`padding: 4px 0`，标签经 `::after { content: ":"; }` 显示冒号；左右块继续 stretch + `space-between` 顶/底对齐。
4. **性能页无滚动条与自由缩放**：性能页概览容器统一 `overflow: hidden`（`.wt-perf-main`、`.wt-chart-body`、`.wt-stats-card`、`.wt-res-list`、`.wt-gpu-overview`、`.wt-cores-block.expanded`），详情模式 `.wt-perf-main.is-detail` 保留内部滚动但 `scrollbar-width: none`；图表瓦片、绘图区、磁盘/电池子图（`wt-extra-chart` flex 1:1 共享高度、`.wt-subchart-host` flex 自适应）、电池快捷卡片与 GPU 三块（`flex: 2.1/1/1`）随窗口高度伸缩，GPU 统计在窄栏保持双列（`1.2fr / 210–280px`）以免堆叠过高；窄栏 `.wt-perf-overview` 改为 `flex: 1` 的 `auto / 1fr / auto / auto` 行分配且不滚动；核心网格 `auto-fit minmax(76px,1fr)` + `grid-auto-rows: minmax(0,82px)`（窄栏 8 列 `minmax(0,74px)`）、行高不足自动压缩（960×600 下 32 核仍完整可见）；窗口最小边界维持 `960×600`（`WindowOptions.MinWidth/MinHeight`，`Resizable = true`），全资源（CPU/内存/磁盘/网络/GPU/电池）在 960×600 下全部装入主面板。矮高度（≤680 px）进一步压缩内边距、行距、资源卡（56 px 高/迷你图 78×44）与统计值格式。
5. **左侧资源列表精简为关键值**：`BuildResources` 精简副标题——CPU 仅 `频率`（移除 `· N 逻辑处理器`）；内存保持 `used / total`；磁盘改为 `介质类型 · 响应 x ms`（无介质回退型号，不再被长型号截断）；网络保持 `↓ 接收 · ↑ 发送`；GPU 改为 `[软件渲染 · ]GPU N · 温度`（移除最忙引擎与专用显存）；电池仅状态（移除放电功率估算）；NPU 保持引擎名；逻辑处理器小图仍保留 3 条水平参考线。
6. **CPU 型号放大**：`.wt-perf-head-model` 由 12.5 px/500 `--wt-fg2` 调整为 15 px/500 `--wt-fg`，并支持超宽省略。
7. **验证**：Headless **97**（新增 `PerformancePage_resource_list_subtitles_keep_only_key_values` 验证 6 类资源仅展示关键文本；`PerformancePage_32_logical_processors_fit_without_scrollbars_at_min_and_default_sizes` 在 1240×800/1100×600/1024×768/960×600 下验证 32 核卡片均位于 chart body 内且不溢出；`PerformancePage_all_resources_fit_without_scrollbars_at_minimum_size` 在 960×600 下验证 CPU/内存/磁盘/网络/GPU/电池全部内容与统计卡位于主面板内；更新分段控件、无 `硬件信息` 标题与 WTM 停靠统计 CSS/几何断言）；全量 **286/286**（Domain 20、Engine 103、Windows 集成 47、UI Headless 97、Architecture 19）在 `--maximum-parallel-tests 1` 下通过、Release 0 警告、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；54 张黄金截图重生成并人工查看浅/暗 CPU、逻辑处理器、内存、磁盘、GPU 960×600、电池 960×600 与侧栏精简；AOT `WinTask.exe` **27,366,912 字节**，SHA-256 `46b2a2fe403613b7de942c84175205e3a171f88a4fd5f574f24bcc9f3442dd5c`，`--version` 与 `--cli performance --json` 冒烟通过。

## 后续细化六（2026-12-25，进程表 WTM 列表逻辑、全单元格资源色热图与逻辑核心背景编号）

1. **三个分区可折叠 + 分区汇总标题**：`ProcessViewLogic.EmitItems` 改为 `AppendSection`：分区键 `section:apps` / `section:background` / `section:windows`；`expanded = searching || collapsedGroups is null || !collapsedGroups.Contains(key)`，折叠时仅输出分区标题；`SectionHeader` 计算分区聚合指标（CPU/CPU 工具/内存/磁盘/网络/GPU 有效值求和、电源取最高档）并写入标题行 `ProcessViewRow.Row`，`ProcessViewRow.IsExpanded` 驱动展开/折叠状态；搜索时自动展开分区与分组。`ProcessTable.OnBodyPointerDown` 点击分区标题行任意位置调用 `ToggleGroupCollapsed(sectionKey)`；无 `AppModel` 时安全忽略。
2. **WTM 风格分区标题绘制**：`ProcessTablePainter` 新增 `StyleSectionName`（13.5 px SemiBold）、`DrawSectionHeader`（chevron + 标题 + 18 px 高圆角计数胶囊 `palette.Muted` + 数量文本）与 `DrawSectionMetricCell`（分区行遍历所有列，为每个热力列绘制汇总数值：正值 medium `palette.Fg`、缺失 muted，无热图底色）；无障碍标签追加 `已展开`/`已折叠`（英文 expanded/collapsed）。分区标题行不参与热图着色；分组行继续显示 `(N)`。
3. **WTM 应用分组逻辑分析（对照截图，当前实现已对齐）**：① 顶层固定分区 应用 → 后台进程 → Windows 进程；应用=拥有可见顶层窗口的进程树根及整棵进程树，后台=无窗口且非系统路径的独立/树进程，Windows=核心系统宿主与服务（名单或 System32/SysWOW64/WinSxS 路径）；② 应用组按应用身份合并（同应用多个顶层树合并、跨 exe 子进程/渲染器/辅助进程按父子链并入，可见窗口子进程留在父组），多进程显示 `(N)`、单进程无计数；③ Explorer 与系统宿主（services/svchost/conhost/RuntimeBroker 等）是边界：由其启动的非系统进程成为独立树根，系统宿主不被吞进应用组，Session 0 服务树按用户会话主程序显示标题；④ 分区内按当前列排序，分区顺序固定；搜索时自动展开并只保留匹配成员；⑤ 当前 WinTask `BuildTreeGrouping` / `IsWindowsProcess` / `Grouping.NameFor` 已实现上述口径（ADR-0032/0036/0037），本轮仅补可折叠分区、分区汇总与展示层。
4. **全单元格资源色热图**：`ProcessTablePainter` 移除“仅排序列琥珀连续渐变 + 列最大值预扫描”，改为 `HeatMap.Classify` 对每个资源单元格（CPU、CPU 工具、内存、磁盘、网络、GPU）按四档阈值逐格着色；0/缺失不着色（正值 low 起）；色系取性能页对应资源主图色：CPU/CPU 工具 `#3b82f6`、内存 `#8b5cf6`、磁盘 `#10b981`、网络 `#f59e0b`、GPU `#06b6d4`；透明度浅色 0.07/0.12/0.19/0.28、深色 0.13/0.20/0.29/0.43、高对比 +0.05（上限 0.58）；档位按原始指标值分类（内存占物理总量、磁盘 B/s、网络 Mbps），与显示模式无关；分区/分组汇总行保持无底色。
5. **逻辑处理器核心编号移作图表背景**：`BuildCoresBlock` 将编号从 `.wt-core-top` 移入 `.wt-core-chart` 内的 `.wt-core-index-layer`（flex 居中），顶部行仅保留频率与利用率；CSS `.wt-core-index` 改为 `color: var(--wt-fg2); opacity: 0.24; font-size: 34px`（窄栏 28 px、≤680 px 高 20 px）；`.wt-core-index-layer` `position:absolute; inset:0; z-index:0; pointer-events:none`，`.wt-core-chart-svg { position: relative; z-index: 1; }` 使曲线/渐变面积/3 条参考线绘制在编号之上；编号仍写入 aria-label。
6. **验证**：Engine **104**（新增 `Section_headers_aggregate_metrics_and_can_be_collapsed_independently` 验证分区汇总值、折叠 `section:apps`、独立折叠与搜索自动展开）；Headless **100**（新增 `ProcessTable_heat_cells_use_resource_color_families_and_band_intensity` 像素采样验证 CPU/内存/磁盘/网络/GPU 五列按资源色系着色且零值不着色；`ProcessPage_sections_collapse_by_click_and_keep_summary_metrics` 实际点击分区切换折叠/展开并验证汇总与 aria 标签；`PerformancePage_logical_core_cards_use_centered_background_index` 验证编号在图表内居中、位于 SVG 下方且顶部行不再包含编号；核心参考线像素测试改为采样右侧 20% 避开背景数字）；全量 **290/290**（Domain 20、Engine 104、Windows 集成 47、UI Headless 100、Architecture 19）在 `--maximum-parallel-tests 1` 下通过、Release 0 警告、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；54 张黄金截图重生成并人工查看浅/暗进程表热图与分区标题汇总、逻辑处理器背景编号（1240×800/1024×768）；AOT `WinTask.exe` **27,373,568 字节**，SHA-256 `1559f2b996cc872476fac8bead9663b4c5392b752482ab99de3c8cd6e3862ecb`，`--version` 与 `--cli performance --json` 冒烟通过。

## 后续细化七（2026-12-25，统一 GPU 式底部全宽统计布局与动态数值去粗降深）

1. **全部概览资源统一为 GPU 式底部全宽统计块**：`PerformancePage.BuildOverview` 由两栏网格（图表 + 右侧统计栏）改为单列纵向 `BuildChartHead → BuildChartBody → BuildStatsCard`；不再挂载右侧统计侧栏、统计分隔条（`.wt-perf-splitter`）与 `统计信息` 标题；`BuildHeader` 删除 `.wt-perf-head-slot`，页头为全宽单 `.wt-perf-head-main`，CPU 型号右缘与 CPU 模式分段控件外缘及统计内容右缘对齐。`BuildGpuStats` 与 `BuildStatsCard` 共用 `BuildSummaryStats(kindClass, metrics, facts)`，生成统一 DOM：`.wt-stats-card.is-{kind}` 内左侧 `.wt-stat-rows` 为 2 列动态指标网格（`.wt-stat-row`：标签 11.5 px/400 `--wt-muted-fg` + 数值 24 px/400 `--wt-fg2`；窄栏 22 px、≤680 px 高 20 px），右侧 `.wt-hw-rows` 为硬件事实列（标签 12 px/400 muted、值 12.5 px/400 `--wt-fg2` 右对齐可换行）；网格 `minmax(0,1.3fr) minmax(220px,320px)`、`gap: 14px 34px`、`align-items: start`（窄栏 `minmax(0,1fr) minmax(200px,250px)`、`gap: 12px 24px`）；透明无卡片背景、无标题、无冒号、无滚动条；GPU 页同样使用该共享统计块，不再保留独立 `.wt-gpu-stats`/`.wt-gpu-val` DOM。
2. **动态数值统一常规字重与次级前景色**：全应用动态数字统一为 `font-weight: 400` + `--wt-fg2`（语义/状态徽章保留语义色）——性能页 `.wt-sr-val`（24 px/400）、`.wt-metric-big`（30 px/400）、`.wt-gpu-chart-value`（21 px/400）、资源列表 `.wt-res-value`（13 px/400）、核心利用率 `.wt-core-util`、`.wt-numa-val`、`.wt-comp-legend-value`、`.wt-mem-bar-top text:last-child`、`.wt-engine-chip .wt-engine-val`、`.wt-quick-tile-value`、`.wt-legend-value`、`.wt-head-summary`（15 px/400 `--wt-table-head-fg`）、`.wt-engine-item-val`（400）；详情/历史/关于/状态栏的 `.wt-detail-stat-value`（15 px/400）、`.wt-kv-value`、`.wt-kpi-val`（17 px/400）、`.wt-health-value`、`.wt-about-progress-pct`、`.wt-sel-count`、`.wt-detail-stat .wt-power` 等。进程表 `ProcessTablePainter` 的 `DrawNumericCell`、`DrawSectionMetricCell`、`DrawPowerCell` 改用 `StyleBody`（400）与 `palette.Fg2`（分区汇总缺失值 `Muted2`），热图底色保留；核心背景编号 `.wt-core-index` 保留 600 但 opacity 0.24。静态层级保持克制：`.wt-perf-title` 600、CPU 型号 15 px/500 `--wt-fg2`、统计/硬件标签 400、分组/分区标题沿用 SemiBold；无意义 650 字重回落为 550–600，仅选中态、表头标题与关键操作保留 600。缘由：动态数值每秒刷新且数量多，650/600 粗体 + 主前景色会压过页面标题并破坏灰阶统一；400 + `--wt-fg2` 在浅/暗主题均保持 ≥4.5:1 可读性，与静态标题层级协调。
3. **验证**：Headless 100/100（更新 `PerformancePage_cpu_overview_uses_v18_layout_alignment_and_statistics_hierarchy`、`PerformancePage_stats_panel_width_is_resizable_and_persisted`、`PerformancePage_32_logical_processors_fit_without_scrollbars_at_min_and_default_sizes`、`PerformancePage_all_resources_fit_without_scrollbars_at_minimum_size`、`ShellPage_renders_titlebar_and_statusbar_with_real_data`；新增 `PerformancePage_cpu_and_gpu_statistics_share_layout_and_regular_dynamic_numbers` 验证 CPU/GPU 同 DOM、2 列指标、facts 顶对齐、无溢出与动态数值 400/`--wt-fg2` CSS；`PerformancePage_summary_statistics_share_unified_layout_across_resources` 验证内存/磁盘/网络/电池统计块全宽到底、两栏顶对齐与数值不溢出）；全量 **290/290**（Domain 20、Engine 104、Windows 集成 47、Headless 100、Architecture 19）串行通过、Release 0 警告、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过；54 张黄金截图重生成并人工查看浅/暗 CPU、逻辑处理器、内存、磁盘、网络、GPU 960×600、电池 960×600 与进程表分区汇总；AOT `WinTask.exe` **27,355,136 字节**，SHA-256 `a21474890b043252ce7eaf3c18774b4438224f96f0d6a468869eaccdd5ad0d8e`，`--version` 与 `--cli performance --json` 冒烟通过。
