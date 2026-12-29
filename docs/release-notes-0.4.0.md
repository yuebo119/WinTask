# 发布说明

## 0.4.0 主要新增与改进

### 进程表、分组与操作

- **默认应用视图与统一列表**：首次启动默认“应用视图 + 统一列表分区”——按统一分组规则显示折叠的分组行，不显示“应用 / 后台进程 / Windows 进程”分区标题；保留应用/树/列表切换与分区设置；分组行与树节点支持双击展开/折叠，分区折叠会级联清空其下展开状态；默认视图与设置同步英文文案。
- **统一应用分组规则（ADR-0050）**：应用身份优先级统一为 PDH Work Unit → MSIX 包/AUMID → 受控进程树 → 规范化完整路径（+会话）；系统宿主与 Explorer 为边界，Work Unit 单/多宿主提升、独立后台单行与无路径单例使用确定性唯一内部键；分组模型按快照缓存复用、陈旧模型防护、内部键与显示分离；`PdhWorkUnitSource` 并行源与健康退避；`IsProcessCritical` 关键进程纳入。
- **UWP/打包应用与信任（ADR-0048）**：`ApplicationFrameWindow → 子 CoreWindow PID` 窗口归属与 DWM cloaked 过滤；公开包身份、Manifest/PNG 有界解析；`pkg:`/`aumid:` 分组与确定性包根；共享文件信任校验器先内嵌后 Windows Catalog（SHA-256→SHA-1，无效内嵌不降级），更新/IFEO/提权对端保持 embedded-only。
- **行级体验**：进程/服务/启动/连接统一悬停详情卡（仅名称单元格触发、跟随鼠标、180 ms 延迟与淡入淡出、边缘翻转夹取、`role=tooltip`/`aria-hidden`、零重建）；PID 0（System Idle Process）隐藏并从进程计数、搜索、历史、CLI/MCP 排除；32 位进程识别回退（PE 头/CorFlags）与统一描边徽章；进程图标真实路径解析、SCM 服务索引、虚拟系统图标与路径共享去重；自动宽度修复；分组行双击与详情“文件签名与校验 / 诊断与排障”安全重做（移除 UAC 虚拟化入口）；隐私“显示敏感信息”开关全链路脱敏。
- **管理页与全局搜索**：服务/启动/连接统一列排序（箭头、`aria-sort`、键盘、缺失值永远排后、连接分组保序）；管理表虚拟化与悬停卡；连接页应用名/角色/真实图标与分组；命令面板升级为统一全局搜索中心（ADR-0049：11 个范围芯片、两行结果、多词 AND 相关性、Top-K 有界、后台预热、历史/规则/设置全覆盖）。

### 性能页、GPU 与指标口径

- **性能页 V18 视觉与布局（ADR-0045）**：资源栏流式缩放与按需细滚动条、无页面滚动自由缩放（最小窗口 800×520，ADR-0056/0058）；CPU 与全部概览资源统一底部全宽统计块、动态数值 400/`--wt-fg2`、页头型号、悬停实际值提示；逻辑处理器均衡列网格、轮廓编号与实时频率（`Processor Frequency × % Processor Performance / 100`）；内存 WTM 2×3 排版与组合四段（使用中/已修改/备用/空闲）；CPU 速度对齐任务管理器 PDH `_Total` 口径（当前频率 / 基准频率）；磁盘活动时间与吞吐/响应/SMART 分开；移除硬件详情 Sheet，详情融入页面。
- **GPU 与网络**：GPU 页 2×2 引擎卡片与每卡下拉任意引擎切换、多/单引擎模式、专用/共享显存与引擎历史、温度/核心与显存时钟、DirectX 版本与 Feature Level、硬件保留显存按 128 MiB 标称容量对齐（ADR-0051）；GPU 进程显存按 `(pid,luid)` 去重并跨适配器求和；网络页 Wi-Fi PHY/SSID/信号/字节速率（1000 进制）、IPv6 单行与设备性能卡可用性显隐（ADR-0055）；网络表头/占比按有效物理链路容量计算；蓝牙只读页仅无线电开启时显示，已连接设备电量只读展示（WinRT 窄例外，ADR-0053/0054）。
- **视觉系统**：自然光石墨灰暗色主题（五级中性层次、清晰边界、顶光与柔和阴影，ADR-0039/0041/0042/0044）；分组行去底色；哑光陶土危险色；统一圆角/阴影/焦点环/动效 token 与“减少动效”总开关；统一数据页顶部工具栏（搜索框 250×30 + `Ctrl F`）；统一模态框与重做“选择列”弹窗；单页滚动设置 13 分类与 scroll-spy；标题栏版本胶囊更新闭环；托盘悬停卡片/右键菜单精简与任务栏图标三态。

### 历史与管理页

- **历史页切换优化（ADR-0046）**：SQLite 读取移出 UI 线程并在后台并行执行，Top 进程两阶段查询与 `ix_samples_minute_pid` 索引，10 秒内复用状态；默认列表/树与历史页网格、回放、通道、导出保持。
- **管理页体验**：服务/启动/连接页统一排序、悬停卡与虚拟化；启动影响、连接应用图标、文件占用与窗口拾取等 0.2.0/0.3.0 能力保持。

### 性能、内存与渲染

- **采样与刷新**：Latest-Truth 无 barrier 发布与源级新鲜度（ADR-0052）；修复窗口未激活/被遮挡时停止实时采样与渲染刷新；重绘改为 `UIRoot.FrameRequested` 异步 `InvalidateRect`，切页由数百毫秒降至 16–33 ms。
- **全链路深审计（ADR-0061）**：快照单写多读/租约与共享基础快照、有界执行器与工作域、历史失败传播/容量清理/schema v2 网络间隔、ETW readiness 与 PID 复用、元数据锁外解析、本地化零复制视图、窗口状态事件化缓存。
- **热路径与渲染**：ADR-0059 分组模型重绑复用、应用视图去临时数组、进程表增量刷新与值键控渲染缓存、PDH/ETW/网络采集去分配；性能页动态图表迁移到 AwAUI `DrawingSurface` 自绘（ChartPlotPainter/ChartStyleCache/增量区域缓存，ADR-0062；10 场景 UI 帧耗时 −57%~−75%、分配 −86%~−92%，详情逐字段绑定）；历史页保持按需 SVG 并恢复迁移前自渲染外观与单调三次（PCHIP）节点平滑、统一数值驱动墨迹。
- **默认软件渲染（ADR-0063）**：默认使用软件渲染后端，保留 `--d3d` 显式 D3D11 路径；D3D11 长跑内存显著更高，不作为默认。
- **真实 GUI 内存治理**：页面卸载释放、虚拟化、缓存预算、历史页 SQLite PRAGMA 调优（`cache_size=-2048`/`wal_autocheckpoint=512`）、共享快照与列表顺序复用、详情增量绑定；真实历史库 10 分钟软件 full tour 从约 260–270 MB WS / 247–257 MB 私有降至 162.9 MB WS / 120.0 MB 私有（约 −38% WS、−52% 私有）；启动从 D3D11 切默认软件降低约 35 MB WS / 72 MB 私有。
- **NativeAOT 生产版内存优化（AOT-M-01～M-12）**：受控回收策略（`WT_MEMORY_RECLAIM=0|auto|bg|compact|aggressive`，离开性能/历史页后回收）、离页释放页面组件与状态、渲染渐变行缓存预算 4 MB、硬件概览走 DXGI 快路径/无系统电池跳过 SetupAPI/无蓝牙无线电记录跳过 WinRT、GC 参数维持 `ConserveMemory=5`；最终 idle 60 s WS 144.3–145.7 MB / 私有 99.8–101.6 MB / PrivateWS 84.6–86.0 MB，性能页返回 147.3/101.4/86.0 MB，切页循环 157.7–158.0/111.4/95.6–96.0 MB；全页巡检 181.0/132.9/117.3 MB（未达 P0，残余为 AwAUI 缓存/LOH）；UI tick P95 0.05–0.07 ms。总 WS ≤80 MB 门禁在当前 `AwAUI + NativeAOT + 软件渲染` 架构下不可达，按用户 2026-12-29 选择保留口径并记录差异接受。

### 依赖与交付

- **依赖**：AwAUI 0.3.11 → **0.3.25**（ADR-0057），子包保留理由与本地样式治理见 ADR-0064；TUnit 1.95.10、SQLite 3.55.0、`Microsoft.Data.Sqlite` 11.0.1 保持不变；无新增其他运行时依赖，未修改 AwAUI 源码。
- **单文件与安全基线保持**：单 `WinTask.exe`（无旁置 `e_sqlite3.dll`）、标准权限默认、按次 UAC Helper、无常驻服务/驱动、零遥测、仅更新检查访问 GitHub Releases、日志脱敏、发布资产为 `WinTask.exe` + `SHA256SUMS.txt`、SBOM 归档为 CI 产物。

## 0.4.0 验证状态

- 发布：2026-12-29 完成发布准备（未做 EV 代码签名，ADR-0065）；正式发布由 tag `v0.4.0` 触发 Release 工作流重新构建并校验，发布资产为单文件 `WinTask.exe` + `SHA256SUMS.txt`，SBOM 作为 CI 构建产物归档。
- 自动化：Release 构建 0 警告 / 0 错误；`dotnet restore WinTask.slnx --locked-mode` 通过；`dotnet format WinTask.slnx --verify-no-changes` 通过；**667/667 测试通过**（Domain 33、Engine 251、Windows 集成 146、UI Headless 214、Architecture 23；0 失败、0 跳过；串行模块执行）；`dotnet list package --vulnerable --include-transitive` 17 个项目无已知漏洞。
- 界面：新基线 `TestResults/golden-20261229-release-0.4.0` **75/75 黄金截图逐像素一致**（0 容差）；相对上一基线 75 张仅有标题栏版本标识的 33 px（200% DPI 101 px）差异；`--check-english` 与 `--self-test` 通过。
- NativeAOT：发布候选（构建于 `b2b19ec`）`scripts/release.ps1 -Version 0.4.0 -Publish` 产出 `WinTask.exe` **31,709,184 字节（30.24 MiB）**，SHA-256 `78cbf63e32644d70b2944f43692021b358fc8a3a618650c91c3615ccaa1ac4e1`；`ProductVersion=0.4.0+b2b19ec`、`FileVersion=0.4.0.0`；发布目录无旁置 DLL；`WinTask.exe --version` 输出 `WinTask 0.4.0`，`--cli version --json` 返回 `version=0.4.0`、`schemaVersion=1`，`--cli performance --json` 返回 `ok=true`；SBOM 42 组件归档为 CI 产物；发布后还原 7 个被 publish 重写的 `packages.lock.json` 并复验 `--locked-mode`。
- 性能探针（1000 行、30 次）：排序平均 0.718 ms / P95 **1.107 ms**（≤100）、平滑滚动 P95 **1.593 ms**、远距跳转 P95 **4.629 ms**（≤16.7，最大 17.605 ms 单次离群）、实例化 24/25 行；性能页探针（600 进程、300 s、浅色 1240×800、5 次 + 1 预热）：CPU 概览 UI 帧平均 3.831 ms / P95 6.471 ms / 335 KB，32 核逻辑页平均 8.388 ms / P95 8.527 ms / 734 KB，结构重建无增长。
- 内存、启动与稳定性：同源 AOT 产物实测 idle 60 s WS 144.3–145.7 MB / 私有 99.8–101.6 MB / PrivateWS 84.6–86.0 MB、性能页返回 147.3/101.4/86.0 MB、切页循环 157.7–158.0/111.4/95.6–96.0 MB、全页巡检 181.0/132.9/117.3 MB（未达 P0）；总 WS ≤80 MB 门禁未达标并记录差异接受。最终候选 5 次启动探针：首轮 windowReady 133.9 ms，预热 4 次平均 **158.5 ms** / P95 **179.4 ms**（本轮主机并发负载下 windowReady 高于 ≤150 ms 门禁；同源候选早前一轮为 120.6 ms / P95 125.4 ms 通过，`mainToReady` 52.7–74.8 ms、UI tick P95 0.05–0.06 ms、工作集 142.7–144.9 MB）；15 s soak 冒烟（实际 20.3 s）完成：工作集 73,736,192→78,647,296 字节、私有 50,278,400→53,129,216 字节、句柄 598→682，无崩溃/退出。
- 兼容性修复：进程私有工作集计数在 `PROCESS_MEMORY_COUNTERS_EX2` 不可用时回退 PDH `\Process(*)\Working Set - Private`；Work Unit PDH 计数器不可用时返回空成功并走既有身份回退；GitHub Actions 单测采用 `-- --maximum-parallel-tests 1` 串行执行（全部 667 项保留、断言未修改）。
- 未验证/待补项：Narrator/NVDA 与中文 IME 人工验收；2026-12-26 用户实机确认 7 天 soak 未发现问题（未记录数值），最终构建未重跑完整 7 天 soak；Win11 23H2+ 实机与 Mica、管理员会话实时 ETW、100%/200% DPI 实机、指定物理基准机正式性能门禁、外部 MCP 客户端实机联调、EV 代码签名；0.4-006 外部哈希信誉查询未纳入本版（移至 0.5+ 候选）；完整清单见 [0.4.0 验证记录](wintask-0.4.0-verification.md) §63。
