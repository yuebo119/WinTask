# ADR-0058：最小窗口 800×520 布局重设计（左栏与右侧详情保持、概览纵向滚动）

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[ADR-0056](0056-unified-drag-resize-constraints-and-minimums.md)、[wintask-layout-and-drag-spec.md](../wintask-layout-and-drag-spec.md) v1.29、[wintask-ui-ux-spec.md](../wintask-ui-ux-spec.md) v1.63、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §48、`src/WinTask.UI/ShellStyles.cs`、`src/WinTask.UI/PerformancePage.cs`

## 背景

ADR-0056 将窗口最小尺寸收紧到 800×520，但继承旧版响应式规则：

1. `@container app (max-width: 860px)` 把性能页左侧资源栏改为顶部横向资源条（112 px 高、卡片固定 280×96 px、横向滚动），导致 800×520 下主区只剩约 260 px 高：CPU 主图几乎被压扁、GPU 图表与统计重叠、逻辑处理器 4×2 网格被压到不可读；
2. 同一断点把 800–860 px 的列表详情底部抽屉化（宽 100%、高 72%），头部与操作条占去大半高度、仅余约 150 px 正文，且应用级 `max-width:1079px` 将 `.wt-detail-grid` 降为单列，统计瓦片被拉成整行宽卡片，进程/服务/启动/连接详情在最小窗口严重变形。

用户要求重新设计最小缩放状态：左侧图形保持固定在左侧并上下滚动，图形尽量小但不得变形；列表详情页也不得变形。

## 决策

1. **性能页在 800–959 px 全程保持左侧资源栏**：
   - 宽度预算已成立：侧栏最小 220 + 分隔条 8 + 主区最小 520 = 748 px，加上 `.wt-perf` 内边距（32–36 px）仍小于 800 px；移除 ≤860 px 的顶部横向资源条规则（仅保留 `<800 px` 原型降级）。
   - 侧栏默认目标宽 300 px 通过 `max-width: calc(100% - 528px)` 在 800×520 夹到约 240 px（内容宽 768 px）；卡片保持左迷你图（30% 宽、最小 64 px）右文字结构，高度 `48–76 px`，名称/当前值/副标题单行省略；卡片最小总高超出侧栏时 `.wt-res-list` 只做纵向滚动（`overflow-y:auto; overflow-x:hidden`）。
   - 删除旧横向资源条的 280×96 px/横向滚动规则，避免桌面结构跳变与横向滚动条。

2. **性能概览在最小高度改为纵向滚动而不是挤压图形**：
   - `@container app (max-height: 560px)` 下 `.wt-perf-overview` 与 `.wt-gpu-overview` 成为纵向滚动容器（`overflow-y:auto; overflow-x:hidden; scrollbar-width:thin`），内部 `chart-body`/`chart-tile`/`chart-wrap`/`chart-plot` 使用 `flex: 1 0 auto` 且不压缩到最小值以下，主图绘图区/宿主保持 `min-height: 142px`。
   - 逻辑处理器：非虚拟核心网格加 `is-fit` 类并通过 CSS 变量 `--wt-core-min-h`（`rows × 72 + (rows−1) × 6` px，C# 按实际行列计算）保底，搭配 `grid-auto-rows: minmax(72px, 1fr)`；>32 核虚拟滚动区保持 `min-height: 170px`。
   - GPU：2×2 引擎卡片网格最小高 184 px、行高 ≥88 px、引擎绘图区 ≥52 px；单引擎视图最小高 142 px、绘图区 ≥86 px；专用/共享显存绘图区保持 ≥90 px；GPU 引擎三列下拉菜单在窄宽度收窄至 460 px 避免横向裁切。
   - 磁盘传输/电池放电功率子图 `min-height: 84px`，电池快速瓦片与子图不压缩；NUMA 卡片保持其宿主最小高度。
   - 统计块在 ≤860 px 宽度压缩为 `minmax(0,1fr) minmax(168px,200px)`、间距 `8px 16px` 并同步窄窗字号（数值 20/22 px、硬件 11/12 px、IPv6 9.5–10 px），数值不换行截断、不与硬件列重叠。
   - 其他常规尺寸（≥861 px 宽且 >560 px 高）不启用上述纵向滚动与最小高度覆盖，既有 960×600、1024×768、1240×800 视觉不变。

3. **列表详情在 ≥800 px 保持右侧 Sheet，并修复内部两列与紧凑高度**：
   - 将底部抽屉切换阈值由 `≤860 px` 收紧为 `≤799 px`（仅 `<800 px` 原型/降级保留，正式最小窗口 800×520 永不触发）；动画类 `wt-sheet-in-up`/`wt-sheet-out-down` 同步只用于该降级模式。
   - 800×520 的右侧 Sheet 保持默认宽 448 px，有效上限由 `ResizeConstraints.SheetMaxWidthFor(800)=500 px` 动态夹取（主区仍 ≥300 px，实测左缘 352 px）；宽度拖拽、双击复位、键盘与 `ResizeInteraction` Esc 语义不变；`DetailSheetPanel` 的宽度/高度逻辑未改，只切换 CSS 断点。
   - `.wt-sheet-panel .wt-detail-grid` 显式固定两列 `repeat(2, minmax(0, 1fr))`，覆盖应用级 `max-width:1079px` 的单列规则；进程/服务/启动/连接概况瓦片与进程资源瓦片不再被拉成整行宽。
   - `@container app (max-height: 680px)` 增加 Sheet 紧凑间距：头部 padding 12×16/10、图标 40 px（内图 32 px）、标题 15 px、副标题 11.5 px、徽章间距 4 px；操作条 padding 8×12/9、按钮高 26 px/字号 11.5 px；正文 padding 11×14/18、卡片 10×12、统计瓦片 8×10、键值行 padding 4 px/键宽 88 px；正文内部继续滚动，头部/操作条固定。

4. **契约与测试**：
   - `ResizeConstraints` 的窗口/Sheet/侧栏数值保持 ADR-0056 约定不变；仅将底部抽屉注释标明为 `<800 px` 降级用途。
   - 更新 `Window_minimum_constraints_keep_pages_usable_at_800x520`：断言 800 px 右侧 Sheet（448 px、aria-valuemax 500、主区≥300）、两列瓦片、性能左栏（约 240 px、纵向滚动、主区≥520）、概览纵向滚动且主图 ≥142 px、逻辑核卡片 ≥72 px、GPU 引擎/显存绘图区最小高度；`Detail_sheet_splitters...` 的底部抽屉用例改为 760×700 以继续覆盖 `<800 px` 降级；新增 `Minimum_window_list_details_stay_right_side_with_compact_two_column_cards` 覆盖服务/启动/连接/进程四类详情在 800×520 的右侧布局与两列卡片。
   - GoldenShots 新增 11 张 800×520 截图（CPU/内存/磁盘/网络/GPU/电池/逻辑 CPU/进程详情/服务详情/启动详情/连接详情），既有 59 张逐像素不变；总基线 70 张。

## 影响

- **正**：最小窗口下性能页保持“左资源栏 + 右主区”桌面结构，资源卡、图表、逻辑核心与 GPU 引擎均保持比例且只做纵向滚动；四类列表详情保持右侧面板、两列瓦片与紧凑可读间距，不再出现整行拉扯与正文被压没。
- **兼容**：960×600、1024×768、1240×800 全部既有黄金截图逐像素不变；800×520 以外的窗口行为不变；`<800 px` 原型降级逻辑保留且仍有 Headless 覆盖。
- **验证**（详见验证记录 §48）：Release 0 警告/0 错误；全量测试 **432/432**；格式/英文扫描/漏洞审计通过；黄金 70 张自检一致；AOT CLI/发布冒烟通过（旧预览 PID 20432 仍占用标准发布路径与单实例，GUI 未重启）。
- **未验证/限制**：未在真实 Windows 窗口人工逐项拖拽至 800×520 并查看侧栏滚动阻尼/滚动条外观；GPU 实际驱动渲染下 800×520 的引擎曲线与统计滚动位置未逐像素人工比对（由 Headless 几何/滚动容器断言与离屏软件渲染黄金截图覆盖）；200% DPI、多屏与真实滚轮/触控板纵向滚动未实机验收。

## 备选与取舍

- 保留 ≤860 px 顶部横向资源条并缩短主图：会继续把画面压成无法阅读的窄条且与“左栏固定左侧”矛盾，未采用。
- 在 800 px 下把主图整体缩小（如 80–100 px 高）以强行装入统计：5 级纵轴标签与曲线重叠、GPU 引擎图不可读，且用户明确要求不变形；改为保持 142 px 最小绘图区并纵向滚动，未采用硬塞。
- 将 Sheet 保持在底部抽屉仅收紧间距：800 px 宽底部抽屉正文高度仍然不足且瓦片仍会被拉宽，未采用；改为正式窗口全程右侧 Sheet。
- 保留 `.wt-detail-grid` 在 ≤1079 px 单列：右侧 Sheet 448 px 内单列会拉长内容并造成大量滚动，改为 Sheet 内固定两列（其余性能详情仍按应用宽度单列）。
