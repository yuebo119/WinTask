# ADR-0051：GPU 硬件保留显存按物理颗粒对齐到任务管理器标称容量

- 状态：已接受
- 日期：2026-12-26
- 关联：ADR-0045、`docs/wintask-metrics-spec.md` §5/§7、`src/WinTask.Windows/HardwareInfoSource.cs`、`tests/WinTask.Windows.IntegrationTests/MetricsParityTests.cs`

## 背景

ADR-0045 将 GPU 硬件保留显存定义为 `HardwareInformation.qwMemorySize − DXGI DedicatedVideoMemory`。该公式在本机 AMD Radeon 610M 上与任务管理器一致（512 MiB − 485.76 MiB = 26.2 MB），但在 RTX 5060 Laptop 8 GB 上显示 252.0 MB，而 Windows 任务管理器显示 293 MB：

- 注册表 `qwMemorySize` 与 `nvidia-smi memory.total` 均为 8,546,942,976 字节（8151 MiB）；
- DXGI `DedicatedVideoMemory`、`D3DKMT_QUERYADAPTERINFO(GETSEGMENTSIZE)`、`GETSEGMENTGROUPSIZE.LocalMemory`、段 `CommitLimit` 均为 8,282,701,824 字节（7899 MiB）；
- 任务管理器 293 MiB 对应 `8192 MiB − 7899 MiB`，其中 8 GiB 是内核 VidMm 认识的物理标称总量；
- 两者的 41 MiB 差额（8192 − 8151）是 NVIDIA 驱动申报总量之外的固件/内部保留，公开用户态接口不提供该标称总量（WMI `AdapterRAM` 在 4 GiB 处截断，D3DKMT 段查询也不返回 8 GiB）。

用户要求 WinTask 的“为硬件保留的内存”与 Windows 任务管理器保持一致。

## 决策

1. 标称物理显存 = 驱动报告的 `qwMemorySize` 向上对齐到 128 MiB 边界；标准 GDDR 显存容量均以 128 MiB 为颗粒倍数，驱动申报略小来自固件/内部保留，对齐后可还原标称容量：NVIDIA 8151 → 8192 MiB，AMD 512 → 512 MiB。
2. 硬件保留显存 = 标称物理显存 − DXGI `DedicatedVideoMemory`。RTX 5060 Laptop 输出 307,232,768 字节（293 MiB），与任务管理器 293 MB 一致；AMD 610M 仍为 26.24 MiB。
3. 驱动报告值缺失、非正数或小于 DXGI 可用显存时返回不可用（`—`），不伪造 0。专用 GPU 内存总量继续为 DXGI 专用显存 + 硬件保留显存（本机仍为 8.0 GB）。
4. 该对齐是由公开数据推导的兼容规则，不宣称为硬件实测值；`HardwareInfoSource.ComputeHardwareReservedBytes` 为纯函数并由集成测试覆盖。

## 影响与限制

- 对显存总量不是 128 MiB 整数倍的非标准设备，标称值可能上修至下一 128 MiB 边界；消费级显存配置（2/3/4/5/6/7/8/10/11/12/16/24 GB）均为 128 MiB 倍数，无此问题。
- 若未来公开 API 能直接读取内核 VidMm 标称容量，应改用该 API 并移除对齐规则。
- 仅改变 GPU 硬件保留显存的派生值，不新增依赖、线程、注册表写入或权限需求。
