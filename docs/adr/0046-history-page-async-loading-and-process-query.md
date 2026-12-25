# ADR-0046：历史页切换卡顿：后台并行加载与 Top 进程两阶段查询

- 状态：已接受
- 日期：2026-12-26
- 关联：ADR-0025、ADR-0031、`src/WinTask.UI/AppModel.History.cs`、`src/WinTask.UI/AppModel.Management.cs`、`src/WinTask.Storage/SqliteHistoryStore.cs`、`tests/WinTask.Engine.Tests/HistoryStoreTests.cs`、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`

## 背景

用户反馈点击「历史」页签时切换明显卡顿，数据越多越明显，疑似 SQL 查询变慢。

现场核对（本机 `%LOCALAPPDATA%\WinTask\history\history.sqlite` 的只读副本，约 34.1 MB；42 小时数据）：

- `frames` 16,840 行、`process_samples` 336,800 行、`process_lifecycle` 32,442 行、`events` 4 行。
- 只读 Store 逐项测量：`QueryProcessesAsync` 24 小时窗口 **210 ms**、7 天窗口 **331 ms**；其它查询（status 10–17 ms、frames 3–27 ms、events 0–1 ms、12 条 sparkline 合计 1–3 ms）不是主因。
- 根因是两个问题叠加：
  1. **同步 SQLite 查询跑在 UI 线程**：`SqliteHistoryStore` 的读方法内部是同步 ADO.NET，返回 `ValueTask.FromResult`。`AppModel.LoadHistoryAsync` 从 `SetPage` 的 `OnPageActivatedAsync` 直接调用，`await` 已完成 ValueTask 不会让出线程，于是 status → frames → processes → events → 12 sparklines 全部在 UI 线程串行执行；仅 `QueryProcessesAsync` 在 7 天窗口即冻结 300 ms 以上，数据增长后按行数线性恶化。
  2. **Top 进程聚合查询对全量宽行排序**：旧 SQL 在 `process_samples ∪ process_samples_minute` 上对 8 个宽列做 `GROUP BY pid,start_utc` + `ORDER BY AVG(cpu), AVG(mem)` + `MAX(name)`，SQLite 必须为所有样本建立临时 B-tree（`USE TEMP B-TREE FOR GROUP BY/ORDER BY`），24 小时 210 ms、7 天 331 ms。

此外，每次进入历史页（即使刚离开不到 1 秒）都重新触发全量加载；每 10 秒的后台刷新也重复同样的重查询。

## 决策

1. **历史加载完全离开 UI 线程**：
   - `AppModel.LoadHistoryAsync` 保持公开可等待语义：并发调用返回当前 in-flight Task 并标记 `_historyReloadPending`，由 `_historyLoadGate`（`Lock`）保护；实际工作由 `LoadHistoryWorkerAsync` 通过 `Task.Run(() => LoadHistoryCoreAsync(...))` 执行。
   - 失败/完成在 `finally` 中统一复位 `HistoryLoading`、in-flight 标记并触发挂起的重载；`SetPage` 仍是即发即忘，但返回前不再执行任何 SQLite 读取。
   - 页面激活增加 10 秒新鲜度复用（`LoadHistoryOnActivateAsync`：已有 `LatestUnixMs` 且距上次加载不足 10 秒直接返回），避免来回切页重复全量查询；手动刷新/范围切换/对比/仅观察列表仍主动加载。
2. **独立查询并行执行、一次提交 UI 状态**：
   - `LoadHistoryCoreAsync` 将 `GetStatusAsync`、`QueryFramesAsync`、`QueryProcessesAsync`、`QueryEventsAsync` 以及可选的对比时段 `QueryFramesAsync` 分别 `Task.Run` 并行执行（每个查询打开独立只读连接，WAL 允许并发读者）。
   - `Task.WhenAll` 完成后统一写入 `HistoryStatusState`/`HistoryFrames`/`HistoryTopProcesses`/`HistoryEvents`/`HistoryTopSparklines`/`HistoryCompareFrames`，避免多次状态写入触发 HistoryPage 重复重建。
   - sparkline 仍在 Top 进程返回后按 pid 索引并行准备（最多 12 条），不阻塞其它结果可见。
3. **Top 进程查询改为两阶段，保持数据口径不变**：
   - 第一阶段只扫描 `pid,start_utc,cpu_pct,mem_bytes`（`process_samples` 与 `process_samples_minute` 的 `ts` 范围），按原排序规则 `COALESCE(AVG(cpu_pct),-1) DESC, COALESCE(AVG(mem_bytes),0) DESC` 取 `LIMIT` 候选键；
   - 第二阶段只对胜出的键逐条通过 `ix_samples_pid`（新增 `ix_samples_minute_pid(pid,start_utc,ts)` 索引）读取完整聚合（名称、峰值、磁盘、网络、GPU、首末时间、前半/后半平均 CPU 多列），按第一阶段顺序输出。
   - 聚合口径、字段值、排序与限流行为不变；仍返回真实样本均值，不插值、不抽样、不伪造。
   - 实测：24 小时 `QueryProcessesAsync` 210→**121 ms**，7 天 331→**193 ms**；AOT CLI 单次 `--cli history` 总耗时 24 小时 340→**255 ms**、7 天 497→**326 ms**（含进程启动与其它查询）。

## 影响

- 切到历史页：`SetPage` 立即返回；首次打开先显示“读取中”状态，后台并行查询完成后刷新数据（最慢的 Top 进程查询决定总耗时，本机 24h 约 120 ms / 7d 约 190 ms）；曾打开过时先显示缓存数据并由后台刷新，不再冻结窗口拖拽/点击。
- 内存/CPU：只读连接仍按查询创建并释放，无新增常驻连接；查询并发度为 4–5 个短生命周期任务，随后释放；SQLite 仍使用 `temp_store=MEMORY`。
- 历史数据库结构仅新增 `ix_samples_minute_pid`（`CREATE INDEX IF NOT EXISTS`，分钟表为空/较小，旧库首次打开自动补建，不提升 schema 版本）；导出的只读副本在没有该索引时查询仍正确，只是分钟表查询退化为小范围扫描。
- 不影响指标口径、`frames`/事件/回放/导出导入、15 分钟热环、CLI/MCP 只读接口与诊断规则。

## 验证

- 新增 Headless `History_page_switch_runs_queries_off_ui_thread_and_reuses_fresh_state`：用同步阻塞 80 ms 的假历史服务模拟慢 SQL，断言 `SetPage(AppPage.History)` 返回 <100 ms、数据随后完整渲染、10 秒内回到历史页不重复查询、切范围仍能重新加载。
- 新增 Engine `Query_processes_returns_limited_top_rows_by_average_cpu_then_memory`：验证两阶段查询的 Top-N 截断、按平均 CPU 再按平均内存排序、均值/峰值/样本数、空 CPU 排最后。
- 既有历史存储、保留期、导出导入、Headless 历史页测试全部通过；串行全量 **308/308**（Domain 20、Engine 105、Windows 集成 47、Headless 117、Architecture 19）、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计 16 项目通过。
- 53 张黄金截图重生成至 `TestResults/golden-20261226-8`（无界面视觉变更）；性能探针 30 次：排序 P95 **1.205 ms**、平滑 **2.468 ms**、跳转 **14.368 ms**（≤16.7 ms）。
- AOT 单文件 `WinTask.exe` **27,491,328 字节**，SHA-256 `4457ea55e83380dcfb7284ec9b6006a45ea14c2aa96b4d5e634ebad3e39e89e7`；`--version` 与 `--cli performance --json` 冒烟通过。

## 未验证与后续

- 真实应用窗口的交互帧耗时未用 ETW/帧分析器逐帧采集；依据代码路径（UI 线程不再执行 SQLite）与延迟注入测试验证，需用户在最新预览中体感确认。
- 7 天满量（约 240 万样本）数据库的查询耗时未生成等量数据集实测，为按当前 42 小时/33.68 万样本的线性估算；两阶段查询已移除宽行/字符串聚合与排序临时表，若后续仍不足可评估对 `(pid,start_utc,ts,cpu_pct,mem_bytes)` 的覆盖索引或分钟级增量汇总（需另立 ADR 评估写放大与迁移成本）。
- 周期 10 秒刷新仍会重新执行完整查询；如后续需要进一步降低后台占用，可在空闲/非激活时暂停或延长刷新间隔。
