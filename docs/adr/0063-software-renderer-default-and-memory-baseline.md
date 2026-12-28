# ADR-0063：默认软件渲染后端与真实 GUI 内存基线决策

- 状态：已接受（2026-12-28）
- 日期：2026-12-28
- 关联：[wintask-gui-memory-optimization-plan.md](../wintask-gui-memory-optimization-plan.md)、[wintask-gui-memory-verification-2026-12-28.md](../wintask-gui-memory-verification-2026-12-28.md)、ADR-0011、ADR-0057、ADR-0062

## 背景

真实 GUI 探针（NativeAOT 原生进程、隔离 `%LOCALAPPDATA%`、60 s 稳态、同机同场景）测得：

| 场景（60 s，真实历史库副本） | 工作集 WS | 私有提交 | 线程 | 句柄 |
|---|---:|---:|---:|---:|
| D3D11，不访问页面 | 171.1 MB | 152.5 MB | 64 | 1243 |
| D3D11，`--probe-tour=basic` | 210.0 MB | 204.0 MB | 66 | 1337 |
| 软件渲染，不访问页面 | 143.2 MB | 97.5 MB | 42 | 1037 |
| 软件渲染，`--probe-tour=basic` | 158.5 MB | 108.6 MB | 46 | 1126 |

D3D11 相对单线程软件光栅在稳态多约 28 MB 工作集、55–95 MB 私有提交、18–20 个线程；空历史库与真实库副本在未访问历史页时的差值仅 0–3 MB，说明库文件大小不能直接当作常驻内存。UI-06 性能页合成基准（600 进程、300 点、32 核）确认软件渲染下 CPU 概览约 3.5 ms/308 KB、核心页约 8.0 ms/845 KB，仍与 ADR-0062 同量级。

## 决策

1. **默认使用单线程软件渲染后端**（`SoftwareRenderBackend { RasterThreads = 1 }`），显式 `--software` 或 `AWAUI_RENDERER=software` 保持兼容。
2. **保留真实 D3D11 路径**：显式 `--d3d` 或 `AWAUI_RENDERER=d3d|d3d11|gpu|hardware` 使用 AwAUI 硬件渲染后端，继续作为实机验证路径，不删除、不改 AwAUI 源码。
3. 渲染缓存预算保持不变（Glyph 2 MB、RasterImage 4 MB、GPU Resource 16 MB、GPU Image 8 MB、GPU Layer 8 MB）；后端选择不改变进程表、性能图表和 History 页的功能语义。
4. 本决策是默认值选择，不伪造工作集、不调用 `EmptyWorkingSet`；回滚条件：若真实 D3D11/高 DPI/多显示器验证发现软件渲染出现不可接受的帧耗时、CPU 或视觉差异，可通过环境变量/开关恢复 D3D11 默认并重新评估。
5. **软件路径按帧请求原生重绘**（2026-12-28 补充，修订前一版快照同步重绘方案）：软件后端在 `UIRoot.FrameRequested` 时由组合根调用 `WindowsWindowRedraw.Request`，对主窗口内部 8×8 像素区域执行异步 `InvalidateRect`（仅软件渲染、窗口可见且非最小化时），由消息循环合并 `WM_PAINT`；解决 1×1 哨兵区域不触发及时重绘导致的交互帧延迟与每秒同步整窗重绘阻塞。D3D11 路径不执行该请求。详见验证记录 §5.4。

## 影响

- 真实 GUI 稳态与页面巡检峰值显著下降，线程与句柄减少；D3D11 的 GPU 加速体验成为可选路径。
- 实机验收必须同时覆盖软件默认路径与 `--d3d` 路径；当前未执行真实 Win11、真实 D3D11 窗口帧率、150%/200% DPI 与远程/虚拟机矩阵，已在验证记录列为未验证项。
- 组合根注释、CLI 帮助（`--software|--d3d`）与验证记录同步更新。

## 备选与取舍

- **继续默认 D3D11**：内存收益消失，不符合真实 GUI 内存治理目标；未采用，但保留为显式路径。
- **按环境自适应（远程/虚拟机自动切换或运行时回退）**：需要可靠探测与双路径帧率证据，当前无实机数据支撑，增加行为不确定性；暂未采用。
- **默认删除 D3D11**：违反保留真实 D3D11 验证路径的约束；拒绝。
