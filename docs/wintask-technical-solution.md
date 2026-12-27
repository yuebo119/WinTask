# WinTask 完整技术方案

**基于 AwAUI + C# / .NET 11，做一个高效、高性能、低延迟、完全不卡、可完全替代 Windows 任务管理器的系统诊断台**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.5（2026-12-24，对齐 0.3.0 实现：单文件内嵌 SQLite、历史/诊断/CLI/MCP、规则/泄漏/启动影响、清理/更新、友好名称/分组/32 位徽章与实测性能） |
| 产品定位 | Windows 任务管理器替代品 + 系统诊断台；先做好 Windows，再扩展 Linux/macOS |
| 技术主线 | C# 15 / .NET 11 NativeAOT + AwAUI + Shadcn + 自研 ProcessTable + SQLite 历史 |
| 目标平台 | Windows 10 22H2 x64（19045）最低，Windows 11 23H2+；ARM64 后续 |
| 关联文档 | `docs/awaui-dotnet11-technical-plan.md`、`docs/wintask-architecture-design.md` |

---

## 0. 方案摘要

### 0.1 一句话方案

**用 C# / .NET 11 NativeAOT + AwAUI 自绘 UI 做出单个 `WinTask.exe`，核心交互低延迟、1000 行进程表 60 fps、指标可解释、默认安全、可安全替换 Windows 任务管理器；历史/深度诊断按版本叠加，最终形成 MIT 开源的顶级 Windows 任务管理器。**

### 0.2 核心决策

| 决策 | 结论 |
|---|---|
| 优先级 | **性能优先，功能分层延迟**：核心交互必须低延迟；诊断、历史、硬件传感器异步或按需，不阻塞主路径 |
| 运行时 | **C# 15 / .NET 11**，发布用 **NativeAOT 单文件** |
| UI 框架 | **AwAUI**，风格仅使用 **Shadcn** 一套组件栈 |
| 进程表 | **自研 `ProcessTable`**，不直接用 DataGrid/Shadcn DataTable |
| 系统基线 | **Windows 10 22H2 x64（19045）**；Windows 10 LTSC 2021 做 .NET 11 官方支持验证；Windows 11 23H2+ 主力；ARM64 后续 |
| 性能目标 | **0.1.0 全部满足**：高把握项与高风险项都作为硬门禁；Phase 0 实测，确实做不到带证据交由用户确认后移版本，不悄悄降级 |
| 功能边界 | **0.1.0 最小可日用核心**；0.2.0 补齐 TM parity；0.3.0 历史 + Why Slow + WCT + CLI/MCP + 规则/泄漏/启动影响/清理/更新（已实现）；1.0.0 由用户人工确认 |
| 权限模型 | **默认标准权限；按次 UAC Helper；可选管理员重启；不装服务、不装驱动** |
| 替换 TM | **默认不替换**；设置里一键启用/恢复；IFEO + Launcher + 安全模式回退 |
| 常驻/刷新 | **关窗默认退出**；托盘/热键可选；前台 1 s，后台 5 s；单实例唤醒 |
| 指标口径 | **标准口径默认 + 旧 TM CPU Utility 对照**；每个数字可解释、可对照、可区分有效/估算/不可用/过期 |
| 数据可见性 | 标准权限能拿多少显示多少；不可用显示 `—`/隐藏 + 提权提示；不伪造 0 |
| 交付形态 | **单个 `WinTask.exe`**（NativeAOT 单文件，内嵌 SQLite 原生库校验释放）；Helper/Launcher/Updater/CLI 用同一 exe 子模式；EV 签名（证书可用时） |
| 隐私 | **默认不联网、零遥测**；启动更新检查可配置（默认开启延迟 15 s，可在设置关闭；关于页可手动检查）；日志脱敏；历史/转储仅本地 |
| 许可 | **MIT**；不复制 AGPL 代码；第三方许可逐项登记 |
| 版本规则 | 首发 **0.1.0**；功能按 **0.2.0、0.3.0、0.4.0** 递增；**1.0.0 必须用户人工确认**；`0.x.y` 只放缺陷/安全/小改动 |
| 品牌 | **`WinTask` 先作内部代号**；对外发布前做商标检索，冲突则切换公开品牌（备选 WinScope/TaskLens/ProcessLens/TaskScope） |

---

## 1. 完整技术栈

> 标记：**M0 = 0.1.0 必须；M3 = 0.3.0 必须；O = 可选/后续；D = 开发测试工具**。
> 性能评级：**A = 同类第一梯队；B = 足够好但非极限；C = 有明显更优替代**。

### 1.1 运行时、UI 与框架

| 层/用途 | 选型 | 必须? | 同类型替代 | 性能/延迟/内存 | 自研建议 |
|---|---|---:|---|---|---|
| 语言/运行时 | **C# 15 / .NET 11** | M0 | 其他 LTS 运行时更稳；原生语言绝对延迟/内存更低 | **B**（C# 内最优，非全语言极限） | 不能自研运行时/GC；AOT 是 C# 最优发布方式 |
| 发布 | **NativeAOT 单文件** | M0 | JIT 启动/内存更高；原生壳为绝对极限 | **A**（C# 内最优启动/体积） | 不自研编译器；锁定 AOT 配置 |
| UI 框架 | **AwAUI** | M0 | 其他桌面 UI 框架更成熟但更重；原生自绘理论上限更高 | **B**（C# 自绘第一梯队，0.x 需验证） | 若 Phase 0 不达标，可评估更轻的 C# Direct2D/D3D11 渲染壳 |
| UI 风格/组件 | **AwAUI.Shadcn + AwAUI.Tailwind + AwAUI.Icons.Lucide** | M0 | 其他主题/组件方案/纯静态 CSS | **B**（非性能核心；热路径用静态 class/token） | 不重写组件库；热路径避免 Tailwind 运行时拼接 |
| 核心进程表 | **自研 `ProcessTable`** | M0 | AwAUI DataGrid/Shadcn DataTable 不足 | **A**（自研虚拟化是唯一能达 1000 行 60fps 的路径） | **必须自研**：DOM 表头 + 原生滚动 + DrawingSurface 自绘表体 + UIA 语义镜像（ADR-0010） |
| 图表/自绘 | **AwAUI.Charts（StreamingLineChart）+ DrawingSurface** | M0 | 自研 C# DrawingSurface；其他图形库更重或生态不同 | **B**；自研 DrawingSurface 可达 **A** | 大图先用 Charts；迷你曲线/热图自研 DrawingSurface；不达标再自研 TimeSeries |

### 1.2 Windows 系统接口与采集

| 层/用途 | 选型 | 必须? | 同类型替代 | 性能/延迟/内存 | 自研建议 |
|---|---|---:|---|---|---|
| Windows 互操作 | **CsWin32 + `LibraryImport` + `GeneratedComInterface`** | M0 | `DllImport`（AOT/性能差）；手写 COM 反射 | **A**（源生成、薄封装、零反射） | 不自研；热调用可用函数指针进一步降开销 |
| 进程快照/CPU/内存 | **NT API**：`NtQuerySystemInformation`、周期/空闲计数、`GetProcessTimes` 等 | M0 | WMI、`Process` 类更慢且信息不全 | **A**（内核直接数据） | 只写薄 P/Invoke；不自研替代 API |
| GPU/NPU/磁盘 | **PDH + D3DKMT + `IOCTL_DISK_PERFORMANCE`** | M0 | GPU 厂商私有 SDK 指标更细；WMI 更慢 | **A/B** | 只封装；不自研 GPU 驱动；GPU 详情可混合厂商库 |
| 每进程网络 | **ETW `Microsoft-Windows-Kernel-Network`** | M0（网络列） | `TraceEvent` 开发快、开销较高；原生 ETW 更轻但复杂 | **B**（TraceEvent）/ **A**（最小原生 ETW） | 先 TraceEvent 测；超预算则 C# 自研最小 ETW 消费者 |
| 进程生命周期 | **ETW `Microsoft-Windows-Kernel-Process`** | M3 | 快照 ParentProcessId 可用；ETW 更准确 | **A**（低频事件） | 只封装；不阻塞主路径 |
| 连接 | `GetExtendedTcpTable` / `GetExtendedUdpTable` | M3 | 无更好通用替代 | **A** | 只封装；IPv4 TCP 断开用 `SetTcpEntry` |
| 文件占用/句柄 | **Restart Manager + 句柄枚举** | M3 | 外部句柄工具功能更强，但不作为默认依赖 | **A**（按需、辅助进程、超时） | 只封装；隔离执行，避免阻塞 |
| WCT/挂起 | **`OpenThreadWaitChainSession` / `GetThreadWaitChain`** | M3 | 无同等标准替代 | **A** | 只封装；Why Slow/挂起证据用 |
| 服务/启动项/会话 | **SCM + 注册表 + Task Scheduler COM + WTS** | M3 | WMI 更慢、更重 | **A** | COM 用 `GeneratedComInterface`；不自研 |
| 进程身份 | **`(PID, CreationTime100ns)`** | M0 | 无 | **A**（防 PID 复用误杀/误归因） | 全链路统一复合身份，不可协商 |
| 提权 | 同 exe `--elevated-helper` + UAC | M0 | 常驻 LocalSystem 服务（不采用）；默认管理员（不采用） | 安全优先 | 按次 UAC，短生命周期，命令白名单 |
| 内存转储 | `PssCaptureSnapshot` + `MiniDumpWriteDump` | O（0.2+） | 无更好通用替代 | **A**（按需） | 只封装 |

### 1.3 数据、存储与序列化

| 层/用途 | 选型 | 必须? | 同类型替代 | 性能/延迟/内存 | 自研建议 |
|---|---|---:|---|---|---|
| 设置/导出序列化 | **System.Text.Json 源生成** | M0 | 二进制序列化方案更快更小；部分第三方 JSON 库维护不足 | **B**（JSON 场景足够，非热路径瓶颈） | 保持 JSON 源生成；历史内部格式需要时再考虑 MessagePack |
| 历史存储 | **SQLite WAL**（`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3`） | M3 | 专用分析库更重；纯托管库查询/AOT 较弱；JSONL 查询/保留差；自研二进制版本与恢复成本高 | **A**（嵌入式事务/索引/保留/单文件最优平衡） | **不自研存储引擎**；WAL + 预编译语句 + 按天保留 + 分钟聚合 |
| ORM | **原生 ADO.NET（默认）** | M3 | 轻量 ORM 可选，但多一层依赖且批写场景非必须 | **A**（直接、AOT 友好） | 默认不用 ORM；0.3.0 按需评估 |
| 并发/调度 | **`Channel<T>` + 不可变快照 + 专用采样线程 + `PeriodicTimer`/`TimeProvider`** | M0 | 自研 SPSC 无锁环可再省一点 | **A/B**（1 s 采样下足够） | 先 Channel；实测瓶颈才自研 SPSC ring |
| 内存/缓冲 | **`ArrayPool<T>`、`Span<T>`、`FrozenDictionary`、`SearchValues`** | M0 | 无 | 支撑性能目标 | 继续用 BCL；避免 LINQ/闭包/字符串拼接热路径 |
| 日志 | **自研轻量结构化日志（脱敏）** | M0 | 第三方日志库更丰富但依赖/分配更大 | **B** | 自研极简 sink；不写命令行/账户/URL 参数 |
| 本地历史热层 | **内存环形数组（10 min，1 s）** | M3 | 无 | **A** | 自研 struct 数组 + 时间戳，零分配更新 |

### 1.4 安全、签名与分发

| 层/用途 | 选型 | 必须? | 同类型替代 | 说明 |
|---|---|---:|---|---|
| 签名 | **EV Authenticode（可选）** | M0 | OV 证书/临时签名；无签名不可信任 | 证书可用时签名 `WinTask.exe`；0.1.0–0.3.0 未签名发布，未签名构建更新需用户确认 |
| 更新 | **GitHub Releases + `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode + 启动延迟检查/手动检查** | M0 | 默认强制自动更新（隐私/合规风险）；默认联网代理 | 默认不联网；启动检查可配置（默认延迟 15 s，可关闭）；失败即拒并保留旧版，更新器 5 s 健康窗口失败回滚 |
| 分发 | **单个 `WinTask.exe` + `SHA256SUMS.txt`** | M0 | 其他安装器/打包格式 | 0.3.0 发布模型为单文件；Helper/Launcher/Updater/CLI 用同一 exe 子模式 |
| 隐私 | **默认不联网、零遥测** | M0 | 远程日志/崩溃上报 | 进程转储与崩溃转储本地保存，不自动上传；历史/诊断只本地 |
| 密码学 | **.NET / OS CNG** | M0 | 第三方密码学库更慢且增加依赖；自研不安全 | 签名/更新验签用 OS 硬件加速 |
| 内核驱动/传感器 | **可选签名内核驱动/传感器模块（v1.5+，单独评估）** | O（v1.5+） | 原生只读驱动；厂商 SDK；Windows 标准 API | v1 不装；默认不捆绑 |

### 1.5 开发、测试与质量

| 层/用途 | 选型 | 必须? | 同类型替代 | 说明 |
|---|---|---:|---|---|
| 单元测试 | **TUnit**（Microsoft.Testing.Platform） | D | 其他测试框架 | Domain/Engine/历史/规则/口径 |
| UI 测试 | **AwAUI.Headless** | D | 无等价跨端确定性测试 | `RunFrame()`、`BuildCount`、语义断言、黄金截图 |
| 性能测试 | **自研性能探针 + 窗口探针 + 性能诊断工具** | D | 基准 harness 自研、可控且无额外依赖 | 启动、快照、UI tick、滚动、内存、历史写入 |
| AOT 冒烟 | **`dotnet publish -p:PublishAot=true` + 干净 VM** | D | 无 | 发布前必跑，确认无 trim/反射缺失 |
| CI | **GitHub Actions + 依赖审计 + SBOM + 锁定版本** | R | 其他 CI 服务 | 版本锁、许可、漏洞、AOT、性能回归 |

---

## 2. 架构设计

### 2.1 分层与依赖规则

```text
应用层（WinTask.Desktop：组合根、单实例、托盘、热键、Mica）
    │
    ├─ UI 层（WinTask.UI：AwAUI + Shadcn + 自研 ProcessTable）
    │       │
    ├─ Engine 层（WinTask.Engine：采样、诊断、规则、历史编排）
    │       │
    ├─ Storage 层（WinTask.Storage：JSON 设置、SQLite 历史、.wtrace 导出）
    │       │
    ├─ Windows 互操作层（WinTask.Windows：NT/ETW/PDH/D3DKMT/SCM/WCT/COM/IFEO/UAC）
    │       │
    └─ Domain 层（WinTask.Domain：纯模型、指标语义、身份、规则、诊断契约）
```

**编译期强制依赖规则：**

- `WinTask.Domain`：只依赖 BCL，纯模型/规则/单位/诊断契约；
- `WinTask.Windows`：只依赖 BCL + Windows 互操作；不引用 AwAUI、不引用 `WinTask.UI`、不引用 `WinTask.Engine`；
- `WinTask.Engine`：依赖 Domain 与抽象端口（`IProcessSource`、`IMetricSource`、`IHistoryStore`、`IPrivilegeBroker`、`IClock`）；不引用 AwAUI/Win32；
- `WinTask.Storage`：依赖 Domain；SQLite/JSON；不引用 UI/Windows；
- `WinTask.UI`：依赖 Domain、Engine 只读视图模型/命令接口、AwAUI；**禁止 P/Invoke、禁止 `Microsoft.Win32` 直接调用**；
- `WinTask.Desktop`：唯一组合根；负责窗口、托盘、热键、权限、替换、更新；
- 单 `WinTask.exe` 多子模式（`--elevated-helper` / `--launcher` / `--cli` / `--updater` 等）为硬契约；不拆分为必需随附的独立 exe；若实现中需要独立辅助进程，必须先以 ADR 修订单文件契约并更新安全文档。

### 2.2 解决方案结构

```
WinTask.slnx
├─ src/
│  ├─ WinTask.Domain/            # ProcessKey, Snapshot, Metrics, Diagnosis, Rules
│  ├─ WinTask.Windows/           # CsWin32/LibraryImport/COM; NT/ETW/PDH/WCT/SCM
│  ├─ WinTask.Engine/            # Sampler, diagnosis, rules, history orchestration
│  ├─ WinTask.Storage/           # JSON settings, SQLite history, .wtrace export
│  ├─ WinTask.UI/                # AwAUI components/pages/design system/ProcessTable
│  └─ WinTask.Desktop/           # App composition root, tray, hotkey, Mica, IFEO；子模式：--elevated-helper/--launcher/--cli/--updater
├─ tests/
│  ├─ WinTask.Domain.Tests/
│  ├─ WinTask.Engine.Tests/
│  ├─ WinTask.Windows.IntegrationTests/
│  ├─ WinTask.UI.HeadlessTests/  # AwAUI.Headless
│  ├─ WinTask.Performance/       # 自研性能探针 + 窗口探针
│  └─ WinTask.AotSmoke/          # publish AOT + 干净 VM
├─ Directory.Build.props
├─ Directory.Packages.props      # central versions + lock
└─ global.json                   # 11.0.101, rollForward latestFeature
```

### 2.3 组合根示例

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

> 当前基线为 AwAUI **0.3.25**（ADR-0057；此前 0.3.11 见 ADR-0027、0.3.8 见 ADR-0026、0.3.6 见 ADR-0022、经 ADR-0012 锁定 0.3.3、经 0.3.1 过渡并用 `--no-cache` 还原完整 0.3.3 包）：组合根 `AwAppBuilder.Create()` + `UseRenderer`（软件回退）/`UseRenderCacheOptions`/`UseTextEngine`/`ConfigureHost` + `Run<WinTaskApp>(args)`；生产不调用 `UseShadcnTheme()`（本地 `ShellStyles` + 根语义属性，ADR-0011），Win11 使用 `WindowBackdrop.Mica`、Win10 回退 `WindowBackdrop.None`；保留显式组合根，不采用 0.3.2 的 `@inject`/`[Inject]`。`Application.CreateMainView()/ConfigureMainWindow()` 替代旧版按 `Lifetime` 分支创建窗口。组合根封装版本差异，不散落到页面；升级后必须重跑验证。

---

## 3. 数据采集与度量口径

### 3.1 数据源总表

| 数据 | Windows API | 频率 | 权限 | 备注 |
|---|---|---|---|---|
| 进程快照（CPU 时间、内存、I/O、线程、创建时间、句柄数） | `NtQuerySystemInformation(SystemProcessInformation / SystemExtendedProcessInformation)` | 1 s（0.5/2 s 可配） | 标准用户可读大部分 | 一次系统调用拿全量；不逐进程 `OpenProcess` |
| 整机/每核 CPU、空闲周期、时钟 | `SystemProcessorIdleCycleTimeInformation`、`SystemProcessorPerformanceInformation`、`QueryProcessCycleTime` | 1 s | 标准用户 | 校验时基/单调性/逻辑核数；失败回退 CPU 时间差 |
| 进程 CPU | 快照 `CycleTime` 差量 ÷（校验后时钟增量 × 逻辑处理器数）；回退 `GetProcessTimes`；旧 TM CPU Utility 为近似对照（ΔCycleTime ÷ (ΔWall × N × 基准频率) × 100，标注估算） | 1 s | 标准用户 | 标准口径；旧口径可选列标注近似 |
| 内存（进程/系统） | 快照 `WorkingSetPrivateSize`/`WorkingSetSize`/`PagefileUsage`；`GetProcessMemoryInfo`；`GetPerformanceInfo`/`SystemMemoryListInformation`；`SystemStoreInformation` | 1 s | 标准用户 | 默认 Private Working Set；共享页不重复相加 |
| 每进程磁盘 | 快照 `IoCounters`（读/写/其他字节与次数） | 1 s | 标准用户 | 与设备吞吐/活动时间/延迟分开展示 |
| 设备磁盘 | PDH `PhysicalDisk` 或 `IOCTL_DISK_PERFORMANCE` | 1 s | 标准用户 | 活动时间/队列/平均延迟 |
| GPU 每进程 | PDH `GPU Engine`、`GPU Process Memory`（`PdhAddEnglishCounter`） | 1 s | 标准用户 | WDDM 2.0+；最忙引擎；共享显存重复计入需说明 |
| GPU 整机 | D3DKMT（适配器/节点计时/显存）或 PDH | 1 s | 标准用户 | 低功耗显卡不主动唤醒 |
| NPU | Windows 11 2026 NPU 性能计数器（能力探测） | 1 s | 标准用户 | 不支持则 N/A；不伪造 0 |
| 每进程网络 | ETW `Microsoft-Windows-Kernel-Network`（按 PID 聚合） | 实时/1 s | 管理员或可选服务 | 不可用则隐藏/标注 N/A；VPN/WFP 下标注未知/系统 |
| 连接 | `GetExtendedTcpTable` / `GetExtendedUdpTable` | 2 s/按需 | 本用户标准；全量管理员 | IPv4/IPv6 TCP/UDP 列表；断开 IPv4 TCP 用 `SetTcpEntry` |
| 进程生命周期 | ETW `Microsoft-Windows-Kernel-Process`（Start/Stop/ImageLoad） | 实时 | 管理员/NT_USER/SYSTEM | 短命进程、父子关系、启动时间线 |
| 命令行/路径/用户/完整性 | `NtQueryInformationProcess(ProcessCommandLineInformation)`、`QueryFullProcessImageNameW`、`OpenProcessToken` + `GetTokenInformation` | 按需/首次 | 跨用户需管理员 | 按 `ProcessKey` 缓存 |
| 签名/哈希 | `WinVerifyTrust`（内嵌优先，展示路径可回退 Windows Catalog）+ CNG SHA-256 | 按需 | 标准用户 | 本地完成；更新/IFEO/提权等安全路径保持 embedded-only；外部哈希信誉查询仅可选（默认关闭） |
| 句柄/文件锁 | `SystemExtendedHandleInformation` + `DuplicateHandle` + `NtQueryObject`；Restart Manager `RmGetList` | 按需 | 管理员（跨用户） | 辅助进程 + 超时 + 部分结果；转储路径不查会阻塞的句柄名 |
| 模块/DLL | `EnumProcessModulesEx` / PEB 读取 | 按需 | 管理员（跨用户/跨位数） | 只读；不做卸载/注入 |
| 线程/等待链 | 快照线程 + `OpenThreadWaitChainSession` / `GetThreadWaitChain`（WCT） | 按需 | 管理员 | 挂起/死锁分析 |
| 服务/启动项 | SCM（`EnumServicesStatusExW` 等）；注册表 Run；Startup 文件夹；Task Scheduler COM（`ITaskService`）；Packaged 启动任务 | 按需/10 s | 标准/管理员按目标 | 计划任务用 `GeneratedComInterface` 源生成 COM |
| 会话 | `WTSEnumerateSessionsExW` | 2 s/按需 | 标准用户 | 注销其他会话需管理员 |
| 内存转储 | `PssCaptureSnapshot` + `MiniDumpWriteDump` | 按需 | 管理员（跨用户） | 先快照再写，进程只暂停拍摄瞬间 |
| 硬件详情（标准 API） | CPUID/`GetLogicalProcessorInformationEx`/SMBIOS；PDH/D3DKMT GPU 温度；NVMe Health Log / ATA SMART 标准 IOCTL；IP Helper 适配器；电池 IOCTL | 按需/刷新 | 标准权限，设备/权限不支持则 `—` | 0.1.0 纳入 SMART/健康（可得时）；v1 不做内核驱动/内核传感器、CPU/主板温度、内存时序、GPU 实测瓦数、厂商存储驱动查询 |

### 3.2 采集管线

```text
[Sampler Thread]  (BelowNormal, 1s)
   ├─ NtQuerySystemInformation → ProcessSnapshot（复用缓冲）
   ├─ CPU 周期/空闲周期校验 → CpuSample
   ├─ PDH GPU/NPU（一次查询，复用缓冲）
   ├─ ETW 网络聚合（若可用）
   └─ Volatile.Write(latestSnapshot)  +  Channel<Snapshot>(capacity 1) → History/Rules
          │
[UI Thread] 1s tick ── 读取 latestSnapshot → 通过视图逻辑刷新可见行；数值/图表走 BindVisual/InvalidatePaint 的 paint-only 路径，离散状态才改 State<T>（不每拍重建整表）
[History Writer] 5s frame ── SQLite 批量事务（WAL）
[Rule/Diagnosis Thread] ── 评估规则/诊断，产出不可变结果
[ETW Thread] ── 实时事件（生命周期/网络）
[Deep Query Helper] ── 句柄/模块/WCT/dump，按需、可取消、超时
```

**硬规则：**

- 采样线程不等待 UI；UI 不等待磁盘/ETW/网络；
- 每个采样周期只做一次全量快照；可选列（命令行、路径、用户、签名）按需读取并缓存；
- `Channel<T>` + 不可变 `Snapshot`；禁止 UI 线程做 P/Invoke 循环；
- 所有 P/Invoke 用 `LibraryImport`/CsWin32；结构体布局显式 `StructLayout`，x64/ARM64 分别测试；
- `ProcessKey = (uint Pid, long CreationTime100ns)`；操作/历史/选择/规则统一用复合身份。

### 3.3 度量口径

| 指标 | 口径 | 展示状态 |
|---|---|---|
| CPU | `Δ Process CPU Time ÷ (Δ Wall × LogicalProcessors) × 100`；可切换“单核视角”（×N）；旧 TM `CPU Utility` 对照 = `ΔCycleTime ÷ (Δ Wall × LogicalProcessors × 基准频率) × 100`（近似，标注估算，可超 100%） | 有效/估算/不可用/过期 |
| 内存 | 默认 Private Working Set；可选 Working Set/Commit/Private Bytes/Shared；系统页显示使用/可用/提交/缓存/压缩 | 共享页重复计算提示 |
| 磁盘 | 进程 B/s + IOPS；设备 Active time/队列/平均延迟分开；不把 100% 当满速 | 缺测 N/A |
| 网络 | ETW 每 PID 收发字节；无法归属显示“未知”，不显示 0 | VPN/WFP 提示 |
| GPU | 最忙引擎 % + 引擎名 + dedicated/shared 显存；共享显存重复计入提示 | WDDM 2.0+；N/A |
| NPU | 利用率/引擎/内存；仅支持的 Win11 2026+ | N/A |
| 电源 | 进程“电源使用情况”为 5 档语义估算（CPU/GPU/磁盘活动加权，不显示瓦数）；整机电源瓦数仅标准 API 可得时显示并标注来源；GPU 温度标准 API 可得时显示，CPU/主板温度不做 | 估算/N/A |
| 时间 | 单调时钟；采样时间戳；缺测留空，不插值 | 断线显示 |

---

## 4. UI 与交互设计

### 4.1 默认 UI 信息架构

**任务管理器熟悉感 + 现代桌面壳层。**

- 壳层：现代无边框桌面壳层——默认隐藏经典菜单栏，标题栏整合品牌 + `Ctrl+K` 命令面板图标按钮 + 主题/设置/`⋯` 应用菜单 + 自绘窗口按钮（Win11 Mica，Win10 纯色回退）；经典菜单栏为可选开关；六页签（进程/性能/服务/启动/连接/历史）全部启用 + 底部状态栏（过期仅状态栏提示）；设置走 13 分类模态对话框（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于），不占页签；托盘悬停卡片仅显示 CPU/内存/进程三项实时指标（无标题/图标/状态/底部提示），右键菜单为无顶部标题/图标的简洁自绘菜单；
- 全局命令中心：顶部命令面板（`Ctrl+K`）升级为统一搜索（ADR-0049），11 个范围芯片覆盖页面、55 项操作、13 设置分类与 46 设置项、性能资源、全部进程、服务、启动项、连接、历史 Top 进程/事件/警告与持久规则；多词相关度排序、Top-K 有界结果（全量范围最多 80、其中进程组 32；单一范围最多 80）与后台预热；两行图标结果、分组/结果计数、空态与键盘 `Tab`/`↑↓`/`Enter`/`Esc`；
- 进程页：全宽表格 + 顶部 Segmented「应用/树/列表」，默认「应用」按统一分组规则聚合（Work Unit 归属 > 包/AUMID > 受控进程树 > 规范化完整路径+会话，可选可执行文件名、分区/统一列表；分组行支持双击展开/折叠）；System Idle Process（PID 0）为空闲伪进程，不进入进程列表/分组/计数/历史/CLI/MCP（原始快照保留）；29 列可选，默认列名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况（估算）；表头两行 54 px（汇总 + 列标题/排序箭头）、语义热图、32 位（WOW64）徽章；所有列可点击排序、拖动换位、拖动边界调宽（无横向滚动条）；无覆盖搜索框的选中操作条，多选批量动作进入右键菜单；双击/右键/Enter 打开 360–640 px 非模态详情 Sheet（≤860 px 底部抽屉），详情含只读文件签名/哈希与复制、只读等待链分析、说明清楚且需确认的进程转储/历史观察、资源泄漏提示与窗口操作（UAC 虚拟化入口不在进程详情展示）；
- 性能页：页面内左侧资源列表（CPU/内存/磁盘/过滤后的真实网络适配器/GPU 每卡含核显/电池如有/NPU 条件显示 + 迷你图）+ 右侧概览/详情二级视图；资源卡可整卡拖动排序并持久化（`VisualProps` 纯合成纵向跟手）；概览含大图（60/120/300 秒）+ 统计卡与悬停竖线/实际值；详情含 CPU 指令集/C-State、内存 SMBIOS 插槽、磁盘健康/SMART、网络适配器信息、GPU 引擎表、电池双图与详情；硬件/电池详情用非模态 Sheet；过滤 WAN Miniport 伪适配器与 `Microsoft Basic Render Driver` 等软件 GPU；
- 历史页与诊断：历史页 1h/24h/7d、5 张 KPI 卡、趋势图 + 事件时间线、Top 进程（完整 20 行）与右侧 340 px 历史警告卡统一 820 px 高、回放、观察列表、`.wtrace` 导出/只读导入；进程页诊断横幅（≤3 条单行全宽，>3 条紧凑块 + 更多打开提醒中心）与底部 Toast；
- 响应式与拖拽：按窗口容器宽度 XL/L/M/S 断点 + ≤680 px 紧凑高度重排；最小窗口 960×600；列宽拖动/复位/键盘、全列换位、Sheet/性能侧栏分隔线、表头/资源卡纯合成拖拽按 `docs/wintask-layout-and-drag-spec.md` 实现；上下文菜单按 `docs/wintask-context-menu-spec.md`；
- 视觉：Shadcn 中性色 + 系统强调色；本地 token 渲染（不加载完整生成版 Shadcn/Tailwind CSS）；Win10 纯色回退；浅/深/高对比；行高 32 px、紧凑 28 px；动效 token 120/160/180 ms，统一“减少动效”开关归零 CSS token 并跳过代码落位动画；W-Pulse 品牌图标嵌入 exe/窗口/任务栏/托盘/关于页；详见 `docs/wintask-ui-ux-spec.md`。

### 4.2 自研 `ProcessTable`

**职责：** 显示/排序/分组/树/选择/操作进程；不负责采集、诊断、规则。已按 ADR-0010 落地为「DOM 表头 + 原生滚动容器 + `DrawingSurface` 自绘可见行 + 可见行语义镜像」。

**实际接口（简化）：**

```csharp
public sealed class ProcessTable : Component
{
    public ProcessViewRow[] Rows { get; set; } = [];     // 列式快照视图，非 ProcessRow[]
    public IReadOnlyList<ProcessColumnKey> Columns { get; set; } = [];
    public Dictionary<ProcessColumnKey, double> Widths { get; set; } = [];
    public HashSet<ProcessKey> Selected { get; set; } = [];
    public ScrollController ScrollController { get; }
}
```

**实现要点：**

- 行虚拟化：原生滚动容器 + 透明占位块负责滚动，`DrawingSurface` 只绘制可见行（实测初始约 24 行、最大 25 行，滚动只 `InvalidatePaint`，不重建元素树）；64 槽语义镜像随滚动更新 `aria-posinset/setsize/selected/label`；
- 列模型：`ProcessColumnKey` 枚举（29 列）+ 元数据；列顺序/宽度/可见性持久化；表头两行 54 px（系统汇总 + 列标题/排序箭头），保留 DOM 列宽拖动/双击复位/键盘/右键菜单/`columnheader`/`aria-sort`；所有列（含名称列）可点击排序、拖动换位、拖动边界调宽，无横向滚动条；表头/整列拖拽使用 `VisualProps` 纯合成跟手与 150 ms 让位/FLIP 收敛；
- 绘制：`ProcessTablePainter` 绘制行背景/悬停/选中/分组、语义热图胶囊、状态点/徽章（含 32 位 WOW64 徽章与友好名称/exe 提示）、5 档电源条、真实应用图标（`PrivateExtractIconsW` 48 px 直接读 PE 资源 + 异步有界缓存，无图标回退字形）与文本布局缓存；数字等宽右对齐；
- 排序：列式索引稳定排序（1000 行 P95 约 1.25 ms）；按实时列每 1 s 重排一次；指针悬停/菜单打开时冻结顺序，恢复后重排；
- 分组与树：默认统一分组（Work Unit 归属、应用包/AUMID、显式 AUMID、校验父子链与规范化路径+会话兜底；系统宿主/Explorer 边界；Session 0 服务树优先以用户会话主程序显示标题/路径/图标/状态；组标题取主程序 `ApplicationName`，子进程保留自身角色；内部键与显示分离；`ProcessGroupingModel` 每快照一次构建并复用投影），可选可执行文件名与分区/统一列表；分组行支持双击切换展开/折叠；进程树用扁平化可见索引，树展开/折叠按 `ProcessKey` 保持；搜索自动展开父级；列式视图 `ProcessViewRow` readonly struct 不复制行对象；
- 选择：`HashSet<ProcessKey>` + Shift 范围；排序/刷新/分组变化后按 key 保留；窗口行/分组标题不参与选择；批量操作去重；
- 键盘：方向键/PageUp/PageDown/Home/End；Enter 详情；Ctrl+F 搜索；Ctrl+K 命令面板；Delete 结束；Ctrl+C 复制；空格暂停刷新；F5 刷新；
- 无障碍：表头 `role="columnheader"`，可见行语义镜像 `role="row"` + `part=item` + `aria-label` 汇总字段值；选择状态 `aria-selected`；UIA 可读；Narrator 实测待做；
- 性能细节：高频滚动/悬停不写 `State<T>`、不在 `OnScroll` 调 `Build()`；表格放进有界容器（`flex:1;min-height:0`）；0.3.0 最终探针（1000 行/30 次）跳转 P95 12.467 ms、平滑 P95 2.184 ms、排序 P95 1.254 ms。

### 4.3 图表

- 大图：`AwAUI.Charts.StreamingLineChart` + `RingBufferSeries`（固定容量、按时间戳）；
- 行内迷你曲线/热图：`DrawingSurface` 分块缓存；每个单元格只重绘自身小矩形；数据 1 s 更新，动画 60 fps 由 `Motion`/`InvalidatePaint` 驱动，不触发 `Build()`；
- 避免每帧 `ClipPath`+`StrokePath`、整容器旋转/缩放、宽 `VectorPath`、每帧 `PushLayer(opacity)`；慢变曲线可预渲染到 2× `Bitmap` 再裁剪。

---

## 5. 历史与诊断（按版本推进）

### 5.1 历史分层

| 层 | 粒度 | 保留 | 存储 | 内容 |
|---|---|---|---|---|
| Hot | 1 s | 10 min | 内存环形数组 | 所有进程核心指标（struct 数组，无分配） |
| Warm | 5 s | 默认 7 天；可配扩展保留至 30 天（上限 2 GB；7 天典型库 ≤1 GB） | SQLite WAL | 系统指标 + Top-20 进程（可配 40/全部）+ 生命周期事件 |
| Cold | 1 min | 扩展保留超过 7 天的数据按分钟聚合 | SQLite 同库/聚合表 | 均值/极值/占用最高进程 |
| Events | 事件驱动 | 随历史保留策略（默认 7 天，可扩展） | SQLite | 进程启停、规则触发、告警、用户动作 |

**SQLite Schema 草案：**

```sql
PRAGMA journal_mode=WAL;
PRAGMA synchronous=NORMAL;
PRAGMA temp_store=MEMORY;
PRAGMA busy_timeout=5000;

CREATE TABLE IF NOT EXISTS frames (
  ts INTEGER PRIMARY KEY,
  cpu REAL, cpu_kernel REAL, mem_used INTEGER, mem_commit INTEGER,
  disk_read INTEGER, disk_write INTEGER, net_rx INTEGER, net_tx INTEGER,
  gpu REAL, npu REAL, battery REAL
);
CREATE TABLE IF NOT EXISTS process_samples (
  ts INTEGER NOT NULL,
  pid INTEGER NOT NULL,
  birth INTEGER NOT NULL,
  name TEXT, path_hash INTEGER,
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
  process_birth INTEGER, payload TEXT
);
CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT);
```

- 单写线程，每 5 s 一个事务批量插入（Top-20 约 20 行/帧）；`PreparedStatement` 复用；读查询后台线程；`CancellationToken`；
- 保留：按天删除旧帧/进程样本（`DELETE FROM ... WHERE ts < ?` 后 `PRAGMA incremental_vacuum` 或按日分库）；空间上限 2 GB；UI 显示实际占用；
- 7 天后聚合：`INSERT INTO frames_minute SELECT ... GROUP BY ts/60000`；删除原始帧；
- 导出 `.wtrace`：ZIP（`manifest.json` + `history.db` + 格式/Schema 版本 + SHA-256 + 计数）；导入校验固定条目/版本/哈希后规范为 DELETE 日志模式并只读打开副本；默认脱敏，可选 `--no-redact`；支持回放、观察列表与按进程删除历史。

### 5.2 诊断引擎（Why Slow，0.3.0）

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

规则（本地、确定性、可单测，7 条）：CPU 饱和（短时/持续）、内存压力、磁盘慢（延迟/队列/吞吐与 System 元数据 I/O）、GPU/NPU 瓶颈（最忙引擎与类型）、等待链挂起、泄漏提示、网络带宽；单轮 20 ms 预算，超时标记部分结果。UI 为进程页诊断横幅（≤3 条单行全宽，>3 条最多 10 个紧凑块 + `⋯` 更多入口打开提醒中心）与历史页诊断建议；证据可跳转，标注置信度/数据可用性。

### 5.3 高级诊断与只读接口（0.3.0 已实现）

- WCT：`OpenThreadWaitChainSession`/`GetThreadWaitChain`，2.5 s 超时与结构化错误，详情 Sheet 展示节点并可跳转 PID。
- 签名/哈希：共享文件信任校验器先验证内嵌 Authenticode，无内嵌签名时展示路径可回退 Windows Catalog（SHA-256→SHA-1；更新/IFEO/提权等安全路径严格 embedded-only）并读取签名者，SHA-256 流式哈希按需读取；无路径/不可读返回结构化说明显示 `—`。
- 转储/UAC 虚拟化：`MiniDumpWriteDump` 校验身份/路径、不覆盖、不自动重试、用户确认；UAC 虚拟化查询/切换需确认与权限提示。
- 规则/泄漏/启动影响：基础持久规则（通配匹配优先级/效率模式，CRUD/启停/导入导出/启动应用/计数/回滚，上限 100）；泄漏提示有界窗口增长判定（句柄 ≥500、子进程 ≥10、残留内存 ≥256 MB）；启动影响按历史最近 `explorer.exe` 登录锚点评估 0–120 s。
- CLI/导出：`--cli processes|performance|services|startup|history|diagnosis|version`，稳定 `schemaVersion=1` JSON；导出 CSV/JSON/`.wtrace`，默认脱敏、覆盖保护、临时文件原子替换；`--lang zh|en|system`。
- MCP：JSON-RPC 2.0 只读，白名单 4 工具，同用户命名管道（`CurrentUserOnly`，单客户端，64 KiB 行上限，默认关闭，设置开启后下次启动监听）。

---

## 6. 安全、权限与任务管理器替换

| 项 | 方案 |
|---|---|
| UI 权限 | 默认中等完整性；不默认管理员 |
| 提权 | 同 exe `--elevated-helper <command>` 按次 UAC；白名单 7 条进程命令（结束/进程树/优先级/效率模式/暂停/恢复/重启资源管理器）+ IFEO；校验调用者、`ProcessKey`、参数；执行完退出；服务/启动/连接/高级操作在主进程内调用系统 API，权限不足提示管理员重启 |
| 可选管理员运行 | 设置里用户主动“以管理员身份运行”；重启后以管理员实例；不默认 |
| 可选服务 | v1.5 再考虑：只做持续历史/规则/告警，窄权限；动作类仍需提权；ACL/SID/完整性校验；可一键卸载 |
| 驱动 | v1 不做；v2 可选原生只读驱动或厂商签名内核模块；不默认装；不承诺 C# 写内核驱动 |
| 进程操作 | `ProcessKey` 核验（`GetProcessTimes`）；关键进程/`dwm`/自身硬保护；冻结进程拒绝暂停/恢复；Realtime 需确认；结束前影响预览 |
| 替换 TM | IFEO `Debugger` → `WinTask.exe --launcher --task-manager`；Launcher 设 `HIGH_PRIORITY_CLASS`、安全模式回退原生 `taskmgr.exe`、自检、冲突检测；不删除 `taskmgr.exe`；默认不替换；一键恢复；AV 误报说明与热键替代 |
| 更新 | GitHub Releases 官方 HTTPS + `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode；启动延迟检查可配置（默认 15 s，可关闭）+ 关于页手动检查；版本/TagName/资产 URL tag 校验；更新器等待旧进程退出、5 s 健康窗口，失败回滚并保留 `.old` |
| 隐私 | 零遥测；默认不联网；日志脱敏；MCP 默认关闭、只读、字段过滤；历史默认脱敏；转储本地保存不自动上传 |
| 供应链 | 中央包管理 + `packages.lock.json`；`dotnet list package --vulnerable`；SBOM；SHA-256 校验和；可复现构建；EV 签名可选 |

---

## 7. 性能预算与验证

### 7.1 性能目标（0.1.0 全部满足）

| 指标 | 目标 | 测量方法 |
|---|---|---|
| 冷启动到首帧（NativeAOT） | ≤400 ms | 进程创建→首帧呈现（ETW/窗口探针） |
| 热启动/二次启动 | ≤150 ms | 单实例转发/已运行唤醒 |
| 页面切换 | ≤50 ms | UI 帧时间 |
| 1000 行进程表滚动 | 60 fps（P95 ≤16.7 ms） | 窗口探针/帧时间；1000 行合成数据 |
| 排序 | ≤100 ms | 排序耗时 |
| 选中/键盘移动 | ≤16 ms | UI 帧时间 |
| 结束进程反馈 | ≤100 ms（真正终止异步确认） | 点击到反馈 |
| UI tick（1 s 数据更新） | ≤4 ms | 界面线程时间 |
| 空闲 CPU（1 s 采样） | ≤0.2% 单核 | 自监控 + 外部计时 |
| 空闲工作集（无历史） | ≤80 MB（目标 60 MB） | `GetProcessMemoryInfo` + 窗口探针 |
| 单文件体积 | ≤40 MB（冲刺目标，可接受 50–60 MB） | 发布产物 |
| 历史存储（0.3.0） | 7 天典型 ≤1 GB；扩展 30 天上限 2 GB | SQLite 文件大小 |

**0.3.0 实测（2026-12-24）**：1000 行排序 P95 1.254 ms、平滑 P95 2.184 ms、跳转 P95 12.467 ms；热启动平均 130.3 ms / P95 146.9 ms；UI tick P95 0.04–0.07 ms；启动工作集 114.2–119.9 MB / 私有 73.2–76.1 MB（≤80 MB 门禁未达标，列为后续优化项）；历史热层帧 0.015 ms、7 天帧 10 ms、24 h Top 进程 17 ms；单文件 27,035,136 字节。

**验收规则：** 所有指标写进 Phase 0 门禁；不达标先改架构（自研表格/延迟初始化/裁剪/缓存上限）；仍不达标带证据交由用户确认后移版本，不悄悄降级。

### 7.2 测量方法

- 窗口探针 + `perf-ab` 式 A/B；固定窗口尺寸/DPI/刷新率/曲线模式；
- 自研性能探针测快照、UI tick、历史写入；
- 窗口探针与性能诊断工具测 CPU/内存/GC/分配；
- AOT 冒烟在干净 Win10 22H2 VM；
- 发布可复现脚本和原始数据，避免营销数字。

---

## 8. 测试与质量

| 层级 | 内容 | 工具 |
|---|---|---|
| 单元 | Domain/度量/诊断/规则/历史编解码/排序/选择 | TUnit；固定快照夹具 |
| Headless UI | 组件交互、键盘、焦点、选择、排序、弹层、UIA 语义 | `AwAUI.Headless`；`RunFrame()`；`BuildCount` 断言 |
| 视觉回归 | 浅/深/高对比/200% DPI/中文长文本/空状态 | Headless 截图 + 黄金图 |
| Windows 集成 | 真实 NT/ETW/PDH/SCM/Task Scheduler/Restart Manager/WCT | VM（Win10 22H2 / Win10 LTSC 2021 / Win11 24H2/25H2 + 最新正式版，x64） |
| 性能 | 启动、快照、UI tick、滚动、图表、内存、历史写入 | 自研性能探针 + 窗口探针 + 性能诊断工具 |
| AOT | `dotnet publish -p:PublishAot=true`；干净机器启动；无反射缺失 | CI + VM 冒烟 |
| 稳定性 | 7 天 soak（0.3.0 目标）/72 h（0.2.0 历史）、句柄/内存增长、长时间历史写入、休眠/唤醒、RDP/软件渲染 | 自动化脚本 + 日志 |
| 无障碍 | Narrator/NVDA、键盘全路径、高对比、文本缩放 | 手动 + UIA 自动化 |
| 分发/替换 | 单文件分发/更新器替换与回滚、IFEO 启用/恢复/回退/安全模式/AV 拦截 | VM 冒烟；不删除 taskmgr.exe |
| 0.3.0 实测 | 分项目 237/237 测试（Domain 20、Engine 96、Windows 集成 44、UI Headless 77）、42/42 黄金截图、`--check-english` 2,145 条、漏洞审计无已知漏洞、AOT 27,035,136 字节、15.3 s soak 冒烟 | 7 天 soak 未执行、VM 矩阵按 ADR-0014 不做 |
| 安全 | 提权助手参数校验、IPC ACL、日志脱敏、依赖漏洞 | 威胁建模 + 审计 + `dotnet list package --vulnerable` |

---

## 9. 版本路线

### 9.1 版本规则

- 首发 **0.1.0**；
- 功能版本按 **0.2.0、0.3.0、0.4.0** 递增；
- **1.0.0 必须用户人工确认**；
- 第三位 **0.x.y** 只放小改动、缺陷修复、安全补丁；
- 每个 0.x.0 重新跑性能门禁，不因加功能回退已达标指标。

### 9.2 版本范围

| 版本 | 范围 |
|---|---|
| **0.1.0** | 单 `WinTask.exe`；现代壳层（命令面板/应用菜单/经典菜单开关）+ 设置 7 分类（0.3.0 扩至 13 分类）+ 响应式窗口；进程三视图、搜索、排序、核心列、列宽拖动/复位、详情；多选 + 批量结束/优先级/效率模式/暂停恢复；结束/树、优先级、效率、暂停/恢复/切换到窗口/打开位置/复制、运行新任务、重启资源管理器；性能页 7 类资源 + 概览/详情 + 硬件/电池详情（含标准 IOCTL 可得 SMART/健康）；托盘/热键可选；关窗默认退出；前台 1 s/后台 5 s；单实例；标准权限 + UAC Helper；安全替换 TM 默认关闭；标准口径 + 旧 TM CPU Utility 对照；N/A 不伪造 0；W-Pulse 图标；默认离线；手动更新验签；zh/en；性能门禁按 ADR-0014 调整（跳过空闲工作集与 72 h soak，其余达标）；未签名发布（ADR-0018） |
| **0.2.0** | 服务、启动项、连接、文件占用；完整列管理/列宽持久化/列换位/Sheet 与侧栏分隔线/窗口操作；桌面/任务栏监控组件；补齐“完全替代 TM” |
| **0.3.0** | 历史默认 7 天（可配置 14/30 天、2 GB，超 7 天分钟聚合）+ 历史页/回放/观察 + `.wtrace` 导出与只读导入；7 条 Why Slow 规则 + 证据跳转/提醒中心；WCT、签名/哈希、进程转储、UAC 虚拟化；基础规则、泄漏提示、启动影响；只读 CLI/JSON/CSV/JSON/`.wtrace` 导出与 MCP（默认关闭）；单文件内嵌 SQLite、清理策略与启动更新检查；友好名称/进程树分组/32 位徽章 |
| **0.4.0** | 稳定性、性能优化、边界修复 |
| **1.0.0** | 达到用户确认的完整 A 范围后，由用户人工确认发布 |

### 9.3 功能边界（明确不做）

- 0.1.0 不做：服务、启动项、连接、文件占用、历史、Why Slow、WCT、内核/硬件传感器（CPU/主板温度、内存时序、GPU 实测瓦数）、规则自动化、桌面/任务栏监控、MCP/CLI、远程/插件、14 语言；
- v1 不做：杀毒、清理、超频、内存编辑/注入、默认服务/驱动、云账户、遥测、跨平台；
- 可选专家包（v1.5+）：内核传感器/内核驱动、只读驱动、远程/Agent、企业功能。

---

## 10. 风险与应对

| 风险 | 概率 | 影响 | 应对 |
|---|---|---|---|
| AwAUI 0.x API 变动/缺陷 | 高 | 中 | 按 `AGENTS.md` §4 采用最新版，当前锁定 **0.3.25**（ADR-0057；此前 0.3.11 见 ADR-0027；升级须重跑构建/测试/AOT/性能/黄金截图/英文扫描复验）；`Directory.Packages.props` + `packages.lock.json` 锁死；不补丁框架；公共 API 组合；上游 issue/PR |
| AwAUI Windows 后端异常 | 中 | 高 | VM/真机矩阵；软件回退；不依赖私有 API；UI 层隔离 |
| NativeAOT 与 ETW/Task Scheduler COM/SQLite 不兼容 | 中 | 高 | Phase 0 逐项 spike；`LibraryImport`/`GeneratedComInterface`；必要时原生 ETW/TDH；不反射 |
| 自研 ProcessTable 工作量大/无障碍难 | 中 | 中 | 先最小列/排序/选择/虚拟化；复用 AwAUI 原语；Headless 测试；UIA 早期验证 |
| 性能不达标 | 中 | 高 | NativeAOT/裁剪/对象池/缓存上限；延迟初始化；简化首页；必要时局部替换热点为 C# 更底层实现 |
| 替换 TM 被 AV 拦截 | 高 | 中 | 不默认开启；文档/恢复/热键替代；EV 签名；安全模式回退 |
| 提权 Helper 被滥用 | 中 | 高 | 按次 UAC、命令白名单、调用者校验、审计；无常驻服务 |
| 范围蔓延 | 高 | 中 | 非目标清单；P0 门禁；硬件/远程后置 |
| .NET 11 是 STS 非 LTS | 中 | 中 | 规划 .NET 12 LTS 或明确升级节奏 |
| Windows 10 22H2 不在 .NET 11 官方支持表 | 确定 | 中 | 实际最低目标 + 自测；LTSC 2021 验证官方支持；发布说明如实声明 |
| C# 不能自研内核驱动（生产级） | 确定 | 低（v1 无驱动） | v1 不装驱动；v2 需要时用原生只读驱动或厂商签名内核模块 |

---

## 11. 实施顺序建议

1. **Phase 0（4 周）**：AwAUI NativeAOT 壳；自研 ProcessTable 1000 行；StreamingLineChart/DrawingSurface；NT 快照 + CPU/内存；PDH GPU；ETW 网络 spike；SQLite 历史 spike；UIA/IME/Mica/托盘/热键；IFEO 替换原型；性能门禁实测。
2. **0.1.0（10–12 周）**：按 9.2 范围开发；每个里程碑跑性能；EV 签名（证书可用时）；用户确认 0.1.0 发布。
3. **0.2.0（8–10 周）**：服务、启动项、连接、文件占用、完整列/窗口操作；性能不回退。
4. **0.3.0（8–10 周）**：历史、Why Slow、WCT、CLI、导出；性能与内存门禁。
5. **0.4.0（8–12 周）**：稳定、优化、边界；确认是否 1.0.0。
6. **v1.5+**：可选服务、传感器、远程/企业、14 语言。

**团队假设：** 3–4 人核心（Windows/系统 1、C#/AwAUI UI 1、测试/安全 1、产品/设计 0.5）；AI 代理辅助，但人类审查权限/互操作/发布。

---

## 12. 最终技术栈清单

| 类别 | 选型 | 级别 | 必须原因 |
|---|---|---:|---|
| 运行时 | C# 15 / .NET 11 + NativeAOT | M0 | 用户指定；AwAUI 支持；单文件、启动、内存目标 |
| UI | AwAUI + Shadcn + Tailwind + Lucide | M0 | 用户指定；纯 C# 自绘、AOT、组件/主题/图标 |
| 核心表格 | 自研 `ProcessTable` | M0 | DataGrid/DataTable 不满足；性能与能力关键 |
| 图表 | AwAUI.Charts + DrawingSurface | M0 | 流式曲线、热图、迷你图；不达标可自研 |
| Windows 互操作 | CsWin32 + `LibraryImport` + `GeneratedComInterface` | M0 | NT/ETW/PDH/COM 没有 BCL 封装；AOT/trim 安全 |
| 采集 | NT/ETW/PDH/D3DKMT/SCM/WCT/Restart Manager | M0/M3 | 任务管理器核心数据；不用 WMI |
| 身份模型 | `(PID, CreationTime100ns)` | M0 | 防 PID 复用误杀/误归因 |
| 并发 | `Channel<T>` + 不可变快照 + 采样线程 + `TimeProvider` | M0 | UI 不阻塞、低延迟、可测 |
| 序列化 | System.Text.Json 源生成 | M0 | AOT/trim；设置/导出/MCP |
| 历史 | SQLite WAL + 手写 SQL | M3 | 0.3.0 历史最合适；不自研存储引擎 |
| ORM | 原生 ADO.NET（默认） | M3 | 轻量 ORM 非必须；默认原生 ADO.NET |
| 日志 | 自研轻量脱敏日志 | M0 | 排障、零遥测 |
| 密码学 | OS CNG / .NET | M0 | 验签、更新；不自研密码学 |
| 签名/更新 | EV Authenticode（可选）+ GitHub Releases `SHA256SUMS`/摘要/SHA-256/Authenticode 校验与回滚 | M0 | 信任与发布；0.1.0–0.3.0 未签名发布 |
| 分发 | 单 `WinTask.exe` + `SHA256SUMS.txt`（内嵌 SQLite 原生库校验释放） | M0 | 单文件交付；Helper/Launcher/Updater/CLI 同 exe 子模式 |
| 权限 | 默认标准 + 按次 UAC Helper | M0 | 默认安全；不装服务/驱动 |
| 测试 | TUnit + AwAUI.Headless + 自研性能探针 | D | 逻辑/UI/性能/AOT 门禁 |
| 内核驱动 | 不自研 C#；v2 可选原生只读驱动或厂商签名内核模块 | O | v1 无驱动；C# 生产级内核驱动不可行 |
| 许可 | MIT | M0 | 完全免费开源 |

**文档完。**
