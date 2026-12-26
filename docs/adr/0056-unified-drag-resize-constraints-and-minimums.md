# ADR-0056：统一拖拽缩放约束与最小尺寸收紧

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[wintask-layout-and-drag-spec.md](../wintask-layout-and-drag-spec.md)、[wintask-ui-ux-spec.md](../wintask-ui-ux-spec.md)、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §45、`src/WinTask.Domain/ResizeConstraints.cs`、`src/WinTask.UI/ResizeInteraction.cs`

## 背景

拖拽缩放最小尺寸原先分散在 `Program`、`Settings`、`WinTask.Engine`、`DetailSheetPanel`、`PerformancePage`、管理表列规格与 CSS 中：窗口 960×600、详情 Sheet 360–640 px / 40%–90%、性能侧栏 256–460 px、进程列名称 200/数据列 64–140、管理表列 56–180。其中：

- 详情 Sheet “主区至少 300 px” 仅靠 CSS `max-width:78%` 近似，861–939 px 窗口下可能把主区压到 300 px 以下；
- 分隔条（侧栏/Sheet）、进程表列宽、管理表列宽各自实现，命中/键盘/ARIA/Esc 取消行为不一致（管理表缺键盘调整、ARIA 数值与 Esc 取消；侧栏/Sheet 的 Esc 会被页面级 Escape 先截获并关闭 Sheet）；
- 最小尺寸过于保守，用户无法把窗口/面板继续缩小，也无法用统一模型推导小尺寸布局边界。

## 决策

1. **单一事实源**：在 `WinTask.Domain` 新增 `ResizeConstraints`，集中定义并夹取：
   - 主窗口：最小 **800×520**、最大 8192、默认 1240×800；`Program.ConfigureMainWindow` 与 `Settings.Normalize` 统一引用；
   - 详情 Sheet：宽 **320–640 px**（默认 448）、主区保留 **300 px**、底部抽屉高 **30%–90%**（默认 72%）；
   - 性能侧栏：宽 **220–460 px**（默认 300）、主区保留 **520 px**、分隔条 8 px；
   - 共享步进：16/48 px，高度百分比 6%/12%；
   - 帮助方法 `WindowWidthOrDefault` / `WindowHeightOrDefault` / `ClampSheetWidth` / `ClampSheetHeightPercent` / `ClampSidebarWidth` / `SheetMaxWidthFor` / `SidebarMaxWidthFor`。
   `PerformanceSettings` 常量保留并转发到 `ResizeConstraints`，避免调用方散落字面量。

2. **窗口最小 800×520 与 S 档紧凑化**：正式最小窗口降至 800×520，使用已有 `@container app (max-width: 959px / 860px / max-height: 680px)` 规则：工具栏自然换行、设置目录变顶部横条；≤860 px 性能侧栏变顶部资源条、详情 Sheet 变底部抽屉（861–959 px 仍为左栏/右侧 Sheet）。规格中 S 档由“原型降级”改为 800–959 px 正式紧凑窗口，<800 px 仅保留为原型/极端 DPI 参考。

3. **详情 Sheet 动态主区保护**：Sheet 宽度分隔条新增可用上限回调（内容宽 − 300，夹取至 [320, 640]），CSS `max-width: 78%` 改为 `calc(100% - 300px)`，两层共同保证右侧 Sheet 不挤压主区低于 300 px。

4. **统一拖拽手势与取消语义**：新增 `WinTask.UI.ResizeInteraction` 注册单一活动拖动手势（`Begin/End/TryCancelActive`）。`SplitterHandle`、`ProcessTable` 列宽拖动/表头换位、`ManagementColumnResize` 在开始拖动时登记、结束/取消/卸载时清理；`ShellPage.OnPreviewKeyDown` 的 Escape 先调用 `TryCancelActive`，取消活动拖动并阻止冒泡，不再误关详情 Sheet/菜单/对话框。`SplitterHandle` 在指针按下时聚焦手柄，`ManagementColumnResize` 同样聚焦并补齐方向键 ±16/48 px、`Home/Enter` 复位、`Esc` 取消、`aria-valuemin/max/now` 与拖动中实时 `aria-valuenow`，与进程表列宽行为对齐。

5. **列最小宽度收紧（默认宽度不变）**：
   - 进程表：名称手动最小 160、自动布局保留 200（`ProcessColumnLayout.AutoMinNameWidth`，保持 960×600 默认布局名称列宽度）；状态/CPU/GPU 52、内存/磁盘/网络 60、CPU Utility 68、电源 88、PID 44、命令行/路径 104；
   - 管理表：服务/启动/连接列最小收紧为 48–140（名称弹性下限 128–140，命令 124，描述 104），默认宽度不变。

## 影响

- 正：最小尺寸不再多处漂移；窗口/面板可继续缩小且小尺寸布局有明确契约；Esc 统一先取消活动拖动；管理表列宽具备与进程表一致的键盘/ARIA 行为；详情 Sheet 主区 300 px 由动态上限真实保证。
- 兼容：`PerformanceSettings.MinSidebarWidth/DefaultSidebarWidth/MaxSidebarWidth` 公共常量名称保留，仅数值来源改为 `ResizeConstraints`（220/300/460）；设置持久化值在加载时按新范围归一化（低于 320/30% 的 Sheet 值升至新下限，旧 256–320 侧栏值保留或按新下限收敛）。
- 布局：960×600 黄金截图中的 4 张数据页因数据列最小宽度下调产生弹性分配变化（进程表名称列自动布局仍保留 200 px）；1240×800 页面不受影响；新最小窗口 800×520 由 Headless 测试覆盖（应用、设置、进程、性能、管理页、历史页与底部 Sheet 均在视口内）。
- 同步文档：`wintask-layout-and-drag-spec.md`（v1.28）、`wintask-ui-ux-spec.md`（v1.61）、`wintask-architecture-design.md`、`docs/README.md`、`wintask-0.4.0-verification.md` §45。
- 未验证：800×520 真实无边框窗口人工拖拽观感、861–939 px 各宽度逐档截图、200% DPI/贴靠下系统最小尺寸行为；由 Headless 几何与常量契约覆盖。

## 备选与取舍

- 只改窗口最小尺寸而不统一面板/列宽：无法解决约束分散、Sheet 主区可被挤破与 Esc 冲突，未采用。
- 将 `ResizeConstraints` 放入 `WinTask.Engine`：`Settings.Normalize` 在 Domain 且需夹取 Sheet/侧栏/窗口值，放 Domain 可避免 Domain→Engine 反向依赖，未采用。
- 直接让名称列自动最小降到 160：960×600 默认布局会把名称列压窄导致更多截断，改为自动布局保留 200、仅手动拖拽可到 160，未采用纯单常量化。
- 引入手势管理器统一所有指针捕获：改动面大且现有各表已稳定，改用轻量 `ResizeInteraction` 取消登记 + 各自 pointer capture 逻辑，未采用。
