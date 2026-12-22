# WinTask 0.2.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-22 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；AwAUI **0.3.6**（ADR-0022）；TUnit 1.95.9（ADR-0006）；标准权限会话 |
| 结论 | **0.2.0 功能与收尾改进已全部实现并通过本地自动化验证**；AwAUI 升级到 0.3.6；服务/启动/连接/文件占用/完整进程表/窗口操作/高级进程操作/详情 Sheet/监控阈值/任务管理器式内存与分组折叠/0.5 s 采样/字母键定位/Win11 风格右键菜单，以及三轮收尾改进（管理员重启修复、管理页 type-ahead 与真实应用图标、性能侧栏加宽/整卡拖动排序/GPU 型号/图表优化、电池页重设计、右键菜单精简与自动翻转、所有列表选中行统一样式；视觉重设计：高级暗色与分层灰底、去边框、整数像素字体与 ClearType、加大图标、统一细滚动条、排序热力列整列渐变；交互细节：更利落的资源卡拖动与紧凑卡片、固定文字侧栏宽度、统一更小圆角与克制窗口外圆角、标题栏命令图标与提示、标签/表头提示与悬停高亮、全部性能图表竖线悬停值、列宽拖动竖线、标题栏单击/双击防误触；配色校准：参考 同类任务管理器 中性灰白与暖色热图，去除浅色背景/行线的蓝调并柔化蓝色选中与主色）均已完成。0.2.0 已于 2026-12-23 未签名正式发布（ADR-0024）；EV 代码签名与完整 72 h soak 未执行，72 h soak 作为未验证项记录，VM 矩阵按 ADR-0014 不做。 |

---

## 1. 构建与质量门禁

| 项目 | 结果 | 判定 |
|---|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 | 通过 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过（修复新增文件空白格式后） | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **144/144 通过**（Domain 15、Engine/Storage 51、UI Headless 45、Windows 集成 33）；0 失败、0 跳过 | 通过 |
| `dotnet list WinTask.slnx package --vulnerable --include-transitive --no-restore` | 全部项目未发现已知漏洞 | 通过 |
| NativeAOT `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -p:Version=0.2.0` | 成功；`WinTask.exe` **20,579,328 字节（19.63 MiB）** | 通过 |
| `WinTask.exe --version` | `WinTask 0.2.0` | 通过 |
| `WinTask.exe --file-handle-scan <temp file>` | 退出码 0（辅助子模式可运行） | 通过 |
| GoldenShots `--check docs/screenshots` | **42/42 逐像素一致**（0 容差；含服务右键菜单自动翻转、按内存排序渐变与内存图表悬停截图） | 通过 |
| GoldenShots `--check-english` | 通过（新增覆盖服务/启动/连接右键菜单与选中状态汇总） | 通过 |
| `WinTask.Performance`（1000 行，30 次） | 排序 P95 **1.34 ms**（≤100）；平滑滚动 P95 **2.28 ms**；远距跳转 P95 **10.83 ms**（≤16.7）；实例化 24/25 行；末行可达 | 通过 |
| `scripts/soak.ps1` 短时冒烟 | 6.4 s 完成；启动预热期工作集 71.6→139.7 MB、私有 79.5→128.4 MB、句柄 508→929（启动阶段增长，不构成泄漏结论） | 冒烟通过；完整 72 h 未执行 |

## 2. 功能验证

### 2.1 用户本轮要求

- **0.5 s 采样**：`RefreshSettings.ForegroundIntervalSeconds` 支持 0.5/1/2/5；采样调度改为毫秒精度（`IntervalMilliseconds`）；设置/应用菜单/经典菜单/工具条循环与状态栏显示均支持 0.5 秒；设置持久化测试通过。
- **Windows 任务管理器对齐**：进程内存改用 Private Working Set 并以 MB 1 位小数 + 千位分隔显示；应用视图按“应用 / 后台进程 / Windows 进程”分区，多进程应用折叠、单进程应用平铺、搜索自动展开匹配分组、分组内存求和；分组状态取主进程状态；纯逻辑与 Headless 测试覆盖。
- **字母键定位**：`SelectionLogic.FindTypeAheadRow` + ShellPage type-ahead（前缀累积、重复字母循环、1 s 窗口、跳过分区行、自动滚动到可见区）；纯逻辑与 Headless 测试覆盖。
- **移除选中操作条**：工具栏/搜索框始终可见；多选批量动作进入 Win11 风格右键菜单；进程右键菜单无标题头、圆角分组、窗口操作/高级操作子菜单；Headless 验证选择后搜索框仍存在。
- **AwAUI 0.3.6**：依赖、锁文件、构建、128 测试、黄金截图、英文扫描与 AOT 发布全部通过（ADR-0022）。

### 2.2 0.2.0 页面与适配器

- **服务**：SCM 枚举/启动/停止/重启/暂停/恢复/启动类型/删除（受保护与自身硬拒绝、二次确认）；10 s 刷新；搜索/状态筛选；详情 Sheet 依赖与被依赖；svchost 承载服务；复制服务名称/信息/详情。Windows 集成测试验证本机服务枚举；Headless 用假存储验证加载/筛选/确认/操作/详情。
- **启动项**：HKCU/HKLM Run（32/64 位）、用户/所有用户启动文件夹（`.lnk` 解析）、应用包启动任务、非 Microsoft 计划任务；6 列/位置与状态筛选/行内开关/批量启停/删除（应用包仅禁用）/失效与管理员标注/发布者与签名/详情 Sheet；Windows 集成测试验证枚举不抛错；Headless 验证开关确认、删除二次确认与应用包拒绝删除。
- **连接**：TCP/UDP IPv4/IPv6 端点枚举与 PID 归属（集成测试以本机回环监听端口验证解码与归属）；2 s 刷新；搜索/协议与状态筛选/隐藏系统连接；列表与按应用分组（分组/折叠持久化）；IPv4 TCP 断开（`SetTcpEntry` + 确认，IPv6/UDP 拒绝并说明）；转到进程/结束进程/详情 Sheet（流量/时长 `—` 与原因）；复制。Headless 验证筛选、分组、断开确认与跳转进程。
- **文件占用**：Restart Manager（`RmRegisterResources`/`RmGetList`）+ 批量失败二分隔离；`--file-handle-scan` 辅助进程按卷序列号+文件 ID 扫描并过滤非磁盘对象（避免命名管道等阻塞），15 s 超时终止与流式部分结果；对话框支持拖放/选择文件/文件夹/递归/进度/结果操作/复制；集成测试验证存在/不存在路径；AOT 子模式退出码 0；Headless 验证结果展示与转到进程。
- **完整进程表**：29 列选择对话框（分类/搜索/全选/清空/自动宽度/恢复默认/上下移动）；资源值百分比/实际值；列显示/顺序/宽度与资源模式持久化（旧配置新列默认隐藏）；表头 6 px 拖拽换位/幽灵标签/2 px 插入线/Esc 取消/抑制误排序；右键左右移动/重置列宽/自动宽度；`Alt+Shift+←/→`；双击分隔条自适应；详情 Sheet 可拖拽 360–640 px / 窄屏底部抽屉 40–90%（持久化、双击/键盘/aria），详情字段完整、窗口列表与操作、svchost 承载服务、复制详情。
- **窗口与高级操作**：任务栏窗口枚举/操作前句柄+PID+创建时间校验；关闭确认；置顶准星覆盖层拾取窗口定位进程；CPU 亲和性/I/O 优先级/内存优先级/CPU 集（`ProcessKey` 校验、受保护置灰、权限提示）；CPU 内核时间叠加与持久化；设置组件桌面/任务栏监控开关与托盘阈值着色。

### 2.3 0.2.0 收尾改进（本轮用户要求）

- **管理员重启修复**：`DesktopBootstrap.RestartElevatedAsync` 先保存设置，再以 `Verb=runas` 和 `--elevated-restart` 启动新实例，仅在新进程成功创建后关闭旧实例；取消 UAC（Win32 1223）映射为 OperationCanceledException 并提示“已取消管理员权限请求”，旧实例继续运行。`Program.Main` 在 `--elevated-restart` 下等待旧实例释放单实例互斥锁后接管（100 × 50 ms 重试），成功后继续持有单实例守卫，避免重启后失去单实例保护。
- **管理页 type-ahead 与键盘导航**：`SelectionLogic.FindTypeAheadIndex` + `ShellPage.HandleManagementTypeAhead` 为服务/启动/连接列表实现前缀累积、重复字母循环、1 s 窗口、按可见行匹配；`MoveManagementSelection` 支持 `↑/↓/PageUp/PageDown/Home/End`；页面通过 `ScrollController.ScrollIntoView` 自动滚动到选中行；Headless 注入真实 `RawKeyEvent` 验证三页选中与滚动状态。
- **服务/启动/连接真实应用图标**：新增 `ManagementIconPath` 从服务 `ImagePath`、启动项 `TargetPath`/命令提取可执行路径；`ProcessIconCache.GetOrRequestByPath` 用稳定字符串键合成非空 `ProcessKey` 并复用按路径共享位图；服务/启动/连接列表行与详情 Sheet 使用 `UiKit.ProcessIcon`，无图标源/解析失败时回退字母字形；Headless 用 `StubIconSource` 验证异步图标加载。
- **性能侧栏与图表**：默认侧栏加宽至 340 px（L 304 / M 276，范围 256–460 px），卡片加高至 100×58 迷你图并允许名称/副标题换行；每张资源卡支持整卡拖动排序（6 px 阈值、插入位置高亮、`Alt+↑/↓` 键盘替代），顺序写入 `PerformanceSettings.ResourceOrder` 并持久化，选中资源跟随移动；Headless 通过真实指针事件验证拖动换序与选中保持；GPU 资源卡显示显卡型号；图表改为浅深自适应中性网格、网络/磁盘/放电功率动态上限取整、最新点双环标记。
- **电池页重设计**：移除大号电池图形，改为 0–100% 剩余电量趋势主图 + 4 枚紧凑指标卡（预计剩余时间/放电功率（估算）/健康度/循环次数）+ 放电功率趋势图（估算），右侧统计卡保留完整字段；Headless 断言新结构与无旧电池图形，黄金截图覆盖 1240×800 与 960×600。
- **右键菜单精简与自动翻转**：新增 `ContextMenuView` 在布局后测量并避让窗口边缘（下方/右侧空间不足时向上/向左翻转），菜单仅允许纵向滚动、禁止横向滚动、长标签换行；移除 0.3.0 占位项与重复分组，优先级/窗口操作/服务启动类型改为紧凑二级菜单，服务/启动/连接仅显示当前适用动作；Headless 验证右下角菜单翻转后仍在 1240×800 窗口内且不渲染行内原因文本。
- **选中行样式统一**：修正管理页表格使用未定义的 `--wt-selected` 问题，统一为 `--wt-sel` 背景 + 2.5 px 主色左侧指示条；高对比度追加 2 px 主色外框；性能资源卡选中、命令面板选中项与设置导航选中项采用同一 token/指示条；进程表自绘 palette 与 CSS token 同值。
- **测试与文档（第一轮收尾）**：新增 Engine 测试（扁平列表 type-ahead、图标路径解析、设置存储 ResourceOrder 往返）与 Headless 测试（GPU 型号/资源排序持久化、电池页重设计、右键菜单翻转、管理页按键 type-ahead/图标、资源卡真实指针拖动）；该轮结束时测试总数 135、黄金截图 40 张（新增服务右键菜单翻转），`--check-english` 覆盖新增菜单/汇总文案；第二轮视觉重设计后为 137 项测试、41 张黄金截图（见 §2.4）。

### 2.4 视觉与体验重设计（0.2.0 收尾第二轮）

- **暗色滚动条修复**：根因是 AwAUI 滚动条颜色来自 CSS `scrollbar-color`（不是 `::-webkit-scrollbar`），未设置时回退默认浅色 `(241,241,241)`/`(193,193,193)`；统一 `.wt-pt-scroll`/`.wt-mt-scroll`/性能/Sheet/设置/菜单/命令面板/对话框/关于页规则为 `scrollbar-width: thin` + `scrollbar-color: var(--wt-scroll-thumb) transparent`，浅色 `rgba(23,28,38,0.24)`、深色 `rgba(255,255,255,0.22)`；新增 Headless ComputedStyle 断言与暗色像素级测试（滚动后截取离屏帧，确认滑块通道值 50–180 而非纯白）。
- **高级暗色与分层灰底**：重写浅/深色 token——浅色 `chrome #e7eaf0 / bg #eef0f4 / muted #e8ebf0 / card #fbfcfd / surface #f3f5f8 / elevated #ffffff`，深色 `chrome #0b0d11 / bg #111419 / muted #151920 / card #191d25 / surface #222731 / elevated #1e232c`；标题栏/菜单栏/标签栏/状态栏统一 `--wt-chrome`，内容区与卡片通过不同灰阶层级区分；同步进程表自绘 palette。
- **去边框与层次**：主卡片、按钮、输入框、搜索框、分段控件、内嵌小卡、状态徽章默认移除边框，改用背景/阴影；仅菜单、对话框、设置、Sheet 等浮层保留低对比边框；表格行/键值行/统计行改用极淡 `--wt-line`；高对比模式保留 2 px 边框选择器。
- **字体与 ClearType**：全局字体栈改为 `"Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI", "Microsoft YaHei", sans-serif`，字号统一为整数 px（12.5→13、11.5→12、10.5→11、9.5→10、13.5→14、14.5→15），全局 `-webkit-font-smoothing: subpixel-antialiased`；新增 `TextEngineFactory` 用显式默认字体族创建 `DefaultTextEngine` 并接入 `Program`/`GoldenShots`；恢复软件渲染原生字形栅格化（`UseNativeGlyphRasterization` 默认开启，仅保留 `RasterThreads=1`）。
- **图标加大**：进程表行图标 24 px（紧凑 22 px），列表/详情 `UiKit.ProcessIcon` 24/40 px，CSS `.wt-app-icon`/`.wt-app-glyph` 24/40 px；Lucide 图标整体 +2（默认 16、按钮 16、图标按钮 18，搜索/暂停/列/刷新/文件夹/排序箭头等同步上调）。
- **排序热力列整列渐变**：`ProcessTablePainter` 读取当前排序键，仅对排序的 CPU/内存/磁盘/网络/GPU 列绘制整格琥珀渐变（非分区行最大值归一化、`t = ratio^0.78`、浅色 `rgba(245,166,35,18..200)`、深色 `8..56`、高对比 `20..110`）；未排序列只绘制数值文本，移除旧 4 档彩色胶囊；新增 `processes-sorted-memory-1240x800.png` 黄金截图。
- **测试与文档**：Headless 新增滚动条主题/像素测试（39→40）；单实例集成测试改用独立互斥锁名避免运行中的 WinTask 干扰；黄金截图 40→41；同步 `docs/screenshots/README.md`、UI/UX v1.8、指标 §1.4、布局 §2.4/§3.1、任务清单 0.2-060、CHANGELOG 与本文档；验证结果：137/137 测试、41/41 黄金截图、`--check-english`、格式检查、性能探针、NativeAOT 20,548,608 字节均通过。

### 2.5 交互与细节优化（0.2.0 收尾第三轮）

- **性能资源卡更利落、更紧凑**：资源卡内边距 11/12 → 9/10 px、卡片最小高度 84 → 68 px、迷你图 100×58 → 88×50 px、间距 12 → 10 px；拖动阈值 6 → 3 px，按下时缓存所有卡片矩形，拖动开始后源卡跟随指针（`SetStyleOverride("transform", translateY)` + 抬升背景/阴影/层级），指针捕获绑定到卡片本身，松开时提交顺序并清理全部覆盖；保留插入位置 2 px 主色线；Headless 拖动测试改为 4 px 起始移动验证。
- **侧栏宽度拖动固定文字**：`.wt-res-text` 固定 196 px 宽、卡片最小宽度 312 px、名称固定宽度换行且副标题单行省略；侧栏在 256–460 px 拖动时文字不再缩放/重排，窄于卡片最小宽度时由 `overflow-x:hidden` 裁切（右侧主区背景覆盖/截断文字，效果见用户参考图），主区提升 `z-index`；Headless 断言最小宽度下文字宽度仍为 196 px、卡片右缘超出侧栏并被裁切。
- **统一更小圆角与窗口外圆角**：全局 CSS 圆角映射下调（12→8、14→10、10→7、9→6、8→6、7→5、6→4、5→4、4→3、16→11；999 px 胶囊/圆形保留）；进程表自绘图标与状态徽章圆角 6→4 px；`WindowOptions.CornerPreference = WindowCornerPreference.RoundSmall`（Win11 DWM 小圆角），新增 `WindowsWindowCorners` 在 Win10 上通过 `SetWindowSubclass` 监听 `WM_SIZE`/`WM_DPICHANGED`，以 DPI 感知的 6 px 逻辑圆角 `SetWindowRgn` 同步窗口区域（最大化时清除）；本机 Win10 22H2 实际启动新 AOT 窗口观察到外角圆角正常。
- **标题栏命令入口改图标 + 悬停提示**：移除居中长条 `.wt-cmd-trigger`，在标题栏右侧图标组（主题按钮左侧）增加命令面板图标按钮（`Ctrl+K` 提示、打开态高亮），并删除对应响应式宽度规则；新增 CSS-only `.wt-tip` 提示（挂于 `UiKit.IconButton`、窗口按钮与标签页，`display:none` → 悬停/键盘焦点显示），含 `title` 属性回退；标签页悬停提示显示快捷键 `进程 (Ctrl+1)`…`历史 (Ctrl+6)`；英文表补全相关条目。
- **性能图表悬停竖线与实际值**：新增 `ChartAreaView` 组件（SVG 曲线 + 透明 `DrawingSurface` overlay），overlay 的 `OnPointerMove` 仅更新悬停索引并 `InvalidatePaint`（零重建、零 State 写入），绘制竖线、各系列数据点、圆角提示框（时间 `{n} 秒前/现在` + 每系列色点/标签/实际格式化值，内存显示实际 GB、网络/磁盘/功率显示对应单位，多系列同时显示）；接入主图表（CPU/内存/磁盘/网络/GPU/电池）、CPU NUMA 卡片、磁盘传输/电池放电功率子图；修复 `.wt-chart-host` flex-basis 导致图表宽度溢出为 620 px 的布局问题（改为 `flex:1 1 0; width:0`），overlay 尺寸与宿主严格一致；新增 `performance-memory-hover-1240x800.png` 黄金截图验证 17 秒前 7.1 GB 竖线/浮层；Headless 断言悬停前后像素差异。
- **进程表表头悬停与列宽拖动竖线**：`.wt-pt-head-cell:hover`（含冻结名称列）使用新 `--wt-head-hover` token 高亮；表头进入显示 `wt-head-tip` 完整列标题浮层（PID 显示“进程 ID”），离开/按下/拖动时隐藏，位置由当前单元格矩形计算；列宽拖动时新增 `wt-col-resize-guide` 全高 1 px 主色竖线（考虑名称冻结与横向滚动偏移，随宽度实时移动，松开/取消隐藏）；Headless 断言悬停产生像素差异、提示 `display:block`、拖动竖线显示/隐藏与 left 值。
- **标题栏单击/双击防误触**：移除按下即 `BeginDragMove()` 与 450 ms 私有计时；新增纯逻辑 `TitleBarClickLogic`（4 px 拖动阈值 + 系统 `PlatformSettings.DoubleClickTime/DoubleClickDistance` 时间/距离双判据），指针移动超过阈值才进入窗口拖动，未拖动时在指针抬起后才计为点击；命中双击才 `ToggleMaximize()` 并清零，避免 Modal move loop 中的第二次点击被系统 caption 当双击而误最大化；Engine 新增阈值/时间/距离边界测试。
- **验证与文档**：测试 137→143（Engine 49→51、Headless 40→44），黄金截图 41→42（新增内存图表悬停）；`--check` 42/42、`--check-english`、格式、漏洞审计、AOT 20,579,328 字节与性能探针通过；同步 `docs/screenshots/README.md`、UI/UX v1.9、布局 §2.4/§3.1、指标 §1.4、任务清单 v3.7（0.2-061）、CHANGELOG 与本文档。

### 2.6 中性配色校准（参考 同类任务管理器 截图配色）

- **行分隔线去色**：浅色 `--wt-line` 由 `rgba(15,23,42,0.055)` 改为 `rgba(0,0,0,0.055)`，进程表自绘 `BorderSubtle` 由蓝灰 `rgba(15,23,42,14)` 改为中性 `rgba(0,0,0,14)`；行/键值行/统计行分隔线不再带蓝调。
- **背景去蓝提亮**：参考 同类任务管理器 截图的 `#F9F9F9` 主背景、`#F3F3F3` 次级面板与 `#E6E6E6`/`#EAEAEA` 中性分隔线，浅色 token 调整为 `bg #f4f4f5`、`chrome #f0f0f1`、`muted #eeeeef`、`card #fafafa`、`surface #f3f3f4`、`elevated #ffffff`、文字 `#1b1c22/#3b3c42/#6a6b72`、边框 `#dcdcde/#e7e7e9`；同步进程表自绘 palette，去除背景、表头、悬停、分组底色的偏蓝。
- **蓝色更淡**：选中 `--wt-sel` 由 `#e3edff` 改为 `#edf2fb`（进程表 `Selected` 同步），主色 `--wt-primary` 由 `#2563eb` 改为更柔和的 `#3b82f6`（悬停 `#2563eb`、柔和底 `rgba(59,130,246,0.10)`）；列宽手柄悬停蓝由 0.35 降至 0.26，阴影改中性黑 alpha；热图暖琥珀与 同类任务管理器 暖色热图一致保留。
- **验证**：143/143 测试、42/42 黄金截图 `--check`（浅色全部重建）、`--check-english`、格式检查、性能探针（排序 P95 1.20 ms / 平滑 2.22 ms / 跳转 11.07 ms）与 NativeAOT 20,579,328 字节发布通过；实际启动新 AOT 窗口确认浅色界面。

### 2.7 表格内部行去边框

- **进程表**：移除 `ProcessTablePainter` 每行底部 1 px 分隔线绘制与分组行顶部线（普通与高对比均不绘制内部行边框）；仅保留分组/悬停/选中背景、选中左侧 2.5 px 主色指示条与高对比选中外框。
- **管理页与详情表格**：移除 `.wt-mt-row`（服务/启动/连接）、`.wt-kv-row`、`.wt-stat-row`、`.wt-info-table td`、`.wt-smart-table th/td`、`.wt-shortcut-table td`、`.wt-window-row`、`.wt-field-row` 的 `border-bottom`；移除 `.wt-sheet-card .wt-detail-card-head` 下边线；表格内部行不再显示任何边框或分隔颜色。
- **验证**：新增 Headless 断言管理页表格行 `BorderTopWidth/BorderBottomWidth == 0`；144/144 测试、42/42 黄金截图 `--check`（全部表格页重建）、`--check-english`、格式检查、性能探针（排序 P95 1.34 ms / 平滑 2.28 ms / 跳转 10.83 ms）与 AOT 发布通过。

### 2.8 未验证/受限项

- **完整 72 h soak**：已提供 `scripts/soak.ps1` 并完成 6.4 s 冒烟；72 h 全量需在发布候选机长时运行。
- **VM 矩阵 / 实机 200% DPI / 真实 IME 组合 / Narrator 实读**：沿用 ADR-0014，不做 VM 矩阵；既有 0.1.0 本机冒烟结论保留。
- **EV 代码签名与 0.2.0 GitHub Release 发布**：需证书与单独授权，未执行。
- **窗口拾取覆盖层**：已通过编译与模型/伪服务 Headless 测试；真实桌面交互建议在目标机人工复验。
- **服务/启动项写操作**：受保护拒绝与不存在服务路径有测试；真实修改系统服务/启动项未在自动化中执行（避免影响本机状态），错误路径已返回结构化结果。
- **连接断开**：已通过本机监听端点验证枚举与 IPv6/UDP 拒绝；真实断开 IPv4 TCP 的 `SetTcpEntry` 成功路径需管理员/目标连接复验。
- **管理员重启 UAC 交互**：已实现并编译/静态核对保存设置、`runas`、`--elevated-restart` 与单实例等待接管逻辑；真实 UAC 弹窗/取消/管理员实例启动需在桌面会话人工复验（自动化不触发 UAC）。
- **服务/启动项真实图标显示**：`WindowsProcessIconSource` 的已知路径提取已有集成测试，Headless 验证了页面图标请求/回退路径；真实系统服务的具体图标显示建议在目标机目视复验。
- **资源卡拖动**：Headless 已用真实指针事件验证排序与选中保持；真实桌面 DPI/触控板手感建议人工复验。
- **真实窗口字体/图标清晰度与 D3D11 滚动条**：ClearType 子像素渲染、24/40 px 图标清晰度与暗色滚动条已通过离屏黄金截图/像素测试覆盖软件渲染路径；真实 D3D11 窗口与系统 DPI 下的目视效果建议在目标机人工复验。
- **真实鼠标悬停/双击与窗口圆角手感**：图表悬停、表头悬停、标签/标题栏提示和列宽竖线已通过 Headless 事件/像素测试与黄金截图验证；标题栏单击/双击纯逻辑已有 Engine 边界测试，本机 Win10 真实窗口启动观察到外圆角；真实桌面 D3D11 下的悬停提示延迟/手感、双击最大化和 150%/200% DPI 圆角清晰度建议人工复验。

### 2.9 发布前复验（2026-12-23，截图历史重写后）

- 基于当前本地 HEAD `9ef9253`（含 README 截图区/技术栈文档与品牌图标调整，代码与 `7754569` 一致；`v0.1.0` 与已推送的 `origin/main` 未改写）重新运行：`dotnet build WinTask.slnx -c Release --no-restore --no-incremental` 0 警告 / 0 错误；`dotnet format WinTask.slnx --verify-no-changes --no-restore` 通过；`dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` **144/144 通过**；`dotnet list package --vulnerable --include-transitive` 未发现已知漏洞。
- `docs/screenshots/` 已通过 `.gitignore` 忽略且不再随仓库跟踪（本地保留 43 个文件用于验证）；本地黄金截图 `--check` **42/42 逐像素一致**；`--check-english` 通过；性能探针（1000 行、30 次）排序 P95 **1.56 ms**、平滑滚动 P95 **2.49 ms**、远距跳转 P95 **11.88 ms**、实例化 24/25 行。
- `scripts/release.ps1 -Publish` 成功生成 `artifacts/release/WinTask.exe`（**20,579,328 字节**，`--version` 输出 `WinTask 0.2.0`，`FileVersion=0.2.0.0`，`ProductVersion=0.2.0+9ef9253`，SHA-256 `099012f4…1cbe15d`）、`SHA256SUMS.txt` 与 SBOM（**36 组件**）；产物未签名（与 0.1.0 相同）；正式发布由 tag 重新构建，校验和会随 tag 提交变化。
- 启动探针（发布产物，1 次预热 + 5 次正式）：复测热启动平均 **110.5 ms**、P95 **118.1 ms**（≤150）、UI tick P95 **≤3.98 ms**（≤4）、工作集 102.6–102.8 MB；首轮在系统负载抖动下出现一次 `mainToReady` 87.9 ms 离群点（该轮 P95 164.9 ms），检查无残留 WinTask 进程后复测通过；清缓存冷启动需管理员权限，本次未复测（沿用 0.1.0 实测 118.06/125.86 ms）。
- 发布说明 `docs/release-notes-0.2.0.md` 作为 GitHub Release 正文；0.2.0 已于 2026-12-23 未签名正式发布（ADR-0024），完整 72 h soak 未在发布前执行，作为未验证项记录。

## 3. 版本与交付

- 版本号：`0.2.0`（`AppRuntime.Version`、CLI `--version`、发布/SBOM 脚本默认值、第三方声明标题）；发布说明 `docs/release-notes-0.2.0.md` 已随 v0.2.0 Release 发布；0.2.0 已于 2026-12-23 未签名正式发布（ADR-0024）。
- 依赖：AwAUI 0.3.3 → 0.3.6；无新增运行时包；SBOM 36 组件。
- 文档同步：`wintask-task-list.md`、`wintask-metrics-spec.md`、`wintask-ui-ux-spec.md`、`wintask-context-menu-spec.md`、`wintask-layout-and-drag-spec.md`、`wintask-test-performance-plan.md`、`CHANGELOG.md`、`README.md`/`README.en.md`、ADR-0022/0023；收尾任务 0.2-052–0.2-063；`docs/screenshots/README.md` 仅本地保留、不随仓库分发。
