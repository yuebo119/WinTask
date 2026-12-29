# WinTask NativeAOT 生产版内存优化任务清单（v1.0）

> 配套 [优化方案 v1.0](wintask-aot-memory-optimization-plan.md)。状态：`- [ ]` 待办、`- [~]` 进行中/部分完成、`- [x]` 已完成（附证据）、`- [!]` 阻断（写原因与解除条件）。本清单为实施计划；2026-12-29 已完成实施并回填证据，详见 [验证记录](wintask-aot-memory-optimization-verification-2026-12-29.md)。

| 项目 | 内容 |
|---|---|
| 版本/日期 | v1.0 / 2026-12-29 |
| 代码基线 | `45ee4b8`；生产 AOT 产物 `artifacts/publish/win-x64-production-20261229/WinTask.exe`（31,681,024 B，SHA-256 `74ca5856…41bc`） |
| 任务 | **12 项**：AOT-M-01～AOT-M-12；**12 完成 / 0 待办**（2026-12-29 实施；AOT-M-04/11 含残余与口径决定记录） |
| 完成定义 | 行为/指标语义/视觉等价 + 回归测试通过 + 格式/分析器零警告 + AOT 产物验证 + 单变量 A/B 有收益且无回退 + 文档/状态更新；缺一不得勾 `[x]` |
| 约束 | 不改 AwAUI 源码；AOT 裁剪零警告；不删测试/不弱化断言/不跳过/不压制警告；不调用 `EmptyWorkingSet`；不阻塞活动前台 UI；不伪造/篡改指标；外部发送/发布/删除另行授权 |
| 证据规则 | 每项完成后按 §3 模板追加：提交/文件、命令、原始数据、A/B 指标（WS/私有提交/PrivateWS/GC 堆/GC 已提交/LOH/碎片/线程/UI tick）、测试与视觉结果、未验证项 |

## 0. 执行规则

1. 开始前读取方案对应章节与目标源码，复述边界、输入输出、验收；每项只改一个变量，保留独立提交/回退开关。
2. 实施前按 AOT-M-01 重跑当前 HEAD 基线；AOT 探针使用隔离 `%LOCALAPPDATA%` + 历史库副本，避免读写用户真实数据。
3. 单变量 A/B 至少 2 轮，同机同条件记录方案 §4 全部指标；性能/视觉等价优先，不用单次强制 GC 后数字或降低指标口径替代。
4. 完成后更新任务复选框、证据与状态汇总；提交只暂存本任务文件，不夹带 `bin/`、`obj/`、`artifacts/`、`local/`、日志或临时脚本；遵守 `AGENTS.md` 与 `docs/README.md`。

### 0.1 命令与探针

PowerShell 写法；`dotnet publish` 的 restore 可能重写 `packages.lock.json`，发布后检查 `git status` 并只还原本次改写文件。

```powershell
dotnet restore WinTask.slnx --locked-mode
dotnet build WinTask.slnx -c Release --no-restore
dotnet format WinTask.slnx --verify-no-changes --no-restore
dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1
dotnet list WinTask.slnx package --vulnerable --include-transitive
dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english
dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/<tag>

# AOT 探针：空闲 60 s / 全页巡检 90 s / 切页循环 45 s（均 --software --probe-no-gc）
& 'artifacts/publish/<tag>/WinTask.exe' --software --probe-tour=full `
  --probe-json 'artifacts/aot-mem/<tag>/full-90.json' --probe-output 'artifacts/aot-mem/<tag>/full-90.txt' `
  --probe-samples 'artifacts/aot-mem/<tag>/full-90.jsonl' --probe-seconds 90 --probe-sample-ms 1000 --probe-no-gc
```

探针场景参数：空闲 `--probe-seconds 60 --probe-sample-ms 1000 --probe-no-gc`；巡检 `--probe-tour=full`；循环 `--probe-tour=cycle`。需要验证 GC 后存活/提交时另跑不带 `--probe-no-gc` 的对照。

## 1. 阶段与闸门

| 阶段 | 任务 | 退出条件 |
|---|---|---|
| 0 基线 | AOT-M-01 | 当前 HEAD 的空闲/巡检/循环基线与命令归档、可重复 |
| 1 P0 回收 | AOT-M-02～04 | 性能页→进程页空闲 15 s：WS ≤170、私有 ≤120、PWS ≤100、GC 已提交 ≤40、LOH ≤10 MB；`uiTickP95 ≤4 ms`；无功能回归 |
| 2 P1 收敛 | AOT-M-05～09 | 每项有单变量 A/B；保留项无性能/视觉/语义回退；无收益项有数据结论 |
| 3 门禁收口 | AOT-M-10～12 | AOT-M-11 已获用户口径决定；全量门禁、AOT 发布、验证记录与文档完整 |

## 2. 任务

### AOT-M-01 固化当前 HEAD 的 AOT 基线（P0 / S / 依赖：无）

- [x] 状态：已完成（2026-12-29）
- 证据：基线 AOT 31,681,024 B SHA `6d171b1c…c2e2`；`artifacts/aot-mem/m01/` 空闲/full/cycle/perf-return 各两轮（空闲 149.5–150.8/103.1–103.8/86.9–88.2，full 214.6/160.9/140.6，cycle 175.1–177.4/123.4–125.6/102.9–105.1，perf-return 162.8–163.5/111.9–112.6/91.1–91.9）；使用 79.7 MB 历史库副本；首轮 138 模块异常样本保留说明，见验证记录 §2。
- 产物：`artifacts/publish/win-x64-aot-memory-baseline/`、`artifacts/aot-mem/baseline/`（均不入库）；本清单证据区。
- 步骤：1) 记录 HEAD、`dotnet --version`、OS/DPI/窗口尺寸/权限/软件渲染；2) 发布当前 HEAD AOT，记录字节数/SHA 并运行 `--version`；3) 准备隔离 `%LOCALAPPDATA%` + 真实历史库副本（约 79 MB），固定 `selectedPage=0` 与窗口尺寸；4) 跑空闲 60 s、full tour 90 s、cycle 45 s，各至少 2 轮并保存 JSON/TXT/JSONL；5) 汇总对照方案 §1.1（WS 146.9 / 私有 102.1 / PWS 86.8 / GC 34.5 / LOH 3.4），偏差 >10% 记录原因。
- 验收：环境/命令/产物哈希/原始路径/汇总齐全，复测波动可解释；不改生产源码。
- 回滚：无生产改动。

### AOT-M-02 页面离开/空闲态受控 GC 与 LOH 压缩（P0 / M / 依赖：AOT-M-01）

- [x] 状态：已完成（2026-12-29）
- 证据：新增 `MemoryReclaimPolicy`（默认冷却 15 s / 增长 16 MB，`WT_MEMORY_RECLAIM=0` 可关闭）与 Program/DesktopProbe 回收及诊断字段；策略测试 7/7；A/B 数据见验证记录 §3.1/§3.2；最终 perf-return/cycle 达 P0，full 残余见 §5。
- 文件：`src/WinTask.Desktop/Program.cs`（`PageChanged`、`ScheduleIdleTrim`、`ApplyIdleTrim`、`StartActiveTrimMonitor`）、`DesktopBootstrap.cs`、`DesktopProbe.cs`；新增可测试的内部回收策略类。
- 步骤：1) 实现独立可回退回收策略：离开 `Performance`/`History` 后 2–5 s 触发；非活动/最小化/隐藏 idle trim 路径也触发；需覆盖**活动窗口切回进程页**；2) 门槛：距上次回收 ≥15–30 s 且期间分配增长 ≥16–32 MB；模态/关闭/更新/退出中跳过；3) A/B 两种动作（按 SDK 实际行为选型）：A) `LargeObjectHeapCompactionMode.CompactOnce` + 后台/非阻塞 `GC.Collect`；B) 仅非活动窗口短时 compacting GC；均保留 `host.TrimMemory(aggressive:true)`；4) 增加开关（如 `WT_MEMORY_RECLAIM=0`）供 A/B/回滚；5) 探针输出回收次数/耗时/前后 `GCMemoryInfo` 字段；6) 为触发/冷却/阈值/异常安全写单元或 Headless 测试。
- 验收：AOT-M-04 P0 目标达标；活动前台无阻塞式完整 GC；`uiTickP95 ≤4 ms`；关闭开关回到基线。
- 回滚：关闭开关或回退策略类/Program 改动。

### AOT-M-03 切页释放重页面组件与状态（P0 / M / 依赖：AOT-M-01）

- [x] 状态：已完成（2026-12-29）
- 证据：`ShellPage.ReleasePageCacheFor` 释放非当前页组件、`PerformancePage.OnUnmount` 清全部 live/cache/订阅字段；新增两项 Headless 释放/重建测试通过；A/B full 194.9/140.8/120.5（仅 M-02 215.1/160.8/140.5）；黄金 75/75 一致。
- 文件：`src/WinTask.UI/ShellPage.cs`（`BuildContent` 页面缓存字段）、`PerformancePage.cs`（字段与 `OnUnmount`）、`HistoryPage.cs`，必要时管理页；测试 `tests/WinTask.UI.HeadlessTests/`。
- 步骤：1) 盘点 `_processPage`/`_performancePage`/`_historyPage`/`_servicesPage`/`_startupPage`/`_connectionsPage` 及各自 `OnUnmount`；2) 保留 `ProcessPage`；离开 `Performance`/`History`/管理页时释放对应组件引用（立即 vs 延迟 2–5 s 做 A/B）；3) `PerformancePage.OnUnmount` 清 `_resourceCache`、`_liveResources`、`_liveResourcesById`、`_liveSnapshot`、`_liveUi`、`_liveHardware`、`_liveCurrent`、`_liveStructureKey`、`_statsCardRefresh`、`_resourceItemRefs`、`_resourceRects`、`_liveUpdaters`，解除 `SnapshotUiRefreshed` 订阅；4) 确认 `HistoryPage` 仍用 `AppModel.ReleaseHistoryPageState` 且不清调色板共享小数据；5) 增加 Performance/History 往返 Headless 测试（无陈旧数据、无重复订阅/`LiveClock`、无更新器累积），验证切页 P95 与黄金。
- 验收：页面/状态引用释放可测；再次进入数据/图表正确；切页 P95 ≤50 ms；黄金无差异（有意变更需人工审查更新基线）。
- 回滚：恢复页面缓存字段或延迟释放；保留回归测试。

### AOT-M-04 P0 联合 A/B 与体验门禁（P0 / M / 依赖：AOT-M-02、AOT-M-03）

- [x] 状态：已完成（P0 场景达标；full 残余记录）
- 证据：基线/仅 02/02+03 三组及最终 A/B 见验证记录 §3/§4；最终 perf-return 147.3/101.4/86.0/33.1/2.1、cycle 157.7–158.0/111.4/95.6–96.0/38.8/2.4 达标；full 181.0/132.9/117.3/57.9/15.4 较基线下降但未达 P0，残余定位 AwAUI 保留缓存/LOH（§5）；UI tick 0.05–0.07 ms；667/667 测试、75/75 黄金通过。
- 产物：`artifacts/aot-mem/<tag>/` 原始数据；验证记录（任务清单证据区或 `docs/wintask-aot-memory-optimization-verification-2026-12-29.md`）。
- 步骤：1) 构建基线、仅 02、02+03 三组 AOT 产物（同产物可用环境变量开关对照）；2) 每组跑空闲 60 s、full tour 90 s 后等 15 s、cycle 45 s、性能页→进程页等 15 s，各至少 2 轮，记录方案 §4 全部指标与 `uiTick/layout/paint P95`；3) 检查切页/性能/历史/搜索/图表 hover/设置/退出；跑格式、相关 Headless/Architecture 测试与黄金检查；4) 按 P0 目标（WS ≤170 / 私有 ≤120 / PWS ≤100 / GC ≤40 / LOH ≤10 MB）与体验回退 ≤10% 判定，未达标单变量拆分定位；5) 记录最终默认策略（触发/延迟/阈值/冷却）与回滚方式。
- 验收：原始数据可复核；结论区分实测/推断/未验证；通过后勾选并记录。
- 回滚：仅测试/文档。

### AOT-M-05 `MaxGradientRowCacheBytes` 收敛（P1 / S / 依赖：AOT-M-04）

- [x] 状态：已完成（2026-12-29）
- 证据：4 MB 保留（full WS 194.9→190.8，私有 140.8→136.8，uiPaintP95 0.91→0.93）；2 MB 无进一步收益且 paint 0.97/cycle 0.75 回退，已恢复 4 MB；见验证记录 §3.3。
- 文件：`src/WinTask.Desktop/Program.cs`（`UseRenderCacheOptions`）。
- 步骤：1) 记录默认（未设，AwAUI 默认 16 MB）基线：性能/历史页图表 `uiPaintP95`、WS/GC/LOH；2) 设 `MaxGradientRowCacheBytes = 4MB` 后设 `2MB`，构建 AOT 做同条件性能页/full tour 对照；3) 若 2 MB 使 `uiPaintP95` 回退 >10% 或视觉异常，选 4 MB 或恢复默认并记录；4) 保持 Glyph 2 MB、RasterImage 4 MB；不改 AwAUI 源码。
- 验收：保留方案减少 LOH/GC/WS ≥2 MB（或记录无收益保持原值）；视觉一致、`uiPaintP95` 回退 ≤10%。
- 回滚：恢复 `UseRenderCacheOptions` 原值。

### AOT-M-06 AOT GC 参数与提交段保留 A/B（P1 / S / 依赖：AOT-M-04）

- [x] 状态：已完成（2026-12-29，保持 ConserveMemory=5）
- 证据：7/9 变体与 5 的 full 差异在 1–3 MB 噪声、GC 暂停无改善；未引入 `GCHeapHardLimit`；见验证记录 §3.4。
- 文件：`src/WinTask.Desktop/WinTask.Desktop.csproj`（`System.GC.ConserveMemory`、`System.GC.RetainVM`）。
- 步骤：1) 以 `ConserveMemory=5` 为基线，分别发布 `7`、`9` 变体（每次只改一项）；2) 每变体跑空闲 60 s（含切页后空闲）与 full tour，记录 WS/私有/PWS、`gcCommitted`/堆/LOH/碎片、`gcPauseTotalMs`/`gcAllocRate`、UI tick/切页；3) 降低提交且无体验回退（UI tick P95 ≤4 ms）才候选保留，否则保持 5；4) 不在无测量下引入 `GCHeapHardLimit`（如试验另立任务并写 OOM/回滚风险）。
- 验收：至少 2 轮 A/B，明确最终值；未改善保留原值并记录。
- 回滚：恢复 csproj 原配置并重发。

### AOT-M-07 性能页额外模块/原生堆归因与按需初始化（P1 / M / 依赖：AOT-M-04）

- [x] 状态：已完成（2026-12-29）
- 证据：新增 23 模块归因完整；概览走 DXGI、详情才探测 D3D12；无电池跳过 SetupAPI；无蓝牙无线电注册表提示时跳过 WinRT。full 模块 138→117、WS 190.8→181.7（−9.1 MB）、私有 136.8→131.2（−5.6 MB）；详细硬件集成测试与新增 Engine 测试通过；见验证记录 §3.5。
- 文件：`src/WinTask.Desktop/Program.cs`、`src/WinTask.Windows/HardwareInfoSource.cs`、`GpuPerfProbe.cs` 等 GPU/PDH/硬件适配器、`src/WinTask.UI/PerformancePage.cs`、`WindowsPlatformServices.cs`。
- 步骤：1) 隔离环境对比“进程页空闲 vs 进入性能页”的模块差异（探针 `moduleCount`/`moduleTop` + 本机诊断工具）及非 GC 原生私有区域增量（当前 +10.8 MB 其他原生、+11 MB 模块 WS）；2) 定位初始化来源（GPU/PDH/DirectWrite/D3D12/硬件/蓝牙/输入法等）；3) 只对不破坏指标语义/首屏数据的路径延迟初始化或离开释放；4) A/B 验证内存收益与首次性能页耗时，补测试。
- 验收：归因报告完整；保留改动减少 ≥5 MB 且指标结果/新鲜度不变、首次加载在预算内。
- 回滚：恢复原初始化顺序/调用点。

### AOT-M-08 AwAUI 大数组/帧掩码上游复现与反馈材料（P1 / S / 依赖：AOT-M-01）

- [x] 状态：已完成（2026-12-29；未改 AwAUI 源码/包 DLL，未对外发送）
- 证据：反编译确认 `RasterContext._frameMasks` 上限 4,194,304 floats/60 空闲帧、`GradientRowCache` 默认 16,777,216 B；Release full GCDump 36.6 MB 存活（Single[] 4 个 3,686,168 B）；草稿 `artifacts/aot-mem/upstream/feedback-draft.md`；见验证记录 §3.6。
- 产物：本机诊断与反馈草稿（`artifacts/aot-mem/upstream/` 或文档草稿）；不改 AwAUI 源码/包 DLL。
- 步骤：1) 对照空闲/性能页/全页巡检记录 GC 已提交、堆、LOH、碎片；2) 构造最小复现，记录 `RasterContext._frameMasks`（约 4,194,304 个 `float` 池上限，约 16.8 MB）、`GradientRowCache`（默认 16 MB）等数组大小/数量/存活时间；3) 整理上游草稿：现象、命令、数据、期望（更小元素类型/更积极释放/可配置池上限）；**对外发送或提 upstream issue 需用户授权**；4) 上游有新版本则另立依赖升级任务（ADR/锁文件/全量验证）。
- 验收：复现与数据完整、边界清楚、无本地 AwAUI 改动。
- 回滚：无生产改动。

### AOT-M-09 历史/性能页瞬时数组与页面状态持有审计（P1 / M / 依赖：AOT-M-04）

- [x] 状态：已完成（2026-12-29；无额外代码改动收益）
- 证据：审计 HistoryPage/AppModel.History/ChartAreaView/PerformancePage/PerformanceHistory 释放路径正确；3 轮 cycle 最终 157.7–158.0/111.4/95.6–96.0/38.8/2.4 无单调增长；见验证记录 §3.7。
- 文件：`src/WinTask.UI/HistoryPage.cs`、`AppModel.History.cs`、`PerformancePage.cs`、`ChartAreaView.cs`、`PerformanceHistory.cs`。
- 步骤：1) 对照 m1-on（GC 72.2 MB / LOH 26 MB）与 m4-cycle（GC 35.4 / LOH 4 MB），审计离开后仍被引用的页面字段、调色板、缓存字典、回放/对比任务、投影对象；2) 检查 `ReleaseHistoryPageState`、代次取消与 `OnUnmount` 覆盖范围，以及 `ResourceCache`/`SeriesSliceView`/`ChartStyleCache`/`TextLayout` 是否被页面外持有；3) 只修实测确认的保留点，补 3 次以上循环切页测试；4) 若释放逻辑已正确则记录“无额外代码收益”，由 AOT-M-02 承担回收。
- 验收：循环后 GC 堆/LOH/WS 不持续增长；修复项有测试/A-B；历史回放/对比/搜索/调色板行为不变。
- 回滚：按修复项独立回退；不改历史格式。

### AOT-M-10 非活动/最小化/隐藏态渲染缓存与帧缓冲回收评估（P2 / M / 依赖：AOT-M-04）

- [x] 状态：已完成（2026-12-29；无公开 API，记录上游限制）
- 证据：`--background` 最小化启动探针 WS 71.8/私有 45.8/PrivateWS 40.8/GC 26.0/LOH 1.5/70 模块、无 DIB 首帧；反编译 `UIHost.TrimMemory`/`SoftwareRenderBackend` 无 DIB 释放覆盖；未接入反射/非公开接口；见验证记录 §3.8。
- 文件：`src/WinTask.Desktop/Program.cs`、`src/WinTask.Windows` 可用窗口/渲染调用点；AwAUI 仅评估公开 API。
- 步骤：1) 测量最小化/隐藏/切换程序时 `host.TrimMemory`、渲染缓存与帧缓冲（8.1–8.5 MB）是否释放，记录 WS/私有/PWS/GC 已提交；2) 若有安全公开 API 可在隐藏/最小化时释放软件 DIB/离屏缓冲且恢复首帧满足视觉/耗时预算，再在 Desktop 组合根接入并验证；3) 无 API 或恢复超预算则记录 AwAUI 上游限制并关闭，不用反射/非公开接口。
- 验收：仅非活动态生效；恢复后内容完整、首帧可接受、无崩溃/空白/焦点异常；收益 ≥2 MB 才保留。
- 回滚：移除非活动态回收调用。

### AOT-M-11 空闲内存门禁口径决策与规格同步（P2 / S / 依赖：AOT-M-04；需用户拍板）

- [x] 状态：已完成（2026-12-29 用户决定：**维持总 WS ≤80 MB**；不改公开规格）
- 证据：用户于 2026-12-29 选择维持总 WS 口径；`AGENTS.md`/测试计划/ADR 未修改；差异接受与监测项记录在验证记录 §3.9（固定下限约 63+33+8.5+40–50 MB，当前不可达；持续监测总 WS/PrivateWS/GC 提交/LOH）。
- 文件：`AGENTS.md`（≤8 KB 守卫）、`docs/wintask-test-performance-plan.md`、可能的新 ADR、`docs/README.md`。
- 步骤：1) 提交对比数据：当前“空闲工作集 ≤80 MB（目标 60 MB）”vs AOT 固定下限（模块/共享 63 + GC 下限 35 + 帧缓冲 8.5 + 其他原生）；给出 PrivateWS（空闲 86.8 MB，可设 ≤80 MB 目标）与总 WS 两套建议；2) 用户确认后更新规格/测试计划/AGENTS（如涉及）与 ADR；若维持原口径，记录差异接受与监测项；3) 未获决策前不改规格或用 PrivateWS 数字冒充原门禁通过。
- 验收：用户决策有记录；规格/ADR/索引一致；架构守卫与格式通过。
- 回滚：文档按原状态恢复（需用户确认）。

### AOT-M-12 最终全量验证、AOT 发布与收口（P2 / M / 依赖：AOT-M-02～AOT-M-11 实际实施项）

- [x] 状态：已完成（2026-12-29）
- 证据：Release 构建 0 警告/0 错误；format 通过；全量测试 667/667（Domain 33、Engine 251、Windows 146、UI Headless 214、Architecture 23）；黄金 75/75（0 px）、英文扫描/自检通过；漏洞审计 0 易受攻击包；AOT smoke 通过；最终 AOT `artifacts/publish/win-x64-aot-memory-final/WinTask.exe` 31,707,648 B SHA-256 `3325a332…98006`，`--version` 0.3.0、`--cli performance --json` ok；验证记录见 [链接](wintask-aot-memory-optimization-verification-2026-12-29.md)。
- 产物：`docs/wintask-aot-memory-optimization-verification-2026-12-29.md`（新建或本清单记录）、任务清单状态、最终 AOT 发布目录；必要时更新 `docs/README.md`。
- 步骤：1) 运行 §0.1 的 Release 构建、格式、全量测试、漏洞审计、黄金检查/英文扫描、AOT 冒烟与最终 AOT 发布；2) 隔离环境跑最终 AOT 空闲 60 s、full tour 90 s、cycle 45 s、性能页→进程页 15 s，汇总对照基线/目标与原始路径；3) 核对已完成任务证据，未实施/无收益/未验证项明确列出；4) 检查工作区只含本任务文件，按仓库规则提交（中文 `类型：描述`，只暂存本任务文件）；5) 输出收口摘要：改动与取舍、验证结果、未验证项、外部效应。
- 验收：全量门禁结果对应当前 HEAD；最终 AOT 字节数/SHA/`--version` 记录；验证记录与索引完整；未验证项如实列出。
- 回滚：按前序任务回滚；提交可按提交回退。

## 3. 证据模板与状态汇总

完成任务后在条目下追加：

```text
- 提交/文件：
- 命令：
- 结果：构建 [ ]；格式 [ ]；测试 [ ]；黄金 [ ]；AOT [ ]
- A/B：基线 WS/私有/PWS/GC堆/GC提交/LOH/碎片/uiTickP95 = …；改动 = …；原始路径 = …
- 功能/视觉等价：
- 未验证项：
- 回滚方式：
```

| 阶段 | 任务 | 状态 |
|---|---|---|
| 0 | AOT-M-01 | 已完成 |
| 1 | AOT-M-02、AOT-M-03、AOT-M-04 | 已完成（P0 perf-return/cycle 达标；full 残余见验证记录 §5） |
| 2 | AOT-M-05、AOT-M-06、AOT-M-07、AOT-M-08、AOT-M-09 | 已完成（M-06 保持 5；M-08 仅本地材料；M-09 无额外改动收益） |
| 3 | AOT-M-10、AOT-M-11、AOT-M-12 | 已完成（M-10 记录上游限制；M-11 用户维持总 WS 口径；M-12 667 测试/黄金 75/AOT 最终产物） |
