# WinTask 测试与性能验证计划

**分层测试、性能门禁、基准方法与验收证据**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.3（2026-12-24，同步 0.3.0 最终验证：237 项测试、42 张黄金截图、AOT 27,035,136 字节、性能/启动探针、15.3 s soak 与已知未达标项） |
| 产品 | WinTask（开发期统一名称；对外公开品牌待商业化前再评估） |
| 适用范围 | 0.1.0 首发门禁；0.2.0/0.3.0 回归与增量门禁 |
| 关联文档 | `docs/wintask-architecture-design.md`、`docs/wintask-task-list.md`、`docs/wintask-metrics-spec.md`、`docs/wintask-security-ipc-design.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-context-menu-spec.md`、`docs/wintask-layout-and-drag-spec.md` |
| 原则 | 用当前源码和产物验证；缺数据/未执行不算通过；性能先证明行为等价再同条件实测；禁止靠删测试/弱化断言通过 |

---

## 0. 结论与范围

- 测试对象：`WinTask.Domain`、`WinTask.Engine`、`WinTask.Windows`、`WinTask.Storage`（0.3.0）、`WinTask.UI`、`WinTask.Desktop`（含 `--elevated-helper`/`--launcher`/`--cli`/`--updater` 子模式）。
- 验证目标：功能正确、口径一致、UI 不阻塞、AOT/裁剪干净、无默认提权/遥测、性能不回退、异常可解释。
- 版本范围：0.1.0 全量；0.2.0/0.3.0 复用本计划并追加增量门禁；0.4.0+ 另行补充。

---

## 1. 环境与硬件

### 1.1 物理性能基准机（性能门禁专用）

| 机器 | 规格 | 用途 | 门禁 |
|---|---|---|---|
| PT-Win10 | Windows 10 22H2 x64（19045），4 核 8 GB，集显，60 Hz，SSD | Win10 性能基线 | G-01 全部指标在 PT-Win10 执行；P95 达标 |
| PT-Win11 | Windows 11 最新正式版 x64（发布前固定 Build），8 核 16 GB，高刷，独立显卡，SSD | Win11 主力性能基线 | G-01 全部指标；P95 达标；Mica/GPU 页/高刷附加验证 |

- 固定配置：电源计划“高性能”（有机型）、固定分辨率、关闭屏幕休眠（性能测试期间）、驱动版本与系统补丁固定并记录。
- 背景负载规范：系统更新/杀毒/后台应用必须关闭或固定；测量前运行 5 分钟稳定化负载。
- 噪声控制：连续多次采样，取 P95；同机回归用基线 JSON，不跨机比较。

### 1.2 VM / 兼容性矩阵

| 虚拟机/VM | 用途 | 覆盖 |
|---|---|---|
| VM-Win10 | Windows 10 22H2 x64（19045）冒烟 | 启动、页面、核心动作、签名、UAC 流程 |
| VM-Win10-LTSC | Windows 10 LTSC 2021 x64 冒烟（.NET 11 官方支持验证） | 启动、页面、核心动作 |
| VM-Win11-24H2 | Windows 11 24H2 x64 冒烟 | 启动、页面、核心动作 |
| VM-Win11-25H2 | Windows 11 25H2 x64 冒烟 | 启动、页面、核心动作 |
| VM-Win11-Latest | Windows 11 发布时最新正式版 x64（发布前固定 Build）冒烟 | 启动、页面、核心动作 |
| 软件渲染/高 DPI 用例 | Win10/Win11 VM 关闭 GPU，200% DPI | 渲染回退、DPI 错位检查 |

- VM 不承担性能门禁（虚拟化噪声不可靠）。
- 功能/兼容矩阵用于 G-06；ARM64 不在 0.1.0 验证范围，后置。

### 1.3 CI 平台与 runner

- GitHub Actions；托管 runner（ubuntu/windows）跑：格式、SDK 分析器、单测、构建、`dotnet list package --vulnerable`、AOT/trim 分析。
- 自托管 Windows runner（连接 PT-Win10/PT-Win11 或本机）跑：Windows 集成、UI Headless、黄金截图、性能基准、AOT 冒烟、soak。
- 云端无物理机时，性能门禁在自托管 runner 上执行，`main` 分支保护要求 PR 必须通过可自动化门禁。

---

## 2. 测试分层与工具

| 层 | 内容 | 工具 | 通过判据 |
|---|---|---|---|
| 领域单元 | `ProcessKey`、`Snapshot`、`MetricValue`/`MetricStatus`、口径换算、排序、分组/树索引、权限判定、错误码、设置迁移、列宽/列顺序/拖拽计算、友好名称/角色解析 | TUnit 1.95.10（Microsoft.Testing.Platform，版本在 `Directory.Packages.props` 锁定） | 全绿；覆盖率达标（见 7） |
| 引擎测试 | 采样调度、节拍、超时/降级、有界队列、租约引用计数、快照发布、命令策略、诊断规则、历史存储/聚合/导出、规则/泄漏/启动影响、更新验签/回滚 | TUnit + `TimeProvider` + 端口替身 + 故障注入 | 全绿；不依赖真实系统调用 |
| UI Headless | `ProcessTable` 虚拟化/选择/排序/全列配置/列宽拖动/列换位/表头纯合成拖拽、页面切换、命令面板、应用菜单/经典菜单、右键菜单矩阵、对话框/Sheet、13 分类设置、历史页/回放、诊断横幅/Toast/提醒中心、快捷键、UIA 语义、960–1440 响应式布局、黄金截图 | AwAUI.Headless；`RunFrame()`；`BuildCount` 断言；PNG diff | 全绿；截图差 ≤阈值 |
| Windows 集成 | NT 快照、PDH、D3DKMT、ETW、IP Helper、SMBIOS、NVMe/ATA SMART、电池 IOCTL、SCM、Restart Manager、WCT、IFEO、UAC、托盘/热键/单实例、本地化友好名称/服务主机名、32 位进程识别 | 一次性 VM/物理机脚本 + UIA/IME 检查 | 快照与 `Get-Counter`/任务管理器容差内；动作正确；不可得字段 `—` |
| 原型设计验证（非产品测试） | `prototype/` 的 HTML/CDP 回归（55/55、18/18、27/27、18/18、14/14、38/38 项；脚本见本地 `wt-cdp*.mjs`/`wt-reg.mjs`）仅验证设计原型交互；正式实现需在 Headless 中复现同等关键路径 | 无头浏览器 + CDP（本地评审用） | 设计变更后复跑；不得替代产品 Headless/黄金截图 |
| 性能 | 冷启动、切页、1000 行滚动、排序、选中、结束反馈、UI tick、空闲 CPU/内存、单文件体积 | 自研性能探针 + 窗口探针 + 性能诊断工具 | P95 达 G-01（见 5） |
| AOT 冒烟 | `dotnet publish -c Release -r win-x64 -p:PublishAot=true`；干净 VM 启动/页面/动作 | CI + VM 冒烟 | trim/AOT 警告清零；干净机器启动通过 |
| 稳定性 | 7 天 soak（0.3.0 目标）/72 h（0.2.0 历史）、句柄/内存增长、历史长写、休眠/唤醒、RDP/软件渲染 | 自动化脚本 + 日志 + 性能诊断工具 | 无泄漏/崩溃；指标稳定 |
| 无障碍 | Narrator/NVDA、键盘全路径、高对比、文本缩放 | UIA 自动化 + 手测 | 关键路径可读；键盘可达 |
| 分发/替换 | 单文件分发/更新器替换与回滚、IFEO 启用/恢复/回退、AV 提示 | VM 冒烟脚本 | 可恢复；不删 taskmgr.exe；失败保留旧版 |

**测试数据**

- 合成 1000 进程 / 10000 线程夹具：确定性种子生成；稳定 `ProcessKey`；固定行数据；含多点进程树（验证真实树视图/孤儿归组/分组选择）。
- 真实系统对照夹具：同一时刻 `Get-Counter`/Resource Monitor/任务管理器快照 JSON；比较脚本固定记录窗口与 PID 复用；硬件信息夹具覆盖 NVMe/ATA/虚拟盘、无电池/台式机、无独显/核显、无 NPU、权限不足。
- 故障注入：超时、缺数据、权限拒绝、租约泄漏、队列满、磁盘写失败、ETW 关闭、SMART IOCTL 失败、热键冲突、设置损坏。
- 窗口/响应式夹具：1600×1000、1280×820、1024×720、960×600、860×640、720×600；与 `docs/wintask-layout-and-drag-spec.md` 对应对照。

---

## 3. 黄金截图

- 场景：进程页浅/深/高对比/长文本/树/列表/按内存排序、性能页概览/详情（V18 布局：CPU 总体/逻辑处理器/NUMA、内存、磁盘含 SMART、网络、GPU 0+1 含引擎菜单与暗色、电池、图表悬停；无硬件详情 Sheet）、详情 Sheet（右侧/底部）、右键菜单、命令面板、应用菜单/经典菜单、设置 13 分类、服务/启动/连接/历史/规则/清理/更新/关于/法律文档/更新提醒、空/错误/权限不足状态、200% DPI、960/1024/1280/1600 宽度与紧凑高度；0.4.0 当前共 54 张。
- 基线：小范围 PNG 入库（`tests/WinTask.UI.HeadlessTests/golden/*.png`）；像素容差：默认 0.1% 彩色差异 + 固定行位置；高 DPI/字体差异按场景设置容差。
- 更新流程：视觉变更先跑 `--verify-no-changes`，确认是预期变化后人工审阅并更新基线；禁止用“永远更新基线”方式绕过回归。
- 截图/日志可能含隐私数据，只在本机/CI 产物中，不上传外部。
- 原型截图（`prototype/screenshots/`，仅本地保留、不入库）是设计评审参考，不是产品黄金图；产品基线由 `tests/WinTask.GoldenShots` 生成到 `docs/screenshots/` 并接入 `--check`。

---

## 4. 性能预算（G-01）与测量定义

| 指标 | 0.1.0 目标 | 测量定义 | 门禁 |
|---|---|---|---|
| 冷启动到首帧 | ≤400 ms | 进程创建（ETW）→ 主窗口首帧（窗口探针）；NativeAOT 单文件 | P95 ≤400 ms |
| 热启动/二次启动 | ≤150 ms | 单实例唤醒已有窗口到可操作 | P95 ≤150 ms |
| 页面切换 | ≤50 ms | 点击标签到新页首帧 | P95 ≤50 ms |
| 1000 行滚动 | 60 fps（P95 ≤16.7 ms） | 窗口探针帧时间；合成 1000 行 | P95 ≤16.7 ms |
| 排序 | ≤100 ms | 单次排序耗时（含索引重建） | P95 ≤100 ms |
| 选中/键盘移动 | ≤16 ms | 选中/方向键到 UI 反馈 | P95 ≤16 ms |
| 结束进程反馈 | ≤100 ms | 点击到 UI 反馈（真正终止异步确认） | P95 ≤100 ms |
| UI tick | ≤4 ms | 界面线程每拍耗时 | P95 ≤4 ms |
| 空闲 CPU | ≤0.2% 单核（1 s 采样） | 自监控 + 外部计时（1 s 窗口） | 0.1.0 平均 ≤0.2% 单核；P95 允许 0.3% 噪声 |
| 空闲工作集 | ≤80 MB（目标 60 MB） | `GetProcessMemoryInfo` + 窗口探针交叉核对 | P95 ≤80 MB |
| 单文件体积 | ≤40 MB（冲刺；可接受 50–60 MB） | 发布产物大小 | ≤60 MB；冲刺目标 ≤40 MB |
| 快照采集 | 600 进程 ≤10 ms | NT 快照单次耗时 | P95 ≤10 ms |
| 图表渲染 | 60 fps | 性能页大图 1 s 更新 | P95 ≤16.7 ms |

**测量规范**

- 每项：预热 1 次 + 正式 5 次，取 P95；同机同配置。
- 绝对阈值 + 同机基线回归：相对基线回退 >10% 判失败。
- 基线 JSON 按基准机型号/构建号入库（`tests/WinTask.Performance/baselines/*.json`）；发布时记录候选构建与原始数据。
- 冷启动时间用 ETW 进程创建→窗口事件，不用计时器估算；内存用 `GetProcessMemoryInfo` + 窗口探针交叉核对；CPU 用窗口探针。0.1.0 实现采用 `scripts/measure-cold-start.ps1`：管理员以 `NtSetSystemInformation(SystemMemoryListInformation)` 执行 `FlushModifiedList + PurgeStandbyList`、等待 2.5 s 稳定，再通过 `explorer.exe`+`wscript` 以中完整性（标准用户）启动 `WinTask.StartupProbe`（1 次预热 + 5 次正式取 P95）；原始数据存 `artifacts/cold-start/`（示例结果：软件 P95 118.06 ms、默认 D3D11 P95 125.86 ms）。该口径为“文件缓存冷、OS 工作集保留”的模拟冷启动，不等同于干净基准机重启后的测量。
- 性能测量脚本固定：采样窗口、负载、冷/热定义、排序/选择操作序列；脚本与原始数据随版本归档。
- **0.1.0 门禁调整（ADR-0014，用户 2026-12-22 决定）**：空闲工作集 ≤80 MB 与 72 h soak 在 0.1.0 跳过（测量/记录保留，工作集实测约 95.6–95.9 MB）；VM 测试不做；其余阈值与测试断言不变。
- **0.3.0 最终验证（2026-12-24）**：分项目 **237/237** 测试通过（Domain 20、Engine 96、Windows 集成 44、UI Headless 77；`--solution --max-parallel-test-modules 1` 需注意既有自转储测试偶发挂起/失败，CI 已改为转储派生进程与窗口测试串行）；Release 构建 0 警告/0 错误、`dotnet format --verify-no-changes`、`--check-english`（2,145 条）与漏洞审计通过；**42/42** 界面基线截图逐像素一致；NativeAOT `WinTask.exe` **27,035,136 字节**（候选 SHA-256 `7cba8567…`；正式 Release 资产 `a9c88180…`）、SBOM 44 组件；性能探针（1000 行/30 次）排序平均 0.77 ms / P95 1.254 ms、平滑 P95 2.184 ms、跳转 P95 12.467 ms、实例化 24/25 行；启动探针（5 次软件）首轮 172.4 ms、后 4 次平均 130.3 ms / P95 146.9 ms、UI tick P95 0.04–0.07 ms、工作集 114.2–119.9 MB / 私有 73.2–76.1 MB；`scripts/soak.ps1` 15.3 s 冒烟（工作集 77.4→81.0 MB、私有 78.5→80.3 MB、句柄 658→716）；完整 7 天 soak 未执行，VM 矩阵按 ADR-0014 不做；**空闲工作集 ≤80 MB 门禁未达标**（列为后续优化项）。

---

## 5. 性能基准工具与 harness

| 工具 | 用途 | 约束 |
|---|---|---|
| 自研性能探针 | 快照、排序、租约、队列、口径换算等纯逻辑热路径 | 不测 UI；发布前后同配置 |
| 窗口探针 | UI 帧时间、冷启动首帧、页面切换、滚动、选中 | 物理基准机；P95 |
| 性能诊断工具 | CPU/内存/GC/句柄交叉核对 | 只本地分析，不上传 |
| `GetProcessMemoryInfo` / ETW | 工作集、进程创建时间戳 | 与窗口探针交叉核对 |
| AwAUI.Headless | UI 逻辑性能断言（BuildCount/滚动模型） | 作为快速门禁，性能最终在物理机确认 |
| 合成数据生成器 | 1000 行/10000 线程/长文本/中文/N/A 混合 | 确定性种子 |

---

## 6. 稳定性、soak 与长时运行

- **7 天 soak（0.3.0 目标）/72 h（0.2.0 历史）**：在物理基准机/VM 上运行，固定负载（后台进程 + 每 10 分钟执行动作：结束、排序、筛选、查看 GPU、打开详情、历史写入）。
- 观测：句柄数、私有内存、工作集、GC 分配、采样延迟、队列深度、租约计数、日志大小。
- 判据：无崩溃/挂死；句柄与内存增长不随时间单调上升；采样延迟保持预算；日志滚动/脱敏正确。
- 频率：0.1.0 按 ADR-0014 **不做**；nightly 跑缩短 soak（≥4 h）+ 关键指标；0.3.0 发布前应完成 7 天 soak，但实际仅完成 15.3 s 冒烟（ADR-0038 记录为未验证项）。
- 脚本：`scripts/soak.ps1`（支持 `-Hours`、`-DurationSeconds` 冒烟、`-IntervalSeconds`、`-ExePath`、`-OutDir`），输出 CSV 与摘要；0.2.0 完成 6.4 s 冒烟、0.3.0 完成 15.3 s 冒烟，全量 soak 留待发布候选机执行。

---

## 7. 质量门禁与覆盖率

### 7.1 CI 门禁（每个 PR / `main`）

| 门禁 | 命令/工具 | 必须 |
|---|---|---|
| 格式化 | `dotnet format WinTask.slnx --verify-no-changes`；`awaui format --check .`（CLI 已安装时作为便利门禁，不阻塞无 CLI 构建） | 是 |
| 静态分析 | SDK 分析器 warnings-as-errors；架构测试（依赖方向、UI 禁 P/Invoke、禁未登记 `DllImport`/反射/dynamic） | 是 |
| 单元测试 | `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore`（TUnit + Microsoft.Testing.Platform；Domain/Engine/ViewLogic；后续按 `[Property]` 分类后用 `--treenode-filter`） | 是 |
| UI Headless | `dotnet test --project tests/WinTask.UI.HeadlessTests -c Release --no-build --no-restore`（TUnit；含黄金截图 diff） | 是 |
| AOT 分析 | `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true` + trim/AOT 警告清零；干净 VM 冒烟 | 是 |
| 依赖审计 | `dotnet list WinTask.slnx package --vulnerable --include-transitive`；许可清单/`THIRD-PARTY-NOTICES`；SBOM | 是 |
| 集成/性能 | 自托管 Windows runner：VM 冒烟 + 性能门禁（PR 或 nightly；具体 workflow 在 0.1-000 建立） | 是 |
| 覆盖率 | Domain/Engine/ViewLogic 行覆盖 ≥80%；UI 不设硬覆盖率 | 是 |

### 7.2 覆盖率规则

- 统计口径：行覆盖；分支覆盖作为参考（Domain/Engine 优先）。
- 目标：`WinTask.Domain` ≥80%、`WinTask.Engine` ≥80%、`WinTask.UI` ViewLogic ≥80%；UI 组件通过 Headless 关键路径与黄金截图替代硬覆盖率。
- 禁止用删测试、放宽断言、跳过测试（TUnit `Skip`）或压制警告取得通过；新增逻辑必须有测试或明确理由（ADR 登记）。

---

## 8. 兼容性与无障碍验证

| 项 | 验证 |
|---|---|
| 平台 | Win10 22H2 x64（19045）、Win10 LTSC 2021（.NET 11 官方支持验证）、Win11 24H2/25H2 + 发布时最新正式版（VM，发布前固定 Build）；x64（ARM64 后续） |
| DPI | 100%/125%/150%/200%；多屏；不出现错位/模糊 |
| 渲染回退 | 软件渲染/RDP/虚拟机 GPU 不可用时功能完整、无卡顿 |
| IME | 微软拼音/搜狗/微信输入法在搜索框、命令面板（0.1.0）、设置输入与运行新任务对话框输入/候选正常 |
| 窗口/拖拽 | 1600/1280/1024/960/860/720 宽度与 600 高度；列宽/列换位/Sheet/侧栏拖动；取消/复位/键盘/aria；无页面级横向溢出 |
| 无障碍 | Narrator + NVDA 关键路径；键盘全路径；高对比；reduced motion；200% 文本缩放 |
| 语言 | zh-CN/en-US 切换；数字/单位/日期区域格式 |
| 权限 | 标准用户、管理员、UAC 取消、低完整性进程、UAC Helper 白名单拒绝 |

---

## 9. 安全相关验证（与安全文档对齐）

- UAC Helper：调用者伪造、白名单外命令、超时/大消息、确认 nonce 绑定、保护名单/PPL/冻结/树成员二次校验、破坏性操作不自动重试、审计日志脱敏。
- 进程动作/窗口动作：`ProcessKey` TOCTOU、Realtime 确认、打开位置路径校验、运行新任务无 shell 注入/不自动提权、切换到窗口 PID/句柄校验。
- IFEO：启用/恢复/卸载/安全模式回退/第三方 Debugger 冲突拒绝；不删 `taskmgr.exe`。
- 设置/本地数据：settings/列配置 ACL/原子写/迁移/损坏回退；日志/诊断包脱敏；`.wtrace` ZIP 路径穿越/解压上限/恶意 SQLite 拒绝。
- 托盘/热键/单实例：仅 HKCU 启动项、热键冲突降级、二次启动只唤醒已有窗口。
- 命令入口一致性：右键/命令面板/应用菜单/经典菜单/快捷键走同一策略/确认/保护校验。
- 更新：清单签名/哈希/Authenticode 篡改与缺失拒绝；keyId/轮换/吊销；降级拒绝；旧版本保留与回滚；手动触发且离线安全。
- 日志：不记录命令行/用户名/URL 参数/路径；崩溃转储本地预览后手动发送。
- 零遥测：网络抓包（或系统监控）确认默认不发起外部连接；更新仅手动。
- 文件占用/服务/启动/连接（0.2.0）：提权 Helper 命令白名单、参数 schema/长度、断开仅 IPv4 TCP、IPv6/UDP 拒绝、服务/启动删除二次确认。
- 历史/WCT/转储/CLI/MCP（0.3.0）：`.wtrace` 脱敏选项、WCT/转储超时与部分结果、UAC 虚拟化回滚、CLI/MCP 字段白名单与只读边界。

---

## 10. 验收证据与发布流程

- 每个发布候选归档：构建号、Git commit、依赖清单/SBOM、SHA-256 校验和与可选 EV Authenticode 签名摘要、性能原始数据、黄金截图、soak 报告、VM 冒烟记录、安全验证记录。
- 发布前 checklist：G-01～G-08 全通过；各版本 P0 验收通过；P1 未通过需记录原因和计划；1.0.0 必须用户人工确认。
- 发布前同步 README（中英文）顶部徽章版本号与 `assets/branding/wintask-badge.svg` 显示版本：shields.io `release-<version>`、WinTask 徽章 `alt="WinTask <version>"` 与 SVG 文本必须与发布版本一致（`release.yml` 会校验，不一致则拒绝发布）。
- 版本规则：0.1.0 首发；0.2.0/0.3.0/0.4.0 逐项叠加；`0.x.y` 只修缺陷/安全/小体验；1.0.0 需人工确认。
- 验收场景库（SC-01～SC-12）见 `docs/wintask-task-list.md`，每个版本回归。

---

## 11. 0.2.0 / 0.3.0 增量门禁

- 0.2.0：新增服务/启动/连接/文件占用/完整列管理/列换位/Sheet 与侧栏拖拽/窗口操作/桌面与任务栏监控组件验收；全部 0.1.0 G-01 性能不回退；72 h soak（脚本 `scripts/soak.ps1`，完整 72 h 待长时执行）；AOT/签名通过；覆盖启动影响“未评估”占位语义。2026-12-22 本地已通过 144 测试、42 黄金截图、AOT 发布、性能探针与启动探针（见 `docs/wintask-0.2.0-verification.md`）。
- 0.3.0：历史默认 7 天（可扩展 30 天/2 GB，超 7 天分钟聚合）/Why Slow/WCT/签名哈希/进程转储与 UAC 虚拟化/基础规则/泄漏提示/启动影响/只读 CLI/JSON/MCP/清理策略/启动更新检查/单文件内嵌 SQLite 等已实现；最终验证 237/237 测试、42/42 黄金截图、AOT 27,035,136 字节、性能/启动探针与 15.3 s soak 通过；7 天 soak 未执行（ADR-0038），空闲工作集门禁未达标。
- 每版本：G-01～G-08 全量回归；不因功能增加放宽性能/安全门禁；原型 CDP 关键路径需在 Headless/黄金图中找到对应验收。

---

## 12. 极端负载与采样新鲜度门禁（ADR-0052，0.4.0 后续）

- **自动化门禁（Engine）**：`SamplingFreshnessTests` 覆盖预算/截止公式（0.5 s → 200/250 ms、1 s → 300/400 ms、≥2 s → 300/400 ms）、旧 `SourceBudgetMs` 不得放大预算、阻塞/永不返回/抛异常源不延迟发布且保留上次真实值标 `Stale`、迟到结果 50 ms 合并补发、单飞邮箱触发合并、0.5 s 档连续运行线程稳定无丢拍、失败/暂停恢复基线重置与首有效样本 N/A、真实单调时间差速率、快照存储无历史积压、源级诊断计数；另有阈值 350 ms 可取消异步源验证 300 ms 预算取消（不退回 2000 ms）。
- **极端负载压测脚本**：`scripts/SamplingStress.cs`（一次性本地工具，避免常驻后台）：
  `dotnet run scripts/SamplingStress.cs -- --seconds 12 --cpu-workers 32 --io-threads 2 --output local/sampling/stress-cpu100-io.txt --probe-output local/sampling/stress-cpu100-io-probe.txt`
  - CPU 压力用 N 个普通优先级忙循环线程，磁盘压力用 2 线程 1 MiB `WriteThrough` 循环覆写并删除临时文件；同时运行 `WinTask.exe --sampling-probe`，输出环境、probe 退出码、每源 P50/P95/P99、开始延迟、新鲜年龄、丢拍/合并/重置/失败计数、快照发布间隔与线程数。
  - 判据：故障注入下其他源与快照在 `publishCutoff` 内发布；正常 1 s 档动态源 P99 < 300 ms、开始延迟 P95 < 50 ms、丢拍 0；0.5 s 档 P99 < 200 ms、截止 250 ms、无每拍线程；CPU/IO 100% 时核心快照继续发布、慢源标旧、UI tick/响应不回退；线程数与工作集不随拍数增长。
  - 压测属物理基准机人工/受控门禁：CI 只运行确定性单元/Headless 故障注入；原始探针文件随版本归档到 `local/sampling/`（不入库）并在验证记录摘要引用。UI tick 在受控负载下用窗口探针复测（`--probe-output`），本环境无交互式基准窗口时如实标为未执行。
- **0.5 秒档**：Engine 真实 `RunAsync` 1.7 s 测试断言 ≥3 次发布、源 worker 线程 ID 唯一、无丢拍；连续 0.5 s 档性能以 `WinTask.exe --sampling-probe` 与窗口探针在基准机补充。
- **蓝牙**：状态机单测（非活动零调用、首次激活立即刷新、TTL 命中/过期单飞、并发合并、失败保留至 UnavailableAfter 后不可用、恢复、Dispose 取消）、纯解析/去重/分类/排序单测（`BluetoothTests`）、Windows 实机探针 `--bluetooth-probe`（只输出计数/类别/状态，不含设备名或地址）；硬件矩阵（无适配器/无线电关闭/开启/经典/BLE/双模/连接切换/敏感信息/英文/与任务管理器对照）按目标机执行，缺失项在验证记录标明未验证。

---

## 13. 变更记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v1.0 | 2026-12-20 | 首版：物理基准机、VM 矩阵、分层测试、性能 P95/回归、覆盖率、soak、AOT/安全验证 |
| v1.1 | 2026-12-20 | 实现就绪审计对齐：原型断言→正式 Headless/黄金图追踪、响应式/拖拽/硬件/SMART/设置/托盘热键测试、具体 CI 命令与项目入口、平台/历史容量统一、安全验证矩阵扩展 |
| v1.2 | 2026-12-22 | 同步 ADR-0014 的 0.1.0 门禁调整与冷启动清缓存测量方法 |
| v1.3 | 2026-12-24 | 同步 0.3.0 最终验证（237 项测试、42 张黄金截图、AOT 27,035,136 字节、性能/启动探针、15.3 s soak）、13 分类设置、全列交互与已知未达标项 |
| v1.4 | 2026-12-26 | 新增 §13 极端负载与采样新鲜度门禁（ADR-0052）：故障注入/0.5 s/预算截止/压测脚本 `scripts/SamplingStress.cs`/蓝牙状态机与 `--bluetooth-probe` |
