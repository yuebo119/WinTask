# ADR-0050：统一应用分组规则（Work Unit、包身份、受控进程树与规范化路径）

- 状态：已接受
- 日期：2026-12-26
- 关联：ADR-0032、ADR-0036、ADR-0037、ADR-0047、ADR-0048、ADR-0049、`src/WinTask.Domain/ProcessModels.cs`、`src/WinTask.Domain/Ports.cs`、`src/WinTask.Domain/ProcessColumns.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessGrouping.cs`、`src/WinTask.Engine/SelectionLogic.cs`、`src/WinTask.Windows/PdhWorkUnitSource.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessPage.cs`、`tests/WinTask.Engine.Tests/ProcessGroupingRulesTests.cs`、`tests/WinTask.Engine.Tests/WorkUnitSamplingTests.cs`

## 背景

旧默认应用视图分组（ADR-0032/0037/0048）存在三类偏差：

1. 仅按 exe 名/单层包键和进程树近似聚合，无法表达 Windows 10/11 中 Work Unit（WebView2 等宿主与所属应用）、显式 AUMID、单应用包/多应用包及不同路径/会话同名进程的实际归属；
2. 同身份的后代与父树混合遍历，容易把不同强身份子进程吞并入父应用，或把独立后台树按同名可执行文件全局合并；
3. 分区规则只看旧宿主名单与 System32 路径，缺少关键进程（`IsProcessCritical`）、包身份用户应用、第三方路径排除，以及内部组键与显示字段的分离。

用户要求按照“最接近 Win11”的完整规则重写进程分组与分区，统一设计并高效实现，保持既有汇总、N/A、排序、折叠、搜索与展示口径。

## 决策

### 1. 身份优先级与解析

每条进程行在采样快照中独立解析内部身份，优先级固定为：

```text
Work Unit 归属 > MSIX 包身份（PFN/AUMID） > 显式 AUMID > 校验后的进程树 > 规范化完整 exe 路径（+会话）兜底
```

- **Work Unit**：新增独立源 `PdhWorkUnitSource`，并行采集 PDH `\Work Unit(*)\Host Process ID` 与 `\Work Unit(*)\App Owner Process ID`，按实例名配对计数器值（不信任实例名中的 owner 片段）。仅接受有效整数 PID、`host != owner`、宿主唯一且不存在冲突 owner 的映射；无效/非有限/越界/冲突/自环实例忽略。
  - Engine 再次校验宿主与 owner 均存在于当前快照且非系统宿主；沿 owner 链解析 owner 的自身最终组键（包/AUMID/路径/更上游 Work Unit，最多 8 跳并拒绝环）。
  - 有效映射的 host 行使用 owner 的最终身份键（`IdentitySource=WorkUnitOwner`）并记录 `WorkUnitOwnerPid` 供诊断/详情；owner 退出、owner 缺失、环或无效时自动回退到 host 自身包/路径身份，绝不把 owner PID 永久缓存为组键。
  - 打包的 host 同样被有效 Work Unit 归属覆盖（Work Unit 优先于 PFN/AUMID）；系统宿主不与普通应用按 Work Unit/包身份合并。
- **包身份**：`Grouping.PackageKeyFor`/`TryPackageKey` 产出稳定内部键：
  - 单应用包：`pkg:<PackageFamilyName>`（原 `pfn:` 前缀由 ADR-0048 修订为 `pkg:`）；
  - 多应用包（`PackageIsMultiApp`）且存在 AUMID：`aumid:<AUMID>`；
  - 仅有显式 AUMID 的未打包应用（无包族名/包全名）：`aumid:<AUMID>`；
  - 无包/查询失败返回空并回退后续优先级。仅缺失包族名时继续从包全名/AUMID 推导。
  - 清单可用性：`PackageManifestInfo.IsKnown` 区分“已解析清单”和“读取失败/缺失”；已解析清单的 `IsMultiApp`（可见应用数 > 1）为权威结果。清单未知且未标记多应用时，`ProcessMetricsTracker` 在当前快照内按包族名聚合同族 AUMID，若出现 ≥2 个不同 AUMID 则推断为多应用包并按 `aumid:` 拆分；只观察到一个 AUMID 时保守保持 `pkg:`，清单已知为单应用时不受该推断影响。
- **路径兜底**：`Grouping.PathKeyFor(path, sessionId)` 将去引号/空白后的完整路径经 `Path.GetFullPath` 规范化（分隔符、`.`/`..`、尾斜杠），以 `exe:<session>:<normalizedPath>` 作为内部键；缺失路径时不得按同名进程全局合并，必要时分配 `proc:<session>:<pid>:<creation>` 不安全单例键。
- **关键进程**：在 `WindowsProcessMetadataResolver` 已有 `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` 句柄上调用 `IsProcessCritical`，写入 `ProcessMetadata.IsCritical`，快照列用 `ProcessFlags.Critical` 位与该列保存；查询失败保持未知，不伪造 false/true。
- **列与缓存**：SoA `ProcessColumns` 新增 `GroupKeys`、`IdentitySources`、`WorkUnitOwnerPids`，`ProcessRow`/`ProcessRowView` 暴露对应字段与 `IsCritical`；`ProcessMetricsTracker` 复用规范化路径/包键驻留有界缓存，避免每拍每行重复拼键。

### 2. 受控进程树与组构建

分组模型 `ProcessViewLogic.ProcessGroupingModel` 对每份快照/分组模式只构建一次：

1. **强身份预分组**：`pkg:`/`aumid:` 来源与有效 `WorkUnitOwner` 为强身份；强键相同的行（包括 Work Unit owner 回退行或共享同路径的 host/owner）归入同一桶。系统宿主边界（`IsSystemHostProcess`）要求宿主名单命中且路径位于 Windows 安装目录下；路径缺失时保守按名称判定，路径位于 Windows 目录外（如 `C:\Apps\svchost.exe`）时视为普通程序，可正常参与包/Work Unit/树分组；系统宿主不因包身份强分组，保持边界单行。
2. **根选择确定性**：拥有真实可见窗口优先；其次非 Session 0 的交互用户会话优先（即使双方均无可见窗口）；再按创建时间更早、PID 更小；与输入行顺序无关。强组成员原因：根为 `MainWindow`/`GroupRoot`，其余按来源记 `PackageIdentity`、`AppUserModelId`、`WorkUnitOwner`，同键回退成员记 `SameExecutable`。
3. **有效父子链**：父进程存在、非自环、父创建时间不晚于子、非系统宿主/Explorer shell 边界；强身份子进程不接入普通父树，不被不同身份父树吞并。打包父进程仅接入包目录内的普通后代；Work Unit/AUMID 强根可带普通后代；普通后代跟随树根（`ChildProcess`/`SameExecutable`）。
4. **可见窗口入口**：无父/边界后的可见窗口根按身份键（强身份或路径键）合并应用组，再遍历所有普通后代。
5. **后台树**：无可见窗口的剩余普通树独立成组（根 `GroupRoot`，同键后代 `SameExecutable`，异键后代 `ChildProcess`），≥2 成员为可折叠组、单成员平铺；独立后台树之间不按 exe 名或相同路径全局合并；同路径后台树仅在已有可见应用组时作为其后台成员归入（旧兼容语义）。
6. **系统宿主与剩余行**：系统宿主始终独立单行（边界），不被任何应用吞并；循环/剩余行按单例兜底，保证每个进程在任一分组模式只出现一次。
7. **显示与内部键分离**：组标题/行显示名称继续走 `ApplicationName > DisplayName > 文件基名` 与 Session 0 主程序选择（ADR-0036/0037）；`pkg:`/`aumid:`/`exe:`/`proc:` 等内部键绝不写入 `Name`/`DisplayName`/`ApplicationName`/`GroupName`，详情“分组”显示组友好标题而非内部键；回退图标颜色键由显示名/旧包键推导（`IconColorKey`），避免内部键变化改变图标配色。

### 3. 窗口与分区规则

- 窗口归属沿用 ADR-0048：DWM cloaked 窗口排除；`ApplicationFrameWindow` 顶层可见窗口归属直接子 `Windows.UI.Core.CoreWindow` PID，普通 Win32 不变；`FindVisibleWindowForProcess` 返回顶层 frame HWND（`EnumWindows` 匹配归属 PID）。
- 可见应用窗口过滤（`WindowsNative.IsVisibleAppWindow`，用于快照可见窗口扫描与 `FindVisibleWindowForProcess`）：原始不可见或 cloaked 排除；`WS_EX_TOOLWINDOW` 且无 `WS_EX_APPWINDOW` 排除；无 `WS_EX_APPWINDOW` 且存在 owner 的附属窗口排除；非最小化且窗口矩形宽或高 ≤0 排除；最小化窗口保留，`GetWindowRect` 失败时保守保留。`WS_EX_NOACTIVATE` 与 COM 窗口属性 AUMID 路径仍暂缓。
- 分区：
  - **应用**：组内有真实可见应用窗口且非纯系统宿主树；可见窗口单行（含带可见窗口的系统宿主单行）同样归入应用，不再落入后台；
  - **Windows 进程**：无真实可见窗口，且满足 `IsProcessCritical`、PID 0/4、核心宿主名单（须位于 Windows 目录或路径缺失）或 System32/SysWOW64/WinSxS 系统路径，并且不是带包身份的非系统宿主用户应用、Explorer shell 边界或第三方路径（路径存在时须位于 Windows 目录下）；
  - **后台进程**：其余进程（含无窗口打包应用、独立后台树、系统宿主之外的普通单行）；
  - **统一列表**：只移除分区标题，不改变分组、顺序与分类口径。
- 26H2“统一类别”仅在 Domain 预留 `IApplicationGroupProvider`/`ApplicationGroupAssignment` 扩展接口，不硬编码 Defender 或猜测未公开机制；当前无默认提供者。

### 4. 模型缓存、投影与状态迁移

- `AppModel` 以快照引用 + `GroupingMode` 缓存 `ProcessGroupingModel`（`GroupingModelBuildCount` 可观测）；搜索、排序、折叠/展开、分区、语言切换只做投影，复用模型；新快照或切换分组方式才重建。
- `AppModel.RefreshFromSnapshot` 用旧/新模型的 `ProcessKey -> GroupKey` 映射迁移 `ExpandedGroups`，元数据或 Work Unit 到达导致组键变化时保留展开状态并移除失效键；分区键 `section:*` 保留在 `CollapsedGroups`。
- 分组选择、右键菜单、详情、导航和 `SelectionLogic.SelectGroup` 均走模型行键/成员查询；旧 `ExecutableName` 分组保持旧语义。
- 分组聚合口径不变：CPU/CPU 工具/内存/磁盘/网络/GPU 仅累加有效值（缺失不按 0），电源取最高档，全 32 位才标 32 位；N/A 永远排最后；搜索匹配组标题/根/主程序，否则只显示匹配成员并自动展开。

### 5. 性能、依赖与安全

- 不新增 NuGet 包、线程、WinRT、COM、WMI、反射或 `dynamic`；不修改 AwAUI；互操作新增声明全部位于 `WinTask.Windows/Interop/` 且使用 `LibraryImport`。
- `PdhWorkUnitSource` 首次计数器注册放到后台任务，不阻塞首拍；通过 `SamplingSources.WorkUnit` 接入 `SamplingCoordinator` 并行源，复用源预算（默认 2 s）、每源健康与退避（1→2→5→30 s）；失败只降级 Work Unit 回退，不阻塞快照发布，也不把失败当 0。
- 路径/包键驻留有界缓存；分组模型每快照 O(N) 构建，视图投影只做筛选/排序/折叠；无新增持久化或外部通信。
- 隐私/权限边界：Work Unit 与 `IsProcessCritical` 均为标准用户可读的公开只读系统 API；不记录命令/路径到日志，不新增提权；组键仅内部使用，UI/复制文本不输出内部键。

## 影响

- 进程页默认分组可识别 WebView2 等 Work Unit 宿主所属应用、单应用包 `pkg:`、多应用/显式 AUMID `aumid:`、规范化路径+会话兜底及关键进程分区；同名不同路径/会话不会误合并，独立后台树不再全局合并，系统宿主边界保持单行。
- 公共契约扩展：`ProcessGroupReason` 新增 `WorkUnitOwner=6`、`PackageIdentity=7`、`AppUserModelId=8`；新增 `ProcessIdentitySource`；`ProcessFlags.Critical=1<<9`；`ProcessColumns`/`ProcessRow`/`ProcessRowView`/`ProcessMetadata` 追加可选字段/列（含 `PackageManifestKnown`）；旧调用方与旧 `ExecutableName` 分组兼容。
- 旧 ADR-0048 的 `pfn:` 前缀与“包进程完全独立树/其余成员 `SameIdentity`”由本 ADR 修订为 `pkg:`/新身份原因/Work Unit 优先级；ADR-0032/0037 的树/分区边界由本 ADR 扩展。
- 内部组键格式变更使视图行 `GroupKey`/持久折叠键在快照内变化，但显示文本与图标颜色保持稳定；黄金截图 55 张逐像素不变。

## 备选与取舍

- **只用包身份 + 进程树，不接入 Work Unit**：WebView2/多宿主应用仍会被归到 Microsoft 宿主或拆散，不能覆盖 Win11 “最接近”目标；不采用。
- **用 COM 窗口属性查询显式 AUMID**：会引入 COM 生命周期/AOT 封送复杂度与窗口遍历开销，且本机证据不足；本次仅用公开 `GetApplicationUserModelId` 作为显式 AUMID 来源，窗口 COM 路径暂缓。
- **按 exe 名合并后台同名进程**：会误合并独立后台树/不同路径应用；改为规范化完整路径+会话并禁止独立后台树全局合并。
- **把所有 Work Unit/包宿主都当应用入口**：会打破系统宿主边界；改为系统宿主名单优先排除、包目录内普通后代才跟随强根、其余后代独立。
- **每次视图投影重建分组**：搜索/排序/折叠/分区/语言都会重复 O(N) 分组；改为 `ProcessGroupingModel` 每快照一次构建并缓存，投影复用。
- **新增统一类别扩展服务/驱动**：违反 v1 无常驻服务/驱动与零遥测；仅保留 `IApplicationGroupProvider` 扩展缝。

## 验证

- 2026-12-26 边界补强后串行全量 **359/359** 通过：Domain 20、Engine 122、Windows 集成 56、UI Headless 142、Architecture 19；`dotnet format WinTask.slnx --verify-no-changes` 退出码 0。新增/扩展测试覆盖：manifest 未知时同包族多 AUMID 拆分、已知清单保持 `pkg:`、第三方同名宿主不再作为边界且可参与 Work Unit/树分组、Windows 目录宿主保持边界单行、可见系统宿主单行归入应用、强身份同包跨会话根选择（可见窗口优先于用户会话，均无窗口时用户会话优先）、独立进程创建可见/隐藏/工具/带 owner/零尺寸/最小化窗口验证 `IsVisibleAppWindow` 过滤与保留规则。
- 早期实现串行全量 **343/343** 通过：Domain 20、Engine 119、Windows 集成 53、UI Headless 132、Architecture 19（含 9 项新增规则测试与 2 项 Work Unit 采样测试、3 项 Headless 模型复用/Work Unit/显示泄漏测试、1 项 Windows 实机探针测试）。
- 实机 `PdhWorkUnitSource` 探针在 Windows 10 22H2 x64 上读到 5 个 WebView2 host → 同一存活 owner 的有效映射；无效实例被忽略；`IsProcessCritical` 在已有句柄上对当前进程返回 false 可读。
- 性能探针 30 次：排序 P95 **1.2534 ms**、平滑帧 P95 **2.463 ms**、跳转帧 P95 **5.877 ms**；英文扫描、漏洞审计通过；55 张黄金截图与 `golden-20261226-16` 逐像素一致。
- NativeAOT 单文件发布成功：`WinTask.exe` **27,759,104 字节**，SHA-256 `11d0e1c338b8227717d55ddf3fb0a18c6057730ba6b10ae02873788ad767fe1f`；`--version` 与 `--cli performance --json` 冒烟通过。
- 未验证/延期：`WS_EX_NOACTIVATE` 窗口过滤；COM 窗口 AUMID；26H2 统一类别真实 provider；真实 UWP/Win11 多虚拟桌面、200% DPI/Narrator/IME 实机差分（本机无 Win11 测试机）；PDH 读取与快照之间的 owner PID 复用竞态（尽力按当前快照校验，无法从 PDH 获取创建时间）；清单读取失败且当前快照只运行单 AUMID 时无法证明多应用包（保守 `pkg:`，出现第二个 AUMID 后自动拆分）；7 天 soak 与空闲工作集门禁仍按 0.4.0 未完成项跟踪。
