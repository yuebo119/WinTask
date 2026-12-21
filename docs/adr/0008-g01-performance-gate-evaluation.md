# ADR-0008：G-01 性能门禁评估（列式 SoA、表格热点渲染与工作集）

- 状态：已接受并实施（2026-12-21 用户明确选择方案 A；ADR-0010/0011 后跳转/UI tick/热启动达标，空闲工作集未达 G-01；**发布决策由 ADR-0014 更新**：2026-12-22 用户决定 0.1.0 跳过工作集门禁，测量与未弱化门禁原则继续有效）
- 日期：2026-12-21
- 关联：ADR-0004、ADR-0007、ADR-0010、ADR-0011、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`、`tests/WinTask.Performance`、`tests/WinTask.StartupProbe`

## 背景

用户要求继续完成 0.1.0 收敛清单中的架构专项：先写 ADR，再评估列式 SoA 与 `ProcessTable` 热点路径（行复用或 `DrawingSurface` 自绘），目标是把 1000 行远距跳转滚动 P95 压到 ≤16.7 ms，并同步压缩空闲工作集到 ≤80 MB（目标 60 MB）；若评估确认在 AwAUI 0.3 预览约束下达不到，须明确决定是继续投入自研渲染，还是按项目规则把高风险指标移出 0.1.0，不得悄悄弱化门禁。

本轮先完成可本地验证的收敛项（英文 UI、托盘实时 CPU 图标、自动像素比对、启动/UI tick 探针、发布脚本），随后以相同条件采集性能与内存证据用于本评估。

## 实测证据（2026-12-21，Win10 22H2 19045 / 32 逻辑处理器 / 非管理员 / AwAUI 0.3.0-preview.2）

### 1. 启动与 UI tick（`tests/WinTask.StartupProbe` + `--software` AOT 发布）

- 热启动（同一二进制第 2 次及以后）：进程启动到可见窗口 **66–96 ms**（多次运行 68–96 ms，平均约 73–81 ms，P95 ≤96 ms），满足热启动 ≤150 ms；`mainToReady` 为 17–27 ms。
- 新二进制首次启动（重新发布或复制到新目录后的第 1 次）：**1.29–2.16 s**；同期 `mainToReady` 仅约 20 ms，差异发生在进程进入托管入口前，推断由新文件页入与安全软件扫描主导；真正冷启动 ≤400 ms 无法由本机无管理员清缓存条件证明，需物理基准机。
- UI tick（定义为 `ShellPage.Build` 在 UI 线程的重建耗时，`PerformanceMeters.UiTickMs` 已接入、诊断可导出）：**P95 约 11.0–17.0 ms**（不同轮次样本量 3–6 因后台/前台采样节拍不同），未达到 ≤4 ms 门禁。根因是每次快照刷新都会在 UI 线程完整重建 Shell/ProcessPage/ProcessTable 节点树；需细粒度绑定/组件级缓存才能降到 ≤4 ms。

### 2. 1000 行滚动（Headless 软件管线，`artifacts/perf/preview2-1..3.json`）

- 平滑滚动 P95 **11.58 / 12.86 / 11.96 ms**（通过 ≤16.7 ms）。
- 远距跳转滚动 P95 **55.34 / 55.93 / 57.71 ms**（门禁 ≤16.7 ms，未达标）；跳转帧均值：layout **24.0–24.9 ms**、paint **8.9–9.0 ms**，其余约 20 ms 为协调/样式/数据更新。
- 每次跳转重建并布局约 25–27 行 × 8 列（约 225–243 个文本值），样式元素 377、段落 268、绘制命令 110。
- `ItemsRepeater` 内部缓存键为 `Index + Lane + Start + Value`；跳转后这些键全部变化，必然重建全部可见行。公开 API 无 recycling/sticky-slot 模式，若做行复用必须替换为自定义虚拟化组件并自行管理 UIA 语义、滚动锚点与焦点。
- 即使假设完全消除样式/协调开销（约 20 ms），仅 layout+paint 仍约 **33 ms**，高于 16.7 ms；`DefaultTextEngine` 与 `TestTextEngine` 实测同量级（58–62 ms），瓶颈不是测试文本引擎而是元素布局/显示列表重建。因此仅在 AwAUI 元素树内做行复用不足以达标，需要自绘表格（`DrawingSurface`/自算行绘制）并把文本 shaping/缓存纳入自管，同时重建 UIA、选择、悬停、列宽拖动与右键菜单路径；属于多天到数周级重构，且有回归风险。

### 3. 空闲工作集（`WinTask.StartupProbe` + 手动采样）

- 窗口正常呈现时：**约 120–125 MB** WS（Private 约 88–92 MB）；窗口未被呈现/未激活的探测轮次约 75–77 MB（不代表空闲门禁场景，但说明渲染图层/表面是关键增量之一）。
- 分解：进程私有堆约 85–92 MB，其中 NativeAOT GC 堆段约 45 MB（2×约 21 MB + 4 MB）；AwAUI 文本/软件渲染/UI 树与窗口表面约 30–40 MB；镜像/映射约 25–30 MB。`--background` 最小化启动约 74.7 MB。
- 实验：`DOTNET_GCHeapHardLimit=32MB` 可把 WS 临时降至约 116.7 MB（非产品化方案，存在大进程表 OOM 风险）；`UseRenderCacheOptions`（缩小 glyph/image 缓存）+ `RasterThreads=1` 合计约 −5 MB；`InvariantGlobalization=true` 无可测收益。AwAUI 0.3 预览未暴露软件合成器/瓦片/图层缓存调优或 GC 区域配置 API。
- 结论：在当前 AwAUI 0.3 预览 + 元素树实现下距 ≤80 MB 还差约 40–45 MB。可行方向是自绘进程表（减少 500+ 行元素/样式/布局对象，约可省数 MB 到十余 MB GC）、裁剪/迟滞初始化 UI 与渲染缓存、调整 NativeAOT GC 配置；但据现有外部约束，无法保证 0.1.0 周期内达标，且需完整重构与回归。

### 4. 列式 SoA 快照评估

- 当前结构：`ProcessSnapshot` 持有 `ProcessRow[]`，由 `SamplingCoordinator`/`ProcessMetricsTracker` 每拍新建 `ProcessRow[]`；`AppModel.RefreshFromSnapshot` 再把行引用复制到 UI 的 `SnapshotView.Rows`。租约/池计数、无无租约共享、快照预算与泄漏测试已满足 0.1-006 的验收条款，但存储仍是数组（AoS）。
- 真正列式 SoA 需要：`ProcessSnapshotColumns`（各数值/标志数组 + 池化容量复用）、`ProcessMetricsTracker` 直接写入列缓冲、`ProcessViewLogic`/`AppModel`/`SnapshotView` 改为列式读取（或仅在边界物化），并同步更新元数据缓存、测试与诊断。若只把快照改成列式而在 UI 边界物化 `ProcessRow[]`，将增加每拍分配，反而恶化 GC 与 UI tick；因此 SoA 必须和列式视图/排序/汇总一起设计，预计 1–2 天专项改造。
- 收益评估：SoA 可减少每拍快照对象数和快照池保留的内存，但字符串/UI 节点/渲染表面仍占大头；单靠 SoA 不能把空闲工作集降到 80 MB，也不能显著降低跳转时 25 行文本布局/绘制。它应与自绘表格/视图模型重构一起做，或在 0.1.0 保持现状并明确记录架构差异。

## 决策（2026-12-21 用户已确认 A）

1. **不弱化、不删除现有门禁与测试**：`tests/WinTask.Performance`、`tests/WinTask.StartupProbe` 的测量保持不变；G-01 在文档与任务清单中继续标为未通过，不能以“Headless 近似”或“已优化”口径放行。
2. **0.1.0 收敛优先级**：先交付本轮已完成的可验证项（英文 UI、托盘实时 CPU 图标、自动像素比对、启动/UI tick 探针、便携包/SBOM/校验和脚本），并保留已通过的测试与性能改善（平滑滚动 11.6–12.9 ms，热启动 ≤150 ms）。
3. **架构专项**：将「列式 SoA + 自绘 ProcessTable + 工作集专项」合并为 0.1.0 发布前的独立架构里程碑，先完成设计评审（ADR-0010）与基准，再替换 `ProcessTable` 渲染路径。
4. **用户决定（2026-12-21）**：选择 **A. 继续自研渲染路线**——批准自绘 `ProcessTable` + 列式 SoA 专项；**达标前 0.1.0 不发布**。不采用 B（不把高风险性能指标移出 0.1.0），不改变任何现有门禁阈值。
5. **实施约束**：自绘后必须保持现有功能、键盘/选择/列宽/右键/详情/图形与无障碍语义等价，并继续用 `tests/WinTask.Performance`、`tests/WinTask.StartupProbe`、Headless、GoldenShots 与 AOT 实测验收；列式 SoA 不得在 UI 边界重新物化 `ProcessRow[]` 而恶化 GC。
6. 外部依赖（EV 证书、VM/真机矩阵、IP 人工 UAC 验证、生产更新地址/公钥、72 h soak）仍按原计划需用户提供资源；本轮不改变任务清单中 `0.1-021`/`0.1-022` 的进行中状态。

## 实施结果（2026-12-21，ADR-0010 / ADR-0011 后）

- **跳转滚动**：自绘 `ProcessTable` + 列式 SoA 后，`tests/WinTask.Performance` 1000 行 `JumpFrameP95Ms = 10.41–12.29 ms`（最大 11.21–15.19 ms），由 55–71 ms 降至 ≤16.7 ms 门禁内；平滑滚动 P95 2.10–2.39 ms；排序 P95 1.02–1.24 ms；`artifacts/perf/final-2.json`、`final-1.json`。
- **UI tick**：真实窗口探针（`--software` AOT，两轮各 5 次）`uiTickP95Ms = 2.84–3.76 ms`（单次热身样本不计入），由 11–17 ms 降至 ≤4 ms 门禁内；热启动窗口就绪平均 69.19–70.87 ms、P95 76.15–84.63 ms（≤150 ms 通过）；`artifacts/probe-final2.json`、`probe-final.json`。
- **空闲工作集（未达标）**：`--software` 两轮共 10 次 108.6–111.2 MB（私有 77.9–80.1 MB），仍高于 ≤80 MB 门禁；默认 D3D11 单次 138.1 MB / 私有 133.7 MB。同机最小 AwAUI + `ShellStyles` AOT 窗口基线约 80.5 MB（本地诊断，含第三方输入法 TSF 注入），表明差距不只在业务逻辑；需在干净基准机复测并继续评估框架/渲染器基线。未弱化门禁。
- **结论**：用户方案 A 自研渲染路线已落地并解决跳转与 UI tick 两项瓶颈；**G-01 工作集门禁仍未通过，0.1.0 不发布**。真实冷启动 ≤400 ms 仍未在干净基准机验证；外部验证（VM/RDP/200% DPI 实机/IME/EV/NSIS 等）仍待资源。

## 影响

- 新增文档：本 ADR；`docs/wintask-0.1.0-verification.md`、任务清单、CHANGELOG 同步本轮验证数据与未达标项。
- 不改变任何现有性能门禁阈值、测试断言或发布流程；未修改 AwAUI 源码。
- 用户已选择 A：详细设计见 ADR-0010（DrawingSurface 行绘制、UIA 语义虚拟化、列式快照 API）与 ADR-0011（渲染/内存基线）；同条件探针上跳转、UI tick、热启动已通过，空闲工作集未达标，0.1.0 继续按约束不发布。

## 备选与取舍

- **仅做元素行复用**：可尝试削减样式/协调开销，但 layout+paint 已约 33 ms，仍达不到 16.7 ms，且要重写虚拟化/UIA；收益不足。
- **仅做列式 SoA**：满足架构方向但不解决门禁；需要与列式视图一起做，避免边界物化导致额外分配。
- **直接放宽门禁**：违反用户“不能悄悄弱化门禁”的要求，未采用；仅作为需用户显式确认的选项 B 列出。
- **继续等待 AwAUI 新版本**：0.3.0-preview.2 未提供虚拟化回收模式、托盘悬停事件或渲染缓存调优；后续版本可能带来机会，但不能作为 0.1.0 依赖。
