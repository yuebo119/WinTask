# ADR-0035：过期提示仅保留状态栏与 32 位进程标识

- 状态：已接受（2026-12-24；位数识别回退、分组主程序规则与统一徽章由 ADR-0060 修订）
- 日期：2026-12-24
- 关联：`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/ProcessTablePainter.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.UI/ShellStyles.cs`、`src/WinTask.Windows/ProcessFlagProbe.cs`、`src/WinTask.Windows/NativeProcessSnapshotSource.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`docs/adr/0033-data-reliability-hardening.md`、`docs/adr/0034-friendly-process-names-and-app-icons.md`

## 背景

用户反馈两项调整：

1. 进程页顶部“数据已过期 · 显示上次成功采样，等待采样恢复”横幅和 `ProcessTable.DataStale` 行置灰不需要显示，只在底部状态栏显示“数据过期”状态。
2. 进程列表需要标识 32 位（WOW64）程序。

原 ADR-0033 同时提供状态栏、页头横幅与行文本置灰；实际使用中横幅占用进程表垂直空间、行置灰降低可读性且旧数据仍可正常查看，状态栏已经足够提示。32 位程序识别可在现有后台进程标志缓存中通过 `IsWow64Process2` 获得，不需要新增采样线程或热路径 P/Invoke。

## 决策

1. **Stale 仅状态栏**：
   - 保留 `AppModel` 的 `DataStale` 计算（`MetricFormulas.IsStale(now, snapshot.TimestampUnixMs, sampler.IntervalMilliseconds)`，暂停不计过期）与 `ShellPage` 定时器 `TickFreshness`；状态栏实时指示器在未暂停且过期时显示警示色 `数据过期`，并保留 `最后更新 HH:mm:ss`；恢复新快照或暂停后自动恢复 `实时`/`已暂停`。
   - 移除 `ProcessPage` 的过期横幅、`ProcessTable.DataStale` 属性/比较/传递与 `ProcessTablePainter` 的 muted 调色板切换；移除 `.wt-stale-banner` 样式与未使用的翻译词条。旧快照仍原样显示，不修改数值、不逐行置灰。
   - 暂停状态不标过期（语义不变）。
2. **32 位进程标识**：
   - `ProcessFlagState` 追加 `Is32Bit`；后台 `ProcessFlagProbe` 在查询受保护/效率模式时复用已校验创建时间的句柄，调用 `IsWow64Process2(handle, out processMachine, out nativeMachine)`；`processMachine == IMAGE_FILE_MACHINE_I386 (0x014c)` 或 `ARMNT (0x01c4)` 视为 32 位 WOW64 进程；`IsWow64Process2` 失败或句柄不可用视为未知（false，不伪造 64 位）。
   - `RawProcessSample` 追加可选 `Is32Bit`；`ProcessMetricsTracker` 写入 `ProcessFlags.Is32Bit`；`ProcessRow`/`ProcessRowView` 暴露 `Is32Bit`；分组/聚合行仅当全部成员均为 32 位时置 `Is32Bit`（混合组不标）。
   - 进程表名称列在主标题后绘制紧凑 `32 位` 圆角徽章（中英文 `32-bit`，保留 46 px 预留避免长名称挤掉徽章），其后再显示分组计数/exe 提示/归属原因；无障碍 `aria-label` 追加 `32 位`；详情 Sheet 头部显示 `32 位` 徽章；`ProcessRowFactory` 合成行保持 64/未标状态。
   - 图标/名称/连接链路不受影响；连接页不额外显示位数徽章（保持列密度）。
3. **文档同步**：更新 ADR-0033 的 Stale 展示范围（注明 2026-12-24 按用户要求收敛为仅状态栏）、UI/指标规格与验证记录；新增本 ADR。

## 影响

- UI 更简洁：进程页不再出现过期横幅或整表置灰；状态栏“数据过期”警示仍然生效，并随新数据/暂停自动切换。
- 32 位标识不增加采样热路径开销：沿用已有后台标志缓存（可见进程 TTL 2.5 s / 普通 8 s，失败 15 s 退避）；受保护/跨权限进程若无法打开句柄则不标 32 位，不误报。
- 数据模型追加可选 `Is32Bit` 尾部字段，旧构造点、历史/CLI/存储兼容；无新增依赖。

## 验证

- Engine：指标测试断言 `RawProcessSample.Is32Bit` → `ProcessRow.Flags.Is32Bit` / `Is32Bit`；分组聚合全 32 位/混合组规则由现有聚合逻辑覆盖。
- Windows 集成：新增 `Process_flag_probe_detects_32_bit_wow64_and_64_bit_processes`，分别启动 `SysWOW64\ping.exe` 与 `System32\ping.exe`，断言前者 `Is32Bit=true`、后者 `false`。
- Headless：更新过期测试 `Stale_snapshot_marks_status_bar_only_and_clears_on_recovery`，断言状态栏 `数据过期`、无横幅、无旧横幅文案、新快照后恢复 `实时`；名称端到端测试断言 32 位进程无障碍标签含 `32 位`、详情头部显示 `32 位` 徽章。
- 详细结果见 `docs/wintask-0.3.0-verification.md` §3.21。
