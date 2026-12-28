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
