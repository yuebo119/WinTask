# 全量重审实施验证记录（2026-12-28）

> 对应方案：[wintask-full-reaudit-optimization-plan.md](wintask-full-reaudit-optimization-plan.md) v1.1；
> 任务清单：[wintask-full-reaudit-task-list.md](wintask-full-reaudit-task-list.md) v1.0。
> 本记录只列出本次实际执行过的命令、结果与未验证项；未执行项不以“已完成”计入。

## 1. 环境与基线

- 分支：`main`（本地提交，未推送）。
- 起点：`45367db` 之后的工作树；本轮改动按任务分片本地提交。
- 系统：Windows 10.0.19045 x64；.NET SDK / 运行时与该仓库 `global.json` 一致。
- 工作树中本轮未提交的 `src/WinTask.Windows/EtwProcessLifecycleSource.cs` 起始改动已并入 D01/D02 提交 `714b295`。

## 2. 验证命令与结果

| 检查 | 命令 | 结果 |
|---|---|---|
| 格式 | `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过（先修正诊断服务/图标缓存缩进后复验通过） |
| 构建 | `dotnet build WinTask.slnx -c Release --no-restore` | 0 警告 / 0 错误 |
| 全量测试 | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1` | **566/566 通过**（Domain 33、Engine 200、Windows 集成 134、UI Headless 177、Architecture 22），失败 0、跳过 0 |
| 依赖漏洞 | `dotnet list package --vulnerable --include-transitive` | 全部项目无已知易受攻击包 |
| 黄金自检 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --self-test` | `Golden self-test: empty=True missing=True extra=True singleColor=True transparent=True valid=True` |
| 英文扫描 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- --check-english` | `English UI scan passed: no untranslated Chinese in tested states` |
| 黄金生成/核对 | `dotnet run --project tests/WinTask.GoldenShots -c Release --no-build -- TestResults/golden-20261228-final`，随后 `-- --check TestResults/golden-20261228-final` | 75 张生成并 0 像素差通过 |
| 旧基线差异 | 对 `TestResults/golden-20261227-16` 执行 `--check` | 73/75 一致；`startup-detail-1240x800.png` / `startup-detail-800x520.png` 有 3200/2788 像素差，差异区域为“打开文件位置”按钮由禁用态变为可用态（E02 去除构建阶段同步 `File.Exists` 检查的预期行为变化），原件未删除 |
| AOT 冒烟 | `dotnet publish tests/WinTask.AotSmoke/WinTask.AotSmoke.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/aot-smoke` 后运行 exe | `WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local` |
| 桌面 AOT 发布 | `dotnet publish src/WinTask.Desktop/WinTask.Desktop.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64-final` | 成功；`WinTask.exe` **31,204,864 字节**，SHA-256 `f74a03ed1c6bebd74be148dca74969c18f10e175bf5128cfa81c10f5fcceceaa`；`--version` 输出 `WinTask 0.3.0` |
| 性能冒烟 | `dotnet run --project tests/WinTask.Performance -c Release --no-build -- --rows 1000 --iterations 5 --out artifacts/perf/final.json` | 排序平均 1.36 ms / P95 3.34 ms；跳转帧 P95 3.74 ms；平滑帧 P95 2.06 ms；空闲工作集 59.06 MB（私有工作集 25.22 MB）；场景为 headless-testtext、1000 行、5 次迭代，不是物理基准机的正式门禁 |

## 3. 本轮提交范围（按任务）

- 文档恢复与基线：重审方案/任务清单恢复到 `main`，`docs/README.md` 增加索引。
- A01–A06：StartupProbe 严格解析与超时清理、性能/历史探针原始样本与资源快照、性能计时暖机与负对照、PerformanceMeters 阶段计量、性能探针资源采样、Goldenshots 自检/基线集合校验/英文扫描与 CI 门禁。
- B01–B16：原生布局（IPv6/`RmProcessInfo`）与签名/信任校验、优先级映射与动作策略、分组键与树拓扑、批量/单命令身份复核、历史存储维护栅栏与导出/导入边界、身份/动作/服务/启动/IFEO/更新安全、等待链/文件占用/托盘/浮层资源、模型/指标/设置归一化、CLI 只读/脱敏/启动项 ID/命令 nonce 与审计。
- C01–C13（部分）：C02 超时在途源隔离、C03 迟到补发提交窗口、C04 原始批次独立不可变数组、C08 辅助源创建时间/采样时点归属、C09 缩容引用清理、C10 协调器统一取消关闭、C11 WorkUnit 新鲜映射、C12 阶段计量补全、C13 UI 采样通知合并与最新快照消费；C01 仅修复预算起点（同步超预算迟到结果保持既有契约），C05/C06/C07 未实施。
- D01–D13：ETW 事件版本字节/QPC 时间戳/v0–v4 与 v0–v2 长度校验、ETW 单实例/恢复/线程清理、GPU/WorkUnit/CPU 频率恢复与初始化、单核缺测空值、网卡并发基线、磁盘容量来源、蓝牙异步/过期/失败/取消与电量缓冲、窗口拾取跨线程取消、服务能力与文件占用/信任分类、CLI 网络与资源释放。
- E01–E17（部分）：E01 前台不做阻塞式 GC；E02 部分（Startup 页去同步文件检查等）；E12 排序空值置底/组聚合实用率与稳定状态；E13 英文重复键清理与唯一性守卫；E16 性能历史缺测/设备变化补空；E17 诊断挂起候选、GPU VRAM-only N/A 语义、启动影响未知与诊断关闭等待。
- F01–F16（部分）：F06 诊断/热层时间窗；F07 关注进程按完整键提前纳入 Top-N；F14 `.wtrace` 导入配额/完整性、规则保存大小限制；F03 仅完整分钟桶对齐，其余未完成。
- G01–G12（部分）：G02 图标队列有界/通知限流/独立工作域；G03 窗口拾取/转储/图标/蓝牙独立有界工作域；G07 平台服务统一释放；G09 AppModel 释放租约/事件与 Shell 卸载处理；G12 本记录与任务状态更新。
- 其它已做但未逐项闭环：C01 同步超预算不阻断、F01 热层边界、F03 加权统计列、F04/F08/F12/F15、E02–E11/E14/E15、G01/G05/G06/G08/G10/G11 的剩余步骤未全部实施或未验证。

## 4. 明确未验证 / 未完成项

- 未在 Windows 11 23H2+ 实机验证；本机为 Windows 10 22H2 19045，且当前会话非管理员，ETW 提权实时采集仅验证了不可用/降级/解析固定样本路径，未验证提权实机事件流。
- 未验证真实 D3D11/200% DPI 实机、所有中英文/高对比/多显示器视觉回归；仅运行 headless-testtext 性能冒烟与软件黄金截图。
- 未执行 7 天 soak、物理基准机正式性能门禁与完整 NativeAOT 实机交互验证；本轮 AOT 仅做发布、版本冒烟与 AotSmoke。
- C05/C06/C07（通知通道分离、基础快照共享与辅助源独立数据块）、F02/F03 完整实时积分与加权分钟统计、F04 单写者命令队列、F08 批量趋势、F12 背压契约、E02–E11/E14/E15 多数 UI 深度改造、G01/G05/G06/G08/G10/G11 的剩余项未完成。
- `docs/screenshots/` 为不入库的本地黄金基线；本轮新基线在 `TestResults/golden-20261228-final`，不随 Git 提交。

## 5. 第二波补完（2026-12-28 延续）

第二轮继续完成了 E02、E06、E10、E11（详情请求代次）、E12（列宽隐藏列合并/悬停重映射）、E14（忽略版本提醒过滤/退出保存等待）、E16、F04/F05/F08/F12/F13、G01/G02/G03/G07/G09/G11 等可落盘项，并补充测试：

- `dotnet format WinTask.slnx --verify-no-changes --no-restore`：通过
- `dotnet build WinTask.slnx -c Release --no-restore`：0 警告 / 0 错误
- 全量测试：**570/570 通过**（Domain 33、Engine 203、Windows 集成 134、UI Headless 178、Architecture 22），失败 0、跳过 0
- 黄金截图：对 `TestResults/golden-20261228-final` **75/75 0 像素差通过**；`--self-test`、`--check-english` 通过
- NativeAOT 桌面发布（含 E03 独立诊断/规则工作域）：`artifacts/publish/win-x64-final/WinTask.exe` **31,254,016 字节**，SHA-256 `0bb3ee4c0e49ba3771c8923d712ab859ca1785491561836fd763f0fd31d4f16f`，`--version` 输出 `WinTask 0.3.0`
- AOT 冒烟：`WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`
- 任务清单当前：**61 完成、21 部分完成、11 待办**（部分完成与待办范围以任务清单状态为准；未验证项仍包括 Windows 11 实机、提权 ETW、真实 D3D11/200% DPI、7 天 soak 与物理基准机正式性能门禁）

## 6. F09 完整分钟统计表评估（2026-12-28，决策：不启用）

- 条件：Windows 10 19045 x64，项目锁定 SQLite 3.55.0，真实磁盘临时目录；7 天合成数据：120,960 帧（5 s）、2,419,200 条进程样本（每帧 20 条），查询 Top-20 进程聚合；10 分钟/1 小时/24 小时/7 天窗口均按分钟对齐；每个窗口预热 1 次后正式 5 次，P95 取 nearest-rank（5 个样本最大值）。原始 JSON 保存在本地 `artifacts/perf/minute-stats-7d-low.json` / `minute-stats-7d-high.json`（`artifacts/` 按仓库规则不入库）。
- 等价性：探针逐窗口对比原始查询与完整分钟统计查询的 Top-20 结果（顺序、Key、Name、平均/峰值 CPU、平均/峰值内存、平均磁盘、网络累计字节、平均 GPU、样本数、首末时间、前后半段 CPU），全部字段一致后通过；探针结果如下。

| 场景 | 分钟表行数 | 原始库字节 → 加表后字节（增量） | 分钟表构造 | 构造期 WAL 峰值 |
|---|---:|---:|---:|---:|
| 低轮换（20 身份） | 201,600 | 230,309,888 → 251,789,312（+21,479,424，+9.33%） | 2,722 ms | 21,638,272 B |
| 高轮换（80 身份） | 806,400 | 231,936,000 → 318,058,496（+86,122,496，+37.13%） | 3,594 ms | 86,660,112 B |

| 窗口 | 低轮换 原始 P95 | 低轮换 分钟表 P95 | 高轮换 原始 P95 | 高轮换 分钟表 P95 |
|---|---:|---:|---:|---:|
| 10 分钟 | 2.99 ms | 0.37 ms | 1.50 ms | 0.83 ms |
| 1 小时 | 17.20 ms | 1.17 ms | 7.20 ms | 4.38 ms |
| 24 小时 | 814.68 ms | 25.91 ms | 453.93 ms | 106.12 ms |
| 7 天 | 6,248.91 ms | 192.16 ms | 3,525.53 ms | 1,073.57 ms |

- 决策：**当前不启用完整分钟统计表**。依据：默认保留期 7 天时 10 分钟/1 小时原始查询已为 1.5–17.2 ms；完整分钟表虽然把 24 小时/7 天查询加速约 3–32 倍，但常驻写入会带来 +9.33%～+37.13% 磁盘占用、21.6–86.7 MB 维护期 WAL 与 2.7–3.6 s 单次构造成本（高轮换 7 天），且当前没有产品查询延迟门禁证明必须付出该成本；既有 >7 天的 Top-20 分钟聚合表继续保留，复合键查询优化（F05）继续作为主要路径。触发复评条件：长期保留用户（14/30 天）的 24 小时/7 天历史查询出现可复现的用户可见卡顿，或业务明确 7 天查询延迟预算。未新增产品 schema/查询半成品路径，仅保留 `WinTask.Performance --minute-stats` 基准探针供复测。

## 7. 第三波补完与收口验证（2026-12-28 延续）

第三波完成托盘菜单手型光标、E08、G05、F14、F16、F09、E12、G06，并补齐 F01 热查询实际覆盖判定：

- `d8064f0` 托盘菜单项悬停显示 `IDC_HAND`，分隔线/边缘保持箭头，关闭恢复箭头；集成测试覆盖。
- `c8b91cb` E08 命令面板独立组件与陈旧进程命中校验。
- `f6761f7` G05 PID owner 代际/容量/时间淘汰、设备环过期回收、包清单 FIFO 同步清理、隐藏资源顺序保留。
- `2843b5d` F14 `.wtrace` 固定条目/流式上限/结构校验与自有导入导出过期清理（配额）。
- `4b2812e` F16 热环与温层样本集合/查询语义统一，热冷等价测试通过。
- `f76e3fc` F09 分钟统计表实测评估，决策不启用，保留基准探针（见 §6）。
- `052292e` E12 进程详情复制文本去除重复 PID。
- `d066e90` G06 设置快照捕获、单写者合并队列、后台工作域原子写盘与 `LastSettingsSaveError`。
- `dba2e3a` F01 热查询按真实保留覆盖范围判定（不再用固定 600 s 时间常数拒绝稀疏采样长覆盖）。

最终验证（当前源码）：

- `dotnet build WinTask.slnx -c Release --no-restore`：0 警告 / 0 错误。
- `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1`：**583/583 通过**（Domain 33、Engine 211、Windows 集成 135、UI Headless 182、Architecture 22），失败 0、跳过 0。
- `dotnet format WinTask.slnx --verify-no-changes --no-restore`：通过。
- 黄金截图：`--check TestResults/golden-20261228-final` **75/75 0 像素差通过**。
- AOT 冒烟：`WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`。
- NativeAOT 桌面发布：`artifacts/publish/win-x64-final/WinTask.exe` **31,313,920 字节**，SHA-256 `4bb241407e71b27f49f3d2c879cec896a9e22951526f258e0693b0512f6fafa0`；已启动最新产物 PID 42480（窗口响应正常）。
- 任务清单当前：**67 完成、18 部分完成、8 待办**（待办：C06/C07/E04/E05/E07/E09/F02/F10；G06 的慢盘注入/退出重启回读与 G09 生命周期仍按部分完成跟踪；未验证项仍包括 Windows 11 实机、提权 ETW、真实 D3D11/200% DPI、7 天 soak 与物理基准机正式性能门禁）。
- 说明：全量测试曾在主机高负载下出现一次既有的 `Nt_snapshot_latency_stays_within_ten_millisecond_budget` 计时抖动（10.5–11.1 ms），单独重跑及随后全量重跑均通过；未修改或放宽该测试断言。

## 8. 第四波补完与收口验证（2026-12-28 延续）

第四波完成 E16、E09（共享几何与去重，剩余真实时间轴字段仍按部分完成）、G01、F10、F02（剩余峰值持久化随 F03），并重新发布 AOT 最新产物：

- `7936234` E16：`PerformancePage.RefreshLiveDataIfNeeded` 复用同拍资源集合，事件刷新后的 `BuildCore` 不再重复 `BuildResources`；新增 `ResourceBuildCount` 断言单拍构建 1 次、无 `State<T>` 重建。
- `f10e632`、`4cd6fb3` E09：新增 `PlotGeometry`，面积曲线、十字线、提示圆点、最近点命中共用坐标映射并保留前导缺测压缩；`ChartAreaView` 悬停定位与提示点改走同一几何；`AppModel.RefreshFromSnapshotCore` 对同一快照 `Sequence` 只追加一次历史，避免 force 刷新重复点；保留旧 painter 的 float 舍入顺序消除黄金 1 通道像素差。
- `30b0503` G01：`ProcessMetadataService` 增加解析超时（默认 2 s）、取消、`Dispose` 中止在途解析与清空队列；过期 `ProcessKey` 在执行前丢弃，优先候选可驱逐排队普通候选；`BlockingMetadataResolver` 测试超时与释放；桌面组合根释放服务。
- `d2b3bed` F10：统一 `user_version` 与 `meta.schema_version` 作为版本真源并拒绝较新版本；旧 schema 迁移前用 `SqliteConnection.BackupDatabase` 生成临时备份，事务内建表/补列/升级版本并执行 `integrity_check`，失败恢复原库并保留备份；覆盖 v1 数据升级、较新 meta 拒绝与损坏文件不修改。
- `3560115` F02：`HistoryRecorder` 按实际 monotonic tick 间隔加权累计每个 `ProcessKey` 的 CPU/内存/磁盘/GPU/网络，网络缺失不伪造；每 5 秒温层按 Top-N + 关注进程输出，短命进程退出后在本桶封闭；峰值统计持久化仍随 F03 schema 迁移。
- 黄金基线：`performance-memory-hover-1240x800.png` 的预期变化来自 E09 去重后序列与悬停点对齐，已更新本地 `TestResults/golden-20261228-final` 基线（不入库），其余 74 张逐像素保持一致。

最终验证（当前源码）：

- `dotnet build WinTask.slnx -c Release --no-restore`：0 警告 / 0 错误。
- `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1`：**589/589 通过**（Domain 33、Engine 215、Windows 集成 135、UI Headless 184、Architecture 22），失败 0、跳过 0。
- `dotnet format WinTask.slnx --verify-no-changes --no-restore`：通过。
- 黄金截图：`--check TestResults/golden-20261228-final` **75/75 0 像素差通过**。
- AOT 冒烟：`WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`。
- NativeAOT 桌面发布：`artifacts/publish/win-x64-final/WinTask.exe` **31,334,400 字节**，SHA-256 `c7ec3fe9eedba0f1c528dc286b84430e1d76fd50998009e3c8dda66b9827e695`，`--version` 输出 `WinTask 0.3.0`；已启动最新产物 PID 43728（窗口响应正常）。
- 任务清单当前：**70 完成、18 部分完成、5 待办**（待办：C06/C07/E04/E05/E07；未验证项仍包括 Windows 11 实机、提权 ETW、真实 D3D11/200% DPI、7 天 soak 与物理基准机正式性能门禁）。

## 9. 第五波补完与收口验证（2026-12-28 延续，全部待办清零）

第五波完成 C06、C07、E04 闭环、E05、E07，并对共享快照与列表排序复用增加可复跑基准探针 `d440434`：

- `5874e11` C06/C07：`SamplingCoordinator` 移除 `_baseColumns` 与常规/回放路径全部 `ProcessColumns.CopyFrom`，改为持有最新 NT 基础快照引用（`ProcessSnapshot` 引用计数、替换与 `Dispose` 释放）；新增 `ProcessSnapshot.RentSharedOverlay` / `ProcessColumns.CreateSharedOverlay`，复用 32 列不可变基础列，仅为网络、GPU、电源、WorkUnit 10 个叠加块从 `ArrayPool` 租还独立数组（`ReleaseSharedOverlay` 归还），`ApplyOverlays` 语义不变；补充来源版本 `SharedBaseSequence` 与 `IsSharedOverlay`。
  - 测试：`Stale_replay_records_apply_overlays_stage` 验证过期回放共享基础列、叠加列独立、与基础逐字段相等、无整表复制；`Blocking_source_does_not_delay_publication...` 验证迟发 GPU 补充发布为共享叠加、`ColumnCopyMs.Count==0`、`SharedOverlayPublishes` 与 `SharedRentals` 增长；`Shared_overlay_snapshots_share_arrays_and_return_pooled_resources` 验证写叠加不污染基础、基础/叠加引用归零、ArrayPool 资源释放与池复用；`Snapshot_store_keeps_only_latest...` 更新为 store + 共享基础引用（2）且池 outstanding 仍为 1。
  - 基准（`WinTask.Performance --snapshot-overlay`，Windows 10 19045 x64，合成列、3 次预热后均摊）：300 行整表复制 0.0027 ms / 叠加租还 0.0021 ms；1000 行 0.0094 / 0.0024 ms；3000 行 0.0292 / 0.0034 ms。常规路径复制次数与分配均为 0；叠加路径每拍一次性对象分配 488 B（数组来自 `ArrayPool`，无数组 GC 分配），不再保留 42 列基础副本，仅 10 列叠加块。
- `189d941` E05：`ProcessViewLogic.TryRebindListRows` 对 List/无搜索且输入身份顺序与排序键全部未变时复用缓存顺序，直接重绑新快照行视图；排序键比较覆盖全部列（N/A/空串按比较器语义），任意相关键变化、搜索、模式/分组/语言切换回退全量重建；`AppModel.ListOrderReuseEnabled` 提供独立回退开关，新增 `ViewRebuildCount`/`ViewOrderReuseCount`。Headless 验证 Name 排序指标刷新复用（`ViewRebuildCount` 不增、`ViewOrderReuseCount` 增）、结果与全新 `ProcessViewLogic.BuildView` 元素级一致、CPU 指标排序变化/搜索/关闭开关均重建。
  - 基准（`--list-order`，同上环境，100/1000/3000 行，Name 升序）：全量排序 0.0569 / 0.8811 / 2.5865 ms，顺序复用 0.0441 / 0.3932 / 0.7668 ms（分别约快 1.3× / 2.2× / 3.4×）；每拍分配 10,544→10,456、104,144→104,056、312,552→312,056 字节（各少 88 / 88 / 496 字节）。
- `189d941` E07：详情数值改为 `Text.Bind` 绑定文本（CPU/内存/磁盘/网络/GPU/线程/句柄/工作集/提交/I/O/IOPS/GPU 内存/父进程等），电源单独小组件更新，`DetailCpuHistory.Ordered` 零拷贝视图 + `StaticChartAreaView.LiveRevision` 只失效重绘而不复制小图数组；`AppModel` 仅在打开详情时逐拍更新 `DetailLiveRow`/`DetailLiveRevision`，仅结构字段变化递增 `DetailStructureRevision` 触发整树重建（`DetailBuildCount` 计数）。
  - 测试：`Process_detail_refresh_updates_bound_values_without_rebuilding_tree` 验证指标刷新 `DetailBuildCount` 不增但 CPU/工作集文本更新；`Process_detail_rebuilds_on_structural_exit_and_shows_exited_state` 验证进程退出触发结构重建并显示已退出；黄金 75/75 保持；复制详情去重 PID 已由 `052292e` 覆盖。
- E04 闭环：此前 `b13b1f2` 已实现 `ProcessGroupingModel.TryRebase` 与结构计数；本轮以 `Grouping_model_is_reused_across_search_sort_fold_partition_and_language` 回归证明搜索/排序/折叠/分区/语言投影和指标刷新时分组结构构建数为 0、`GroupingModelReuseCount` 增长且投影签名与全新建模一致，共享基础快照列提供稳定来源。
- `d440434`：新增 `--list-order`（`ListOrderProbe`）与 `--snapshot-overlay`（`SnapshotOverlayProbe`）性能基准入口，不进入产品运行路径。

最终验证（当前源码）：

- `dotnet build WinTask.slnx -c Release --no-restore`：0 警告 / 0 错误。
- `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore --max-parallel-test-modules 1`：**593/593 通过**（Domain 33、Engine 216、Windows 集成 135、UI Headless 187、Architecture 22），失败 0、跳过 0。
- `dotnet format WinTask.slnx --verify-no-changes --no-restore`：通过。
- 黄金截图：`--check TestResults/golden-20261228-final` **75/75 0 像素差通过**。
- AOT 冒烟：`WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local`。
- NativeAOT 桌面发布：`artifacts/publish/win-x64-final/WinTask.exe` **31,375,872 字节**，SHA-256 `6161608ed5089be60e7d96a3546783a4121117ec34eab74ed0614fc43f4611de`，`--version` 输出 `WinTask 0.3.0`；已启动最新产物 PID 40332（窗口响应正常）。
- 任务清单当前：**75 完成、18 部分完成、0 待办**；剩余 18 项部分完成涉及历史峰值/每分钟聚合（F02/F03）、热环与通知通道（C01/C05/F01/F15）、UI 深度项（E09/E11/E13/E14/E15）、图标/阻断工作域与资源释放（G02/G03/G06/G07/G08/G09/G10）；未验证项仍包括 Windows 11 实机、提权 ETW、真实 D3D11/200% DPI、7 天 soak 与物理基准机正式性能门禁。
