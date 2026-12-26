# ADR-0052：Latest-Truth 实时采样、源级新鲜度与无 barrier 发布语义

- 状态：已接受（2026-12-26）
- 日期：2026-12-26
- 关联：[wintask-optimization-plan.md](../wintask-optimization-plan.md) §3.1 / RT-01～RT-09、`src/WinTask.Engine/SamplingCoordinator.cs`、`src/WinTask.Engine/SourceWorker.cs`、`src/WinTask.Domain/SourceState.cs`、`tests/WinTask.Engine.Tests/SamplingFreshnessTests.cs`

## 背景

原采样协调器每拍用 `Task.WhenAll` 等待全部源，再以全局 2000 ms 预算与每源每拍临时线程执行；最慢源决定整份快照的发布时间，超时只会取消等待而无法隔离同步调用，且所有源共用拍时间戳、速率使用协调器名义间隔，无法按真实时间解释延迟或源级陈旧。优化方案 v4.0 给出 Latest-Truth 六原则：固定节拍、单源单飞、慢源隔离、最新值发布、真实时间与来源、极端状态可解释降级。

## 决策

1. **固定节拍与预算**：`RunAsync` 按单调时钟绝对边界开始下一拍，超拍跳过错过的拍并重新同步（不补拍、不追帧），记录 `DroppedTicks`/`TickSlipMs`。前台定义为窗口可见且未最小化（未激活/被遮挡不降为后台 5 s），仅最小化或隐藏到托盘使用后台间隔；恢复前景、修改间隔或取消暂停立即唤醒循环并重排下一拍。`sourceBudget = min(interval × 40%, 300 ms)`；`publishCutoff = min(interval × 50%, 400 ms)`。旧 `SamplingOptions.SourceBudgetMs` 仅作为内部测试/回滚字段，可收紧但不能把预算放大回 2000 ms，不通过 UI 暴露。
2. **常驻源 worker 与单飞邮箱**：每个每拍动态源（nt-snapshot / pdh-gpu / disk / network / etw-network / battery / pdh-workunit）拥有一个常驻后台专用线程；触发只投递序号，单源最多一个在途采样，期间新触发合并为一次 pending（记录 `CoalescedTriggers`）。可取消的异步源在预算到期时通过链接 `CancellationToken` 取消并记 `timeout` 失败；不可取消的同步原生调用留在其 worker 内，超发布截止后照常发布旧值并标 `Stale`，其晚到结果经 50 ms 合并窗口触发最多一次补充发布。
3. **无 barrier 最新值发布**：发布器到截止时刻从各源最新槽合成不可变快照；NT 样本的完整列计算结果缓存为基列（`ProcessColumns _baseColumns`），陈旧回放或迟到可选源补发只在副本上叠加 GPU/网络/Work Unit/电源等覆盖层，不重复推进或清空速率基线。`SnapshotStore` 只保留最新快照；序号单调递增，旧结果不覆盖新结果；UI 只租用最新快照，不建立历史快照队列。
4. **源级样本契约与真实速率**：
   - 每源记录 `SourceSequence`、开始/完成单调时间、墙上时间、状态（`Fresh`/`Stale`/`Unavailable`）、错误码与刷新策略（默认 `StaleAfter = max(2 × expectedInterval, 2.5 s)`、`UnavailableAfter = max(4 × expectedInterval, 10 s)`）。
   - 进程 CPU/磁盘计数速率使用相邻 NT 读数的真实单调时间差，不再用协调器名义间隔；网络与 ETW 网络源使用各自实际读数时间差并对超过 10 s 的间隔按新基线处理。
   - 超时、失败、暂停恢复、恢复首拍重置对应源基线：首有效样本速率保持 N/A；进程 PID 复用由 `ProcessKey` 创建时间识别；`IRateBaselineSource` 让 PDH/网络源消费重置请求。
   - 源级状态作为 `ProcessSnapshot.SourceStates` 侧挂字段（`SourceSnapshotState`），不改变既有 CLI/MCP JSON、历史或 `.wtrace` schema；`Snapshot.Sources` 仍保留既有健康列表。
5. **数据真实性**：失败/超时/未完成源保留上次真实值至 `UnavailableAfter` 并标 `Stale`；超过窗口返回 N/A/`—`，不按 0 聚合或排序；首拍速率 N/A；`N/A` 永远排最后；曲线按源状态在缺测拍留空，不插值、不复制旧值。Work Unit 归属在失败/未确认时回退宿主自身身份，并增加 owner 创建时间不晚于 host 的单调性校验（GR-04）。
6. **网络热路径 TTL**：每拍 `GetIfTable2` 读取计数器与 Wi-Fi 动态连接属性（PHY/SSID/信号共用一次 `WlanQueryInterface`）；地址/DNS 后缀/驱动元数据走 5 s TTL 拓扑缓存（可配置 0–10 s，0 为每拍刷新回滚开关）。通过 `InterfaceLuid`/`InterfaceIndex`/`OperStatus` 签名变化立即失效；首次拓扑读取失败返回源失败而非空列表，已有缓存时保留旧元数据并标记 `IsMetadataStale`。
7. **本地观测与 UI**：`PerformanceMeters` 增加每源 `SourceMeter`（耗时 P50/P95/P99、开始延迟、新鲜年龄、丢拍、合并、陈旧、基线重置、失败、worker 重启、拒绝计数）与协调器级计数；`--probe-output` 与 `--sampling-probe` 输出上述摘要（零遥测）。UI 遵循 ADR-0035：不恢复过期横幅或行置灰，源级状态/年龄放在状态栏实时指示器的 tooltip/aria 与本地诊断中。

## 影响

- `SamplingCoordinator`、`ProcessMetricsTracker`、`PerformanceMeters`、`NetworkProbe`/`NetworkMetricsSource`/`WlanProbe`/`DiskMetricsSource`/`PdhGpuSource` 按上述语义实现；补充 `SamplingFreshnessTests` 覆盖预算公式、阻塞/永不返回/异常/恢复、单飞合并、补充发布、0.5 秒档、真实时间戳与基线重置。
- 既有 CLI/MCP schemaVersion=1 与历史兼容不变；新增 `SourceStates` 为内部侧挂字段。
- 可回退项：诊断可忽略；网络 TTL 设 0 强制每拍；`SourceBudgetMs` 可收紧测试；不退回 `Task.Run` 或全局 barrier。

## 备选与取舍

- 保留 `Task.WhenAll` 全局等待：被否决，最慢源决定全部发布且无强制截止。
- 每拍新建线程（旧过渡实现）：被否决，0.5 秒档线程创建/销毁成本与阻塞泄漏风险高。
- 历史快照队列/插值/复制旧值：被否决，违反“不伪造实时观感”。
- 迟到结果直接丢弃：被否决，与最新真实数据优先及 RT-05 合并补发要求冲突。
