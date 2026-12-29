# WinTask NativeAOT 生产版内存优化方案 v1.0

| 项目 | 内容 |
|---|---|
| 状态 | 建议 / 待实施（2026-12-29；基线测量已完成，代码优化尚未实施） |
| 日期 | 2026-12-29 |
| 适用范围 | WinTask 0.4.0 NativeAOT 生产版真实 GUI 内存（Windows 10 22H2 x64 起） |
| 代码基线 | `45ee4b8`；生产测量产物 `artifacts/publish/win-x64-production-20261229/WinTask.exe`（31,681,024 B，SHA-256 `74ca5856853e5a864be226d19351d60931f715065d336d2c4f166ab30b1f41bc`） |
| 关联文档 | [真实 GUI 内存优化方案](wintask-gui-memory-optimization-plan.md)、[真实 GUI 内存验证记录](wintask-gui-memory-verification-2026-12-28.md)、[ADR-0063](adr/0063-software-renderer-default-and-memory-baseline.md)、[ADR-0064](adr/0064-awaui-subpackage-and-style-governance.md)、[任务清单](wintask-aot-memory-optimization-task-list.md) |
| 任务编号 | AOT-M-01 ～ AOT-M-12（见 [任务清单](wintask-aot-memory-optimization-task-list.md)） |

## 1. 结论摘要

1. **NativeAOT 生产版仍是当前主目标，不再把 Release 框架依赖构建计入基线。** 当前 AOT 生产实例（PID 33384）在访问性能页并切回进程页后，外部 WS 约 214–218 MB、私有提交约 161–164 MB、界面“内存”列（Private Working Set）约 141–144 MB；同一构建族全新进程页空闲约 WS 146.9 MB / 私有提交 102.1 MB / PrivateWS 86.8 MB。
2. **当前高出的约 68–72 MB WS 中，GC 堆/已提交段约 +43 MB 是最大来源。** AOT 全页巡检实测 GC 已提交 72.2 MB、堆 44.0 MB、LOH 26.0 MB、碎片 10.2 MB；离开页面并经历回收后降到 35.4 MB 提交 / 22.8 MB 堆 / 4.0 MB LOH，说明大部分是**可回收的页面临时对象与 LOH 大数组/碎片**，不是必须常驻。
3. **切回进程页后不回落，是策略而非泄漏。** 当前 `ScheduleIdleTrim` 只在窗口非活动时执行，`ApplyIdleTrim` 只调用 `host.TrimMemory(aggressive: true)`，明确**不执行 GC/LOH 压缩**；活动窗口空闲时没有机制触发回收。另 `ShellPage` 缓存了访问过的页面组件实例，`PerformancePage.OnUnmount` 仍保留多处字段。
4. **固定成本与可优化项要分开。** AOT 全新空闲的组成约为：模块映像 54.1 MB、非模块共享映射 9.0 MB、GC 已提交 34.5 MB、软件帧缓冲 8.5 MB、其他原生/私有约 39.9 MB。模块/字体/ICU 共享页与帧缓冲大多不可由应用直接压缩；真正可争取的是 **GC 提交/LOH 回收、页面缓存释放、AwAUI 渲染缓存预算、性能页额外模块/原生堆**。
5. **80 MB 总工作集（WS）在当前架构下不可达。** 仅模块/共享映射（约 63 MB）+ GC 下限（约 35 MB）+ 软件帧缓冲（8.5 MB）已超过 100 MB。本方案建议把空闲门禁改为 **Private Working Set** 口径（目标 ≤80 MB，分阶段验证），总 WS 以“较基线下降且无回退”为验收；该指标口径变更需用户拍板并按仓库规则补 ADR（AOT-M-11）。

## 2. 实测基线

### 2.1 测量条件

- 主机：Windows 10 22H2 x64（10.0.19045）、150% DPI（客户区物理像素约 1860×1200；当前用户窗口调整为 1731×1231 时帧缓冲约 8.1 MB）、标准权限、软件渲染（ADR-0063）。
- 数据：隔离 `%LOCALAPPDATA%` + 真实历史库副本（约 79.7 MB）；AOT 与 Release 对照均使用隔离数据目录。
- 采样：`WinTask.exe --software --probe-json/--probe-output/--probe-samples ...`；空闲 60 s 使用 `--probe-no-gc`；强制 GC 对照不传 `--probe-no-gc`；全页巡检 `--probe-tour=full --probe-seconds 90`。
- 原始产物保存在本机 `artifacts/analysis-20261229/`（不入库）；历史对照数据来自 `artifacts/evidence/` 与 `artifacts/m0/long-final/`。
- **说明**：AOT 60 s 空闲基线采集自 `win-x64-apps-unified`（2026-12-29 02:42 构建）；当前生产产物由 `45ee4b8` 在 10:04 重新发布（该提交只清理未使用包引用与文档，未改内存路径）。最终实施完成后必须用当前 HEAD 重新执行 AOT-M-01 基线复测。

### 2.2 基线对照

| 场景 | WS | 私有提交 | PrivateWS（界面口径） | GC 堆 | GC 已提交 | LOH | 碎片 | 线程 / 句柄 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| AOT 生产版，进程页空闲 60 s（隔离真实库） | 146.9 MB | 102.1 MB | 86.8 MB | 17.8 MB | 34.5 MB | 3.4 MB | 5.3 MB | 44 / 1049 |
| AOT 空闲 60 s + 退出前强制 GC 对照 | 145.1→145.8 MB | 101.0→101.5 MB | 85.4 MB | 12.3 MB（GC 后存活） | 34.3→34.7 MB | 3.2 MB | 1.6 MB | — |
| AOT 旧产物，真实库 full tour 48 s（历史开启） | 212.3 MB | 165.0 MB | 144.1 MB | 44.0 MB | 72.2 MB | 26.0 MB | 10.2 MB | 49 / 1157 |
| AOT 旧产物，3 轮切页循环 45 s（离开页面后） | 164.4 MB | 116.0 MB | 96.1 MB | 22.8 MB | 35.4 MB | 4.0 MB | 2.2 MB | 51 / — |
| AOT 旧产物，10 分钟真实库 full tour 长跑 | 162.9 MB | 120.0 MB | 98.7 MB | 15.5 MB | 39.3 MB | 3.2 MB | 1.7 MB | 44 / 1130 |
| **当前 AOT 生产实例（PID 33384，访问性能页后切回进程页）** | **214.1 MB**（后续采样 217.5 MB） | **161.2 MB**（后续 163.9 MB） | **141.0 MB**（界面显示 144.4 MB） | 约 77.9 MB（GC 大区域合计） | — | — | — | 47 / 1248 |
| Release 框架依赖构建，空闲 60 s（参考，不作为目标） | 222.0 MB | 123.4 MB | 106.8 MB | 18.2 MB | 34.6 MB | 3.5 MB | 1.6 MB | 50 / 1188 |
| Release 框架依赖构建，full tour 90 s 后（参考） | 286.8 MB（末样本 300.7 MB） | 171.9 MB（末样本 180.2 MB） | 149.7 MB（末样本 156.9 MB） | 58.9 MB | 71.6 MB | 27.4 MB | 3.4 MB | 54 / 1307 |

说明：

- 界面的“内存”列使用 **Private Working Set**（`ProcessMetricsTracker` 取 `raw.PrivateWorkingSetBytes`）；外部管理器看到的 Working Set 还包含共享/文件页，两者不可混用。
- Release 数据仅用于解释构建差异（当前已切换为 AOT 生产二进制）；不把 Release 的内存目标倒推给 AOT。
- 强制 GC 对照表明 AOT 在低堆水位时 GC 已提交最低约 34.5 MB，单纯调用 GC 不会把基线继续压到 30 MB 以下；但高水位（72–78 MB）存在可回收空间，需通过 AOT-M-02 实测确认。

### 2.3 内存分布（AOT 全新空闲，WS 145.9 MB）

| 分区 | 大小 | 占 WS | 组成与依据 |
|---|---:|---:|---|
| 模块映像 WS | 54.1 MB | 37.1% | WinTask.exe 17.2 MB（映像 30.7 MB）、SogouPY.ime 7.4 MB、Windows/系统 DLL 约 29.5 MB；115 个模块 |
| 非模块共享映射 WS | 9.0 MB | 6.2% | 字体、ICU、StaticCache 等文件映射的驻留页 |
| GC 堆（已提交） | 34.3 MB | 23.5% | 探针 `gcCommitted=34.5 MB`；堆 17.8 MB、强制 GC 后存活 12.3 MB、LOH 3.4 MB、碎片 5.3 MB |
| 软件帧缓冲 DIB | 8.5 MB | 5.8% | 1860×1200×4，150% DPI 软件渲染目标 |
| 其他原生/私有 WS | 39.9 MB | 27.4% | 余量：进程堆、AwAUI 渲染缓冲/GDI/字体、IME、SQLite、系统组件等（未逐分配器拆分） |
| **合计** | **145.9 MB** | **100%** | `memmap-aot` 与探针 `workingSetMb=146.9` 相互印证 |

私有提交 102.0 MB 的近似拆分（`VirtualQueryEx` + 探针）：

| 子项 | 大小 | 说明 |
|---|---:|---|
| GC 已提交 | 34.5 MB | 含堆、LOH、保留/空闲段 |
| 帧缓冲 DIB | 8.5 MB | 软件渲染窗口目标 |
| 线程栈 | 0.65 MB | 48 线程的已提交栈页，远小于常被误判的开销 |
| 其他 `MEM_PRIVATE` 原生 | 约 50.0 MB | 进程堆/AwAUI 缓冲/系统组件/IME/SQLite 等余量 |
| 其他私有提交 | 约 8.4 MB | pagefile-backed/COW 等未计入 `MEM_PRIVATE` 的私有提交 |
| **合计** | **102.0 MB** | 与探针 `privateMb=102.1` 一致（近似） |

### 2.4 访问性能页后的增量分布（当前 AOT 生产实例，WS 214.1 MB）

| 分区 | 当前 | 全新空闲 | 增量 | 说明 |
|---|---:|---:|---:|---|
| GC 堆/已提交（大区域合计） | 77.9 MB | 34.3 MB | **+43.6 MB** | 36.3 + 29.0 + 12.6 MB 三个 `MEM_PRIVATE` 大区域；与 full tour 的 GC 已提交 72.2 MB、LOH 26 MB 一致 |
| 模块映像 WS | 65.1 MB | 54.1 MB | **+11.0 MB** | 150 个模块（+35）；WinTask.exe 20.2 MB（+3.0 MB），其余为图形/字体/硬件探测相关模块 |
| 非模块共享映射 WS | 12.1 MB | 9.0 MB | +3.1 MB | 访问性能页后文件映射驻留增加 |
| 其他原生/私有 WS | 50.7 MB | 39.9 MB | **+10.8 MB** | 额外硬件/GPU 探测路径的原生堆与缓存 |
| 软件帧缓冲 DIB | 8.1 MB | 8.5 MB | −0.4 MB | 用户将窗口调整为 1731×1231 |
| **合计** | **214.1 MB** | **145.9 MB** | **+68.2 MB** | 私有提交同期 +59.3 MB，PrivateWS +54.8 MB |

2.2 节与 2.4 节的 GC 数据共同说明：

- 性能页访问期间 GC 堆从约 34.5 MB 涨到 72–78 MB，LOH 从 3 MB 级涨到约 26 MB；
- 离开页面并让回收发生时，GC 已提交可以回落到约 35.4 MB、LOH 回落到约 4 MB、堆回落到约 22.8 MB，对应 WS 从 212 MB 降到 164 MB、私有提交从 165 MB 降到 116 MB、PrivateWS 从 144 MB 降到 96 MB；
- 当前生产实例切回进程页后仍维持 214–218 MB，说明**回收没有被触发/完成**，以及页面组件缓存/渲染缓存可能仍持有部分对象。

### 2.5 对象类型线索（Release 旧实例 GCDump，非 AOT 定论）

对旧 Release 实例的托管堆快照（存活约 39.3 MB）用于定位缓存类型，**仅作为 AwAUI/WinTask 分配线索，不作为 AOT 绝对值**：

| 类型/程序集 | 存活大小 | 线索 |
|---|---:|---|
| `System.Single[]` | 10.1 MB | WinTask 源码无 `float[]` 分配；来自 AwAUI 渲染内部（反编译 `RasterContext.RentFrameMask` / 渐变与栅格池使用 `float[]`，推断与全窗口/大圆角裁剪掩码有关） |
| `System.String` | 5.3 MB | UI 文本、路径、样式/本地化字符串 |
| `System.Byte[]` | 2.1 MB | 图像、字形、数据缓冲 |
| `AwAUI.Css` | 5.7 MB | CSS 规则、计算样式与匹配缓存 |
| `AwAUI.Render` / `AwAUI.UI` / `AwAUI.Layout` / `AwAUI.Text` | 约 9.7 MB | GlyphMask、渲染盒、布局节点、文本布局缓存 |
| `WinTask.Domain` / `Engine` | 约 2.2 MB | 数据模型、历史聚合等 |
| 其他 | 约 7.9 MB | 字典、数组与运行时对象 |

## 3. 根因与约束

### 3.1 根因

| 编号 | 根因 | 证据 | 判断 |
|---|---|---|---|
| R1 | 活动窗口没有托管堆回收机制；离开页面只清渲染缓存，不触发 GC/LOH 压缩 | `Program.cs` `ScheduleIdleTrim` 仅 `!window.IsActive` 才执行；`ApplyIdleTrim` 注释明确不执行 GC；m1-on 与 m4-cycle 的 GC 提交/LOH 差异 72.2→35.4 MB、26.0→4.0 MB | **已确认** |
| R2 | `ShellPage` 永久缓存各个页面组件实例 | `ShellPage.cs` `_performancePage` / `_historyPage` / `_servicesPage` 等字段 `??=` 后不在切页时置空；`PerformancePage.OnUnmount` 清理不完整 | **代码事实**；保留对象量需 AOT-M-03 实测 |
| R3 | AwAUI 渲染/大数组缓存随页面图表增长 | 反编译 `RasterContext`：`_frameMasks` 可容纳约 4,194,304 个 `float`（约 16.8 MB）；`GradientRowCache` 默认上限 16 MB；`RenderCacheOptions` 当前未设置 `MaxGradientRowCacheBytes`；性能页 LOH 26 MB | **机制确认，单类占比待 AOT-M-05/AOT-M-08 实测** |
| R4 | 性能页首次访问加载额外模块与原生堆 | 当前生产实例 150 模块 vs 空闲 115；模块 WS 65.1 vs 54.1；其他原生 WS +10.8 MB；WinTask.exe 驻留页 +3 MB | **已实测**；具体模块归属待 AOT-M-07 归因 |
| R5 | AOT 空闲 GC 已提交高于存活 | 空闲 GC 已提交 34.5 MB / 强制 GC 存活 12.3 MB；强制 GC 后已提交仍 34.7 MB | **已确认**；可回收空间与策略待 AOT-M-06 A/B |
| R6 | 固定成本：模块/字体共享页、帧缓冲与 GC 下限 | AOT 空闲：模块 54.1 + 共享映射 9.0 + 帧缓冲 8.5 + GC 34.5 ≥ 106 MB（未含其他原生 50 MB） | **已确认**；决定 80 MB WS 不可达 |

### 3.2 非根因（本方案不改）

- 历史库文件大小（约 79 MB 磁盘）不等于常驻内存；60 s 空闲开/关历史只差约 2 MB。
- SQLite 页缓存已限制为每连接 2 MB；历史查询 A/B 表明继续调小会明显增加 P95 延迟，不作为内存优化项。
- 元数据缓存（约 310 条）与图标缓存（约 29 个）当前占用很小；线程栈仅 0.65 MB。
- 不修改 AwAUI 源码；不切换 D3D11；不调用 `EmptyWorkingSet`；不在活动前台做阻塞式完整 GC（违反既有 UI 流畅度约束）。

## 4. 目标与验收标准

| 阶段 | 场景 | 基线 | 验收目标 |
|---|---|---|---|
| P0（AOT-M-02/03/04） | 访问性能页后切回进程页并空闲 15 s（活动或非活动窗口均需覆盖） | 当前实例 WS 214–218 MB / 私有 161–164 MB / PWS 141–144 MB / GC 已提交约 72–78 MB | **WS ≤170 MB、私有 ≤120 MB、PrivateWS ≤100 MB、GC 已提交 ≤40 MB、LOH ≤10 MB**；不得比全新空闲基线回退（回退 >10% 判失败） |
| P1（AOT-M-05～09） | AOT 全新进程页空闲 60 s | WS 146.9 MB / 私有 102.1 MB / PWS 86.8 MB / GC 已提交 34.5 MB | 目标 **PWS ≤82 MB、私有 ≤98 MB、WS ≤145 MB**（每项改动单变量 A/B；未达到须记录原因并保留无回退版本） |
| 体验/正确性门禁 | 全部改动 | 现行预算 | `dotnet format --verify-no-changes`、Release 构建 0 警告/0 错误、全量测试通过、黄金截图逐像素一致（或经人工审查更新基线）、`uiTickP95Ms ≤4 ms`、切页 ≤50 ms、无陈旧数据/旧请求回写；AOT 发布冒烟通过 |
| 指标口径（AOT-M-11） | 产品性能门禁 | `AGENTS.md`/`wintask-test-performance-plan.md` 当前以“空闲工作集 ≤80 MB（目标 60 MB）”表述 | 用户确认是否改为 Private Working Set ≤80 MB（目标 ≤75/80）；若变更，同步测试计划、规格与 ADR；未决策前不改公开规格 |

说明：上述 P0 目标来自已有 AOT `m4-cycle` 实测（164.4 MB WS / 116.0 MB 私有 / 96.1 MB PWS / GC 35.4 MB），不是理论外推；P1 为基于该基线进一步收敛的待验证目标。

## 5. 优化方案与任务映射

| 任务 | 优先级 | 内容 | 预期收益 | 风险 / 回滚 |
|---|---|---|---|---|
| AOT-M-01 | P0 | 固化当前 HEAD 的 AOT 基线、探针命令与证据记录 | 无运行时收益；保证后续 A/B 可复现 | 仅文档/验证，无生产改动 |
| AOT-M-02 | P0 | 页面离开/idle 时受控后台 GC + LOH 压缩 | **35–50 MB WS/私有/PWS**（当前高水位回落至 m4-cycle 的约 164/116/96 MB） | 可能引入 GC 暂停/GC 次数增加；用开关/环境变量回滚，只在离开重页面或非活动时触发，限制频率与最小分配阈值 |
| AOT-M-03 | P0 | 切页释放 `PerformancePage` 等页面组件与状态字段 | 5–15 MB（与 AOT-M-02 有重叠，需单变量测量） | 返回页面重建耗时上升；保留 `ProcessPage` 缓存、延迟释放，若切页 >50 ms 撤回或改为延迟 5 s |
| AOT-M-04 | P0 | P0 联合 A/B 验证、体验/回归门禁 | 无额外收益；形成可复核证据 | 仅测试/文档 |
| AOT-M-05 | P1 | 设置 `MaxGradientRowCacheBytes` 2–4 MB（当前未设，默认 16 MB） | 4–12 MB（LOH/图表页内存） | 渐变重复计算可能增加 paint 时间；若绘制 P95 回退 >10% 则恢复 8 MB/默认 |
| AOT-M-06 | P1 | AOT GC 参数 A/B（`ConserveMemory` 5→7/9、LOH compaction、必要时的堆上限） | 5–20 MB（回收空闲已提交 34.5 vs 存活 12.3 的差额，需实测） | GC 次数/暂停/CPU 回退；逐项 A/B，不可回退则保留 5 |
| AOT-M-07 | P1 | 性能页额外模块/原生堆归因与按需初始化 | 5–10 MB | 可能影响性能页首次数据就绪/GPU 指标真实性；只延迟非关键路径并保留语义 |
| AOT-M-08 | P1 | AwAUI 大数组/帧掩码/缓存最小复现与上游反馈材料（不改 AwAUI 源码） | 潜在 10–15 MB LOH（需 AwAUI 上游版本） | 不在本仓库修改 AwAUI；升级依赖需独立 ADR/锁文件/测试 |
| AOT-M-09 | P1 | 历史/性能页瞬时数组、回放与页面状态持有审计 | 0–10 MB（确认是否仍有 Retained 引用） | 纯审计或小范围释放；不影响功能 |
| AOT-M-10 | P2 | 非活动/最小化/隐藏态渲染缓存与帧缓冲回收评估 | 0–8 MB（仅非活动态有效） | AwAUI 无公开帧缓冲释放 API 时记录为上游限制，不改 AwAUI |
| AOT-M-11 | P2 | 空闲内存门禁口径决策（PrivateWS/WS）与规格/ADR 更新 | 无运行时收益；避免不可达门禁 | 需用户拍板；未拍板不改 `AGENTS.md`/规格 |
| AOT-M-12 | P2 | 最终全量验证、AOT 发布、验证记录与文档收口 | 无新增收益；形成发布级证据 | 仅验证/文档/发布产物 |

### 5.1 受控回收策略（AOT-M-02 设计）

设计目标：在不阻塞活动前台 UI 的前提下，让“离开重页面后高水位 GC 堆”回到基线区间。

触发条件（AND 满足才执行）：

1. 页面离开事件：从 `AppPage.Performance` 或 `AppPage.History` 切换到其他页面后延迟 2–5 秒；或窗口 `Deactivated`/最小化/隐藏后的既有 idle trim 窗口；
2. 分配/增长阈值：自上次回收以来 `GC.GetTotalAllocatedBytes(false)` 增长 ≥16–32 MB，或已观察到 GC 堆高水位（通过分配量单调计数近似，不增加热路径开销）；
3. 冷却：同一窗口至少间隔 15–30 秒；同一次页面加载只触发一次；
4. 安全：有模态/关闭/更新安装/退出进行中时跳过；捕获所有异常（内存回收不得影响 UI）。

动作：

1. 保留现有 `host.TrimMemory(aggressive:true)`（清渲染/绑定缓存）；
2. 以 A/B 原型验证以下之一的实际效果（按 SDK 支持情况选择）：
   - `GCSettings.LargeObjectHeapCompactionMode = LargeObjectHeapCompactionMode.CompactOnce; GC.Collect(2, GCCollectionMode.Forced, blocking: false, compacting: true);`（若运行时不支持该组合则调整，以实际 A/B 为准）；
   - 或非活动/最小化窗口上执行一次短时 compacting GC，活动窗口仅做 `GC.Collect(2, GCCollectionMode.Optimized, blocking:false)` 并观察是否足够；
3. 记录诊断计数（`reclaimCount`、`reclaimDurationMs`、回收前后 GC 已提交/堆/LOH）到现有探针或内部计量器，便于 AOT-M-04 判定；
4. 提供测试用开关（环境变量或内部配置，默认开启前必须通过体验门禁；若默认开启有风险，先以非活动/离开页面触发）。

验收：AOT-M-04 的 P0 场景（见 §4）全部达标且 `uiTickP95Ms ≤4 ms`；若 GC 后 WS 不降（像旧空闲强制 GC 测试那样因已接近 34.5 MB 下限），记录为“无高水位可回收”，不得误判为通过或删除测试。

### 5.2 页面组件/状态释放（AOT-M-03 设计）

- `ShellPage.BuildContent` 当前对 `_performancePage`、`_historyPage`、`_servicesPage`、`_startupPage`、`_connectionsPage` 使用永久缓存字段；切换页面时旧页面节点虽卸载，组件实例仍存活。建议：
  1. `ProcessPage` 保留缓存（日常主页面）；
  2. 离开 `Performance` / `History` / 管理页时，延迟（可由 AOT-M-02 的回收窗口复用）将对应字段置 `null`；返回时重建组件；
  3. `PerformancePage.OnUnmount` 清理 `_resourceCache`、`_liveResources`、`_liveResourcesById`、`_liveSnapshot`、`_liveUi`、`_liveHardware`、`_liveCurrent`、`_liveStructureKey`、`_statsCardRefresh`、`_resourceItemRefs`、`_resourceRects`、`_liveUpdaters` 等；
  4. `HistoryPage` 继续使用 `AppModel.ReleaseHistoryPageState`（已确认释放 frames/compare/sparkline/replay），再释放页面组件；
  5. 增加 Headless 回归：性能页→进程页→性能页，验证无陈旧数据、无重复订阅、无定时器/更新器累积，切页 P95 ≤50 ms、无黄金截图差异。

### 5.3 渲染缓存预算（AOT-M-05 设计）

- `Program.cs` 已设置 `MaxGlyphCacheBytes=2MB`、`MaxRasterImageCacheBytes=4MB`，未设置 `MaxGradientRowCacheBytes`；该选项在 AwAUI `RenderCacheOptions` 存在并会被 `RasterContext.ApplyCacheOptions` 应用，默认上限 16 MB、`MaxPixels=4,000,000`。
- A/B：默认（16 MB）vs 4 MB vs 2 MB；观察性能页/历史页图表 `uiPaintP95Ms`、`uiTickP95Ms`、`GC 已提交/LOH/碎片`、视觉黄金图。若 2 MB 导致重绘变慢 >10%，选 4 MB 或恢复默认并记录。
- 注：`RasterContext._frameMasks` 的 `float[]` 池上限不是 `RenderCacheOptions` 暴露的可配置项，属于 AOT-M-08 上游问题。

### 5.4 GC 配置调优（AOT-M-06 设计）

- 当前 `WinTask.Desktop.csproj`：`System.GC.ConserveMemory=5`、`System.GC.RetainVM=false`。
- 做独立 AOT 产物 A/B：`ConserveMemory` 5（基线）vs 7 vs 9；每轮记录 AOT 空闲 60 s（WS/private/PWS/GC committed/LOH/GC 次数或 `gcPauseTotalMs`/`gcAllocRate`）、UI tick/layout/paint P95 与页切延迟。
- 目标：找到能把空闲 GC 已提交（基线 34.5 MB，存活 12.3 MB）降低 ≥5 MB 且不造成 UI 停顿/CPU 回退的配置；若无收益，保持 5 并在验证记录中写明。
- 不在未测量前改 `GCHeapHardLimit` 等可能触发 OOM/性能突变的风险参数。

### 5.5 性能页模块/原生堆（AOT-M-07 设计）

- 现有数据：访问性能页后模块 115→150、模块 WS +11.0 MB、WinTask.exe 驻留 +3.0 MB、其他原生 WS +10.8 MB。
- 步骤：用探针模块列表（`moduleCount`/`moduleTop`）及 `memmap` 工具（仅本机诊断，不入库）对比“全新进程页 vs 进入性能页后”的增量模块名；定位 `HardwareService`/GPU/PDH/DirectWrite/图形 API/输入法等初始化入口；评估延迟初始化或页面离开时释放。
- 验收：保留所有指标语义与新鲜度；A/B 降低 ≥5 MB 且无首次打开性能页超过现有预算；否则只记录模块归属并关闭任务。

### 5.6 AwAUI 上游问题（AOT-M-08 设计）

- 已确认代码事实：`RasterContext._frameMasks` 以 `float[]` 缓存，单数组最大超过 4M 元素时不再池化但大数组仍以 LOH 分配；`RentFrameMask` 总池阈值约 4,194,304 元素（约 16.8 MB），`GradientRowCache` 默认 16 MB、`ImageLruCache` 默认 64 MB（应用侧设为 4 MB）；性能页 LOH 26 MB、Release GCDump `Single[]` 10.1 MB。
- 任务：构造最小复现（性能页图表/圆角卡片触发 `ClipPath` → `RentFrameMask` 大 `float[]`），记录每种数组大小/数量/常驻时间；整理上游反馈草稿；**不修改 AwAUI 源码，不在未授权情况下对外发送**。
- 目的：推动上游评估把掩码改为 `byte[]`/更小池化上限/按需释放；本仓库后续如升级 AwAUI 需要按 AGENTS 另写 ADR、锁文件与测试。

### 5.7 历史/性能页瞬时数组审计（AOT-M-09 设计）

- 核查 `HistoryPageProjection`、`HistoryReplay`、`HistoryCompareFrames`、`HistoryTopSparklines` 与 `PerformanceHistory`、`ResourceCache`、`SeriesSliceView` 是否在离开页面后仍被页面组件/调色板/绑定引用。
- 现有逻辑已在 `SetPage` 离开 History 时调用 `ReleaseHistoryPageState`；本任务只修复实测确认的保留引用或重复加载问题，不重复引入复杂缓存。
- 验收：3 次页面循环后 GC 堆/LOH/WS 不持续增长（与 m4-cycle 基线一致）；若无法找到新保留点，记录“无新增收益”并保持现状。

### 5.8 非活动态/隐藏态（AOT-M-10 设计）

- 评估窗口最小化/托盘隐藏/非活动时能否释放软件帧缓冲（8.1–8.5 MB）或恢复 DIB 尺寸，并验证恢复时首帧耗时与视觉正确性；AwAUI `Win32Window` 目前属于包内实现，若无公开 API 则记录为上游限制，不在本仓库打补丁。
- 该任务只影响非活动/隐藏场景，不纳入活动空闲主目标；无收益则关闭。

### 5.9 明确不采用/不做

- 不再用 Release 框架依赖构建作为发布或日常观察对象（发布/启动统一 AOT）。
- 不缩小 SQLite 缓存（影响历史查询 P95），不删除热环/元数据/图标缓存（收益 <3 MB）。
- 不切 D3D11（历史 A/B 私有提交多约 76 MB），不删除软件渲染。
- 不调用 `EmptyWorkingSet` / `SetProcessWorkingSetSize` 伪造工作集下降。
- 不对活动前台 UI 执行阻塞式完整 GC/finalizer；不修改 AwAUI 源码；不压缩/篡改指标来源。

## 6. 验证矩阵

| 场景 | 命令/方法 | 基线（AOT） | 验收 |
|---|---|---|---|
| 构建/格式 | `dotnet build WinTask.slnx -c Release`、`dotnet format WinTask.slnx --verify-no-changes` | 当前通过 | 0 警告/0 错误，格式通过 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1` | 当前通过 | 0 失败/0 跳过；不删测试/不弱化断言 |
| AOT 生产发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/<tag>` | 31,681,024 B / SHA `74ca5856…41bc` | 构建成功、`--version` 输出 `WinTask 0.3.0`；实施完成后记录新体积/SHA |
| 真实 GUI 空闲（基线） | 隔离 `LOCALAPPDATA` + 79.7 MB 历史库副本；`WinTask.exe --software --probe-json ... --probe-output ... --probe-samples ... --probe-seconds 60 --probe-sample-ms 1000 --probe-no-gc` | WS 146.9 / 私有 102.1 / PWS 86.8 / GC 34.5 / LOH 3.4 MB | P0 后不回退；P1 后目标见 §4 |
| 性能页→进程页空闲 | 访问性能页后切回进程页等 15 s，同样记录（含 `gcCommitted`/`gcLoh`/`gcFragmentation`） | WS 214.1 / 私有 161.2 / PWS 141.0 / GC 区域约 77.9 MB | P0 后 **WS ≤170 / 私有 ≤120 / PWS ≤100 / GC ≤40 / LOH ≤10 MB** |
| 全页巡检 | `--probe-tour=full --probe-seconds 90 --probe-sample-ms 1000 --probe-no-gc` | 参考 m1-on：WS 212.3 / 私有 165.0 / PWS 144.1 / GC 72.2 / LOH 26.0 MB | 不高于基线；P0 后回到进程页 15 s 达到上项目标 |
| 切页循环 | `--probe-tour=cycle --probe-seconds 45 --probe-sample-ms 1000 --probe-no-gc` | WS 164.4 / 私有 116.0 / PWS 96.1 / GC 35.4 / LOH 4.0 MB | 无单调增长；循环后达到 P0 目标 |
| 体验 | 探针 `uiTickP95Ms`、`uiLayoutP95Ms`、`uiPaintP95Ms`、切页/滚动/图表 hover；黄金 `--check` | UI tick P95 ≤4 ms | 不回退 >10%；黄金逐像素一致或人工审查更新基线 |
| 历史查询正确性 | 全量测试 + History 相关测试 + `.wtrace` 导入导出回归 | 现行通过 | 页面释放/GC 改动不改变查询/回放/调色板行为 |

## 7. 风险、回滚与实施顺序

### 7.1 阶段闸门

1. **阶段 0（基线）**：AOT-M-01 产出当前 HEAD 的可复现基线；工作区干净；原始数据归档。
2. **阶段 1（P0 回收）**：AOT-M-02、AOT-M-03 完成后由 AOT-M-04 做单变量与联合 A/B；达到 §4 P0 目标且 UI tick/切页无回退才进入下一阶段；未达标不得用“强制 GC 后单点数字”替代。
3. **阶段 2（P1 收敛）**：AOT-M-05～AOT-M-09 各自单变量 A/B，只保留有收益且无行为/体验回退的改动；无收益项记录后关闭。
4. **阶段 3（门禁与收口）**：AOT-M-10～AOT-M-12；AOT-M-11 需用户确认指标口径；AOT-M-12 运行完整门禁、发布 AOT、更新验证记录/任务状态。

### 7.2 风险与回滚

- **GC 引起 UI 卡顿**：仅在离开重页面/非活动/最小化后触发，后台/非阻塞优先，设置冷却和分配阈值；保留环境变量/内部开关回滚；若 UI tick P95 >4 ms 或切页 >50 ms，回退到默认不触发。
- **页面重建影响切页体验**：保留 `ProcessPage` 缓存，其余页面延迟释放；若切页延迟回退 >10%，只释放最重的 `PerformancePage`/`HistoryPage` 或改为延迟释放。
- **渲染缓存变小导致 CPU/绘制回退**：A/B 未通过即恢复当前缓存预算；不为了内存牺牲交互流畅度。
- **AwAUI 框架限制**：不改 AwAUI 源码；依赖版本变更必须另写 ADR、更新锁文件并走全量测试/黄金/AOT；上游反馈需用户授权后再对外发送。
- **指标口径变化**：AOT-M-11 未获用户确认前，不修改 `AGENTS.md`、`docs/wintask-test-performance-plan.md` 或 CI 门禁；也不以 PrivateWS 数字冒充原 WS 门禁通过。

## 8. 待决策 / 开放问题

1. **空闲门禁最终口径**：`AGENTS.md` 与测试计划目前写“空闲工作集 ≤80 MB（目标 60 MB）”。在 AOT 下仅模块/共享页 63 MB + GC 下限 35 MB + 帧缓冲 8.5 MB 已大于 100 MB；建议将“空闲内存门禁”明确为 **Private Working Set ≤80 MB**，并保留总 WS 作为观测指标（需用户拍板 + ADR）。
2. **回收触发是否允许在活动窗口后台执行**：当前 E01 约束只禁止活动前台阻塞式完整 GC；若后台/非阻塞 GC 经 A/B 证明不影响 UI，可作为默认；否则仅在窗口非活动/最小化/离开页面后执行（此时活动窗口切回进程页仍需用户切走或等待其余机制）。
3. **AwAUI 大数组/帧缓冲上游修复时间表**：若短期无法获得上游版本，接受 P1 的 4–12 MB 缓存预算收益与 P0 的 35–50 MB 回收收益，不修改 AwAUI 源码。

## 9. 文档与验证交付

- 本方案与 [任务清单](wintask-aot-memory-optimization-task-list.md) 已加入 [文档索引](README.md)。
- 实施阶段每项完成需在任务清单勾选并附：提交/文件、命令、原始结果、性能 A/B 数据、测试/黄金/AOT 证据；最终在任务清单或独立验证记录中收口，未执行的实机/环境项明确标注“未验证”。
