# WinTask 优化方案可执行任务清单（历史归档）

**仅包含审计后保留的 2 项优化；已实现与不合理项不再立项（依据见 [综合优化方案 v4.0](wintask-optimization-plan.md)）。本文件为历史归档，最新任务见综合优化方案 §4～§7。**

| 项目 | 内容 |
|---|---|
| 文档版本 | v2.0（2026-12-26，按审计结果重写：原 26 个任务中去除已实现/不合理项，仅保留 2 项优化对应任务） |
| 对应方案 | [wintask-optimization-plan.md](wintask-optimization-plan.md) v2.0（审计后保留计划） |
| 保留项 | ① UWP / 打包应用窗口归属与身份聚合；② Windows Catalog 签名校验补齐 |
| 状态图例 | `- [ ]` 待办　`- [~]` 进行中　`- [x]` 已完成（附证据）　`- [!]` 阻断（写明原因与解除条件） |
| 完成定义 | 代码 + 自动测试 + 规格/ADR 更新 + 验证记录 + 同机基线对比齐全；缺一不得标记完成 |
| 原则 | 不删测试、不弱化断言、不跳过、不压制警告；不新增运行时依赖；新增原生声明仅在 `src/WinTask.Windows/Interop` 使用 `LibraryImport`；默认标准权限、不写 HKLM、MCP 保持只读、零遥测 |

---

## 0. 执行规则

### 0.1 通用流程

1. 开始前读取对应优化项论证、现行规格与 ADR；涉及行为默认值、指标定义或 UI 改动时先更新规格并补 ADR/设计说明。
2. 先补失败测试（合成样本或目标机样本）再实现；不进入未验证依赖路径。
3. 每项任务完成后更新本文件状态与对应版本验证记录；发现无问题证据或超出范围时立即停止并回滚，不扩大范围。
4. 提交只为当前逻辑单元；保留其他会话/用户改动；不混入已去除项的实现。

### 0.2 验证命令（开发期局部，收口按 CI 全量）

| 步骤 | 命令 |
|---|---|
| 依赖还原 | `dotnet restore WinTask.slnx --locked-mode` |
| 构建 | `dotnet build WinTask.slnx -c Release --no-restore` |
| 格式 | `dotnet format WinTask.slnx --verify-no-changes --no-restore` |
| 受影响测试示例 | `dotnet test tests/WinTask.Engine.Tests/WinTask.Engine.Tests.csproj -c Release`（按项目替换路径） |
| 全量测试（串行） | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1` |
| 英文界面扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` |
| 黄金截图比对 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check docs/screenshots` |
| 黄金截图生成（仅可见 UI 变化） | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- TestResults/golden-<tag>`，人工核对后更新基线 |
| 依赖漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive` |
| AOT 冒烟 | `dotnet publish tests/WinTask.AotSmoke/WinTask.AotSmoke.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-smoke` 并运行 `artifacts/aot-smoke/WinTask.AotSmoke.exe` |
| 桌面 AOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64` |
| 性能冒烟 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 10 --out artifacts/perf/<tag>.json` |

**基线记录**：每个保留项开始前、完成后记录：冷/热启动、切页、1000 行滚动、排序、UI tick、空闲 CPU、工作集（启动 3 s/空闲/隐藏）、私有字节、句柄/线程数；同机同配置取 P95，目标见 `docs/wintask-test-performance-plan.md`。

---

## 1. 保留项一：UWP / 打包应用窗口归属与身份聚合

> 对应优化方案 §3；修订自原 OPT-P02，并入原 OPT-P01 的最小窗口归属子集。范围锁定：只补 UWP/打包应用需要的窗口归属、公开包身份、打包分组与显示回退；**不做**大类链重写、服务子行展开、组聚合改写、搜索默认变更及任何额外进程分类规则。

### T1-00 规格、ADR、样本与基线冻结

- [ ] 状态：待办
- 对应：保留项一（支撑）；规模：S；依赖：无
- 改动位置：`docs/wintask-metrics-spec.md`（窗口归属/应用身份/打包分组规则与 N/A 回退）、`docs/wintask-ui-ux-spec.md`（如可见文案/交互有变化）、`docs/adr/`（新增 UWP/打包应用窗口归属与身份聚合 ADR；说明与 ADR-0032/0036/0037 的关系）、`docs/wintask-optimization-plan.md`、样本测试文件
- 步骤：
  1. 复述并冻结范围与规则：仅 ApplicationFrameWindow→子 CoreWindow PID 归属、DWM cloaked 排除；公开包身份 API、PFN/AUMID 分组、包根选择、包显示名/图标回退；保留旧 `ExecutableName`/`Unified`、Session 0 主程序选择与既有搜索语义。
  2. 写 ADR 与指标/UI 规格更新；记录哪些规则**明确不做**（owner/工具窗/NOACTIVATE/ghost/窗口 band/脱离标题匹配、Notepad 排除、大类链重写、组状态/电源改写等）。
  3. 准备测试夹具：合成窗口归属样例（帧窗口+子窗口 PID、cloaked 标志）、包身份样本（PFN/AUMID/多应用包）、`AppxManifest.xml` 样本（BOM/注释/多应用/无 `AppElement`/异常 XML）。
  4. 记录当前基线：测试结果、性能冒烟 JSON、启动/空闲工作集、私有字节、句柄/线程数；写入对应版本验证记录。
- 验收：ADR/规格评审通过；文档索引/链接守卫通过；每条保留规则已有测试名/位置；基线数据可复核；无生产代码修改。
- 退出/回滚：规则或范围未确认前不进入 T1-01；文档改动可独立回退。

### T1-01 窗口归属修正（ApplicationFrameWindow 与 DWM cloaked）

- [ ] 状态：待办
- 对应：保留项一（窗口归属）；规模：M；依赖：T1-00
- 改动位置：`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.Windows/Interop/NativeMethods.cs`、`Interop/InteropStructs.cs`（按需）、`src/WinTask.Windows/NativeProcessSnapshotSource.cs`（沿用输出字段）、测试 `tests/WinTask.Windows.IntegrationTests`、必要纯函数单测
- 步骤：
  1. 在窗口枚举回调中加入 `DwmGetWindowAttribute(DWMWA_CLOAKED)` 排除（仅用公开 API；不可用/失败按可见处理并记录原因）；加入 `ApplicationFrameWindow` 子窗口枚举，将窗口归属到首个不同 PID 的子 `CoreWindow` 进程；无子窗口时保持原 PID 回退。
  2. 保持 `FillWindowStates` 输出 `(visiblePids, hungPids)` 语义与调用方兼容；`FindVisibleWindowForProcess` 与窗口定位路径使用同一归属辅助，避免列表与窗口定位不一致。
  3. 新声明仅放 `Interop/NativeMethods.cs` / `InteropStructs.cs`，使用 `LibraryImport` 与固定布局结构体；不引入 `GetWindowBand`、ghost 映射或任何非公开 API。
  4. 测试：归属纯逻辑（帧窗口+子 PID、cloaked 排除、无子窗口回退、普通窗口不变）、真机 Win10/11 抽样（设置/照片/计算器与普通 Win32 应用）；采样性能/工作集/句柄对比基线。
- 验收：新增测试与既有窗口相关测试全部通过；UWP 窗口归属到实际应用进程 PID，`ApplicationFrameHost.exe` 不再获得假可见窗口；普通应用窗口行为不变；600 进程合成快照 P95 ≤10 ms 不回退；无句柄/线程泄漏。
- 退出/回滚：若 `DwmGetWindowAttribute`/子窗口归属在目标机不可用或不稳定，回退到现有 `IsWindowVisible + PID` 行为并记录；性能回退则撤销变更。

### T1-02 公开包身份采集、Manifest 解析与缓存

- [ ] 状态：待办
- 对应：保留项一（包身份）；规模：M；依赖：T1-00
- 改动位置：`src/WinTask.Windows/Interop/NativeMethods.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs` 或新增包身份解析辅助、`src/WinTask.Domain/RawSamples.cs`/`ProcessModels.cs`（可选字段，默认兼容）、`src/WinTask.Engine/ProcessMetadataService.cs`（缓存键/上限/清理）、测试
- 步骤：
  1. 在 Interop 增加 `LibraryImport` 声明：`GetPackageFullName`、`GetApplicationUserModelId`、`IsImmersiveProcess`（按需 `GetPackagePathByFullName`）；缓冲长度限上限、失败（无包/权限拒绝/受保护）返回空并回退。
  2. 实现 `PackageFullName → PackageFamilyName` 推导与 `AppxManifest.xml` 有界解析：可见应用数（`<Applications>` 下 `<VisualElements>` 且非 `AppListEntry="none"`）、显示名、Logo 路径（仅可读时）；解析限制文件大小/节点数/超时，失败返回空。
  3. 采集与解析走元数据解析/有界预取路径（按 `ProcessKey`/包键缓存，容量上限与清理；不进入每拍 NT 采样主循环，不打开额外进程句柄留在热路径）；不引入 WinRT。
  4. 测试：PFN/AUMID 推导；无包/权限拒绝/空路径；manifest 样本（单/多应用、BOM、注释、缺失/损坏、`AppListEntry="none"`）；缓存上限与淘汰；并发/取消。
- 验收：单测覆盖全部回退与异常路径；快照耗时与采样门禁不回退；无无界缓存/句柄泄漏；受保护进程不抛异常、不显示伪造名。
- 退出/回滚：如包 API 在目标机无法稳定读取或 manifest 解析不满足性能/权限要求，保留 API 结果但禁用 manifest 解析并回退现有名称/图标；不满足则仅保留可读子集并记录。

### T1-03 打包应用分组、显示名/图标与回归

- [ ] 状态：待办
- 对应：保留项一（聚合与显示）；规模：M/L；依赖：T1-01、T1-02
- 改动位置：`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.Domain/ProcessModels.cs`（如需视图字段）、`src/WinTask.Windows/WindowsProcessIconSource.cs`/UI 图标解析（如接包 Logo，需按需加载并回退）、`src/WinTask.UI/ProcessPage.cs`/`ProcessTable*`（如显示名/图标变化）、测试 `ProcessGroupingTests.cs`/`ProcessViewLogicTests.cs`/`ProcessTableHeadlessTests.cs`/`GoldenShots`
- 步骤：
  1. 为有包身份的进程计算分组键：单应用包 `pfn:<PackageFamilyName>`、多应用包 `aumid:<AUMID>`（多应用判定：manifest 可见应用数 > 1，或不可读时同包不同非系统宿主 AUMID 数量 > 1）；无包身份进程保持现有 `Grouping.NameFor`。
  2. 包根选择：有可见窗口（T1-01 归属结果）优先 → 非系统宿主优先（复用现有系统宿主名单，不新增硬编码表）→ 创建时间更早 → PID 更小；打包进程只挂包根，不进入普通进程树聚合；去掉旧方案中的 Notepad 特例。
  3. 组标题/图标：可读时采用包显示名/Logo，不可读/解析失败严格回退现有 `ApplicationName > DisplayName > 路径基名` 与现有图标；不改变现有 Session 0 主程序选择、归属原因、搜索语义、折叠/分区/排序行为。
  4. 回归测试：既有 `ProcessGroupingTests`（含 `AppIdentityTree`/`ExecutableName`/`Unified`/Session 0/搜索/折叠/分区头）全部保持；新增单/多应用包、辅助宿主、manifest 缺失、旧模式回归、输入顺序无关、无包进程不变；如可见 UI 变化补 Headless/黄金截图/英文扫描。
- 验收：新增测试与全部既有分组/Headless/截图回归通过；包应用在 Win10 19045 / Win11 23H2+ 抽样与原生任务管理器对照差异可解释；性能/工作集门禁不回退；旧模式可切换并回退。
- 退出/回滚：若包聚合引入未解释差异或性能回退，关闭包聚合回退到现有 exe 身份分组（保留窗口归属与身份读取供后续调试）；不得伪造组名/图标。

### T1-04 保留项一收口验证

- [ ] 状态：待办
- 对应：保留项一（验收）；规模：S；依赖：T1-01、T1-02、T1-03
- 步骤：
  1. 执行 §0.2 全部门禁（格式、串行全量测试、英文扫描、黄金截图如 UI 变化、漏洞审计、AOT 冒烟/发布、性能冒烟）。
  2. 对比 T1-00 基线：快照/采样耗时、空闲 CPU、工作集、私有字节、句柄/线程；确认不回退。
  3. 真机对照记录（Win10 19045、Win11 23H2+）：抽检 UWP 应用（设置/照片/计算器/Store 应用）、多应用系统包、普通 Win32 应用；写验证记录与未验证项；更新状态 `[x]`。
- 验收：全部门禁通过、基线对比完整、规则与测试一致、文档守卫通过。

---

## 2. 保留项二：Windows Catalog 签名校验补齐

> 对应优化方案 §4（原 OPT-E04）。范围锁定：只修复 catalog 签名可执行文件被误报为未签名的正确性问题；不扩展 UI 字段、不引入外部进程/新依赖。

### T2-00 先补失败测试与场景夹具

- [ ] 状态：待办
- 对应：保留项二（测试基线）；规模：S；依赖：无（可与 T1-00 并行）
- 改动位置：`tests/WinTask.Windows.IntegrationTests/WindowsSecurityAndUpdateTests.cs`、`DiagnosticsAdapterTests.cs`（或同项目新增测试文件）、必要时 `docs/wintask-security-ipc-design.md` 签名说明
- 步骤：
  1. 新增目标机样本测试：对系统目录中的 catalog 签名可执行文件（如 `notepad.exe`、`cmd.exe`；存在性检查失败时跳过该样本并记录原因）调用 `WindowsSignatureService.GetAsync`；在实现前先断言应返回“已签名/有效”并确认当前失败（预期当前为未签名）。
  2. 新增/确认其他样本：内嵌签名有效文件/当前进程、未签名临时 PE 或普通文件、无效/篡改副本（临时文件拷贝并改字节）；验证现有状态映射“有效/未签名/无效”。
  3. 记录本机 Win10 19045 与 Win11 23H2+ 目标机的样本可用性与预期结果；不把机器专有路径写死在产品代码。
- 验收：新测试在实现前按预期失败（catalog 样本），其他样本基线符合预期；测试只在临时目录写入，不触碰系统文件。
- 退出/回滚：若目标机没有可用 catalog 样本，记录并调整样本来源（仍保留至少一个 catalog 签名系统 exe 验证）；不删除测试弱化断言。

### T2-01 Catalog 校验实现（`CryptCATAdmin*` 公开 API）

- [ ] 状态：待办
- 对应：保留项二（实现）；规模：M；依赖：T2-00
- 改动位置：`src/WinTask.Windows/Interop/NativeMethods.cs`（或 `NativeMethods.Diagnostics.cs`，仍位于 `Interop/`）、`InteropStructs.cs`（如需）、`src/WinTask.Windows/WindowsSignatureService.cs`、测试
- 步骤：
  1. 在 Interop 增加 `LibraryImport` 声明：`CryptCATAdminAcquireContext2`、`CryptCATAdminReleaseContext`、`CryptCATAdminCalcHashFromFileHandle2`（兼容时补 `CryptCATAdminCalcHashFromFileHandle`）、`CryptCATAdminEnumCatalogFromHash`、`CryptCATCatalogInfoFromContext`、`CryptCATAdminReleaseCatalogContext`；结构体固定布局、blittable；全部句柄/上下文 `try/finally` 或 `SafeHandle` 释放。
  2. 调整 `WindowsSignatureService`：
     - 先做现有流程：读取/启用安全目录 PE 头检查（无安全目录时直接走 Catalog 路径；非 PE/不可读保持现有回退）；
     - 内嵌 `WinVerifyTrust` 成功 → Signed；
     - 返回 `TRUST_E_BAD_DIGEST`/明确无效/不受信任 → Invalid（不因 Catalog 覆盖无效内嵌签名）；
     - 返回 `TRUST_E_NOSIGNATURE (0x800B0100)` 或等效无签名 → 计算 SHA-256（按需兼容 SHA-1）文件哈希 → `CryptCATAdminEnumCatalogFromHash` 查找目录 → 取得目录路径 → 以目录上下文校验（`WinVerifyTrust` 的 Catalog 选择或公开 API 等价流程）→ 有效 Signed、无目录 Unsigned、校验失败 Invalid；无法判定归 Unknown 并附原因；
     - 结果仍通过现有 `SignatureInfo`/`ISignatureService` 返回，不改变 UI 字段与颜色语义；签名者名称若无公开可靠来源保持空并在现有 UI 回退。
  3. 并发/生命周期：沿用 `GetAsync` 后台执行，不阻塞 UI/采样；不新增常驻线程；不在热路径；按需重复查询的性能可接受（若加缓存必须设上限并验证）；单次调用后释放文件/目录/上下文句柄。
  4. 测试：T2-00 的 catalog 样本返回已签名；内嵌签名有效样本仍有效；无效/篡改仍无效；未签名/非 PE 仍未签名；重复查询、并发、不可读路径与取消行为；句柄/内存泄漏检查。
- 验收：所有新增测试与既有签名/更新/架构测试通过；`dotnet format`、全量测试、AOT 冒烟/发布通过；无新依赖、无外部进程、无权限提升需求；关键文件句柄释放。
- 退出/回滚：若 `CryptCATAdmin*` 在目标系统不支持或结果不稳定，Catalog 分支返回 Unknown 并保留现有 `WinVerifyTrust` 结果，不把未验证文件标为有效；分支可独立回退。

### T2-02 保留项二收口验证

- [ ] 状态：待办
- 对应：保留项二（验收）；规模：S；依赖：T2-01
- 步骤：
  1. 执行 §0.2 全部门禁，记录 Win10 19045 / Win11 23H2+ 的签名样本结果。
  2. 对比签名查询耗时与后台行为、空闲 CPU/工作集无回退；写验证记录；标记任务完成。
- 验收：门禁通过、样本记录完整、无性能回退、无未解释状态差异。

---

## 3. 去除项不执行

原方案其余 33 项已去除、1 项并入保留项一（原 OPT-P01 窗口归属子集）；逐项依据见 [优化方案 §5](wintask-optimization-plan.md)。本任务清单不再为它们建立任务或复选框；若未来出现新需求/实测证据，按保留判据五项重新立项。

---

## 4. 执行顺序与进度

1. **并行起点**：`T1-00`（UWP 规格/ADR/基线）与 `T2-00`（Catalog 失败测试）可并行；互不改生产代码。
2. **保留项一**：`T1-00` →（可并行）`T1-01` 与 `T1-02` → `T1-03` → `T1-04`。
3. **保留项二**：`T2-00` → `T2-01` → `T2-02`。
4. **共享文件互斥**：多人推进时，`src/WinTask.Windows/Interop/NativeMethods.cs`、`InteropStructs.cs`、`ProcessViewLogic.cs`、`ProcessMetricsTracker.cs`、`WindowsSignatureService.cs` 同一时间只由一个任务修改；本清单任务本身可按项并行，合并前重跑受影响测试。

- [~] 保留项一（T1-00 至 T1-04）：实现、自动化测试与 Win10 19045 本地验证已完成（ADR-0048，验证记录 §23）；真实 UWP/多应用包与 Win11 23H2+ 实机抽样待补
- [~] 保留项二（T2-00 至 T2-02）：共享 Catalog 校验器、展示/严格调用边界与 Win10 19045 本地样本（`cmd.exe`）验证完成（ADR-0048，验证记录 §23）；Win11 23H2+ 样本复验待补

---

## 5. 启动前确认事项

1. 确认仅执行保留的 2 项优化，已去除/已实现项不进入本轮任务；不再为原 36 项其余条目排期。
2. 确认保留项一范围仅为“窗口归属 + 公开包身份 + 打包分组/标题图标回退”，不包含大类链重写、服务/窗口子行、组状态/电源改写、搜索默认变更或 Notepad 特例。
3. 确认保留项二 Catalog 校验采用公开 `CryptCATAdmin*` API、无新依赖、无 UI 文案变更；若目标机不支持则回退 Unknown 并保留现有结果。
4. 确认测试样本来源（系统 `notepad.exe`/`cmd.exe` 等 catalog 签名文件）在目标机的可用性，并在两版 Windows 均记录结果。
