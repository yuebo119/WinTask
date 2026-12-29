# WinTask 架构决策记录（ADR）

用于记录影响架构、依赖、平台契约、数据格式、安全边界或发布门禁的决策。小型实现细节写入对应专项规格，不单独建 ADR。

## 命名与模板

文件名：`docs/adr/NNNN-kebab-title.md`（四位序号，按创建顺序递增）。

```markdown
# ADR-NNNN：标题

- 状态：提议 / 已接受 / 已废弃 / 被 ADR-NNNN 取代
- 日期：YYYY-MM-DD
- 关联：docs/...

## 背景
为什么需要决策，当前冲突/约束是什么。

## 决策
明确、可执行的选择。

## 影响
对架构、任务清单、测试、发布、兼容性的影响；需要同步的文档。

## 备选与取舍
考虑过的替代方案及未采用原因。
```

## 当前 ADR

| 编号 | 标题 | 状态 |
|---|---|---|
| [0001](0001-awaui-and-runtime-baseline.md) | AwAUI、.NET 与依赖基线锁定 | 已接受（AwAUI 版本由 0005 更新） |
| [0002](0002-single-exe-topology.md) | 单 `WinTask.exe` 多子模式与打包拓扑 | 已接受 |
| [0003](0003-history-retention-and-sqlite.md) | 历史保留、容量与 SQLite 契约 | 已接受 |
| [0004](0004-release-gates-and-platform.md) | 平台、性能门禁与验证基线 | 已接受 |
| [0005](0005-awaui-0.3-preview-upgrade.md) | AwAUI 升级到 0.3.0-preview.1 预览版 | 已接受（AwAUI 版本由 0007 更新） |
| [0006](0006-tunit-test-stack.md) | 测试框架迁移到 TUnit（Microsoft.Testing.Platform） | 已接受 |
| [0007](0007-awaui-0.3-preview.2-upgrade.md) | AwAUI 升级到 0.3.0-preview.2 预览版 | 已接受（AwAUI 版本由 0009 更新） |
| [0008](0008-g01-performance-gate-evaluation.md) | G-01 性能门禁评估（列式 SoA、表格热点渲染与工作集） | 已接受（2026-12-21 选择 A；发布决策由 0014 更新） |
| [0009](0009-awaui-0.3.0-stable-and-process-icons.md) | AwAUI 0.3.0 正式版升级与进程图标方案 | 已接受 |
| [0010](0010-columnar-soa-and-self-rendered-process-table.md) | 列式 SoA 快照与自绘 ProcessTable | 已实施（跳转/UI tick/热启动达标；工作集门禁由 0014 跳过） |
| [0011](0011-render-and-memory-baseline.md) | 渲染与内存基线优化（本地样式、渲染缓存预算、软件回退与按需采集） | 已接受（后续内存优化见 0013；Mica 恢复见 0015） |
| [0012](0012-awaui-0.3.3-upgrade.md) | AwAUI 0.3.3 升级（含 0.3.1/0.3.2 变更与 NuGet 传播处理） | 已接受（锁定 0.3.3） |
| [0013](0013-low-allocation-sampling-and-idle-memory-trim.md) | 低分配采样与空闲内存收缩（工作集二次优化） | 已实施（软件 96–100 MB / D3D11 118–125 MB；门禁由 0014 跳过） |
| [0014](0014-0.1.0-release-gate-adjustment.md) | 0.1.0 发布门禁调整（工作集、72 h soak 与 VM 测试） | 已接受（用户 2026-12-22 决定跳过） |
| [0015](0015-g02-g05-hardening-and-native-tray.md) | 0.1.0 收口——原生托盘悬停卡片、Win11 Mica、独立 ETW 会话与网络排序修复 | 已实施 |
| [0016](0016-window-chrome-interaction-and-splitter-fixes.md) | 窗口缩放与界面交互修复（ExtendClientArea、最大化/还原图标、性能分隔条与命令入口） | 已实施（窗口装饰部分由 0017 取代） |
| [0017](0017-pre-release-ui-fixes-borderless-window-layout-and-sort.md) | 0.1.0 发布前界面修复（无边框窗口、资源列表、响应式排版与排序冻结） | 已实施 |
| [0018](0018-unsigned-0.1.0-public-release.md) | 0.1.0 未签名正式发布（EV 签名与生产更新通道顺延） | 已接受（用户 2026-12-22 决定） |
| [0019](0019-slim-release-assets.md) | 发布资产精简（Release 顶层只保留安装包、便携 ZIP 与校验和） | 已接受（发布资产清单由 0020 更新为单文件 WinTask.exe + SHA256SUMS.txt） |
| [0020](0020-single-file-release-and-github-updates.md) | 单文件发布模型与 GitHub Releases 更新流程 | 已接受（用户 2026-12-22 决定） |
| [0021](0021-about-page-redesign-and-update-ux.md) | 关于页重设计与更新交互 | 已接受（用户 2026-12-22 决定） |
| [0022](0022-awaui-0.3.6-upgrade.md) | AwAUI 0.3.6 升级 | 已接受 |
| [0023](0023-0.2.0-management-pages-and-process-table.md) | 0.2.0 管理页面、文件占用与完整进程表 | 已接受 |
| [0024](0024-unsigned-0.2.0-release-and-soak-note.md) | 0.2.0 未签名发布与 72 h soak 记录 | 已接受（用户 2026-12-23 决定） |
| [0025](0025-0.3.0-sqlite-history-and-diagnostics.md) | 0.3.0 历史黑匣子、诊断引擎与只读接口 | 已接受（2026-12-23） |
| [0026](0026-awaui-0.3.8-upgrade.md) | AwAUI 0.3.8 升级与全局 UI 收口 | 已接受（2026-12-23） |
| [0027](0027-awaui-0.3.11-upgrade-and-performance.md) | AwAUI 0.3.11 升级、依赖更新与性能优化 | 已接受（2026-12-23） |
| [0028](0028-tab-switching-memory-optimization.md) | 标签切换与管理表内存优化 | 已接受（2026-12-23） |
| [0029](0029-single-file-sqlite-native-embedding.md) | NativeAOT 单文件内嵌 SQLite 原生库 | 已接受（2026-12-23） |
| [0030](0030-cleanup-policy-configuration.md) | 本地数据清理策略配置与后台调度 | 已接受（2026-12-23） |
| [0031](0031-startup-update-check-and-updater-hardening.md) | 启动更新检查与更新流程加固 | 已接受（2026-12-23） |
| [0032](0032-app-grouping-and-partition-strategies.md) | 应用视图分组口径与分区策略可配置 | 已接受（分组规则由 0037/0050 修订） |
| [0033](0033-data-reliability-hardening.md) | 数据可靠性加固（PDH 就绪、真实进程标志、元数据预取、过期标记与 I/O 口径） | 已接受（2026-12-23） |
| [0034](0034-friendly-process-names-and-app-icons.md) | 进程友好名称、浏览器子进程角色与连接页应用图标 | 已接受（2026-12-24） |
| [0035](0035-statusbar-only-stale-and-32bit-badge.md) | 过期提示仅保留状态栏与 32 位进程标识 | 已接受（2026-12-24） |
| [0036](0036-main-program-application-names.md) | 应用组标题以主程序应用名为准 | 已接受（2026-12-24；显示来源由 0037 扩展） |
| [0037](0037-process-tree-grouping-and-main-process-display.md) | 按进程树分组与主程序显示选择 | 已接受（树/身份规则由 0050 扩展修订） |
| [0038](0038-unsigned-0.3.0-release-and-soak-note.md) | 0.3.0 未签名发布与 7 天 soak 记录 | 已接受（用户 2026-12-24 决定） |
| [0039](0039-neutral-dark-theme-and-row-hover-cards.md) | 中性灰阶暗色主题与统一行悬停详情卡 | 已接受（2026-12-24） |
| [0040](0040-unified-management-sorting-modals-and-single-scroll-settings.md) | 管理列表统一列排序、统一模态框与单页滚动设置 | 已接受（2026-12-24） |
| [0041](0041-dark-layers-group-rows-logical-cpu-live-stats.md) | 暗色层次提亮、分组行去底色与逻辑处理器实时频率/统计 | 已接受（2026-12-24，暗色色阶由 0042 校准） |
| [0042](0042-cool-charcoal-dark-palette-and-crisp-borders.md) | 按参考截图校准暗色冷炭灰阶与清晰边界 | 已接受（2026-12-24，修订 0039/0041 暗色色阶） |
| [0043](0043-performance-page-visual-system-redesign.md) | 性能页统一视觉重构（对齐基线、去线面板、渐变主图与统计平衡） | 已接受（2026-12-24，补充 0041/0042；色阶由 0044 再平衡） |
| [0044](0044-daylight-dark-gray-rebalance.md) | 暗色自然光再平衡（提亮去蓝、漫射顶光与柔和阴影） | 已接受（2026-12-24，修订 0042/0043 暗色色阶） |
| [0045](0045-performance-v18-gpu-parity-and-remove-hardware-sheet.md) | 性能页 V18 视觉落地、GPU 页与任务管理器数据对齐、移除硬件详情 Sheet | 已接受（2026-12-25） |
| [0046](0046-history-page-async-loading-and-process-query.md) | 历史页切换卡顿：后台并行加载与 Top 进程两阶段查询 | 已接受（2026-12-26） |
| [0047](0047-process-list-default-collapse-and-section-cascade.md) | 进程列表与树视图默认折叠、分区级联折叠 | 已接受（2026-12-26） |
| [0048](0048-uwp-package-identity-and-catalog-trust.md) | UWP/打包应用窗口归属与身份聚合、Windows Catalog 文件信任校验补齐 | 已接受（包键前缀/分组优先级由 0050 修订） |
| [0049](0049-global-command-palette-search.md) | 命令面板升级为统一全局搜索中心 | 已接受（2026-12-26） |
| [0050](0050-win11-aligned-identity-and-tree-grouping.md) | 统一应用分组规则（Work Unit、包身份、受控进程树与规范化路径） | 已接受（2026-12-26；方案正文与收尾项整合至优化方案 v4.0，本 ADR 保留决策摘要与跳转） |
| [0051](0051-gpu-hardware-reserved-nominal-alignment.md) | GPU 硬件保留显存按 128 MiB 颗粒对齐到任务管理器标称容量 | 已接受（2026-12-26） |
| [0052](0052-latest-truth-sampling-and-freshness.md) | Latest-Truth 实时采样、源级新鲜度与无 barrier 发布语义 | 已接受（2026-12-26） |
| [0053](0053-bluetooth-readonly-page-and-winrt-exception.md) | 蓝牙只读性能页与 WinRT 窄例外（BT-01 B0 闸门） | 已接受（2026-12-26；可见性与电量由 0054 修订） |
| [0054](0054-bluetooth-visible-only-when-radio-on-and-connected-battery.md) | 蓝牙仅在开启时显示，已连接设备电量只读展示（PnP 设备属性） | 已接受（2026-12-27） |
| [0055](0055-network-page-wifi-fields-byte-rates-ipv6-and-device-card-availability.md) | 网络页 Wi-Fi 字段、字节速率、IPv6 单行与设备性能卡可用性显隐 | 已接受（2026-12-27） |
| [0056](0056-unified-drag-resize-constraints-and-minimums.md) | 统一拖拽缩放约束与最小尺寸收紧（`ResizeConstraints`、`ResizeInteraction`） | 已接受（2026-12-27） |
| [0057](0057-awaui-0.3.25-upgrade.md) | AwAUI 0.3.25 升级与适配（依赖锁定、无破坏性 API 适配、黄金基线与 AOT 发布） | 已接受（2026-12-27） |
| [0058](0058-minimum-window-layout-redesign.md) | 最小窗口 800×520 布局重设计（性能左栏/右侧详情保持、概览纵向滚动、两列详情瓦片） | 已接受（2026-12-27） |
| [0059](0059-hot-path-reuse-incremental-ui-and-allocation-reduction.md) | 热路径复用、增量 UI 更新与采集分配优化（分组重绑、进程表增量刷新、PDH/ETW/网络零分配热路径） | 已接受（2026-12-27） |
| [0060](0060-bitness-fallback-and-unified-badge.md) | 32 位进程识别回退（PE 头/CorFlags）与统一位数徽章（主程序分组、表/详情一致） | 已接受（2026-12-27） |
| [0061](0061-deep-audit-ownership-executor-history-contracts.md) | 全链路深审计的所有权、执行器与历史契约（快照租约/有界池/历史失败与容量清理/schema v2 网络间隔/PID 0/ETW readiness/元数据/本地化与零复制视图） | 已接受（2026-12-27） |
| [0062](0062-drawingsurface-charts-and-incremental-region-cache.md) | 性能页 DrawingSurface 图表渲染、修订失效与增量区域缓存契约（ChartPlotPainter/ChartStyleCache/LiveRegion 签名/绑定叶子） | 已接受（2026-12-27） |
| [0063](0063-software-renderer-default-and-memory-baseline.md) | 默认软件渲染后端与真实 GUI 内存基线决策（保留 `--d3d` 显式路径） | 已接受（2026-12-28） |
| [0064](0064-awaui-subpackage-and-style-governance.md) | AwAUI 子包保留理由与本地样式治理（依赖存在不等于生产全量使用） | 已接受（2026-12-28） |
| [0065](0065-unsigned-0.4.0-release-and-verification-scope.md) | 0.4.0 未签名发布与验证范围（版本定版、未验证项与总 WS 口径记录） | 已接受（用户 2026-12-29 指示准备发布；推送/tag 待单独授权） |
