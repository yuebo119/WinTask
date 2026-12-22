# Changelog

本文件记录 WinTask 的重要变更。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本遵循项目规则：

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。

## [Unreleased]

## [0.2.0] - 2026-12-22（实现完成，GitHub Release 待单独授权发布）

### Added

- **采样与列表体验对齐 Windows 任务管理器**：前台采样增加 **0.5 秒**选项（设置/应用菜单/经典菜单/工具条循环切换，重启保留）；进程内存统一以 **MB 1 位小数 + 千位分隔**显示（如 `1,546.2 MB`）；应用视图改为“应用 / 后台进程 / Windows 进程”分区，多进程应用折叠显示 `(N)` 与合计、单进程应用平铺、后台/Windows 进程不再按 exe 合并，搜索自动展开匹配分组；支持列表字母/数字键 type-ahead 定位选中（连续输入前缀、重复字母循环、自动滚动到可见区）。
- **移除覆盖搜索框的选中操作条**：工具栏与搜索框始终可见；多选批量动作进入 Win11 风格右键菜单（结束任务/效率模式/暂停恢复/优先级/复制/取消选择），状态栏保留已选数量；进程右键菜单重构为无标题头圆角分组菜单，新增“窗口操作”子菜单与高级操作入口。
- **服务页（0.2.0）**：SCM 服务枚举（名称/PID/状态/启动类型/保护/描述/组/登录身份/路径/依赖与被依赖），10 s 自动/手动刷新，搜索与状态筛选，启动/停止/重启/暂停/恢复（受保护服务风险确认、权限不足引导管理员重启），启动类型修改，删除服务（二次确认、受保护/自身硬拒绝），转到进程，svchost 详情显示承载服务，复制名称/信息/详情。
- **启动项页（0.2.0）**：HKCU/HKLM Run（32/64 位视图）、用户/所有用户启动文件夹（内置 `.lnk` 解析）、应用包启动任务、非 Microsoft 计划任务（登录/开机触发器）枚举；6 列展示、状态/位置筛选、行内开关与批量启用/禁用（禁用确认）、删除（注册表值/移到回收站/计划任务；应用包仅禁用）、失效项标注、发布者/签名本地读取、详情 Sheet；启动影响显示“未评估”。
- **连接页（0.2.0）**：IP Helper 枚举 IPv4/IPv6 TCP/UDP 端点并按 PID 归属，8 列 + `v6` 标记，2 s 自动/手动刷新，搜索与协议/状态筛选，隐藏系统连接开关，列表/按应用分组（分组与折叠持久化），断开 IPv4 TCP（确认 + `SetTcpEntry`，IPv6/UDP 置灰说明），转到进程/结束进程/详情 Sheet（流量/时长不可得显示 `—` 与原因），复制地址/连接信息。
- **文件占用查询（0.2.0）**：进程页拖入文件/文件夹、工具条/应用菜单/命令面板入口；Restart Manager 优先、批量失败二分隔离；`--file-handle-scan` 单文件 exe 辅助子模式做句柄扫描兜底（按卷序列号+文件 ID 匹配硬链接/目录后代、过滤非磁盘对象、15 s 超时终止、流式部分结果）；结果支持转到进程/结束进程/复制与明确的部分/超时/不可查提示。
- **完整进程表（0.2.0）**：列扩展至 29 列；列选择对话框（分类/搜索/全选/清空/自动宽度/恢复默认/上下移动）；资源值实际值/百分比切换；列显示/顺序/宽度持久化且旧设置中新列默认隐藏；表头 6 px 阈值拖拽换位（幽灵标签/2 px 插入线/Esc 取消/抑制误排序）、右键左右移动/重置列宽/自动宽度、`Alt+Shift+←/→`；双击列宽分隔条自适应；详情 Sheet 可拖拽 360–640 px（≤860 px 底部抽屉 40–90%），补全详情字段、窗口列表与操作、高级设置入口与复制详情。
- **窗口操作与拾取（0.2.0）**：任务栏窗口枚举/置前/还原/最小化/最大化/关闭（句柄+PID+创建时间校验，关闭确认）；原生置顶十字准星窗口拾取并定位进程。
- **高级进程操作与内核时间（0.2.0）**：CPU 亲和性、I/O 优先级、内存优先级、CPU 集设置对话框（`ProcessKey` 校验、受保护进程置灰、权限不足提示）与右键快捷子菜单；CPU 总利用率图叠加内核时间并持久化，性能图表右键可切换。
- **桌面/任务栏监控设置与阈值（0.2.0）**：设置开关持久化；托盘活性点按偏高/严重阈值着色（不改变进程表热图）。
- **管理页键盘定位与应用图标（0.2.0 收尾）**：服务、启动、连接列表统一支持字母/数字 type-ahead（前缀累积、重复字母循环、1 s 窗口、跳过不可见行、自动滚动到可见区）与 `↑/↓/PageUp/PageDown/Home/End` 导航；服务按 `ImagePath`、启动项按 `TargetPath`/命令、连接按 `OwnerKey`/`ProcessPath` 解析真实应用图标（`ProcessIconCache.GetOrRequestByPath` 合成稳定键、按路径共享位图），无法解析时回退字母字形；新增 `ManagementIconPath` 纯逻辑提取可执行路径。
- **性能页侧栏与图表（0.2.0 收尾）**：资源列表加宽至默认 340 px（L 304 / M 276，可拖 256–460 px）并加高卡片（迷你图 100×58、名称/当前值在上、副标题换行允许）；每张资源卡可整卡拖动调整顺序（6 px 阈值、插入位置高亮、`Alt+↑/↓` 键盘替代），按稳定资源 id 持久化到 `PerformanceSettings.ResourceOrder`，选中跟随被拖资源；GPU 资源卡直接显示显卡型号；图表改用浅深自适应中性网格、动态上限取整（网络/磁盘/放电功率）与最新点双环标记。
- **性能电池页重设计（0.2.0 收尾）**：移除与整体不协调的大号电池图形，改为与其它资源一致的主图卡：0–100% 剩余电量趋势图 + 4 枚紧凑指标卡（预计剩余时间/放电功率（估算）/健康度/循环次数）+ 放电功率趋势图（估算，60 秒窗口）；右侧统计卡保留完整字段。
- **右键菜单精简与自动避让（0.2.0 收尾）**：`ContextMenuView` 布局后测量并自动向下/向上、向左/右翻转，仅允许纵向滚动、禁止横向滚动，长标签换行；移除菜单内全部 0.3.0 占位项与重复子项（进程菜单精简为 详情/切换到窗口/结束任务/结束进程树/重新启动资源管理器/暂停恢复/效率模式/设置优先级…/窗口操作…/高级操作…/复制/打开文件位置；优先级、窗口操作、服务启动类型改为紧凑二级菜单；服务/启动/连接仅显示当前可用动作；性能图表移除重复的图形模式分组）。
- **选中行样式统一（0.2.0 收尾）**：管理页表格修正为 `--wt-sel` 背景 + 2.5 px 主色左侧指示条（与自绘进程表 palette 同值），高对比度追加 2 px 主色外框；性能资源卡选中、命令面板选中项与设置导航选中项统一使用同一 token/指示条。
- **管理员重启修复（0.2.0 收尾）**：点击“以管理员身份重启”先保存设置并触发系统 UAC；新实例带 `--elevated-restart` 启动并等待旧实例释放单实例互斥锁后接管（保留单实例保护），旧实例仅在新进程成功创建后退出；取消 UAC 时继续运行并提示“已取消管理员权限请求”。
- **视觉与体验重设计（0.2.0 收尾第二轮）**：修复夜间模式列表滚动条仍为纯白——全局统一 6 px overlay 细滚动条并设置 `scrollbar-color: var(--wt-scroll-thumb) transparent`（浅色 `rgba(23,28,38,0.24)`、深色 `rgba(255,255,255,0.22)`）；重写浅/深色主题为分层灰底（浅色 `chrome #e7eaf0 / bg #eef0f4 / muted #e8ebf0 / card #fbfcfd / surface #f3f5f8 / elevated #ffffff`；深色 `chrome #0b0d11 / bg #111419 / muted #151920 / card #191d25 / surface #222731 / elevated #1e232c`），标题栏/菜单栏/标签栏/状态栏统一 `--wt-chrome`；主卡片/按钮/输入框/内嵌小卡/状态徽章去边框改背景层次与阴影，仅浮层保留低对比边框，表格行使用极淡 `--wt-line`；全局字体栈改为 `"Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif`，字号统一整数 px + `-webkit-font-smoothing: subpixel-antialiased`，新增 `TextEngineFactory` 显式字体族并恢复软件渲染原生字形栅格化以适配 ClearType；进程表行图标加大至 24 px（紧凑 22 px）、列表/详情 24/40 px、Lucide 图标整体 +2；按 CPU/内存/磁盘/网络/GPU 排序时仅对排序列绘制整格琥珀渐变（非分区行最大值归一化、`t = ratio^0.78`；浅色 `rgba(245,166,35,18..200)`、深色 `8..56`、高对比 `20..110`），未排序列只显示数值文本；新增 `processes-sorted-memory-1240x800.png` 黄金截图。
- **依赖与文档**：AwAUI 0.3.3 → **0.3.6**（ADR-0022）；新增 0.2.0 架构 ADR-0023；任务清单/指标/UIUX/右键菜单/布局/测试计划/README/第三方声明与 SBOM 同步；黄金截图新增服务右键菜单与按内存排序渐变并更新至 41 张；`scripts/soak.ps1`。

### Changed

- 0.2.0 版本号（`AppRuntime.Version`/CLI `--version`/发布脚本默认值/第三方声明）；NativeAOT 单文件发布验证通过。
- `dotnet test`：137 项测试通过（Domain 15、Engine/Storage 49、UI Headless 40、Windows 集成 33；新增管理页 type-ahead/图标、性能资源拖动排序、电池重设计、右键菜单翻转、设置 ResourceOrder 往返、滚动条主题与暗色像素渲染测试等）。
- 黄金截图 41/41 逐像素一致；`--check-english` 通过；性能探针排序 P95 1.18 ms、平滑 2.10 ms、跳转 11.00 ms（预算内）；NativeAOT `WinTask.exe` 20,548,608 字节（19.60 MiB）。

### Notes

- 0.2.0 功能实现完成但未执行 GitHub Release 发布/签名（需单独授权与外部 EV 证书）。
- 新增 `scripts/soak.ps1` 并完成 6.4 s 冒烟；完整 72 h soak 需长时运行，未在本次会话完成；VM 矩阵按 ADR-0014 不做。

## [0.1.0] - 2026-12-22

### Added（本地验证见 `docs/wintask-0.1.0-verification.md`；含 2026-12-22 重发）

- 0.1.0 重发（2026-12-22，ADR-0020/0021）：以最新主分支代码重新构建并发布 0.1.0；Release 顶层仅发布 `WinTask.exe`（NativeAOT 单文件）与 `SHA256SUMS.txt`（1 条校验和）；0.1.0 包含新的关于页设计、GitHub Releases 更新流程与单文件发布模型；自动化 109/109 测试、29 张黄金截图、AOT 单文件 17,745,920 字节。
- 关于页重设计（2026-12-22，ADR-0021）：专业化分区卡片（品牌/版本/发布通道/权限/版权、GitHub Releases 更新、项目与支持、法律与声明、诊断与日志）；GitHub 仓库地址与 Release/文档链接可直接点击跳转；完整版权声明、MIT 许可证与第三方组件许可（MIT/ISC 全文）弹窗、隐私与安全声明（默认离线/零遥测/仅手动检查更新访问 GitHub Releases）；更新卡片显示检查状态、版本/大小/发布说明摘要、下载进度、未签名确认与“重启并更新”。
- GitHub Releases 手动更新流程（2026-12-22，ADR-0020）：`WindowsUpdateCoordinator` 固定官方仓库 `yuebo119/WinTask`，请求 `releases/latest` 并校验 HTTPS/仓库/资产 URL；仅接受正式稳定版本且拒绝降级；要求 `WinTask.exe` 与 `SHA256SUMS.txt` 资产并解析 SHA-256、与 GitHub 资产 `digest`（如有）交叉校验；下载限定 256 MB、校验大小/PE 头/SHA-256/Authenticode（已签名须有效，未签名标记并需用户确认）；更新器由当前 exe 的临时副本运行，等待旧进程退出后替换 `WinTask.exe` 并保留 `.old` 备份，启动失败自动回滚；移除旧 manifest 更新通道配置与 `scripts/update-channel.ps1`；新增 4 项集成测试与 Headless 更新流程测试（总计 109 项）。

- 工程脚手架：`WinTask.slnx`、6 个 `src` 项目、5 个 `tests` 项目、`global.json`、`Directory.Build.props`、`Directory.Packages.props`、全部 `packages.lock.json`、`.github/workflows/ci.yml`。
- Phase 0 验证（AwAUI 0.3.0-preview.1 预览版）：Shadcn/Tailwind/Markup 最小壳与 Headless 测试；虚拟化 `ProcessTable`（1000 行仅实现 28–33 行）；NativeAOT 冒烟 `WinTask.AotSmoke.exe`（7.35 MiB）与 Desktop `WinTask.exe`（12.0 MiB）发布/启动；性能探针 `WinTask.Performance`；记录见 `docs/wintask-phase0-verification.md`。
- 协作规则：`AGENTS.md` §3.1 任务进行中的自动提交规则（用户 2026-12-20 授权；推送/发布仍需单独授权）。
- 规划文档：架构设计 v2.4、任务清单 v1.4、技术方案 v1.2、AwAUI + .NET 11 技术方案 v1.2、UI/UX 规范 v1.1、右键菜单规范 v1.0、窗口适配与拖拽规范 v1.0、指标口径规格 v1.1、测试与性能验证计划 v1.1、安全与权限/IPC 设计 v1.1、实现就绪审计报告 v1.0、ADR 0001–0004。
- 全功能高保真 HTML 原型（v6）：现代壳层、命令面板、六页签（后四为 0.2.0/0.3.0 规划预览）、性能概览/详情、服务/启动/连接/历史预览、设置 7 分类、响应式窗口、列宽/列换位/Sheet/侧栏拖拽、右键菜单矩阵、W-Pulse 品牌图标。
- 品牌资产：`assets/branding/`（SVG 主稿、构建必需 PNG/ICO/托盘资源与生成脚本；其余尺寸与预览图由 `.gitignore` 排除，按需本地生成）。
- 仓库基础文件：README、MIT LICENSE、CONTRIBUTING、SECURITY、docs 索引、issue/PR 模板、`.editorconfig`、`.gitattributes`、`AGENTS.md`。
- 0.1.0 收口（2026-12-22，ADR-0015）：**原生托盘宿主 `WindowsTrayIcon`**——自建隐藏宿主窗口 + `Shell_NotifyIconW` 托盘图标 + 原生右键菜单 + GDI 双缓冲悬停卡片（显示 CPU/内存/进程数，跟随深浅主题与 DPI，悬停显示/移出隐藏，`WM_TASKBARCREATED` 重建）；修复 AwAUI `TrayIcon` 无悬停事件/自定义弹窗限制（G-02/0.1-018）；**Win11 Mica 恢复**（`OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)` 使用 `WindowBackdrop.Mica`，Win10 保持纯色回退；0.1-002）；**ETW 网络源改用专用实时会话 `WinTask-Network` + `Microsoft-Windows-Kernel-Network` 提供程序**（不再依赖共享 NT Kernel Logger；修正 `PROCESS_TRACE_MODE_EVENT_RECORD=0x10000000`、事件分类 10/42 发送、11/43 接收、属性填充与残留会话清理）；**网络适配器硬件优先排序修复**（物理在虚拟之前）；**更新通道配置注入**（`UpdateChannelConfig` 读取可选嵌入 `WinTask.Windows.UpdateChannel.json`，`-p:WinTaskUpdateChannelConfig` 发布时注入；`scripts/update-channel.ps1` 生成 ECDSA P-256 密钥/配置/签名清单）；**发布脚本增强**（`release.ps1 -Publish/-UpdateChannelConfig/-SigningCertThumbprint/-TimestampServer/-NsisPath`、Authenticode 签名校验、NSIS 实编、顶层发布资产与 `SHA256SUMS.txt`；NSIS 64 位注册表视图/全用户快捷方式/RELEASE-NOTES/版本资源）；新增 `tests/WinTask.ElevationProbe`、`scripts/measure-cold-start.ps1`；发布说明 `docs/release-notes-0.1.0.md`。
- 界面交互修复（2026-12-22，ADR-0016）：主窗口改用 `WindowDecorations.ExtendClientArea` + `Resizable=true`，标题栏根 `data-window-region="caption"`、窗口按钮 `minimize/maximize/close` 命中区，恢复系统原生标题栏拖动、双击最大化/还原、系统菜单、边缘/四角缩放与 Snap Layouts 命中；`ShellPage` 订阅 `Window.StateChanged`，最大化时图标由单方框切换为重叠窗口 `WtIcons.Restore` 并同步“最大化/还原”aria 与提示；标题栏入口改为独立“命令面板”按钮（Command 图标 + Ctrl K），进程页搜索框成为唯一搜索输入；性能页新增左侧资源列表分隔条（188–360 px，默认 XL 252/L 224/M 200，`PerformanceSettings.SidebarWidth` 持久化，双击/Home/Enter 复位），统计栏分隔条补齐双击复位并统一键盘步长 ±16/48 px；`ShellPage` 复用 `ProcessPage`/`PerformancePage` 实例使拖动状态跨每秒快照刷新存活；响应式断点对齐原型（≤1079 概览单列+工具栏换行、≤860 横向资源条）；新增 `WtIcons.Command/Restore` 与英文翻译，重新生成 23 张黄金截图。
- 0.1.0 收口验证（2026-12-22）：Release 构建 0 警告、格式通过、**106/106 测试**（Domain 15、Engine/Storage 41、UI Headless 23、Windows 集成 27）、NativeAOT 单文件 `WinTask.exe` **17,875,456 字节（17.05 MiB）**、AotSmoke、23/23 黄金截图 `--check` 与 `--check-english`；性能：排序 P95 1.16 ms、平滑 2.39 ms、跳转 12.20 ms；**冷启动（清文件缓存 + 中完整性直启，1 预热 + 5 次）软件 P95 118.06 ms / D3D11 P95 125.86 ms**（≤400 ms）、热启动 P95 75.2 ms（≤150 ms）、UI tick P95 3.22–3.48 ms（≤4 ms）；管理员端到端：UAC Helper 提权结束目标进程、IFEO 启用→接管 taskmgr→恢复、ETW 管理员采集流量均通过；真实窗口验证窗口缩放/双击最大化/还原图标、托盘悬停卡片、性能页双分隔条长拖动、UIA（20 行/8 表头/Ctrl+K/中文文本输入）、Narrator 进程启动；NSIS 安装包实编（本机静默安装/运行/卸载冒烟通过）；SBOM 36 组件、校验和验证通过、自签证书验证签名流程 Valid。按 ADR-0014 跳过工作集/72 h soak/VM 测试；EV 证书与生产更新 URL/公钥待外部资源。
- 发布前界面修复（2026-12-22，ADR-0017）：主窗口改回无边框 `WindowDecorations.None`（`WS_POPUP`）+ `Resizable=true`，结构上消除用户反馈的顶部原生黑色标题栏；标题栏空白区应用内调用 `BeginDragMove`、450 ms 内二次按下切换最大化，8 个透明边缘/四角命中层调用 `BeginDragResize`，窗口按钮保留 `minimize/maximize/close` 命中区与 Snap Layouts 语义；标题栏“命令面板”按钮绝对居中（204/176/148 px）；性能页资源行改为左侧 68×38 迷你面积图（新增 `Charts.MiniChart`，固定量程/缺失断线/网络双系列）+ 右侧完整名称/当前值/副标题；图表/电池/核心/概览块改 `flex: 1 0 auto` 禁止压缩、≤1079 px 单列概览 `flex: none` + 统计卡按内容高度（整页主区滚动），图表头/图例/快捷瓦片允许换行，960×600 GPU/电池/CPU 页无重叠裁切；进程排序修复：`AppModel` 悬停状态改为单 `_hoveredKey` + `ClearRowHover()`，仅排序/搜索/视图/折叠条件未变时冻结，显式列头排序始终生效；`ProcessTable` 记录实际 `_hoverKey` 并处理行 key 变化；验证：**107/107 测试**（UI Headless 24）、NativeAOT `WinTask.exe` **17,883,648 字节（17.06 MiB）**、26/26 黄金截图（新增 CPU/GPU/电池 960×600）`--check` 与 `--check-english`、真实窗口拖动/各边与角缩放/双击最大化/还原/最小化/关闭/命令面板居中/悬停后排序/960×600 GPU 与电池页全部通过。
- 图标优化（2026-12-22）：W-Pulse 品牌图标改为 Windows 11 风格扁平化设计——圆角方形蓝色底（Azure `#3B8EF5` → Cobalt `#2563EB` 轻微同色系渐变）+ 纯白 W 波形（92/1024 等宽圆头描边）+ 右上角扁平翡翠绿 `#34D399` 活性点，移除高光、斜纹、内描边、投影、多色紫渐变与活性点外圈；NSIS 安装器/卸载器通过 `Icon`/`UninstallIcon` 使用新 `wintask.ico`（`release.ps1` 传入绝对路径）；重新生成全部 PNG/ICO/预览图与 26 张黄金截图；NativeAOT `WinTask.exe` **17,799,168 字节（16.97 MiB）**，107/107 测试、`--check`、`--check-english`、格式与 Release 构建通过；发布包重新构建。
- 依赖升级（2026-12-21，ADR-0012）：AwAUI 家族 `0.3.0` → `0.3.1` → **`0.3.3`**（最终锁定最新可用 NuGet 版本）；过程中 0.3.2 未上 NuGet、0.3.3 初次检查仅部分子包可下载；待 0.3.3 全部子包发布后，因 NuGet 客户端 HTTP 缓存中的旧 `index.json` 仍报 `NU1102`，使用 `dotnet restore WinTask.slnx --force-evaluate --no-cache` 成功还原并同步 6 个锁文件。0.3.1 含只读文本选区/高亮、`Popup` 锚点修复、Win32 `BeginDragMove/BeginDragResize` 物理屏幕坐标修复；0.3.2 含无反射 `@inject`/`[Inject]` DI、组件观察者/服务提供者优化（本项目保留显式组合根，不采用 DI 重构）；0.3.3 含 Android FrameClock 修复与 `UIRoot` 跨线程 dispatch 加固；无破坏性变更，无业务代码改动。
- 内存二次优化（2026-12-21，ADR-0013）：**低分配采样**——`PdhGpuSource` 改用可复用原生 scratch + UTF-16 span 无分配实例名解析/常量引擎类型/复用字典，单次读取分配从约 1.2–1.5 MB 降至约 5–8 KB；`NativeProcessSnapshotSource` 精确数组两遍构建、持久化进程/CPU/频率缓冲、PID 名称缓存、可见 PID 集合复用，稳态分配约 61–65 KB/采样；`DiskMetricsSource`/`PdhUtil` 复用 PDH 缓冲并缓存磁盘拓扑 5 秒；**空闲内存收缩**——启动后约 2 s 与失活/最小化后（仅非活动）执行 `Host.TrimMemory(aggressive:true)` + 紧凑激进 GC（约 13.7 ms），csproj 声明 `System.GC.ConserveMemory=5`/`RetainVM=false`；`StoragePaths` 优先 `LOCALAPPDATA` 环境变量；文本/图标/视图缓存上限收敛（文本 256、整形 1024、图标 96/128/1024、视图 512）；`PerformanceMeters` 新增 UI/表构建/表绘制/刷新/采样分域分配计数与探针输出。
- 架构专项（2026-12-21，ADR-0010）：**列式 SoA 快照与视图**——新增 `ProcessColumns`/`ProcessRowView`/`ProcessRowCollection`，快照直接写列缓冲，`ProcessViewLogic`/`SelectionLogic`/`Protection`/`CommandPolicy` 列式路径，UI 双缓冲列视图刷新边界零 `ProcessRow[]` 分配（命令/详情/菜单边界单行物化）；**自绘 `ProcessTable`**——DOM 表头 + 原生滚动容器 + 视口 `DrawingSurface` 绘制可见行 + 64 槽语义镜像，`ProcessTablePainter` 提供热图/状态/电源条/真实图标绘制与文本缓存（本轮由 512 收敛为 256）；滚动/悬停只 `InvalidatePaint` 不重建元素树。
- 性能页过滤与统计栏拖拽（2026-12-21）：过滤 WAN Miniport 等伪网络适配器（保留可用虚拟适配器并标注“虚拟”）、隐藏 `Microsoft Basic Render Driver` 等软件 GPU（优先真实硬件，无硬件不回退伪造）；右侧统计栏支持鼠标拖动/键盘 `←/→/Shift/Home/Enter`/双击复位（230–420 px，默认 294，`PerformanceSettings.StatsWidth` 持久化），窄屏单列堆叠并隐藏分隔条。
- 渲染/内存基线优化（2026-12-21，ADR-0011）：生产不加载完整生成版 Shadcn/Tailwind 样式表（保留根节点语义属性，本地 `ShellStyles` 提供样式）；渲染缓存预算（glyph 2 MB / raster 4 MB / GPU 16/8/8 MB）；软件回退单光栅线程与受控字形缓存；`WindowBackdrop.None`；快照池容量 4；硬件采集改为进入性能页按需触发；电池采样走 `GetSystemPowerStatus` 快讯路径、完整电池信息按需读取；进程图标改 `PrivateExtractIconsW` 直接读 48 px PE 资源（回退 `ExtractIconExW`，移除 Shell 图标栈）；UI tick 探针排除首个热身样本并扩展 GC/层/缓存诊断。
- 领域/指标：`ProcessKey`/`MetricValue` 状态语义、`SnapshotPool`+`SnapshotLease` 引用计数租约、CPU 标准口径与旧 TM `CPU Utility` 近似、电源 5 档估算、热图档位、单位/N/A 格式化、保护名单、命令/策略/设置/硬件模型。
- Engine：`SamplingCoordinator`（1 s/5 s、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、失败保留旧快照）、`SnapshotStore`、`ProcessMetricsTracker`、Apps/Tree/List 视图、列宽/列序/选择/汇总、`CommandPolicy`/`CommandDispatcher`、`ProcessMetadataService`、`HardwareService`、`PerformanceMeters`。
- Storage：`settings.json` 源生成 JSON、原子写、1 MB 上限、schema 迁移、损坏隔离回退；脱敏滚动日志（10 MB×3）。
- Windows 适配器：NT 快照/系统 CPU 每核与 NUMA/内存提交缓存池/周期时间（`GetPerformanceInfo` 5 秒缓存满足快照 P95 ≤10 ms）；DXGI + PDH GPU/NPU；磁盘性能/NVMe 健康；IP Helper 网络；电池 IOCTL；SMBIOS/CPUID/硬件概览；按需元数据；进程动作（结束/树/优先级/效率/暂停恢复/切到窗口/打开位置/运行新任务/重启资源管理器；权限不足返回 `NeedsElevation`）；ETW 网络（无权限诚实降级）；UAC Helper 命名管道+SDDL+多因素校验+白名单+nonce（白名单命令遇 `NeedsElevation` 自动按次提权重试）；IFEO 安全策略；单实例；更新清单 ECDSA P-256/SHA-256 验签/哈希/Authenticode（`--updater` 应用前复核）/回滚。
- UI/Desktop（原型 v6 对齐）：`WtIcons`/`Charts` 引入与原型同源的 Lucide 风格 SVG 图标与轻量面积/迷你趋势图；浅/深色 token 对齐原型（window-bg/panel/panel-2/border/subtle/hover/selected/heat 浅黄→橙→红/成功/警告/危险）；标题栏图标与 44 px 窗口按钮、六页签图标+下划线激活态、状态栏 `panel-2` + 实时/权限/源健康点；进程页三段化工具栏（图标/搜索框/Ctrl F/列/运行新任务/暂停/间隔）、应用色块图标（稳定配色）、状态圆点/徽章、热图紧凑胶囊、CSS 多背景渐变 5 档电源条（无逐行 SVG）、表头汇总+排序箭头、悬停/选中态、默认 8 列（`CPU Utility` 可选列默认隐藏）、Overscan 1（实例化 25–27 行）、448 px 详情 Sheet 重构（应用图标头部/操作条/2 列资源卡/60 s CPU 面积图/身份与详细信息卡）；性能页重构（资源卡片侧栏、标题行内概览/详情分段、SVG 面积图与坐标轴、CPU 总体 8 列逻辑核网格/逻辑处理器 4 列展开/NUMA 卡、内存构成条、磁盘吞吐双图、GPU 引擎与显存条、电池图形化电量+快捷瓦片+放电功率、单张统计信息卡、硬件后台预热）；设置对话框标题/图标导航/描述/分段选择/开关/底部完成；命令面板搜索图标/分组/条目图标/底部键盘提示；托盘（浅深主题图标/菜单开关/从托盘打开切进程页）、热键/登录启动、窗口激活/最小化驱动前台 1 s/后台 5 s 采样、批量优先级菜单与批量效率确认、子模式（`--elevated-helper`/`--launcher`/`--cli`/`--updater`）、响应式容器查询（1600/1280/1024/960/860/720 Headless 断言）与高对比/深色回退。
- 原型对齐补强：进程表数值/状态/电源单元格扁平化为单节点网格项（行元素约 13 个，跳转帧样式节点 591→377，layout 均值 34→25–28 ms，跳转 P95 59–63→55.8–58.4 ms）；托盘悬停提示每 1 s 刷新实时 CPU/内存/进程摘要（`TrayStatusText` + 单测，受 `TrayShowCpu`/`TrayHoverCard` 控制）；`tests/WinTask.GoldenShots` 使用真实 `DefaultTextEngine` + `SoftwareRenderBackend` 离屏生成 23 张确定性黄金截图至 `docs/screenshots/`（浅/深/高对比/200% DPI/960–1600/中文长文本/详情/硬件/性能/设置/命令面板）；性能探针新增跳转帧阶段均值（layout/paint/样式元素/段落/命令）。
- 依赖升级（2026-12-21）：AwAUI 家族 `0.3.0-preview.2` → **0.3.0 正式版**（ADR-0009；相对 preview.2 仅 DevTools `PendingRoot` 修复、`ItemsRepeater` 多列回归测试与发布流程修复，无本项目 API 变更）；同步锁定全部 `packages.lock.json`。
- 进程图标：新增 `IProcessIconSource` 与 `WindowsProcessIconSource`（现由 `PrivateExtractIconsW` 直接读取 48 px PE 图标资源，回退 `ExtractIconExW`，HICON→RGBA 含预乘/掩码处理，按路径有界缓存）；`ProcessIconCache` 后台单 worker 异步解析、按 `ProcessKey` 去重/负缓存、按路径共享位图，仅可见行请求，队列清空后单次 `IconRevision` 刷新；应用分组复用首成员图标，详情 Sheet 显示 34px 图标，无图标/受保护进程回退彩色首字母字形（现代显示，不伪造、不阻塞热路径）。
- 0.1.0 收敛补强：中英文界面切换（`Loc` 节点级翻译 + 685 条翻译表嵌入资源 + `--check-english` 自动扫描，Headless 含切换用例）；托盘实时 CPU 环形仪表图标（`TrayIconRenderer` 像素单测）；`GoldenShots --check` 自动像素比对（0 容差/可调阈值）；`tests/WinTask.StartupProbe` 启动/UI tick 探针与 `PerformanceMeters.UiTickMs` 接入；`scripts/release.ps1`、`generate-sbom.ps1`、`checksums.ps1` 与 `packaging/wintask.nsi`（便携 ZIP/SBOM/许可清单/SHA-256；NSIS 未实编）；ADR-0008 记录 G-01 评估与待决策项。
- 验证（2026-12-21 内存二次优化与 AwAUI 0.3.3 后）：Release 构建 0 警告、格式通过、**100/100 测试**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 实机集成 23，含 4 项 GPU 实例名解析测试）；NativeAOT 单文件 `WinTask.exe` **17,799,168 字节（16.97 MiB）**；排序 P95 **1.08–1.25 ms**；Headless 平滑滚动 P95 **2.26–2.96 ms**、跳转滚动 P95 **11.43–12.52 ms**（最大 11.99–12.91 ms）、实例化/绘制 24–25 行；StartupProbe（`--software` AOT，AwAUI 0.3.3 两轮各 5 次，刷新未暂停）热启动窗口就绪平均 **83.25–85.10 ms** / P95 **102.61–107.50 ms**、UI tick P95 **2.92–3.95 ms**、工作集 **93.7–99.5 MB**（稳定轮次 96.3–99.5 MB）/ 私有 65.3–68.1 MB；活动窗口轮询软件 2 s 94.2 → 5 s 95.5 → 8 s 96.8 MB（12 s 探针 99.5 MB / 私有 68.5 MB）；默认 D3D11 活动窗口 2 s 117.6 → 5 s 119.3 → 8 s 121.3 MB（12 s 探针 125.4 MB / 私有 119.3 MB）；GC 存活 9.4–9.6 MB、空闲收缩约 13.7–16.3 ms；黄金截图 23/23 逐像素一致、`--check-english` 通过；真实窗口验证 150% DPI 下真实应用图标、列表/图标正常刷新、性能页 7 资源、统计栏分隔条拖动 294→354 px 并持久化。
- 已知缺口（2026-12-21 基线；2026-12-22 收口状态见上方条目）：空闲工作集未达 ≤80 MB（软件 93.7–99.5 MB、D3D11 117.6–125.4 MB），按 ADR-0014 在 0.1.0 跳过并保留数据；真正冷启动、管理员端到端（UAC/IFEO/ETW）、托盘悬停卡片、NSIS 实编与安装卸载、UIA/中文文本/Narrator 启动已于 2026-12-22 补齐；剩余外部项为 EV 证书签名、生产更新 URL/公钥、干净 VM/实机 200% DPI/IME 组合/Narrator 实读，以及 72 h soak（移至 0.2.0）。

### Changed

- 单文件发布模型（2026-12-22，ADR-0020）：GitHub Release 顶层仅发布 NativeAOT 单文件 `WinTask.exe` 与 `SHA256SUMS.txt`（1 条校验和）；不再发布 NSIS 安装包与便携 ZIP；移除 `packaging/wintask.nsi`；CycloneDX SBOM（36 组件）与第三方许可声明归档为 CI 构建产物（`artifacts/release/sbom/`）；`release.ps1` 显式注入 `-p:Version` 以保证文件/产品版本与发布版本一致；0.1.0 重发以最新主分支构建的 `WinTask.exe` 替换 Release 资产并刷新 `SHA256SUMS.txt` 与 Release 正文。
- 关于页与本地化：新增/更新全部关于页与更新状态中英文文案，`--check-english` 通过；新增 `about-update-1240x800.png` 黄金截图（29 张）。
- 文档体验（2026-12-22）：中英文 README 重新精简设计——减少表格和术语堆叠，改为“它能帮你做什么 / 用起来顺手的细节 / 现在能做什么 / 下载与运行 / 质量与验证”的清晰叙事；源码构建折叠展示；保留核心截图、验证要点、文档入口与中文版 QQ 群二维码（英文版不含）。
- 关于页与法律文档（2026-12-22）：关于页重设计为专业化卡片布局（保持标准设置弹窗尺寸，内容区使用独立可见滚动条并支持滚轮/拖动/点击轨道滚动；品牌/版本/发布通道/权限/版权、检查更新/复制脱敏诊断信息/退出、GitHub 与文档入口、QQ 交流群、许可证、第三方组件、日志目录）；将 `LICENSE` 与根目录 `THIRD-PARTY-NOTICES.md` 嵌入 UI 资源，离线弹窗展示完整 MIT 许可证、第三方组件清单与 MIT/ISC 许可文本并支持复制全文；`generate-sbom.ps1` 同步输出含许可全文的第三方声明；新增 `about-1240x800.png` 与 `about-third-party-1240x800.png` 黄金截图，测试 108/108、黄金截图 28/28。
- 界面与文档打磨（2026-12-22）：托盘图标与应用/安装器图标统一为同一 W-Pulse 图形（移除独立单色托盘标记；实时 CPU 改为活性点绿/琥珀/红分档，保留百分比提示）；README 中英文同步重设计，截图统一使用 1240×800 等比例双栏排版并设置 `width="49%"` 防变形；图标原始底稿恢复跟踪（SVG、1024 底稿、预览板、ICO、256/128、统一托盘 32 px），其余实验尺寸继续忽略。
- 仓库内容治理（2026-12-22）：将 `docs/wintask-ultimate-analysis.md` 纳入版本管理并重写为脱敏产品分析（对齐 C# 15 / .NET 11 NativeAOT + AwAUI 架构与 0.1.0 范围）；清理文档、界面文案与原型演示数据中的第三方项目名称、外部来源与本机路径；非必要品牌生成 PNG（图标尺寸阶梯、托盘尺寸阶梯、预览图）改为忽略并由 `.gitignore` 排除；保留 README 截图与 26 张黄金截图基线、交付必需图标与中文 README 群二维码。
- 依赖升级（2026-12-21）：AwAUI 家族 `0.3.0-preview.1` → **0.3.0-preview.2**（ADR-0007；新增首帧前宿主配置、软件渲染 clip-path 遮罩跨帧复用、`OnDoubleClick`/IME 组合/剪贴板/选区事件等；不改变 Windows 托盘 `TrayIcon`、虚拟化与 GC 能力）；复验 88/88 测试、格式通过、AOT 16.93 MiB、平滑滚动 P95 11.58–12.86 ms、跳转 55.34–57.71 ms、黄金截图 23 张与升级前 SHA-256 全部一致；风险：预览版 API 仍可能调整，升级须重跑验证。
- 依赖升级（2026-12-20）：AwAUI 家族升级并锁定到最新预览版 **0.3.0-preview.1**（ADR-0005；风险：预览 API 仍可能变动，升级须重跑构建/测试/AOT/性能复验）；`WinTask.Desktop` 改用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 入口组合，启动迁移到零配置 `AwAppBuilder` + `UseShadcnTheme()` + `Application.CreateMainView()/ConfigureMainWindow()`。
- 测试栈迁移（2026-12-20）：三个测试项目从 xUnit + Microsoft.NET.Test.Sdk 迁移到 **TUnit 1.95.9** + Microsoft.Testing.Platform（ADR-0006）；移除 `xunit`、`xunit.runner.visualstudio`、`Microsoft.NET.Test.Sdk`，测试改用 `[Test]` 与 `await Assert.That(...)` 流式断言，保持全部 15 个用例与同等断言判据；`global.json` 启用 `test.runner = Microsoft.Testing.Platform`，CI 使用 `dotnet test --solution WinTask.slnx`。
- 依赖升级复验：Release 构建 0 警告 / 0 错误、15/15 测试（TUnit/MTP）、格式检查、漏洞审计通过；AOT 冒烟与 Desktop NativeAOT 发布/启动通过；性能探针复测（排序 P95 0.99 ms、平滑滚动 P95 5.31 ms、跳转滚动 P95 28.57 ms、Desktop 工作集 98.7 MB）。
- 构建修复（2026-12-22）：修复 AOT 发布把 `Microsoft.DotNet.ILCompiler` 与 RID 节点写入 `packages.lock.json`、导致 `dotnet restore --locked-mode` 报 NU1004 的问题；修复后锁定还原、Release 构建、108 项测试与 28 张黄金截图复验通过。

### Notes

- 0.1.0 正式发布（2026-12-22）：按 ADR-0014 用户决定跳过空闲工作集门禁（实测约 95.6–95.9 MB）与 72 h soak、不做 VM 测试；正式发布包未做 EV 代码签名、未注入生产更新通道（“检查更新”不联网，Windows 可能提示未知发布者）；其余本地验证与发布交付见 `docs/wintask-0.1.0-verification.md`。
- 产品与工程分析文档 `docs/wintask-ultimate-analysis.md` 已纳入版本管理（v2.0 已去除第三方项目与外部来源描述）。
- 原型/CDP 断言是设计验证，不替代 AwAUI.Headless/产品测试。
- 历史 Phase 0 缺口记录：Desktop 工作集 98.7 MB、远距跳转滚动 P95 28.57 ms、GPU 渲染路径/冷启动未测；后续由 0.1.0 各轮实现与验证记录替代，详见 `docs/wintask-0.1.0-verification.md`。
