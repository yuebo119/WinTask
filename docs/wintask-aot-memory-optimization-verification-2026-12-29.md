# WinTask NativeAOT 生产版内存优化实施验证（2026-12-29）

> 配套 [优化方案 v1.0](wintask-aot-memory-optimization-plan.md) 与 [任务清单 v1.0](wintask-aot-memory-optimization-task-list.md)。本记录对应代码基线 `c43b0b8` 之后的实施提交与最终 AOT 产物；原始探针数据在 `artifacts/aot-mem/`（不入库）。

## 1. 结论摘要

| 项 | 结果 |
|---|---|
| 最终 AOT 产物 | `artifacts/publish/win-x64-aot-memory-final/WinTask.exe`，**31,707,648 字节**，SHA-256 `3325a3327aff78586ea37293b22e0a1502e5e33ca3970680710434701cd98006`；`--version` 输出 `WinTask 0.3.0`；`--cli performance --json` 返回 `ok=true`、`schemaVersion=1` |
| P0（性能页→进程页空闲 15 s） | **达标**：最终产物 WS **147.3** / 私有 **101.4** / PrivateWS **86.0** / GC 已提交 **33.1** / LOH **2.1 MB**（目标 ≤170 / ≤120 / ≤100 / ≤40 / ≤10）；基线 162.8–163.5 / 111.9–112.6 / 91.1–91.9 / 31.6 / 3.9–4.2 |
| 切页循环（3 轮 / 45 s） | **达标**：WS **157.7–158.0** / 私有 **111.4** / PrivateWS **95.6–96.0** / GC 已提交 **38.8** / LOH **2.4 MB**；基线 175.1–177.4 / 123.4–125.6 / 102.9–105.1 / 41.2–43.2 / 3.9 MB |
| 全页巡检（90 s） | 较基线明显下降（WS 214.6→**181.0**、私有 160.9→**132.9**、PrivateWS 140.6→**117.3**、GC 已提交 75.1→**57.9**、LOH 24.4→**15.4 MB**），但未达 P0 目标；残余已定位为 AwAUI 渲染/样式缓存与 LOH 保留（见 §4、§5） |
| 空闲 60 s | WS 149.5–150.8→**144.3–145.7**、私有 103.1–103.8→**99.8–101.6**、PrivateWS 86.9–88.2→**84.6–86.0**、GC 已提交 34.7–35.8→**33.5**、LOH 3.6→**2.2 MB**；P1 目标中总 WS ≤145 基本达到（145.7 接近），PrivateWS ≤82 / 私有 ≤98 未完全达到，受 AwAUI 64 MB 模块/共享页与 GC 下限约束 |
| 体验/回归 | 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；全量测试 **667/667 通过**（Domain 33、Engine 251、Windows 集成 146、UI Headless 214、Architecture 23）；黄金截图 **75/75 逐像素一致（0 px）**；`--check-english`、`--self-test` 通过；漏洞审计 0 易受攻击包；`WinTask.AotSmoke` 通过；UI tick P95 **0.05–0.07 ms**（一次首启异常样本 12.49 ms，复跑 0.07 ms，见 §6） |
| 指标口径（AOT-M-11） | 用户 2026-12-29 明确选择**维持总 WS ≤80 MB 口径**，不修改 `AGENTS.md`/测试计划；按任务要求记录差异接受与监测项（§4.4） |

## 2. 环境与 AOT-M-01 基线

- Windows 10 22H2 19045 x64、150% DPI、软件渲染 `--software`、标准权限、窗口 1240×800（默认）；隔离 `%LOCALAPPDATA%`，历史库副本 79,769,600 B（来自 `artifacts/analysis-20261229/probe-perf/data/WinTask/history/history.sqlite`），固定 `selectedPage=0`。
- 基线 AOT：`artifacts/publish/win-x64-aot-memory-baseline/WinTask.exe`（31,681,024 B，SHA-256 `6d171b1cdd7df5667556a7aa1648b5b5e73dbb52d0f870abdd12d06931dfc2e2`）及仅加 `perf-return` 探针模式的 `win-x64-aot-memory-baseline-probe`（31,681,024 B；探针不改变内存路径）。
- 基线原始数据：`artifacts/aot-mem/m01/`（各场景 JSON/TXT/JSONL 两轮）。汇总：

| 场景 | WS | 私有 | PrivateWS | GC 堆 | GC 已提交 | LOH | 碎片 | 模块 | UI tick P95 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| 空闲 60 s（两轮） | 150.8 / 149.5 | 103.8 / 103.1 | 88.2 / 86.9 | 25.4 / 25.4 | 35.8 / 34.7 | 3.6 / 3.6 | 1.9 / 1.9 | 115 | 0.04 / 0.05 |
| full 90 s（两轮） | 214.6 / 211.1 | 160.9 / 157.0 | 140.6 / 137.0 | 46.8 / 43.8 | 75.1 / 72.3 | 24.4 / 24.4 | 11.8 / 14.5 | 138 | 0.05 / — |
| cycle 45 s（两轮） | 175.1 / 177.4 | 123.4 / 125.6 | 102.9 / 105.1 | 34.9 / 39.3 | 43.2 / 41.2 | 3.9 / 3.9 | 1.9 / 4.0 | 138 | 0.06 / — |
| perf-return 24 s（两轮） | 163.5 / 162.8 | 112.6 / 111.9 | 91.9 / 91.1 | 18.8 / 18.6 | 31.6 / 31.6 | 3.9 / 4.2 | 16.2 / 16.5 | 138 | 0.06 / — |

说明：首次运行曾进入含 IME/GPU 注入模块的 138 模块状态（WS 194.5），更换为方案使用的 79.7 MB 历史库副本并重复后稳定在 115 模块基线；首轮异常数据保留在 `artifacts/aot-mem/baseline/idle-1.*` 供参考。

## 3. 实施内容

### 3.1 AOT-M-02 受控内存回收

- 新增纯策略类 `src/WinTask.Engine/MemoryReclaimPolicy.cs`：`WT_MEMORY_RECLAIM=0` 关闭，`auto`（默认）/`bg`（非阻塞）/`compact`（阻塞压缩）/`aggressive`（激进压缩）可选；默认冷却 **15 s**、分配增长阈值 **16 MB**（方案允许 15–30 s / 16–32 MB）；首次回收只按启动基线增长判断，不被首次冷却拦住。
- `Program.cs`：离开 Performance/History 后 3 s 调度 `PageLeft` 回收；既有非活动/最小化 idle trim 路径调用 `IdleInactive` 回收；活动窗口 `PageLeft` 用 `CompactOnce + GC.Collect(2, Forced, blocking:false, compacting:true)`，非活动/最小化/隐藏用阻塞压缩；GC 在独立后台线程执行，保留 `host.TrimMemory(aggressive:true)`；模态/更新/关闭/退出中跳过；`WT_MEMORY_RECLAIM=0` 回到基线行为。
- `DesktopBootstrap`/`DesktopProbe`：输出 `memoryReclaimCount`、模式、动作、原因、耗时、前后 GC committed/heap/fragmentation/LOH/allocated/gen2 字段（TXT + JSON）。
- 测试：`MemoryReclaimPolicyTests` 7 项（活动/非活动动作、增长阈值、冷却、禁用/阻断不消耗配额、模式解析、缺失基线等）。

### 3.2 AOT-M-03 切页释放页面组件与状态

- `ShellPage.BuildContent` 记录当前页，离开页面时释放非当前页的组件引用（`ProcessPage` 始终保留）；`PerformancePage.OnUnmount` 清空 `_resourceCache` 字典、`_liveResources`/`_liveResourcesById`/`_liveSnapshot`/`_liveUi`/`_liveHardware`/`_liveCurrent`/`_liveStructureKey`/`_liveUpdaters`/`_statsCardRefresh`/`_resourceItemRefs`/`_resourceRects` 并解除 `SnapshotUiRefreshed` 订阅；`HistoryPage` 仍通过 `AppModel.ReleaseHistoryPageState` 释放页面负载。
- 新增 Headless 测试：`ShellPage_releases_performance_and_management_pages_on_leave_and_keeps_process_page_cached`、`ShellPage_releases_history_page_component_and_payload_on_leave_and_rebuilds_on_return`。
- AOT-M-04 三组 A/B（同一数据/命令，full 90 s）：

| 变体 | WS | 私有 | PrivateWS | GC 堆 | GC 已提交 | LOH | 回收次数 |
|---|---:|---:|---:|---:|---:|---:|---:|
| 基线 | 214.6 | 160.9 | 140.6 | 46.8 | 75.1 | 24.4 | — |
| 仅 M-02 | 215.1 | 160.8 | 140.5 | 39.5 | 76.5 | 28.0 | 2 |
| M-02 + M-03 | 194.9 | 140.8 | 120.5 | 36.9 | 59.0 | 15.4 | 2 |

结论：M-02 在 full 场景被后续页面分配抵消，单独收益主要在 LOH/堆清理；M-03 是 P0 的主要释压来源；两者组合后 perf-return 159.5/108.6/88.0、cycle 174.8/122.5/102.6。后续通过 M-05/M-07 与默认门槛（15 s/16 MB）进一步降至最终值（§4）。

### 3.3 AOT-M-05 渲染渐变行缓存预算

`Program.cs` `UseRenderCacheOptions` 新增 `MaxGradientRowCacheBytes`：

| 变体（full 90 s） | WS | 私有 | PrivateWS | GC 已提交 | LOH | uiPaintP95 |
|---|---:|---:|---:|---:|---:|---:|
| 未设（默认 16 MB，即 M-02+M-03） | 194.9 | 140.8 | 120.5 | 59.0 | 15.4 | 0.91 |
| 4 MB | 190.8 | 136.8 | 116.4 | 56.2 | 15.4 | 0.93 |
| 2 MB | 194.2 | 140.7 | 119.8 | 58.4 | 15.4 | 0.97 |

2 MB 相对 4 MB 无进一步内存收益，`uiPaintP95` 升高（约 4–10%，个别 cycle 样本 0.75 vs 0.68）；**保留 4 MB**，Glyph 2 MB / RasterImage 4 MB 不变。

### 3.4 AOT-M-06 GC 参数

- `ConserveMemory=5`（保留）vs `7` / `9`：full 90 s 的 WS/GC 已提交差异在 1–3 MB 噪声范围（7：193.4/58.4；9：180.1/55.6 与 M-05/M-07 混合构建；5 最终完整构建：181.0/57.9），GC 暂停次数/时长未改善，UI tick 无回退；无稳定 ≥收益，**保持 5**。

### 3.5 AOT-M-07 性能页额外模块/原生堆归因与按需初始化

- 归因（`artifacts/aot-mem/m07/mods-*.txt`，外部 PowerShell 采样）：进入性能页新增 **23 个模块**，全部在返回进程页后常驻：D3D12/DXCore/NVIDIA（`D3D12Core.dll`、`d3d12.dll`、`dxcore.dll`、`D3DSCache.dll`、`nvppex.dll`、`nvspcap64.dll` 等）、蓝牙 WinRT 栈（`BiWinrt.dll`、`BthRadioMedia.dll`、`Windows.Devices.Bluetooth/Enumeration/Radios.dll`、`bthprops.cpl` 等）、网络/防火墙（`Windows.Networking*.dll`、`FirewallAPI.dll`、`fwbase.dll`、`NL7Data0804.dll`、`MSWB70804.dll`、`StructuredQuery.dll` 等）与 SetupAPI（`Setupapi.dll`、`DEVOBJ.dll`、`drvstore.dll`）。
- 实施：
  1. `IHardwareInfoSource.ReadOverviewAsync` + `HardwareService.GetOverviewAsync`：性能页概览走纯 DXGI（不调用 `D3D12CreateDevice`/D3D11 特性级别探测）；硬件详情打开或详情刷新时走详细路径补齐 `DirectXVersion`。
  2. `BatteryProbe.Read`：`GetSystemPowerStatus` 报告 `BatteryFlag==128`（无系统电池）时跳过 SetupAPI 电池类枚举。
  3. 蓝牙：`WinRtBluetoothCollector` 在进入 WinRT 前检查 `HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Radios` 是否存在本地无线电记录；无记录直接返回 `Unavailable`（与无适配器结果一致），不加载 WinRT 栈；读取失败时保守回退 WinRT。
- 结果（full 90 s，相对 M-02+M-03+M-05 4 MB 的 190.8/136.8/116.4）：**WS 181.7 / 私有 131.2 / PrivateWS 114.7 / 模块 138→117**，减少约 **9.1 MB WS / 5.6 MB 私有**，超过 ≥5 MB 验收；`Hardware_overview_collects_standard_permission_details` 详细路径集成测试通过（DirectX 版本仍返回）；`Hardware_service_overview_uses_fast_path_and_detailed_read_uses_runtime_probe` 通过。性能页首次加载延迟未新增同步阻塞（概览采集仍为后台异步，DXGI 路径更轻）。

### 3.6 AOT-M-08 AwAUI 大数组/帧掩码上游复现材料

- 反编译 AwAUI 0.3.25 `AwAUI.Render.Raster.RasterContext` 确认：`_frameMasks` 为 `List<float[]>` 池；`ReleaseFrameMasks()` 仅在空闲帧 >60 或池内 float 总数 > **4,194,304**（16 MiB）时移除闲置数组，活跃/分层缓存的掩码保留；`ClipPath` 对非圆角路径按 `Width*Height` 调用 `RentFrameMask` 申请大 `float[]`。`GradientRowCache` 默认 `MaxBytes=16,777,216`，可通过 `MaxGradientRowCacheBytes` 配置，已由 M-05 设为 4 MB。
- 复现数据：AOT full 90 s 在显式回收后 LOH 仍为 **15.4–16.4 MB**，而 cycle 45 s 为 **2.4 MB**；Release full 实例 GCDump（`artifacts/aot-mem/m08/relfull.gcdump`）显示 GC 堆存活 36.6 MB，其中 `Single[] >1 MB` 4 个共 3,686,168 B、`Byte[] >1 MB` 1 个 1,048,600 B，无 WinTask 页面级大数组残留。
- 上游反馈草稿要点（已保存在 `artifacts/aot-mem/upstream/feedback-draft.md`，未向外发送）：建议 `RasterContext` 帧掩码池可配置上限/使用更小元素类型或按需释放，并在 `UIHost.TrimMemory(aggressive:true)` 时压缩梯度行/图层/样式布局缓存；本次不修改 AwAUI 源码/包 DLL，不提交上游 issue（需用户单独授权）。

### 3.7 AOT-M-09 历史/性能页瞬时数组与状态持有审计

- 审计 `HistoryPage`（仅 `_warnCardRef/_warnTipRefs`，`OnUnmount` 清空）、`AppModel.History`（`ReleaseHistoryPageState` 已清空 frames/compare/sparklines/replay 并使代次失效）、`ChartAreaView`（`OnUnmount` 清 `_styles`/`_tipLines`/`_rootNode`）、`PerformancePage`（M-03 已清全部 live/cache/ref/updater 字段）、`PerformanceHistory`（有界环，无静态大缓存）后，未发现额外页面外持有大数组的路径；M-02/M-03 已覆盖离开后的回收。
- 3 轮 cycle 最终数据无单调增长：cycle-1 157.7 / cycle-2 158.0（基线 175.1 / 177.4）；结论：无额外代码改动收益，保留现有释放逻辑并由 M-02 承担回收。

### 3.8 AOT-M-10 非活动/最小化/隐藏态评估

- `--background --software` 启动探针（`artifacts/aot-mem/m10/`）：最小化启动未创建窗口首帧渲染资源，WS 71.8 / 私有 45.8 / PrivateWS 40.8 / GC 已提交 26.0 / LOH 1.5 MB / 70 模块；`host.TrimMemory` 前后 WS 70.6→70.6。
- 反编译 `AwAUI.UI.UIHost.TrimMemory`：仅调用 `_backend.TrimMemory(aggressive)`、`TextEngine.ClearCaches()` 与 `Root.Images.ClearRetained()`；`SoftwareRenderBackend` 未重写 `TrimMemory`（基类空实现），软件 DIB/帧缓冲无公开释放 API；没有安全公开 API 可在已渲染窗口最小化/隐藏后释放 DIB。结论：记录 AwAUI 上游限制，不接入非公开/反射接口，不改代码。

### 3.9 AOT-M-11 指标口径决定

- 2026-12-29 用户明确选择**维持总 WS ≤80 MB**（不改为 PrivateWS）；因此不修改 `AGENTS.md`、`docs/wintask-test-performance-plan.md`、ADR 与门禁口径。
- 差异接受与监测项（记录）：本机 AOT 固定下限为模块/共享页约 63 MB + GC 下限约 33–35 MB + 软件 DIB 8.5 MB + 其他原生约 40–50 MB，总 WS ≤80 MB 在当前 `AwAUI + NativeAOT + 软件渲染` 架构下不可达；最终空闲总 WS 144.3–145.7 MB、私有 99.8–101.6 MB、PrivateWS 84.6–86.0 MB，继续将总 WS/PrivateWS/GC 已提交/LOH 作为观测项并保留在探针输出；后续如调整口径需用户书面决定并同步规格/ADR。

## 4. 最终目标对照

| 场景 | 指标 | 基线 | 最终 | P0/P1 目标 | 判定 |
|---|---|---:|---:|---:|---|
| perf-return 24 s | WS / 私有 / PrivateWS / GC 已提交 / LOH | 162.8–163.5 / 111.9–112.6 / 91.1–91.9 / 31.6 / 3.9–4.2 | **147.3 / 101.4 / 86.0 / 33.1 / 2.1** | ≤170 / ≤120 / ≤100 / ≤40 / ≤10 | **P0 达标** |
| cycle 45 s | 同上 | 175.1–177.4 / 123.4–125.6 / 102.9–105.1 / 41.2–43.2 / 3.9 | **157.7–158.0 / 111.4 / 95.6–96.0 / 38.8 / 2.4** | ≤170 / ≤120 / ≤100 / ≤40 / ≤10 | **P0 达标** |
| full 90 s | 同上 | 214.6 / 160.9 / 140.6 / 75.1 / 24.4 | **181.0 / 132.9 / 117.3 / 57.9 / 15.4** | 不高于基线，结束后 15 s 达 P0 | 显著下降；**未达 P0**（AwAUI 保留缓存/LOH，见 §5） |
| idle 60 s | WS / 私有 / PrivateWS | 149.5–150.8 / 103.1–103.8 / 86.9–88.2 | **144.3–145.7 / 99.8–101.6 / 84.6–86.0** | P1：WS ≤145 / 私有 ≤98 / PrivateWS ≤82 | WS 基本达标；私有/PrivateWS 未完全达标（固定下限） |
| 全场景 | UI tick P95 / 切页 / 排序 / 滚动 | — | UI tick **0.05–0.07 ms**；layout/paint 无回退；黄金 75/75 一致 | UI tick ≤4 ms、切换 ≤50 ms、回退 ≤10% | 体验无回退（一次首启异常见 §6） |

说明：最终产物复跑（`artifacts/aot-mem/final2/`）perf-return=147.3/101.4/86.0/18.8 GC 堆/33.1 GC 已提交/2.1 LOH；full=181.0/132.9/117.3/36.5/57.9/15.4；先前同代码 `final/` 两轮数据见 §3。full 场景在 `--probe-no-gc` 报告时自然 GC 时机会影响 GC 堆，故表中同时给出已提交/LOH 作为更稳定判据。

## 5. 残余、边界与未验证项

1. **full 90 s 未达 P0 目标**：主要来自 AwAUI 渲染/样式/分层缓存存活与 LOH 中帧掩码/大数组保留（§3.6）；M-08 只能整理材料，不能改 AwAUI 源码。最终 full 相对基线已下降 WS 33.6 MB、私有 28 MB、GC 已提交 17.2 MB、LOH 9 MB。
2. **P1 空闲目标**：PrivateWS 84.6–86.0 MB 未降到 ≤82，私有 99.8–101.6 MB 未降到 ≤98；固定下限（模块/共享页、GC 下限、软件 DIB、AwAUI/渲染/字体/原生余量）决定进一步下降需要 AwAUI 上游或改变架构（如 D3D11/更小帧缓冲），不在允许范围。
3. **AOT-M-11 维持总 WS 口径**：总 WS ≤80 MB 当前架构不可达，已按用户选择保留原口径并记录差异接受/监测项，未修改公开规格。
4. **AOT-M-10**：已渲染软件 DIB 在最小化/隐藏后释放无公开 API；未使用反射/非公开接口。
5. **环境未验证**：Win11 23H2+、管理员 ETW 实时流、100–200% DPI、7 天 soak、指定物理基准机正式性能门禁（沿用既有验证记录中的环境限制）。
6. **首启异常样本**：最终产物首次 perf-return 运行 `uiTickCount=14`、一次 12.49 ms 样本导致 P95 12.49 ms；冷却后复跑 `uiTickCount=7`、P95 0.07 ms；同代码先前两轮为 0.06–0.07 ms。归类为主机调度/首次扫描抖动，未改断言；后续性能门禁应使用预热后样本。

## 6. 验证命令与结果

| 检查 | 命令 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build WinTask.slnx -c Release --no-restore` | 0 警告 / 0 错误 |
| 格式 | `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1` | **667/667 通过**，0 失败 0 跳过 |
| 漏洞审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive` | 无易受攻击包 |
| 英文扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` | 通过 |
| 黄金自检 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --self-test` | 通过 |
| 黄金对照 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check artifacts/golden-pkg-clean` | **75/75 逐像素一致（0 px）** |
| AOT 冒烟 | `dotnet publish tests/WinTask.AotSmoke/WinTask.AotSmoke.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-smoke-memory` + 运行 | `WinTask AOT smoke passed` |
| 最终 AOT | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64-aot-memory-final` | 31,707,648 B，SHA-256 `3325a332…98006`，`--version`/`--cli performance --json` 通过 |

探针命令（隔离数据目录；每次运行使用 `artifacts/analysis-20261229/probe-perf/data/WinTask` 的 settings+history 副本）：

```powershell
# idle 60 s / full 90 s / cycle 45 s / perf-return 24 s
$exe = 'artifacts/publish/win-x64-aot-memory-final/WinTask.exe'
& $exe --software --probe-tour=perf-return --probe-seconds 24 `
  --probe-json artifacts/aot-mem/final2/perfreturn.json --probe-output artifacts/aot-mem/final2/perfreturn.txt `
  --probe-samples artifacts/aot-mem/final2/perfreturn.jsonl --probe-sample-ms 1000 --probe-no-gc
```

## 7. 回滚方式

- 关闭受控回收：设置环境变量 `WT_MEMORY_RECLAIM=0`（其余行为保持原样）；或回退 `Program.cs`/`DesktopBootstrap.cs`/`MemoryReclaimPolicy.cs` 改动。
- 回退页面释放：恢复 `ShellPage.ReleasePageCacheFor` 调用与 `PerformancePage.OnUnmount` 清理字段；保留回归测试。
- 回退渲染预算：删除 `options.MaxGradientRowCacheBytes = 4MB`。
- 回退硬件按需初始化：恢复 `HardwareInfoSource` 概览直接调用详细探测、Bluetooth 注册表预检与电池无电池短路（需一并恢复 `IHardwareInfoSource` 默认方法/`HardwareService` 概览路径及相应测试）。
- 文档按提交回退；AOT 产物重新发布。
