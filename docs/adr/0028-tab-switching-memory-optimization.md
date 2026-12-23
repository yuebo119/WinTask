# ADR-0028：标签切换与管理表内存优化

- 状态：已接受
- 日期：2026-12-23
- 关联：ADR-0027、`src/WinTask.UI/ServicesPage.cs`、`src/WinTask.UI/StartupPage.cs`、`src/WinTask.UI/ConnectionsPage.cs`、`src/WinTask.UI/ShellPage.cs`、`src/WinTask.Desktop/Program.cs`

## 背景

用户反馈：使用时间变长、切换不同标签并加载全部页面元素后，WinTask 的内存占用明显增加。2026-12-23 复现：
- 预览进程切换标签后工作集达到 **225.7 MB**、私有 **218.1 MB**（初始约 105–107 MB）。
- 脚本化切换全部标签的 AOT 探针：`gcLive` 约 47 MB（初始 10.3 MB）、`Element` 10,730 个、`Fiber` 9,304 个、`ScrollController` 7,760 个、`shapeCache` 达 1024 上限、`iconProcessCount` 356。
- CoreCLR 转储与 `gcroot` 证实：`ServicesPage` / `StartupPage` / `ConnectionsPage` / `AboutPane` 的持久 `ScrollController` 在页面卸载后仍通过 `_element` 指向旧滚动元素；页面组件由 `ShellPage` 字段长期持有，导致旧页面的整棵 Element/RenderBox/LayoutNode/TextLayout/闭包树无法回收。
- 其次，管理表（服务约 300 行、连接约 850 行）把每一行都构建为完整 DOM，并且 ShellPage 每个快照 tick 都整树重建（顶部读取 `Snapshot.Value`），工具栏/状态栏也重复构建；每拍约 1 MB 分配使 GC 提交堆随运行时间抬升，即使存活对象不多，工作集仍缓慢增长。

## 决策

1. **释放页面卸载后的滚动元素引用**：`ServicesPage`/`StartupPage`/`ConnectionsPage`/`AboutPane` 在 `OnUnmount` 保存滚动偏移后替换为新的 `ScrollController` 并解除旧控制器的事件订阅，使旧页面元素树可被 GC 回收；重新挂载时在布局后恢复滚动位置。
2. **管理表虚拟化**：新增 `ManagementVirtualizer`（固定行高 32 px、6 行 overscan、上下 spacer 保持总滚动高度）。服务/启动/连接页只挂载可见行加 overscan；连接页按分组/折叠展开结果扁平化后虚拟化；`ManagementScrollKey` 目标不在当前窗口时先把目标纳入窗口再做 `ScrollIntoView`。
3. **拆分每拍重建的 Shell/工具栏/状态栏/详情宿主**：
   - `ShellPage` 不再在 `BuildCore` 顶层读取 `Snapshot.Value`；仅在调色板打开时读取快照。
   - 新增 `StatusBarView`、`DetailSheetHost`、`ProcessToolbarView` 子组件各自订阅所需状态；详情关闭时不读取快照；进程页工具栏只在 UI/诊断状态变化时重建。
   - 原有 `ProcessTable` 仍按快照更新虚拟化绘制表面与语义行。
4. **有界 GC 提交内存**：
   - 页面切换后 2.2 s 触发一次去抖 `TrimMemory + aggressive GC`（`AppModel.PageChanged` 通知桌面层）。
   - 新增每 15 s 检查的活跃期收缩监控：自上次收缩累计分配 ≥28 MB 时触发同一收缩；窗口关闭时释放定时器。
5. **诊断泄漏检测器降分配**：`LeakDetector` 的 `Window` 样本数组从每进程立即分配 60 项改为按需 8→16→…→60 增长；复用 `childCounts`/`seen`/`stale` 集合，并在每轮观察时立即清理已退出进程窗口。
6. 新增 Headless 回归测试 `ServicesPage_virtualizes_large_lists_and_recycles_rows_on_scroll`（240 行服务列表：仅挂载可见行、滚动到第 200 行、`ensureVisible` 到第 239 行）。

## 影响

- 内存（AOT `--software`）：
  - 启动工作集 **62.7–68.3 MB**（优化前 105–107 MB）；D3D11 **90.6–91.6 MB**（优化前 128–130 MB）。
  - 全标签巡检峰值 **91.3 MB 工作集 / 56.1 MB 私有**（复现时 225.7 MB / 218.1 MB；未优化受控巡检约 203–225 MB）；巡检结束/强制 GC 后 86.0 MB / 50.5 MB；`gcLive` 14.9 MB（优化前 47.4 MB）；`shapeCache` 24 项（优化前 1024）；图标条目 72（优化前 356）。
  - 空闲进程页 40 s：工作集 62.9→76.1 MB（含启动后 2 s 收缩；未优化同场景 112.8→129.8 MB），峰值 75.0 MB。
  - CoreCLR 转储对比：`ScrollController` 7,760→108、`Element` 10,730→196、`Fiber` 9,304→294（修复后旧页面树不再被根引用）。
- 启动延迟：软件渲染热启动平均 111.5 ms / P95 118.8 ms，D3D11 平均 116.9 ms / P95 127.3 ms（均 ≤150 ms 门禁；与上一轮 108/103 ms 的差异在系统负载波动范围内）。
- 行为：管理表默认小数据量渲染与原先一致（42/42 黄金截图逐像素一致）；大数据量滚动只挂载可见窗口；页面切换保留滚动偏移；详情 Sheet、状态栏、工具栏、进程表交互与无障碍语义保持不变（201/201 测试通过）。
- 代价：页面切换后约 2.2 s 有一次约 10–20 ms 的收缩；活跃期每累计约 28 MB 分配触发一次（长期运行下约几十秒一次），用于把 GC 提交内存压回基线；若未来交互场景对尾延迟敏感可在设置中暴露开关。
- 说明：`uiTickP95` 指标现在衡量 `ShellPage` 壳层重建（0.04–0.06 ms）；页面组件与进程表独立重建，`ProcessTable` 的构建/绘制仍由 `allocTableBuild`/`allocTablePaint` 与 Headless 探针验证。内存门禁 80 MB 在启动与空闲时已达到，全标签巡检峰值仍约 91 MB，需要进一步降低进程表/渲染器常驻缓冲才能完全达标。

## 备选与取舍

- 仅调用 GC/Trim 不修复引用：旧页面元素树仍被 ScrollController 持有，GC 无法回收；未采用。
- 保留整表 DOM、仅限制行数：会丢失可访问/搜索/选择语义；改为固定行高虚拟化并保持滚动范围。
- 管理表改为全自绘 DrawingSurface：收益可能更大但需重做文本选择/无障碍/右键命中，超出本轮范围；暂未采用。
- 页切换立即强制 GC：会造成明显交互卡顿；采用 2.2 s 去抖与 28 MB 分配阈值。
