# ADR-0041：暗色层次提亮、分组行去底色与逻辑处理器实时频率/统计

- 状态：已接受（暗色色阶由 ADR-0042 按参考截图校准）
- 日期：2026-12-24
- 关联：docs/wintask-ui-ux-spec.md §2.1/§3.2/§3.4/§4.2/§4.3、docs/wintask-metrics-spec.md §1.3/§2.2、docs/wintask-task-list.md 0.4-013、docs/wintask-0.4.0-verification.md §8；修订 ADR-0039 的暗色色阶

## 背景

- 进程页与三张管理页的应用/后台分组行在折叠时带有整行背景色（自绘 `GroupBg` 与 `.wt-mt-row.group` 的 `--wt-surface`/`--wt-group-bg`），多个折叠应用并排时整表出现大量色块，层级混乱；同时管理页 group 规则的背景会覆盖悬停/选中反馈。
- 用户反馈夜间模式偏暗、灰阶层次不够清晰，与参考的深色任务管理器截图相比背景和卡片接近发黑；且自绘进程表、图表提示框、托盘/任务栏监控覆盖层需要同步同一套暗色 token。
- CPU 逻辑处理器视图只有小图与编号，没有 Win11 任务管理器式的网格、实时频率和渐变曲线；原生 `CallNtPowerInformation(ProcessorInformation).CurrentMhz` 在 AMD 测试机停留在约 2.50 GHz，不随负载变化。
- CPU 右侧统计信息与内存统计在 `NativeProcessSnapshotSource.ReadMemory` 5 秒缓存及 `FormatUptime` 分钟精度下刷新不够实时；`PerformancePage` 逻辑处理器模式此前隐藏右侧统计卡，用户无法同时查看逻辑网格与实时统计。

## 决策

1. **分组行去掉整行底色**
   - 删除 `ProcessTablePalette.GroupBg` 及自绘逻辑中的 `viewRow.IsGroup ? palette.GroupBg`，分组标题行仅使用卡片/分区底色和文字层级；删除 `--wt-group-bg` token。
   - `.wt-mt-row.group` 只保留字重/文字色/可点击样式，不再设置 `background`，使悬停与选中态由统一的 `.wt-mt-row:hover`/`.selected` 提供。
2. **暗色主题整体提亮并统一同步**
   - 采用新的中性石墨灰五级：`--wt-chrome #212121` / `--wt-bg #272727` / `--wt-card #2e2e2e` / `--wt-surface #363636` / `--wt-elevated #404040`；辅助表面 `--wt-muted #363636`、`--wt-control #3a3a3a`、`--wt-input #393939`、`--wt-secondary #303030`；文字 `--wt-fg #f0f0f0` / `--wt-fg2 #d4d4d4` / `--wt-muted-fg #a8a8a8` / `--wt-muted-2 #828282`；边框 `#505050` / `#404040` / `#666666`；悬停 `#3b3b3b`，选中 `#3d4c60`，资源选中 `#3b4757`，表格表头 `#292929`，滚动条 `rgba(255,255,255,0.26)`。五层仍为纯中性灰（RGB 三通道相等）且逐级提亮，继续满足 ADR-0039 的对比度门禁。
   - 同步 `ProcessTablePalette.Dark`、强调色选中底（Indigo/Teal/Rose 提亮）、`ChartAreaView` 暗色提示框、`WindowsMonitorOverlay` 与 `WindowsTrayIcon`（含右键菜单 hover 与强调色），保持各层与 CSS token 一致。
3. **逻辑处理器网格与实时频率**
   - `CpuCoreSample` 增加可空 `CurrentFrequencyMhz`；逻辑处理器每格显示编号、实时频率（GHz）、利用率与独立曲线，卡片采用 `repeat(auto-fit, minmax(116px, 1fr))` 网格并保持在 1240 px 下 4 列、与右侧统计卡同屏。
   - 新增 `Charts.CoreChart`：竖向 `userSpaceOnUse` 线性渐变描边（越往上颜色越亮）、半透明填充、3×3 网格；浅色与深色各自配色；缺失断线不插值。
   - 每逻辑处理器实时频率来自独立 PDH 查询：`Processor Frequency × % Processor Performance ÷ 100`，按实例名 `group,cpu` 经 `GetActiveProcessorCount` 映射到逻辑索引。采样在后台定时器执行（首拍基线后 300 ms 取样，之后约 700 ms 刷新），快照读取只取最近发布的不可变数组，不阻塞快照路径；未就绪时回退现有 `ProcessorPowerInformation` 平均频率，不伪造逐核值。
4. **统计信息实时刷新**
   - CPU/内存概览每次发布新快照都会重建统计行：CPU 利用率、速度、进程/线程/句柄、正常运行时间实时取自最新快照；正常运行时间精确到秒（中文 `X 天 X 小时 X 分 X 秒`，英文 `Xd Xh Xm Xs`）。
   - `GetPerformanceInfo` 保留缓存以避免每次快照付出数毫秒，但 TTL 由 5 秒降为 500 ms：前台 1 s 采样逐拍刷新，突发/连续读取复用最新缓存；`GlobalMemoryStatusEx` 物理内存仍每拍读取；压缩内存仍因无可靠标准源显示 `—`。
   - 逻辑处理器模式保留右侧统计卡与分隔条（移除 `is-cores` 单列全宽布局），统计与逻辑网格同屏刷新。
5. **验证**
   - 更新 Headless：逻辑处理器模式断言 4 个网格卡、每卡频率与渐变 SVG、aria 标签、1 张统计卡且统计含速度；新增 `PerformancePage_stats_refresh_live_for_each_snapshot_and_include_seconds` 验证 3 个快照的 CPU/内存统计与秒级 uptime 实时变化；暗色测试增加提亮最小亮度与分组行无背景断言。
   - Windows 集成测试轮询等待逐核频率就绪并断言存在正值；快照延迟测试维持 10 ms 预算。黄金截图新增暗色逻辑处理器页面并刷新进程/性能/设置等截图，累计 52 张（含 ADR-0042 暗色设置页与 ADR-0043 性能页）。

## 影响

- 公开配置：无 schema 变更；仅视觉与实时数据刷新行为变化。
- 领域模型：`CpuCoreSample` 增加可选参数 `CurrentFrequencyMhz`（默认 null），现有构造调用保持源兼容；快照源的 `IDisposable` 用于释放后台 PDH 采样器。
- 可解释性：逐核频率由 PDH 组合公式给出并在未就绪时回退总体平均；压缩内存仍为真实缺测 `—`，不伪造 0。快照 P95 保持约 5 ms（本机实测 4.87 ms），避免将 PDH/GetPerformanceInfo 同步开销带入采样热路径。
