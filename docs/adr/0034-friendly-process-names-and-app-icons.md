# ADR-0034：进程友好名称、浏览器子进程角色与连接页应用图标

- 状态：已接受（同 stem 资源描述与分组标题聚合规则由 ADR-0036 修订；进程树分组与主程序显示由 ADR-0037 扩展）
- 日期：2026-12-24
- 关联：`src/WinTask.Domain/DisplayNames.cs`、`src/WinTask.Domain/RawSamples.cs`、`src/WinTask.Domain/ProcessModels.cs`、`src/WinTask.Domain/ManagementModels.cs`、`src/WinTask.Windows/WindowsProcessMetadataResolver.cs`、`src/WinTask.Windows/ServicePidNameIndex.cs`、`src/WinTask.Engine/ProcessMetricsTracker.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.Engine/ManagementViewLogic.cs`、`src/WinTask.UI/ProcessNameUi.cs`、`src/WinTask.UI/ProcessTablePainter.cs`、`src/WinTask.UI/ProcessTable.cs`、`src/WinTask.UI/ProcessPage.cs`、`src/WinTask.UI/ConnectionsPage.cs`、`src/WinTask.UI/ProcessIconCache.cs`、`src/WinTask.UI/AppModel.Management.cs`

## 背景

用户对比 WinTask 与 同类任务管理器 截图发现：

- WinTask 进程列表主要显示 `explorer.exe`、`powershell.exe`、`dwm.exe`、`SearchApp.exe`、`svchost.exe` 等原始可执行文件名；同类任务管理器 显示“文件资源管理器 explorer.exe”“Windows PowerShell”“桌面窗口管理器”“截图工具”等本地化应用名；
- 同类任务管理器 的浏览器（Edge/Chromium）子进程显示“页面/标签页”“GPU 进程”“服务工作进程”“扩展”“网络服务”“存储服务”等中文角色名；
- 连接页 WinTask 只显示 `msedge.exe`、`QQPCRTP.exe` 等进程名，同类任务管理器 显示 `Microsoft Edge`、`腾讯电脑管家-实时防护服务` 等应用名与真实应用图标；
- 图标依赖进程路径，但标准权限下部分系统进程路径获取失败，或首次无路径解析失败后永久缓存空结果；连接页原始快照 `ProcessPath` 为 null，分组行也没有图标。

根因：进程显示名一直使用 NT 快照的原始映像名；`FileVersionInfo.FileDescription/ProductName` 未进入元数据；进程命令行虽已预取但未解析 Chromium/Electron 的 `--type` 角色；连接页只使用 `ProcessName` 且未用元数据丰富；图标缓存把无路径的失败结果永久缓存。

## 决策

1. **纯函数友好名解析**（`ProcessFriendlyName`，Domain）：
   - 输入：原始进程名、`FileDescription`、`ProductName`、命令行、服务主机名/服务数量、OS 语言。
   - 优先级：服务主机（`svchost.exe` 且 SCM PID 映射到服务）→ `服务主机: <服务显示名>` / `Service Host: ...`（多服务追加数量）→ Chromium/Electron 子进程角色 → 本地化 `FileDescription`（拒绝空/等于 exe 名/等于去扩展名名/泛化 "Application"）→ `ProductName`（拒绝 "Operating System"/"Microsoft Windows" 泛化值）→ 无友好名时保持原始进程名由 UI 回退。
   - 浏览器/Electron 子进程角色（需 `--type=` 且为已知 Chromium/Electron exe 或含 `--field-trial-handle`/`--renderer-client-id`/`--mojo-platform-channel-handle`/`--service-sandbox-type`/`--utility-sub-type`/`--extension-process`/`--gpu-preferences` 标记，主浏览器进程 `--type=browser` 保留应用名）：
     - `renderer`：`--extension-process` → `扩展进程`；`--service-worker` → `服务工作进程`；否则 `页面渲染器`；
     - `gpu-process` → `GPU 进程`；`utility` 按 `--utility-sub-type` 映射网络/存储/音频/视频捕获/数据解码/跟踪/代理解析/打印/证书/媒体服务，未知显示 `实用工具`；
     - `service-worker` → 服务工作进程；`crashpad-handler` → 崩溃处理程序；`zygote` → 沙箱进程；`ppapi`/`ppapi-broker` → 插件进程；`broker` → Broker 进程；未知 `--type` → `子进程`；英文 OS 输出对应英文角色。
   - 语言跟随 Windows 安装 UI 语言（`InstalledUICulture`），与 PE 版本资源中 `FileDescription` 的本地化语言一致；应用 UI 语言切换不会改变 OS 进程资源名。
2. **元数据扩展与服务主机映射**：
   - `ProcessMetadata` 追加 `FileDescription`、`ProductName`、`DisplayName`（含子进程角色）、`ApplicationName`（不含子进程角色，用于连接页/分组标题）；`WindowsProcessMetadataResolver` 按路径缓存版本信息（上限 256）并计算显示名，仍不在采样线程做慢 I/O。
   - 新增 `ServicePidNameIndex`：单次 `EnumServicesStatusExW(SC_ENUM_PROCESS_INFO)` 构建 PID → 服务显示名/数量映射，缓存 15 s；仅在解析 `svchost.exe`（或拒绝访问回退时）查询，不逐服务调用 `QueryServiceConfig`。
   - `IProcessMetadataResolver` 增加带 `processName` 的重载（默认接口实现回退旧方法）；预取队列携带原始进程名。`OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` 被拒绝时，按快照进程名回退到服务主机 PID 映射与系统目录（`System32`/Windows）中同名系统可执行文件的版本资源，使标准权限下 `svchost.exe`、`dwm.exe` 等也能显示友好名与真实路径；不做任意目录猜测。
3. **数据流与兼容性**：
   - `ProcessRow`/`ProcessColumns` 追加可选 `DisplayName`（尾部字段）；`ProcessMetricsTracker` 从预取元数据写入；`ProcessViewLogic` 的分组标题/单应用平铺行/聚合行继承成员 `DisplayName` 与 `Path`（仅展示与图标用途），`GroupKey`/`GroupName`/原始 `Name` 保持 exe 身份不变，规则、命令、保护策略、CLI JSON 与历史格式不受影响；`Matches`、名称排序、type-ahead 纳入 `DisplayName`。
   - `ProcessNameUi` 统一展示规则：主标题优先 `DisplayName`，次级 muted 文本显示 `Path` 文件名或 `.exe` 原始名（与主标题相同时省略）；组标题为友好名 + `(N)` + muted exe；行归属原因仍保留在次级文本。
   - 进程表画布、无障碍 `aria-label`、详情 Sheet 标题/副标题/“可执行文件”行、复制 TSV 与详情文本均使用友好名；连接记录 `ConnectionInfo` 追加 `ProcessDisplayName`/`ProcessApplicationName`（尾部字段），`AppModel.LoadConnectionsAsync` 用已预取元数据丰富路径/名称；连接列表主标题为应用名，副标题为 `exe · 路径`，详情显示应用名、进程角色（子进程不同时）与可执行文件。
   - 连接按应用分组：分组键为路径 + 应用名（无应用名时保持旧路径/进程名键，兼容既有测试/持久化折叠键），标题用应用名，避免同一 `svchost.exe` 下不同服务被并入一组；连接分组行与列表行显示真实应用图标，连接页 type-ahead/搜索/排序纳入友好名。
4. **图标链路优化**：
   - `ProcessIconCache` 缓存项记录尝试路径：无路径或 OpenProcess 失败得到的空结果在后续元数据提供具体路径时重新请求（不会永久缓存空图标），相同路径的失败不重复请求；路径缓存容量 160，`WindowsProcessIconSource` 路径缓存 160；图标仍按路径共享。
   - 进程组聚合携带根成员 `Path`，分组标题图标可按路径稳定解析；连接页使用元数据路径/进程 Key 请求图标；图标提取继续使用 `PrivateExtractIconsW` → `ExtractIconExW` → `SHGetFileInfoW` 回退，缺失时回退字形。

## 影响

- 进程页默认显示类似 同类任务管理器 的本地化名称：`Windows 资源管理器 (explorer.exe)`、`Windows PowerShell (powershell.exe)`、`桌面窗口管理器 (dwm.exe)`、`截图工具 (SnippingTool.exe)`、`服务主机: Diagnostic Policy Service (svchost.exe)`、`腾讯电脑管家-实时防护服务 (QQPCRTP.exe)`；浏览器/Electron 子进程显示中文角色 + exe 提示。
- 分组标题使用应用友好名（如 `Microsoft Edge`）而非 `msedge`，仍保留原 exe/归属原因可追溯；搜索“资源管理器”“GPU 进程”“实时防护”等可直接命中。
- 连接页显示应用名、进程角色、exe/路径副标题与真实图标，分组标题带图标。
- 兼容性：所有新字段为尾部可选参数/数组；旧构造点、历史/CLI/设置格式不破坏；设置与规则仍按原始 exe 名工作。
- 后台开销：版本信息/命令行沿用既有元数据预取；服务主机映射 15 s TTL 单次轻量枚举；图标缓存重试仅在路径从无到有时发生。

## 已知边界

- `FileDescription` 与角色语言跟随 OS 资源/安装语言；强制 English UI 的机器上 OS 仍可能返回中文系统资源名（与 Windows 任务管理器/同类任务管理器 行为一致）。
- 浏览器/Electron 子进程角色依赖可读命令行与 Chromium 开关；普通第三方进程只有 `FileDescription`/`ProductName`；无版本资源的程序回退原始 exe 名。
- 无法打开句柄且不在系统目录/无服务映射的受保护/跨权限进程保留原始 exe 名与字形图标；UWP/MSIX 打包应用的图标仍通过可执行文件/shell 图标提取，不解析 Appx 清单资源。
- 系统伪进程（`System Idle Process`、`Registry` 等）无路径，保留原始名与字形图标。
- 服务主机映射只使用 `svchost.exe` 的服务显示名；其他服务 exe 优先使用自身 `FileDescription`（如 QQPCRTP.exe 已提供本地化说明）。

## 验证

- Domain 测试覆盖 `FileDescription > ProductName` 优先级、泛化值拒绝、服务主机单/多服务中英文、Chromium/Electron 全部常见角色中英文、主浏览器进程保留应用名、非 Chromium 进程不误判、开关解析。
- Engine 测试覆盖 `DisplayName` 进入元数据预取列、分组标题/聚合/平铺行继承、搜索与名称排序、连接应用名标题/过滤/分组。
- Windows 集成测试覆盖真实 `explorer.exe`/`svchost.exe` 元数据解析、`ServicePidNameIndex` 与标准权限拒绝访问回退的服务主机名。
- Headless 测试覆盖进程语义标签含友好名+exe、详情标题与可执行文件行、连接页应用名/角色/副标题/分组图标、图标缓存缺路径后带回填路径重试、以及全链路元数据→连接丰富。
- 详细结果见 `docs/wintask-0.3.0-verification.md` §3.20。
