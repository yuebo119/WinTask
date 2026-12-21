# ADR-0011：渲染与内存基线优化（本地样式、渲染缓存预算、软件回退与按需采集）

- 状态：已接受（2026-12-21，随 ADR-0008 方案 A / ADR-0010 专项实施；进一步低分配采样与空闲内存收缩见 ADR-0013）
- 日期：2026-12-21
- 关联：ADR-0004、ADR-0008、ADR-0009、ADR-0010、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`

## 背景

ADR-0008 与 ADR-0010 实施过程中，自绘 `ProcessTable` 与列式 SoA 已把 1000 行跳转滚动 P95 降至 12.29 ms、UI tick P95 降至 2.97–3.76 ms，但空闲工作集仍在 110–111 MB（`--software`）或 138.1 MB（默认 D3D11），高于 G-01 的 ≤80 MB（目标 60 MB）。本机用最小 AwAUI + `ShellStyles` AOT 窗口做对照诊断，窗口基线已约 80.5 MB（同机含第三方输入法 TSF 注入，本地诊断、非仓库基线），说明工作集问题同时来自 AwAUI 进程/渲染基线与 WinTask 自身的常驻加载项。需要在不修改 AwAUI 源码、不弱化任何门禁的前提下，移除可避免的常驻成本，并保留可解释的测量口径。

## 决策

### 1. 生产不加载完整生成版 Shadcn/Tailwind 样式表

- `ShellPage` 不再调用 `UseShadcnTheme()` / `ShadcnTheme.SetDark/SetBaseColor/SetAccentColor`，不加载 AwAUI.Shadcn 模块初始化时携带的完整生成 CSS；WinTask 的所有视觉样式由 `ShellStyles.Css`（本地 token + 组件规则）提供。
- 保留 `AwAUI.UI.AppTheme.Use("shadcn")` 与根节点 `data-aw-theme`、`data-aw-base="zinc"`、`data-aw-accent` 语义属性，兼容 AwAUI 内置组件的主题语义；不删除 `AwAUI.Shadcn` 包引用，以免引入额外的包管理/类型依赖变更。
- 生产 AOT 产物中不再包含 `shadcn.css` / `tailwindcss` 样式内容；这是 ADR-0005/0007/0009 依赖基线下的运行时加载决策，不修改 AwAUI 源码。

### 2. 渲染缓存预算、软件回退与无 Mica 背景

- 组合根统一配置 `UseRenderCacheOptions` 上限：glyph 2 MB、raster image 4 MB、GPU resource 16 MB、GPU image 8 MB、GPU layer 8 MB，避免默认无限/过大缓存随运行时间增长。
- 软件渲染回退（`--software` 或 `AWAUI_RENDERER=software`）使用 `SoftwareRenderBackend { RasterThreads = 1, UseNativeGlyphRasterization = false }`：单光栅线程与受控字形缓存降低软件路径常驻内存；默认窗口仍使用 D3D11 后端，不改变正常桌面路径。
- 窗口 `WindowBackdrop` 设为 `None`（不使用 Win11 Mica backdrop 层）。这是 0.1.0 性能门禁优先下的明确视觉取舍：去掉 Mica 合成层与相关资源，保证深/浅色主题仍由本地 token 完整渲染；如后续版本重评门禁，可单独评估恢复 Mica。
- 采样快照池容量从默认值收敛为 `PoolCapacity = 4`，保留双缓冲视图与租约语义，减少常驻快照缓冲。
- 启动探针（`--probe-output`）扩展输出 UI tick 平均/最小/最大、GC 前后工作集/私有字节/存活堆、线程数、后端名、合成层计数与渲染缓存字节，用于后续门禁复测与回归定位；诊断只在显式探针参数下写本地文件，不改变产品遥测策略（仍为零遥测）。

### 3. 按需采集：硬件延迟、电池快讯路径、直接 PE 图标

- 启动时不再预热硬件概览；`HardwareService` 改在进入性能页（或显式打开硬件详情/需要硬件字段的页面构建）时触发后台采集，硬件缺失时页面先展示已有快照与骨架。
- 采样节拍中的电池源改走 `BatteryProbe.ReadQuick`（仅 `GetSystemPowerStatus`，不枚举设备/SMART/SetupAPI）；完整电池硬件信息仍在按需硬件采集时由 `BatteryProbe.Read` 读取。性能页用 `MergeBattery` 将实时电池指标与硬件缓存合并，避免每秒/每 5 秒做重 IOCTL。
- 进程图标改用 `PrivateExtractIconsW` 从目标 PE 资源直接取 48 px 图标（回退 `ExtractIconExW`），移除 `SHGetFileInfoW`/`SHGetImageList`/`ImageList_GetIcon` 与 Shell 扩展栈加载；保留 `GetIconInfo`/`GetDIBits` 解码、预乘还原、按路径有界缓存与异步 worker。
- UI tick 指标按性能测量规则排除首个热身样本（`ShellPage` 首次 `Build` 不计入 `UiTickMs`），与「预热 1 次 + 正式样本」规则一致；不改变 4 ms 门禁阈值。

## 影响

- 改动文件：`src/WinTask.UI/ShellPage.cs`、`src/WinTask.UI/ShellStyles.cs`、`src/WinTask.UI/PerformancePage.cs`、`src/WinTask.UI/PerformanceHistory.cs`、`src/WinTask.Desktop/Program.cs`、`src/WinTask.Desktop/DesktopBootstrap.cs`、`src/WinTask.Windows/WindowsProcessIconSource.cs`、`src/WinTask.Windows/BatteryProbe.cs`、`src/WinTask.Windows/Interop/NativeMethods.cs`、`src/WinTask.Windows/Interop/InteropStructs.cs`、相关测试与探针；AOT 锁文件同步包含 NativeAOT 运行库条目。
- 组合效果（同机实测，Win10 22H2 19045 / 150% DPI / 32 逻辑处理器 / 非管理员）：
  - 进程加载模块数约 109 → 86；NativeAOT 单文件 17,858,560 → 17,767,936 字节（-90,624 字节，16.94 MiB）；
  - `--software` 窗口工作集约 120–125 MB → **108.6–111.2 MB**（两轮各 5 次；私有 77.9–80.1 MB）；UI tick P95 11–17 ms → **2.84–3.76 ms**；
  - 默认 D3D11 后端空闲工作集 **138.1 MB**（私有 133.7 MB），高于软件路径，说明 D3D11 驱动/资源基线在本机是更大变量；
  - 空闲工作集仍 **未达 ≤80 MB**；`BatteryProbe.ReadQuick` 减少每拍 IOCTL 与启动硬件预热减少首屏工作，但这些收益不等同于门禁达标。
- 视觉/交互影响：移除 Mica 背景与完整 Shadcn 样式加载后，主题由本地 token 完整接管，黄金截图 23 张已重新生成并通过 `--check` / `--check-english`；README 与验证文档记录该差异。
- 未改变：不修改 AwAUI 源码；不引入新运行时依赖；分层与 AOT 约束不变；G-01 阈值不变；0.1.0 因工作集门禁未通过而保持未发布。

## 备选与取舍

- **仅靠 `GCHeapHardLimit` 硬压堆**：实测 `DOTNET_GCHeapHardLimit=32MB` 仅小幅下降且增加 OOM 风险，未作为产品方案。
- **默认强制软件渲染**：软件路径工作集更低，但会牺牲正常桌面 GPU 合成性能与清晰的 GPU 后端验证路径；保留 D3D11 默认，仅作为显式回退/诊断选项。
- **重新启用 Mica / 完整 Shadcn 样式**：视觉收益有限但会增加常驻层/样式内存，在 G-01 达标前不采用；后续可在干净基准机上重新评估。
- **保留 Shell 图标栈**：功能可用但会加载 Shell 扩展、缓存更多模块并增加首屏工作；直接 PE 图标已通过真实窗口与集成测试验证，未保留 Shell 路径。
