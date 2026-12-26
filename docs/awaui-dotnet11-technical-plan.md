# 基于 AwAUI + C# / .NET 11 的 WinTask 最优技术方案

**高性能、漂亮、专业、可完全替代 Windows 任务管理器的极致产品**

| 项目 | 内容 |
|---|---|
| 文档版本 | v2.3（2026-12-24，对齐 0.3.0 实现：六页签全部启用、13 分类设置、历史/诊断/CLI/MCP、单文件内嵌 SQLite、友好名称/分组/32 位徽章、清理与更新策略、实测性能数据） |
| 技术栈 | C# 15 / .NET 11 / AwAUI 0.3.25 / NativeAOT / Windows 10 22H2+ & Windows 11 23H2+ / x64 首发、ARM64 后续 |
| 关联文档 | `docs/wintask-ui-ux-spec.md`、`docs/wintask-context-menu-spec.md`、`docs/wintask-layout-and-drag-spec.md` |
| 结论摘要 | **AwAUI 可用且适合做 WinTask；UI 只使用 Shadcn 一套组件栈。** 用 AwAUI 的 Shadcn 组件 + 自研虚拟化 `ProcessTable` + AwAUI Charts/DrawingSurface，以原生级的数据正确性标准用 C# 实现，NativeAOT 发布。 |

---

## 0. 结论先行

### 0.1 五个判断

1. **AwAUI 适合作为 WinTask 的 UI 层**：纯 C# 自绘、D3D11 + 软件回退、CSS/Tailwind v4、NativeAOT、Shadcn 组件、Charts、UIA/IME/Mica/托盘/全局热键。`.awaui` 在构建期编译成 C#，不依赖嵌入网页引擎或运行期标记/反射加载，对裁剪和 AOT 友好。
2. **AwAUI 仍是 0.x，按可替换 UI 层治理**：当前锁定 **0.3.25**（ADR-0057，此前 0.3.11 见 ADR-0027、0.3.8 见 ADR-0026、0.3.6 见 ADR-0022），**不能把领域逻辑、数据采集、历史格式绑死在 AwAUI 上**；升级必须重跑构建、测试、AOT、性能与视觉验证。
3. **UI 风格采用 Shadcn 单一组件栈**：任务管理器是长时间盯盘的数据密集型专业工具，需要中性、克制、高对比、可预测的界面；Shadcn New York v4 的语义 token + Tailwind v4 + 组件更合适。**不混用其他组件栈或主题体系**，视觉细节通过自有 token 收敛。
4. **AwAUI DataGrid / Shadcn DataTable 不直接当核心进程表**：DataGrid 是扁平表、单列排序、无分组/筛选/列重排、统一行高，字符串绑定依赖运行期反射；Shadcn DataTable 是轻量声明式表格。**必须自研一个一等公民 `ProcessTable` 组件**（最终采用 DOM 表头 + 原生滚动 + `DrawingSurface` 自绘表体 + 语义镜像，见 ADR-0010），一次做对，不修改 DataGrid。
5. **性能目标要用 NativeAOT + 自研表格 + 零重建渲染来兑现**：Phase 0 先验证冷启动 ≤ 500 ms（目标 300 ms）、空闲工作集 ≤ 100 MB（目标 60 MB）、1000 行 60 fps、快照 ≤ 10 ms/600 进程；不达标就砍功能或调整渲染策略，不靠后期打补丁。

### 0.2 推荐技术栈（一页看清）

| 层 | 选型 | 说明 |
|---|---|---|
| 语言/运行时 | **C# 15 / .NET 11**（`net11.0`，`runtime-async=on`） | SDK 11.0.101 由 `global.json` 固定 |
| UI 框架 | **AwAUI 0.3.25**（ADR-0057） | `Directory.Packages.props` + `packages.lock.json` 锁定；升级须重跑验证 |
| UI 风格/组件 | **AwAUI.Shadcn + AwAUI.Tailwind + AwAUI.Icons.Lucide** | New York v4 语义 token、Tailwind v4、Lucide 图标 |
| 自绘/图表 | **AwAUI.DrawingSurface + AwAUI.Charts（StreamingLineChart）** | 进程表热区/迷你曲线用 DrawingSurface；大图用 Charts 或自绘 |
| 进程表 | **自研 `ProcessTable`（DOM 表头 + 原生滚动 + `DrawingSurface` 自绘可见行，ADR-0010）** | 不用 DataGrid / Shadcn DataTable 做核心表 |
| 发布 | **NativeAOT + 单文件 + win-x64 / win-arm64** | 冷启动/体积/无 JIT；`InvariantGlobalization=false`（中文格式） |
| Windows 互操作 | **`LibraryImport` 源生成 + `GeneratedComInterface`** | 不用 `DllImport`；AOT/trim 安全；`unsafe` 只留在 `WinTask.Windows` |
| 采集 | NT API + ETW + PDH + D3DKMT + SCM + Restart Manager + WCT | 不用 WMI；一次快照 + 按需深挖；详见第 5 节 |
| 历史存储 | **SQLite WAL**（`Microsoft.Data.Sqlite` + `SQLitePCLRaw`，0.3.0） | 先简单可靠；不写自定义 LZ 格式；`.wtrace` 为导出 ZIP |
| 序列化 | **System.Text.Json 源生成** | 设置、历史导出、MCP；不用反射序列化 |
| 并发 | **`Channel<T>` + 不可变快照 + 专用采样线程 + `PeriodicTimer`/`TimeProvider`** | UI 永不阻塞；热路径零/低分配 |
| 测试 | **TUnit + AwAUI.Headless + 黄金截图 + 性能探针 + AOT 冒烟** | 逻辑、UI、性能、AOT 分层验证 |
| 开发/CI 工具 | **AwAUI CLI（可选便利层）+ .NET SDK** | 构建不依赖 CLI；用 `awaui check`/`format --check` 做诊断与 CI 门禁 |
| 打包/更新 | **单文件 `WinTask.exe` + `SHA256SUMS.txt` + GitHub Releases 校验/回滚更新**（ADR-0020/0031） | 单一 WinTask.exe 拓扑；启动延迟检查可配置（默认 15 s，可关闭）+ 关于页手动检查；未签名构建需确认；IFEO 替换单独处理；EV Authenticode 待证书 |
| 许可 | AwAUI / Lucide / .NET 等采用 MIT/ISC 类宽松许可 | 可商用；保留 NOTICE；不复制不兼容许可代码 |

---

## 1. AwAUI 能力与约束

### 1.1 技术事实

| 项 | 数据 |
|---|---|
| 项目 | `AwAUI/AwAUI` |
| 许可 | MIT |
| 当前版本 | 0.3.25（项目按 ADR-0057 锁定） |
| 目标框架 | `net10.0;net11.0`，`IsAotCompatible=true`，`IsTrimmable=true`；C# 15 / runtime-async（net11） |
| 代码结构 | 核心分层：Foundation / Graphics / UI / Render / Platform / Hosting / CSS / Layout / Text / Charts / Controls / Shadcn / Win32 / RHI |
| 渲染 | 纯 C# 自绘；Windows 首选 D3D11，失败回退软件光栅；DXGI SwapChain；文字 CPU 栅格 + 图集 |
| 平台 | Windows 为主路径，同时支持其他平台；WinTask 只在 Windows 10/11 实现 |
| Windows 能力 | Win32 窗口、Per-Monitor V2 DPI、Mica/Acrylic、自定义标题栏、IMM32 IME、托盘、全局热键、通知、剪贴板、文件对话框、UIA 无障碍桥 |
| 组件 | Shadcn 组件集；DataGrid/TreeDataGrid；Charts（含 StreamingLineChart）；Lucide 图标；Headless 测试平台 |
| 文档/工具 | `.awaui` 编译器、`awaui` CLI、IDE 插件、F12 DevTools、热重载、Headless 截图 |
| 已知限制 | Windows 生产支持仍需真实硬件/缩放/IME/无障碍/多显示器验证；0.3 API 可能调整；DataGrid 有反射绑定/扁平限制 |

### 1.2 适配任务管理器的优势

- **原生、自绘、非嵌入网页引擎**：启动/内存/渲染可控；D3D11 可用，远程桌面/虚拟机自动回退软件渲染。
- **AOT 友好**：`.awaui` 构建期编译成 C#，没有运行时 XAML 解析/反射；NativeAOT 可裁剪。
- **CSS/Tailwind v4 + 语义 token**：复杂桌面 UI 的样式可维护；Shadcn 提供 Dialog/Sheet/Command/ContextMenu/Tooltip/Resizable/Tabs 等，覆盖任务管理器壳层。
- **性能原语齐全**：`Virtualizer`、`ItemsRepeater`、`DrawingSurface`（分块缓存/批量绘制）、`[State]`/`[Motion]` 零重建视觉槽、`Text.BindFormatted<T>`、`Reactive.Batch`、`SetStyleOverride` 等，正好对应“进程表 + 实时曲线 + 高频刷新”。
- **Windows 集成齐全**：UIA 桥、IME、Mica、托盘、全局热键、通知，避免自己从零实现 Win32 UI 层。
- **可测试性**：`AwAUI.Headless` 提供确定性时间/输入/剪贴板/截图；F12 DevTools 可检查元素树/样式/布局/渲染。
- **MIT 许可**：商用、修改、分发都友好。

### 1.3 必须正视的风险

| 风险 | 证据 | 影响 | 应对 |
|---|---|---|---|
| **0.x API 变动** | 0.3 迁移已废弃若干旧入口 | 升级可能改代码；发布稳定性 | 当前按 ADR-0057 锁定 0.3.25（此前 ADR-0027 锁定 0.3.11、ADR-0026 锁定 0.3.8、ADR-0022 锁定 0.3.6、ADR-0012 锁定 0.3.3）；升级须重跑构建/测试/AOT/性能/黄金截图/英文扫描复验；`Directory.Packages.props` + `packages.lock.json` 锁死 |
| **Windows 生产验证仍不完整** | 平台文档要求真实硬件验证缩放/IME/无障碍/多显示器 | 任务管理器必须覆盖 Win10/11、x64/ARM64、高 DPI、RDP、多屏 | 真机/VM 矩阵；软件回退；每个版本跑 UIA/IME/DPI 回归 |
| **DataGrid 不适合核心进程表** | 扁平、单列排序、无分组/筛选/列重排、统一行高、字符串绑定反射 | 性能/AOT/交互受限 | 自研 `ProcessTable`；只借鉴其 `Virtualizer`/`SelectionModel` 思路 |
| **自绘 UI 无障碍需验证** | Win32 UIA 桥存在，但需真实屏幕阅读器/高对比验证 | 政企/无障碍采购门槛 | 进程表用语义行/单元格 + UIA 属性；自动化测试 + 屏幕阅读器手测 |
| **IME 目前是 IMM32，TSF 后续** | 框架实现限制 | 个别输入法/高级候选窗行为可能不同 | 用常见中文输入法测试搜索框；保留回退 |
| **框架自身性能需实测** | 官方基准环境与 Windows 目标机不同 | 不能假设性能达标 | 用窗口探针和性能诊断工具实测启动、表格滚动、图表、内存 |
| **0.3 包布局变化** | `AwAUI.Desktop.App` 包组合随版本变化 | 依赖组合易错 | 当前基线使用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 单入口组合；固定版本与包清单；CI 锁 `packages.lock.json` |

### 1.4 AwAUI CLI（开发便利层）

**结论：`awaui` CLI 不是构建/运行的硬依赖；正常 `dotnet build` 会由构建集成自动编译 `.awaui`。** CLI 仅用于提前诊断、格式化、调试与组件管理，WinTask 应用自身保持离线运行。

**安装（开发机，需 .NET SDK 10 或 11，需联网）**

```powershell
dotnet tool install --global AwAUI.Cli
awaui --version
```

**本项目会用到的命令**

| 场景 | 命令 | 说明 |
|---|---|---|
| 初始化配置 | `awaui init --style new-york --css Styles/app.css --components Components/Ui` | 生成 `awaui.json` 与样式/组件目录；路径按 `WinTask.UI` 实际布局调整 |
| 新建原型 | `awaui new ... -t awaui-app --framework net11.0 --ui shadcn` | 仅验证/脚手架；正式解决方案按架构文档 `WinTask.slnx` 组织 |
| 组件复制 | `awaui add <component>` / `awaui add --list` | 默认优先用 NuGet `AwAUI.Shadcn` 包，只有需要本地定制时才 `add`，并记录来源与版本 |
| 本地开发 | `awaui dev <project>` / `awaui watch <project> -- --software` | 先诊断再 `dotnet watch`；热更新只覆盖部分变更，不支持时需重启 |
| 调试验证 | `awaui debug snapshot/inspect/verify/logs` | 改前快照、改后 `verify --since <revision>`；截图/日志可能含隐私数据，只留本地 |
| 诊断 | `awaui check <path>` | 只跑 `.awaui`/CSS 诊断，不构建；有错误退出码 1 |
| 格式化 | `awaui format <path>` / `awaui format --check <path>` | `--check` 有未格式化文件退出码 2 |
| 编译查看 | `awaui compile <file>` | 仅诊断/查看生成 C#；常规开发不需要手动编译 |
| 构建 | `awaui build <project>` | 先诊断再 `dotnet build`；`--check-only` 只诊断 |

**CI 门禁建议**

```powershell
awaui format --check .
awaui check .
dotnet build -c Release
dotnet test
```

CI 不跑 `awaui dev`/`watch`（需要交互与热重载基础设施）；`check`/`format --check` 作为快速诊断前置，正式编译仍由 `dotnet build` 完成。

---

## 2. UI 风格与组件基线：Shadcn

**主 UI 栈：`AwAUI.Shadcn` + `AwAUI.Tailwind` + `AwAUI.Icons.Lucide`；只使用 Shadcn 一套组件栈。**

- 视觉方向：New York v4 语义 token + Tailwind v4 + Lucide 图标，保持中性、克制、高对比、可预测，适合长时间盯盘的专业工具。
- 壳层组件：Tabs、Command（Ctrl+K）、Dialog/AlertDialog（确认结束/危险操作/设置）、Sheet（详情）、DropdownMenu/ContextMenu、Tooltip、Resizable（详情面板/侧栏分隔线）、Badge、Progress、ScrollArea；不使用全局 Sidebar 导航。
- 主题：语义 token `--background/--foreground/--card/--muted/--border/--primary/--destructive/--chart-1..5`；通过根节点语义属性与本地 `ShellStyles` token 统一浅/深/高对比/强调色（ADR-0011）；不硬编码颜色。
- 不混用其他组件栈或主题体系；组件未覆盖的交互用 AwAUI 公共原语组合自有组件（`ProcessTable`、图表、遮罩层）。

---

## 3. 产品定义与技术约束

### 3.1 定位

> **WinTask：热启动 150 ms 内、1 秒指出元凶、默认保留 7 天（可扩展至 30 天）可回放、默认不装服务/驱动、免费开源版即可完全替代任务管理器的 Windows 系统诊断台。**

- 平台：Windows 10 22H2 x64（19045）最低 / Windows 11 23H2+ 主力；x64 首发，ARM64 后续。
- 不做：跨平台（v1）、杀毒/清理/超频/内存修改/注入、默认内核驱动、默认常驻服务、云账户、遥测。
- 视觉：Shadcn + Windows 11 Mica/系统强调色；Win10 回退纯色/亚克力；深/浅/高对比；中文/英文一等公民。

### 3.2 非协商约束

1. **完全替代 TM**：进程/性能/服务/启动项/连接/文件占用/Wait Chain/dump/Efficiency/GPU/NPU/替换入口全部覆盖；不设独立“用户”页，用户与会话信息由进程详情 Sheet 承载。
2. **默认安全**：中等权限 UI；提权按需；无服务/无驱动默认；零遥测；默认不联网；EV 签名（证书可用时）；可复现构建。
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
│  ├─ WinTask.Performance/       # 自研性能探针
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

> 说明：当前按 ADR-0057 锁定 **AwAUI 0.3.25**；组合根使用 `AwAppBuilder.Create()` + `UseRenderer`（`--software`）/`UseRenderCacheOptions`/`UseTextEngine`（整形缓存 1024）+ `ConfigureHost` + `Run<WinTaskApp>(args)`，`Application.CreateMainView()/ConfigureMainWindow()` 提供主视图；生产不调用 `UseShadcnTheme()`（本地 `ShellStyles` + 根节点语义属性，ADR-0011）；Win11 使用 `WindowBackdrop.Mica`，Win10 回退纯色（`WindowBackdrop.None`）。版本差异封装在组合根，不散落到页面；升级须重跑验证并更新验证记录。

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
| 签名/哈希 | `WinVerifyTrust` + `CNG BCrypt` SHA-256 | 按需 | 标准用户 | 本地完成；外部哈希信誉查询仅可选（默认关闭） |
| 句柄/文件锁 | `SystemExtendedHandleInformation` + `DuplicateHandle` + `NtQueryObject`；Restart Manager `RmGetList` | 按需 | 管理员（跨用户） | 辅助进程 + 超时 + 部分结果；避免查询会阻塞的句柄名（转储路径不查） |
| 模块/DLL | `EnumProcessModulesEx` / PEB 读取 | 按需 | 管理员（跨用户/跨位数） | 只读；不做卸载/注入 |
| 线程/等待链 | 快照线程 + `OpenThreadWaitChainSession` / `GetThreadWaitChain`（WCT） | 按需 | 管理员 | 挂起/死锁分析；调用栈作为后续专家能力 |
| 服务/启动项 | SCM（`EnumServicesStatusExW` 等）；注册表 Run；Startup 文件夹；Task Scheduler COM（`ITaskService`）；Packaged 启动任务 | 按需/10 s | 标准/管理员按目标 | 计划任务用 `GeneratedComInterface` 源生成 COM，保证 AOT |
| 会话 | `WTSEnumerateSessionsExW` | 2 s/按需 | 标准用户 | 注销其他会话需管理员 |
| 内存转储 | `PssCaptureSnapshot` + `MiniDumpWriteDump` | 按需 | 管理员（跨用户） | 先快照再写，进程只暂停拍摄瞬间 |
| 硬件传感器（可选） | PDH/Energy Meter/D3DKMT；SMART 仅 `stornvme`/`storahci`/`atapi` | 按需 | 标准/管理员 | v1 不做内核驱动/内核传感器；不做厂商存储驱动查询 |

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
| 空闲工作集（无历史） | ≤ 100 MB（目标 60 MB） | `GetProcessMemoryInfo` + 窗口探针 |
| 可执行文件 | ≤ 40 MB | 发布产物（NativeAOT 单文件，0.3.0 实测 27,035,136 字节） |
| 历史存储（0.3.0） | 7 天典型 ≤1 GB；扩展 30 天上限 2 GB | SQLite 文件大小；0.3.0 典型库约 6 MB |
| 启动到可交互 | ≤ 1 s | 窗口探针 |

> 说明：.NET + AwAUI 的托管运行时/渲染器有固定底噪，不能照搬原生实现的 45 MB 目标；先以 60–100 MB 为现实目标，再通过 NativeAOT、裁剪、缓存上限和对象复用压。若 Phase 0 实测工作集 > 120 MB 且无法优化，应评估更轻的渲染路径，而不是继续堆功能。

### 6.3 为什么不用 DataGrid / Shadcn DataTable 做核心表

- AwAUI `DataGrid`：扁平、单列稳定排序、无分组/筛选/列重排 API、统一行高、编辑行须引用类型、字符串绑定反射（IL2070）。
- Shadcn `DataTable`：轻量声明式 web 风格表，不是为 1000+ 行、热图、迷你曲线、树、冻结列、批量操作设计。
- 结论：**自研 `ProcessTable`**。这不是“重复造轮子”，而是任务管理器的核心竞争力和性能瓶颈；实测 `ItemsRepeater` 跳转帧 layout+paint 已约 33 ms，最终采用 DOM 表头 + 原生滚动 + `DrawingSurface` 自绘可见行 + 64 槽 UIA 语义镜像（ADR-0010），跳转 P95 降至 12.29 ms。

---

## 7. UI/UX 设计

### 7.1 页面结构

壳层采用现代无边框桌面壳层：**默认隐藏经典菜单栏**，标题栏整合品牌 + `Ctrl+K` 命令面板图标按钮 + 主题/设置/`⋯` 应用菜单 + 自绘窗口按钮（Win11 Mica，Win10 纯色回退）；保留“经典菜单栏”开关；六页签（进程/性能/服务/启动/连接/历史）全部启用 + 底部状态栏；设置走 13 分类对话框（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于），不占页签。详见 `docs/wintask-ui-ux-spec.md`。

| 页面 | 0.3.0 已实现内容 | 关键组件 |
|---|---|---|
| **进程**（默认） | 全宽表格 + Segmented「应用/树/列表」；默认应用身份+进程树分组（可选可执行文件名、分区/统一列表）；29 列可选，默认列：名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况（估算）；表头两行 54 px（汇总 + 标题/排序箭头）；语义热图；友好名称/服务主机名/浏览器子进程角色与 32 位徽章；所有列可点击排序、拖动换位、拖动边界调宽（无横向滚动条）；多选批量动作进入右键菜单（无覆盖搜索框的选中操作条）；详情 Sheet（360–640 px，≤860 px 底部抽屉）含签名/哈希、等待链、UAC 虚拟化、转储、泄漏提示、观察与窗口 | 自研 `ProcessTable`；Shadcn Tooltip/ContextMenu/Sheet；`DrawingSurface`（热图/迷你图）；`VisualProps` 纯合成拖拽 |
| **性能** | 左侧 7 类资源列表（CPU/内存/磁盘/网络/GPU 每卡含核显/电池如有/NPU 条件显示 + 迷你图，256–460 px 可拖，XL 340/L 304/M 276；资源卡可整卡拖动排序持久化）+ 右侧概览/详情二级视图（60/120/300 秒图表 + 悬停竖线/实际值 + 统计卡；CPU 指令集/C-State、内存 SMBIOS 插槽、磁盘健康/SMART、网络适配器、GPU 引擎表、电池双图与详情）；硬件/电池详情用非模态 Sheet | `StreamingLineChart`/`ChartAreaView`/`DrawingSurface`；Shadcn Card/Badge/Tabs/Resizable |
| **服务 / 启动 / 连接** | 服务 SCM 枚举/启停/重启/暂停恢复/启动类型/删除/转到进程/承载服务；启动项（Run 32/64、启动文件夹、应用包、计划任务）启停/删除与登录后 0–120 s 启动影响；IPv4/IPv6 TCP/UDP 连接、按应用分组与真实图标、隐藏系统连接、断开 IPv4 TCP；虚拟化固定行高表格与列宽持久化 | 虚拟化列表；Shadcn ContextMenu/Sheet；真实应用图标 |
| **历史** | 1 s 热层内存环 + 5 s 温层写入；7 天默认（可配 14/30 天、2 GB，超 7 天按分钟聚合含每分钟 Top 20）；KPI 5 卡、趋势图 + 事件时间线、Top 进程（20 行）与右侧 340 px 历史警告卡统一 820 px 高、回放、观察列表、`.wtrace` 导出与只读导入；历史警告悬停纯文字气泡 | `DrawingSurface` 趋势/sparkline；Shadcn Card/Tabs；虚拟化列表 |
| **设置** | 13 分类对话框：外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于 | Shadcn Form/Select/Switch/Dialog；规则编辑器 |

底部状态栏：左侧实时/最后更新/权限/源健康，右侧页面统计或主操作（进程页计数，性能页「打开资源监视器」，服务页「打开服务」等）；窄窗精简。左侧不使用全局导航；只有性能页内部是两栏结构。响应式与拖拽按 `docs/wintask-layout-and-drag-spec.md`；右键菜单按 `docs/wintask-context-menu-spec.md`。

### 7.2 视觉规范（Shadcn + Windows 11）

- 基础色：Shadcn Zinc/Slate 中性色；强调色 Blue/Violet（默认 Blue，跟随系统强调色可选）。
- 语义色：CPU 青、内存紫、磁盘琥珀、网络绿、GPU 玫红、NPU 橙；独立定义并保证色觉异常可辨。
- 字体：`Segoe UI Variable`（Win11）/`Segoe UI`（Win10）+ `Microsoft YaHei UI` 回退；数字等宽/tabular；正文 13–14 px，紧凑行高 28/32 px。
- 圆角：Shadcn `--radius` 0.5–0.625 rem；卡片/弹层用统一 token；不要每处自定义。
- 表面：Shadcn 卡片 + 细边框；使用本地 `ShellStyles` token（不加载完整生成版 Shadcn/Tailwind CSS，保留根节点 `data-aw-theme/base/accent` 语义属性）；Win11 使用 Mica，Win10 回退纯色（`WindowBackdrop.None`）；不要大面积模糊/玻璃。
- 动效：统一 token 120/160/180 ms 与标准/缓出曲线；页面切换与弹层入场 160 ms 一次，菜单/Toast/数据刷新即时；`减少动效` 为统一总开关（归零 CSS token、禁用 keyframes、跳过代码落位动画）；不做弹跳/弹簧干扰数据阅读。
- 暗色：根节点 `data-wt-dark`/`data-wt-contrast` 本地 token 与 `data-aw-theme="dark"` 语义属性；高对比度：token 覆盖 + 系统高对比检测；不要只用颜色传达状态（加图标/文字）。
- 空状态/错误状态/权限不足/不可用（N/A）都要有明确文案与下一步操作。

### 7.3 自研 `ProcessTable` 设计

**职责**：显示/排序/分组/树/选择/操作进程；不负责采集、诊断、规则。已按 ADR-0010 落地为「DOM 表头 + 原生滚动容器 + `DrawingSurface` 自绘可见行 + 64 槽可见行语义镜像」。

**实现要点（实测版）：**

- **行虚拟化**：不再用 `ItemsRepeater`；原生滚动容器 + 透明占位块负责滚动，`DrawingSurface` 只绘制可见行（初始约 24、最大 25 行；滚动仅 `InvalidatePaint` 不重建元素树）；行高 28/32 px 可选；可见行 DOM 语义镜像随滚动更新 `aria-posinset/setsize/selected/label`，槽位与 `rowIndex % 64` 绑定。
- **列模型**：`ProcessColumnKey` 枚举 + 元数据（标题、宽度、对齐、排序键、默认顺序）；列顺序/宽度/可见性持久化到 `settings.json`；全部列（含名称列）可点击排序、表头拖动换位（`VisualProps` 纯合成跟手 + FLIP 落位）、拖动边界调宽（左边界固定、右侧列让位）、双击复位、键盘与右键菜单；不设名称列冻结，无横向滚动条。
- **绘制**：`ProcessTablePainter` 直接绘制文本（`TextEngine.CreateLayout` + 512 项 FIFO 缓存）、语义热图胶囊、状态点/徽章、5 档电源条、真实应用图标（`PrivateExtractIconsW` 48 px + 异步有界缓存，回退字形）与选中/悬停/分组背景；数字右对齐、tabular。
- **排序**：列式索引稳定排序，N/A 最后；每 1 s 重排；指针悬停/菜单打开时冻结顺序（恢复后重排），避免“行在脚下跳”；排序 P95 1.24 ms。
- **分组与树**：应用/后台/Windows 分组（分组标题显示数量+合计，可折叠）；进程树用扁平化可见索引，展开/折叠按 `ProcessKey` 保持；搜索自动展开父级；视图行为 `ProcessViewRow` readonly struct，分组/树不批量克隆 `ProcessRow`。
- **选择**：`HashSet<ProcessKey>` + Shift 范围；排序/刷新/分组变化后按 key 保留；窗口行/分组标题不参与选择；批量操作去重。
- **键盘**：方向键/PageUp/PageDown/Home/End；Enter 详情；Ctrl+F 搜索；Ctrl+K 命令面板；Delete 结束；Ctrl+C 复制；空格暂停刷新；F5 刷新。
- **无障碍**：表头 `role="columnheader"`/`aria-sort`；可见行镜像 `role="row"` + `part=item` + `aria-posinset/setsize/aria-selected` + 完整 `aria-label`；UIA 树可读；屏幕阅读器实机朗读待验证。
- **性能细节**：高频滚动/悬停路径不写 `State<T>`、不在 `OnScroll` 里 `Build()`；表格放进有界容器（`flex:1;min-height:0`）；0.3.0 最终验证：1000 行排序 P95 1.254 ms、平滑 P95 2.184 ms、跳转 P95 12.467 ms；UI tick P95 0.04–0.07 ms。
- **测试**：Headless 断言 1000 行只绘制/实例化约 24–25 行、滚动 `BuildCount` 不变、末行语义行可见、重建后语义行不重复、全列排序/换位/列宽持久化与无横向滚动、图标位图/字形回退、960×600 性能卡片不重叠与资源迷你图在左；42 张黄金截图覆盖浅/深/高对比/200% DPI/960×600 性能页、关于页与第三方许可声明并通过 `--check`。

### 7.4 图表

- 大图：`AwAUI.Charts.StreamingLineChart` + `RingBufferSeries`（固定容量、按时间戳）；`ShowGridLines/ShowAxes`；`YMin/YMax` 动态量程；鼠标悬停/键盘探索（ChartBase 自带键盘数据点探索）。
- 行内迷你曲线/热图：`DrawingSurface` 分块缓存；每个单元格只重绘自身小矩形；数据更新 1 s，动画 60 fps 由 `Motion`/`InvalidatePaint` 驱动，不触发 `Build()`。
- 避免：每帧 `ClipPath`+`StrokePath`、整容器旋转/缩放、宽 `VectorPath` 超过 MaskAtlas 页、每帧 `PushLayer(opacity)`；把慢变曲线预渲染到 2× `Bitmap` 再裁剪。
- 若 `StreamingLineChart` 实测不达标：用 `DrawingSurface` 自研 `TimeSeriesView`，复用缓冲/路径/画刷；仍走 AwAUI 渲染后端，不引入额外的图形库或网页渲染引擎。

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
- UI：进程页诊断横幅 ≤3 条单行全宽展示（严重度徽章/标题/单行摘要/关键跳转按钮/关闭）；>3 条切换为最多 10 个单行紧凑块 + `⋯` 更多入口打开提醒中心；历史页诊断建议卡与历史警告列表；点击证据跳转对应进程/页面/历史时刻；置信度/数据可用性明确。

### 9.2 差异化定位

常见任务管理器提供历史事件和泄漏提示，但缺少确定性因果诊断；外部 AI 工具只能自行推理。WinTask 把“为什么慢 + 证据 + 动作 + 验证”做成本地一等公民，**不依赖云/AI**；MCP 只是额外出口。

---

## 10. 安全、权限与任务管理器替换

| 项 | 方案 |
|---|---|
| UI 权限 | 默认中等完整性；不默认管理员；`RequireAdministrator` 只在需要时提示 |
| 提权 | 单 `WinTask.exe --elevated-helper` 子模式按次 UAC；白名单 7 条进程命令（结束/进程树/优先级/效率模式/暂停/恢复/重启资源管理器）+ IFEO；校验调用者、`ProcessKey`、参数、确认 nonce；不常驻、不监听网络；服务/启动/连接/高级操作在主进程内调用系统 API，权限不足返回结构化错误并提示管理员重启 |
| 可选服务 | v1.5 才考虑：只做持续历史/规则/告警，窄权限；动作类仍需提权；ACL/SID/完整性校验；可一键卸载 |
| 驱动 | v1 不做；CPU/主板温度、内存时序、GPU 实测瓦数等不做；SMART/磁盘健康在标准 IOCTL 可得时纳入 0.1.0，否则 `—`；不做内存读写/注入；不查询厂商存储驱动 |
| 进程操作 | `ProcessKey` 核验（`GetProcessTimes`）；关键进程/`dwm`/自身硬保护；冻结进程拒绝暂停/恢复；Realtime 需确认；结束前影响预览 |
| 替换 TM | IFEO `Debugger` → `WinTask.exe --launcher`；启动器设 `HIGH_PRIORITY_CLASS`、安全模式回退原生 `taskmgr.exe`、自检、冲突检测；不删除 `taskmgr.exe`；Program Files 受保护目录；一键恢复；AV 误报说明与热键替代 |
| 更新 | GitHub Releases 官方 HTTPS + `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode；启动延迟检查可配置（默认 15 s，可关闭）+ 关于页手动检查；版本/TagName/资产 URL tag 校验；更新器等待旧进程退出、5 s 健康窗口，失败回滚并保留 `.old` |
| 隐私 | 零遥测；默认不联网；日志脱敏（不写命令行/账户/URL 参数）；MCP 默认关闭、只读、字段过滤；历史默认脱敏；转储本地保存不自动上传 |
| 供应链 | 中央包管理 + `packages.lock.json`；`dotnet list package --vulnerable`；SBOM；SHA-256 校验和；可复现构建；EV 签名可选 |

---

## 11. 项目约定：避免“补丁式代码”

| 禁止/避免 | 原因 | 正确做法 |
|---|---|---|
| UI 里直接 P/Invoke / `Microsoft.Win32` | 难测、难替换、线程/权限混乱 | 全部放 `WinTask.Windows`，通过端口接口注入 |
| 用 DataGrid 字符串绑定/反射 | AOT 裁剪、IL2070、性能不可控 | 自研 `ProcessTable`，委托/枚举列；源生成 |
| 混用多套组件栈/主题体系 | 双设计系统、样式冲突 | 只选 Shadcn；需要新组件时用 AwAUI 原语组合 |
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
| 性能 | 启动、快照、UI tick、滚动、图表、内存、历史写入 | 自研性能探针 + 窗口探针 + 性能诊断工具 |
| AOT | `dotnet publish -p:PublishAot=true`；干净机器启动；无反射缺失 | CI + VM 冒烟；检查 trim/AOT warnings |
| 稳定性 | 7 天 soak（0.3.0 目标）/72 h（0.2.0 历史）、句柄/内存增长、长时间历史写入、休眠/唤醒、RDP/软件渲染 | 自动化脚本 + 日志；0.3.0 仅 15.3 s 冒烟，7 天 soak 未执行 |
| 无障碍 | 屏幕阅读器、键盘全路径、高对比、文本缩放 | 手动 + UIA 自动化 |
| 分发/替换 | 单文件分发/更新器替换与回滚/IFEO 替换与恢复/安全模式/AV 拦截 | VM 冒烟；不删除 taskmgr.exe |
| 安全 | 提权助手参数校验、IPC ACL、日志脱敏、依赖漏洞 | 威胁建模 + 审计 + `dotnet list package --vulnerable` |

---

## 13. 路线图

> 路线图以 `docs/wintask-task-list.md` 的 0.1.0 / 0.2.0 / 0.3.0 / 0.4.0 / 1.0.0 版本体系为准；以下 Phase 为工程阶段估算。Phase 0 的性能数字是早期验证门槛，正式发布门禁以 G-01/G-04/G-06 为准（冷启动 ≤400 ms、空闲工作集 ≤80 MB 目标 60 MB、空闲 CPU 平均 ≤0.2% 单核）。

| 阶段 | 周期 | 交付 | 退出标准 |
|---|---|---|---|
| **Phase 0 技术验证 / 脚手架** | 4 周 | `WinTask.slnx` + 依赖锁定 + CI 基线；AwAUI NativeAOT 壳；自研 `ProcessTable` 1000 行；StreamingLineChart/DrawingSurface；NT 快照 + CPU/内存；PDH GPU；ETW 网络 spike；SQLite 历史 spike；UIA/IME/Mica/托盘/热键；IFEO 替换原型 | 冷启动 ≤500 ms（Phase 0 临时门槛）；RAM ≤100 MB（Phase 0 临时门槛）；1000 行 60 fps；快照 ≤10 ms/600 进程；中文 IME/搜索/UIA 可用；AOT 无阻断；`0.1-000` 完成 |
| **Phase 1 → v0.1.0 最小日用核心** | 10–12 周 | 现代壳层/命令面板/设置（0.1.0 为 7 分类，0.3.0 扩至 13 分类）/响应式；进程三视图/动作/列/详情；性能页概览/详情 + 硬件/电池详情（含标准 IOCTL SMART）；托盘/全局热键；替换向导；W-Pulse 图标；zh/en；GitHub Releases 更新（0.1.0 重发后）；Win10/11 x64 | 0.1.0 全部 P0 验收通过（按 ADR-0014 跳过空闲工作集与 72 h soak、不做 VM 测试）；单文件发布验证通过（未签名，ADR-0018/0020；0.1.0 已完成发布） |
| **Phase 2 → v0.2.0 完整替代 TM** | 8–10 周 | 服务/启动项/连接/文件占用；完整列管理/列换位/Sheet 与侧栏分隔线/窗口操作；桌面/任务栏监控组件；性能不回退 | 0.2.0 P0 验收通过；性能 G-01 不回退；无新增服务/驱动（已完成 0.2.0 发布） |
| **Phase 3 → v0.3.0 历史与诊断** | 8–10 周 | 历史默认 7 天（可配置 14/30 天、2 GB，超 7 天分钟聚合）+ 历史页/回放/观察 + `.wtrace` 导出/只读导入；7 条 Why Slow 规则；WCT；签名/哈希；进程转储/UAC 虚拟化；只读 CLI/导出与 MCP（默认关闭）；基础规则/泄漏提示/启动影响；单文件内嵌 SQLite、清理策略与启动更新检查；友好名称/进程树分组/32 位徽章 | 0.3.0 P0 验收通过；8 个典型场景根因命中 ≥80%；7 天 soak；AOT 发布通过（0.3.0 已完成发布；7 天 soak 未执行，237/237 测试、42/42 黄金截图、AOT 27,035,136 字节） |
| **Phase 4 → v1.5+ 平台化** | 后续 | 可选服务；硬件传感器专家包（可选内核驱动，需单独评估授权）；远程/Agent；ADMX/审计/企业；更多语言；ARM64 | 企业试点；服务安全评审；AV 误报率 <1% |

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

1. 用 AwAUI 0.3.0 建 `WinTask.Desktop` 壳（Shadcn + NativeAOT），测冷启动/内存/首帧。
2. 实现 `ProcessTable` 最小版（1000 行虚拟化、排序、选择、列宽、键盘、UIA 基本属性），测滚动帧时间。
3. 写 NT 快照 P/Invoke 原型（`LibraryImport`）：进程/CPU/内存/创建时间；与系统性能计数器对照。
4. 写 PDH GPU 与 ETW 网络 spike；验证 AOT/权限/回退。
5. 写 SQLite 历史写入 5 s 帧原型；测 30 天模拟数据大小/查询延迟。
6. 验证 AwAUI UIA（屏幕阅读器）、中文 IME、Mica、托盘、全局热键、200% DPI、软件渲染。
7. 跑 Windows 任务管理器同机基准，产出 Phase 0 数据；决定是否继续当前渲染/UI 栈。
8. 输出 P0 规格与验收表；启动 EV 证书/签名流程（证书可用时）。

---

## 附录：核对依据

- 锁定依赖版本与许可清单：`Directory.Packages.props`、`packages.lock.json`、发布产物中的 `THIRD-PARTY-NOTICES.md`；
- 框架与升级验证：ADR-0005、ADR-0007、ADR-0009、ADR-0012 与 `docs/wintask-0.1.0-verification.md`；
- 产品定义、验收与口径：`docs/wintask-task-list.md`、`docs/wintask-metrics-spec.md`、`docs/wintask-ui-ux-spec.md`；
- 本文仅记录 WinTask 自身的技术方案与约束，不再引用外部项目页面或第三方评价。

---

*方案完。核心决策：**AwAUI + Shadcn + 自研 ProcessTable + NativeAOT + SQLite 历史 + 本地诊断引擎；先实测再锁定版本与性能目标。***
