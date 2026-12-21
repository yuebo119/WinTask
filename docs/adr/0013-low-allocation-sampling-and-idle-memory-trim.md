# ADR-0013：低分配采样与空闲内存收缩（工作集二次优化）

- 状态：已实施（2026-12-21）；软件路径工作集 96–100 MB、D3D11 118–125 MB，G-01 ≤80 MB 仍未通过（本机受第三方输入法注入与 AwAUI 基线影响），0.1.0 不发布
- 日期：2026-12-21
- 关联：ADR-0008、ADR-0010、ADR-0011、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`

## 背景

ADR-0011 后软件路径空闲工作集约 108.6–111.2 MB、默认 D3D11 约 138.1 MB，门禁为 ≤80 MB。用户要求再次尝试进一步降低内存，全局考虑、细处着眼、避免补丁式代码。本轮先用分域诊断（`GC.GetAllocatedBytesForCurrentThread`、`GC.GetGCMemoryInfo`、模块/区域扫描、特性化临时探针）拆解工作集，而不是直接调大 GC 阈值或放宽门禁。

### 诊断结论（2026-12-21，本机 Win10 22H2 / 32 逻辑处理器 / 150% DPI / 非管理员）

1. **第三方输入法注入是最大外部变量**：进程加载 `SogouPY.ime`、`SogouTSF.ime`、`PicFace64.dll` 等模块（镜像 WS 约 10 MB），并在私有堆留下约 25–30 MB 区域（字符串/指针区含 Sogou 数据）；同机最小 AwAUI + `ShellStyles` AOT 窗口即达 **80.5 MB WS**（私有 56.7 MB），仅比门禁高 0.5 MB。因此该机器上即使零业务逻辑也难以达标 ≤80 MB，干净基准机/VM 复测是必要证据，不能把本机结果外推为产品最终值。
2. **采样热路径存在可避免的托管分配**：活跃 UI 下启动后 10 秒总分配约 29–37 MB，其中采样约 18–19 MB/10 s（约 1 MB/s）。但也有线程池 TLS 池效应：`ArrayPool<byte>.Shared` 在 `Task.Delay` 续体落到不同线程池线程时反复分配 256 KB 缓冲区并留在各线程 TLS；`PdhGpuSource` 对每个 PDH 实例做 `Split('_')`、字符串化与临时字典构建，单次读取分配约 1.2–1.5 MB。
3. **GC 已提交内存高于存活对象**：启动后紧凑回收前 GC committed 约 24–31 MB、存活约 8.8–14 MB；启动期批量分配/UI 首次构建造成多余 region。一次紧凑激进回收可将 committed 压到约 9–12 MB，但普通后台刷新会在数秒内让 committed 再增长到 13–15 MB（主要来自每次 UI 重建与采样分配）。
4. **应用自有常驻对象已接近最小**：自绘表文本缓存、图标缓存、快照双缓冲、`PerformanceHistory` 等合计约 1.5–3 MB；剩余差距主要来自 WinTask.exe 镜像（约 10 MB WS）、AwAUI 平台/文本栈与上述输入法注入。

## 决策

### 1. 采样热路径改为零/低分配（Windows 适配层）

- **`PdhGpuSource`**：
  - 使用一个随需增长的原生 scratch 缓冲（`NativeMemory.Alloc/Free`，`Dispose` 释放）替代每次 `ArrayPool<byte>.Shared.Rent`；不再跨线程池 TLS 滞留大数组。
  - 直接用 `ReadOnlySpan<char>` 对 PDH 实例名做无分配分词/解析（`pid`/`luid`/`engtype`），移除 `Split('_')`、`Marshal.PtrToStringUni` 和逐项字符串；引擎类型映射到 interned 常量（6 个常见引擎 + 最多 32 个稀有缓存），字典/集合复用并在每拍清零。
  - 行为保持：过滤非活动 LUID、同一 PID 取最大引擎利用率、多 GPU 标签、adapter/process 显存累加、NPU 解析与缺失降级语义不变；新增 4 个解析单测（标准/十六进制 LUID/VideoDecode/畸形输入）。
- **`NativeProcessSnapshotSource`**：
  - 两遍遍历 NT 缓冲：先按与填充完全一致的边界规则计数，再分配精确 `RawProcessSample[count]`，移除 `List<RawProcessSample>(512)` 与 `ToArray()` 的双份数组。
  - 进程缓冲（256 KB 起、按需翻倍至 64 MB）、CPU 状态缓冲、频率缓冲改为源实例持有并复用，避免 `ArrayPool` 在不同线程池线程的 TLS 缓存中重复分配；`ReadImageName` 增加按 PID 的有界名称缓存（字符逐一比较，PID 复用/改名时更新，超过 4096 清空）；可见窗口 PID 集合改为源实例复用 `HashSet<uint>`（`WindowsNative.FillVisibleWindowPids`）。
  - 保持 NT 快照 P95 与失败语义；第一次调用的一次性初始化开销（约 1.9 MB）由启动后内存收缩回收。
- **`DiskMetricsSource` / `PdhUtil`**：`PdhUtil.ReadArray` 接收可复用 `byte[]` 缓冲；磁盘源缓存卷/设备拓扑 5 秒（活动磁盘出现新编号时立即刷新），采样只读 PDH 动态计数器，减少每秒 IOCTL 与临时对象。
- **`PerformanceMeters` / 探针**：新增当前线程分配计数（`UiBuildAllocatedBytes`、`TableBuildAllocatedBytes`、`TablePaintAllocatedBytes`、`RefreshAllocatedBytes`、`SamplingAllocatedBytes`），探针输出对应 MiB；不改变门禁测量口径，仅用于回归定位与“预算即代码”的可观测性。

### 2. 启动与空闲内存收缩（Desktop 组合根）

- `WinTaskApp` 在首个窗口显示后约 2 秒执行一次空闲内存收缩：`UIHost.TrimMemory(aggressive: true)`（清空文本整形缓存与可重建图片保留）随后两次 `GC.Collect(2, Aggressive, blocking: true, compacting: true)` + `WaitForPendingFinalizers`；实测一次性停顿约 13.7–13.9 ms，记录在探针 `memoryTrimMs`/`memoryTrimCount`。
- 窗口最小化或失活且 1–1.5 秒后仍处于非活动状态时，再执行同一收缩（`onlyWhenInactive` 防抖/单飞，不打断用户交互）；窗口关闭时取消计时器。
- 在 `WinTask.Desktop.csproj` 声明运行时 GC 选项 `System.GC.ConserveMemory=5`、`System.GC.RetainVM=false`，约束空闲 GC 提交与 VM 保留；不设置固定 `GCHeapHardLimit`（避免大进程表/大量硬件页面下 OOM 风险，实测硬限制只额外节省约 6–7 MB 且不可接受）。

### 3. 缓存与启动路径的小步全局收敛

- `ProcessTablePainter` 文本布局 FIFO 缓存 512 → **256**（仍覆盖约 1.3 个 25 行视口，跳转/平滑性能仍达标）；`DefaultTextEngine` 词级整形缓存 4096 → **1024**；`ProcessIconCache` 进程 2048 → **1024**、路径 256 → **128**；`WindowsProcessIconSource` 路径缓存 192 → **96**；`AppModel` 视图列双缓冲初始容量 1024 → **512**（按需增长）；NT 缓冲初始 256 KB。
- `StoragePaths.RootDirectory` 优先读 `LOCALAPPDATA` 环境变量，避免 `Environment.GetFolderPath` 加载 `shell32.dll`/`windows.storage.dll`；仅缺失时回退原 API。行为与路径结果不变。

## 实测结果（2026-12-21，同机；未暂停刷新、窗口可见/激活）

| 指标 | ADR-0011 后（0.3.0 最终） | 本轮（AwAUI 0.3.3 升级 + 优化） | 门禁 | 判定 |
|---|---|---|---|---|
| 软件路径工作集（`StartupProbe` 5 次，多轮复测） | 108.6–111.2 MB（私有 77.9–80.1） | **93.7–99.5 MB**（私有 65.2–68.1；稳定轮次 96.3–99.5） | ≤80 MB | **未达标（本机 −12 MB）** |
| 软件路径活动窗口轮询 | — | 2 s 94.2–97.8 → 5 s 95.5 → 8 s 96.5–96.8 MB（10–12 s 探针 99.4–104.6 MB，随系统负载/刷新增长） | 参考 | 约 94–105 MB |
| 默认 D3D11 活动窗口 | 138.1 MB（私有 133.7，单次） | 2 s 117.6 → 5 s 119.3 → 8 s 121.3 → 12 s 125.4 MB（私有 119.3） | ≤80 MB | **未达标（本机 −13 MB）** |
| 热启动窗口就绪（`StartupProbe` 5 次，多轮） | 平均 69.19–70.87 ms / P95 76.15–84.63 ms | **平均 73.40–85.10 ms / P95 77.75–107.5 ms** | ≤150 ms | 通过 |
| UI tick P95（`StartupProbe` 5 次，多轮） | 2.84–3.76 ms | **2.90–3.95 ms** | ≤4 ms | 通过 |
| 跳转滚动 P95（1000 行 Headless） | 10.41–12.29 ms | **11.43–12.52 ms**（最大 11.99–12.91 ms） | ≤16.7 ms | 通过 |
| 平滑滚动 P95 | 2.10–2.39 ms | **2.26–2.96 ms**（最大 2.75–4.44 ms） | ≤16.7 ms | 通过 |
| 排序 P95 | 1.02–1.24 ms | **1.08–1.25 ms**（最大 4.80–5.50 ms） | ≤100 ms | 通过 |
| GC 存活/提交（软件，活动） | 存活 12–14 MB；提交 24–31 MB | 存活 **9.4–9.5 MB**；收缩后提交约 9–13 MB | 诊断 | 改善 |
| 采样分配 / 10 s | 约 18–19 MB（GPU 源约 13 MB） | **约 3.4–3.6 MB**（GPU 源约 0.05 MB） | 诊断 | 改善约 80% |
| 空闲收缩停顿 | 无 | **约 13.7–13.9 ms**（启动后一次） | 不卡 UI | 可接受（一次性） |

- 同机对照：最小 AwAUI + `ShellStyles` AOT 窗口 80.5 MB WS；应用只比它高约 16–18 MB（WinTask.exe 镜像 + 业务数据/缓存）。输入法注入模块与私有堆估计约 30 MB+。因此 **干净基准机/VM 上复测是判定 G-01 的必要步骤**；本轮不宣称门禁通过，0.1.0 仍不发布。
- 端到端验证：构建 0 警告、格式通过、**100/100 测试**（新增 4 个 GPU 实例名解析测试）、AotSmoke、23/23 黄金截图 `--check`、`--check-english`、真实窗口截图确认收缩后列表/图标/刷新正常（19–22 个图标、UI tick 正常）。

## 影响

- 改动文件：`Windows/PdhGpuSource.cs`、`Windows/NativeProcessSnapshotSource.cs`、`Windows/WindowsNative.cs`、`Windows/DiskMetricsSource.cs`、`Windows/PdhUtil.cs`、`Desktop/Program.cs`、`Desktop/DesktopBootstrap.cs`、`Desktop/WinTask.Desktop.csproj`、`Storage/StoragePaths.cs`、`Engine/PerformanceMeters.cs`、`Engine/SamplingCoordinator.cs`、`UI/ShellPage.cs`、`UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`、`UI/AppModel.cs`、`UI/ProcessIconCache.cs`、新增 `tests/WinTask.Windows.IntegrationTests/PdhGpuSourceParserTests.cs`。
- 行为不变：GPU/磁盘/进程指标口径、过滤、N/A 语义、UI/键盘/无障碍、主题与默认渲染后端不变；`TrimMemory` 仅释放可重建缓存，不修改业务状态。
- 未改变：不修改 AwAUI 源码；无新运行时依赖；G-01 门禁阈值不变；0.1.0 仍因工作集未达标而阻塞。

## 备选与取舍

- **固定 `GCHeapHardLimit`（24–32 MB）**：实测只比 ConserveMemory/收缩多省约 2–7 MB，却给大进程表/硬件页带来 OOM 风险，未作为产品设置。
- **禁用 TSF/IME 输入集成以摆脱第三方输入法注入**：会破坏中文输入，不能接受；只能更换干净测试环境。
- **把软件渲染设为默认或进一步缩小窗口**：前者违背默认 GPU 渲染与硬件路径验证，后者不满足默认 1240×800 布局；未采用。
- **降低采样频率/关闭进程/GPU 指标**：破坏 1 s 前台节拍与功能完整性，未采用。
- **保留 `ArrayPool`/PDH 字符串解析只做微调**：无法消除线程池 TLS 滞留与每拍 1 MB 级分配，未采用。
