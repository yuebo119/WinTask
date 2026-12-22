# WinTask 黄金截图

本目录存放由 `tests/WinTask.GoldenShots` 生成的确定性离屏截图，用于原型对齐与发布前视觉回归留档。

- 生成方式：合成 28 个进程（含中文长名称、效率模式、挂起状态、受保护进程）+ 8 逻辑处理器 / 2 NUMA 节点 / RTX 4070 SUPER / NVMe / 以太网 / 电池数据；使用 AwAUI 真实默认文本引擎（`DefaultTextEngine` + `SystemFonts`）与 `SoftwareRenderBackend` 离屏渲染，不读取本机真实进程、用户名或路径。
- 重新生成（工作区根目录）：

  ```powershell
  dotnet run --project tests/WinTask.GoldenShots -c Release -- docs/screenshots
  ```

- 自动像素比对（与基线逐像素比较，默认 0 容差；可指定 `--max-diff-pixels N` 容忍轻微抗锯齿差异）：

  ```powershell
  dotnet run --project tests/WinTask.GoldenShots -c Release -- --check docs/screenshots
  ```

  比对失败时返回非零退出码并输出差异图片名与不同像素数量；基线由 Win10 22H2（19045）本机真实 `DefaultTextEngine` 生成，跨操作系统/字体版本运行前需先在目标机器重建基线或在 CI 中固定字体环境。
- 覆盖范围：
  - 进程页（自绘 `ProcessTable`）：浅色 / 深色 / 高对比度 / 200% DPI（`processes-200pct-1240x800.png`，2480×1600）/ 960×600 / 1024×768 / 1280×800 / 1600×900 / 列表视图中文长文本 / 树形视图；
  - 详情 Sheet、硬件详情 Sheet、设置（外观 / 组件 / 关于页）、关于页（默认与发现新版本 `about-update-1240x800.png`）、关于页第三方组件许可声明弹窗、命令面板；
  - 性能页：CPU 概览 / 逻辑处理器 / NUMA 节点、内存、磁盘、网络、GPU、电池（含可拖动资源列表分隔条与统计栏分隔条：资源列表默认 252 px/188–360 px，统计栏默认 294 px/230–420 px；资源行改为迷你图在左、名称/当前值/副标题在右）；
  - 最小窗口 960×600 性能页：CPU、GPU、电池（单列堆叠、卡片按内容自适应高度、主区纵向滚动，无文字/图表重叠或裁切）。
- 说明：截图仅验证界面渲染与响应式布局；真实窗口 D3D11/GPU 路径、系统 DPI 与无障碍树仍需在目标机器复验。`--check` 已接入 29 张基线的逐像素自动比对（0 容差），重新生成后请用 `--check` 复核并人工检查视觉变化。
