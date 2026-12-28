# WinTask 全量重审与极致性能优化任务清单（v1.0）

> 执行清单，配套 [全量重审与极致性能优化方案 v1.1](wintask-full-reaudit-optimization-plan.md)。状态：`- [ ]` 待办、`- [~]` 进行中/部分完成、`- [x]` 已完成（附证据）、`- [!]` 阻断（写明原因与解除条件）。基线为 `db3c346`；本清单仅规划任务，不代表任何项已实施或已验证。

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-27） |
| 对应方案 | [方案 v1.1](wintask-full-reaudit-optimization-plan.md) |
| 代码基线 | `db3c346cfcec7c3fe25baea454f6856492240f95` |
| 任务总数 | **93**：A01–A06（6）、B01–B16（16）、C01–C13（13）、D01–D13（13）、E01–E17（17）、F01–F16（16）、G01–G12（12） |
| 当前进度 | **75 完成 / 18 部分完成 / 0 待办**（2026-12-28 收口；证据见各任务条目与 [验证记录](wintask-full-reaudit-verification-2026-12-28.md)） |
| 证据规则 | 每条完成项必须附：改动提交/文件、失败→通过的测试、验证命令与结果、性能原始数据（如涉及）、规格/ADR/验证记录更新；未执行的实机、AOT、长期运行明确列为未验证 |
| 完成定义 | 功能正确性与行为等价 + 新增/受影响/全量回归通过 + 格式与分析器零警告 + AOT/发布验证（按影响面）+ 性能/内存对照不回退 + 文档更新；缺一不得勾选 `[x]` |
| 约束 | 不新增运行时依赖；不改 AwAUI 源码；NativeAOT/裁剪零警告；单文件；标准权限；零遥测；不删测试、不弱化断言、不跳过、不压制警告；系统修改/删除类动作需单独授权 |

## 0. 执行规则

### 0.1 通用流程

1. 开始任务前读取方案对应章节、现行规格、ADR 与目标源码；复述任务边界、输入、输出与验收条件。
2. 行为缺陷先写能在旧代码上失败的回归测试；涉及 Windows 原生结构先用 SDK 头文件或固定原生字节样本建立布局断言。
3. 每次只做单一逻辑单元；独立提交并保持可回退。涉及快照所有权、历史格式、权限/确认、指标语义、CLI 输出格式的变更，先补 ADR 或规格记录。
4. 性能优化先验证行为/数值/视觉等价，再在同机同条件下做预热 1 次 + 正式至少 5 次的交替 A/B；记录原始数据、P50/P95/P99、最大值、分配、GC、工作集、线程和句柄。
5. 任务完成后更新本文件对应复选框、实际命令与证据位置，同时更新方案任务状态或验证记录。没有证据不得声称完成；未验证项明确列出。
6. 全流程遵守 `AGENTS.md` 与 `docs/README.md` 权威顺序；涉及删除、注册表/系统配置、发布、推送、外部上传的操作必须另行取得授权。

### 0.2 验证命令

开发期按改动面运行局部检查；收口运行与影响面匹配的完整门禁，必须使用当前源码与新产物：

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english
dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/<tag>.json
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/<tag>
```

说明：

- 黄金截图比较使用显式本地基线与非空固定集合；空目录/全白/透明图/缺项不能判通过；需在受控环境保存本次结果，差异人工审查后再更新基线。
- 入口文档不得硬编码测试计数（当前基线 `docs/README.md` 旧摘要含 `75/75` 会触发 `Entry_documents_do_not_embed_hardcoded_test_counts`）；执行文档收口任务时先修复既有违规，再重新运行完整架构守卫。
- 未运行全量构建/Object 未还原的项目不得以旧 DLL/旧报告作通过证据。

## 1. 阶段与闸门

| 阶段 | 任务集合 | 进入条件 | 退出（完成）条件 |
|---|---|---|---|
| A 可信基线 | A01–A06 | 审计基线固定，工作树干净 | 各测量探针可区分成功/退化/缺测，原始数据归档；A06 负对照能失败；无生产行为变化 |
| B 正确性与安全 | B01–B16 | A 基线可复现；P0 用例已最小化 | 原生布局/签名对照通过；身份未知/PID 复用不再失败开放；选择与命令目标一致；历史删除/导出、CLI 脱敏与确认审计通过；无新增依赖 |
| C 采样与快照 | C01–C13 | A04 计量可用；原始缓冲/租约测试先行 | 超时、补发、关闭无数据竞争；基础快照共享有 A/B 证据；辅助源补发不搬运全表；UI 通知有界；无旧映射归属；旧引用及时释放 |
| D 数据源真实性 | D01–D13 | 可控伪源与真实设备测试入口就绪 | 各来源 Fresh/Late/Stale/Unavailable/Recovered 状态矩阵通过；缺测不显示真实 0；Win10/Win11 真实对照记录；CLI 诊断来源完整 |
| E UI 性能与行为 | E01–E17 | 真实视口/DPI/渲染夹具；UI 等价断言可用 | 前台无主动阻塞 GC/同步 I/O；投影/绘制/文本/悬停/拖拽/无障碍/本地化回归通过；性能与内存达到目标或书面接受差异 |
| F 历史存储与查询 | F01–F16 | 可注入慢盘/故障；数据格式决策已记录 | 完整/分次/缺测/时间回拨边界统计一致；删除顺序确定；真实 SQLite/目标磁盘查询达到预算；导入导出安全；旧库可迁移恢复 |
| G 内存、生命周期与收口 | G01–G12 | 前述阶段有验证记录 | 全量门禁/格式/漏洞/AOT/真实 D3D11/DPI/Win10+Win11/长期压力结果可复核；资源/线程稳定；文档/ADR/验证记录完整 |

阶段依赖与并行边界沿用方案 §14.1–§14.2；不得跳过 A04/A05 直接声称优化收益，不得跳过 B04–B07 直接统一规则/分组，不得在 F03/F04 前上线分钟统计表。

## 2. 阶段 A：建立可信性能基线

### A01 修正启动探针缺测与退出判断（P1，规模 S，依赖：无）

- [x] 状态：完成
- 对应：方案 §13.2、§15.1；`tests/WinTask.StartupProbe/Program.cs:174-201`
- 修改：`tests/WinTask.StartupProbe/Program.cs`、相关测试/结果解析代码。
- 步骤：1) 逐项验证探头输出必需字段存在且为有限数值；2) 进程失败/超时/探针文件缺失/字段缺失一律非 0 退出并打印具体原因；3) 只解析完整输出，清理临时文件，确保失败路径终止本轮子进程；4) 增加缺字段、截断文件、超时、子进程提前退出四种失败测试。
- 验收：已知缺测数据必失败，成功运行输出字段完整；不把缺失指标默认成 0；不影响正常启动性能测量。
- 回滚：探针与测试辅助独立回退；不涉及生产代码。

### A02 修正滚动与键盘计时边界（P1，规模 S，依赖：A01）

- [x] 状态：完成
- 对应：方案 §13.1–§13.2；`tests/WinTask.Performance/Program.cs:121`、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs:9727`
- 修改：`tests/WinTask.Performance/Program.cs`、`tests/WinTask.HistoryProbe`、Headless 性能测试与计时探针。
- 步骤：1) 从 `JumpTo`/输入事件调用前开始计时，包含同步滚动处理与一次完整帧；2) 统一 Windows 测试环境下的预热、迭代次数、样本记录和 P95 算法；3) 加入可控阻塞源（如查询延迟 300–500 ms 或模拟同步 I/O）作为负对照，验证旧计时会放过阻塞而新计时能识别；4) 记录输入→帧提交完整阶段或可解释的分段计时。
- 验收：计时覆盖输入处理及实际帧更新；负对照能失败；输出报告含原始样本、P95 与样本数。
- 回滚：仅测试/探针改动，可独立恢复。

### A03 修正历史性能数据集生成与结果校验（P1，规模 S，依赖：A01）

- [x] 状态：完成
- 对应：方案 §13.2；`tests/WinTask.Performance/HistoryProbe.cs:79`
- 修改：`tests/WinTask.Performance/HistoryProbe.cs`。
- 步骤：1) 每次 `TryEnqueue` 检查返回值，批次快照保持独立，不以可变数组重写旧批次；2) 检查每次 `FlushAsync` 的 `Result` 与 `DroppedWrites`，失败/丢弃立即失败或明确报告；3) 每轮结束查询数据库实际帧/样本/事件数量与预期一致；4) 读取进程工作集/私有字节前 `Process.Refresh()`；5) 固定数据集、时钟、采样间隔与随机种子。
- 验收：队列满、写失败、丢弃场景不再形成“成功”JSON；计数与数据库一致；可重复运行。
- 回滚：测试代码独立回退。

### A04 增加完整采样与 UI 阶段计量（P1，规模 M，依赖：A01–A03）

- [x] 状态：完成
- 对应：方案 §7.4、§13.1；`PerformanceMeters`、`SamplingCoordinator`、`ShellPage.Build`
- 修改：`src/WinTask.Engine/PerformanceMeters.cs`、`SamplingCoordinator.cs`、`SourceWorker.cs`、`src/WinTask.UI/ShellPage.cs`、`PerformancePage.cs`、探针/测试。
- 步骤：1) 记录 `SourceRead/SourceQueueLag/SampleToPublish/PublishToUi/UiProjection/UiBuild/UiLayout/UiPaint/FramePresent/InputToPresent/DataAgeAtPresent/AllocationPerRefresh/GcPause` 等指标，区分 CPU、UI、后台线程；2) 将 `ApplyOverlays/BuildSystem/健康快照/元数据预取入队/完整刷新` 纳入对应阶段；3) 修正 `PerformanceMeters` 诊断文本重复 `Refresh P95` 及来源丢弃重复计数；4) 用注入已知延迟（每阶段）验证分段归因准确，探针不得在生产路径造成无界分配。
- 验收：每个核心阶段可独立归因；合成延迟与输出对应；周期内无反复登记/无界缓存。
- 回滚：计量设施保留可关闭路径，回退需保留基础快照与 UI tick 指标。

### A05 建立内存与资源基线（P1，规模 M，依赖：A04）

- [x] 状态：完成
- 对应：方案 §11.4、§15.1；`Performance/HistoryProbe/StartupProbe`、Window/D3D 状态
- 修改：性能探针、`tests/WinTask.StartupProbe`、必要的只读诊断代码。
- 步骤：1) 采集并输出 Working Set、Private Working Set、Private Bytes、GC Live/Committed、Allocation Rate、LOH、GC Pause、Snapshot Outstanding、Queue Retained Bytes、Icon Cache、Texture 估算、SQLite Cache、Thread Count、GDI/USER Handles；2) 固定进程规模（100/300/1000/3000/5000）、DPI、渲染模式、主题和运行时长；3) 输出机器/版本/构建/基线 commit 元数据；4) 记录空闲、滚动、排序、性能页、历史查询、最小化恢复等场景。
- 验收：原始 JSON/CSV 入 `artifacts/` 且不入库；同条件可重复；明确采集不到项及原因；不引入新运行时依赖。
- 回滚：探测/计量改动独立回退。

### A06 补齐黄金截图与关键测试空转（P1，规模 M，依赖：A02）

- [x] 状态：完成
- 对应：方案 §13.2–§13.3；`GoldenShots/Program.cs:436-476,810-900`、`.github/workflows/ci.yml`
- 修改：`tests/WinTask.GoldenShots/Program.cs`、`.github/workflows/ci.yml`、`tests/WinTask.UI.HeadlessTests/*`、项目文档/门禁配置。
- 步骤：1) 空/缺失基线、基线与生成集不一致、生成图全白/全透明/单色一律失败；2) 黄金图检查加入明确可执行门禁（基线策略与路径写清，不使用空 ignored 目录误判通过）；3) 修复关键空转：窗口尺寸契约、更新确认/取消/失败路径、真实采样到 UI 刷新、排序结果顺序与 N/A 断言、Palette 性能负对照；4) 英文扫描覆盖 `DrawingSurface` 绘制文本与 `wt-proc-name` 类，模板/数据字段分开；5) 记录已知坏输入证明测试可失败。
- 验收：空基线/纯色图/缺项必失败；关键 UI 空转测试可检出回归；CI 门禁定义与本地指向一致；不改变被测产品行为。
- 回滚：测试门禁可独立关闭新增严格断言需保留历史失败记录，不得以降低阈值代替修复。

## 3. 阶段 B：关键正确性与安全修复

### B01 修复 IPv6 TCP 原生结构布局（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.1；`src/WinTask.Windows/Interop/NativeMethods.Management.cs:192-202`、`WindowsConnectionStore.cs:156-186`
- 修改：`NativeMethods.Management.cs`、`WindowsConnectionStore.cs`、Windows 集成/单元测试。
- 步骤：1) `MibTcp6RowOwnerPid` 按 SDK 顺序：`LocalAddr[16], LocalScopeId, LocalPort, RemoteAddr[16], RemoteScopeId, RemotePort, State, OwningPid`；2) 读取端口/地址/ScopeId 正确解析并减少每条记录两个 `byte[16]` 临时数组；3) 用 56 字节固定原生记录断言每个字段和总长度，再与 `GetExtendedTcpTable` 真实结果及 IPv6 监听/连接对照；4) 检查溢出、截断、错误返回与循环终止。
- 验收：字段级/系统级测试通过；IPv6 地址/端口/状态与系统相符；IPv4 无回归；`LibraryImport`/NativeAOT 干净。
- 回滚：原生结构修复必须保留；回退只能回到已验证正确版本，不得回到错位布局。

### B02 修复 Restart Manager 结构布局（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.2；`NativeMethods.Management.cs:262-279`、`WindowsFileOccupancyProbe.cs:322-344`
- 修改：同上文件与文件占用测试。
- 步骤：1) `RM_UNIQUE_PROCESS` 使用与 SDK 相同的 `DWORD + FILETIME` 布局；`RM_PROCESS_INFO` 的 `ApplicationName[256]` 与 `ServiceShortName[64]` 等字段尺寸对齐；2) 用连续两条原生记录（668 B/条）断言 PID/启动时间/应用名/服务名/后续步长；3) 增加两个进程同时打开同一文件的集成场景；4) 校验 `RmGetList` 的 `ERROR_MORE_DATA` 重试与缓冲区计数。
- 验收：固定原始样本与真实占用场景一致；多占用者不会错位；无托管/原生内存越界。
- 回滚：修复保持，不允许回到宽松读取；测试可保留失败用例作回归门禁。

### B03 修复 Authenticode 签名者信息读取（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.3；`src/WinTask.Windows/WindowsFileTrust.cs:401-435`、相关 `Interop`
- 修改：`WindowsFileTrust.cs`、必要的 `Interop/NativeMethods*.cs` 与测试。
- 步骤：1) 使用 SDK 一致的 `CRYPT_PROVIDER_SGNR` 布局或正式访问器（优先 `WTHelperGetProvCertFromChain` 等），不再手算错误偏移与多余指针解引用；2) 所有状态数据通过 `CloseTrustState` 在 `finally` 释放；3) 保持 `WinVerifyTrust` 结果分类，区分已签名/未签名/证书不可用/系统错误；4) 覆盖真实已签名文件、未签名文件、Catalog 签名、损坏/无状态数据，并在独立进程运行避免崩溃扩散。
- 验收：签名者名称/主题正确，无效数据不崩溃；不存在非法指针访问；AOT 兼容。
- 回滚：不得回退到错误偏移；可关闭签名者显示但保留系统验证结果。

### B04 修复进程优先级类别与规则回滚（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §3.1；`NativeProcessSnapshotSource.cs:162`、`ProcessMetricsTracker.cs:323`、`ProcessModels.cs:244-253`、`ProcessColumns.cs:457-466`
- 修改：`RawProcessSample`/`ProcessColumns`/`ProcessRow` 优先级字段；Windows 采样器；`RuleService` 回滚；测试。
- 步骤：1) 分离 `BasePriority`（调度值）与 `PriorityClass`（Win32 优先级类别）；2) 通过公开 API `GetPriorityClass` 按需/按规则读取真实类别，无法读取返回未知；3) 修改优先级前捕获真实旧值，回滚只恢复本次实际改变且成功读取旧值的属性；4) 以 0/8/10 等基础优先级值和本机抽样验证不把 Idle 映射为 High；5) 增加权限不足、进程退出、PID 复用、未知值测试。
- 验收：映射与本机 `PriorityClass` 一致；未知不会显示 Normal；规则回滚不会恢复错误优先级；排序与列/行视图一致。
- 回滚：修复必须保留；若读取优先级类别不可用，降级显示未知而非旧映射。

### B05 统一进程组选择与成员关系（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §5.2；`ProcessGrouping.cs:522-537`、`SelectionLogic.cs:60-129`、`ProcessPage.cs`、`AppModel.cs:1274-1280`
- 修改：`ProcessGrouping.cs`、`SelectionLogic.cs`、`AppModel.cs`、`ProcessPage.cs`、分组/选择测试。
- 步骤：1) 确立唯一权威成员关系；取消或隔离 `rowKeys` 与显示/选择用的字符串键混用；2) 分配内部树组 ID 时检查 Singles，或让选择/组头只走 `GetMembers`/`FindMembership`；3) `ExecutableName` 旧路径排除 `IsWindowsProcess` 等非组对象；4) 用 500/501 同组 + 502 独立进程及其他碰撞数据验证：`SelectGroup` 仅选真实成员，显示数=成员数=实际选择数。
- 验收：组头、展开、右键、批量目标使用同一成员集合；所有既有分组规则测试保持；无界面行为变化。
- 回滚：保留旧 UI 展示可按提交回退，但成员一致性修复不得回退为碰撞选择。

### B06 统一父子生命期校验与索引（P1，规模 M，依赖：B05）

- [x] 状态：完成
- 对应：方案 §5.3；`ProcessGrouping.cs:255-266`、`ProcessViewLogic.cs:503-528`、`CommandPolicy.cs:263-318`、`WindowsProcessActionService.cs:141-193`
- 修改：`ProcessGrouping.cs`、`ProcessViewLogic.cs`、`CommandPolicy.cs`、`WindowsProcessActionService.cs`、命令/树测试。
- 步骤：1) 将 `IsValidParentLink`（self/父存在/创建时间关系等）提取为唯一主子关系判据，Tree 视图/命令收集/Windows 执行层统一复用；2) 构建每代身份映射，避免命令/视图重复 `O(N²)` 扫描；3) 增加 PID 重用父早于子、自环、深树、孤儿节点测试；4) 执行层仍以真实进程句柄/创建时间独立复核。
- 验收：Tree、应用分组、命令树成员一致；父子无效样本不挂接；大规模树性能优于原顺序扫描并有测试/基准。
- 回滚：统一判据与索引独立提交；修错根因不回退到仅父 PID 匹配。

### B07 消除跨快照池化行视图持有（P0，规模 M，依赖：B05）

- [x] 状态：完成
- 对应：方案 §5.1；`ProcessColumns.cs:333-357`、`ProcessPage.cs:315-443`、`AppModel.cs:802-807`
- 修改：`ProcessPage.cs`、`ProcessTable` 上下文回调、`AppModel` 命令入口、必要时新增轻量 `ProcessTarget`；测试。
- 步骤：1) 多选/组菜单/上下文/延迟命令只保存 `ProcessKey`、显示名、快照代次、必要操作状态，不保存借用 `ProcessRowView`；2) 点击时获取最新租约、按完整 `ProcessKey` 解析当前行、检查目标存在/状态/集合变化、执行策略/权限并触发确认；3) 目标变化或进程退出给出明确失败，不读取新复用行；4) 用“打开菜单→跨多代快照池复用→点击”及同 PID 新创建时间测试。
- 验收：跨 3 代以上快照后菜单仍绑定原身份或明确失效；无借用视图逃逸到异步回调；确认/保护规则不降低。
- 回滚：修复保持；旧回调清理可在后续统一，不影响核心 fail-closed 行为。

### B08 统一规则、命令与回滚路径（P0，规模 L，依赖：B04、B05、B06、B07）

- [x] 状态：完成
- 对应：方案 §5.4；`RuleService.cs:235-356`、`CommandDispatcher.cs`、`CommandPolicy.cs`、`WindowsProcessActionService.cs`
- 修改：`RuleService.cs`、`CommandDispatcher.cs`、`CommandPolicy.cs`、相关动作适配器、`AppModel` 规则入口与测试。
- 步骤：1) 规则手动/启动应用与回滚均经统一策略/确认/权限/调度/审计管线；自动规则使用受限上下文，禁止绕过保护或 Realtime/批量确认；2) 规则只记录并修改实际改动属性，回滚逐项检查成功状态；3) 进程动作在专用有界工作域执行，不在 UI 线程同步调用；4) 规则写入采用不可变候选并保存成功后再提交内存，失败/并发更新可回滚；5) 测试受保护进程、自身、Realtime、批量确认、保存失败、并发 CRUD、回滚部分失败、UI 线程不阻塞与审计。
- 验收：所有入口均出现一致保护/确认/审计结果；内存与持久化一致；失败有明确结果不伪成功。
- 回滚：按规则/命令入口分步提交；不得回退到绕过策略的旧路径。

### B09 统一历史删除、维护与写入顺序（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §10.2；`SqliteHistoryStore.cs:249-280,932-983,1735-1756`、`HistoryService.cs:222-241`
- 修改：`SqliteHistoryStore.cs`、`HistoryService.cs`、`HistoryRecorder.cs`、必要历史队列控制结构、测试。
- 步骤：1) 将所有修改数据库操作（Append/DeleteAll/DeleteProcess/Retention/Aggregate/Checkpoint）串行化到唯一写入顺序；2) 控制命令不经可丢弃采样队列，删除/清空在提交后同步清热环并提升历史代次，阻止旧队列复活已删数据；3) 删除失败不清空热环，状态保留错误；4) 用慢 Writer/阻塞写、积压旧批次后 Delete/Retention、热环写入并发测试。
- 验收：删除提交后 Flush 不再出现已删记录；控制命令有确定顺序与结果；热环/数据库一致；无长期持锁阻塞读取。
- 回滚：修复保持；实现可分“统一 writer 队列”与“热环/代次同步”两步提交。

### B10 修复按范围导出与敏感字段（P0，规模 M，依赖：B09）

- [x] 状态：完成
- 对应：方案 §3.4；`SqliteHistoryStore.cs:1000-1120`
- 修改：`SqliteHistoryStore.cs`、导出/导入测试、必要文档/规格。
- 步骤：1) 从源库在明确快照/读连接下按目标范围写入新导出库，不再先全库复制再删；2) `frames/process_samples/minute/events` 按半开区间 `[from,to)` 选择；`process_lifecycle` 仅保留与范围相交的记录；3) 默认脱敏在写入前清空 path/command/user 并标记；导出后校验表数/范围/敏感字段；4) 导出失败统一 `Result.Failure`；5) 复测 3 条中 2 条范围外的样本均被排除。
- 验收：导出包不包含范围外生命周期记录或限制字段；范围与计数可验证；原有合法 `.wtrace` 仍可导入。
- 回滚：导出格式兼容保留；新范围逻辑可回退到已完成正确修复版本，不得保留原未过滤实现。

### B11 统一进程身份校验与高级操作保护（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.5；“分区审查待复验”的身份/高级操作条目
- 修改：`WindowsProcessActionService.cs`、`WindowsProcessDiagnosticsService.cs`、`WindowsProcessMetadataResolver.cs`、`WindowsSignatureService.cs`、`WindowsProcessAdvancedService.cs` 与测试。
- 步骤：1) 抽取统一 `VerifyProcessIdentity`：创建时间不可读/为 0/查询失败/不匹配返回失败，不因任一为 0 跳过；2) 破坏性、提权与高级操作统一拒绝自身和受保护目标；3) `WindowsProcessAdvancedService` 不使用静默钳制非法参数，返回正确 `AccessDenied/NeedsElevation`；4) 元数据 fallback 仅限可确认身份的访问拒绝场景，令牌不可读返回未知而非未提权；5) 增加 0 创建时间、查询失败、PID 复用、自身/受保护名称测试。
- 验收：未知身份不能执行高风险动作；错误码区分权限/退出/身份；普通自身查看与受保护读取仍正常。
- 回滚：统一校验为安全修复必须保留；可先禁用高风险入口直至校验通过。

### B12 修复服务、启动项、更新与 IFEO 边界（P1，规模 L，依赖：B04、B09）

- [x] 状态：完成
- 对应：方案 §4.6；`WindowsServiceStore.cs`、`WindowsStartupStore.cs`、`UpdateVerifier.cs`、`TaskManagerReplacement.cs`
- 修改：上述文件、`WindowsServiceAdapters.cs`、相关集成测试。
- 步骤：1) 服务控制操作统一保护检查，延迟启动标志失败时回滚启动类型或先校验；2) 启动项删除从受信容器重新枚举/确认目标，校验用户/任务/包标识，不以任意 DTO 路径直接操作；3) `schtasks` 异步排空 stdout/stderr、支持取消/超时，按退出码/stderr 准确分类失败；4) 更新校验处理缺失文件/IOException，不以新进程提前正常退出判健康，失败回滚并保留恢复窗口；5) IFEO 只识别精确自有命令/安装身份，拒绝宽松子串匹配；6) 测试越界 DTO、部分失败、死锁输出、更新失败/早期退出、IFEO 第三方同名。
- 验收：越界/受保护操作拒绝；管道无死锁；更新失败可回滚；第三方 IFEO 值不被误删；既有正常服务/启动项操作可用。
- 回滚：安全校验不可回退；若子功能风险高可临时禁用并提示，不回退到不受信 DTO 操作。

### B13 修复文件占用、等待链、托盘与浮层资源（P1，规模 L，依赖：B10、B12）

- [x] 状态：完成
- 对应：方案 §4.6–§4.7；`WindowsFileOccupancyProbe.cs`、`WindowsWaitChainProbe.cs`、`WindowsTrayIcon.cs`、`WindowsMonitorOverlay.cs`
- 修改：上述文件、必要 Interop/测试。
- 步骤：1) 文件占用 helper 输出显式完整/部分/错误状态和退出码，父进程传播 partial；捕获后取消也终止子进程并等待退出；>限额/句柄扫描上限正确标记部分。2) 等待链先核对 `ProcessKey` 创建时间与线程选择，超时取消并清理查找任务，空对象名安全处理。3) 托盘 WndProc 外捕获回调异常并经安全通道报告，不让异常跨越 `UnmanagedCallersOnly`；`SetWindowRgn` 失败释放 region；DPI 变化重建字体；浮层同样释放 GDI/region 处理跨线程销毁。4) 测试堵塞 helper 取消、非零/partial、两进程占用、错误 PID、空名称、回调抛异常、注入 region 失败与 DPI 切换。
- 验收：无遗留 helper/句柄/GDI 对象；异常不终止进程；部分/不确定状态可见；等待链在超时内返回。
- 回滚：按模块独立提交；回调异常防护/资源释放不可撤回。

### B14 修复保留期活跃生命周期、关注集合竞争与系统时间回拨（P0，规模 M，依赖：B09）

- [x] 状态：完成
- 对应：方案 §10.6；`SqliteHistoryStore.cs:814-817,1551-1563`、`HistoryRecorder.cs:136-148`、`HistoryService.cs:162-188`
- 修改：`SqliteHistoryStore.cs`、`HistoryRecorder.cs`、`HistoryService.cs`、History 测试。
- 步骤：1) 保留期删除只针对已结束且 `end_utc < cutoff`，活跃（end null）进程身份记录保留；2) upsert 允许清除过期错误 `end_utc` 状态，退出时补全字段后不丢失 path/command/user；3) 关注列表在 Recorder 处使用锁内快照/同一同步；4) 实时记录去重使用单调时钟+来源序号，UTC 时间单独保存并处理回拨/跳跃（记录偏差），系统时间回拨不阻断新有效样本；5) 测试活跃>7天进程、退出后查询、错误 end 清除、并发增删 Watch、时钟回退/前进/NTP 小跳。
- 验收：长寿进程在退出前身份字段不丢；Watch 并发无异常；时间回拨期间采样继续记录且时间标注符合规格。
- 回滚：修复保持；时间字段语义变更需先过数据格式/规格评审并保旧数据可读。

### B15 修复模型、指标、格式化与设置归一化（P1，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §3.5；`Metrics.cs:48-74,120-128`、`NetworkUsage.cs:48-64`、`Formatting.cs:72-82...`、`Settings.cs:206-214...`
- 修改：上述 Domain/Engine 文件与测试。
- 步骤：1) `CpuUtilityApprox` 缺失 current CPU 时间返回 Unavailable，禁止 `?? 0`；2) 网络利用率任一侧缺失不作 measured；3) 优先级 null/越界返回未知而非 Normal；4) 完整 `Normalize`：列宽有限正值范围、列项去空/去重/上限、窗口坐标有限、枚举白名单、Watch/Ignore 去 null；5) 单位格式按舍入后晋级且负值策略统一；6) 内存 Available>Total/NaN 防护；7) 测试全部边界、损坏 JSON 往返、缺失/0 区分。
- 验收：未知与真实 0/Normal 严格区分；恶意/损坏配置启动不异常；边界格式一致；现有正常数据行为保持。
- 回滚：按模型/格式/设置独立提交；数据语义修复不回退到伪造值。

### B16 修复 CLI 只读路径、脱敏、启动项 ID 与命令审计（P1，规模 L，依赖：B04、B10、B12、B13）

- [x] 状态：完成
- 对应：方案 §11.6、§12；`CliRunner.cs`、`Redaction.cs`、`CommandDispatcher.cs`、`Elevation.cs`、`McpServer.cs`
- 修改：`CliRunner.cs`、`CliModels.cs`、`Domain/Redaction.cs`、`CommandDispatcher.cs`、`Elevation.cs`、`McpServer.cs`、CLI/MCP 测试。
- 步骤：1) history/startup/diagnosis/export 等只读命令使用只读打开；仅导入/维护需要时用读写；尊重已配置 `History.Directory`。2) `--redact` 对 CSV/JSON/WtTrace 统一生效，敏感字段按结构化解析（无路径 URL、带引号赋值、`-`开头值、连接串）处理；启动项 JSON 不输出内部完整路径 ID，必要标识改为不可逆或序号。3) 命令确认 nonce 由策略/调度层一次性签发、消费并校验，helper 不凭非空字符串放行；审计记录真实执行通道（标准/helper）与结果。4) CLI 采样接入逐进程网络源并释放 `NativeProcessSnapshotSource` 等可释放对象；MCP 读取/连接加超时与上限、所有异常转协议错误、accept loop 受监管可恢复，Dispose 不阻塞 UI。5) 测试只读归档/无写权限、各类脱敏、输出 DTO、伪造/重复 nonce、helper 审计、阻断客户端、异常恢复与释放。
- 验收：只读命令不改变数据库；所有导出不泄露声明排除字段；确认不可伪造复用；MCP 异常后可继续服务；无 UI 长阻塞。
- 回滚：CLI 输出兼容按既有约束处理；安全脱敏/只读/一次性 nonce 不可回退到宽松旧行为。

## 4. 阶段 C：采样与快照重构

### C01 单源绝对时间预算（P1，规模 M，依赖：A04）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §7.3；`SourceWorker.cs:252-265`
- 修改：`src/WinTask.Engine/SourceWorker.cs`、采样相关测试。
- 步骤：1) `Read` 调用前启动预算定时器/计算绝对截止；2) 同步阶段耗时计入预算；3) 取消以剩余时间为准，超时结果必为 Timeout 且不发布成功；4) 增加同步前缀+延迟、纯同步成功、取消/释放竞争测试。
- 验收：同步耗时 200 ms + 异步长任务约在预算点取消；同步超预算不被当新鲜成功；取消原因可观测。
- 回滚：调度语义修复保留；测试可独立回退。

### C02 超时来源隔离与恢复（P1，规模 M，依赖：C01）

- [x] 状态：完成
- 对应：方案 §7.3；`SamplingCoordinator.cs:391-456,659-705,1188-1208`、`SourceHealthTracker.cs`
- 修改：`SamplingCoordinator.cs`、`SourceWorker.cs`、`SourceHealthTracker.cs`、测试。
- 步骤：1) 增加来源状态机（Running/Completed/OverBudget/Late/Unavailable/Recovering）；2) 超预算在途来源不阻塞后续等待集合，保持单飞，失败按退避记录当拍 Timeout；3) 完成/恢复后更新健康并重新纳入；4) 用永不返回、超时后成功、永远失败伪源测试采样节拍、迟到与状态展示。
- 验收：一个卡死源不使每拍等待至 cutoff；健康不长期显示 Healthy；恢复后可重新发布；无额外线程爆炸。
- 回滚：修复保留；退避参数按测试/实测调整而非绕过超时。

### C03 修复补发调度窗口（P1，规模 M，依赖：C02）

- [x] 状态：完成
- 对应：方案 §7.3；`SamplingCoordinator.cs:693-698,819-822,999-1011`
- 修改：`SamplingCoordinator.cs`、采样测试。
- 步骤：1) 将槽位捕获、发布、已发布序列与 `_lastRegularTick` 作为一致快照/提交；2) 迟源完成判定覆盖捕获后至提交后窗口，在提交后重新检查序列差并调度一次；3) 以序列号/可取基础数据判据终止无新数据的重复补发；4) 用可控完成钩子覆盖捕获前/后/提交后、新常规拍到达、NT 基础不可用。
- 验收：迟到结果不漏补发、不重复发布、不无限调度；无数据变化不产生无效通知。
- 回滚：调度修复保留，单改动可回退到 C02 稳定版本。

### C04 明确原始采样缓冲所有权（P1，规模 M，依赖：A04）

- [x] 状态：完成
- 对应：方案 §7.2；`NativeProcessSnapshotSource.cs:201`、`RawSamples.cs`、`SourceWorker.cs`
- 修改：`NativeProcessSnapshotSource.cs`、`RawSamples.cs`、`SourceWorker.cs`、`SamplingCoordinator.cs`、测试。
- 步骤：1) 为原始批次明确所有权（不可变发布/引用计数借出/双缓冲）；2) 消费者持有期间下一次采样不得覆盖；3) 超时/取消/失败释放未消费占用；4) 用阻塞消费者与连续采样并发、进程数峰值变化测试缓冲区内容一致性。
- 验收：在途消费者读到的批次始终是请求时数据；无泄漏、引用计数归零可复用；不增加每拍巨型对象分配。
- 回滚：构造所有权可在开关下退回单消费者模式，但不得丢失隔离保护。

### C05 分离 UI 与历史通知通道（P1，规模 M，依赖：C03）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §6.3；`SamplingCoordinator.cs` 通知队列与 `SnapshotPublished`
- 修改：`SamplingCoordinator.cs`、`HistoryRecorder.cs`、`ShellPage.cs`、`AppModel.cs`、诊断/托盘消费者与测试。
- 步骤：1) 定义不同消费者所需通道：UI 最新版本合并、历史有序有效记录、系统指标小对象、诊断/CLI 短期租约；2) 慢消费者不能长期持有完整快照队列；3) 测量通知队列长度、丢弃和快照引用数量；4) 用慢 UI/阻塞诊断/并发发布测试队列有界和事件不丢失关键状态。
- 验收：UI 最多保留一个待处理通知；历史有序；快照在途引用受控；通知故障不阻塞采样。
- 回滚：按消费者逐项迁移，保留旧路径用于 A/B 对照后删除。

### C06 共享基础快照并消除常规整表复制（P1，规模 L，依赖：C04、C05）

- [x] 状态：完成（2026-12-28，提交 `5874e11`；移除 `SamplingCoordinator` 的 `_baseColumns` 与无条件 `CopyFrom`，保留最新 NT 基础快照引用并按版本共享；常规采样直接发布不可变基础列，过期回放/补发不再整表复制；`SnapshotPool.SharedRentals`、`PerformanceMeters.SharedOverlayPublishes`、`ColumnCopyMs.Count==0` 与引用计数/池回归、`--snapshot-overlay` 探针证明复制消失且字段等价；基础快照引用在替换与 Dispose 时释放，租约无泄漏）
- 对应：方案 §6.2、§7.1；`SamplingCoordinator.cs:922,933,966`、`ProcessColumns.CopyFrom`
- 修改：`SamplingCoordinator.cs`、`ProcessSnapshot`/`SnapshotPool`/`ProcessColumns`、UI/历史消费者、测试。
- 步骤：1) 保留现有访问接口，引入基础快照引用/版本；2) 常规 NT 采样直接发布不可变基础列，取消无条件 `_baseColumns.CopyFrom`；3) 迟到/重放/覆盖只改变变化部分或借用基础；4) 用复制计数/分配计数器 + 等价快照测试证明减少复制；5) 覆盖池复用、租约释放、进程数大幅增减。
- 验收：常规基础列复制消除，数据与旧路径逐字段等价；无租约泄漏/提前归还；性能与内存 A/B 有数据。
- 回滚：独立开关保留旧复制路径对比；如果收益不足则不继续到 C07。

### C07 辅助源独立数据块（P1，规模 L，依赖：C06）

- [x] 状态：完成（2026-12-28，提交 `5874e11`；`ProcessColumns.CreateSharedOverlay` 仅持有网络/GPU/电源/WorkUnit 10 个独立叠加块并从 `ArrayPool` 租还，其余 32 列借用不可变 NT 基础列；叠加快照持有基础引用并在归还时释放，`BaseSequence` 版本可追溯；`ApplyOverlays` 语义不变、字段逐项等价与池资源归还测试通过；`--snapshot-overlay` 探针显示 1000/3000 行补发不再搬运 42 列）
- 对应：方案 §7.1；GPU/ETW/WorkUnit 覆盖应用与快照视图
- 修改：快照/列结构、`ProcessMetricsTracker.ApplyOverlays`、辅助源消费者、测试。
- 步骤：1) GPU、网络、WorkUnit 使用带版本独立数据块；2) 补发只替换变化块，派生视图按需读取/覆盖，不再复制全部 42 列；3) 处理空/迟到/设备消失的版本语义；4) 测试与旧快照逐字段等价（指标/分组归属/设备变化），记录复制与分配下降。
- 验收：辅助源补发不搬运无关字段；字段/视图与旧实现等同；无缓存失效错误。
- 回滚：按来源逐块迁移，保留基础路径对照。

### C08 PID 与来源代次绑定（P0，规模 M，依赖：C04、C06）

- [x] 状态：完成
- 对应：方案 §7.4、§11.4；`ProcessMetricsTracker.cs:173-209,492-533`、ETW/GPU 源
- 修改：`ProcessMetricsTracker.cs`、`SamplingCoordinator.cs`、PID 关联源结构、测试。
- 步骤：1) 辅助源采样携带采样时 `ProcessKey`（pid + 创建时间）或等效代次；2) 只有当前 PID 身份匹配时归属，复用/晚到样本丢弃并计量；3) 补发路径同样校验，不能只查已更新 `_lastPidOwners`；4) 增加旧进程退出/PID 重用/延迟 GPU/ETW 样本测试。
- 验收：新进程不会继承旧 PID 的网络/GPU 数据；冲突可解释/计量；常规与补发语义一致。
- 回滚：安全修复保留；不可回退为仅按 PID 归属。

### C09 清理旧引用与峰值容量（P1，规模 S，依赖：C06）

- [x] 状态：完成
- 对应：方案 §11.4；`ProcessColumns.cs:174-230,236-315`、`Snapshot.cs`、`NativeProcessSnapshotSource.cs`
- 修改：`ProcessColumns.cs`、`Snapshot.cs`、`NativeProcessSnapshotSource.cs`、相关测试。
- 步骤：1) `CopyFrom` 从较大 Count 缩小时清理 `[newCount, oldCount)` 的字符串引用；2) 池化/原始缓冲按高水位清理，缩容阈值按内存/复用基准确认；3) 保留名称/身份必要缓存，清理退出进程路径/命令行/用户等；4) 用 3→1 行、峰值 3000→回落、GC 弱引用/内存测量验证。
- 验收：旧进程字符串可回收；性能无明显额外分配/复制；峰值回落后不永久占用大数组。
- 回滚：清理修复保留；缩容阈值可调回安全值。

### C10 统一取消与关闭顺序（P0，规模 M，依赖：C01、C02、C04）

- [x] 状态：完成
- 对应：方案 §7.4；`SamplingCoordinator.cs:548-609,280-288,372-375`、`SourceWorker.cs:157-171`
- 修改：`SamplingCoordinator.cs`、`SourceWorker.cs`、应用关闭/测试。
- 步骤：1) 协调器自有 CTS，先禁止新入口/取消，再等待 `RunAsync/SampleOnceAsync` 结束；2) 不提前释放 gates/signals，worker 日志/句柄在线程退出后清理；3) 有界超时处理恶意阻塞源且不泄漏资源；4) 并发 Dispose+RunAsync+SampleOnce 多轮压力测试，断言无未观察异常/对象已释放异常。
- 验收：关闭不卡死、不观察到 ObjectDisposed 逃逸；无遗留通知/租约/线程；可重复 Dispose。
- 回滚：修复保留；先完成测试再替换释放顺序。

### C11 WorkUnit 只使用当前拍新鲜映射（P1，规模 S，依赖：C02、C08）

- [x] 状态：完成
- 对应：方案 §7.4；`SamplingCoordinator.cs:871-875`
- 修改：`SamplingCoordinator.cs`、`ProcessMetricsTracker.cs`、相关测试。
- 步骤：1) 仅当 WorkUnit 槽位 `Status == Fresh` 或本拍尝试成功且有效时采用映射；2) 否则回退宿主自身身份；3) 测试 stale/in-flight/失败/恢复场景不沿用旧归属。
- 验收：旧映射不会污染新拍；恢复后正确归属；现有 WorkUnit 正常路径保持。
- 回滚：修复保持；若误拒可调整新鲜判据并加测试，不回到无新鲜检查。

### C12 补齐采样、覆盖、发布与健康计量（P1，规模 S，依赖：C01–C05）

- [x] 状态：完成
- 对应：方案 §7.4；`PerformanceMeters.cs`、`SamplingCoordinator.cs`、`ProcessMetricsTracker.cs`
- 修改：`PerformanceMeters.cs`、`SamplingCoordinator.cs`、相关测试。
- 步骤：1) 纳入 `BuildSystem/ApplyOverlays/健康/预取入队/发布/队列` 的完整阶段计时；2) 区分每源 drop/failure/coalesce，避免重复累加；3) 修复诊断字符串重复 `Refresh P95`；4) 测试已知延迟注入后各计量符合预期且无高频分配/锁争用。
- 验收：阶段与来源成本可解释；指标不重计/漏计；诊断文本准确。
- 回滚：性能诊断设施可配置关闭，但保留核心采样健康统计。

### C13 UI 仅消费最新快照并隔离慢消费者（P1，规模 M，依赖：C05）

- [x] 状态：完成
- 对应：方案 §6.3、§8.3；`ShellPage.cs:147-156,227-238`、`AppModel.cs:714-832`
- 修改：`ShellPage.cs`、`AppModel.cs`、`PerformancePage.cs`、`ProcessPage.cs`、相关测试/探针。
- 步骤：1) 通知只传递“有更新”版本，UI 拉取最新租约；2) 旧刷新任务/edit 不能回写较新代次；3) 视图/详情/图表通过版本事件刷新而非订阅完整快照无界积压；4) 用阻塞渲染/快速连续发布/暂停恢复测试只处理最新有效数据且 UI 通知数有界。
- 验收：UI 不排队消费过期快照；无可感知旧值回写；滚动/输入期间渲染时序可解释。
- 回滚：保留旧通知路径作对照，逐步切换页面。

## 5. 阶段 D：数据源真实性

### D01 ETW 事件版本与时间戳解析（P0，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.4、§4.8；`EtwProcessLifecycleSource.cs:197-297`、`EtwNetworkSource.cs`、`evntcons.h`/`evntprov.h`
- 修改：`EtwProcessLifecycleSource.cs`、`EtwNetworkSource.cs`、Interop/测试。
- 步骤：1) 版本按 SDK `UCHAR` 读取，不带入 Channel/其他字节；2) 使用 `EventHeader.TimeStamp` 基准与 `ClientContext` QPC 换算事件时间，不用回调到达时间；3) 按 version 校验最小长度与字段偏移（Start/Stop 各版本），畸形/短包安全丢弃；4) 用本机 Provider 元数据与固定记录字节构造 v0–v4/v2–v3 样本测试。
- 验收：字段/时间/版本解析与 ETW 元数据一致；短包无越界；时间线与事件时间一致。
- 回滚：修复保持；无法确认的版本先降级记录“未知格式”而不猜测字段。

### D02 ETW 活性与恢复（P1，规模 M，依赖：D01）

- [x] 状态：完成
- 对应：方案 §4.8；`EtwNetworkSource.cs:84-89,155-164,221-232,349-357`、`EtwProcessLifecycleSource.cs:54-61,175-188`
- 修改：上述 ETW 源、回调上下文/生命周期管理、测试。
- 步骤：1) 检查 `ProcessTrace` 返回值并及时更新 readiness/错误状态；2) 消费线程退出/外部 StopTrace 原子清句柄、标记不可用、触发恢复；3) 消除静态 `s_active` 单实例的跨实例污染，使用实例上下文或可靠代次；4) Dispose 等待线程并释放会话，测试外部停止、两实例并发、重复启动/停止。
- 验收：ETW 停止后返回不可用/失败而不是空 0；无跨实例事件；可重启恢复；无线程/句柄泄漏。
- 回滚：修复保持；资源不恢复时可明确禁用源并显示不可用。

### D03 GPU 活动设备与就绪状态（P1，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.4；`PdhGpuSource.cs:147-225,291-320`
- 修改：`PdhGpuSource.cs`、`GpuEngineAggregation.cs`、GPU 测试。
- 步骤：1) `IsReady` 仅在成功解析有效引擎值且存在活动 LUID 适配器时置真；2) PID 0 不进入进程 GPU 样例；3) LUID/设备变化时重新过滤并清除旧映射；4) 测试仅非活动 LUID、PID 0、有效引擎、空结果；无有效数据时保持缺测而非 0。
- 验收：无活动数据时 UI/诊断显示 N/A，不出现伪造 0% 或空进程表被当 0；有效数据与既有口径一致。
- 回滚：修复保持；不确定时降级 Unavailable。

### D04 CPU 频率与单核数据（P1，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.4；`NativeProcessSnapshotSource.cs:349-364`、`CpuFrequencySampler.cs:80-94`、`CpuFrequencySnapshot.cs`
- 修改：`NativeProcessSnapshotSource.cs`、`CpuFrequencySampler.cs`、`CpuTopologyProbe.cs`、相关测试。
- 步骤：1) 单核无有效差值/计数倒退返回缺测而非 `0%`；2) CPU 频率首次初始化失败可重置/退避重试，不永久停摆；3) 采样器各值按 source/freshness 保持缺失语义；4) 用固定计数器序列、首次失败后成功、核心离线测试。
- 验收：有效 0 与 N/A 区分；频率失败可恢复；内核/逻辑核心总数一致。
- 回滚：修复保持；数据不确定时返回 N/A。

### D05 网卡重连与计数器回退（P1，规模 M，依赖：D09）

- [x] 状态：完成
- 对应：方案 §4.4、§4.8；`NetworkMetricsSource.cs:75-85`、`NetworkProbe.cs`
- 修改：`NetworkMetricsSource.cs`、`NetworkProbe.cs`、测试。
- 步骤：1) 同一接口计数增量倒退时重建基线并标 Unavailable，不输出 `Valid(0)`；2) 接口消失/重现、重连、LUID 变化重置基线；3) 与 D09 一起实现时间戳提交与并发保护；4) 用固定计数序列/接口切换测试。
- 验收：回退/重连不产生虚假零速率或负值；法则与已有网络字段兼容。
- 回滚：修复保留；不可回退到回退计 0。

### D06 统一磁盘容量来源（P1，规模 S，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.4；`HardwareInfoSource.cs:597`、`DiskMetricsSource.cs:155`、`DiskProbe.cs:185-196`
- 修改：`HardwareInfoSource.cs`、`DiskMetricsSource.cs`、相关测试。
- 步骤：1) 优先采用设备几何 `TotalBytes`，仅缺失时回退卷合计；2) 无卷时不伪造 0；3) 保留物理磁盘标识与逻辑卷关系；4) 用 device=100MiB、卷合计=70MiB 与空卷样本测试。
- 验收：硬件页与性能页同设备容量一致；EFI/MSR/恢复分区/裸盘不导致偏小或 0。
- 回滚：修复保持；无法读取时返回未知。

### D07 蓝牙采集与缓存生命周期（P1，规模 M，依赖：无）

- [x] 状态：完成
- 对应：方案 §4.8；`WindowsBluetoothSource.cs`、`WinRtBluetoothCollector.cs`、性能页可见性
- 修改：`WindowsBluetoothSource.cs`、`WinRtBluetoothCollector.cs`、页面激活状态、测试。
- 步骤：1) 蓝牙仅性能页可见且窗口不隐藏时主动刷新，离开页面停止；2) 失败/不可用在快照体现，不重置有效旧值和退避；3) 缓存过期状态与 TTL 对齐；4) 测试页面切换、最小化、采集器慢/失败、重新可见。
- 验收：非活动时零平台调用；失败保留最近有效值但状态可解释；页面可见时数据新鲜。
- 回滚：性能可见性优化保留；不稳定时可手动刷新回退，不用空数据覆盖旧值。

### D08 服务能力、文件占用与窗口拾取（P1，规模 M，依赖：B11–B13）

- [x] 状态：完成
- 对应：方案 §4.4、§4.6–§4.7；`WindowsServiceStore.cs:141`、`WindowsFileOccupancyProbe.cs`、`WindowsWindowService.cs:331-344`
- 修改：上述文件与集成测试。
- 步骤：1) 服务 `CanPauseContinue` 用 `SERVICE_ACCEPT_PAUSE_CONTINUE (0x2)`，不再用 `0x10` 或状态短路；2) 文件占用完整传播 partial/退出码/取消；3) 窗口拾取句柄不存 `[ThreadStatic]`，取消/关闭能跨线程关闭遮罩；4) 测试不可暂停服务、部分占用、后台取消拾取、权限不足映射。
- 验收：能力标志与系统一致；部分/取消明确；拾取不挂住管理线程；无并发资源泄漏。
- 回滚：修复保留；不支持能力时禁用按钮并解释。

### D09 网络基线提交顺序与缓存线程安全（P1，规模 M，依赖：D05）

- [x] 状态：完成
- 对应：方案 §4.8；`NetworkMetricsSource.cs:50-125`、`NetworkProbe.cs` 缓存
- 修改：`NetworkMetricsSource.cs`、`NetworkProbe.cs`、测试。
- 步骤：1) 成功完成枚举和读取后才提交时间戳/基线；枚举异常不推进 `_lastTimestamp`；2) 共享缓存/静态默认缓存及可变集合加明确所有权或同步，支持并发 ReadAsync；3) 结果计算使用固定时钟注入；4) 测试“成功→抛错→成功”时间差、并发读取、拓扑变化、缓存失效竞态。
- 验收：失败后首次成功速率不放大；并发无异常/数据串扰；无锁竞争热点。
- 回滚：修复保持；并发无法满足时先串行化并返回可解释延迟。

### D10 蓝牙异步前缀、失败分类与电量枚举（P1，规模 M，依赖：D07）

- [x] 状态：完成
- 对应：方案 §4.8；`WindowsBluetoothSource.cs:55-60,98-153,173-189`、`BluetoothBatteryProbe.cs:157-167`
- 修改：上述文件、WinRT collector、必要缓存/测试。
- 步骤：1) SetActive/ReadAsync 不在调用线程同步执行到 WinRT 查找；2) 异常/超时不为 `Success(Unavailable)` 清掉退避；OCE 正确传播/取消；3) `staleAfter` 参数实际生效并暴露 stale 状态；4) 电量设备列表按拓扑变化缓存/按适配器过滤/复用缓冲，限制 LOH 分配；5) 测试慢 collector 不阻塞调用线程、失败保留旧值+递增计数、取消行为、多次刷新分配统计。
- 验收：SetActive/ReadAsync 快速返回；失败可观测；刷新分配显著下降并有基准；无过期欺骗。
- 回滚：异步/错误修复保留；缓存按需关闭。

### D11 CPU 基准频率优先级与 SMBIOS/容量（P1，规模 M，依赖：D04、D06）

- [x] 状态：完成
- 对应：方案 §4.8；`NativeProcessSnapshotSource.cs:540-554`、`HardwareInfoSource.cs:193-221,597`
- 修改：频率解析、`HardwareInfoSource.cs`、测试。
- 步骤：1) 初始 Win32 Max 只是临时兜底，后续 PDH `MeasuredBaseMhz` 到达可升级，不反过来覆盖明确 registry/PDH 基频；2) SMBIOS ConfiguredVoltage 缺失（null/0）时按 min/max 回退；扩展尺寸屏蔽保留位；3) 容量、频率、电压缺测返回 null；4) 用首拍无 PDH→次拍有 PDH、SMBIOS length=38、异常尺寸样本测试。
- 验收：基频源优先级符合规格可解释；硬件字段不伪造 0；现有正常值不变。
- 回滚：修复保留；优先显示未知而非猜值。

### D12 GPU/WorkUnit 初始化恢复与信任分类（P1，规模 M，依赖：D03）

- [x] 状态：完成
- 对应：方案 §4.8；`PdhGpuSource.cs:83-123,445-469`、`PdhWorkUnitSource.cs:48-69,187-220`、`WindowsFileTrust.cs:103-150`
- 修改：PDH 源、文件信任服务、测试。
- 步骤：1) PDH 初始化失败可退避重试，不把失败永久锁定为已初始化；`_initStarted`/`_pdhInitialized` 状态一致；2) WorkUnit 初始化失败退避限频避免每拍重试；3) 文件信任把“未签名”“证书/提供程序不可用”“被撤销/验证失败”分开，SHA-256 不可用不静默降级为 Unsigned；4) 测试首次失败后成功、空/错误状态码分类、无签名文件与查询失败区分。
- 验收：源可恢复；用户看到的签名/GPU 状态真实；失败不伪装成未签名/0。
- 回滚：修复保留；无法判断时显示未知并保留诊断信息。

### D13 CLI 采样接入逐进程网络并释放源对象（P1，规模 S，依赖：B16、C08）

- [x] 状态：完成
- 对应：方案 §11.6；`CliRunner.cs:983-1026,1237-1244`、`NativeProcessSnapshotSource.cs:68-77`
- 修改：`CliRunner.cs`、`CliSample`、相关测试/假源。
- 步骤：1) 在 CLI `SamplingSources` 接入 `EtwNetworkSource`（或与桌面一致的逐进程网络源）并处理权限/不可用状态；2) `CliSample.Dispose`/异常路径释放 `NativeProcessSnapshotSource`、ETW、PDH、磁盘等所有可释放对象；3) 测试 `--cli processes` 网络字段有值/缺测语义、退出不泄漏句柄、权限不足降级不崩溃。
- 验收：CLI 进程网络与桌面来源一致；资源生命周期闭合；不改变既有 CLI 字段兼容约定。
- 回滚：无法启用 ETW 时明确标记 N/A 并继续，不回退为伪造 0；修复保持。

## 6. 阶段 E：UI 极致性能

### E01 调整前台主动 GC 策略（P1，规模 M，依赖：A05）

- [x] 状态：完成
- 对应：方案 §8.1；`Program.cs:587-625,752-810`
- 修改：`Program.cs`、UIHost/内存管理相关代码、性能探针/测试。
- 步骤：1) 前台活动窗口正常操作不触发主动完整 GC/不等待终结器；2) 保留最小化/长期不可见/明确内存压力下的条件回收，阈值以内存压力/缓存释放为主而非仅累计分配；3) 分离图形缓存释放与 GC；4) 对比自然工作集、GC Pause、输入延迟、帧间隔；注入 28MiB 分配不触发前台阻塞作为测试。
- 验收：前台 UI 线程不出现主动阻塞式完整 GC；工作集/内存稳定；无泄漏回升；性能数据完整。
- 回滚：可按环境开关退回旧策略，但不得移除泄漏根因修复。

### E02 移除 UI 同步文件系统操作（P1，规模 M，依赖：A02）

- [x] 状态：完成
- 对应：方案 §8.2；`StartupPage.cs:434,504-505`、`WindowsFileOccupancyProbe.cs:56-72`、`SettingsStore.cs:123-153`、`Program.cs:1505`
- 修改：上述文件、`AppModel.Management`、必要时缓存服务与测试。
- 步骤：1) 启动项目标路径存在性后台探测并按版本缓存，构建阶段只读状态；2) 文件占用查询首次 await 前不检查/枚举目录，整体进工作域；3) 设置归一化/序列化/写盘在后台单写者路径，UI 不等待磁盘；4) 退出保存改有界异步/不阻塞关闭；5) 用假慢文件系统/慢存储接口验证 Build/事件响应不被阻塞。
- 验收：慢 UNC/离线磁盘/无权限路径不阻塞 UI；退出保存可靠或有明确结果；无新增同步 I/O 热点。
- 回滚：按页面/设置独立回退；避免重新引入 UI 线程磁盘访问。

### E03 诊断与规则后台化（P1，规模 M，依赖：E02）

- [x] 状态：完成
- 对应：方案 §11.5；`DiagnosisService.cs:52-120`、`AppModel.History.cs:697-734`、`RuleService.cs:235-356`
- 修改：`DiagnosisService.cs`、`AppModel`、`RuleService.cs`、工作域/测试。
- 步骤：1) 诊断的全量进程物化、泄漏检测、历史查询和规则分析放到专用/有界后台，不在 UI 线程同步执行；2) 结果先构建完整不可变报告，UI 一次性应用；保留单飞/新报告覆盖旧报告代次；3) 等待链/预算总上限可配置并记录；4) 规则执行统一走工作域（与 B08 一致）；5) 用阻塞诊断/规则假实现测试 UI 切换/输入不被等待。
- 验收：停在进程/历史/性能页时 UI tick 不包含诊断准备；后台任务可取消、失败、恢复；结果不覆盖新状态。
- 回滚：后台化可按页面回退但不得恢复 UI 同步全表操作。

### E04 稳定分组索引与动态指标分离（P1，规模 L，依赖：C06、C07、A04）

- [x] 状态：完成（2026-12-28，提交 `b13b1f2` 及本轮 `5874e11`；分组模型将稳定身份/拓扑/成员关系缓存为 `ProcessGroupingModel`，指标刷新走 `TryRebase` 仅重绑行视图并复用组/成员结构，身份、路径、父 PID、可见窗口、分组键或数量变化才重建；Headless `Grouping_model_is_reused_across_search_sort_fold_partition_and_language` 证明搜索/排序/折叠/分区/语言与指标刷新时结构构建数为 0、`GroupingModelReuseCount` 增长且投影签名与全新构建逐项一致；共享基础快照为结构复用提供稳定列来源）
- 对应：方案 §8.3、§5.5；`ProcessGrouping.cs:51-110`、`ProcessViewLogic.cs`、`AppModel.cs:2583-2663`
- 修改：`ProcessGrouping.cs`、`ProcessViewLogic.cs`、`AppModel.cs`、相关测试/探针。
- 步骤：1) 将稳定身份/拓扑/成员关系与每拍数值字段分开；2) 数值刷新只更新行指标，不重写成员表/组对象；3) 拓扑/身份变化版本驱动必要重建；4) 用结构构建计数/分配/耗时证明普通刷新不重建整份分组；保持所有模式（List/Tree/Apps/分组）等价。
- 验收：普通快照刷新不重写分组结构；分组/归属/层级/排序行为一致；结构构建在值刷新时为 0。
- 回滚：按 List→Tree→Apps 渐进切换，保留旧路径对照。

### E05 优化筛选与排序（P1，规模 M，依赖：E04、A02）

- [x] 状态：完成（2026-12-28，提交 `189d941`、`d440434`；`ProcessViewLogic.TryRebindListRows` 在 List 模式、无搜索、输入身份顺序与排序键全部未变时复用缓存顺序并重绑新快照行，任意相关排序键变化/搜索/模式变化回退全量过滤排序；`ListOrderReuseEnabled` 保留回退开关；Headless 验证 Name/CPU/搜索/回退开关与全新 `BuildView` 元素级一致；`--list-order` 探针 100/1000/3000 行复用耗时 0.044/0.393/0.767 ms 对比全排 0.057/0.881/2.587 ms，分配分别少 88/88/496 字节）
- 对应：方案 §8.3；`ProcessViewLogic.FilterAndSort/SortRows`、`AppModel.BuildViewRows`
- 修改：`ProcessViewLogic.cs`、`AppModel.cs`、视图测试/探针。
- 步骤：1) 建立排序/筛选用键和依赖版本（排序键未变且数值不参与不重排）；2) 预计算/复用比较键、N/A 置底稳定 tie；3) 仅在相关版本变化时重算；4) 基准覆盖 100/1000/3000 行、搜索/排序/指标变动、稳定顺序/N/A；证明结果一致且耗时/分配下降。
- 验收：不相关指标刷新不重排；相同输入排序结果与旧实现逐元素一致；排序 P95 达到目标。
- 回滚：独立优化开关，关闭回退原排序路径。

### E06 优化悬停冻结与视图复用（P1，规模 S，依赖：E05）

- [x] 状态：完成
- 对应：方案 §8.3；`AppModel.cs:2583-2663`
- 修改：`AppModel.cs`、`ProcessPage.cs`、视图测试。
- 步骤：1) 冻结仅保存 `ProcessKey` 顺序/身份而非复制后重排；2) 新快照按 key 映射、移除退出、追加新行；3) 搜索/排序/视图切换按既定优先级解除或重建冻结；4) 用冻结期间连续快照/菜单操作验证无跳行、无二次排序、新进程追加正确。
- 验收：冻结期间最多一次排序/复制；选中/右键目标稳定；退出/重用进程不误绑定。
- 回滚：回到旧冻结实现可用，但保持 B07 身份安全。

### E07 详情面板增量刷新（P1，规模 M，依赖：E04）

- [x] 状态：完成（2026-12-28，提交 `189d941` 及前序 `052292e`；`DetailSheetHost` 只在 UI/结构版本变化时重建，`AppModel` 按快照增量更新 `DetailLiveRow`、`DetailLiveRevision` 与仅结构字段变化时递增的 `DetailStructureRevision`；资源/CPU/GPU/网络/磁盘/IO/线程等数值改为 `Text.Bind` 绑定文本，电源为独立小组件，CPU 小图直接使用 `DetailCpuHistory.Ordered` 零拷贝视图并通过 `StaticChartAreaView.LiveRevision` 仅失效重绘；Headless 验证指标刷新不增 `DetailBuildCount` 且显示值更新、进程退出结构重建显示已退出，黄金 75/75 保持）
- 对应：方案 §8.3；`DetailSheetHost.cs:63-84`、`ProcessPage.cs:705-726,1201-1202`
- 修改：`DetailSheetHost.cs`、`ProcessPage.cs`、图表宿主、测试。
- 步骤：1) 静态详情结构/身份区与实时数值/小图分离，数值用绑定或变更更新；2) CPU 小图按历史版本失效，不在同一拍重建节点/复制数组；3) 删除重复 PID 输出；4) 用 Headless 统计 Build 次数/分配/节点引用，验证所有 tick 数据更新、折叠/开关/详情切换正常。
- 验收：详情每拍不重建整树、旧小图不重复复制；所有显示值/无障碍文本及时更新；视觉与黄金一致。
- 回滚：按区块独立切换，保留旧构建路径对照。

### E08 命令面板独立组件（P1，规模 S，依赖：E05）

- [x] 状态：完成（2026-12-28，提交 `c8b91cb`；新增 `PaletteOverlay` 独立组件自读快照与本地化 UI 状态，`ShellPage` 不再读取 `Snapshot.Value`；过期进程命中先按当前快照校验再导航/打开详情；Headless 测试覆盖快照刷新不增 Shell Build、陈旧命中拒绝，182/182 通过）
- 对应：方案 §8.3；`ShellPage.cs:1245`、`Overlays.Palette.cs`、`AppModel.Palette`
- 修改：`ShellPage.cs`、`Overlays*.cs`、`AppModel.Palette.cs`、测试。
- 步骤：1) 将 Palette 作为独立组件自读所需快照状态，ShellPage 不再订阅 `Snapshot.Value` 导致整壳重建；2) 打开期间只更新搜索/选择结果相关部分；3) 修复点击陈旧项仍打开详情（先实时验证存在/身份，再导航/详情同一命中）；4) 测试打开面板发布快照时 ShellPage Build 不增、Palette 正确刷新、退出/复用不打开旧行。
- 验收：面板打开不放大整壳重建；搜索/导航/无障碍/焦点行为保持；旧搜索结果有保护。
- 回滚：组件可独立关闭/回退旧构建路径。

### E09 统一时间轴与绘制几何（P0，规模 M，依赖：A04）

- [ ] 状态：部分完成（2026-12-28，提交 `f10e632`、`4cd6fb3`；新增共享 `PlotGeometry` 使面积曲线/十字线/提示圆点/最近点命中共用同一坐标映射，修复缺测前导点与单点坐标漂移；保持旧绘制的 float 舍入顺序以通过全部黄金截图；AppModel 对同一快照序列只追加一次历史，避免 force 刷新重复点；真实时间轴时间戳/来源序号/质量字段仍待补齐）
- 对应：方案 §9.1–§9.2；`PerformanceHistory.cs:138-158`、`PerformancePage.cs:591-609`、`ChartAreaView.cs:276-292`、`ChartPlotPainter.cs:224-251`
- 修改：`PerformanceHistory.cs`、`PerformancePage.cs`、`ChartAreaView.cs`、`ChartPlotPainter.cs`、相关测试。
- 步骤：1) 历史点带单调时间/来源序号/值/质量；同源同序号只追加一次，补发只更新对应来源，暂停/刷新不重复；2) 窗口按真实时间映射横轴，TSV 与提示用同一时间模型；3) 抽出共享 `PlotGeometry`（X/Y/时间/最近点），曲线、十字线、提示圆点共用；4) 测试 0.5/1/2/5 秒、暂停恢复、补发、缺测断点、不同 DPR，像素断言悬停点落在线端；5) 黄金核对。
- 验收：曲线横轴/提示/导出时间一致；悬停与曲线对齐；无重复点/插值；视觉回归通过。
- 回滚：按时间模型与几何分步提交；保留旧绘图输出用于 A/B。

### E10 管理页真实视口虚拟化（P1，规模 S/M，依赖：A06）

- [x] 状态：完成
- 对应：方案 §8.3；`ManagementVirtualizer.cs:14-43`、`ServicesPage.cs`、`StartupPage.cs`、`ConnectionsPage.cs`
- 修改：管理虚拟化与三页面、样式/测试。
- 步骤：1) 首帧不再按 700px 固定高度决定挂载范围；布局后通过 `RequestAfterLayout`/尺寸事件按真实高度重算；2) 行高 CSS 与实际虚拟高度一致（固定行高/按字体缩放实测）；3) 短列表（总高小于视口）与高窗口/高 DPI/字体缩放均覆盖；4) 测试挂载行数/位置/滚动/选择/Aria，滚动事件保持。
- 验收：任意支持窗口尺寸与 DPI 下可见行无空白/缺失；虚拟化仍只挂可见+过扫描；滚动/筛选/键盘性能不退化。
- 回滚：恢复按动态测量或扩大安全过扫描，不得留下缺行。

### E11 统一异步请求代次与原子提交（P0，规模 M，依赖：E04）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.3；`AppModel.History.cs:116-179,330-359`、`AppModel.Management.cs:875-1218`
- 修改：`AppModel.*.cs`、相关页面/测试。
- 步骤：1) 为历史加载/回放、详情内容、文件占用/下载进度建立 `RequestContext`（requestId、数据源代次、目标身份、token、范围）；2) 后台聚合完整结果，提交前统一校验并一次性发布；3) 取消/失败/关闭/切换页/切换源均阻止旧结果和 Loading/进度回写；4) 用可控延迟 fake 做 A/B 乱序、关闭后到达、同键重开 ABA、concurrent reload 测试。
- 验收：旧结果不覆盖新结果；状态原子、无旧 Loading 残留；详情/历史快速切换正确。
- 回滚：按模块切换新请求模型，不需要回退到无代次并发写。

### E12 修复排序、悬停、列宽、导航与视图细节（P1，规模 M，依赖：E05、B05）

- [x] 状态：完成（2026-12-28，提交 `052292e` 及前序 E12/E08 落盘；N/A 置底与稳定排序、组聚合 `CpuUtilityPercent`/稳定状态、悬停 key 重映射与卸载清理、隐藏列宽度合并、命令面板陈旧导航复核、详情复制去重 PID 均已实现并测试）
- 对应：方案 §5.5、§8.3；`ProcessViewLogic.cs:692,1309,1824-1892`、`ProcessTable.cs`、`ProcessPage.cs`
- 修改：`ProcessViewLogic.cs`、`ProcessTable.cs`、`ProcessTablePainter.cs`、`ProcessPage.cs`、测试。
- 步骤：1) 字符串 N/A 永远置底且升降序一致；组聚合补 `CpuUtilityPercent`，组状态不随排序列漂移；2) 刷新悬停行按 key 重映射不丢失高亮；滚动/卸载清理悬停冻结；3) 列宽调整基于当前完整字典合并，保留隐藏列宽度；4) 修复面板/详情陈旧导航（配合 E08）和复制详情重复 PID；5) 增加升降序、N/A、组聚合、隐藏列往返、悬停刷新/滚动/卸载测试。
- 验收：排序/选择/聚合/宽度/导航结果符合规格；Headless 行为与视觉/无障碍通过。
- 回滚：按子项独立提交；不得回退 N/A 置底与数据正确性修复。

### E13 本地化数据隔离、文本缓存与扫描（P1，规模 M，依赖：A06、E05）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.4、§13.3；`Loc.cs:101-125,578`、`ProcessTablePainter.cs:625-630,1531-1559`、`Localization/en.txt`、`ProcessIconCache`/`SensitiveDisplay`
- 修改：`Loc.cs`、`Overlays`、`ProcessTablePainter.cs`、本地化资源、GoldenShots/测试。
- 步骤：1) 本地化只作用于静态 UI 文案，进程名/路径/服务名等数据不翻译（模板捕获回传原值）；2) 文本缓存键加入语言/敏感显示模式/视图版本，切换语言立即失效；3) 检查并消除 `en.txt` 重复键，生成唯一性测试；4) 英文扫描覆盖自绘文本/进程名/无障碍标签，`Loc` 加载线程安全、缓存有界；5) 测试中语言切换用 try/finally 恢复。
- 验收：英文下数据字符串保持原文；语言切换无陈旧文本；重复键/自绘英文可检出；字体/布局不回归。
- 回滚：修复保持；文本缓存可退回每次计算但不得错误复用。

### E14 统一模态、退出、更新与设置生命周期（P1，规模 M/L，依赖：E11、B16）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.4；`AppModel.cs:1606-1707,2102-2141,1765-1804`、`Overlays.cs`、`Program.cs`
- 修改：`AppModel.cs`、`Overlays.cs`、`ShellPage.cs`、`SettingsStore.cs`、`Program.cs`、测试。
- 步骤：1) 用单一模态状态/层级定义互斥和 Esc 顺序；2) “忽略此版本”语义统一且真正参与更新提醒过滤；3) 安装更新中禁止/等待退出，更新/命令异步任务可取消并跟踪完成；4) 设置使用不可变快照单写者保存、保存失败可观察；退出前有界 flush/释放模型租约与事件；5) 用受控 updater/save 延迟测试退出、取消、更新确认、模态叠加与设置并发。
- 验收：模态不重叠/ Esc 一致；更新中退出安全；退出不漏最后设置；模型/租约/事件正确释放。
- 回滚：按模态/退出/保存子项独立回退；不可回退为后台 fire-and-forget 退出。

### E15 无障碍、键盘、拖拽与图标通知（P1，规模 M，依赖：E12）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.3、§8.4；`ProcessTable.cs:847-868,1273-1284,2240-2337`、`ProcessTablePainter.cs:748-771`、`ProcessIconCache.cs`
- 修改：`ProcessTable.cs`、`ProcessTablePainter.cs`、`ProcessPage.cs`、`ProcessIconCache.cs`、测试。
- 步骤：1) 分组无障碍标签跟随百分比模式与可见列，不输出固定真实值；2) resizer/表头支持 Tab、方向键、Enter/Space，拖拽期间更新 ARIA 数值；3) 拖动表头时分区行与数据行共用跳列/偏移绘制；4) 图标通知按批次/时间触发且不因持续入队饿死；图标队列有界、过期请求取消，显式释放按 AwAUI 所有权确认；5) 测试键盘全路径、ARIA 值、拖动截图、滚动图标解析与队列上限。
- 验收：键盘/屏幕阅读器操作完整；拖动几何一致；图标可及时显示且无队列/资源泄漏。
- 回滚：按表头/图标模块独立回退；无障碍修复保留。

### E16 性能页序列对齐、资源顺序与分配收敛（P1，规模 M，依赖：E09）

- [x] 状态：完成（2026-12-28，提交 `7936234` 及前序设备环序列/隐藏资源顺序落盘；`RefreshLiveDataIfNeeded` 复用同快照资源集合，避免事件刷新后的组件重建重复 `BuildResources`；Headless 断言单拍资源构建 1 次且 UI 状态重建为 0 次；全部设备环等长/缺测测试通过）
- 对应：方案 §9.3；`PerformanceHistory.cs`、`PerformancePage.cs:191,301-305,533,543-575,3011-3022`
- 修改：`PerformanceHistory.cs`、`PerformancePage.cs`、Chart 组件、测试。
- 步骤：1) 所有序列（核心/NUMA/磁盘/I/O/网络等）在缺失/设备变化时同步补 gap；2) 隐藏资源拖拽保持完整顺序（保留不可见 ID）；3) 评估 NPU 路径是否启用，合并/复用每拍资源集合与列表字典，避免重复 `RefreshLiveData/BuildResources`；4) 清理确认未引用的旧构建函数/助手；5) 用多资源/核心/NUMA/隐藏设备/两拍无变化/缺测测试等长与分配。
- 验收：所有环序列长度一致；隐藏资源顺序保留；单拍无重复资源构建；性能页交互与图一致。
- 回滚：按序列/资源模型/死代码清理独立提交；序列修复不回退。

### E17 诊断候选、启动影响、GPU 缺测与预算（P1，规模 M，依赖：E03）

- [x] 状态：完成
- 对应：方案 §11.5；`DiagnosisService.cs:140-190`、`DiagnosisEngine.cs:374-437`、`StartupImpactService.cs:57-166`、`ProcessMetricsTracker.cs:225-243`
- 修改：上述诊断文件、模型/测试。
- 步骤：1) `app.hang` 候选纳入 `Hung` 并正确处理 `Suspended/Frozen`，焦点/可见优先级明确且限数量；2) GPU VRAM-only 分支保留 null 利用率，证据显示 N/A，严重度不按伪造 0；3) 启动影响缺 CPU/内存/磁盘返回未知而非 Low/0，移除未使用 DiskBytes 阈值或补充真实数据；登录锚点用明确可信事件，无锚点标注未知；4) 诊断 dispose 等待进行中分析；5) 测试无响应窗口、VRAM-only、空指标、Explorer 重启/无历史、总预算。
- 验收：诊断不伪造 0/Low，不漏无响应应用；预算与日志可解释；取消/释放安全。
- 回滚：语义修复保留；不可用值显示未知。

## 7. 阶段 F：历史存储与查询

### F01 统一时间区间、覆盖与热层判据（P1，规模 M，依赖：C05、A04）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §10.4；`HistoryService.cs:16,300-326`、`HotHistoryRing.cs`、`SqliteHistoryStore.cs`
- 修改：`HotHistoryRing.cs`、`HistoryService.cs`、`Domain/HistoryModels.cs`、诊断/UI 查询与测试。
- 步骤：1) 全项目统一半开区间 `[from,to)`；2) 热层判断按真实覆盖时间、采样数、源有效性而非仅 600 项/时间常数；3) 修复热环包含结束点 vs SQL 排除差异；4) 诊断查询窗口不得因 +1000 ms 必然绕过热层；5) 测试边界 0/600/601 秒、不同采样间隔、设备/源缺失。
- 验收：热/冷同边界结果一致；600 秒范围在覆盖完整时能命中热层；参数语义单一。
- 回滚：修边界保持；新热判据可关闭回退数据库路径但需保证正确性。

### F02 按真实采样区间累计持久化（P1，规模 M/L，依赖：F01、D01–D05）

- [ ] 状态：部分完成（2026-12-28，提交 `3560115`；`HistoryRecorder` 按实际单调 tick 间隔加权累计每个 `ProcessKey` 的 CPU/内存/磁盘/GPU/网络均值与有效秒数，网络缺失不伪造，短命进程退出后在本桶封闭输出，5 秒温层选择 Top-N + 关注进程；突发负载积分/短命进程/加权均值测试通过；峰值统计持久化随 F03 schema 迁移继续）
- 对应：方案 §10.1；`HistoryRecorder.cs:159-297`
- 修改：`HistoryRecorder.cs`、`HotHistoryRing.cs`、`HistoryModels.cs`、存储 schema/查询、测试。
- 步骤：1) 每个有效采样按 `ProcessKey` 累计 CPU/内存/磁盘/网络/GPU 实际区间统计；2) 网络累计使用实际秒数/字节增量，不以最后一拍速率乘整个桶；3) 每 5 秒或完整桶关闭时选 Top-N + watched，短命进程结束封闭；4) 以突发负载、采样间隔变化、短命进程、缺失段测试逐条积分/均值/峰值。
- 验收：与原始样本手工积分一致；无 12 倍放大；Top 选择和关注进程完整；序列化可合并。
- 回滚：新累计语义需 schema/版本保护；旧数据按旧规则读取，不重写伪造。

### F03 修复完整分钟聚合（P0，规模 M，依赖：F02、B14）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §3.3、§10.6；`SqliteHistoryStore.cs:886-923`
- 修改：`SqliteHistoryStore.cs`、`HistoryService.cs`、测试。
- 步骤：1) 只聚合已封闭的完整时间桶，重写已有桶采用原子替换/合并而非覆盖；2) 保存加权和+有效时长+峰值+累计字节+样本/缺失计数+首末时间；3) 不把 CPU 峰值写成平均值、不把内存峰值当平均；4) 测试相同数据整批/拆批/跨边界/缺测/PID 复用结果相同，且原始与聚合转换可逆/可验证。
- 验收：分批与整批聚合一致；峰值/均值/累计正确；窗口记录不重复计入。
- 回滚：新聚合与旧数据迁移需版本隔离；修复不得回退到覆盖式聚合。

### F04 单写者命令序列（P0，规模 M，依赖：F03、B09）

- [x] 状态：完成
- 对应：方案 §10.2；`SqliteHistoryStore.cs` Writer/Delete/Retention/Aggregate
- 修改：`SqliteHistoryStore.cs`、`HistoryService.cs`、相关测试。
- 步骤：1) 所有写操作进入单一 Writer 队列或严格提交栅栏；2) 删除/保留/聚合具有确定顺序与原子结果；3) 控制命令不因采样队列满而丢失，能被 Flush 等待；4) 故障注入：单批失败/磁盘满/取消/关闭，确保状态可恢复不复活数据；5) 测试写入积压后 Delete/Retention 和并发查询。
- 验收：写/删/维护顺序唯一；无“删除后旧批重新出现”；失败状态准确传播。
- 回滚：分步实现并保留只读兼容；写入顺序修复不可撤。

### F05 优化复合键查询（P1，规模 M，依赖：F01、A05）

- [x] 状态：完成
- 对应：方案 §10.3 实验一；`SqliteHistoryStore.cs:480-600`
- 修改：`SqliteHistoryStore.cs` 查询 SQL/参数、测试与基准夹具。
- 步骤：1) 利用现有 `(pid,start_utc,ts)` 复合索引直接定位目标身份/时间范围，避免先按 PID 扩大全历史再关联；2) 单次/窄列聚合与复合键方案按范围选择；3) 用当前 SQLite 3.55.0 与 Microsoft.Data.Sqlite 在真实文件/目标磁盘复测 601s/1h/24h 低/高轮换；4) 断言 Top20 全部字段/顺序与旧实现一致并记录耗时。
- 验收：目标范围结果完全一致；实测耗时下降且无内存/WAL 回退；索引计划符合预期。
- 回滚：SQL 优化独立提交可回退旧查询；不得改查询语义。

### F06 消除诊断 601 秒查询绕过热层（P1，规模 S，依赖：F01）

- [x] 状态：完成
- 对应：方案 §10.4；`DiagnosisService.cs:94-96`、`HistoryService.cs:16,319`
- 修改：`DiagnosisService.cs`、`HistoryService.cs`、相关测试/计量。
- 步骤：1) 对齐诊断时间窗到热层覆盖契约（含结束边界），或改为独立短期滚动聚合；2) 记录诊断命中热层/数据库，测试 601s 请求在完整覆盖下不触发 SQLite；3) 同时检查进程/事件/帧查询语义一致，不通过缩短时间伪造。
- 验收：诊断查询减少数据库访问；结果与可解释窗口语义一致；无边界遗漏。
- 回滚：按功能开关回退旧查询，但保留计量确认真实开销。

### F07 关注进程查询提前过滤（P1，规模 S，依赖：F01、F03）

- [x] 状态：完成
- 对应：方案 §10.5；`AppModel.History.cs:239-252`、`HistoryService`/`SqliteHistoryStore`
- 修改：`HistoryModels.cs` 查询参数、`SqliteHistoryStore.cs`、`HistoryService.cs`、`AppModel.History.cs`、测试。
- 步骤：1) 查询支持按完整 `ProcessKey` 集合过滤并先于 Top-N；2) 重点关注进程不受 Top20 限制，合并去重；热层和 DB 同语义；3) 测试低占用高内存/非前20进程在“仅关注”显示；空关注集合行为明确。
- 验收：低占用关注进程可见；查询仍可使用索引、结果稳定；无重复记录。
- 回滚：可恢复客户端过滤但保留列表完整性，不得继续用 Top20 后过滤作为完成。

### F08 批量趋势查询（P1，规模 M，依赖：F01、F05）

- [x] 状态：完成
- 对应：方案 §10.5；`HistoryService.cs:126-139`、`SqliteHistoryStore.cs:607-663`、`AppModel.History.cs:257-327`
- 修改：历史端口/模型、`SqliteHistoryStore.cs`、`HistoryService.cs`、`AppModel.History.cs`、测试。
- 步骤：1) 为多个 ProcessKey 增加批量样本/趋势查询（单次连接/SQL 或受控并行）；2) UI 改为按需取可见行，不在一次加载中做最多 12 次逐个查询；3) 限制范围/采样点数量并保持真实缺失语义；4) 断言请求数/O(1) 并发数、数据与逐进程查询一致。
- 验收：历史加载请求数固定上限；趋势数据正确；查询不阻塞 UI；大范围内存有界。
- 回滚：批量 API 可按页面关闭回退，但请求数需保持受控或有性能风险说明。

### F09 评估完整分钟统计表（P2，规模 M，条件任务，依赖：A05、F03、F05）

- [x] 状态：完成（2026-12-28，提交 `f76e3fc`；结论**不启用**：真实磁盘+SQLite 3.55.0 复测 7 天 2,419,200 样本，低/高轮换分钟表增加 +9.33%/+37.13% 空间、构建 2,722/3,594 ms、WAL 21.6/86.7 MB，查询加速约 3–32×，但默认 7 天保留无延迟门禁且写入/空间成本明确；未新增产品 schema/查询路径，仅保留 `WinTask.Performance --minute-stats` 探针，原始数据见验证记录 §6）
- 对应：方案 §10.3 实验二；本地合成基准与 `SqliteHistoryStore` 设计
- 修改：先只写基准/决策；通过后 `Storage` schema/查询/测试。
- 步骤：1) 以当前锁定 SQLite/真实磁盘复测 10 分钟/1h/24h/7d 分钟统计收益、构建耗时、WAL、磁盘空间（+13%～+52% 需现场复核）；2) 明确保留范围、Top-N 数据语义与写入成本；3) 仅在收益明确且存储预算内的范围启用；若不满足，记录“不启用”和原始数据并勾选；4) 若启用，补 schema 版本/迁移/回滚、双读路径、统计等价与容量回收测试。
- 验收：决策有完整实验证据；启用时必须空间/写入达标且查询一致；不启用时不得留半成品路径。
- 回滚：独立 schema/开关可关闭；关闭后原始数据路径继续工作。

### F10 历史 schema 迁移与恢复（P1，规模 M，依赖：F02、F03、F09）

- [x] 状态：完成（2026-12-28，提交 `d2b3bed`；统一 `user_version`/`meta.schema_version` 版本真源并校验过高版本；旧 schema 打开前通过 SQLite BackupDatabase 生成临时备份，事务内建表/补列/升级版本并做 `integrity_check`，失败自动恢复原库并保留备份；v1 数据升级、较新 meta 拒绝、损坏文件不修改、临时副本清理测试通过；未来 schema 版本复用同一迁移钩子）
- 对应：方案 §10.6–§10.8；`SqliteHistoryStore.cs:139-160,1958-2036`
- 修改：`SqliteHistoryStore.cs`、schema 版本、迁移/恢复测试。
- 步骤：1) 统一 `user_version` 与 `meta.schema_version` 的单一真相源；2) 设计版本化迁移，先校验旧版本与列并备份/事务，失败不破坏原库；3) 旧格式数据按原语义读取，不把旧均值/缺失当新精度；4) 建立损坏/中断恢复测试与手工可恢复方案；5) 迁移验证后清理旧临时副本策略。
- 验收：升级/降级/中断/损坏测试通过；旧 `.wtrace`/只读库兼容；不丢历史或重复记录。
- 回滚：迁移前复制到临时路径，失败回滚原库；不删除用户历史。

### F11 保留期活跃生命周期与 `end_utc` 合并（P0，规模 S，依赖：B14）

- [x] 状态：完成
- 对应：方案 §10.6；`SqliteHistoryStore.cs:814-817,1551-1563`
- 修改：`SqliteHistoryStore.cs`、`HistoryService`/测试。
- 步骤：1) 保留期只删除已结束且 `end_utc < cutoff` 的记录；2) `end_utc` upsert 支持清除错误结束状态，退出时按完整字段补全；3) 测试超期运行、退出后查询、错误结束状态后再次出现、重启恢复；4) 与 F03 聚合/清理顺序验证。
- 验收：活跃进程身份/路径/命令信息不因保留期丢失；生命周期完整；无无效旧状态残留。
- 回滚：修复保持；若清理策略调整需先保留活跃记录不误删。

### F12 背压契约、毒批隔离与失败状态（P1，规模 M，依赖：F04、B09）

- [x] 状态：完成
- 对应：方案 §10.7；`SqliteHistoryStore.cs:249-280,283-310,1331-1442`、`HistoryPorts.cs:14-15`
- 修改：`HistoryPorts.cs`、`SqliteHistoryStore.cs`、`HistoryRecorder.cs`、`PerformanceMeters`、测试。
- 步骤：1) `TryEnqueue` 返回明确结果（接受/驱逐/拒绝/关闭）并同步更新队列指标；2) 生命周期、事件、采样按类别保留/补偿，队列满不静默丢关键身份事件；3) 写入拆分为可识别毒批，单批失败不全组回滚丢弃，重试后隔离并报告；4) 区分“当前故障状态”与“累计失败/丢弃计数”，成功后正确更新；5) 测试满队列、单坏批、磁盘短故障、Flush 等精确状态。
- 验收：队列丢弃可观测且与接口一致；单坏批不影响其他批；Flush/Status 真实反映当前与累计结果。
- 回滚：结果契约变更需同步内部调用与测试；不得保留返回 true 表示丢弃的旧行为。

### F13 历史查询边界与状态查询（P1，规模 M，依赖：F05、F03）

- [x] 状态：完成
- 对应：方案 §10.8；`SqliteHistoryStore.cs:340-349,610-663,691-695,968-983`
- 修改：`SqliteHistoryStore.cs`、查询模型/测试。
- 步骤：1) 旧 `key_creation=0` 数据删除使用与查询一致的身份解析规则（或显式迁移）；2) `QueryProcessSamplesCore` 排除 PID 0 与其他查询一致；3) 状态查询不再每次扫描 6 个 COUNT，使用维护统计/增量更新/合理缓存；4) schema 版本统一；5) 测试旧库删除、PID0、空/大库状态、schema 读取。
- 验收：删除命中旧数据；PID 0 不出现在进程历史；大库状态查询 O(1) 或可控；版本报告一致。
- 回滚：迁移/查询修复独立提交；状态缓存需可回退全量计数。

### F14 导入完整性、资源配额、失败语义与清理（P1，规模 M，依赖：F10）

- [x] 状态：完成（2026-12-28，提交 `2843b5d`；`.wtrace` 仅接受 `manifest.json`/`history.db` 两文件、清单与库流式上限/磁盘余量、`integrity_check` 与必需表列结构校验；`LocalDataCleanup` 清理过期自有 `imports/`/`exports/` 并保留 8/32 份与 2 GB 配额，只匹配精确命名/跳过重解析点；导入畸形/超限/结构无效与清理测试通过）
- 对应：方案 §10.8；`SqliteHistoryStore.cs:1000-1240`、`LocalDataCleanup.cs`、`JsonRuleStore.cs`
- 修改：上述文件、导入/导出测试、清理策略。
- 步骤：1) `.wtrace` 限制 zip entry 解压总量、磁盘剩余空间、临时文件大小；导入库执行 `PRAGMA integrity_check` 与 schema/表结构校验；2) 导出失败统一 `Result.Failure`，不返回伪成功对象；3) 清理策略覆盖 `imports/`、`exports/`、旧临时文件，并保留配额/期限；4) `JsonRuleStore` 保存前执行同 Load 大小限制；5) 测试损坏/超大/压缩炸弹/空间不足/清理只删自有文件。
- 验收：畸形/越界包拒绝且无残留；导出错误可观察；本地数据清理安全且覆盖导出导入缓存。
- 回滚：导入校验收紧保持；若兼容旧包需明确支持范围并附测试。

### F15 历史页请求收敛与 UI 降采样（P1，规模 M，依赖：F07、F08、E11）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §10.5、§8.3；`AppModel.History.cs:187-320`、`HistoryPage.cs:204-327`
- 修改：`AppModel.History.cs`、`HistoryPage.cs`、History 模型/测试。
- 步骤：1) 一次加载的 status/frames/processes/events/compare/sparkline 合并/批量化，正常上限固定；2) 主图/迷你图按像素宽度/时间范围统一降采样一次并复用于 KPI/统计；3) 旧请求由 E11 代次校验原子提交；4) 测试请求计数、大范围/空数据、切换延迟、旧结果覆盖、视觉布局。
- 验收：历史页请求数固定减少；切换不阻塞；统计/图表值一致；无死代码/重复计算。
- 回滚：按查询批量/UI 降采样独立提交；不回退到逐行 N+1 查询。

### F16 热环与持久层集合/语义一致（P1，规模 M，依赖：F01、F02、F03）

- [x] 状态：完成（2026-12-28，提交 `4b2812e`；热环每帧样本集合与 5 秒温层一致（Top 20/40/全部+关注进程），热/冷统一半开区间、帧分桶、Top 排序、Focus 过滤与样本趋势语义，样本截断自动回退 SQLite；同一数据强制对比帧/进程/单样本/批量趋势字段等价测试通过，规格已记录）
- 对应：方案 §10.6；`HistoryRecorder.cs:220-268`、`HotHistoryRing.cs`、`HistoryService.cs:300-326`、`SqliteHistoryStore.cs:501-561`
- 修改：`HistoryRecorder.cs`、`HotHistoryRing.cs`、`HistoryService.cs`、`SqliteHistoryStore.cs`、测试。
- 步骤：1) 对齐热环每帧样本集合（Top40 vs Top20）与暖层保存策略，关注进程保持一致；2) 统一热/冷状态、名称/时间/过滤/limit/Top 排序语义；3) 用同一数据强制比较热环查询与落盘后 SQL 查询结果（同窗口/列表/趋势）；4) 指标不一致若有设计原因需在规格/响应中显式标记。
- 验收：相同输入/范围/选项语义一致；不存在不可解释的 Top/均值跳变；热冷来源切换无闪变。
- 回滚：数据语义修正保持；可分路径开关回退但须记录差异与门禁。

## 8. 阶段 G：内存与长期稳定性

### G01 元数据全局队列上限与背压（P1，规模 M，依赖：C05）

- [x] 状态：完成（2026-12-28，提交 `30b0503` 及前序队列有界落盘；`ProcessMetadataService` 增加单键解析超时、取消与 `Dispose` 中止在途解析并清理队列；优先候选可驱逐排队中的普通候选，过期 `ProcessKey` 执行前丢弃；超时/取消/关闭后拒绝与释放测试通过；桌面组合根释放服务）
- 对应：方案 §11.2；`ProcessMetadataService.cs:22-33,223-305,325-354`
- 修改：`ProcessMetadataService.cs`、调用方/测试。
- 步骤：1) 排队+执行+重试总量统一上限，不在每次 RequestPrefetch 重置计数；2) 过期 `ProcessKey` 执行前丢弃，可见/选中/详情优先，低优先级淘汰；3) 单键解析超时与取消，服务关闭可中止；4) 用持续新进程、慢解析器、重复请求、大量不可读进程测试内存与队列/延迟有界。
- 验收：元数据队列有界且关键行及时解析；无单键拖死队列；失败退避稳定。
- 回滚：可按需求降级自动预取并保留手动解析，不得无界增长。

### G02 图标请求批量通知与隔离（P1，规模 M，依赖：G01、E15）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.3、§11.2；`ProcessIconCache.cs:155-164,238-256`、`WindowsProcessIconSource.cs`
- 修改：`ProcessIconCache.cs`、图标源、UI 订阅者、测试。
- 步骤：1) 图标请求队列/缓存有界，淘汰遵循资源所有权契约；2) 不再仅在队列为空时通知，按时间/批次节流更新图标；3) 图标解码不阻塞共享元数据域；4) 测试持续滚动、慢图标源、大量唯一图标、卸载/重建与内存回落。
- 验收：已解析图标及时显示；队列有界；元数据/图标互不饿死；bitmap/ImageSource 无泄漏。
- 回滚：按通知/调度拆开；缓存优化可关闭但不得回退无界队列。

### G03 隔离长时间阻塞工作域（P1，规模 L，依赖：G01、B12、B13）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §11.1；`BoundedWorkerDispatcher.cs:290-300`、`WorkDomain`、`WindowsWindowService`/`WindowsProcessDiagnosticsService`
- 修改：`BoundedWorkerDispatcher.cs`、`WorkDomain`、`WindowsPlatformServices`、相关适配器、测试。
- 步骤：1) 将窗口拾取、进程转储、服务控制、文件占用、普通查询按阻塞性质分域或专用有界槽；2) 禁止队列任务同步等待同域队列/线程；3) 队列满快速拒绝并返回明确 Result，不无限排队；4) 用阻塞拾取/慢转储/并发查询测试其他管理查询仍响应；线程/峰值数量预算记录。
- 验收：阻塞任务不饿死普通查询；队列有界；线程数量稳定；取消/关闭无死锁。
- 回滚：新域可逐个迁移，回退保留隔离能力；不得把长阻塞放回 UI 线程。

### G04 修复多 Worker 关闭（P0，规模 S，依赖：无）

- [x] 状态：完成
- 对应：方案 §11.3；`BoundedWorkerDispatcher.cs:191-265`
- 修改：`BoundedWorkerDispatcher.cs`、相关测试。
- 步骤：1) 用可广播停止信号（每 worker 唤醒/锁状态循环）替代一次 `Set`；2) 关闭时正确唤醒空闲/运行中 worker，清理事件句柄，处理队列满；3) 测试多空闲 worker 关闭、任务运行中关闭、队列容量满、取消后结果不提交、重复 Dispose、无残留线程。
- 验收：所有 worker 在限定时间退出；无线程泄漏/死锁；单测覆盖全部并发状态。
- 回滚：修复必须保留；可用共享取消信号实现替换。

### G05 PID、设备、包缓存与泄漏检测淘汰（P1，规模 M，依赖：C08）

- [x] 状态：完成（2026-12-28，提交 `f6761f7`；PID owner 按代际/时间/容量淘汰并保留近期复用防护，设备历史环过期回收，包清单缓存失效同步移除 FIFO 项，LeakDetector 上限先淘汰退出窗口，隐藏资源顺序保留；上界/回收/复用测试通过）
- 对应：方案 §11.4；`ProcessMetricsTracker._lastPidOwners`、`PerformanceHistory` 设备环、`WindowsPackageIdentity.cs:247-269`、`LeakDetector.cs:50-110`
- 修改：上述文件、缓存策略/测试。
- 步骤：1) PID owner 记录按代际/容量/时间清理但保留足够复用防护窗口；2) 消失网卡/GPU/磁盘环按保留期回收，隐藏资源顺序不丢；3) 包清单缓存失效同步移除 `_order` 项，修复容量/淘汰偏差；4) LeakDetector 达 2000 identity 上限先淘汰已退出窗口再接纳新进程，避免淘汰饥饿；5) 用长时间模拟/大量唯一 PID/设备/包/进程身份测试集合上界与效果。
- 验收：缓存存活有界，退出/消失对象最终可回收；无 PID 复用误归属回归。
- 回滚：淘汰策略可调阈值，修复必须保留。

### G06 设置存储单写者、合并与失败可见（P1，规模 M，依赖：E14）

- [ ] 状态：部分完成（2026-12-28，提交 `d066e90` 完成归一化不可变快照捕获、单写者合并队列、后台工作域原子写盘、`Result` 失败返回与 `AppModel.LastSettingsSaveError` 可观察；并发保存最新生效、超限保存保留原文件测试通过；慢盘注入与退出重启回读仍由 G09 覆盖）
- 对应：方案 §8.4；`SettingsStore.cs:120-178`、`JsonRuleStore.cs`
- 修改：`SettingsStore.cs`、`JsonRuleStore.cs`、调用方/测试。
- 步骤：1) 保存请求入队单写者，序列化前取得不可变快照，按版本合并较旧请求；2) 写失败返回/记录，不默默丢弃最新设置；保留原文件与 `.tmp-<GUID>` 原子写；3) 统一大小/归一化约束；4) 测试并发更新/慢盘/失败重试/退出最后设置保存与重启回读。
- 验收：最终文件反映最新成功设置；失败可观察且不损坏原文件；无并发序列化异常。
- 回滚：单写者可开关关闭但需保留锁与失败报告。

### G07 原生资源统一释放与计量（P1，规模 M，依赖：G03）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §4.6–§4.8、§11.4；`WindowsPlatformServices.cs:94-102`、各适配器 `Dispose`
- 修改：平台服务组合、ETW/PDH/WinRT/图标/浮层/文件占用/托盘等资源 owner、测试。
- 步骤：1) 枚举实现 IDisposable/IAsyncDisposable 的适配器/线程/句柄，统一由组合根按依赖逆序释放；2) 释放可重入且等待后台任务/线程安全；3) 运行 GDI/句柄计数器与重复初始化/关闭循环；4) 注入慢/失败释放测试无残留句柄/线程。
- 验收：启动→退出后句柄/GDI/线程/ETW 会话回到基线；重复创建/销毁不增长；异常退出不崩溃。
- 回滚：逐模块修复保留；资源释放不得被性能开关关闭。

### G08 NativeAOT、实机与长期压力验证（P0，规模 L，依赖：A06、B13、C10、D13、E17、F14、G07）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §15；`README/AGENTS` 门禁
- 修改：验证记录/必要探针（不改产品默认行为）。
- 步骤：1) 运行 §0.2 全部门禁并记录原始输出、hash、AOT 字节/SHA；2) 在 Win10 22H2/19045 与 Win11 23H2+ 实机检查 IPv6/Restart Manager/WinTrust/服务/启动项/可见窗口/GPU/蓝牙；3) 真实 D3D11 与软件渲染、100/150/200% DPI、中英文、浅/暗/高对比；4) 按方案 §15 测试矩阵跑性能/内存/交互/故障/回滚/长跑；5) 对比 A05 基线，超阈值逐项归因；记录已做/未做项，不得以无数据替代。
- 验收：全部硬门禁通过或由维护者书面接受差异；AOT 原生产物通过实际路径验证；未验证项列表完整；全部原始数据归档。
- 回滚：失败阶段定位/回退对应提交；不允许以降低标准或删测试通过。

### G09 设置单写者、模型释放与退出刷新（P1，规模 M，依赖：G06、E14）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §8.4；`AppModel.cs:1765-1804`、`Program.cs:1474-1536`、`ShellPage.cs:173-199`
- 修改：`AppModel.cs`、`Program.cs`、`ShellPage.cs`、SettingsStore 调用者与测试。
- 步骤：1) `AppModel` 使用不可变设置快照，保存请求由专用写者合并，不在 UI 等待磁盘；2) 退出 `FlushAsync/Dispose` 有界等待保存、取消订阅（含 `IconsUpdated`）并释放当前/退休租约；3) 窗口几何退出写入与普通设置统一走同一序列；4) 用慢写/取消/退出/重挂载/重建模型测试无丢失、无泄漏死锁。
- 验收：退出最后设置不丢；无跨线程可变设置读写；租约/事件/窗口重建后功能完整。
- 回滚：可由临时旧保存路径回退但不得丢失最新设置；生命周期修复保留。

### G10 诊断/CLI/MCP/规则生命周期与并发压力验证（P1，规模 M，依赖：B16、E03、G03）

- [ ] 状态：部分完成（已落盘项见验证记录 2026-12-28）
- 对应：方案 §11.5–§11.6；`DiagnosisService`、`McpServer`、`CliRunner`、`RuleService`、`CommandDispatcher`
- 修改：上述文件与测试/压力探针。
- 步骤：1) 并发生成/取消/Dispose 压力测试诊断、MCP 连接、CLI 采样、规则应用与回滚；2) MCP 单客户异常/超大行/空闲连接/并发请求服务仍响应；3) 规则/CLI/诊断取消后不提交旧结果、不泄漏线程/句柄；4) 确认 nonce 与审计字段在多入口一致；5) 结果无未观察异常/对象已释放异常。
- 验收：生命周期压力测试稳定；服务可恢复；旧结果不能覆盖新状态；资源释放无泄漏。
- 回滚：按模块独立修复保持，测试压力可保留。

### G11 原型与图标工具范围及孤立产物清理（P2，规模 S，依赖：无）

- [x] 状态：完成
- 对应：方案 §13.3；`prototype/*`、`assets/branding/generate_icons.py`
- 修改：仅确认文档/脚本/非生产资源；删除类动作需用户明确授权。
- 步骤：1) 明确 `prototype/` 不参与正式构建/发布，必要时在文档注明归档；2) 核对 `generate_icons.py` 文档、生成尺寸集合与实际资产差异，补超时/错误处理或标注冻结；3) 不擅自删除用户资料/资产，提出保留/归档/删除选项并记录决定；4) 验证正式发布不含原型的额外产物。
- 验收：范围边界清晰；工具行为说明与资产一致；无未授权删除；正式构建清单不受影响。
- 回滚：原型/资产改动可复原；除非用户授权，不执行删除。

### G12 文档、ADR、指标规格与验证记录收口（P1，规模 S，贯穿各阶段）

- [x] 状态：完成
- 对应：方案 §17；`docs/README.md`、`docs/wintask-architecture-design.md`、`docs/wintask-metrics-spec.md`、`docs/wintask-test-performance-plan.md`、`docs/wintask-0.4.0-verification.md`、`docs/adr/`
- 修改：权威文档、ADR、验证记录、任务状态与索引。
- 步骤：1) 每个跨模块/语义/权限/数据格式任务先写/更新对应规格与 ADR；2) 阶段完成后把命令、原始数据、失败→通过测试、AOT 产物、未验证项写入验证记录；3) 更新方案与本任务清单勾选状态、实际设计和偏差；4) 运行文档链接/索引守卫并修复本次引入及已影响门禁的入口文档违规（如硬编码测试计数）；5) 验证文档无漂移计数、链接、路径可解析。
- 验收：所有阶段状态有证据、未验证项明确；`Documentation_links_and_indexes_are_complete` 与相关守卫通过；索引/交叉链接完整。
- 回滚：文档改动按逻辑单元可回退，不删除历史证据或改写用户原有未提交文档。

## 9. 任务状态与证据记录模板

每个完成项建议记录如下字段（追加在任务末尾或验证记录）：

```text
任务：A01
状态：完成 / 部分 / 放弃（附理由）
基线：db3c346；工作树/分支 + 提交
改动：文件列表 + 提交哈希
失败→通过：测试名/命令/结果
验证：运行命令、环境、结果（测试总数/失败/跳过、P50/P95、内存/句柄）
兼容/回退：保留路径或回滚方式
未验证：实机/硬件/系统条件
规格/ADR/文档：链接或章节
```

状态更新规则：

- 仅当实现、测试、必要文档和验证证据齐备时改 `- [x]`；失败或未跑不得以 `[x]` 结尾。
- 条件任务 F09 允许结论为“不启用”，仍须写实验数据、决策依据并勾选；不得留半成品 SQL/schema。
- 依赖任务（如 B08、C06、E04、F03、G08）必须等前置任务完成或显式记录替代安全方案，不得用未验证假设替代。
- 遇到阻断标 `- [!]`，写明阻塞原因、需要的用户授权/外部条件、解除判据和下一步可继续任务。
