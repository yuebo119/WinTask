# WinTask 优化方案可执行任务清单

**将优化方案（v1.2）的 36 项优化转为可跟踪、可验收、可回滚的任务**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-26） |
| 对应方案 | [wintask-optimization-plan.md](wintask-optimization-plan.md) v1.2（§10 论证、§11 最优方案） |
| 适用范围 | 0.4.0 后续批次与 0.5.0 及以后；按 `0.x.0` 逐项叠加、`0.x.y` 仅修复与安全 |
| 关联规格 | [指标定义](wintask-metrics-spec.md)、[UI/UX 规格](wintask-ui-ux-spec.md)、[测试与性能计划](wintask-test-performance-plan.md)、[安全与 IPC 设计](wintask-security-ipc-design.md)、[架构设计](wintask-architecture-design.md)、[ADR 索引](adr/README.md) |
| 状态图例 | `- [ ]` 待办　`- [~]` 进行中　`- [x]` 已完成（附证据）　`- [!]` 阻断（写明原因与解除条件） |
| 完成定义 | 代码 + 自动测试 + 规格/ADR 更新 + 验证记录 + 同机基线对比齐全；缺一不得标记完成 |

---

## 0. 执行规则

### 0.1 通用流程

1. **开始前**：读取对应 `OPT-*` 条目、相关规格/ADR；若涉及界面或行为默认值，先确认规则已写入规格或新增 ADR；确认依赖项均为 `[x]`。
2. **先测后改**：对语义/解析/规则类任务先补失败测试（合成样本优先），再实现至通过；对数据源任务先写 PoC/探测测试证明目标系统可用性，再接入正式代码。
3. **只改必要范围**：保留现有用户未提交改动；不删测试、不弱化断言、不跳过、不压制警告、不引入新运行时依赖。
4. **默认降级**：任何未公开接口/非默认硬件/权限不足路径必须可回退到 N/A + 源健康原因；不伪造 0。
5. **完成与回滚**：每项完成后更新本文件状态、验证记录（对应版本的 `docs/wintask-<version>-verification.md`）与相关规格/ADR；若未通过门禁则回退到任务前基线，不进入下一 Wave。

### 0.2 验证命令（开发期局部，收口按 CI 全量）

开发期先运行受影响测试项目，减少无效全量构建；收口前按 CI 口径执行全量命令（见 `.github/workflows/ci.yml`）：

| 步骤 | 命令 |
|---|---|
| 依赖还原 | `dotnet restore WinTask.slnx --locked-mode` |
| 构建 | `dotnet build WinTask.slnx -c Release --no-restore` |
| 格式 | `dotnet format WinTask.slnx --verify-no-changes --no-restore` |
| 受影响测试示例 | `dotnet test tests/WinTask.Engine.Tests/WinTask.Engine.Tests.csproj -c Release`（按项目替换路径） |
| 全量测试（串行） | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1` |
| 英文界面扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` |
| 黄金截图比对 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check docs/screenshots` |
| 黄金截图生成（若 UI 可见变化） | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- TestResults/golden-<tag>`，人工查看后再更新基线 |
| 依赖漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive` |
| AOT 冒烟 | `dotnet publish tests/WinTask.AotSmoke/WinTask.AotSmoke.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-smoke` 并运行 `artifacts/aot-smoke/WinTask.AotSmoke.exe` |
| 桌面 AOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64` |
| 性能冒烟 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/<wave>.json` |

**基线记录**：每个 Wave 开始前与结束后各记录一次：冷/热启动、切页、1000 行滚动、排序、选中/键盘、UI tick、空闲 CPU、工作集（启动 3 s 探针/空闲/隐藏）、私有字节、句柄与线程数；同机同配置取 P95，与基线/目标对照（目标值见 `docs/wintask-test-performance-plan.md`）。

---

## 1. Wave 1：语义核心与度量底座（10 项 OPT）

**目标**：完成窗口、包身份、大类判定与组级聚合/状态；建立规则库、测试矩阵、基线与资源/签名治理。退出条件：全部任务 `[x]`、语义测试与实机抽样通过、全量门禁无回退、工作集基线已记录。

### T1-00 规格、ADR、规则库骨架与基线冻结

- [ ] 状态：待办
- 对应：OPT-Q01、OPT-Q04、OPT-Q02（Wave 1 范围）；支撑 OPT-P01/P02/P03/P06/E04/E06
- 规模：S；依赖：无
- 改动位置：`docs/wintask-metrics-spec.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-security-ipc-design.md`（如涉及）、`docs/adr/`（新增/修订）、新建 `docs/wintask-process-semantics-rules.md`、`docs/README.md`
- 步骤：
  1. 记录 Wave 1 基线：完整 CI 门禁状态、性能冒烟 JSON、启动工作集/私有字节/句柄/线程数，并记入当前版本验证记录。
  2. 写 ADR：① 窗口判定与 UWP/包身份聚合（含公开 API、回退、旧模式兼容）；② 大类判定链与默认切换；③ 组级聚合/状态定义。
  3. 在 `docs/wintask-metrics-spec.md` 补/改：窗口帧与 AUMID 归属、单应用包/多应用包分组键、大类判定顺序、组级状态/GPU 引擎/电源重算、N/A 规则；UI/UX 规格补可见文案与展开/分区行为（如有变化）。
  4. 新建规则库文档：`规则 ID → 依据（公开文档/系统接口/自研实测）→ 规格/ADR 章节 → 预期实现 → 对应测试` 空表/骨架，先录入 Wave 1 规则；不含外部未授权符号数据。
- 验收：文档索引/链接守卫通过；每条 Wave 1 规则有对应测试条目（可为待实现，但测试名/位置已确定）；ADR 评审通过；基线记录可复核。
- 退出/回滚：规则未确认前不进入 T1-01 的默认切换；文档变更单独提交。

### T1-01 严格可见窗口判定与窗口状态模型

- [ ] 状态：待办
- 对应：OPT-P01；规模：M；依赖：T1-00
- 改动位置：`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.Windows/Interop/NativeMethods*.cs`、`InteropStructs.cs`、`src/WinTask.Windows/NativeProcessSnapshotSource.cs`、`src/WinTask.Domain/RawSamples.cs`、`src/WinTask.Domain/ProcessModels.cs`（如新增字段）、`src/WinTask.Engine/ProcessMetricsTracker.cs`、相关测试
- 步骤：
  1. 把窗口信息采集从 `「HasVisibleWindow/hung PID 集合」` 升级为窗口扫描结果：按方案 §2.1 实现可见、无可见 owner、无 `WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`、ghost 处理、DWM cloaked、非空矩形/非空标题、PID 非 0、桌面/托盘/IME 类排除、窗口 band（含缺失回退）、`ApplicationFrameWindow` 下钻子 CoreWindow PID、脱离 CoreWindow 的 AUMID/标题回退；保留 `HasVisibleWindow` 兼容语义供现有代码消费。
  2. 新增原生声明仅放 `Interop/` 并使用 `LibraryImport`；动态解析接口失败时使用安全默认（band 默认桌面带）不崩溃。
  3. `RawProcessSample`/`ProcessMetadata` 新字段使用可选参数/默认值保持现有调用兼容；窗口枚举只在快照采集侧发生一次。
  4. 测试：将判定逻辑拆成纯函数并对每条过滤/归属规则写单测（窗口属性/类别/band/宿主下钻/脱离回退/空标题等合成输入或模拟枚举输入）；集成测试在真机对 UWP/托盘/工具窗/宿主进程抽样。
- 验收：所有窗口规则单测通过；真机 Win10 19045 与 Win11 23H2+ 应用/后台分区、UWP 窗口归属无未解释差异；600 进程合成快照采集 P95 ≤10 ms 不回退；无新增句柄泄漏。
- 退出/回滚：窗口枚举耗时或差异无法解释时保留旧 `IsWindowVisible` 语义在内部开关后并回退默认切换；移动平台 API 不可用时使用默认值并记录原因。

### T1-02 包身份采集、Manifest 解析与缓存

- [ ] 状态：待办
- 对应：OPT-P02（身份与元数据部分）；规模：M；依赖：T1-00
- 改动位置：`src/WinTask.Windows/Interop/NativeMethods*.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`WindowsNative.cs`、新/扩展包身份解析器、`src/WinTask.Domain/RawSamples.cs`/`ProcessModels.cs`（`PackageFullName`、`Aumid`、`IsImmersive`、`IsImmersiveBroker` 等字段）、`src/WinTask.Engine/ProcessMetadataService.cs`（缓存上限/清理）、测试
- 步骤：
  1. 通过公开 API 采集 `GetPackageFullName`、`GetApplicationUserModelId`、`IsImmersiveProcess`；如需区分沉浸代理，先评估公开替代，使用非公开 UI 上下文接口须按 ADR 并保留公开回退。
  2. 实现 `PackageFamilyName` 推导与 `AppxManifest.xml` 可见应用数解析（限长、限节点、支持 UTF-8 BOM/注释/`AppListEntry="none"`）；解析结果按包缓存。
  3. 包身份解析走元数据解析/有界预取（沿用 `ProcessMetadataService` 的容量、重试、过期与 `ProcessKey` 键），不进入每拍主采样路径。
  4. 测试：`PackageFullName→PFN`、manifest 可见应用数（0/1/多应用/异常/注释/BOM）、无包/权限拒绝/受保护进程回退、缓存上限与淘汰。
- 验收：新增单测全过；包身份读取失败时正常回退且不抛异常；快照 600 进程 P95 ≤10 ms 与元数据预取上限不回退；无句柄泄漏。
- 退出/回滚：manifest/API 在目标机不可读时保持 exe 名回退（不显示假名）；未知字段保持 `—`/空，不伪造。

### T1-03 分类链、打包聚合与分组键落地

- [ ] 状态：待办
- 对应：OPT-P02（聚合部分）、OPT-P03；规模：L；依赖：T1-01、T1-02
- 改动位置：`src/WinTask.Domain/ProcessModels.cs`（类别枚举/视图字段）、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.Windows/WindowsServiceStore.cs` 或 `Interop/NativeMethods.Management.cs`（共享服务 PID/SCM 辅助，按需）、`src/WinTask.Engine/ProcessMetadataService.cs`（若需缓存关键进程判定）、测试 `ProcessGroupingTests.cs` / `ProcessViewLogicTests.cs` / `DomainTests.cs`
- 步骤：
  1. 建立进程级类别（`App/Background/Windows`）与判定链（方案 §2.3）：explorer 特例、自身、窗口帧、PickerHost、Sidebar、关键进程（14 项路径/名称回退、`ProcessBreakOnTermination`、SCM/共享服务 PID，按可行性在元数据侧缓存）、后台宿主、AUMID 窗口计数、其余 Background；组类别取成员最小值。
  2. 打包聚合：`pfn:`（单应用包）/`aumid:`（多应用包）键；包根选择顺序（非辅助宿主 > 有可见窗口 > 更早创建时间 > 更小 PID）；打包进程只挂包根；`notepad.exe` 排除；AUMID 窗口计数来自 T1-01 窗口结果。
  3. 保留 `ExecutableName` 与 `Unified` 旧行为；`IsWindowsProcess` 旧路径保留为兼容分支或删除前确认无调用；组认证/图标/归属原因随新类别与分组键更新；不要破坏现有 `MainWindow/GroupRoot/SameExecutable/ChildProcess` 语义。
  4. 测试：逐条规则矩阵（含优先级）、打包单/多应用/manifest 缺失/辅助宿主/Notepad 排除、组类别最小值、旧 `ExecutableName` 与 `Unified` 回归、输入顺序无关、`ProcessBreakOnTermination` 权限失败回退。
- 验收：全部新/旧分组测试通过；Win10 19045 / Win11 23H2+ 抽样对照（explorer、svchost、UWP、cmd/powershell、关键进程）差异可逐条归因；默认与旧模式切换可用；无性能回退。
- 退出/回滚：若 `ProcessBreakOnTermination`/SCM 辅助在目标机不可稳定获取，ADR 明确降级规则并仅保留可验证子集；默认语义切换失败可回退旧 `IsWindowsProcess` 分支（设置或构建开关）。

### T1-04 组级状态、GPU 引擎与电源重算

- [ ] 状态：待办
- 对应：OPT-P06（缩窄后）；规模：M；依赖：T1-03
- 改动位置：`src/WinTask.Engine/ProcessViewLogic.cs`（`AggregateTree`/`PickStatusRow`、组视图字段/汇总）、`src/WinTask.Domain/ProcessModels.cs`、必要时 `src/WinTask.UI/ProcessTablePainter.cs`/`ProcessPage.cs`（状态图标/列显示与无障碍文案）、测试 `ProcessGroupingTests.cs`、Headless
- 步骤：
  1. 保留现有 nullable 求和、全 32 位标记、分区头汇总与折叠；补组状态聚合：任一成员无响应、任一成员效率模式、非沉浸代理成员全员挂起、状态优先级（无响应→效率→挂起）。
  2. 组 `GPU engine` 取有效成员最高 GPU% 成员的引擎；组电源按组聚合值重新估算档位；趋势取电源评分最高成员的趋势（规则与阈值写入指标规格）。
  3. 核对成员计数 `(N)`（成员数 > 1 或单进程应用多窗口）；不修改分区头已有汇总测试。
  4. 测试：N/A 求和（全缺失保持 N/A）、状态聚合与优先级、GPU 引擎、电源重算/趋势、分区头汇总/折叠回归；UI 可见变化补 Headless/截图与 ARIA 文本。
- 验收：新测试 + 既有 `ProcessGroupingTests` 分区头测试全部通过；组行状态/引擎/电源在合成快照上可断言；性能不回退。
- 退出/回滚：若新组状态图标影响现有视觉基线且未获批准，先以数据层实现 + 默认 UI 样式保持原样，另行安排界面任务；不得破坏组键与折叠状态。

### T1-05 签名目录兜底核查与异步校验（条件实现）

- [ ] 状态：待办
- 对应：OPT-E04；规模：S–M（依探测结果）；依赖：T1-00
- 改动位置：`src/WinTask.Windows/WindowsSignatureService.cs`、`src/WinTask.Windows/Interop/NativeMethods.cs`、测试 `WindowsSecurityAndUpdateTests.cs` / `ProcessIconTests.cs`、新增样本测试
- 步骤：
  1. 先写探测测试：对系统目录中已知目录签名文件（如 System32/WinSxS 下无内嵌签名的系统 DLL）比较现有 `WindowsSignatureService` 结果与独立的 `CryptCATAdmin` 哈希/目录校验；记录结论。
  2. 若现有 `WinVerifyTrust` 已覆盖目录签名：本任务仅补样本回归与缓存/异步行为测试，注明“无需新增实现”。
  3. 若未覆盖：在 `Interop` 增加 `CryptCATAdminAcquireContext2/ReleaseContext/CalcHashFromFileHandle2/EnumCatalogFromHash` 等 `LibraryImport`；先做 PE 安全目录头预检，再做内嵌 Authenticode 与 Catalog 兜底；单个低优先级后台工作线程、结果缓存（上限 4096，超限淘汰/清空）、等待中状态 `Unknown`、空闲关闭 Catalog 上下文；异常归 `Unknown`。
- 验收：四类样本（有效内嵌/篡改/未签名/仅 Catalog 签名）结果正确；缓存上限与淘汰测试；线程/上下文可释放；不阻塞 UI 与采样；`WinVerifyTrust` 已有覆盖时仅保留测试证据。
- 退出/回滚：Catalog 校验在目标机不可用或样本结果不一致时保持现有 `WinVerifyTrust` 结果并记录，不把文件标为签名有效。

### T1-06 有界缓存、缓冲回收与空闲工作集治理

- [ ] 状态：待办
- 对应：OPT-E03、OPT-E06；规模：M；依赖：T1-00
- 改动位置：`src/WinTask.Engine/ProcessMetadataService.cs`（容量/清理）、`src/WinTask.Windows/WindowsPlatformServices.cs` 与各源缓存（按实测构成）、`src/WinTask.Windows/Interop/NativeMethods.cs`（如需 `HeapCompact`/`SetProcessWorkingSetSizeEx`）、`src/WinTask.Desktop` 或窗口生命周期服务（最小化/隐藏事件）、`src/WinTask.UI/AppModel*.cs`（如页面缓存/快照生命周期），测试与性能探针
- 步骤：
  1. 先分解工作集构成：记录启动 3 s、空闲、隐藏/托盘后的工作集/私有字节/托管堆/句柄/线程；识别主要占用（预取缓存、图标/元数据缓存、历史帧、UI 常驻等），记录在验证记录；不得凭猜测设置上限。
  2. 为无界/过大缓存加容量、TTL 与淘汰/清理；缓冲区峰值后回收容量（阈值参考实现并实测）；所有上限有可观测计数与测试。
  3. 仅在最小化/隐藏托盘且持续空闲（去抖，例如 ≥30 s、最小间隔数分钟）时执行一次自身工作集修剪（`HeapCompact` + `SetProcessWorkingSetSizeEx` 等价实现）；不在前台/采样中/悬停交互时执行。
  4. 测试：缓存上限/清理单测；修剪节流与触发条件测试（时钟注入）；工作集/私有字节/空闲 CPU 前后对比；滚动/切页/采样性能不回退。
- 验收：启动/空闲工作集不劣化且记录改善（或若修剪无收益则撤销修剪只保留有界缓存并记录）；空闲 CPU ≤0.2% 单核不回退；无缺页抖动或交互延迟回退。
- 退出/回滚：修剪后出现延迟劣化/工作集反弹立即撤销修剪，仅保留有界缓存；仍不达标则如实记录构成作为后续项。

### T1-07 Wave 1 收口：规则库、测试映射与门禁验证

- [ ] 状态：待办
- 对应：OPT-Q01、OPT-Q02（Wave 1）、OPT-Q04；规模：S；依赖：T1-01 至 T1-06
- 改动位置：`docs/wintask-process-semantics-rules.md`、`docs/README.md`、`docs/wintask-metrics-spec.md`/ADR 定稿、对应版本 `docs/wintask-<version>-verification.md`、测试文件与黄金截图（仅可见 UI 变化时）
- 步骤：
  1. 将 Wave 1 实现后的规则 ID、实现函数/类型、测试名、ADR/规格章节填入规则库；确认每条规则至少一个自动测试；删除废弃/未落地的规则项。
  2. 执行 §0.2 全部门禁命令与性能/工作集对比；若 UI 有变化，重建黄金截图、人工查看并更新基线；跑英文扫描。
  3. 在验证记录写清：环境、命令、结果、实测数据、未验证项、剩余风险；标记 Wave 1 各任务 `[x]`。
- 验收：规则库与测试映射完整、全量测试通过、格式/英文扫描/漏洞审计通过、AOT 冒烟/发布通过、性能/工作集基线记录完整；无未解释语义差异。

---

## 2. Wave 2：工程底座与两个核心数据源（6 项 OPT）

**目标**：在 Wave 1 验收通过后，补齐首拍/节流/句柄/度量底座，并落地两个最有把握的数据源（D3DKMT GPU/NPU 与 ETW 文件/DNS）。退出条件：每源真实值与降级路径通过、PDH 回退可用、门禁不回退。

### T2-01 采集底座：首拍分层、节流、句柄复用与度量

- [ ] 状态：待办
- 对应：OPT-E01、OPT-E02、OPT-E05、OPT-E07（前置部分）；规模：M；依赖：Wave 1 收口
- 改动位置：`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.Windows/WindowsPlatformServices.cs`、`src/WinTask.Windows/` 各数据源基类/辅助（TTL/变更检测/句柄复用）、`src/WinTask.Domain/Ports.cs`（如需源预算/就绪字段）、`tests/WinTask.Performance/Program.cs`（探针）与单测
- 步骤：
  1. 复核并记录新数据源接入前的首拍/稳态采样/空闲 CPU/工作集基线；确认 `SamplingCoordinator` 现有源预算/超时/健康机制可直接复用，不新起无界线程。
  2. 按需实现/完善：首拍只读核心源、慢硬件源后台发现并唤醒后续拍（避免阻塞首帧）；源级 TTL（如服务 2–5 s、蓝牙/慢变 30 s–按需）、设备集合变化检测、静态设备句柄缓存；每拍集中开关句柄（按 `known_pids`）；提供可注入 `TimeProvider` 以便测试 TTL/节流。
  3. 为性能门禁补充新源度量位：首拍耗时、稳态采样耗时、空闲 CPU、工作集/句柄/线程；在性能冒烟中输出。
- 验收：新增 TTL/节流/首拍/句柄复用测试；合成负载下采样预算与空闲 CPU 达标；无界线程/句柄泄漏检查通过；性能探针输出新增指标且基线可对比。
- 退出/回滚：如某源接入导致首拍/空闲门禁回退，将该源默认关闭或延后，不修改门禁阈值；不进入 T2-02。

### T2-02 D3DKMT 纯 WDDM 每进程 GPU/NPU 采集

- [ ] 状态：待办
- 对应：OPT-D01；规模：L；依赖：T2-01、T1-00（GPU ADR）
- 改动位置：`src/WinTask.Windows/Interop/NativeMethods.cs`、`InteropStructs.cs`、`src/WinTask.Windows/GpuPerfProbe.cs` 或新 `WddmGpuSource` 实现 `IGpuSource`、`src/WinTask.Windows/WindowsPlatformServices.cs`（源选择/回退）、`src/WinTask.Engine/ProcessMetricsTracker.cs`（映射 GPU 样本）、`src/WinTask.Domain/HardwareModels.cs`/指标规格（数值定义）、测试 `PdhGpuSourceParserTests.cs`（或新解析测试）、`WindowsAdapterIntegrationTests.cs`
- 步骤：
  1. 先写 ADR：D3DKMT 统计字段/单位、支持范围、PDH 回退条件、NPU 识别（`ComputeOnly` 且不支持渲染）、逐进程/适配器口径；同步 `docs/wintask-metrics-spec.md`。
  2. PoC：在目标机 Win10 19045 / Win11 23H2+ 探测 `D3DKMTEnumAdapters3/2`、`D3DKMTOpenAdapterFromLuid`、`D3DKMTQueryAdapterInfo`、`D3DKMTQueryStatistics`（ADAPTER/NODE/SEGMENT/PROCESS/PROCESS_NODE/PROCESS_SEGMENT）可用性、字段范围与异常；记录结果。
  3. 正式实现：固定布局 blittable 结构体 + `LibraryImport`；LUID 句柄缓存；每拍仅对 `known_pids` 打开一次进程句柄并集中关闭；由节点运行时间差计算每进程引擎利用率、段提交字节计算专用/共享显存；适配器引擎名规范化与顺序稳定；识别 NPU 使用 `NPU n` 前缀。
  4. 回退：D3DKMT 任一关键调用失败/字段异常时源健康记录原因并回退 PDH；同一时刻只启用一个源；通过内部配置/注入允许测试强制回退路径。
  5. 测试：结构解码/单位换算/边界（零、负差、溢出、异常段数）纯函数单测；真机集成探测与对照；句柄/资源释放；GPU 页性能与工作集对比。
- 验收：目标机上与 PDH/原生任务管理器引擎名、利用率、专用/共享显存抽样可解释；PDH 回退可用且不显示假 0；新增源预算/空闲门禁不回退；AOT 发布通过。
- 退出/回滚：按方案 §10.10，若目标机数据不可用/不稳定或差异无法解释 → 保持 PDH 默认，D01 降级/延后并记录；不伪造统计值。

### T2-03 ETW 每进程磁盘 I/O 与 DNS 事件

- [ ] 状态：待办
- 对应：OPT-D02；规模：L；依赖：T2-01、T1-00（ETW ADR/安全评审）
- 改动位置：`src/WinTask.Windows/Interop/NativeMethods.cs`（如需 ETW/Tdh 声明扩展）、新 `EtwFileDnsSource`（实现端口）或扩展 ETW 源框架、`src/WinTask.Windows/WindowsPlatformServices.cs`、`src/WinTask.Domain/Ports.cs`/`RawSamples.cs`、`src/WinTask.Engine/SamplingCoordinator.cs`（按需掩码/源注册）、`docs/wintask-metrics-spec.md`、测试 `PdhGpuSourceParserTests.cs` 同级新增解析测试与 `WindowsAdapterIntegrationTests.cs`
- 步骤：
  1. 先写 ADR/安全评审：现代 manifest provider（Kernel-File、DNS Client）独立实时会话、命名规则、管理员权限要求与降级、采集字段（按 PID 磁盘读/写字节与操作数、DNS 查询名/类型/结果/状态）；明确不采集文件名/参数之外的敏感信息、日志脱敏。
  2. 实现事件缓冲解析纯函数（长度校验、Provider/Opcode/字段偏移、IPv4/IPv6 DNS 事件、PID 过滤）并以合成字节缓冲单测；异常记录/字段截断有界不越界。
  3. 实现会话生命周期：仅在相关页面/列/掩码启用时订阅；聚合表/事件队列上限与丢旧计数；停止时先停会话再等消费线程退出；无管理员权限时返回结构化不可用（`—` + 源健康提示），不展示 0。
  4. 测试：合成事件解析、上限/丢弃、权限不足降级、会话停止无残留、长时运行内存平稳；真机集成验证事件到达；空闲与非启用场景 CPU/工作集门禁不回退。
- 验收：每进程磁盘 I/O 与 DNS 数据真实可用；缺管理员时 N/A 与原因正确；新增源预算/门禁不回退；关闭后无残留会话/线程/句柄。
- 退出/回滚：若目标机会话冲突/不稳定/开销超预算，按方案停止条件仅保留显式管理员启用或延后，不以轮询替代。

### T2-04 Wave 2 收口与验收

- [ ] 状态：待办
- 对应：OPT-E07、OPT-Q02/Q04（新增源测试与基线）；规模：S；依赖：T2-01、T2-02、T2-03
- 步骤：
  1. 运行 §0.2 全部门禁（格式、串行全量测试、英文扫描、黄金截图如 UI 变化、漏洞审计、AOT 冒烟/发布、性能冒烟）。
  2. 对比 Wave 1 基线：首拍/稳态采样、空闲 CPU、工作集/私有字节/句柄/线程、热/冷启动与 UI 门禁；记录差值并判断是否满足“不回退”且记录改善/风险。
  3. 更新规则库、指标规格、验证记录；标记 Wave 2 任务状态并决定是否进入 Wave 3。
- 验收：全部门禁通过；基线对比完整；D01/D02 的回退/降级路径有测试；未满足则未完成任务不得标 `[x]`。

---

## 3. Wave 3：按需可选扩展（14 项 OPT，逐项独立验收）

**通用准入门槛**：每项启动前必须：① 有独立 ADR 或规格更新（涉及数据源/权限/UI/设置）；② 有默认关闭或按需触发策略；③ 有可验证的降级路径；④ 有独立测试与验收样本。未通过任一条件不得合入。

### T3-01 服务宿主友好组标题与多服务计数（OPT-P04，P2，S）

- [ ] 状态：待办；依赖：T1-03
- 改动/步骤：在服务组标题解析中实现 `-k <GroupName>` → 33 项友好服务组名映射（本地化资源，缺项回退原组名）；多服务追加 `(服务数)`；非 svchost 单进程多服务同样计数；命令行不可用回退首服务显示名/服务名。测试：`-k` 解析、表项命中、回退、多服务计数；不改变组键/折叠/排序。
- 验收：测试通过、无硬编码未翻译文本（英文扫描通过）；无性能回退。退出：映射来源仅为公开文档/自研实测，不可靠时退回显示原始组名。

### T3-02 窗口与服务子行展开、子进程角色名（OPT-P05，P2，M）

- [ ] 状态：待办；依赖：T1-01、T1-02、T1-03
- 改动/步骤：`ProcessViewLogic` 生成窗口子行（单进程 App 多可见窗口，窗口图标/无响应状态）与服务子行（单进程托管运行中服务，按显示名升序）；子进程角色名沿用 `ApplicationName/DisplayName` 与命令行角色（GPU Process/Renderer/Utility/Crashpad），WorkUnit 等未公开计数器非必需；UI 虚拟化展开/折叠、ARIA、详情/复制；测试：展开/折叠/子行数量/键盘与无障碍/1000 行滚动性能。
- 验收：Headless/Engine 测试与黄金截图通过；滚动/切页性能不回退；子行不可执行非法进程操作。退出：复杂子行若显著影响性能或无障碍未通过，可拆为仅服务子行/仅窗口子行分批。

### T3-03 特殊进程、DPC/ISR 伪进程与总量守恒（OPT-P07，P2，M）

- [ ] 状态：待办；依赖：T1-03、T1-04
- 改动/步骤：`GetProcessorSystemCycleTime` 声明与 DPC/ISR 周期差；`Memory Compression` 从列表跳过但周期计入总量；`System Interrupts`（PID 1）与 `Temporary Process` 占位；PID 0/4 显示规则；伪进程禁止操作、CLI/MCP 明确标记/排除；更新指标规格中伪进程定义；测试：周期差计算、总量守恒、操作拦截、CLI/MCP 输出。
- 验收：单测/集成通过；整机 CPU 总量守恒；不破坏排序/分组/操作。退出：`GetProcessorSystemCycleTime` 不可用时该伪进程仅显示 `—` 或隐藏（不伪造 0）。

### T3-04 搜索语义与匹配字段扩展（OPT-P08，P2，M）

- [ ] 状态：待办；依赖：T1-03、T3-02（窗口标题可用时）
- 改动/步骤：分组视图默认任一成员命中保留整组并展示所有成员；若保留“仅匹配成员”作为设置则显式开关并自动展开；匹配字段补窗口标题、角色名等；组名/根/主进程命中规则一致；更新 UI 规格、搜索提示/无障碍与测试（整组保留、成员裁剪、窗口标题、无结果、折叠不丢失）。
- 验收：搜索/折叠测试与 Headless 通过；性能与现有过滤门禁一致。退出：若全组保留与现有用户预期冲突，默认保持现状并通过设置提供新语义，记录决策与默认值。

### T3-05 单进程实时监控页（OPT-D03，P2，L）

- [ ] 状态：待办；依赖：T2-03（ETW 文件/DNS）、T1-01、T3-02（可选）
- 改动/步骤：新增进程监控页（性能曲线 5 类、文件 I/O 聚合/事件流、线程/模块、网络/DNS 流）；按当前分区设置 ETW 掩码，非活跃分区不订阅；暂停/继续/清空；管理员不可用提示；进程退出/切页销毁；上限与资源回收；Headless/集成测试、内存与句柄长稳、性能门禁。
- 验收：分区切换掩码测试通过；10 分钟停留内存不增长；不启用时零额外开销。退出：若成本超预算，优先只上线文件 I/O 与 DNS 两个分区或延后整体功能。

### T3-06 SRUM 应用历史（OPT-D04，P2，M/L）

- [ ] 状态：待办；依赖：T1-00（独立 ADR 与安全评审）
- 改动/步骤：`NativeLibrary.TryLoad("srumapi.dll")`+`GetExport`；记录解析限长/限数/时间窗；CPU 周期换算；AppxManifest/已安装包显示名与图标；默认 30 天与重置时间；删除使用历史（经确认/提权如需要）；不可用时整页 N/A + 原因；隐私声明与日志脱敏；测试：导出缺失/记录异常/空数据/时间窗/重置；集成用真机样本。
- 验收：降级路径与数据校验测试通过；本地零上报；首查不阻塞 UI。退出：目标机 `srumapi` 不可用或字段无法稳定解析 → 不发布该页或仅保留只读实验开关，记录原因。

### T3-07 Energy Meter Interface 功耗（OPT-D05，P2，M）

- [ ] 状态：待办；依赖：T1-00（修改指标规格“实测瓦数”条款 + ADR）
- 改动/步骤：SetupAPI 枚举 `GUID_DEVINTERFACE_EMI` + `IOCTL_EMI_*`；V2 版本与通道数/元数据上限校验；两拍能量/时间差分；识别 CPU 封装/核显通道；仅硬件/性能详情显示，不出每进程瓦数；无设备/非 AC/无增量 N/A；测试：通道解析、差分、边界。
- 验收：支持机型对照/不支持 N/A；无新权限依赖；功耗相关规格/ADR 更新。退出：目标机型不支持或需额外权限时保持功能关闭并记录。

### T3-08 蓝牙状态、设备与电量（OPT-D06，P2，M）

- [ ] 状态：待办；依赖：T1-00（设备/移除安全评审）
- 改动/步骤：`bthprops.cpl` 经典枚举 + SetupAPI PnP（电量/地址/BLE-only 合并）；4 s 轮询；状态/设备列表/电量 N/A；复制 MAC/设备名；移除设备仅确认+权限允许，不自动重试；测试：无适配器、无电量、权限不足、轮询节拍。
- 验收：降级/权限测试通过；空闲 CPU 与工作集门禁不回退；移除设备二次确认与权限校验。退出：设备移除权限无法验证或安全评审不通过 → 只做只读展示，不下发移除。

### T3-09 Wi‑Fi 当前连接与电池/磁盘字段补全（OPT-D07，P2，S/M）

- [ ] 状态：待办；依赖：T1-00
- 改动/步骤：先盘点现有字段避免重复；`WlanOpenHandle/EnumInterfaces/QueryInterface` 读 SSID/信号/PHY/速率并按 LUID/接口关联；电池 EC 扩展（循环次数/设计容量/满充容量/剩余时间/健康度）按慢 TTL（≥30 s 或状态变化）；核对并补磁盘 SMART/NVMe 健康字段缺口；测试：字段映射、缺失/权限 N/A、节流。
- 验收：字段与 Windows 原生/设置对照；轮询节拍不抬升空闲开销；无重复实现。退出：若某字段系统已提供则不重复开发，仅补测试。

### T3-10 启动项来源扩展（OPT-D08，P2，M）

- [ ] 状态：待办；依赖：T1-00（只读/可操作边界评审）
- 改动/步骤：在现有 `WindowsStartupStore` 之外新增扩展来源扫描：RunOnce（HKCU/HKLM 32/64）、策略 Run、自动服务、引导驱动、Winlogon（Shell/Userinit/Notify）、IFEO Debugger、`AppInit_DLLs`、`BootExecute`；独立“高级启动项”视图/筛选；可操作项复用启动项开关机制（注册表/StartupApproved/任务/服务启动类型需管理员经 Helper），系统级键仅展示/复制不可改；测试：各来源解析、权限标记、只读/可写区分、5 s 节流/脏刷新。
- 验收：测试通过；不破坏标准启动页与启动影响评估；无越权写入。退出：涉及无法验证的修改机制时仅提供只读展示。

### T3-11 系统内存列表清理（OPT-D09，P2，M）

- [ ] 状态：待办；依赖：T1-00（安全评审 + Helper 白名单设计）
- 改动/步骤：内存详情提供二次确认清理动作；扩展 UAC Helper 白名单/校验与 `NtSetSystemInformation(SystemMemoryListInformation)`；`SeProfileSingleProcessPrivilege`；前后 `GlobalMemoryStatusEx` 差值；固定动作枚举（清 Standby/低优先 Standby/Modified/Empty Working Sets/组合）；失败结构化返回不重试；测试：权限不足/命令构造/前后差值/取消。
- 验收：确认/提权/白名单与错误映射测试通过；无自动执行路径。退出：安全评审不通过或目标机不可用则该功能不上线。

### T3-12 电源计划与电源模式切换（OPT-D10，P2，S/M）

- [ ] 状态：待办；依赖：T1-00
- 改动/步骤：`PowerEnumerate/PowerReadFriendlyName/PowerGetActiveScheme/PowerSetActiveScheme`；Win11 单方案时动态解析 overlay API，不可用只显示当前方案不伪造切换；入口放电池/电源区域（及可选托盘）；权限不足走 Helper 或明确失败；测试：列表/激活态/切换回读/overlay 缺失降级。
- 验收：权限/降级测试通过；不弹无权限静默失败；UI 规格/无障碍更新。退出：overlay API 不可用仅支持公开电源方案。

### T3-13 更新自动化档位与失败/取消细化（OPT-U01，P2，S）

- [ ] 状态：待办；依赖：T2-04（基线稳定）
- 改动/步骤：复用现有标题栏版本胶囊下载/重启更新/更新器替换与 `UpdateVerifier` 校验/回滚；在 `UpdateSettings` 增加行为档位（仅通知/自动下载/自动更新，默认仅通知）与归一化/迁移；自动档仅在用户明确选择后生效且重启前确认；补取消/失败重试/发布说明展示；测试：档位默认/非法值/切换、失败/取消/校验失败回滚、忽略版本交互。
- 验收：设置往返/迁移测试、更新流程测试通过；校验链（官方摘要+SHA-256+Authenticode+回滚）不变、无额外遥测。退出：如自动档的交互/边界不明确则只上线“仅通知+手动”并保留字段默认值。

### T3-14 低风险设置项增量（OPT-U03，P2，M）

- [ ] 状态：待办；依赖：T1-00（UI 规格）
- 改动/步骤：逐项实现并配测试：字节单位制（1024 KB/MB、IEC、SI，统一影响 `MetricFormatter`/导出/历史格式化并更新指标规格）；导航页可见性（至少保留一页，状态持久化、隐藏页仍可命令面板直达/给出提示）；托盘指标模式（CPU/内存/磁盘/网络/GPU/静态，沿用托盘渲染与无障碍文本）；每资源图表自定义颜色（限色板/合法性/对比度校验，浅/深/高对比测试）。`Normalize()` + 默认值保持旧行为；设置往返/非法值/迁移/Headless/英文扫描。
- 验收：设置与格式化测试通过；所有设置默认不改变现有外观与性能；无障碍与对比度验收。退出：与 AwAUI 主题体系冲突的项（字体族/字号/菜单缩放）不纳入本任务，保持仅 P3 候选。

---

## 4. Wave 4：当前周期明确放弃（6 项 OPT + 未编号候选）

**状态：不启动（Won't for current cycle）**。不阻塞 Wave 1–3，不投入实现；仅在满足“恢复条件”后单独立项。

| 任务 | 对应 OPT | 暂不实施内容 | 恢复/重新立项条件 |
|---|---|---|---|
| T4-01 | OPT-P09（P3） | 组标题的窗口续行显示名/开始菜单名来源 | Wave 3 完成后有明确标题误判用户反馈，且完成 COM 缓冲区/缓存/后台化设计评审 |
| T4-02 | OPT-P10（P3） | 重启进程、文件属性、`RunMRU` 同步 | 有明确用户需求且完成保护进程/命令行参数保留/权限确认设计 |
| T4-03 | OPT-D11（P3） | WSL 2 进程监控（AF_HYPERV + 跨系统 agent） | 单独立项：跨系统 agent 部署/清理/权限/安全设计通过评审，且有明确性能/诊断收益 |
| T4-04 | OPT-U02（P3） | 更新代理与镜像传输 | 受限网络成为实际需求；保持官方校验来源、SHA-256 与 Authenticode 不降级，完成安全评审 |
| T4-05 | OPT-U04（P3） | 文件占用 Explorer 右键集成 | 需求明确；仅 HKCU 可撤销、单实例转发与卸载清理方案通过评审 |
| T4-06 | OPT-Q03（P3） | 按页拆分的多语言资源结构与字体/菜单缩放候选 | 确定扩展语言/外观需求；完成设计体系与迁移兼容评审 |
| T4-07 | 未编号候选 | 字体族/字号/字重、菜单缩放等外观项 | 与 AwAUI 主题体系/无障碍/设计 token 兼容性评审通过；单独立项 |

---

## 5. 建议启动顺序与并行边界

1. **立即启动（串行起点）**：`T1-00` →（可并行）`T1-01` 与 `T1-02`（互不依赖，改动文件区域不同：窗口采集 vs 元数据解析，但共享 Interop 声明需协调）→ `T1-03`（依赖两者）→ `T1-04`/`T1-05`/`T1-06`（可并行，但须协调 `ProcessViewLogic`/Interop/验证记录）→ `T1-07`。
2. **Wave 1 全部门禁通过后再启动 Wave 2**：`T2-01` →（可并行）`T2-02` 与 `T2-03`（不同文件域，共享性能探针/验证记录需协调）→ `T2-04`。
3. **Wave 3 每项独立评审/ADR/开关**，先做低风险依赖项（T3-01/T3-13/T3-14），再按容量选择数据源类（T3-05 依赖 T2-03）；同一时间只允许一个任务修改同一核心文件（`ProcessViewLogic`/`ProcessMetricsTracker`/`Settings`/`SamplingCoordinator`/Interop 声明）。

**任务状态总览（供跟踪）**：

- [ ] Wave 1（T1-00 ~ T1-07）
- [ ] Wave 2（T2-01 ~ T2-04）
- [ ] Wave 3（T3-01 ~ T3-14）
- [x] Wave 4 当前周期放弃清单已确认（不实施；恢复需单独立项）

---

## 6. 待确认事项（启动前）

1. 是否确认 Wave 1 → Wave 2 推荐范围与 Wave 4 放弃清单（见方案 §11.3）。
2. 是否接受新语义默认 + 保留 `ExecutableName`/`Unified` 旧模式兼容。
3. T1-05（签名 Catalog）按探测结果决定是否实现；若已覆盖则只做测试。
4. 工作集治理以先测量/不劣化为约束，不将 80 MB 达标作为方案前置承诺。
5. 安全边界保持：默认标准权限 + 按次 UAC Helper、MCP 只读、零遥测；任何新增权限动作单独评审。
