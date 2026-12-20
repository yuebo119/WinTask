# WinTask 0.1.0 — 全功能高保真 HTML 交互原型

按 [`docs/wintask-ui-ux-spec.md`](../docs/wintask-ui-ux-spec.md)、[`docs/wintask-context-menu-spec.md`](../docs/wintask-context-menu-spec.md)、[`docs/wintask-layout-and-drag-spec.md`](../docs/wintask-layout-and-drag-spec.md) 与 2026-12-20 设计演进讨论实现的全功能桌面原型：**现代壳层 + 命令面板 + 六页签（进程/性能可用，后四页为 0.2.0/0.3.0 规划预览）+ 统一数据表 / Sheet / 对话框体系 + W-Pulse 品牌图标**。

> **性质**：纯 HTML/CSS/JS 展示原型，不是正式实现，也不是 AwAUI 组件代码。  
> 全部进程、服务、启动项、连接、历史与硬件信息均为演示用模拟数据。  
> 服务 / 启动 / 连接（0.2.0）与历史（0.3.0）在原型中作为**规划预览**完整设计；0.1.0 正式范围与全部验收仍以 `docs/wintask-task-list.md` 为准。原型预览不穷尽 0.2.0/0.3.0 任务：文件占用、删除服务/启动项、启动位置筛选、连接按应用分组/TCPv6 独立筛选、历史回放/对比/导入与诊断条交互等以任务清单为准。
> 原型功能到正式任务 ID 的追溯矩阵与可行性结论见 [`docs/wintask-implementation-readiness-audit.md`](../docs/wintask-implementation-readiness-audit.md)。

## 打开方式

直接用 Edge / Chrome 打开 [`index.html`](index.html)（无需构建、无外部依赖、可离线）。

支持的 URL 参数（便于评审与截图）：

| 参数 | 取值 | 说明 |
|---|---|---|
| `theme` | `light` / `dark` / `system` | 主题 |
| `page` | `processes` / `performance` / `services` / `startup` / `connections` / `history` | 初始页签 |
| `view` | `apps` / `tree` / `list` | 进程视图 |
| `compact` | `1` | 紧凑行高 28 px |
| `paused` | `1` | 暂停刷新 |
| `classic` | `1` | 显示经典菜单栏（默认隐藏） |
| `detail` | 进程/分组 ID，如 `c-edge-renderer`、`g-blender` | 直接打开进程详情 Sheet |
| `sheet` + `id` | `service` / `startup` / `connection` / `hardware` | 打开对应详情 Sheet，如 `?sheet=service&id=svc-spooler` |
| `resource` | `cpu` / `mem` / `disk` / `net` / `gpu` / `gpu1` / `battery` | 性能页资源（`gpu1` 为核显） |
| `cpumode` | `overall` / `logic` / `numa` | CPU 图形模式 |
| `tab` | `overview` / `detail` | 性能页二级视图（概览 / 详情） |
| `range` / `metric` | `1h` / `24h` / `7d`；`cpu` / `mem` / `disk` / `net` / `gpu` | 历史页范围与指标 |
| `palette` | `1` | 打开命令面板 |
| `settings` | `1`（可配 `cat=appearance\|startup\|components\|refresh\|permission\|language\|about`） | 打开设置 |
| `shortcuts` | `1` | 打开快捷键面板 |
| `newtask` | `1` | 打开运行新任务对话框 |
| `accent` | `blue` / `indigo` / `teal` / `rose` | 强调色 |

示例：

```text
index.html?page=history&range=7d&metric=gpu
index.html?page=services&sheet=service&id=svc-spooler
index.html?theme=dark&palette=1
index.html?detail=c-edge-renderer
index.html?classic=1
```

## 设计决策（v2 演进）

### 1. 顶部菜单栏：默认取消，改为现代应用栏 + 命令面板

- **标题栏整合**：品牌 + 命令面板入口（`Ctrl+K`）+ 主题 / 设置 / `⋯` 应用菜单 + 窗口控制。
- **所有传统菜单命令**进入 `⋯` 应用菜单（带分组、勾选/单选、快捷键提示）与命令面板；`Alt+F/O/V/H` 打开应用菜单。
- **保留“经典菜单栏”开关**（设置 → 外观，或应用菜单）：开启后显示传统“文件 / 选项 / 查看 / 帮助”菜单栏，照顾旧版肌肉记忆。
- 高频动作平铺在页面工具条与“选中操作条”，不再藏进菜单。

### 2. 右键菜单：只做数据对象的加速器，不复制整套旧菜单

原则：**右键是捷径，不是唯一入口**；不模拟 Windows 任务管理器完整右键菜单，只保留上下文高频动作。

| 对象 | 右键内容 | 其他平铺入口 |
|---|---|---|
| 进程行（含图标） | 详情、切换到窗口（无可见窗口时置灰并说明）、结束任务、结束进程树（仅分组）、重新启动（仅 Windows 资源管理器）、暂停/恢复、效率模式、设置优先级 ▸、诊断与高级 ▸（设置亲和性 0.2.0、资源值显示切换 0.2.0、分析等待链 0.3.0、创建转储文件 0.3.0）、复制 ▸、打开文件位置 | 选中操作条（结束/效率/暂停/复制/更多）、行悬停 `⋯`、快捷键 |
| 进程列头 | 升序 / 降序 / 取消排序、向左 / 向右移动、列显示…、重置列宽、恢复默认列 | 工具条“列”按钮、排序箭头、`Alt+Shift+←/→` |
| 性能图表 | 图形更改为 ▸（总体利用率 / 逻辑处理器 / NUMA 节点）、显示内核时间（0.2.0 规划，禁用）、复制当前值、复制 60 秒数据、打开资源监视器 | 卡片内分段控件、悬停 tooltip |
| 服务行 | 详情、启动/停止/重启/暂停/恢复、启动类型 ▸、转到进程（无 PID 时置灰）、复制名称、打开服务 | 工具条按钮、详情 Sheet |
| 启动项 | 详情、禁用/启用、打开文件位置、复制命令 | 工具条按钮、详情 Sheet |
| 连接行 | 详情、转到进程、断开连接、复制本地/远端地址 | 工具条按钮、详情 Sheet |
| 历史 Top 进程 | 查看进程详情、复制进程名、导出所选时段 `.wtrace`、删除该进程历史（0.3.0 规划，禁用） | 页面内跳转详情 |
| 历史事件时间线 | 复制事件、回放该时刻（0.3.0 规划，禁用） | — |
| 装饰性图标 / 标签 / 标题栏 | 不触发菜单 | — |

完整矩阵、Windows 任务管理器逐页对照与版本归属见 [`docs/wintask-context-menu-spec.md`](../docs/wintask-context-menu-spec.md)。破坏性动作统一走确认对话框；关键进程（dwm / 系统 / 系统中断）硬拒绝；受保护服务给出风险说明；不提供“搜索联机”，离线优先。

### 3. 统一现代设计语言

- **一套壳层**：44 px 标题栏 + 40 px 页签栏 + 页面工具条 + 卡片/数据表 + 32 px 状态栏；浅色/深色完整 token；强调色可切换。
- **一套表格语法**：固定行高 32/28 px、名称列冻结、选中左侧 2 px 指示条、悬停/选中/焦点一致、空状态统一。
- **一套组件**：按钮（primary / ghost / danger-soft）、segmented、徽章、开关、Sheet（448 px 非模态）、Dialog、Toast、右键菜单、命令面板。
- **人性化**：选中后工具条自动变为操作条；行悬停 `⋯` 让右键菜单可发现；`Esc` 逐层退出（先关闭 Sheet，再关闭右键/应用/列菜单，再清空搜索/取消选择）；命令面板可直达页面/操作/设置/进程；`Ctrl+K`、`Ctrl+1..6`、`F5`、`Space`、`Delete` 等快捷键完整；减少动效、状态栏可隐藏、经典菜单栏可选。

### 4. 窗口尺寸适配与拖拽（v6）

规范：[`docs/wintask-layout-and-drag-spec.md`](../docs/wintask-layout-and-drag-spec.md)

- **响应式按窗口容器宽度**（CSS `@container app`，不是屏幕分辨率）：XL ≥1280、L 1080–1279、M 960–1079（正式最小窗口）、S <960（原型/降级）；高度 ≤680 px 进入紧凑高度。
- **元素重排**：标题栏按档位隐藏原型/版本胶囊与命令入口；页签隐藏版本徽标；性能侧栏 252/224/200 px，M 档以下单列并把统计卡移到图表下方双列排布；历史页 KPI 5→3→2 列，趋势/时间线、Top/诊断建议在 L 档以下上下堆叠；≤860 px 时性能资源栏变为顶部横向资源条，详情 Sheet 变为底部抽屉（默认 72% 内容区高度）；设置导航在 S 档移到顶部横向滚动。
- **拖拽反馈**：列宽拖动（实时宽度提示、全局 `col-resize` 光标、按列夹取见表、`Esc` 取消、双击复位、键盘 `←/→` ±16/`Shift` ±48/`Home` 复位）；列头拖拽换位（6 px 阈值、幽灵标签、2 px 插入线、名称列锁定、`Esc` 取消、右键“向左/向右移动”）；Sheet 左边缘/顶部拖拽（右侧 360–640 px、底部 240 px–内容区 90%）；性能侧栏分隔线（188–360 px）。拖动期间跳过表格重绘，1 秒采样节拍不会吞掉表头。

## 页面与功能覆盖

- **进程**：应用/树/列表三视图（原型树视图为“应用分组 + 树形缩进/连线”预览；正式实现按父进程关系构建真实树，见 `0.1-011/012`）；8 列（名称、状态、CPU、内存、磁盘、网络、GPU、电源估算）+ 列头汇总 + 名称列冻结；列显示管理（可隐藏/恢复）；**列宽拖动/双击复位/键盘调整**（按列夹取：名称 200–460，其余 64–230，详见布局规范 3.2）；**列头拖拽换位**（右键左右移动、重置列宽、恢复默认列复位顺序与宽度）；热图胶囊与电源 5 档估算条；排序（点击列头 / 列头右键）、搜索与空状态、`Ctrl` 多选、`Shift` 范围选择（分组行选中代表其子进程集合）；选中操作条；行悬停 `⋯`；非模态详情 Sheet（左边缘可拖 360–640 px，资源、CPU 60 s 迷你图、路径/命令行复制、签名、线程/句柄/优先级）；结束任务确认矩阵与关键进程硬保护；效率模式、暂停/恢复、优先级（实时需确认）、运行新任务（模拟添加进程）。
- **性能（v3：增强信息深度）**：
  - 左侧 7 个资源项（可拖分隔线调整 188–360 px）：CPU、内存、磁盘 0、网络、GPU 0、GPU 1（Radeon 780M 核显）、电池；每项含迷你 sparkline、当前值与丰富副标题（频率、温度、收发、容量）；≤860 px 时变为顶部横向资源条。
  - **概览 / 详情** 二级视图（页标题旁分段控件）：
    - CPU 概览：总体 / 逻辑处理器（16 核网格）/ NUMA 两节点；详情：处理器信息（厂商、家族/型号/步进、架构、缓存、NUMA、虚拟化）、25 项指令集 chips、C1/C2/C3 空闲状态，并明确说明“CPU 温度不可用（不启用内核传感器）”。
    - 内存概览：使用量曲线 + 组合条；详情：SMBIOS 双插槽表（容量/配置速率/最高速率/Rank/位宽/电压/型号/序列号脱敏）、当前使用与平台信息，注明时序/温度需内核传感器。
    - 磁盘概览：活动时间 + 读写传输速率双图；详情：健康状态（剩余寿命/温度/可用备用空间仪表）、累计读写/通电/不安全关机/介质错误、设备信息（固件/接口/PCIe 4.0 x4/NVMe 1.4/扇区/功能 chips）、SMART 属性表（健康/温度/使用情况，支持十进制 / 十六进制切换与刷新）。
    - 网络概览：接收/发送双线图（tooltip 同时显示 Mbps 与 KB/s）；详情：适配器信息（链路速度、IPv4/IPv6、物理地址、MTU、驱动）+ 流量统计。
    - GPU 0 / GPU 1 概览：利用率曲线、引擎标签、专用/共享显存条、温度、核心/显存频率、驱动/引擎数；详情：GPU 信息 + 引擎利用率表，明确标注实测功耗需厂商 SDK（NVML/ADLX）不在依赖白名单，不伪造瓦数。
    - 电池概览：电量 + 放电功率双图（60 秒窗口）、完整统计（电量/状态/放电功率/电压/健康度/循环次数/剩余时间/当前容量/完全充电容量/设计容量/化学成分/制造商/型号/电源计划）；详情：制造商/型号/序列号/化学类型/状态/当前电量/放电功率/电压/容量/健康度/循环次数/预计剩余/设备路径。
  - 统计卡、图表 60 s 窗口、悬停 tooltip、右键（图形模式 / 复制当前值 / 复制 60 秒数据）、1/2/5 s 刷新与暂停、硬件详情 Sheet。
- **服务（0.2.0 规划预览）**：21 个模拟服务；搜索 + 状态筛选（全部/运行中/已停止/已暂停）；启动 / 停止 / 重启 / 暂停 / 恢复（按选中状态启用）；受保护服务停止风险确认；服务详情 Sheet（启动类型切换、登录身份、可执行路径、依赖服务/被依赖服务）；右键菜单；状态栏统计与“打开服务”。
- **启动（0.2.0 规划预览，v4 升级）**：20 个模拟启动项；6 列（名称、发布者、状态、启动影响、位置/作用域、命令）；**行内开关**直接禁用/启用（禁用需确认，启用即时），工具条仍支持多选批量操作；位置显示 `注册表（所有用户/当前用户）`、`启动文件夹`、`计划任务`，命令列为等宽字体；启动项详情 Sheet 显示作用域、注册表/路径、所需权限（所有用户项标注需管理员权限与按次 UAC）、命令、可执行文件；搜索 + 状态筛选；上次 BIOS 所用时间 4.8 秒；状态栏提示所有用户启动项需管理员权限。
- **连接（0.2.0 规划预览，v4 升级）**：19 条模拟 TCP/UDP、IPv4/IPv6 连接；8 列（进程、PID、协议、本地地址、本地端口、远端地址、远端端口、状态）；协议含 `v6` 标记；搜索 + 筛选（全部/TCP/UDP/监听/已建立）；断开连接（确认后移除）；“转到进程”跨页定位并选中进程；连接详情 Sheet 拆分本地/远端地址与端口（地址、流量、时长、路径）；右键菜单；状态栏显示 `监听 · 已建立 · UDP` 统计与双击提示。
- **历史（0.3.0 规划预览，v4 升级）**：1 小时 / 24 小时 / 7 天三档；5 张 KPI 卡（平均/峰值/最低 + sparkline）；可切换指标趋势图；事件时间线；Top 进程增加 **趋势 sparkline、平均 CPU 变化箭头、网络列**（无法归属时显示 `—` 并说明“标准权限下不伪造 0，通常每 5 秒记录一次、保留 7 天”）；诊断建议卡（点击跳转 GPU/内存/启动页）；导出 `.wtrace`（Toast）；深色主题适配。回放/对比/导入与诊断条完整交互按 0.3-008/0.3-011/0.3-027 在正式实现补齐（原型菜单中相应项置灰标注）。
- **命令面板（`Ctrl+K`）**：页面、操作、性能资源、设置与进程搜索（输入时匹配进程）；↑/↓ 选择、Enter 执行、Esc 关闭。
- **应用菜单（`⋯`）**：命令面板、新任务、视图/行密度/列显示、刷新间隔/暂停、主题、状态栏、经典菜单栏、减少动效、设置、快捷键、诊断日志、关于、退出。
- **设置（v4 扩展为 7 个分类）**：
  - 外观（主题/密度/强调色/状态栏/经典菜单栏/减少动效）
  - **启动与后台**：登录 Windows 时启动、默认页面（进程/性能）、关闭窗口行为（退出/保留在托盘）、后台刷新 5 秒、全局热键 `Ctrl+Alt+Esc` 开关与快捷键入口。
  - **组件**：托盘（显示图标、实时 CPU 样式、悬停卡片、右键快捷面板/菜单、关闭到托盘、从托盘打开行为、后台刷新间隔）、桌面监控/任务栏监控（标注 0.2.0+ 规划预览）、偏高/严重阈值（60/70/80%、80/90/95%）；明确“不安装常驻特权服务或驱动，按次 UAC Helper”。
  - 刷新、权限（标准权限、管理员重启、IFEO 默认关闭说明、UAC Helper 管道说明）、语言。
  - **关于**：版本与更新、**复制诊断信息（已脱敏）**、开源地址（占位）、许可证（MIT，可查看）、第三方组件声明（AwAUI/Shadcn/Tailwind/Lucide/SQLite）、日志说明、首次启动引导（分步卡片）。
- **快捷键面板 / 新任务 / 确认对话框 / Toast / 复制**：完整可用。
- **品牌图标（v5）**：原创 W-Pulse 图标系统，位于 [`assets/branding/`](../assets/branding/README.md)。标题栏、关于页与 favicon 使用圆角渐变底 + 白色 W 波形 + 绿色活性点主稿；同时生成 16–1024 px PNG、多尺寸 `wintask.ico` 与托盘单色（light/dark）资源。生成脚本可复现（`python assets/branding/generate_icons.py`）。
- **无障碍基础**：`role=grid/row/columnheader/gridcell`、`aria-selected`、`aria-sort`、`aria-modal`、`aria-checked`、`aria-label`、`:focus-visible`、对话框 `inert` 背景、`prefers-reduced-motion`。

## 与正式实现的差异（有意为之）

| 原型 | 正式实现（AwAUI） |
|---|---|
| HTML/CSS/JS + 演示数据 | AwAUI + Shadcn + Tailwind v4 + Lucide，C# 15 / .NET 11 NativeAOT |
| 原型内联颜色/图标演示 | 全部语义 token；应用图标异步加载并缓存；无硬编码颜色 |
| DOM 重渲染模拟 1 s 刷新 | SoA 快照租约 + 虚拟化 `ProcessTable` + paint-only 数值/图表 |
| 不真正执行系统操作 | 命令经策略/权限管线；UAC Helper 命名管道；IFEO 备份/回滚；更新验签 |
| 模拟服务/启动/连接/历史/硬件数据 | SCM / 注册表与启动文件夹 / GetExtendedTcpTable / SQLite WAL / PDH / ETW / D3DKMT / SMBIOS / Battery Class |
| 设置不持久化 | 原子写、版本迁移、损坏回退默认 |
| 进程树视图为应用分组缩进预览 | 正式实现按父子进程关系构建扁平化树索引/孤儿归组（0.1-011/012） |
| 托盘/热键/更新只做设置预览与 Toast | 正式实现按 0.1-018/0.1-027 注册托盘、热键、登录启动与验签更新 |
| 高对比度 / 200% DPI / 英文 UI 未覆盖 | 0.1.0 验收项，需 AwAUI 实机验证 |

## 文件结构

```text
assets/branding/          # W-Pulse 主稿 SVG、PNG 阶梯、ICO、托盘图标、预览与生成脚本
prototype/
├── index.html            # 页面壳层、SVG sprite、各页面容器
├── styles.css            # 语义 token、组件样式、数据表/历史/命令面板/响应式
├── app.js                # 模拟数据、渲染、图表、交互、实时节拍
├── README.md
└── screenshots/          # 自动截图（v2/v3/v4 已用新图标刷新；v5 菜单与图标；v6 窗口适配与拖拽）
```

## 截图（v2）

- 进程：`v2-processes-light.png`、`v2-processes-dark.png`、`v2-selection-bar.png`、`v2-row-menu.png`、`v2-columns-pop.png`、`v2-app-menu.png`、`v2-palette.png`、`v2-classic-menu.png`
- 性能：`v2-performance-light.png`、`v2-performance-dark.png`、`v2-chart-menu.png`
- 服务：`v2-services.png`、`v2-service-sheet.png`、`v2-service-sheet-live.png`
- 启动：`v2-startup.png`、`v2-startup-sheet.png`
- 连接：`v2-connections.png`、`v2-connection-sheet.png`
- 历史：`v2-history-24h.png`、`v2-history-7d-gpu.png`、`v2-history-dark.png`
- 设置：`v2-settings-classic.png`
- 性能 v3：`v3-cpu-overview.png`、`v3-cpu-detail.png`、`v3-cpu-detail-dark.png`、`v3-mem-detail.png`、`v3-disk-overview.png`、`v3-disk-detail.png`、`v3-disk-smart.png`、`v3-disk-smart-hex.png`、`v3-gpu1-overview.png`、`v3-gpu-detail.png`、`v3-net-overview.png`、`v3-net-detail.png`、`v3-battery-overview.png`、`v3-battery-detail.png`
- v4（启动/连接/历史/组件/设置/关于增强）：`v4-startup.png`、`v4-startup-detail.png`、`v4-connections.png`、`v4-connection-detail.png`、`v4-history.png`、`v4-history-7d.png`、`v4-settings-startup.png`、`v4-settings-components.png`、`v4-settings-components-bottom.png`、`v4-settings-about.png`、`v4-license.png`、`v4-guide.png`
- v5（右键菜单细化与品牌图标）：`v5-process-group-menu.png`、`v5-chart-menu.png`、`v5-about-icon.png`；图标预览见 `../assets/branding/wintask-icon-preview.png`
- v6（窗口尺寸适配与拖拽）：`v6-processes-1280.png`、`v6-processes-1024.png`、`v6-processes-960.png`、`v6-processes-720.png`、`v6-performance-1024.png`、`v6-performance-960.png`、`v6-performance-860.png`、`v6-history-960.png`、`v6-history-720.png`、`v6-col-resize.png`、`v6-col-reorder.png`、`v6-sheet-resize.png`、`v6-sheet-bottom-860.png`、`v6-sheet-bottom-resize.png`、`v6-settings-860.png`

## 验证记录

2026-12-20 使用无头 Chrome + CDP 自动验证（1600×1000）：

- **55/55 项交互断言通过**：新壳层、选择操作条、行内 `⋯` 精简右键菜单、关键进程保护、单/多选结束与确认、列显示管理、列头右键排序、搜索/空状态、运行新任务、应用菜单、经典菜单栏开关、`Ctrl+K` 命令面板搜索与执行、图表右键、服务启停/受保护确认/筛选/详情启动类型/右键、启动项禁用启用/详情、连接筛选/转到进程/断开/详情、历史 KPI/范围/指标/导出/诊断跳转、设置、主题切换。
- **18/18 项性能详情断言通过**：7 项侧栏（含 GPU 1）、概览/详情切换、CPU 处理器信息与指令集/C-State、内存插槽表、磁盘健康与 SMART 十进制/十六进制/刷新、GPU 0/1 详情与引擎表、网络双单位 tooltip 与适配器详情、电池电量/放电功率双图与详情、深色详情。
- **27/27 项全站回归通过**：进程操作、选择操作条、列管理、右键排序、命令面板、服务、启动、连接、历史、设置、主题。
- **18/18 项 v4 验证通过**：启动页 6 列/行内开关/作用域/管理员提示、连接页 8 列/端口拆分/v6/统计/详情、历史趋势与缺失说明、设置 7 分类、启动与后台/组件联动与阈值、关于诊断复制/许可证/第三方/引导。
- **14/14 项 v5 验证通过**：标题栏与 favicon 新图标加载、分组右键菜单（切换到窗口/结束进程树/诊断与高级）、后台进程“切换到窗口”置灰原因、资源管理器“重新启动”确认与 Toast、关键进程结束任务置灰、服务“转到进程”跨页定位、CPU 图表“图形更改为/显示内核时间/复制”、历史 Top 进程与时间线右键、关于页图标。
- **38/38 项 v6 验证通过**：1600/1280/1024/960/860/720 多视口排版与页面级无溢出；960 最小窗口与紧凑高度；L/M 性能单列与统计卡双列；S 档横向资源条、底部抽屉 Sheet、设置顶部导航；列宽拖动/宽度提示/夹取/Esc 取消/双击复位/键盘调整/采样节拍不打断；列头拖拽换位/名称列锁定/插入指示/右键左右移动/恢复默认；右侧 Sheet 与性能侧栏拖拽、双击复位、键盘与 aria 同步。
- 全部既有回归（55/55、18/18、27/27、18/18、14/14）在 v6 改动后复跑通过；控制台错误 0、未捕获异常 0。

## 原创性与设计原则

- 本原型的界面布局、文案、图标、交互脚本与视觉样式均为 WinTask 原创；不使用第三方产品的代码、图标、截图或文案资产。
- 设计取舍以 WinTask 自身约束为准：默认标准权限、无常驻服务/驱动、按次 UAC Helper、零遥测、默认离线；需要内核传感器或厂商 SDK 的指标显示“不可用/—”并说明原因，不伪造读数。
- 更小视口、200% DPI、高对比度、Narrator/NVDA、英文 UI 仍待正式 AwAUI 实现验证。

## 未包含（后续/正式实现）

- 真实进程/服务/启动/连接/历史采集与权限校验、UAC Helper、IFEO、更新验签（设置中的更新/引导/第三方声明为界面预览，对应 0.1-019/0.1-027）。
- 托盘、全局热键 `Ctrl+Alt+Esc`、登录启动、迷你模式、窗口操作/拾取、真实系统窗口拖动/贴靠（由 AwAUI/系统窗口实现，原型只展示设置项/不注册真实托盘或热键）、WCT/句柄/模块视图、CLI/JSON/MCP、历史回放/对比/导入、诊断条完整交互。
- 高对比度主题、200% DPI 实机、Narrator/NVDA 全路径、en-US 界面。
- 0.2.0/0.3.0 任务清单中的文件占用、服务/启动项删除、启动位置筛选、连接按应用分组/TCPv6 独立筛选等未在原型中完整演示，均以任务清单为准。
