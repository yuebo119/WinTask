# WinTask NativeAOT 生产版内存优化方案 v1.0

| 项目 | 内容 |
|---|---|
| 状态 | 已实施（2026-12-29；AOT-M-01～AOT-M-12 完成，结果与残余见 [验证记录](wintask-aot-memory-optimization-verification-2026-12-29.md)） |
| 范围 | WinTask 0.4.0 NativeAOT 生产版真实 GUI 内存（Windows 10 22H2 x64 起） |
| 代码基线 | `45ee4b8`；产物 `artifacts/publish/win-x64-production-20261229/WinTask.exe`（31,681,024 B，SHA-256 `74ca5856…41bc`） |
| 关联 | [真实 GUI 内存方案](wintask-gui-memory-optimization-plan.md)、[验证记录](wintask-gui-memory-verification-2026-12-28.md)、[ADR-0063](adr/0063-software-renderer-default-and-memory-baseline.md)、[ADR-0064](adr/0064-awaui-subpackage-and-style-governance.md)、[任务清单](wintask-aot-memory-optimization-task-list.md) |

## 1. 摘要与基线

1. **AOT 空闲基线**：进程页 60 s 为 WS 146.9 MB / 私有提交 102.1 MB / PrivateWS 86.8 MB / GC 已提交 34.5 MB / LOH 3.4 MB。
2. **访问性能页后不回落**：当前生产实例（PID 33384，性能页→进程页）为 WS 214–218 MB / 私有 161–164 MB / PrivateWS 141–144 MB；其中 GC 堆约 +43 MB 是最大增量。
3. **主要可回收性**：全页巡检 GC 已提交 72.2 MB / LOH 26.0 MB → 切页循环后 35.4 MB / 4.0 MB，对应 WS 212→164 MB、PrivateWS 144→96 MB；当前未回落是**没有触发回收**，不是必须常驻。
4. **固定下限**：AOT 空闲的模块/共享页约 63 MB + GC 下限约 35 MB + 软件帧缓冲 8.5 MB 已超过 100 MB，**总 WS ≤80 MB 不可达**；建议门禁改为 PrivateWS（待决策，AOT-M-11）。
5. 界面“内存”列是 **Private Working Set**；外部 WS 含共享/文件页。Release 数据仅作对照，不作为目标或发布对象。

### 1.1 实测数据

条件：Windows 10 22H2 19045 x64、150% DPI、软件渲染、标准权限、隔离 `%LOCALAPPDATA%` + 约 79.7 MB 真实历史库副本；原始数据在 `artifacts/analysis-20261229/`（不入库）与历史 `artifacts/evidence/`。AOT 空闲基线采集自 `win-x64-apps-unified`（02:42 构建）；当前生产产物由 `45ee4b8` 在 10:04 重发（仅清理未用包引用，内存路径未改），实施前由 AOT-M-01 按当前 HEAD 复测。

| 场景 | WS | 私有提交 | PrivateWS | GC 堆 | GC 已提交 | LOH | 碎片 | 线程/句柄 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| AOT 生产，进程页空闲 60 s | 146.9 | 102.1 | 86.8 | 17.8 | 34.5 | 3.4 | 5.3 | 44 / 1049 |
| AOT 空闲 60 s + 退出前强制 GC | 145.1→145.8 | 101.0→101.5 | 85.4 | 12.3（GC 后存活） | 34.3→34.7 | 3.2 | 1.6 | — |
| AOT 旧产物，full tour 48 s（真实库） | 212.3 | 165.0 | 144.1 | 44.0 | 72.2 | 26.0 | 10.2 | 49 / 1157 |
| AOT 旧产物，3 轮切页循环 45 s | 164.4 | 116.0 | 96.1 | 22.8 | 35.4 | 4.0 | 2.2 | 51 / — |
| AOT 旧产物，10 分钟 full tour 长跑 | 162.9 | 120.0 | 98.7 | 15.5 | 39.3 | 3.2 | 1.7 | 44 / 1130 |
| **当前 AOT 生产实例，性能页→进程页** | **214.1**（后 217.5） | **161.2**（后 163.9） | **141.0**（界面 144.4） | 约 77.9（GC 大区域合计） | — | — | — | 47 / 1248 |
| Release 框架依赖，空闲 60 s（参考） | 222.0 | 123.4 | 106.8 | 18.2 | 34.6 | 3.5 | 1.6 | 50 / 1188 |
| Release 框架依赖，full tour 90 s（参考） | 286.8（末样本 300.7） | 171.9（末样本 180.2） | 149.7（末样本 156.9） | 58.9 | 71.6 | 27.4 | 3.4 | 54 / 1307 |

> 单位 MB；强制 GC 对照说明 AOT 在低堆水位时 GC 已提交最低约 34.5 MB，高水位（72–78 MB）才有可回收空间。

## 2. 内存分布

### 2.1 AOT 全新空闲：WS 145.9 MB

| 分区 | MB | 占比 | 组成 |
|---|---:|---:|---|
| 模块映像 WS | 54.1 | 37.1% | WinTask.exe 17.2（映像 30.7）、SogouPY.ime 7.4、系统/其他 DLL 29.5；115 模块 |
| 非模块共享映射 WS | 9.0 | 6.2% | 字体/ICU/StaticCache 等文件映射驻留页 |
| GC 已提交 | 34.3 | 23.5% | `gcCommitted=34.5`；堆 17.8、存活 12.3、LOH 3.4、碎片 5.3 |
| 软件帧缓冲 DIB | 8.5 | 5.8% | 1860×1200×4（150% DPI） |
| 其他原生/私有 WS | 39.9 | 27.4% | 进程堆、AwAUI 渲染缓冲/GDI/字体、IME、SQLite 等余量 |
| **合计** | **145.9** | **100%** | `memmap` 与探针 `workingSetMb=146.9` 一致 |

私有提交 102.0 MB ≈ `MEM_PRIVATE` 93.7（GC 34.5 + 帧缓冲 8.5 + 线程栈 0.65 + 其他原生 50.0）+ 其他私有提交 8.4（pagefile-backed/COW 等）。

### 2.2 当前 AOT 生产实例（性能页访问后）：WS 214.1 MB

| 分区 | 当前 | 空闲 | 增量 | 说明 |
|---|---:|---:|---:|---|
| GC 堆/已提交 | 77.9 | 34.3 | **+43.6** | 36.3 + 29.0 + 12.6 MB 三个大区域；对应 full tour 的 GC 72.2 / LOH 26 MB |
| 模块映像 WS | 65.1 | 54.1 | +11.0 | 150 模块（+35）；WinTask.exe 20.2（+3.0），其余为图形/字体/硬件探测模块 |
| 非模块共享映射 WS | 12.1 | 9.0 | +3.1 | 文件映射驻留增加 |
| 其他原生/私有 WS | 50.7 | 39.9 | +10.8 | 额外硬件/GPU 探测与缓存 |
| 软件帧缓冲 DIB | 8.1 | 8.5 | −0.4 | 用户窗口调整为 1731×1231 |
| **合计** | **214.1** | **145.9** | **+68.2** | 私有提交同期 +59.3，PrivateWS +54.8 |

### 2.3 类型线索（Release 旧实例 GCDump，非 AOT 定论）

存活约 39.3 MB：`Single[]` 10.1 MB（WinTask 源码无 `float[]` 分配；AwAUI `RasterContext.RentFrameMask` 使用 `float[]`、`GradientRowCache` 默认上限 16 MB）、`String` 5.3、`Byte[]` 2.1、`AwAUI.Css` 5.7、`AwAUI.Render/UI/Layout/Text` 约 9.7、`WinTask.Domain/Engine` 2.2、其他约 7.9 MB。

## 3. 根因与边界

| 编号 | 根因 | 证据 | 状态 |
|---|---|---|---|
| R1 | 活动/切页后无 GC 触发；`ApplyIdleTrim` 只清渲染缓存不 GC，`ScheduleIdleTrim` 仅非活动窗口执行 | `Program.cs` `ScheduleIdleTrim`/`ApplyIdleTrim`；m1-on vs m4-cycle GC 72.2→35.4、LOH 26→4 MB | 已确认 |
| R2 | `ShellPage` 永久缓存页面组件；`PerformancePage.OnUnmount` 清理不完整 | `ShellPage.BuildContent` 的 `_performancePage`/`_historyPage` 等字段；`OnUnmount` 未清 `_resourceCache/_liveResources/_liveSnapshot/_liveCurrent` | 代码事实，保留量待 AOT-M-03 实测 |
| R3 | AwAUI 大数组/渲染缓存随图表页增长；未配置 `MaxGradientRowCacheBytes`（默认 16 MB） | 反编译 `RasterContext`：`_frameMasks` 池上限约 4,194,304 个 `float`（约 16.8 MB）；性能页 LOH 26 MB | 机制确认，占比待 AOT-M-05/08 实测 |
| R4 | 性能页首次访问加载额外模块与原生堆 | 115→150 模块、模块 WS +11 MB、其他原生 WS +10.8 MB、WinTask.exe 驻留 +3 MB | 已实测，模块归属待 AOT-M-07 |
| R5 | AOT 空闲 GC 已提交高于存活 | 34.5 MB 已提交 vs 12.3 MB 强制 GC 后存活；强制 GC 后仍 34.7 MB | 已确认，调优待 AOT-M-06 |
| R6 | 固定下限：模块/共享页 63 MB + GC 下限约 35 MB + 帧缓冲 8.5 MB | 见 §2.1；未含其他原生约 50 MB | 已确认 |

**非根因**：历史库文件 79 MB 不等于常驻内存（空闲开/关历史差约 2 MB）；SQLite 2 MB/连接（继续调小会明显增加查询 P95）；元数据 310 条、图标 29 个、线程栈 0.65 MB 均 <3 MB。**不做**：改 AwAUI 源码、D3D11、`EmptyWorkingSet`、删 SQLite/热环/测试、活动前台阻塞 GC。

## 4. 目标与验收

| 阶段 | 场景 | 基线 | 验收目标 |
|---|---|---|---|
| P0（AOT-M-02/03/04） | 性能页→进程页后空闲 15 s | WS 214–218 / 私有 161–164 / PWS 141–144 / GC 约 72–78 MB | **WS ≤170、私有 ≤120、PWS ≤100、GC 已提交 ≤40、LOH ≤10 MB**；较全新空闲回退 >10% 判失败 |
| P1（AOT-M-05～09） | AOT 全新进程页空闲 60 s | WS 146.9 / 私有 102.1 / PWS 86.8 / GC 34.5 MB | 目标 **PWS ≤82、私有 ≤98、WS ≤145 MB**；单变量 A/B，无收益记录后关闭 |
| 体验/正确性 | 全部改动 | 现行门禁 | 0 警告/0 错误、格式通过、全量测试通过与黄金检查、`uiTickP95 ≤4 ms`、切页 ≤50 ms、无陈旧数据/旧请求回写、AOT 发布冒烟通过 |
| 指标口径（AOT-M-11） | 空闲内存门禁 | 当前 `AGENTS.md`/测试计划写“空闲工作集 ≤80 MB（目标 60 MB）” | 用户确认是否改为 PrivateWS ≤80 MB；确认前不改公开规格 |

P0 目标来自已有 AOT m4-cycle 实测（164.4 / 116.0 / 96.1 MB / GC 35.4 MB），非理论外推；P1 为待验证目标。

## 5. 优化方案

| 任务 | 优先级 | 内容 | 预期收益 | 风险 / 回滚 |
|---|---|---|---|---|
| AOT-M-01 | P0 | 按当前 HEAD 固化 AOT 基线、命令与原始数据 | 无运行时收益 | 仅文档/验证 |
| AOT-M-02 | P0 | 离开性能/历史页或非活动 idle 时受控后台 GC + LOH 压缩 | 35–50 MB（回到约 164/116/96） | GC 暂停/CPU；开关或环境变量回滚；限频、阈值、跳过前台活动阻塞 GC |
| AOT-M-03 | P0 | 切页释放 `PerformancePage` 等组件与状态字段 | 5–15 MB（与 02 有重叠，单独测） | 返回重建耗时；保留 `ProcessPage`、延迟释放；切页 >50 ms 则撤回 |
| AOT-M-04 | P0 | P0 联合 A/B 与体验/回归门禁 | 形成可复核证据 | 仅测试/文档 |
| AOT-M-05 | P1 | `MaxGradientRowCacheBytes` 设 2–4 MB（默认 16 MB） | 4–12 MB | 绘制回退 >10% 则恢复 8 MB/默认 |
| AOT-M-06 | P1 | `ConserveMemory` 5→7/9、LOH 压缩 A/B | 5–20 MB（需实测） | GC 次数/暂停/CPU 回退；保留 5 |
| AOT-M-07 | P1 | 性能页额外模块/原生堆归因与按需初始化 | 5–10 MB | 影响指标语义/就绪；只延迟非关键路径，保留回滚 |
| AOT-M-08 | P1 | AwAUI 帧掩码/大数组最小复现与上游反馈材料 | 潜在 10–15 MB（仅上游） | 不改 AwAUI 源码；对外发送需授权 |
| AOT-M-09 | P1 | 历史/性能页瞬时数组与页面状态持有审计 | 0–10 MB | 纯审计/小范围释放；无证据不改 |
| AOT-M-10 | P2 | 非活动/最小化/隐藏态渲染缓存与帧缓冲回收评估 | 0–8 MB（仅非活动态） | 无公开 API 则记录上游限制；不改 AwAUI |
| AOT-M-11 | P2 | 空闲内存门禁口径决策与规格/ADR 同步 | 无运行时收益 | 需用户拍板；未拍板不改规格 |
| AOT-M-12 | P2 | 全量验证、AOT 发布、验证记录与收口 | 无新增收益 | 仅验证/文档/发布 |

### 5.1 受控回收（AOT-M-02）

- 触发：离开 `Performance`/`History` 后 2–5 s；或窗口非活动/最小化/隐藏的既有 trim 窗口。需同时在**活动窗口切回进程页**时覆盖，否则无法达到 P0 目标。
- 门槛：距上次回收 ≥15–30 s，且期间 `GC.GetTotalAllocatedBytes(false)` 增长 ≥16–32 MB；模态/关闭/更新/退出中跳过。
- 动作：保留 `host.TrimMemory(aggressive:true)`；原型 A/B 两种回收——A) `LargeObjectHeapCompactionMode.CompactOnce` + 后台/非阻塞 `GC.Collect`；B) 仅非活动/最小化窗口短时 compacting GC（若 API 组合不支持按实际调整）；增加回收次数/耗时/前后 `GCMemoryInfo` 诊断与测试开关。
- 验收：P0 达标且 `uiTickP95 ≤4 ms`；关闭开关回到基线；若高水位 GC 后 WS 不降，记录证据，不以探针强制 GC 数字替代。

### 5.2 页面组件/状态释放（AOT-M-03）

- `ShellPage` 保留 `ProcessPage` 缓存；离开 `Performance`/`History`/管理页时释放对应字段引用（立即或延迟 2–5 s A/B）。
- `PerformancePage.OnUnmount` 清理 `_resourceCache`、`_liveResources`、`_liveResourcesById`、`_liveSnapshot`、`_liveUi`、`_liveHardware`、`_liveCurrent`、`_liveStructureKey`、`_statsCardRefresh`、`_resourceItemRefs`、`_resourceRects`、`_liveUpdaters`；确认取消 `SnapshotUiRefreshed` 订阅。
- 保留 `AppModel.ReleaseHistoryPageState`（已释放 frames/compare/sparkline/replay）；增加 Performance/History 往返 Headless 测试（无陈旧数据、无重复订阅、切页 P95 ≤50 ms、黄金一致）。

### 5.3 渲染缓存预算（AOT-M-05）

`Program.cs` 已设 `MaxGlyphCacheBytes=2MB`、`MaxRasterImageCacheBytes=4MB`，未设 `MaxGradientRowCacheBytes`；在 `UseRenderCacheOptions` 中按 4 MB / 2 MB A/B，检查 `uiPaintP95`、GC/LOH/WS 与视觉；回退阈值 10%。`_frameMasks` 不可经该选项配置，归 AOT-M-08。

### 5.4 GC 参数（AOT-M-06）

对 `WinTask.Desktop.csproj` 的 `ConserveMemory=5` 做 5/7/9 单变量 AOT A/B，记录空闲/切页后 `gcCommitted`、LOH、GC 次数或暂停、CPU/UI tick；无收益保持 5；不无测量引入 `GCHeapHardLimit`。

### 5.5 性能页模块/原生堆（AOT-M-07）

对比“进程页空闲 vs 进入性能页”的模块差异（150 vs 115；其他原生 +10.8 MB），定位 HardwareService/GPU/PDH/DirectWrite/D3D12 等初始化来源；仅对不破坏指标语义与首屏数据的路径延迟初始化/释放，验收 ≥5 MB 且性能页首次加载不回退。

### 5.6 AwAUI 大数组（AOT-M-08）

构造最小复现（性能页图表/大圆角裁剪 → `RentFrameMask` 大 `float[]`；`GradientRowCache`/`ImageLruCache`），记录数组大小/数量/存活时间，整理上游反馈草稿；不改 AwAUI 源码，对外发送或升级依赖另行授权/ADR。

### 5.7 历史/性能临时数组审计（AOT-M-09）

审计 `HistoryPage`/`AppModel.History`/`HistoryPageProjection`/`PerformancePage`/`ChartAreaView`/`PerformanceHistory` 离开后引用；只修实测确认的保留点，3 次切页循环无单调增长；若现有释放已正确则记录“无额外收益”。

### 5.8 非活动态帧缓冲（AOT-M-10）

测量最小化/隐藏/失活时渲染缓存与软件 DIB 是否释放；仅在有公开安全 API 且恢复首帧可接受时接入，收益 ≥2 MB 才保留，否则记录 AwAUI 限制。

### 5.9 不做项

不改 AwAUI 源码；不切 D3D11；不缩小 SQLite 缓存/删热环/元数据/图标/测试；不调用 `EmptyWorkingSet`；不对活动前台做阻塞式完整 GC；不篡改指标。

## 6. 验证矩阵

| 场景 | 方法 | AOT 基线 | 验收 |
|---|---|---|---|
| 构建/格式/测试 | Release build、`dotnet format --verify-no-changes`、全量测试、漏洞审计、黄金/英文扫描、AOT 冒烟 | 当前通过 | 0 警告/0 错误、0 失败/0 跳过、黄金一致 |
| 空闲 60 s | 隔离数据 + `--software --probe-json/--probe-output/--probe-samples --probe-seconds 60 --probe-sample-ms 1000 --probe-no-gc` | WS 146.9 / 私有 102.1 / PWS 86.8 / GC 34.5 | P0 不回退；P1 达 §4 目标 |
| 性能页→进程页 | 访问性能页后切回进程页等 15 s（含活动窗口） | WS 214.1 / 私有 161.2 / PWS 141.0 | WS ≤170 / 私有 ≤120 / PWS ≤100 / GC ≤40 / LOH ≤10 |
| 全页巡检 | `--probe-tour=full --probe-seconds 90 --probe-no-gc` | m1-on 212.3 / 165.0 / 144.1 / GC 72.2 / LOH 26 | 不高于基线，结束后 15 s 达上项目标 |
| 切页循环 | `--probe-tour=cycle --probe-seconds 45 --probe-no-gc` | 164.4 / 116.0 / 96.1 / GC 35.4 / LOH 4 | 无单调增长 |
| 体验/视觉 | 探针 `uiTick/layout/paint P95`、切页/滚动/图表 hover、黄金 `--check` | UI tick P95 ≤4 ms | 回退 ≤10%，视觉一致 |

## 7. 实施顺序与回滚

1. **阶段 0**：AOT-M-01 复测当前 HEAD 基线（`artifacts/publish/win-x64-aot-memory-baseline`，隔离数据，原始数据归档）。
2. **阶段 1**：AOT-M-02、03 独立实现后由 AOT-M-04 做基线 / 仅 02 / 02+03 三组 A/B；达到 P0 门槛且体验无回退才进入阶段 2。
3. **阶段 2**：AOT-M-05～09 逐项单变量 A/B，保留有收益且无行为/体验回退的改动。
4. **阶段 3**：AOT-M-10～12；AOT-M-11 需用户确认口径；AOT-M-12 全量门禁、AOT 发布、记录与收口。

回滚：回收策略用开关/环境变量关闭；页面释放可恢复缓存字段；缓存预算/GC 参数按变体恢复；AwAUI 不改源码；指标口径未确认前不改规格。风险触发条件：UI tick P95 >4 ms、切页 >50 ms、黄金差异、测试失败或指标语义变化即回退对应改动。

## 8. 待决策

1. **空闲门禁口径**：建议改为 Private Working Set ≤80 MB（保留总 WS 观测），当前总 WS ≤80 MB 不可达；需用户拍板并更新规格/ADR（AOT-M-11）。
2. **活动窗口后台回收是否默认开启**：若 A/B 证明非阻塞 GC 不影响 UI 可默认启用；否则仅在非活动/最小化/离开页面时触发。
3. **AwAUI 上游修复时间表**：若短期无上游版本，接受 P0 回收收益与 P1 缓存预算收益，不对 AwAUI 打补丁。

## 9. 交付

本方案与 [任务清单](wintask-aot-memory-optimization-task-list.md) 已加入 [文档索引](README.md)。实施证据回填在任务清单与 [验证记录](wintask-aot-memory-optimization-verification-2026-12-29.md)（提交/文件、命令、A/B 数据、测试/黄金/AOT 结果与未验证项）。
