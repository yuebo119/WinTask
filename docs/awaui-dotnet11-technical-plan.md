# 基于 AwAUI + C# / .NET 11 的 WinTask 最优技术方案

**高性能、漂亮、专业、可完全替代 Windows 任务管理器的极致产品**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.2（2026-12-20，实现就绪审计对齐版） |
| 技术栈 | C# 15 / .NET 11 / AwAUI / NativeAOT / Windows 10 22H2+ & Windows 11 23H2+ / x64 首发、ARM64 后续 |
| 关联文档 | `docs/wintask-ultimate-analysis.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-context-menu-spec.md`、`docs/wintask-layout-and-drag-spec.md`、`docs/wintask-implementation-readiness-audit.md` |
| 结论摘要 | **AwAUI 可用，且适合做 WinTask；UI 风格选 Shadcn，不选 其他UI风格。** 用 AwAUI 的 Shadcn 组件 + 自研虚拟化 `ProcessTable` + AwAUI Charts/DrawingSurface，以原生级的数据正确性标准用 C# 重做，NativeAOT 发布。 |
| 证据标记 | 正文 `[A#]` 对应附录 A；框架/版本信息来自本地仓库与 NuGet/GitHub API（2026-12-20） |

---

## 0. 结论先行

### 0.1 五个判断

1. **AwAUI 是可行的，而且比 WinUI 3 / WPF 更适合这个产品**：纯 C# 自绘、D3D11 + 软件回退、CSS/Tailwind v4、NativeAOT、自带 50+ Shadcn 组件、Charts、UIA/IME/Mica/托盘/全局热键 [A1][A2][A15]。它不是 WebView/Electron，也没有 XAML 反射加载；`.awaui` 在构建期编译成 C#，对裁剪和 AOT 友好 [A2][A7]。
2. **但 AwAUI 仍是 0.x、非常年轻**：仓库 2026-11-22 创建，当前 0.3.0-preview.2（稳定版 0.2.26），约 408 stars / 43 forks / 10 open issues，344 次提交、329 次来自单一作者 [A12][A13]。它适合作为“可替换的 UI 层”，**不能把领域逻辑、数据采集、历史格式绑死在 AwAUI 上**；项目按 `AGENTS.md` §4 允许预览版，当前实施基线锁定 0.3.0-preview.2（ADR-0007；2026-12-20 调研时为 preview.1），发布前评估稳定版，升级须重跑验证。
3. **UI 风格选 Shadcn，不选 其他UI风格**：任务管理器是长时间盯盘的数据密集型专业工具，需要中性、克制、高对比、可预测的界面；Shadcn New York v4 的语义 token + Tailwind v4 + 50+ 组件更合适 [A9][A16]。其他UI风格 的 OKLCH + 弹簧物理 + 61 个包/120+ 组件更偏“表现力强的消费级/AI 产品”，且仓库 2026-12-08 才创建、0.1.x/0.3 preview [A14][A12]，对系统工具是额外风险。**可选：只借用 其他UI风格 的 OKLCH 图表调色思路和弹簧缓动参数作为我们自己的 token，不混用组件栈。**
4. **DataGrid / Shadcn DataTable 都不能直接当核心进程表**：AwAUI DataGrid 是扁平表、单列排序、无分组/筛选/列重排、统一行高、字符串绑定走反射（IL2070）；Shadcn DataTable 是轻量声明式表格 [A4]。**必须基于 AwAUI 的 `Virtualizer` / `ItemsRepeater` / `DrawingSurface` 自研一个一等公民 `ProcessTable` 组件**，一次做对，不修改 DataGrid。
5. **性能目标要用 NativeAOT + 自研表格 + 零重建渲染来兑现**：Phase 0 先验证冷启动 ≤ 500 ms（目标 300 ms）、空闲工作集 ≤ 100 MB（目标 60 MB）、1000 行 60 fps、快照 ≤ 10 ms/600 进程；不达标就砍功能或换渲染策略，不靠后期打补丁。

### 0.2 推荐技术栈（一页看清）

| 层 | 选型 | 说明 |
|---|---|---|
| 语言/运行时 | **C# 15 / .NET 11**（`net11.0`，`runtime-async=on`） | 本机已装 SDK 11.0.101；AwAUI 支持 net10/net11 [A1][A13][A18] |
| UI 框架 | **AwAUI 0.3.0-preview.2**（ADR-0007，当前最新预览版） | 按 `AGENTS.md` §4 使用最新版/允许预览版；`Directory.Packages.props` + `packages.lock.json` 锁定；发布前评估 0.3 稳定版 |
| UI 风格/组件 | **AwAUI.Shadcn + AwAUI.Tailwind + AwAUI.Icons.Lucide** | New York v4 语义 token、Tailwind v4、Lucide 图标 |
| 自绘/图表 | **AwAUI.DrawingSurface + AwAUI.Charts（StreamingLineChart）** | 进程表热区/迷你曲线用 DrawingSurface；大图用 Charts 或自绘 |
| 进程表 | **自研 `ProcessTable`（Virtualizer/ItemsRepeater + 自定义列渲染）** | 不用 DataGrid / Shadcn DataTable 做核心表 |
| 发布 | **NativeAOT + 单文件 + win-x64 / win-arm64** | 冷启动/体积/无 JIT；`InvariantGlobalization=false`（中文格式） |
| Windows 互操作 | **CsWin32（源生成）+ `LibraryImport` + `GeneratedComInterface`** | 不用 `DllImport`；AOT/trim 安全；`unsafe` 只留在 `WinTask.Windows` |
| 采集 | NT API + ETW + PDH + D3DKMT + SCM + Restart Manager + WCT | 不用 WMI；一次快照 + 按需深挖；详见第 5 节 |
| 历史存储 | **SQLite WAL（Microsoft.Data.Sqlite + SQLitePCLRaw）** | 先简单可靠；不要第一版写自定义 LZ 格式；`.wtrace` 为导出 ZIP |
| 序列化 | **System.Text.Json 源生成** | 设置、历史导出、MCP；不用 Newtonsoft/反射 |
| 并发 | **`Channel<T>` + 不可变快照 + 专用采样线程 + `PeriodicTimer`/`TimeProvider`** | UI 永不阻塞；热路径零/低分配 |
| 测试 | **TUnit + AwAUI.Headless + 黄金截图 + 基准 + AOT 冒烟 + VM 集成** | 逻辑、UI、性能、AOT 分层验证 |
| 开发/CI 工具 | **AwAUI CLI（可选便利层）+ .NET SDK** | 构建不依赖 CLI；用 `awaui check`/`format --check` 做诊断与 CI 门禁；`awaui agent init` 安装 `awaui-debug` skill |
| 打包/更新 | **NSIS/WiX 安装器 + 便携 ZIP + EV Authenticode + 签名清单更新** | 不用 MSIX 作为唯一分发（IFEO 替换需单独处理） |
| 许可 | AwAUI / 其他UI风格 / Lucide / .NET 均 MIT/ISC 类宽松许可 | 可商用；保留 NOTICE；不复制 AGPL 代码 |

---

## 1. AwAUI 评估：能不能用来做任务管理器？

### 1.1 事实卡

| 项 | 数据 |
|---|---|
| 项目 | `AwAUI/AwAUI`（本地 `C:\dev\GitHub\AwAUI`） |
| 许可 | MIT [A1] |
| 创建时间 | 2026-11-22；344 次提交，329 次来自单一作者；408 stars / 43 forks / 10 open issues [A12] |
| 当前版本 | 0.3.0-preview.2（仓库与 NuGet 最新预览版，2026-12-21）；NuGet 稳定版 0.2.26；项目按 ADR-0007 锁定 0.3.0-preview.2（2026-12-20 调研 [A13] 时为 preview.1） |
| 目标框架 | `net10.0;net11.0`，`IsAotCompatible=true`，`IsTrimmable=true`；C# 15 / runtime-async（net11）[A1][A8] |
| 代码结构 | 33 个 `src` 项目、49 个测试项目；核心分层：Foundation / Graphics / UI / Render / Platform / Hosting / CSS / Layout / Text / Charts / Controls / Shadcn / Themes.Fluent / Win32 / RHI |
| 渲染 | 纯 C# 自绘；Windows 首选 D3D11，失败回退软件光栅；DXGI SwapChain；文字 CPU 栅格 + 图集 [A2] |
| 平台 | Windows / macOS / Linux / Browser WASM / Android / iOS / HarmonyOS；桌面是主路径 [A5] |
| Windows 能力 | Win32 窗口、Per-Monitor V2 DPI、Mica/Acrylic、自定义标题栏、IMM32 IME、托盘、全局热键、通知、剪贴板、文件对话框、UIA 无障碍桥 [A6][A15] |
| 组件 | Shadcn 50+ 组件；Fluent 控件 + DataGrid/TreeDataGrid；Charts 6 类（含 StreamingLineChart）；Lucide 图标；Headless 测试平台 [A1][A9] |
| 文档/工具 | `.awaui` 编译器、`awaui` CLI、VS Code/VS/Rider 插件、F12 DevTools、热重载、Headless 截图、LLM 规则/上下文包 [A1][A17] |
| 已知限制 | 平台文档明确：Windows 生产支持仍需真实硬件/缩放/IME/无障碍/多显示器验证；0.3 预览 API 可能调整；DataGrid 有反射绑定/扁平限制 [A4][A5][A7] |

### 1.2 适配任务管理器的优势

- **原生、自绘、非 WebView**：启动/内存/渲染可控；D3D11 可用，远程桌面/虚拟机自动回退软件渲染 [A2]。
- **AOT 友好**：`.awaui` 构建期编译成 C#，没有运行时 XAML 解析/反射；NativeAOT 可裁剪 [A2][A7]。
- **CSS/Tailwind v4 + 语义 token**：复杂桌面 UI 的样式可维护；Shadcn 提供 Dialog/Sheet/Sidebar/Command/ContextMenu/Tooltip/Resizable/Tabs/Sonner 等，覆盖任务管理器壳层 [A9]。
- **性能原语齐全**：`Virtualizer`、`ItemsRepeater`、`DrawingSurface`（分块缓存/批量绘制）、`[State]`/`[Motion]` 零重建视觉槽、`Text.BindFormatted<T>`、`Reactive.Batch`、`SetStyleOverride` 等，正好对应“进程表 + 实时曲线 + 高频刷新” [A3]。
- **Windows 集成齐全**：UIA 桥、IME、Mica、托盘、全局热键、通知，避免自己从零实现 Win32 UI 层 [A15]。
- **可测试性**：`AwAUI.Headless` 提供确定性时间/输入/剪贴板/截图；F12 DevTools 可检查元素树/样式/布局/渲染 [A17]。
- **MIT 许可**：商用、修改、分发都友好。

### 1.3 必须正视的风险

| 风险 | 证据 | 影响 | 应对 |
|---|---|---|---|
| **0.x / 预览期 API 变动** | 0.3.0-preview.1；0.3 迁移已废弃 `UsePlatformDetect()`、`UseDefaultTextEngine()`、`Run(Node)` 等入口 [A1][A13] | 升级可能改代码；发布稳定性 | 当前按 `AGENTS.md` §4/ADR-0007 锁定 0.3.0-preview.2；升级须重跑构建/测试/AOT/性能复验；0.1.0 发布前评估 0.3 稳定版；`Directory.Packages.props` + `packages.lock.json` 锁死 |
| **年轻/单人主导** | 2026-11-22 创建；329/344 提交来自一人 [A12] | 长期维护、缺陷修复速度、bus factor | UI 层隔离在 `WinTask.UI`；领域/采集/存储不依赖 AwAUI；关键问题上游 issue/PR；准备最小内部封装 |
| **Windows 生产验证仍不完整** | 官方平台文档要求真实硬件验证缩放/IME/无障碍/多显示器 [A5] | 任务管理器必须覆盖 Win10/11、x64/ARM64、高 DPI、RDP、多屏 | Phase 0 建 VM/真机矩阵；软件回退；每个版本跑 UIA/IME/DPI 回归 |
| **DataGrid 不适合核心进程表** | 扁平、单列排序、无分组/筛选/列重排、统一行高、字符串绑定反射 [A4] | 性能/AOT/交互受限 | 自研 `ProcessTable`；只借鉴其 `Virtualizer`/`SelectionModel` 思路 |
| **自绘 UI 无障碍需验证** | Win32 UIA 桥存在，但需真实 Narrator/高对比验证 [A15] | 政企/无障碍采购门槛 | 进程表用语义行/单元格 + UIA 属性；自动化测试 + Narrator 手测 |
| **IME 目前是 IMM32，TSF 后续** | 源码注释明确“先 IMM32，TSF 以后再做” [A15] | 个别输入法/高级候选窗行为可能不同 | Phase 0 用微软拼音/搜狗/微信输入法测试搜索框；保留回退 |
| **框架自身性能需实测** | 官方基准多在 macOS/Metal 或软件渲染；Windows D3D11 需同条件测 [A11] | 不能假设“比 WinUI 快” | Phase 0 用窗口探针/PerfView 实测启动、表格滚动、图表、内存 |
| **0.3 包布局变化** | `AwAUI.Desktop.App` 仅 0.3 预览；0.2.26 需显式组合 `AwAUI` + `AwAUI.Desktop.Windows` [A10][A13] | 依赖组合易错 | 当前基线使用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 单入口组合；固定版本与包清单；CI 锁 `packages.lock.json` |

### 1.4 AwAUI CLI 与 AI 协作资源（是否需要 CLI）

**结论：`awaui` CLI 不是构建/运行的硬依赖，但建议作为开发与 CI 的便利层。** 正常 `dotnet build` 会由构建集成自动编译 `.awaui`；CLI 的价值是提前诊断、格式化、热重载/调试、组件 registry 与 AI skill 安装。官方定位原文为 “Use it as a convenience layer over dotnet; it does not replace MSBuild or the .NET SDK.” [A20]

**安装（开发机，需 .NET SDK 10 或 11）**

```powershell
dotnet tool install --global AwAUI.Cli
dotnet tool update --global AwAUI.Cli --source https://api.nuget.org/v3/index.json
awaui --version
```

也可用官方脚本 `irm https://awaui.com/install.ps1 | iex`；WinTask 应用自身保持离线运行，但开发机安装工具需要联网，优先用 NuGet 显式安装并锁定版本，脚本仅作便捷方式。[A20]

**本项目会用到的命令**

| 场景 | 命令 | 说明 |
|---|---|---|
| 初始化配置 | `awaui init --style new-york --css Styles/app.css --components Components/Ui` | 生成 `awaui.json` 与样式/组件目录；路径按 `WinTask.UI` 实际布局调整 |
| 新建原型 | `awaui new ... -t awaui-app --framework net11.0 --ui shadcn` | 仅 Phase 0 验证/脚手架；正式解决方案按架构文档 `WinTask.slnx` 组织 |
| 组件复制 | `awaui add <component>` / `awaui add --list` | 复制 registry 组件源码到项目；默认优先用 NuGet `AwAUI.Shadcn` 包，只有需要本地定制时才 `add`，并记录来源与版本 |
| 升级对比 | `awaui diff` | 对比本地复制组件与 registry；差异不一定是错误，需人工审查 |
| 本地开发 | `awaui dev <project>` / `awaui watch <project> -- --software` | 先诊断再 `dotnet watch`；热更新只覆盖部分变更，不支持时需重启 |
| 调试验证 | `awaui debug snapshot/inspect/verify/logs` | 配合 `awaui dev --agent <project>`；改前快照、改后 `verify --since <revision>`；截图/日志可能含隐私数据，只留本地 |
| 诊断 | `awaui check <path>` | 只跑 `.awaui`/CSS 诊断，不构建；有错误退出码 1 |
| 格式化 | `awaui format <path>` / `awaui format --check <path>` | `--check` 有未格式化文件退出码 2 |
| 编译查看 | `awaui compile <file>` | 仅诊断/查看生成 C#；常规开发不需要手动编译 |
| 构建 | `awaui build <project>` | 先诊断再 `dotnet build`；`--check-only` 只诊断 |
| AI skill | `awaui agent init --target both` | 安装 `.agents/skills/awaui-debug/SKILL.md` 与 `.claude/skills/...`，并向 `AGENTS.md`/`CLAUDE.md` 追加规则与 skill 指引 |

**CI 门禁建议**

```powershell
awaui format --check .
awaui check .
dotnet build -c Release
dotnet test
```

CI 不跑 `awaui dev`/`watch`（需要交互与热重载基础设施）；`check`/`format --check` 作为快速诊断前置，正式编译仍由 `dotnet build` 完成。[A20]

**AI 协作资源（llms.txt / skills）**

- `https://awaui.com/llms.txt` 是任务分包的索引，不要整包下载 `/llms-full.txt`（约 1.75 MB / 447K tokens）；按任务取包 [A21]：
  - 每次会话先读 `https://awaui.com/llms/rules.txt`（约 30 KB，含反幻觉规则与性能护栏），把要点写入项目 `AGENTS.md`；
  - WinTask 主要用 `rules` + `quickstart` + `shadcn` + `visuals` + `platforms`；只有纯 C# code-first 组件才用 `csharp`；
  - 单页原始 Markdown：`https://awaui.com/docs/{slug}.md`，中文加 `?locale=zh-CN`。
- `awaui agent init` 安装的 `awaui-debug` skill 规定：改 UI 前 `awaui debug snapshot --project <project>`，改后 `awaui debug verify --since <revision> --project <project>`；`--screenshot` 可用于视觉核对。WinTask 的 `AGENTS.md` 应保留该 skill 入口，并明确 UI 改动必须做热重载/截图验证 [A22]。
- 反幻觉规则中对 WinTask 最关键：只有 6 个内建标签（`div`/`text`/`span`/`img`/`svg`/`input`）；内建标签用小写 `class`、组件用 `Class`；没有 `<LucideIcon>`，用 `<Icon Document="@LucideIcons.X" />`；窗口用 `WindowOptions`；Shadcn 项目在 csproj 设 `<AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>`；`@foreach` 必须 `@key`；`State<List<T>>` 用 `Update(...)` 替换引用；禁止反射/动态类型以保 AOT；高频数值/滚动不写 `State<T>`，用 `BindVisual`/`InvalidatePaint`/`SetStyleOverride` 等零重建路径。[A17][A21]

---

## 2. 其他UI风格 vs Shadcn：选 Shadcn

### 2.1 两者是什么

- **Shadcn（`AwAUI.Shadcn`）**：AwAUI 核心仓库内的 New York v4 风格组件栈，50+ 组件，OKLCH 语义 token，Tailwind v4 工具类，CVA 变体，Lucide 图标，包含 Sidebar/Command/DataTable/Dialog/Sheet/Dropdown/ContextMenu/Tooltip/Tabs/Resizable/Sonner 等 [A9][A16]。
- **其他UI风格（`AwAUI.其他UI风格` / AwA.其他UI风格）**：独立仓库/包生态，把 [其他UI风格](https://uiarc.dev) 的视觉语言与弹簧物理做成 AwAUI 组件；61 个包、120+ 组件、153 个页面 block、OKLCH/OKLab 10 级调色、8 个强调色、弹簧求解器、Compact/Corner/Pixel 主题、DataGrid/Tables、编辑器/终端/3D 等 [A14]。仓库 2026-12-08 创建，0.1.x / 0.3.0-preview.1 [A12][A13]。

### 2.2 对比表

| 维度 | Shadcn | 其他UI风格 | 对任务管理器的意义 |
|---|---|---|---|
| 视觉气质 | 中性、克制、New York v4；白/灰/细边框，信息优先 | 表现力强；OKLCH 高质感、弹簧动效、可切换圆角/密度/像素主题 | 任务管理器长时间盯盘 → 克制中性更耐看 |
| 信息密度 | 支持紧凑尺寸；组件默认克制 | 支持 Compact，但整体更偏展示型 | Shadcn 更接近“专业工具” |
| 动效 | 常规 CSS 过渡，够用 | 物理弹簧、手势物理、MotionValue | 系统工具动效应服务反馈，不应抢戏；Shadcn 足够 |
| 组件覆盖 | 50+，覆盖应用壳层/表单/弹层/命令面板/DataTable | 120+，覆盖 AI/编辑器/终端/3D/工作流 | 我们只需要桌面工具组件；其他UI风格 多出的能力是负担 |
| 包体积/依赖 | 核心仓库内，依赖少 | 61 个包；umbrella 包引 Primitives/Charts/Tables/Extras | Shadcn 依赖/供应链更简单 |
| 成熟度 | 0.2.26 稳定版；0.3.0-preview.2（项目当前基线，ADR-0007） | 0.1.17 / 0.3 preview；仓库 2026-12-08 创建 | Shadcn 更稳 |
| 与 AwAUI 关系 | 官方核心栈 | 兄弟生态，独立版本节奏 | Shadcn 升级跟随 AwAUI 主版本，风险更低 |
| 数据表 | Shadcn DataTable 轻量，不够核心表 | 有 DataGrid/Tables，但同样需评估 | 两者都不直接用作核心进程表；自研 |
| 适合场景 | 现代 SaaS/桌面专业工具/数据密集 | 消费级/AI 产品/需要强品牌动效 | **任务管理器 → Shadcn** |

### 2.3 结论与使用方式

**主 UI 栈：`AwAUI.Shadcn` + `AwAUI.Tailwind` + `AwAUI.Icons.Lucide`。**

- 壳层：Tabs、Command（Ctrl+K）、Dialog/AlertDialog（确认结束/危险操作/设置）、Sheet（详情）、DropdownMenu/ContextMenu、Tooltip、Resizable（详情面板/侧栏分隔线）、Sonner（通知）、Badge、Progress、ScrollArea；不使用全局 Sidebar 导航。
- 主题：Shadcn 的 `--background/--foreground/--card/--muted/--border/--primary/--destructive/--chart-1..5` 语义 token；用 `ShadcnTheme.Apply(root, dark, baseColor, accent, radius, reducedMotion)` 统一浅/深/高对比/强调色；不要硬编码颜色 [A9][A16]。
- 借鉴 其他UI风格 的**思想**而非组件：可参考其 OKLCH 生成 8 个强调色/图表调色板，以及弹簧参数用于抽屉/面板的克制过渡；但**不安装 `AwAUI.其他UI风格`、不混用组件**，避免双设计系统和 61 包依赖。
- 若未来要做“消费级/游戏模式”或品牌化皮肤，可在独立主题层重新评估 其他UI风格；v1 不做。

---

## 3. 产品定义与技术约束

### 3.1 定位

> **WinTask：热启动 150 ms 内、1 秒指出元凶、默认保留 7 天（可扩展至 30 天）可回放、默认不装服务/驱动、免费版即可完全替代任务管理器的 Windows 系统诊断台。**（产品定位与差异化见 [A19]）

- 平台：Windows 10 22H2 x64（19045）最低 / Windows 11 23H2+ 主力；x64 首发，ARM64 后续。
- 不做：跨平台（v1）、杀毒/清理/超频/内存修改/注入、默认内核驱动、默认常驻服务、云账户、遥测。
- 视觉：Shadcn + Windows 11 Mica/系统强调色；Win10 回退纯色/亚克力；深/浅/高对比；中文/英文一等公民。

### 3.2 非协商约束

1. **完全替代 TM**：进程/性能/服务/启动项/连接/文件占用/Wait Chain/dump/Efficiency/GPU/NPU/替换入口全部覆盖；不设独立“用户”页，用户与会话信息由进程详情 Sheet 承载。
2. **默认安全**：中等权限 UI；提权按需；无服务/无驱动默认；零遥测；默认不联网；EV 签名；可复现构建。
3. **性能是功能**：启动、切页、排序、滚动、图表都有硬预算；诊断工具不能成为负担。
4. **诚实计量**：0 / 缺测 / 估算 / 过期 四态；每个数字可解释公式与来源。
5. **避免补丁式代码**：分层、接口、纯逻辑、一次性设计；不修改/不绕过框架内部；框架缺口用公共原语组合成自有组件。

---

## 4. 总体架构

### 4.1 分层

```mermaid
flowchart TB
  subgraph UI["WinTask.UI（AwAUI + Shadcn）"]
    Shell["Shell / Sidebar / Command / Dialogs"]
    PT["ProcessTable（自研虚拟化表格）"]
    Charts["Charts / Sparklines（DrawingSurface）"]
    Diag["DiagnosisStrip / Cards"]
    VM["View models + pure view logic"]
  end

  subgraph APP["WinTask.Engine（纯 C#）"]
    Sample["Sampler / Snapshot publisher"]
    DiagEngine["Diagnosis rules"]
    Rules["Rules / Actions policy"]
    Hist["History recorder / query"]
    Cmd["Command/query handlers"]
  end

  subgraph WIN["WinTask.Windows（互操作层）"]
    NT["NT snapshot / CPU cycles / memory"]
    ETW["ETW Kernel-Process / Network"]
    PDH["PDH GPU / NPU / Disk"]
    DEEP["WCT / handles / modules / locks / dump"]
    SYS["SCM / startup / sessions / connections"]
  end

  subgraph STORE["WinTask.Storage"]
    SQLite["SQLite WAL history"]
    Settings["JSON settings (source-gen)"]
    Export[".wtrace export / import"]
  end

  subgraph HOST["WinTask.Desktop（组合根）"]
    Life["Single instance / tray / hotkey / Mica"]
    Priv["Privilege broker / elevated helper"]
    Replace["Task Manager replacement launcher"]
    Update["Signed updater"]
  end

  UI --> APP
  APP --> WIN
  APP --> STORE
  HOST --> UI
  HOST --> APP
  HOST --> WIN
```

**依赖规则（编译期强制，建议用架构测试）：**

- `WinTask.Domain`：零依赖（只引用 BCL）；纯模型/规则/单位/诊断契约。
- `WinTask.Windows`：只引用 BCL + Windows 互操作；不引用 AwAUI、不引用 `WinTask.UI`、不引用 `WinTask.Engine`。
- `WinTask.Engine`：引用 Domain + 抽象端口（`IProcessSource`、`IMetricSource`、`IHistoryStore`、`IPrivilegeBroker`、`IClock`）；不引用 AwAUI/Win32。
- `WinTask.Storage`：引用 Domain；SQLite/JSON；不引用 UI/Windows。
- `WinTask.UI`：引用 Domain + Engine 的只读视图模型/命令接口 + AwAUI；**禁止 P/Invoke、禁止 `Microsoft.Win32` 直接调用**。
- `WinTask.Desktop`：唯一组合根；引用全部；负责窗口/托盘/热键/权限/替换/更新；`--elevated-helper` / `--launcher` / `--cli` / `--updater` 等子模式合入单 `WinTask.exe`（单文件硬契约；若需独立辅助进程须先走 ADR）。

### 4.2 解决方案结构

```
WinTask.slnx
├─ src/
│  ├─ WinTask.Domain/            # ProcessKey, Snapshot, Metrics, Diagnosis, Rules
│  ├─ WinTask.Windows/           # CsWin32/LibraryImport/COM; NT/ETW/PDH/WCT/SCM
│  ├─ WinTask.Engine/            # Sampler, diagnosis, rules, history orchestration
│  ├─ WinTask.Storage/           # SQLite, settings JSON, .wtrace
│  ├─ WinTask.UI/                # AwAUI components/pages/design system/ProcessTable
│  └─ WinTask.Desktop/           # App composition root, tray, hotkey, Mica；子模式：--elevated-helper/--launcher/--cli/--updater
├─ tests/
│  ├─ WinTask.Domain.Tests/
│  ├─ WinTask.Engine.Tests/
│  ├─ WinTask.Windows.IntegrationTests/
│  ├─ WinTask.UI.HeadlessTests/  # AwAUI.Headless
│  ├─ WinTask.Performance/       # BenchmarkDotNet + window probe
│  └─ WinTask.AotSmoke/          # publish AOT + launch clean VM
├─ Directory.Build.props
├─ Directory.Packages.props      # central versions + lock
└─ global.json                   # 11.0.101, rollForward latestFeature
```

### 4.3 组合根示例

```csharp
// src/WinTask.Desktop/Program.cs
using AwAUI.Desktop;
using AwAUI.Shadcn;
using WinTask.UI;

return AwAppBuilder.Create()
    .UseShadcnTheme()
#if DEBUG
    .UseDevToolsPanel()
#endif
    .Run<WinTaskApp>(args);
```

```csharp
// src/WinTask.Desktop/WinTaskApp.cs
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using WinTask.UI;

namespace WinTask.Desktop;

public sealed class WinTaskApp : Application
{
    protected override Node? CreateMainView() => new ShellPage();

    protected override void ConfigureMainWindow(WindowOptions options)
    {
        options.Title = "WinTask";
        options.Size = new Size(1240, 800);
        options.MinWidth = 960;
        options.MinHeight = 600;
        options.Backdrop = WindowBackdrop.Mica;
        options.Decorations = WindowDecorations.None; // 自绘标题栏 + Mica
    }
}
```

> 说明：当前按 ADR-0007 锁定 **AwAUI 0.3.0-preview.2**；组合根使用 `AwAppBuilder.Create().UseShadcnTheme().Run<WinTaskApp>(args)` 与 `Application.CreateMainView()/ConfigureMainWindow()`，`--software` / `AWAUI_RENDERER=software` 由构建器统一处理。版本差异封装在组合根，不散落到页面；升级须重跑验证并更新验证记录。

---

## 5. 数据采集与度量设计（C# / .NET 11 实现）

### 5.1 数据源总表

| 数据 | Windows API | 频率 | 权限 | 备注 |
|---|---|---|---|---|
| 进程快照（CPU 时间、内存、I/O、线程、创建时间、句柄数） | `NtQuerySystemInformation(SystemProcessInformation)` / `SystemExtendedProcessInformation` | 1 s（0.5/2 s 可配） | 标准用户 | 一次系统调用拿全量；不逐进程 `OpenProcess` |
| 整机/每核 CPU、空闲周期、时钟 | `SystemProcessorIdleCycleTimeInformation`、`SystemProcessorPerformanceInformation`、`QueryProcessCycleTime` | 1 s | 标准用户 | 校验时基/单调性/逻辑核数；失败回退 CPU 时间差 |
| 进程 CPU | 快照 `CycleTime` 差量 ÷（校验后的时钟增量 × 逻辑处理器数）；回退 `GetProcessTimes` | 1 s | 标准用户 | 标准口径；旧 TM CPU Utility 为近似对照（ΔCycleTime ÷ (ΔWall × N × 基准频率) × 100，标注估算），见 `docs/wintask-metrics-spec.md` |
| 内存（进程/系统） | 快照 `WorkingSetPrivateSize`/`WorkingSetSize`/`PagefileUsage`；`GetProcessMemoryInfo`；`GetPerformanceInfo`/`SystemMemoryListInformation`；`SystemStoreInformation` | 1 s | 标准用户 | 默认专用工作集；共享页不重复相加；系统页显示使用/可用/提交/缓存/压缩 |
| 每进程磁盘 | 快照 `IoCounters`（读/写/其他字节与次数） | 1 s | 标准用户 | 与设备吞吐/活动时间/延迟分开展示 |
| 设备磁盘 | PDH `PhysicalDisk` 或 `IOCTL_DISK_PERFORMANCE` | 1 s | 标准用户 | 活动时间/队列/平均延迟 |
| GPU 每进程 | PDH `GPU Engine`、`GPU Process Memory`（`PdhAddEnglishCounter`） | 1 s | 标准用户 | WDDM 2.0+；最忙引擎；共享显存重复计入需说明 |
| GPU 整机 | D3DKMT（适配器/节点计时/显存）或 PDH | 1 s | 标准用户 | 低功耗显卡不主动唤醒（保留电源状态保护） |
| NPU | Windows 11 2026 NPU 性能计数器（能力探测） | 1 s | 标准用户 | 不支持则 N/A；不伪造 0 |
| 每进程网络 | ETW `Microsoft-Windows-Kernel-Network`（按 PID 聚合） | 实时/1 s | 管理员或可选服务 | 不可用则隐藏/标注 N/A，不伪造 0；VPN/WFP 下标注“未知/系统” |
| 连接 | `GetExtendedTcpTable` / `GetExtendedUdpTable` | 2 s/按需 | 本用户标准；全量管理员 | IPv4/IPv6 TCP/UDP 列表；断开 IPv4 TCP 用 `SetTcpEntry`（IPv6/UDP 无文档化强制断开，UI 不承诺） |
| 进程生命周期 | ETW `Microsoft-Windows-Kernel-Process`（Start/Stop/ImageLoad） | 实时 | 管理员/NT_USER/SYSTEM | 用于短命进程、父子关系、启动时间线 |
| 命令行/路径/用户/完整性 | `NtQueryInformationProcess(ProcessCommandLineInformation)`、`QueryFullProcessImageNameW`、`OpenProcessToken` + `GetTokenInformation` | 按需/首次 | 跨用户需管理员 | 按 `ProcessKey` 缓存；不每秒全量读 |
| 签名/哈希 | `WinVerifyTrust` + `CNG BCrypt` SHA-256 | 按需 | 标准用户 | 本地完成；VirusTotal 仅可选哈希 |
| 句柄/文件锁 | `SystemExtendedHandleInformation` + `DuplicateHandle` + `NtQueryObject`；Restart Manager `RmGetList` | 按需 | 管理员（跨用户） | 辅助进程 + 超时 + 部分结果；避免查询会阻塞的句柄名（转储路径不查） |
| 模块/DLL | `EnumProcessModulesEx` / PEB 读取 | 按需 | 管理员（跨用户/跨位数） | 只读；不做卸载/注入 |
| 线程/等待链 | 快照线程 + `OpenThreadWaitChainSession` / `GetThreadWaitChain`（WCT） | 按需 | 管理员 | 挂起/死锁分析；调用栈作为后续专家能力 |
| 服务/启动项 | SCM（`EnumServicesStatusExW` 等）；注册表 Run；Startup 文件夹；Task Scheduler COM（`ITaskService`）；Packaged 启动任务 | 按需/10 s | 标准/管理员按目标 | 计划任务用 `GeneratedComInterface` 源生成 COM，保证 AOT |
| 会话 | `WTSEnumerateSessionsExW` | 2 s/按需 | 标准用户 | 注销其他会话需管理员 |
| 内存转储 | `PssCaptureSnapshot` + `MiniDumpWriteDump` | 按需 | 管理员（跨用户） | 先快照再写，进程只暂停拍摄瞬间 |
| 硬件传感器（可选） | PDH/Energy Meter/D3DKMT；SMART 仅 `stornvme`/`storahci`/`atapi` | 按需 | 标准/管理员 | v1 不做 可选内核驱动方案/内核驱动；不做厂商存储驱动查询（有蓝屏/卡死报告） |

### 5.2 采集管线

```text
[Sampler Thread]  (BelowNormal, 1s)
   ├─ NtQuerySystemInformation → ProcessSnapshot（复用缓冲）
   ├─ CPU 周期/空闲周期校验 → CpuSample
   ├─ PDH GPU/NPU（一次查询，复用缓冲）
   ├─ ETW 网络聚合（若可用）
   └─ Volatile.Write(latestSnapshot)  +  Channel<Snapshot>(capacity 1) → History/Rules
          │
[UI Thread] 1s tick ── 读取 latestSnapshot → 更新 State/ProcessTable（只更新可见行）
[History Writer] 5s frame ── SQLite 批量事务（WAL）
[Rule/Diagnosis Thread] ── 评估规则/诊断，产出不可变结果
[ETW Thread] ── 实时事件（生命周期/网络）
[Deep Query Helper] ── 句柄/模块/WCT/dump，按需、可取消、超时
```

**硬规则：**

- 采样线程不等待 UI；UI 不等待磁盘/ETW/网络。
- 每个采样周期只做一次全量快照；可选列（命令行、路径、用户、签名）按需读取并缓存。
- 使用 `Channel<T>`（有界、`DropOldest` 或只保留最新）+ 不可变 `Snapshot`；禁止在 UI 线程做 P/Invoke 循环。
- 所有 P/Invoke 用 `LibraryImport`/CsWin32；结构体布局显式 `StructLayout`，x64/ARM64 分别测试。
- 所有 `ProcessKey = (uint Pid, long CreationTime100ns)`；操作/历史/选择/规则统一用复合身份，PID 复用安全。

### 5.3 度量口径（必须固化在 `WinTask.Domain`）

| 指标 | 口径 | 展示状态 |
|---|---|---|
| CPU | `Δ Process CPU Time ÷ (Δ Wall × LogicalProcessors) × 100`；可切换“单核视角”（×N）；旧 TM `CPU Utility` 对照 = `ΔCycleTime ÷ (Δ Wall × LogicalProcessors × 基准频率) × 100`（近似，标注估算） | 有效/估算/不可用/过期 |
| 内存 | 默认 Private Working Set；可选 Working Set/Commit/Private Bytes/Shared；系统页显示使用/可用/提交/缓存/压缩 | 共享页重复计算提示 |
| 磁盘 | 进程 B/s + IOPS；设备 Active time/队列/平均延迟分开；不把 100% 当“满速” | 缺测 N/A |
| 网络 | ETW 每 PID 收发字节；无法归属显示“未知”，不显示 0 | VPN/WFP 提示 |
| GPU | 最忙引擎 % + 引擎名 + dedicated/shared 显存；共享显存重复计入提示 | WDDM 2.0+；N/A |
| NPU | 利用率/引擎/内存；仅支持的 Win11 2026+ | N/A |
| 电源 | 进程“电源使用情况”为 5 档语义估算（CPU/GPU/磁盘活动加权，不显示瓦数）；整机电源瓦数仅标准 API 可得时显示并标注；GPU 温度标准 API 可得时显示，CPU/主板温度不做 | 估算/N/A |
| 时间 | 单调时钟；采样时间戳；缺测留空，不插值 | 断线显示 |

---

## 6. 性能架构：如何做到“极致”

### 6.1 线程与内存模型

| 关注点 | 设计 |
|---|---|
| 采样线程 | 专用 `Thread`（`ThreadPriority.BelowNormal`，`IsBackground=true`），`PeriodicTimer`/`WaitHandle`；`TimeProvider` 注入便于测试；取消令牌 |
| 快照发布 | 不可变 `ProcessSnapshot`（数组 + 只读视图）；双缓冲/池化；`Volatile.Write` 最新引用；历史/规则用 `Channel` |
| 对象分配 | 热路径禁用 LINQ/闭包/字符串拼接；`ArrayPool<T>`、`Span<T>`、`stackalloc`；数值格式化用 `ISpanFormattable`/`Utf8Formatter`；静态映射 `FrozenDictionary` |
| UI 更新 | 1 s tick；只更新可见行；`State<T>` 仅承载离散状态；`Text.BindFormatted<T>` 更新数字；`Reactive.Batch`；禁止 16 ms 定时器改 `State` |
| 表格滚动 | `Virtualizer`/`ItemsRepeater` 固定行高；可见行 + overscan；`@key` 用 `ProcessKey`；无每行组件/闭包/新 List；悬停/菜单时冻结排序 |
| 图表 | `StreamingLineChart`/`RingBufferSeries` 或 `DrawingSurface` 分块缓存；`InvalidatePaint(Rect)`；不每帧 `ClipPath`/`PushLayer`；复用 `Brush`/`Path`/缓冲 |
| 隐藏/托盘 | 采样降频（5 s 默认，可配）；释放图标/图表/纹理缓存；`host.TrimMemory`；恢复时重建 |
| NativeAOT | Release 用 `PublishAot=true`；避免反射/动态；源生成 JSON/COM/P/Invoke；`InvariantGlobalization=false`（中文日期/数字） |
| GC | 工作站并发 GC（默认）；避免 LOH 分配；大缓冲池化；测量 Gen0/Gen1/Gen2 与暂停；不盲目改 GC 模式 |

### 6.2 性能预算（Phase 0 必须实测）

| 指标 | 目标 | 测量方法 |
|---|---|---|
| 冷启动到首帧（NativeAOT） | ≤ 500 ms（目标 300 ms） | 进程创建→首帧呈现（ETW/窗口探针） |
| 热启动/二次启动 | ≤ 150 ms | 单实例转发/已运行唤醒 |
| 页面切换 | ≤ 50 ms | UI 帧时间 |
| 进程表滚动（1000 行） | 60 fps | 窗口探针/帧时间；1000 行合成数据 |
| 快照采集（600 进程） | ≤ 10 ms | `Stopwatch` + ETW；不含可选列 |
| UI tick（1 s 更新） | ≤ 4 ms | 界面线程时间 |
| 空闲 CPU（1 s 采样） | ≤ 0.2% 单核 | 自监控 + 外部计时 |
| 空闲工作集（无历史） | ≤ 100 MB（目标 60 MB） | `GetProcessMemoryInfo`/PerfView |
| 安装包 / 可执行文件 | ≤ 20 MB / ≤ 40 MB | 发布产物（NativeAOT，Size 优化） |
| 历史 30 天（Top-20，5 s 帧） | ≤ 1 GB | SQLite 文件大小；保留上限 2 GB |
| 启动到可交互 | ≤ 1 s | 窗口探针 |

> 说明：.NET + AwAUI 的托管运行时/渲染器有固定底噪，不能照搬原生 C++ 实现的 45 MB 目标；先以 60–100 MB 为现实目标，再通过 NativeAOT、裁剪、缓存上限和对象复用压。若 Phase 0 实测工作集 > 120 MB 且无法优化，应评估换 C++ 外壳或自研更轻渲染器，而不是继续堆功能。

### 6.3 为什么不用 DataGrid / Shadcn DataTable 做核心表

- AwAUI `DataGrid`：扁平、单列稳定排序、无分组/筛选/列重排 API、统一行高、编辑行须引用类型、字符串绑定反射（IL2070）[A4]。
- Shadcn `DataTable`：轻量声明式 web 风格表，不是为 1000+ 行、热图、迷你曲线、树、冻结列、批量操作设计 [A9]。
- 结论：**自研 `ProcessTable`**。这不是“重复造轮子”，而是任务管理器的核心竞争力和性能瓶颈；用 AwAUI 的 `Virtualizer`/`ItemsRepeater`/`DrawingSurface`/UIA 能力组合，保持一套 Shadcn 设计语言。

---

## 7. UI/UX 设计

### 7.1 页面结构

壳层采用现代桌面壳层：**默认隐藏经典菜单栏**，标题栏整合品牌 + `Ctrl+K` 命令面板入口 + 主题/设置/`⋯` 应用菜单 + 自绘窗口按钮（`WindowOptions` + Mica）；保留“经典菜单栏”开关；标签页（进程/性能/服务/启动/连接/历史）+ 底部状态栏；0.1.0 六页签都出现，服务/启动/连接/历史为占位页（标注 0.2.0/0.3.0）；设置走 7 分类对话框（外观/启动与后台/组件/刷新/权限/语言/关于），不占页签。详见 `docs/wintask-ui-ux-spec.md`。

| 页面 | 0.1.0 内容 | 关键组件 |
|---|---|---|
| **进程**（默认） | 全宽表格 + Segmented「应用/树/列表」；默认列：名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况（估算）；列头汇总；语义热图；选中操作条 + 行悬停 `⋯`；双击/右键/Enter 打开默认 448 px 非模态详情 Sheet（0.1 420–480；0.2 可拖 360–640，≤860 px 底部抽屉） | 自研 `ProcessTable`；Shadcn Tooltip/ContextMenu/Sheet；`DrawingSurface`（热图/迷你图） |
| **性能** | 左侧 7 类资源列表（CPU/内存/磁盘/网络/GPU 每卡含核显/电池如有/NPU 条件显示 + 迷你图，0.2 可拖 188–360 px）+ 右侧概览/详情二级视图（图表 + 统计卡 / CPU 指令集与 C-State、内存插槽、磁盘健康与 SMART、网络适配器、GPU 引擎表、电池双图与详情）；硬件/电池详情用非模态 Sheet | `StreamingLineChart`/`DrawingSurface`；Shadcn Card/Badge/Tabs/Resizable |
| **服务 / 启动 / 连接** | 0.1.0 占位页（0.2.0 实现；原型为完整规划预览） | 占位页说明，不伪造数据 |
| **历史** | 0.1.0 占位页（0.3.0 实现，默认 7 天系统历史，可扩展 30 天；原型为只读预览） | 占位页说明 |
| **设置** | 7 分类对话框：外观/启动与后台/组件/刷新/权限/语言/关于 | Shadcn Form/Select/Switch/Dialog |

底部状态栏：左侧实时/最后更新/权限/源健康，右侧页面统计或主操作（进程页计数，性能页「打开资源监视器」，服务页「打开服务」等）；窄窗精简。左侧不使用全局导航；只有性能页内部是两栏结构。响应式与拖拽按 `docs/wintask-layout-and-drag-spec.md`；右键菜单按 `docs/wintask-context-menu-spec.md`。

### 7.2 视觉规范（Shadcn + Windows 11）

- 基础色：Shadcn Zinc/Slate 中性色；强调色 Blue/Violet（默认 Blue，跟随系统强调色可选）。
- 语义色：CPU 青、内存紫、磁盘琥珀、网络绿、GPU 玫红、NPU 橙；独立定义并保证色觉异常可辨。
- 字体：`Segoe UI Variable`（Win11）/`Segoe UI`（Win10）+ `Microsoft YaHei UI` 回退；数字等宽/tabular；正文 13–14 px，紧凑行高 28/32 px。
- 圆角：Shadcn `--radius` 0.5–0.625 rem；卡片/弹层用统一 token；不要每处自定义。
- 表面：Shadcn 卡片 + 细边框；Win11 窗口用 Mica（`WindowBackdrop.Mica`），Win10 用纯色/轻亚克力；不要大面积模糊/玻璃。
- 动效：功能性 120–200 ms；抽屉/面板滑入、列表排序/展开、图表过渡；遵循 `IReducedMotionPreference`；不做弹跳/弹簧干扰数据阅读。
- 暗色：`ShadcnTheme.SetDark(root, true)`；高对比度：token 覆盖 + 系统高对比检测；不要只用颜色传达状态（加图标/文字）。
- 空状态/错误状态/权限不足/不可用（N/A）都要有明确文案与下一步操作。

### 7.3 自研 `ProcessTable` 设计

**职责**：显示/排序/分组/树/选择/操作进程；不负责采集、诊断、规则。

**API 草案**：

```csharp
public sealed class ProcessTable : Component
{
    public IReadOnlyList<ProcessRow> Rows { get; set; } = [];
    public IReadOnlyList<ProcessColumn> Columns { get; set; } = [];
    public ProcessView View { get; set; } = ProcessView.Apps; // Apps | Tree | List
    public ProcessSort Sort { get; set; } = ProcessSort.NameAsc;
    public IReadOnlySet<ProcessKey> Selected { get; set; } = ...;
    public bool PauseOrderOnHover { get; set; } = true;
    public Action<ProcessKey, ProcessCommand>? OnCommand { get; set; }
    public Action<ProcessKey>? OnSelect { get; set; }
    public Action<ProcessSort>? OnSort { get; set; }
}
```

**实现要点：**

- **行虚拟化**：`Virtualizer`（固定 `ItemSize=RowHeight`，`Overscan=4`）或 `ItemsRepeater`（`ItemHeight=RowHeight`）；只实例化可见行 + 少量 overscan；行高 28/32 px 可选。
- **列模型**：`ProcessColumn` 枚举 + 元数据（标题、宽度、对齐、排序键、渲染器、是否可隐藏/可拖拽、默认顺序）；列顺序/宽度/可见性持久化到 `preferences.json`；表头拖拽换位；名称列冻结（左侧固定）。
- **单元格**：文本用 `Text.BindFormatted<T>`（零分配）；数字右对齐、tabular；图标用缓存的 `ImageSource`；热图/迷你曲线用 `DrawingSurface`（`DrawTile` + `InvalidatePaint(Rect)`，只画可见区域）；状态/徽章用轻量 `span`/`Badge`；避免每行创建重型组件。
- **排序**：稳定排序；`IComparer<ProcessRow>` 静态缓存；按实时列排序时每 1 s 重排一次；指针悬停/菜单打开时冻结顺序（恢复后重排），避免“行在脚下跳”。
- **分组与树**：应用/后台/Windows 分组（分组标题显示数量+合计，可折叠）；进程树用扁平化可见索引（`RowIndex[]`），展开/折叠按 `ProcessKey` 保持；搜索自动展开父级；分组/树不额外克隆行。
- **选择**：`HashSet<ProcessKey>` + Shift 范围；排序/刷新/分组变化后按 key 保留；窗口行/分组标题不参与选择；批量操作去重。
- **键盘**：方向键/PageUp/PageDown/Home/End；Enter 详情；Ctrl+F 搜索；Ctrl+K 命令面板；Alt+E/Delete 结束；Ctrl+C 复制；空格暂停刷新；F5 刷新。
- **无障碍**：每行 `role="row"`、单元格 `role="gridcell"`/`columnheader`，提供 `aria-label`/`aria-valuetext`（如“Chrome，CPU 12%，内存 800 MB”）；选择状态 `aria-selected`；UIA 树可读；高对比度颜色；Narrator 实测。
- **性能细节**：不要每行 `style` 内联随机值（破坏样式共享）；用静态 class + `data-*`；不要每行 `@key` 用索引；不要每帧改 `State<T>`；不要在 `OnScroll` 里 `Build()`；滚动用组件/引擎的 `ScrollController`；表格放进有界容器（`flex:1;min-height:0`），禁止无界 `ScrollViewer`。
- **测试**：Headless 渲染 1000 行固定快照；断言可见行数量、`BuildCount` 稳定、滚动帧耗时、UIA 名称、选择/排序/分组；黄金截图覆盖浅/深/高对比/200% DPI。

### 7.4 图表

- 大图：`AwAUI.Charts.StreamingLineChart` + `RingBufferSeries`（固定容量、按时间戳）；`ShowGridLines/ShowAxes`；`YMin/YMax` 动态量程；鼠标悬停/键盘探索（ChartBase 自带键盘数据点探索 [A1]）。
- 行内迷你曲线/热图：`DrawingSurface` 分块缓存；每个单元格只重绘自身小矩形；数据更新 1 s，动画 60 fps 由 `Motion`/`InvalidatePaint` 驱动，不触发 `Build()`。
- 避免：每帧 `ClipPath`+`StrokePath`、整容器旋转/缩放、宽 `VectorPath` 超过 MaskAtlas 页、每帧 `PushLayer(opacity)`；把慢变曲线预渲染到 2× `Bitmap` 再裁剪（官方性能指南）[A3]。
- 若 `StreamingLineChart` 实测不达标：用 `DrawingSurface` 自研 `TimeSeriesView`，复用缓冲/路径/画刷；仍走 AwAUI 渲染后端，不引入 SkiaSharp/WebView。

---

## 8. 历史黑匣子（SQLite 优先，不造自定义格式）

### 8.1 分层

| 层 | 粒度 | 保留 | 存储 | 内容 |
|---|---|---|---|---|
| Hot | 1 s | 10 min | 内存环形数组 | 所有进程核心指标（struct 数组，无分配） |
| Warm | 5 s | 默认 7 天；可配扩展保留至 30 天（上限 2 GB；7 天典型 ≤1 GB） | SQLite WAL | 系统指标 + Top-20 进程（可配 40/全部）+ 生命周期事件 |
| Cold | 1 min | 扩展保留超过 7 天的数据按分钟聚合 | SQLite 同库/聚合表 | 均值/极值/占用最高进程 |
| Events | 事件驱动 | 随历史保留策略（默认 7 天，可扩展） | SQLite | 进程启停、规则触发、告警、用户动作 |

### 8.2 Schema 草案

```sql
PRAGMA journal_mode=WAL;
PRAGMA synchronous=NORMAL;
PRAGMA temp_store=MEMORY;
PRAGMA busy_timeout=5000;

CREATE TABLE IF NOT EXISTS frames (
  ts INTEGER PRIMARY KEY,            -- Unix ms, 5s aligned
  cpu REAL, cpu_kernel REAL, mem_used INTEGER, mem_commit INTEGER,
  disk_read INTEGER, disk_write INTEGER, net_rx INTEGER, net_tx INTEGER,
  gpu REAL, npu REAL, battery REAL
);
CREATE TABLE IF NOT EXISTS process_samples (
  ts INTEGER NOT NULL,
  pid INTEGER NOT NULL,
  birth INTEGER NOT NULL,            -- 100ns creation time
  name TEXT, path_hash INTEGER,      -- 不默认存完整命令行/路径
  cpu REAL, mem_private INTEGER, mem_working INTEGER,
  io_read INTEGER, io_write INTEGER, net_rx INTEGER, net_tx INTEGER,
  gpu REAL, npu REAL, power REAL,
  PRIMARY KEY (ts, pid, birth)
) WITHOUT ROWID;
CREATE INDEX IF NOT EXISTS ix_proc_birth_ts ON process_samples(birth, ts);
CREATE TABLE IF NOT EXISTS process_lifecycle (
  birth INTEGER PRIMARY KEY, pid INTEGER, name TEXT, parent_birth INTEGER,
  start_ts INTEGER, end_ts INTEGER, exit_code INTEGER
);
CREATE TABLE IF NOT EXISTS events (
  id INTEGER PRIMARY KEY AUTOINCREMENT, ts INTEGER, kind TEXT, severity TEXT,
  process_birth INTEGER, payload TEXT   -- JSON, 源生成序列化
);
CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT);
```

- 单写线程，每 5 s 一个事务批量插入（Top-20 约 20 行/帧）；`PreparedStatement` 复用；读查询在后台线程；`CancellationToken`。
- 保留：按天删除旧帧/进程样本（`DELETE FROM ... WHERE ts < ?` 后 `PRAGMA incremental_vacuum` 或按日分库）；空间上限 2 GB；UI 显示实际占用。
- 7 天后聚合：`INSERT INTO frames_minute SELECT ... GROUP BY ts/60000`；删除原始帧。
- 导出 `.wtrace`：ZIP（`manifest.json` + `history.sqlite` + `schemaVersion` + SHA-256）；导入只读打开；脱敏选项（命令行/用户名/路径）。
- 隐私：默认不存命令行、用户名、连接地址；只存 `path_hash`/进程名；可选开启详细记录。

### 8.3 为什么不用自定义 LZ/二进制格式

自研历史二进制格式需要处理版本演进、量化、尾部/索引文件、CRC、断尾恢复与旧版本兼容，维护成本高。我们 v1 用 SQLite：
- 写入/查询/恢复由 SQLite 保证；WAL 崩溃安全；
- 第三方可用 SQLite 工具直接看；导出/导入简单；
- 先测量 SQLite 的写放大/文件大小；若 30 天/2 GB 内满足，不换；若不够，再考虑列式压缩或分块，而不是一开始造格式。

---

## 9. 诊断引擎（Why Slow）

### 9.1 模型

```csharp
public sealed record Diagnosis(
    DiagnosisKind Kind, Severity Severity, string Title, string Summary,
    ProcessKey? Culprit, IReadOnlyList<Evidence> Evidence,
    IReadOnlyList<SuggestedAction> Actions, double Confidence,
    MetricAvailability Availability, long SinceTs);

public interface IDiagnosisRule
{
    string Id { get; }
    ValueTask<IReadOnlyList<Diagnosis>> EvaluateAsync(DiagnosisContext ctx, CancellationToken ct);
}
```

- `DiagnosisContext`：当前 `Snapshot`、10 min 热环、30 天历史查询接口、进程树、连接、WCT 结果（按需）、规则配置。
- 规则（本地、确定性、可单测）：
  1. **CPU 饱和**：总 CPU ≥85% 持续 ≥10 s，或单核 100% 且前台等待；Top 进程贡献 ≥50%；区分编译/杀毒/游戏（进程名+持续时间+前台窗口）。
  2. **内存压力**：可用 <5%、提交比 >90%、硬缺页上升；Top 私有工作集增量；压缩/页面文件说明。
  3. **磁盘慢**：平均响应 >20 ms 且队列 >2，或活动时间 >90% 且吞吐低；Top I/O 进程；System 元数据 I/O 单独说明。
  4. **应用挂起**：窗口未响应 + WCT 链（线程→对象→线程/进程）；显示阻塞点。
  5. **GPU/NPU 瓶颈**：最忙引擎持续高 + 显存压力；Top 进程；区分 3D/计算/视频/Neural。
  6. **网络**：吞吐/连接异常；VPN/WFP 归属未知时明确标注。
  7. **电源/热**：频率低于基频 + 温度/功耗限制（需传感器；无则 N/A）。
  8. **泄漏**：句柄/子进程/残留进程（基于阈值，并给出增长曲线/建议/忽略）。
- UI：`DiagnosisStrip` 默认最多 3 张卡；点击证据跳转对应进程/页面/历史时刻；动作按钮带预览与确认；置信度/数据可用性明确。

### 9.2 差异化定位

常见任务管理器提供历史事件和泄漏提示，但缺少确定性因果诊断；外部 AI 工具只能自行推理。WinTask 把“为什么慢 + 证据 + 动作 + 验证”做成本地一等公民，**不依赖云/AI**；MCP 只是额外出口。

---

## 10. 安全、权限与任务管理器替换

| 项 | 方案 |
|---|---|
| UI 权限 | 默认中等完整性；不默认管理员；`RequireAdministrator` 只在需要时提示 |
| 提权 | 单 `WinTask.exe --elevated-helper` 子模式按次 UAC；校验调用者、命令白名单、`ProcessKey`、参数、确认 nonce；不常驻、不监听网络；v1 不做 LocalSystem 服务 |
| 可选服务 | v1.5 才考虑：只做持续历史/规则/告警，窄权限；动作类仍需提权；ACL/SID/完整性校验；可一键卸载 |
| 驱动 | v1 不做；CPU/主板温度、内存时序、GPU 实测瓦数等不做；SMART/磁盘健康在标准 IOCTL 可得时纳入 0.1.0，否则 `—`；不做内存读写/注入；不查询厂商存储驱动 |
| 进程操作 | `ProcessKey` 核验（`GetProcessTimes`）；关键进程/`dwm`/自身硬保护；冻结进程拒绝暂停/恢复；Realtime 需确认；结束前影响预览 |
| 替换 TM | IFEO `Debugger` → `WinTask.exe --launcher`；启动器设 `HIGH_PRIORITY_CLASS`、安全模式回退原生 `taskmgr.exe`、自检、冲突检测；不删除 `taskmgr.exe`；Program Files 受保护目录；一键恢复；AV 误报说明与热键替代 |
| 更新 | 仅手动触发；只连官方 HTTPS；清单 ECDSA P-256/SHA-256 + 安装包 EV Authenticode；失败即拒并保留旧版；支持密钥轮换/吊销；不启用第三方代理 |
| 隐私 | 零遥测；默认离线；日志脱敏（不写命令行/账户/URL 参数）；MCP 默认关闭、只读、字段过滤；崩溃转储本地预览后手动发送 |
| 供应链 | 中央包管理 + `packages.lock.json`；`dotnet list package --vulnerable`；SBOM；可复现构建；EV 签名 |

---

## 11. 项目约定：避免“补丁式代码”

| 禁止/避免 | 原因 | 正确做法 |
|---|---|---|
| UI 里直接 P/Invoke / `Microsoft.Win32` | 难测、难替换、线程/权限混乱 | 全部放 `WinTask.Windows`，通过端口接口注入 |
| 用 DataGrid 字符串绑定/反射 | AOT 裁剪、IL2070、性能不可控 | 自研 `ProcessTable`，委托/枚举列；源生成 |
| 混用 Shadcn/Fluent/其他UI风格 | 双设计系统、样式冲突 | 只选 Shadcn；需要新组件时用 AwAUI 原语组合 |
| 在 16 ms 定时器/OnScroll 改 `State<T>` | 触发 Build/CSS/布局，掉帧 | `DrawingSurface.InvalidatePaint`、`SetStyleOverride`、`Motion`、`Peek()`、`Reactive.Batch` |
| 每采样/每帧 LINQ、闭包、字符串拼接 | GC 抖动 | `Span`/`ArrayPool`/`FrozenDictionary`/`ISpanFormattable`/缓存 |
| `async void`、`.Result`/`.Wait()`、`Task.Run` 包裹同步 IO | 死锁/线程池饥饿 | async 全链路、`ConfigureAwait(false)`、专用采样线程、`Channel` |
| `DllImport`、`dynamic`、`Type.GetType`、反射 DI | AOT/裁剪/性能 | `LibraryImport`/CsWin32、`GeneratedComInterface`、显式组合根、源生成 JSON |
| 业务规则写在 `.awaui` 事件里 | 无法单测/复用 | 纯 `WinTask.Domain/Engine`；UI 只发命令/展示 |
| EF Core / 反射 ORM | 启动、AOT、性能 | 原生 SQLite ADO.NET + 手写映射 |
| 第一版自定义历史压缩格式 | 维护/兼容成本 | SQLite WAL；先测量再优化 |
| 修改 AwAUI 源码/在页面里打补丁 | 升级即冲突 | 只用公共 API；缺口封装到 `WinTask.UI/Compat` 并登记删除计划；优先上游 issue/PR |
| 默认服务/驱动/管理员 | 信任/AV/安全风险 | 按需 UAC；服务/驱动 opt-in、窄权限、可卸载 |
| 硬编码颜色/尺寸/字符串 | 主题/i18n/高对比失效 | 语义 token、`locales`、布局 token |
| 大文件/大组件 | 审查/回归成本 | 文件 ≤ 600–800 行；按 feature 切分；纯逻辑抽离 |

---

## 12. 测试与性能验证

| 层级 | 内容 | 工具 |
|---|---|---|
| 单元 | Domain/度量/诊断/规则/历史编解码/排序/选择 | TUnit；固定快照夹具 |
| Headless UI | 组件交互、键盘、焦点、选择、排序、弹层、UIA 语义 | `AwAUI.Headless`；`RunFrame()`；`BuildCount` 断言 |
| 视觉回归 | 浅/深/高对比/200% DPI/中文长文本/空状态 | Headless 截图 + 黄金图；只存小范围 |
| Windows 集成 | 真实 NT/ETW/PDH/SCM/Task Scheduler/Restart Manager/WCT | 一次性 VM（Win10 22H2 / Win10 LTSC 2021 / Win11 24H2/25H2 + 最新正式版，x64） |
| 性能 | 启动、快照、UI tick、滚动、图表、内存、历史写入 | `BenchmarkDotNet` + 窗口探针 + PerfView/`dotnet-counters` |
| AOT | `dotnet publish -p:PublishAot=true`；干净机器启动；无反射缺失 | CI + VM 冒烟；检查 trim/AOT warnings |
| 稳定性 | 72 h soak、句柄/内存增长、长时间历史写入、休眠/唤醒、RDP/软件渲染 | 自动化脚本 + 日志 |
| 无障碍 | Narrator/NVDA、键盘全路径、高对比、文本缩放 | 手动 + UIA 自动化 |
| 安装/替换 | 安装/升级/卸载/服务更新/替换/恢复/安全模式/AV 拦截 | VM 冒烟；不删除 taskmgr.exe |
| 安全 | 提权助手参数校验、IPC ACL、日志脱敏、依赖漏洞 | 威胁建模 + 审计 + `dotnet list package --vulnerable` |

---

## 13. 路线图

> 路线图以 `docs/wintask-task-list.md` 的 0.1.0 / 0.2.0 / 0.3.0 / 0.4.0 / 1.0.0 版本体系为准；以下 Phase 为工程阶段估算。Phase 0 的性能数字是早期验证门槛，正式发布门禁以 G-01/G-04/G-06 为准（冷启动 ≤400 ms、空闲工作集 ≤80 MB 目标 60 MB、空闲 CPU 平均 ≤0.2% 单核）。

| 阶段 | 周期 | 交付 | 退出标准 |
|---|---|---|---|
| **Phase 0 技术验证 / 脚手架** | 4 周 | `WinTask.slnx` + 依赖锁定 + CI 基线；AwAUI NativeAOT 壳；自研 `ProcessTable` 1000 行；StreamingLineChart/DrawingSurface；NT 快照 + CPU/内存；PDH GPU；ETW 网络 spike；SQLite 历史 spike；UIA/IME/Mica/托盘/热键；IFEO 替换原型 | 冷启动 ≤500 ms（Phase 0 临时门槛）；RAM ≤100 MB（Phase 0 临时门槛）；1000 行 60 fps；快照 ≤10 ms/600 进程；中文 IME/搜索/UIA 可用；AOT 无阻断；`0.1-000` 完成 |
| **Phase 1 → v0.1.0 最小日用核心** | 10–12 周 | 现代壳层/命令面板/设置 7 分类/响应式；进程三视图/动作/列/详情；性能页概览/详情 + 硬件/电池详情（含标准 IOCTL SMART）；托盘/全局热键；替换向导；W-Pulse 图标；zh/en；EV 签名；手动更新；Win10/11 x64 | 0.1.0 全部 P0 验收通过；G-01～G-08 全通过；72 h soak；安装/卸载/恢复通过 |
| **Phase 2 → v0.2.0 完整替代 TM** | 8–10 周 | 服务/启动项/连接/文件占用；完整列管理/列换位/Sheet 与侧栏分隔线/窗口操作；桌面/任务栏监控组件；性能不回退 | 0.2.0 P0 验收通过；性能 G-01 不回退；无新增服务/驱动 |
| **Phase 3 → v0.3.0 历史与诊断** | 8–10 周 | 历史默认 7 天（可扩展 30 天/2 GB）；Why Slow；WCT；签名/哈希；进程转储/UAC 虚拟化；CLI/JSON；`.wtrace` 导出/导入；规则/泄漏提示 | 0.3.0 P0 验收通过；8 个典型场景根因命中 ≥80%；7 天 soak；AOT 发布通过 |
| **Phase 4 → v1.5+ 平台化** | 后续 | 可选服务；可选内核驱动方案/硬件传感器专家包（需单独评估授权）；远程/Agent；ADMX/审计/企业；更多语言；ARM64 | 企业试点；服务安全评审；AV 误报率 <1% |

**团队假设**：3–4 人核心（Windows/系统 1、C#/AwAUI UI 1、测试/安全 1、产品/设计 0.5）；AI 代理辅助但人类审查权限/互操作/发布。

---

## 14. 风险清单

| 风险 | 概率 | 影响 | 缓解 |
|---|---|---|---|
| AwAUI 0.x API 变动/缺陷 | 高 | 中 | 锁版本；UI 隔离；公共 API 组合；上游 issue/PR；Phase 0 全面验证 |
| AwAUI Windows 后端在特定机器/驱动/IME/多屏异常 | 中 | 高 | VM/真机矩阵；软件回退；不依赖私有 API；保留 `--software` 诊断 |
| NativeAOT 与 ETW/Task Scheduler COM/SQLite 不兼容 | 中 | 高 | Phase 0 逐项 spike；`LibraryImport`/`GeneratedComInterface`；必要时原生 ETW/TDH 消费者；不用反射 |
| 自研 ProcessTable 工作量大/无障碍难 | 中 | 中 | 先做最小列/排序/选择/虚拟化；复用 AwAUI 原语；Headless 测试；UIA 早期验证 |
| 性能不达标（RAM/启动） | 中 | 高 | NativeAOT/裁剪/对象池/缓存上限；减少启动路径；必要时简化首页/延迟加载硬件页 |
| 替换 TM 被 AV 拦截 | 高 | 中 | 不默认开启；文档/恢复/热键替代；EV 签名；与 AV 厂商沟通；安全模式回退 |
| 权限/提权助手被滥用 | 中 | 高 | 按次 UAC、命令白名单、调用者校验、审计；无持久服务 v1 |
| 范围蔓延（硬件传感器/多语言/远程） | 高 | 中 | 非目标清单；P0 门禁；硬件/远程后置 |
| 单维护者/AI 生成代码质量 | 中 | 中 | 2+ 维护者；代码审查；架构测试；AOT/静态分析；真实 VM 测试 |

---

## 15. 未来 14 天行动清单

1. 用 AwAUI 0.3.0-preview.2 建 `WinTask.Desktop` 壳（Shadcn + NativeAOT），测冷启动/内存/首帧。
2. 实现 `ProcessTable` 最小版（1000 行虚拟化、排序、选择、列宽、键盘、UIA 基本属性），测滚动帧时间。
3. 写 NT 快照 P/Invoke 原型（`LibraryImport`）：进程/CPU/内存/创建时间；与 `Get-Counter` 对照。
4. 写 PDH GPU 与 ETW 网络 spike；验证 AOT/权限/回退。
5. 写 SQLite 历史写入 5 s 帧原型；测 30 天模拟数据大小/查询延迟。
6. 验证 AwAUI UIA（Narrator）、中文 IME、Mica、托盘、全局热键、200% DPI、软件渲染。
7. 跑 Windows 任务管理器同机基准，产出 Phase 0 数据；决定是否继续当前渲染/UI 栈。
8. 输出 P0 规格与验收表；启动 EV 证书/签名流程。

---

## 附录 A：来源

| 编号 | 来源 | 用途 |
|---|---|---|
| A1 | `C:\dev\GitHub\AwAUI\README.zh-CN.md`、`README.md` | 定位、包、AOT、平台、构建、示例 |
| A2 | `https://awaui.com/docs/architecture`、`https://awaui.com/docs/rendering.md` | 分层/渲染管线/软件回退/DisplayList/性能模型 |
| A3 | `https://awaui.com/docs/concepts/high-performance-components.md` | 零重建、Virtualizer、DrawingSurface、图表/缓存/虚拟化指南 |
| A4 | `https://awaui.com/docs/fluent-datagrid.md` | DataGrid/TreeDataGrid 能力与限制 |
| A5 | `https://awaui.com/docs/platforms.md` | 平台支持矩阵与验证要求 |
| A6 | `https://awaui.com/docs/concepts/platform-services.md`、`docs/platform-services.md` | Windows 平台服务（托盘/热键/通知/剪贴板/文件选择） |
| A7 | `https://awaui.com/docs/native-aot.md`、`docs/deployment/desktop-packaging.md` | NativeAOT/裁剪/发布/打包 |
| A8 | `C:\dev\GitHub\AwAUI\build\TargetFrameworks.props`、`Directory.Build.props`、`global.json` | net10/net11、AOT/裁剪、0.3.0-preview.1、SDK 11.0.100 |
| A9 | `https://awaui.com/docs/shadcn-overview.md` | Shadcn 组件/主题/Token/Class vs class/Cn/CVA |
| A10 | `C:\dev\GitHub\AwAUI\templates\awaui-app\AwAUIApp.csproj`、`Program.cs` | 0.3 包组合、Shadcn/其他UI风格 初始化方式 |
| A11 | `C:\dev\GitHub\AwAUI\tests\AwAUI.Performance\README.md`、`tests\AwAUI.DrawingPerformance\README.md` | 性能基准方法与范围 |
| A12 | GitHub API（`AwAUI/AwAUI`、`AwAUI/AwA.其他UI风格`，2026-12-20） | 创建时间/stars/forks/issues/许可 |
| A13 | NuGet API（`AwAUI.*`、`AwAUI.其他UI风格` 版本列表，2026-12-20） | 0.2.26 稳定版、0.3.0-preview.1、其他UI风格 0.1.17/0.3 preview |
| A14 | `AwAUI.其他UI风格` NuGet README/nuspec（`awaui.arc.0.1.11.nupkg`） | 其他UI风格 61 包/120+ 组件/OKLCH/弹簧/主题/包结构 |
| A15 | `src\Windows\AwAUI.Win32\Win32Platform.cs:118`、`Win32Window.cs:165-210,494-497`、`Win32TextInput.cs:10-20`、`Desktop\Win32TrayIcon.cs`、`Desktop\Win32GlobalHotKeyService.cs`、`Accessibility\Win32AccessibilityBridge.cs` | UIA 初始化/DPI/Mica/IME/托盘/热键 |
| A16 | `https://awaui.com/docs/themes-tokens.md` | 主题/Token/Fluent/Shadcn 语义变量 |
| A17 | `https://awaui.com/docs/testing.md`、`https://awaui.com/llms/rules.txt` | Headless 测试、性能规则、反幻觉规则 |
| A18 | 本机 `dotnet --list-sdks`（11.0.101 已安装） | .NET 11 可用性 |
| A19 | `docs/wintask-ultimate-analysis.md` | 产品/竞品/差异化/验收标准 |
| A20 | `https://awaui.com/docs/cli`（2026-12-20） | AwAUI CLI 定位（非构建必需）、安装、命令、CI 用法、限制 |
| A21 | `https://awaui.com/llms.txt`（2026-12-20） | AI 上下文分包、`rules.txt`/`shadcn`/`visuals` 等索引、反幻觉规则、性能护栏 |
| A22 | `C:\dev\GitHub\AwAUI\src\tools\AwAUI.Cli\AgentCommand.cs`、`.agents\skills\awaui-debug\SKILL.md` | `awaui agent init` 安装内容与 `awaui-debug` 调试/验证流程 |

---

*方案完。核心决策：**AwAUI + Shadcn + 自研 ProcessTable + NativeAOT + SQLite 历史 + 本地诊断引擎；UI 风格选 Shadcn，不选 其他UI风格；先 Phase 0 实测再锁定版本与性能目标。***
