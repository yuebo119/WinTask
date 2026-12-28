# WinTask 架构设计

**面向“高性能、低延迟、低内存、高响应、完全不卡”的世界级 Windows 任务管理器架构**

| 项目 | 内容 |
|---|---|
| 文档版本 | v3.2（2026-12-27，32 位进程识别回退与统一徽章（ADR-0060）：受保护/跨权限进程经真实映像 PE 头/CorFlags 回退识别，分组按主程序/主进程位数标记，进程表/详情统一描边徽章）；v3.1（2026-12-24，对齐 0.3.0 最终实现：13 分类设置、历史/诊断/CLI/MCP、单文件内嵌 SQLite、清理/更新、友好名称/分组/32 位徽章、全列交互与无横向滚动、表头 54 px、实测性能与已知未达标项） |
| 产品名称 | **WinTask（开发期统一名称；对外公开品牌待商业化前再评估）** |
| 技术主线 | C# 15 / .NET 11 NativeAOT + AwAUI（本地 Shadcn 风格样式）+ 自研 ProcessTable + SQLite 历史 + 单 `WinTask.exe` |
| 目标平台 | Windows 10 22H2 x64（19045）最低；Windows 10 LTSC 2021 做 .NET 11 官方支持验证；Windows 11 23H2+ 主力；ARM64 后续 |
| 核心原则 | 性能优先、功能分层延迟；UI 永不等待；数据可解释；默认安全；单文件；MIT |
| 关联 | `docs/wintask-technical-solution.md`、`docs/wintask-task-list.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-context-menu-spec.md`、`docs/wintask-layout-and-drag-spec.md`、`docs/wintask-metrics-spec.md`、`docs/wintask-test-performance-plan.md`、`docs/wintask-security-ipc-design.md` |

---

## 0. 架构总纲

### 0.1 什么才算“世界最好的任务管理器架构”

任务管理器不是普通 CRUD 应用。它要同时满足：

1. **持续采样**：进程、CPU、内存、磁盘、网络、GPU、NPU、电池、硬件摘要每秒刷新；
2. **UI 永不阻塞**：任何后台源卡住、磁盘慢、ETW 失败、句柄查询挂起，UI 仍可操作；
3. **正确性可证明**：进程身份、指标口径、时间、缺失状态、权限动作都不能靠“猜”；
4. **低内存低分配**：长时间运行、每秒刷新、1000 行滚动、图表动画都不产生 GC 抖动；
5. **默认安全**：标准权限、按次 UAC、零遥测、默认不联网（启动更新检查可关闭，ADR-0031）、无服务/驱动；
6. **可测试可演进**：核心逻辑纯 C#、UI 可 Headless、历史/协议/指标有版本、未来 Linux/macOS 只加适配器。

所以“最好的架构”不是层数最多，而是：

> **一条 UI 永不等待任何东西的单向数据流；一个把正确性锁进类型的领域核心；按延迟等级隔离的执行域；有界内存/队列/缓存；可降级数据源；可测试、可演进、默认安全的边界。**

### 0.2 已确认的 14 条架构决策

| # | 决策 | 结论 |
|---|---|---|
| Q1 | 核心数据模型 | **A：全量快照为骨架 + ETW 事件增量叠加 + 元数据按需缓存** |
| Q2 | 执行域拓扑 | **A：热路径单进程多线程；深挖/危险调用放 `--deep-query` 辅助进程；提权走 `--elevated-helper`；单 exe 子模式，无常驻服务** |
| Q3 | 快照数据结构 | **A：SoA 结构数组 + 池化不可变快照租约 + 独立元数据缓存** |
| Q4 | UI 更新策略 | **A：UI 定时拉取最新快照；离散状态走 `State<T>`；数值/图表走 paint-only** |
| Q5 | 采样节拍 | **A：固定/自适应节拍；前台 1 s、后台 5 s；ETW 只做增量；结构性变化不触发全量快照** |
| Q6 | 故障/背压 | **A：每源健康 + 预算超时 + 降级/旧值/缺测 + 有界队列丢旧；不可用不显示 0** |
| Q7 | 历史存储 | **A：0.3.0 单 WAL SQLite；接口预留按时间分区；不先自定义格式** |
| Q8 | 命令/查询 | **A：轻量 CQS；查询只读快照；命令异步经策略与权限管线，不直接改快照** |
| Q9 | 租约所有权 | **A：引用计数租约 + 所有权转移；最后持有者归还池；禁止无租约共享** |
| Q10 | 错误模型 | **A：预期失败走结构化 Result/Status；异常只留给 bug；边界统一翻译** |
| Q11 | AOT/依赖治理 | **A：严格 AOT/裁剪、运行时依赖预算、锁版本、不补丁框架；禁止反射/动态/EF Core** |
| Q12 | 元数据解析 | **A：按 `ProcessKey` 绑定的有界异步解析 + 后台预取 + 分层缓存 + 热路径零慢 I/O（含本地化显示名与图标路径）** |
| Q13 | 性能预算 | **A：预算即代码；每个执行域带计量器；CI/发布门禁强制；本地诊断零遥测** |
| Q14 | 进程表渲染 | **A：混合渲染；虚拟化行元素 + 轻量语义单元格 + 热点内容 DrawingSurface 自绘** |

> 品牌：开发期统一使用 `WinTask`；对外公开品牌、商标与商店名称待商业化前再评估。

---

## 1. 总体分层与依赖方向

```text
┌─────────────────────────────────────────────────────────────┐
│ WinTask.Desktop（组合根）                                    │
│ 单实例、窗口、托盘、热键、Mica、权限路由、IFEO、更新           │
└──────────────────────────┬──────────────────────────────────┘
                           │ 组合 / 命令入口
┌──────────────────────────▼──────────────────────────────────┐
│ WinTask.UI（AwAUI）                                           │
│ Shell / Pages / ProcessTable / Charts / 设计系统              │
│ 只读 ViewModel + 命令回调；禁止 P/Invoke、禁止业务规则        │
└──────────────────────────┬──────────────────────────────────┘
                           │ 只读查询 / 命令
┌──────────────────────────▼──────────────────────────────────┐
│ WinTask.Engine（纯 C#）                                      │
│ Sampler / SnapshotStore / HistoryRecorder / DiagnosisEngine   │
│ CommandDispatcher / PrivilegeRouter / SourceHealth            │
└───────────────┬───────────────────────────┬─────────────────┘
                │ 端口接口                   │ 端口接口
┌───────────────▼──────────────┐  ┌─────────▼─────────────────┐
│ WinTask.Windows（适配器）     │  │ WinTask.Storage           │
│ NT 快照 / CPU 周期 / 内存      │  │ JSON 设置 / SQLite 历史    │
│ ETW / PDH / D3DKMT / SCM       │  │ .wtrace 导出/导入          │
│ WCT / 句柄 / COM / IFEO / UAC  │  │ 历史查询/保留/聚合          │
└───────────────┬──────────────┘  └───────────────────────────┘
                │
┌───────────────▼─────────────────────────────────────────────┐
│ WinTask.Domain（纯模型，零 OS/UI 依赖）                       │
│ ProcessKey / Snapshot / MetricValue / MetricStatus            │
│ ProcessCommand / ActionPolicy / Diagnosis / TimeRange         │
└─────────────────────────────────────────────────────────────┘
```

**依赖规则（架构测试强制）：**

- `Domain` 只引用 BCL；
- `Windows` 只引用 BCL + 互操作，不引用 UI/Engine；
- `Engine` 只依赖 Domain 与端口接口；
- `Storage` 只依赖 Domain；
- `UI` 只依赖 Domain、Engine 只读视图模型/命令接口、AwAUI；**禁止 P/Invoke、禁止 `Microsoft.Win32` 直接调用**；
- `Desktop` 是唯一组合根；
- 不允许反向依赖，不允许 UI 直接调用 `WinTask.Windows`。

### 1.1 解决方案结构

```text
WinTask.slnx
├─ src/
│  ├─ WinTask.Domain/            # ProcessKey, Snapshot, Metrics, Diagnosis, Rules
│  ├─ WinTask.Windows/           # CsWin32/LibraryImport/COM; NT/ETW/PDH/WCT/SCM
│  ├─ WinTask.Engine/            # Sampler, diagnosis, rules, history orchestration
│  ├─ WinTask.Storage/           # JSON settings, SQLite history, .wtrace
│  ├─ WinTask.UI/                # AwAUI components/pages/design system/ProcessTable
│  └─ WinTask.Desktop/           # composition root, tray, hotkey, Mica, IFEO；子模式：--elevated-helper/--launcher/--cli/--updater
├─ tests/
│  ├─ WinTask.Domain.Tests/
│  ├─ WinTask.Engine.Tests/
│  ├─ WinTask.Windows.IntegrationTests/
│  ├─ WinTask.UI.HeadlessTests/
│  ├─ WinTask.Performance/
│  └─ WinTask.AotSmoke/
├─ Directory.Build.props
├─ Directory.Packages.props
└─ global.json                   # 11.0.101, rollForward latestFeature
```

---

## 2. 数据模型：快照为骨架 + 事件增量

### 2.1 单向主链路

```text
[内核/系统源]
   ├─ NT 快照 ───── 1 s ──┐
   ├─ PDH GPU/NPU ── 1 s ─┤
   ├─ ETW 网络 ─── 实时 ──┤
   ├─ 元数据/硬件 ─ 按需 ─┤
   └─ 电池/硬件 ─── 按需 ─┘
                           ▼
                [Sampler 采样调度器]
                · 专用线程、固定节拍
                · 预算/超时/回退
                · 复用缓冲、无逐样本分配
                           │
                不可变 Snapshot（Sequence/Timestamp/SourceHealth）
                           │
        ┌──────────────────┼─────────────────────────┐
        ▼                  ▼                         ▼
 [SnapshotStore]   [HistoryRecorder]        [DiagnosisEngine]
 最新快照发布      有界队列 → SQLite        规则/证据 → 只读结果
        │                  │                         │
        └──────────────────┴──────────┬──────────────┘
                                      ▼
                            [UI ViewLogic / ProcessTable]
                            · 只读租约、可见行/图表
                            · 1 s tick / paint-only
                                      │
                                      ▼
                            [UI 线程渲染/交互]
                                      │
                                      ▼
                           Command（用户动作）
                                      │
                                      ▼
                     [CommandDispatcher + Policy]
                     · 校验 ProcessKey/目标
                     · 标准权限或 UAC Helper
                     · 结果/刷新请求/审计日志
```

**硬规则：**

- 采样线程不等待 UI；UI 不等待磁盘/ETW/网络/COM；
- 每个采样周期只做一次全量快照；慢数据按需/缓存；真实进程标志（效率模式/受保护）由有界后台缓存刷新，无响应在窗口枚举时用 `IsHungAppWindow` 同步记录；
- ETW 只叠加增量：进程生命周期、每进程网络；
- 每个数据带 `Timestamp`、`Source`、`Status`；状态区分有效/估算/不可用/过期/采样丢失；
- 不可用/失败显示 `—`/N/A，绝不伪造 0。

### 2.2 领域类型

```csharp
public readonly record struct ProcessKey(uint Pid, long CreationTime100ns);

public enum MetricStatus { Valid, Estimated, Unavailable, Stale, SampleLost }
public enum MetricSource { NtSnapshot, Pdh, Etw, D3dkmt, Win32, Derived }

public readonly record struct MetricValue(
    double Value, MetricStatus Status, MetricSource Source);

public sealed record ProcessSample(
    ProcessKey Key,
    long CpuTime100ns,
    long PrivateWorkingSet,
    long WorkingSet,
    long ReadBytes,
    long WriteBytes,
    ...);
```

- 所有进程相关操作、历史、选择、规则、命令统一用 `ProcessKey`；PID 只用于展示；
- 动作执行前重新校验创建时间，失效返回 `ProcessGone`/`IdentityMismatch`，不重试；
- 指标口径集中在 `Domain/Metrics`，文档、UI tooltip、验收使用同一份定义；
- 时间模型：采样/动画/超时用单调时钟；展示/历史用 Unix ms；测试注入 `TimeProvider`。

### 2.3 ETW 事件叠加

- `Microsoft-Windows-Kernel-Process`：启动/退出/镜像加载，用于短命进程、生命周期、启动时间线；
- `Microsoft-Windows-Kernel-Network`：每进程网络收发字节，按 PID 聚合；
- 事件必须带 `ProcessKey`/时间戳/来源；事件与快照不一致时以快照为基线、事件为增量，并记录 `SourceHealth`；
- 事件丢失/ETW 不可用：网络列隐藏/标 N/A，不阻塞进程表；不伪造 0。

---

## 3. 执行域与并发架构（Q2/Q5/Q6）

### 3.1 执行域拓扑

| 执行域 | 线程/进程 | 工作 | 预算 | 失败影响 |
|---|---|---|---|---|
| UI 域 | UI 线程 | 渲染、输入、焦点、滚动、命令面板 | 帧 ≤16.7 ms；tick ≤4 ms | 绝不能阻塞 |
| 采样域 | 专用线程 BelowNormal | NT 快照、CPU/内存、PDH、合并 | 快照 ≤10 ms/600 进程 | 标过期/不可用 |
| ETW 域 | 专用线程 | Kernel-Process / Kernel-Network 消费 | 聚合 ≤5 ms/批 | 隐藏网络列/标 N/A |
| 历史域 | 专用线程 + 有界队列 | 5 s 帧写 SQLite、保留/聚合 | 后台，不阻塞采样 | 提示未保存 |
| 诊断域 | 专用线程/有界工作线程 | Why Slow 规则、WCT 合并 | 单轮 ≤20 ms | 诊断卡隐藏/部分结果 |
| 元数据域 | 有界工作线程 | 路径、图标、发布者、签名、命令行 | 按需、缓存 | 回退进程名/通用图标 |
| 深挖域 | `--deep-query` 辅助进程 | 句柄、模块、WCT、dump | 超时 + 可终止 | 返回部分结果/错误 |
| 权限域 | `--elevated-helper` 进程 | IFEO、服务、跨用户操作 | 单命令超时 | 返回拒绝/失败，不影响 UI |
| 启动/更新 | 同 exe 子模式 | Launcher / Updater | 轻量 | 失败回退/提示 |

**规则：**

1. UI 线程禁止 P/Invoke、文件/注册表/DB、ETW、COM、网络、`Thread.Sleep`、`.Result`/`.Wait()`；
2. 采样线程不等待 UI、历史写入、诊断；
3. 深挖/高风险调用放辅助进程，超时终止并保留部分结果；
4. 所有队列有界，满时丢最旧/合并，不无限堆积；
5. 任何源连续失败降级（退避 1→2→5→30 s），恢复后重建基线，避免累计值被误读为瞬时峰值。

### 3.2 采样节拍

| 状态 | 采样间隔 | 说明 |
|---|---|---|
| 前台可见 | 1 s（可配 0.5/1/2/5） | 默认 1 s；每拍动态源共用固定节拍 |
| 最小化 | 5 s（可配） | 降低 CPU/耗电 |
| 隐藏到托盘 | 5 s（可配） | 规则/历史可继续 |
| 暂停刷新 | UI 停止更新 | 历史/规则可按设置继续或暂停；恢复对齐下一拍并重置速率基线 |
| 高负载 | 保持固定节拍（不补拍、不追帧） | 到发布截止发布已有真实值；未完成/失败源按源级策略标 `Stale`/`Unavailable`（ADR-0052） |

- Latest-Truth 采样（ADR-0052）：每拍动态源各自拥有常驻后台 worker 与单飞邮箱（触发合并、每源最多一个在途）；`sourceBudget = min(interval × 40%, 300 ms)`、`publishCutoff = min(interval × 50%, 400 ms)`；发布器不等待全部源，到截止用各源最新槽合成不可变快照，迟到结果经 50 ms 合并窗口最多补发一次；`SnapshotStore` 只保留最新快照，UI 不积压历史帧；
- 源级时间戳与新鲜度：源内按真实单调时间差计算速率，失败/超时/暂停恢复重置基线且首有效样本速率 N/A；默认 `StaleAfter = max(2 × expectedInterval, 2.5 s)`、`UnavailableAfter = max(4 × expectedInterval, 10 s)`；`SourceSnapshotState` 侧挂在快照上供 UI/本地诊断读取，不改变 CLI/MCP/历史 schema；
- 硬件/蓝牙按需源：硬件概览懒加载后台缓存；蓝牙仅性能页可见时按 TTL 2 s 单飞刷新（非活动态零 WinRT/Win32 调用），不占每拍 worker（ADR-0053）；
- ETW 事件只叠加增量，不触发全量快照；新进程先显示身份并标 `countersPending`，计数下次快照补齐；
- 用户切页/选中/展开不触发采样；只有用户点“刷新”才强制一次全量；
- 采样线程与源 worker 使用 `ThreadPriority.Normal`（源在独立常驻线程隔离），UI 主线程 `HIGH_PRIORITY_CLASS`（启动时设置）；网络拓扑/地址/驱动元数据 5 s TTL 并由接口集合变化立即失效（ADR-0052）。
- 前景语义：窗口**可见且未最小化**即视为前台（被其他窗口遮挡/未激活仍保持 1 s 实时节拍与渲染刷新）；仅最小化或隐藏到托盘使用后台间隔；恢复前景、修改间隔或取消暂停时立即唤醒 `RunAsync` 重排下一拍，不等完旧的后台等待。

---

## 4. 内存、快照租约与所有权（Q3/Q9）

### 4.1 SoA + 租约

- 核心样本用 `struct ProcessSample` 数组或 SoA（`ProcessKey[]`、`CpuTime[]`、`PrivateWs[]`…），连续内存、cache 友好；
- 文本/图标/路径/发布者/签名不进入核心样本，放独立 `MetadataCache`，快照只存 `nameId/pathId` 索引；
- 身份绑定：`MetadataCache` 按 `ProcessKey` 或 `(path, mtime, size)` 缓存；图标按内容哈希去重、引用计数；
- 可选列/额外计数用稀疏 side arrays，按需填充；
- 快照从池租用，发布后不可变；UI/History/Diagnosis 通过 `SnapshotLease` `AddRef`；最后一个持有者归还池；
- 禁止无租约共享；禁止缓冲归还后仍被读取；调试计数：当前租约数、池归还数、每拍分配字节、池命中率；
- 异常路径在 `finally`/`using` 释放租约；超时/挂起消费者由父进程回收。

### 4.2 内存预算

| 子系统 | 预算（工作集） |
|---|---:|
| UI 壳/控件/字体/图集 | 25–35 MB |
| 采样快照/缓冲/元数据缓存 | 10–15 MB |
| 图表环形缓冲 | 3–5 MB |
| 历史队列/索引缓存 | 5–10 MB |
| 运行时/GC 余量 | 15–20 MB |
| **目标总工作集** | **≤80 MB（冲刺 60 MB）** |

- 元数据缓存上限：路径 1,000 项、图标 128 项、签名/命令行按需 + LRU；
- 隐藏/最小化时释放图表、图标、GPU 图集缓存；恢复时重建；
- 不在热路径 LINQ/闭包/字符串拼接；数值格式化用 `ISpanFormattable`/`Utf8Formatter`；静态映射用 `FrozenDictionary`。

---

## 5. 元数据与硬件详情（Q12 + 0.1.0 新增）

### 5.1 元数据解析

- 分层：
  - 立即层：进程名/PID/关键身份来自快照，先显示；
  - 元数据层：路径/命令行/用户/发布者/签名/FileDescription/ProductName/DisplayName/ApplicationName；按需（详情）解析 + 有界后台预取（ADR-0033，队列上限 512，可见窗口/热行优先，失败 30 s 退避），缓存写入后下一拍快照填充可选列并改善路径分组；发布者/签名/版本资源按路径缓存；`svchost.exe` 通过 15 s TTL 的 SCM PID→服务显示名轻量索引生成“服务主机: 服务名”；Chromium/Electron 子进程按命令行 `--type`/`--utility-sub-type` 生成中英文本地化角色（ADR-0034）；默认统一分组（ADR-0050：身份优先级 `Work Unit > 包/AUMID > 显式 AUMID > 校验后的进程树 > 规范化完整路径+会话`，`pkg:`/`aumid:`/`exe:`/`proc:` 内部键与显示分离，`ProcessGroupingModel` 每快照一次构建并复用投影）；Session 0 服务树优先以用户会话主程序显示组标题/路径/图标/状态（ADR-0037）；分组标题/路径取主程序角色无关的 `ApplicationName` 并回退主程序文件基名，不从其他 exe 子进程取角色（ADR-0036）；Work Unit 属主由 PDH Host/App Owner Process ID 配对并校验唯一存活 owner，关键进程由 `IsProcessCritical` 入列；打包进程按公开包身份（`pkg:`/`aumid:`）独立聚合且系统宿主不因包身份并入用户应用，有界解析 AppxManifest 显示名与 PNG Logo，窗口可见性按 ApplicationFrameWindow 子 CoreWindow PID 归属并排除 DWM cloaked（ADR-0048）；
  - 图标层：独立低优先级线程；统一 `ProcessImagePathResolver` 按“活动进程 → 系统目录（含 `wbem`/`SysWOW64`/Windows 根）→ 15 s TTL SCM 服务映像索引（按 PID、唯一映像名、服务目录精确匹配）”解析受保护服务/系统进程的真实路径，元数据与图标共享同一解析器；图标源按规范化路径缓存（失败 10 s 负缓存后重试，PNG Logo 解码失败回退 exe/shell 图标，无嵌入图标的系统文件回退 `SHGetFileInfo` 图标并串行保护首次 shell 图像列表初始化）；无映像虚拟进程（`System`/`System Idle Process`/`Secure System`/`Registry` 等）仅在图标层映射真实系统文件（`ntoskrnl.exe`/`securekernel.exe`/`regedit.exe`），元数据路径保持为空；`ProcessIconCache` 按规范化路径共享位图、跳过同路径重复解析并支持空结果重试，进程表/详情/服务/启动/连接统一复用；
- 有界队列 + 批量合并 + 超时；同一路径并发只解析一次（in-flight dedupe）；
- 外壳扩展/磁盘慢最多等待有界时间，失败回退进程名/通用图标；
- UI 线程只读缓存；文件/注册表/签名调用全在后台。

### 5.2 0.1.0 性能页硬件详情与电池

**纳入 0.1.0**，但只做标准权限/标准 API 可读的硬件摘要，不装驱动：

| 类别 | 内容 | 来源 | 备注 |
|---|---|---|---|
| CPU | 型号、厂商、物理核/逻辑核、P/E 核、缓存、基准/当前频率、虚拟化状态、架构、指令集、C1/C2/C3 空闲状态 | `GetLogicalProcessorInformationEx`、CPUID、注册表、PDH/处理器电源信息 | 标准权限；指令集按 CPUID 实际位；C-State 不可得 `—`；温度/功耗不读（需内核传感器，后续） |
| 内存 | 总容量、已用/可用、组合条、安装插槽/已用插槽、类型/速度/制造商/型号/序列号脱敏、Rank/位宽/电压 | `GlobalMemoryStatusEx`、`GetPerformanceInfo`、`GetSystemFirmwareTable(RawSMBIOS)` | 标准权限；缺失字段显示 `—`；时序/温度不做 |
| GPU | 适配器型号、专用/共享显存、驱动版本/日期、当前引擎/引擎表、频率、温度（标准 API 可得时） | DXGI/D3DKMT/PDH | 标准权限；实测功耗瓦数不做（需 GPU 厂商私有 SDK，不在依赖白名单） |
| 磁盘 | 型号、容量、类型（SSD/HDD/NVMe/SATA）、卷、接口、设备信息、健康状态、SMART 属性 | SetupAPI/IOCTL/注册表；NVMe Health Log / ATA SMART 标准 IOCTL（可得时） | 标准权限可读时显示；设备/权限不支持显示 `—` 与原因；不安装驱动/服务、不自动提权 |
| 网络 | 适配器链路速度、IPv4/IPv6、MAC、MTU、驱动版本、流量统计 | IP Helper、`GetIfTable2`、注册表 | 标准权限；多适配器列出；缺失 `—` |
| 电池 | 是否接电源、充电状态、电量%、设计容量/满充容量/当前容量、健康度%、循环次数、电压、放电功率（估算）、化学/制造商/型号/序列号/剩余时间 | `GetSystemPowerStatus`、电池 IOCTL | 台式机显示“未检测到电池”；标准权限；不可得 `—` |
| 系统 | Windows 版本/Build、UEFI/Secure Boot（可得时）、BIOS 厂商/版本、主板型号 | 注册表/SMBIOS/`GetFirmwareEnvironmentVariable` | 只读；缺失显示 `—` |

**验收：** 标准权限可读；不装驱动/服务；硬件详情采集在后台线程，不阻塞 UI/采样；所有缺失状态显示 N/A；内存/CPU/电池等与 Windows 系统信息/官方 API 对照在容差内；硬件页打开/刷新 ≤100 ms（后台结果）。

---

## 6. 存储架构（Q7）

### 6.1 设置

- 统一文件名 **`settings.json`**（位于 `%LOCALAPPDATA%\WinTask\`，ACL 限制当前用户）；源生成 JSON、原子写（临时文件 + 替换）；
- 只保存非默认值；字段带版本，旧版本可迁移；设置 13 分类（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于）schema/默认值/非法值归一化由设置模型测试覆盖；规则文件 `rules.json` 独立原子写；
- 设置在调用线程捕获归一化不可变快照，由 `SettingsStore` 单写者队列合并待写请求并在后台工作域原子落盘；退出前 flush；保存失败返回结构化 `Result` 并在 `AppModel.LastSettingsSaveError` 可观察；列宽/列顺序/窗口位置/Sheet 与侧栏尺寸属于界面偏好，不写敏感信息。

### 6.2 历史（0.3.0，默认 7 天）

- 0.3.0 默认保留 **7 天**；可配置 14/30 天，容量上限默认 2 GB（7 天典型库 ≤1 GB，实测典型库约 6 MB）；
- 存储引擎：SQLite WAL（`Microsoft.Data.Sqlite` 11.0.1 + SQLite 3.55.0）；单写线程、批量事务、预编译语句；NativeAOT 单文件内嵌 `e_sqlite3.dll`，按 SHA-256 校验释放到 `%LOCALAPPDATA%\WinTask\native\<sha256>\` 并预加载，发布目录无旁置 DLL；
- 分层：10 分钟 1 s 热层内存环（600 帧；进程样本集合与 5 秒温层一致，Top-20 可配 40/全部并始终包含关注进程；热/冷查询统一半开区间、Top 排序与分桶语义，热环样本截断时回退 SQLite）+ 5 秒温层 + 超过 7 天的数据按 1 分钟聚合（含每分钟 Top 20）；
- 表：`frames`、`process_samples`、`process_samples_minute`、`process_lifecycle`、`events`、`meta`；
- 查询：后台线程、只读连接、时间范围/分桶 SQL；UI 异步；缺失返回 null 不插值；
- 保留：按天删除旧帧/样本、超过 7 天聚合、2 GB 上限；`HistoryStore` 接口预留按日/月分区；
- 导出 `.wtrace`：ZIP（`manifest.json` + `history.db` + 格式/Schema 版本 + SHA-256 + 计数）；默认脱敏命令行/用户名/路径；导入校验固定条目/版本/哈希后规范为 DELETE 日志模式并只读打开副本；
- 清理策略：设置可配启动/退出/定时/仅手动，严格白名单清理过期临时文件、过期的自有 `imports/`/`exports/` 副本（各保留最近 8/32 份且总量不超过 2 GB，只匹配 WinTask 生成文件名）与仅含自有文件的旧原生库哈希目录；
- 不自定义 LZ/二进制格式；SQLite 性能/体积不达标再在接口后替换压缩实现。

---

## 7. UI 架构（Q4/Q14）

### 7.1 页面与状态

- 0.3.0 壳层采用**现代无边框桌面壳层**：默认无常驻菜单栏，标题栏整合品牌 + `Ctrl+K` 命令面板图标按钮 + 主题/设置/`⋯` 应用菜单 + 自绘窗口按钮（Win11 Mica，Win10 纯色回退）；保留“经典菜单栏”开关；六页签（`进程/性能/服务/启动/连接/历史`）全部启用 + 底部状态栏（过期仅状态栏提示）；设置走 13 分类模态对话框（外观/进程/启动与后台/组件/刷新/权限/历史/清理/提醒/规则/语言/更新/关于），不占页签；托盘悬停卡片仅显示 CPU/内存/进程三项实时指标（无标题/图标/状态/底部提示），右键菜单为无顶部标题/图标的简洁自绘菜单；
- 顶部命令面板（`Ctrl+K`）为统一全局搜索中心（ADR-0049）：11 个范围芯片（全部/页面/操作/设置/性能/进程/服务/启动项/连接/历史/规则），覆盖 6 页面、55 操作、13 设置分类与 46 设置项、性能资源、全部进程、服务、启动项、连接、历史 Top 进程/事件/警告与持久规则；多词 AND 相关度排序、Top-K 有界输出（全量范围最多 80 条、其中进程组 32 条；单一范围最多 80 条）与打开时后台预热；结果显示遵循“显示敏感信息”脱敏，不新增线程/依赖；
- 默认页 = 进程；进程页全宽表格、顶部 Segmented `应用/树/列表`、默认应用视图按统一分组规则（ADR-0032/0037/0048/0050；可选按可执行文件名、分区或统一列表）；System Idle Process（PID 0）为空闲伪进程，不进入进程列表/分组/计数/历史/CLI/MCP（原始快照保留）；默认列：名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况（估算）；29 列可选、表头两行 54 px、友好名称/服务主机名/浏览器子进程角色与 32 位（WOW64 + PE 头回退，主程序分组，描边徽章）标识、语义热图；所有列可点击排序、拖动换位、拖动边界调宽（无横向滚动条）；无覆盖搜索框的选中操作条，多选批量动作进入右键菜单；双击/右键/Enter 打开右侧 320–640 px 非模态详情 Sheet（宽度按内容宽−300 动态夹取；正式最小 800×520 仍保持右侧默认 448 px、上限 500 px、主区 ≥300 px，概览瓦片固定两列并在 ≤680 px 高收紧头部/操作条/正文间距；仅 <800 px 原型降级为底部抽屉 30%–90%；含签名/哈希、等待链、UAC 虚拟化、转储、泄漏提示、观察与窗口操作）；「详细信息」由详情 Sheet 承载，不设独立用户页；
- 性能页采用页面内左侧资源列表（CPU/内存/磁盘/网络/GPU 多卡含核显/电池如有/NPU 条件显示 + 迷你图，220–460 px 可拖，资源卡可整卡拖动排序持久化）+ 右侧概览/详情二级视图；概览含 60/120/300 秒大图（悬停竖线/实际值）+ 统计卡（窄窗统计卡移到图下）；详情含 CPU 指令集/C-State、内存 SMBIOS 插槽、磁盘健康/SMART、网络适配器信息、GPU 引擎表、电池双图与详情；硬件/电池详情用非模态 Sheet；GPU 温度标准 API 可得时显示，CPU/主板温度不做；实测 GPU 瓦数不做；
- 历史页：1h/24h/7d、KPI 5 卡、趋势图 + 事件时间线、Top 进程（20 行）与右侧 340 px 历史警告卡统一 820 px 高、回放、观察列表、`.wtrace` 导出/只读导入；进程页诊断横幅（≤3 条单行全宽，>3 条最多 10 个紧凑块 + `⋯` 更多打开提醒中心）与底部 Toast；
- 响应式与拖拽：按窗口容器宽度 XL/L/M/S 断点 + ≤680 px 紧凑高度重排；最小窗口 800×520（S 档 800–959 为正式紧凑档；800–959 px 性能页全程保持左侧资源栏并可纵向滚动、详情 Sheet 全程保持右侧，≤560 px 高时性能概览纵向滚动并保持绘图区/核心/GPU 最小高度，ADR-0058）；最小/最大/默认尺寸统一由 Domain `ResizeConstraints` 定义；列宽拖动/复位/键盘、全列换位、Sheet/性能侧栏分隔线、表头/资源卡 `VisualProps` 纯合成拖拽按 `docs/wintask-layout-and-drag-spec.md` 实现，活动拖动 `Esc` 由共享 `ResizeInteraction` 优先取消；不设移动端卡片流；
- 视觉：Shadcn 中性色 + Windows 11 Mica/系统强调色；Win10 纯色回退；浅/深/高对比；统一动效 token 120/160/180 ms 与“减少动效”总开关；行高默认 32 px、紧凑 28 px；W-Pulse 品牌图标嵌入 exe/窗口/任务栏/托盘/关于页；详见 `docs/wintask-ui-ux-spec.md`；
- UI 状态只保存离散状态（页面/选中/排序/列配置/筛选/暂停/详情开关/窗口与面板尺寸）；快照只读；数值/图表走 paint-only，不在 16 ms 循环写 `State<T>`。

### 7.2 `ProcessTable` 混合渲染

```text
Snapshot + ViewState(sort/group/search/selection)
        │
        ▼
ProcessViewLogic（纯逻辑：可见行索引/分组/树/排序）
        │
        ▼
ProcessTable（AwAUI 组件，ADR-0010 自绘表体）
  ├─ 表头：DOM 列、排序、列宽拖动/键盘/右键菜单、aria-sort
  ├─ 滚动：原生滚动容器 + 透明占位块 + ScrollController
  ├─ 表体：视口 DrawingSurface 绘制可见行（滚动只 InvalidatePaint）
  │    ├─ 文本：TextLayout + 256 项有界缓存 + 值键控单元格文本缓存（ADR-0059）
  │    ├─ 热图/状态/电源条/应用图标：ProcessTablePainter 直接绘制
  │    └─ 语义镜像：64 槽 DOM 行（aria-label/posinset/selected）
  └─ 交互：选择、键盘、右键菜单、UIA
```

- 可见行由 64 槽语义镜像承载 `row`/`columnheader`、`aria-label`、`aria-posinset/setsize`、`aria-selected`，UIA 可读；Narrator 实机朗读待验证；
- 只绘制可见行（实测初始约 24、最大 25 行）；默认行高 32 px，可选紧凑 28 px；表头 54 px 两行（汇总 + 标题/排序箭头，列间细竖线）；
- 文本缓存 + 图标缓存；热图/状态/电源条/进度条/32 位统一描边徽章/友好名称由 `ProcessTablePainter` 局部绘制；列缓冲为 `ProcessColumns`（SoA），UI 刷新不创建完整 `ProcessRow[]`；
- 滚动/悬停只 `InvalidatePaint` 不重建元素树；分组模型在进程集合/身份/树/显示标签不变时复用结构并重绑新快照行视图，仅结构变化重建；搜索/排序/折叠/分区/语言只做投影复用，不重复分组（ADR-0059）；
- 指标行/搜索/选中/表头汇总刷新走 `ProcessTable.Sync` 增量路径：补丁语义行标签、绑定式刷新表头汇总并重绘，不重建表头/表体 DOM；列、列宽、排序、行高、语言、模型或行数变化才整树重建（ADR-0059）；
- 指针悬停/菜单打开冻结行顺序；恢复后重排；
- 列宽/列顺序/可见性由 `ProcessTable` 视图逻辑与列配置管理；所有列（含名称列）可点击排序、拖动换位、拖动边界调宽并持久化；拖动使用 `VisualProps` 纯合成跟手/让位与 FLIP 收敛，不重建行，1 秒采样刷新保持拖拽状态（详见 `docs/wintask-layout-and-drag-spec.md`）；
- 响应式按窗口容器宽度（XL/L/M/S + 紧凑高度）重排，进程表/管理表不出现横向滚动条；最小窗口 800×520；
- 无障碍：Narrator 实测 + 键盘全路径 + 高对比；分隔条 `role=separator`/`aria-valuenow`。

### 7.3 图表

- 性能页动态图表（主图/子图、侧栏迷你图、逻辑核图、GPU 引擎/显存/内存、磁盘/电池/NUMA 子图）使用 `DrawingSurface` + `ChartPlotPainter`/`ChartStyleCache` 直接绘制（`FillArea`/`DrawPolyline`/`DrawEllipse`/`LinearGradientBrush`/`ClipRect`），不再每拍构造/解析 SVG；视图坐标按原 `viewBox` 线性映射到内容框、描边 non-scaling，N/A 断段不插值、真实 0 保留、单点绘制标记（ADR-0062）。
- 数据 1 s 更新：`LiveRevision` 修订变化时组件返回缓存节点并调用 `InvalidatePaint()` 重绘，不重建页面骨架或图表元素树；样式/文本布局缓存每组件有界 LRU（area 12 / core 6 / text 24），卸载清空；不使用 `InvalidatePaint(Rect)` 局部绘制与 `DisplayList`/离屏位图缓存。
- `Charts.*` SVG 仅保留给低频历史页（`Charts.Area`/`Charts.Sparkline`，按需/10 秒节流刷新）与逻辑核背景空心数字 `Charts.CoreIndex`（由 `CoreIndexView` 静态缓存，不在每拍刷新重建，单列白名单）；`Charts.CoreChart`/`Charts.MiniChart` 生产节点已移除，性能图表统一走 `ChartPlotPainter`/`ChartStyleCache` 与 `DrawingSurface`（ADR-0062，UI-07 守卫固定白名单；`MiniChartMarkup` 仅作测试几何 Oracle）。
- 默认渲染后端为单线程软件光栅（ADR-0063），显式 `--d3d`/`AWAUI_RENDERER=d3d` 保留真实 D3D11 验证路径；页面历史状态离开即释放，SQLite 读连接 `cache_size=-2048`、WAL `wal_autocheckpoint=512`，热环按实际样本数分配并按需收缩。
- 性能页区域使用 `LiveRegionHost` 结构签名缓存 + `Text.Bind` 叶子：统计卡、逻辑核/NUMA 卡、GPU 概览/引擎卡、内存/磁盘/电池额外区块、蓝牙概览按结构键跳过未变化重建；性能详情页 `DetailView` 使用静态卡片结构 + 逐字段绑定（结构键含资源/语言/SmartHex/敏感显示/硬件/加载态/GPU 引擎结构），动态 `aria-label`/`title` 按修订更新。
- 进程详情 Sheet 的 CPU 迷你图使用 `StaticChartAreaView`（DrawingSurface，无悬停覆盖层）避免详情打开时每拍解析 SVG；历史页图表保留 `Charts.*` SVG（按需/10 秒节流刷新）。
- 不可见/最小化停止动画；避免每帧 `ClipPath`+`StrokePath`、整容器旋转、每帧 `PushLayer(opacity)`。

---

## 8. 命令、权限与替换（Q8）

### 8.1 命令管线

```text
UI 发起 ProcessCommand(ProcessKey, Kind, Options)
  → 校验目标/参数
  → Policy（关键进程/冻结/dwm/自身/Realtime）
  → 权限判断：标准权限可做 / 需要管理员
  → 需要时 UAC 启动同 exe --elevated-helper
  → Helper 校验调用者/命令白名单/ProcessKey/参数
  → 执行 Win32 操作
  → 结构化 CommandResult
  → UI 反馈/刷新；本地审计日志
```

- 结束进程/进程树、优先级、I/O/内存优先级、CPU 集、效率模式、暂停/恢复、运行新任务、重启资源管理器、转储、窗口操作、UAC 虚拟化、规则应用（0.3.0 已实现）；
- 关键进程/`dwm`/自身硬保护；冻结进程拒绝暂停/恢复；`Realtime` 需确认；结束前展示影响；
- 超时/断线不自动重试破坏性操作，先刷新确认；错误结构化，不泄漏系统原文。

### 8.2 权限与安全

- 默认中等完整性；不默认管理员；按次 UAC Helper；可选管理员重启；
- v1 无服务、无驱动；0.2/0.3 不引入常驻 LocalSystem 服务；内核传感器/内核驱动后续再说，不纳入 0.1.0/0.2.0/0.3.0；
- 替换 TM：默认关闭；设置里一键启用/恢复；IFEO `Debugger` → `WinTask.exe --launcher --task-manager`；安全模式回退原生 `taskmgr.exe`；不删除 `taskmgr.exe`；不覆盖第三方 Debugger/策略；AV 误报说明 + 热键替代；
- 更新：GitHub Releases 官方 HTTPS（启动延迟检查可配置，默认开启；关于页可手动检查）+ `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode 校验；版本/TagName/资产 URL tag 一致性校验；更新器等待旧进程退出、5 s 健康窗口，失败回滚并保留 `.old`；零遥测；日志脱敏。

---

## 9. 诊断与历史集成（0.3.0）

- `DiagnosisEngine` 纯本地规则、确定性；输入当前快照 + 7 天历史 + 可选深挖（WCT/栈）；
- 规则（7 条）：CPU 饱和（短时/持续）、内存压力、磁盘慢、GPU/NPU 瓶颈、等待链挂起、泄漏提示、网络带宽；
- 每条规则 ID/版本/阈值集中；证据引用进程/时间/指标/等待链节点；结果带置信度/可用性；
- UI：进程页诊断横幅 ≤3 条单行全宽，>3 条最多 10 个紧凑块 + `⋯` 更多打开提醒中心；历史页诊断建议与历史警告列表；点击证据跳转；单轮预算 ≤20 ms，超时跳过标部分结果；
- 不依赖云/AI；只读 CLI 与 MCP（默认关闭、同用户命名管道、字段过滤、白名单工具）已在 0.3.0 实现。

---

## 10. 错误、健康与背压（Q6/Q10）

- `Result<T, WinTaskError>` / 结构化 `ErrorCode + Stage + NativeCode`；预期失败不抛异常；
- 异常只用于 bug/不可恢复错误；顶层捕获脱敏日志；不把堆栈/系统原文抛给 UI；
- `SourceHealth`：`LastSuccess`、`LastError`、连续失败、退避；
- 有界队列：满时丢最旧/合并；丢弃计数可观察；不无限堆积；
- 历史写失败提示，不阻塞 UI；ETW 丢事件标注数据不完整；
- 深挖辅助进程超时终止，返回部分结果；UI 明确区分有效/估算/不可用/过期。

---

## 11. 性能预算与可观测性（Q13）

| 指标 | 0.1.0 目标 | 测量 |
|---|---|---|
| 冷启动到首帧（NativeAOT） | ≤400 ms | 进程创建→首帧（ETW/窗口探针） |
| 热启动/二次启动 | ≤150 ms | 单实例唤醒 |
| 页面切换 | ≤50 ms | UI 帧时间 |
| 1000 行进程表滚动 | 60 fps（P95 ≤16.7 ms） | 窗口探针/帧时间 |
| 排序 | ≤100 ms | 排序耗时 |
| 选中/键盘移动 | ≤16 ms | UI 帧时间 |
| 结束进程反馈 | ≤100 ms（真正终止异步确认） | 点击到反馈 |
| UI tick | ≤4 ms | 界面线程时间 |
| 空闲 CPU | ≤0.2% 单核（1 s 采样） | 自监控 + 外部计时 |
| 空闲工作集 | ≤80 MB（目标 60 MB） | `GetProcessMemoryInfo` + 窗口探针 |
| 单文件体积 | ≤40 MB（冲刺；可接受 50–60 MB） | 发布产物 |

- **0.3.0 实测（2026-12-24）**：1000 行排序 P95 1.254 ms、平滑 P95 2.184 ms、跳转 P95 12.467 ms；热启动平均 130.3 ms / P95 146.9 ms；UI tick P95 0.04–0.07 ms；启动工作集 114.2–119.9 MB / 私有 73.2–76.1 MB（≤80 MB 门禁未达标，列为后续优化项）；单文件 27,035,136 字节；
- 计量器：帧时间、UI tick、快照耗时、各源耗时、队列深度/丢弃、租约数/池命中、GC 分配；本地环形诊断，默认不上传；
- 自监控：WinTask 自身显示在进程表；
- CI 固定硬件/VM 门禁；发布 AOT 跑同一套 benchmark；超阈值阻断；不允许“功能重要”绕过。

---

## 12. AOT、依赖与品牌

### 12.1 依赖治理（Q11）

- 运行时白名单：`AwAUI`（含 `AwAUI.Desktop.App`、构建期样式生成 `AwAUI.Markup`、测试用 `AwAUI.Headless`）、`Microsoft.Data.Sqlite` + SQLite 原生库（0.3.0，单文件内嵌校验释放）、`TUnit`（测试）；其他新增必须写 ADR；
- AwAUI 依赖与样式治理见 ADR-0064（2026-12-29 后续修订）：运行时/平台/原语由 `AwAUI` 提供，`AwAUI.Markup` 在构建期从 `Styles/app.css` 生成 `TailwindStyles`；未使用的 `AwAUI.Shadcn`/`AwAUI.Tailwind`/`AwAUI.Icons.Lucide` 包引用已移除（源码与编译产物均无引用）。生产样式源为本地 `ShellStyles.Css` 与根语义属性，图标为自研 `WtIcons`；`ShellStyles.Css` 保持单常量，若拆分编译期片段须字节一致并重跑黄金；
- 禁止运行期反射、`Type.GetType`、`Assembly.Load`、`dynamic`、表达式编译、EF Core、Newtonsoft、WMI/System.Management；
- 源生成：System.Text.Json、GeneratedComInterface、CsWin32、LibraryImport、AwAUI `.awaui`；
- WinRT 窄例外（ADR-0053）：仅允许 `src/WinTask.Windows/Bluetooth/` 引用 `Windows.Devices.*`/WinRT 投影，用于只读蓝牙采集；Windows 项目 TFM 为 `net11.0-windows10.0.19041.0`（min 19041）、稳定 SDK 投影 `10.0.26100.87`，并以 `[assembly: GeneratedWinRTExposedExternalType(typeof(string[]))]` + `AllowUnsafeBlocks` 支持 AOT 下的 `FindAllAsync(selector, string[] properties)`；Domain/Engine/UI/Storage/Desktop 不得引用 WinRT 类型；不引入第三方蓝牙库、CsWinRT 包或外部进程；
- 第三方必须 AOT/trim 干净、干净 VM 启动、许可兼容、SBOM、漏洞审计；
- 中央包管理 + `packages.lock.json` 锁死；不修改 AwAUI 源码；缺能力用公共原语或上游。

### 12.2 品牌命名（开发期）

- 开发期项目、解决方案、二进制、应用/窗口/托盘/关于页显示名统一使用 `WinTask`；
- 对外公开品牌、商标、域名、应用商店名称在商业化前再统一评估和清关；
- 当前文档与代码不预置其他公开品牌名。

### 12.3 品牌/许可

- 项目许可证：MIT（完全免费开源；不复制 AGPL 代码；第三方许可逐项登记）；
- 单文件 `WinTask.exe`；Helper/Launcher/Updater 用同一 exe 子模式；
- EV 签名（证书可用时；0.1.0–0.3.0 未签名发布）；零遥测；默认不联网（启动更新检查按设置可关闭，ADR-0031）；手动/可配置启动更新检查；失败保留旧版并回滚。

---

## 13. 跨平台与扩展边界

- `Domain/Engine/UI/ViewLogic` 平台无关；`WinTask.Windows` 只做 Windows 适配；
- 0.1.0/0.2.0/0.3.0 不写 Linux/macOS 适配器，不做跨平台测试，不为抽象牺牲 Windows 热路径；
- 未来 Linux/macOS 新增 `WinTask.Linux`/`WinTask.macOS` 适配器（`/proc`、libproc、mach、权限模型），替换组合根，复用 UI/Engine/Domain；
- 插件/远程/服务/驱动后置（v1.5+）；内核传感器/内核驱动先不做，后续再说；
- 0.3.0 不做内核驱动；硬件页只读标准 API（温度/功耗/驱动型传感器后续）。

---

## 14. 测试、质量与架构守护

- **Domain/ViewLogic**：纯单元测试；固定快照夹具；口径/规则/排序/分组/树；
- **Engine**：端口测试替身；可控 `TimeProvider`；故障注入（超时、缺数据、权限拒绝、租约泄漏）；
- **UI**：AwAUI.Headless；`RunFrame()`；`BuildCount`；UIA 语义；黄金截图（浅/深/高对比/200% DPI/中文长文本）；
- **Windows**：一次 VM 集成；NT/ETW/PDH/SCM/Restart Manager/WCT/IFEO/UAC；
- **性能**：自研性能探针 + 窗口探针 + 性能诊断工具；CI 门禁；
- **AOT**：发布候选干净 VM 启动、各页、关键操作；
- **架构测试**：依赖方向、UI 禁止 Win32/P/Invoke、禁止未登记 `unsafe`/`DllImport`、禁止反射；
- **稳定性**：7 天 soak（0.3.0 目标）/72 h（0.2.0 历史）、句柄/内存增长、休眠/唤醒、RDP/软件渲染、历史长写；0.3.0 实测分项目 237/237 测试、42/42 黄金截图、15.3 s soak 冒烟，完整 7 天 soak 未执行（ADR-0038）。

---

## 15. 反模式清单

- UI 线程采样/读盘/P/Invoke/等网络；
- 每 16 ms 定时器改 `State<T>` / 重建整表；
- 全局可变快照/无租约共享/缓冲提前归还；
- 每进程/每行重型组件或闭包；
- WMI 代替 NT/ETW/PDH；
- 为跨平台抽象污染 Windows 热路径；
- 业务逻辑写进 `.awaui` 事件；
- 引入 EF Core/反射 ORM/动态插件/消息总线；
- 默认服务/驱动/管理员；默认替换 TM；
- 自定义二进制历史格式第一版；
- `Task.Run` 包同步 IO、`async void`、`.Result`/`.Wait()`；
- 修改 AwAUI 源码或到处打补丁。

---

## 16. 结论

**WinTask 的架构以 Q1–Q14 为基线：**

1. 快照为骨架 + ETW 增量 + 元数据按需：一致、可解释、低延迟；
2. 执行域隔离 + 辅助进程：坏源不拖垮 UI；
3. SoA + 池化租约 + 有界缓存：低内存、零共享可变；
4. UI 拉取 + paint-only + 混合 ProcessTable：1000 行 60 fps 与 UIA 兼得；
5. SQLite 单库 WAL + 接口预留分区：可靠历史，不先造格式；
6. 标准权限 + 按次 UAC + 默认无服务/无驱动：安全与信任；
7. 预算即代码 + AOT/依赖治理：性能/质量可回归；
8. 开发期统一名称 WinTask、MIT 开源、单文件、零遥测、默认不联网（启动更新检查可配置关闭，ADR-0031）。

**文档完。**
