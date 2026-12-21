# ADR-0015：0.1.0 收口——原生托盘悬停卡片、Win11 Mica、独立 ETW 会话与网络排序修复

- 状态：已实施（2026-12-22）
- 日期：2026-12-22
- 关联：ADR-0008、ADR-0011、ADR-0012、ADR-0014、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`

## 背景

按 ADR-0014 调整 0.1.0 发布门禁后，剩余收口工作包括：补齐 G-02 的两个验收缺口（0.1-002 的 Win11 Mica、0.1-018 的托盘自定义悬停卡片），完成 G-05 的管理员端到端验证（UAC Helper、IFEO、ETW），以及准备 G-07 交付（NSIS 实编、签名/更新通道机制、发布说明/SBOM/校验和）。实施过程中实测暴露了三个真实缺陷/约束：

1. **ETW 网络源依赖共享的 `NT Kernel Logger` 会话**：该会话在 Windows 上常被启动自动记录器（Autologger）或第三方 PC 管家占用，`StartTraceW` 返回 `ERROR_ALREADY_EXISTS`，管理员下也无法采集。另外原实现把 `PROCESS_TRACE_MODE_EVENT_RECORD` 误写为 `0x1000`（实际是 `PROCESS_TRACE_MODE_RAW_TIMESTAMP`），导致回调按旧 `EVENT_TRACE` 布局解析 `EVENT_RECORD`，且事件 ID 分类把连接/断开等非字节事件计入流量。
2. **AwAUI 0.3.3 `TrayIcon` 没有悬停事件和自定义弹窗能力**，无法实现 0.1-018 的悬停卡片；但 AwAUI 的 Win32 消息循环使用 `GetMessageW(hwnd=0)` 分发线程内所有窗口消息，可由应用创建自己的隐藏宿主窗口。
3. **网络适配器排序方向写反**：`NetworkProbe` 比较器把虚拟适配器排在物理硬件之前；此前因主机无可用虚拟适配器未暴露，Hyper-V Default Switch 出现后由既有集成测试捕获。

## 决策

### 1. 原生托盘宿主与悬停卡片（G-02 / 0.1-018）

- 在 `WinTask.Windows` 新增 `WindowsTrayIcon`：`Shell_NotifyIconW` 托盘图标 + 隐藏宿主窗口（UI 线程，AwAUI 消息循环分发）+ 原生右键菜单（`TrackPopupMenuEx`）+ 悬停卡片窗口（`WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST`，GDI 双缓冲绘制，按 DPI 缩放与工作区定位）。
- 交互：`WM_MOUSEMOVE` 回调 420 ms 后显示卡片，120 ms 检查定时器在鼠标离开图标/卡片后隐藏；`WM_LBUTTONUP`/`WM_LBUTTONDBLCLK` 触发显示主窗口，右键弹菜单；`WM_TASKBARCREATED` 重新添加图标。
- 图标转换沿用直通 alpha RGBA → 32bpp DIB + 1bpp 掩码 + `CreateIconIndirect`；`ProcessTable` 等既有渲染不变。`Program.cs` 用 `WindowsTrayIcon` 替换 `Platform.Tray`，悬停内容由 `TrayStatusText.BuildCardLines` 生成（CPU、内存、进程数；中/英文）。
- 单元/集成测试：卡片行格式化、HICON 创建、悬停窗口显示/隐藏、消息循环完整回调路径；真实窗口用 `mouse_event`/SendInput 验证悬停显示、移出隐藏并截图人工核对。

### 2. Win11 Mica 恢复（G-02 / 0.1-002）

- `WindowOptions.Backdrop` 按系统版本选择：Windows 11（build ≥ 22000）使用 `WindowBackdrop.Mica`（AwAUI 在 22000–22620 走 legacy Mica、22000/22621+ 走 `DWMWA_SYSTEMBACKDROP_TYPE`），Windows 10（本机 19045）保持 `WindowBackdrop.None` 纯色回退。
- 这是对 ADR-0011「无 Mica 背景」的更新：用户已按 ADR-0014 跳过 0.1.0 工作集门禁；Mica 仅影响 Win11，不影响 Win10 验证结果与已通过门禁。Win11 实机外观未验证（用户决定不做 VM 测试）。

### 3. ETW 独立会话与正确事件解析（G-05）

- `EtwNetworkSource` 改为启动专用实时会话 **`WinTask-Network`**（`StartTraceW`，`EVENT_TRACE_REAL_TIME_MODE`；若残留同名会话则 `ControlTraceW(STOP)` 清理后重试），通过 `EnableTraceEx2` 启用 `Microsoft-Windows-Kernel-Network` 提供程序（GUID `7dd42a49-5329-4832-8dfd-43d979153a88`，Verbose、全部关键字），不再依赖共享 `NT Kernel Logger`。
- 修正 `PROCESS_TRACE_MODE_EVENT_RECORD` 为 `0x10000000`、`Wnode.ClientContext=1`（QPC）、`Wnode.BufferSize` 含会话名、`MinimumBuffers = 2 × 逻辑处理器数`、`FlushTimer=1`。
- 事件分类按提供程序清单修正：`10`/`42` = TCP/UDP 发送，`11`/`43` = TCP/UDP 接收；`12–18`、`49` 等连接/重传/接受/失败事件不再计入字节。
- 管理员端到端测试 `Etw_network_source_collects_traffic_when_elevated`：启动会话并请求 `https://api.nuget.org/v3/index.json`，断言本进程或全局字节速率 > 0；标准权限仍返回结构化 `AccessDenied` 并显示 —。

### 4. 网络适配器硬件优先排序（G-06）

- `NetworkProbe.Enumerate` 比较器改为 `a.IsVirtual.CompareTo(b.IsVirtual)`（物理网卡在前、可用虚拟适配器在后，再按名称），与性能页「真实硬件优先」和既有集成测试一致。

### 5. 更新通道配置注入与发布脚本（G-07）

- 新增 `UpdateChannelConfig`：读取可选嵌入资源 `WinTask.Windows.UpdateChannel.json`（`manifestUrl`/`keyId`/`publicKeyPem`/`revokedKeyIds`）；缺省或非法（非 HTTPS、缺公钥）时回退空配置，`WinTask` 不发起任何网络请求。`WindowsUpdateCoordinator` 使用该配置并传递吊销列表。
- `WinTask.Windows.csproj` 支持 `-p:WinTaskUpdateChannelConfig=<path>` 在发布时嵌入生产配置；默认构建不嵌入任何 URL/公钥。
- `scripts/update-channel.ps1`（PowerShell 7）：`GenerateKey`（ECDSA P-256 PEM）、`WriteConfig`、`SignManifest`（canonical payload + SHA-256 DER 签名并自校验）。
- `scripts/release.ps1` 增加 `-Publish`、`-UpdateChannelConfig`、`-SigningCertThumbprint`、`-TimestampServer`、`-NsisPath`：可一次完成 NativeAOT 发布、暂存、Authenticode 签名与校验、SBOM/许可清单、便携 ZIP、NSIS 编译、顶层发布资产与 `SHA256SUMS.txt`。
- `packaging/wintask.nsi` 安装/卸载使用 64 位注册表视图（`SetRegView 64`）与全用户开始菜单（`SetShellVarContext all`），安装 `RELEASE-NOTES.md`、追加版本资源；不再默认修改系统服务/驱动。

## 验证结果（2026-12-22，Win10 22H2 19045 / 32 逻辑处理器 / 150% DPI / 非管理员默认）

- 构建/格式/测试：Release 构建 0 警告 0 错误；`dotnet format --verify-no-changes` 通过；**105/105 测试**（Domain 15、Engine/Storage 41、UI Headless 22、Windows 集成 27）；AOT 单文件 **17,863,680 字节（17.04 MiB）**；AotSmoke 通过；23/23 黄金截图 `--check` 与 `--check-english` 通过。
- 性能：排序 P95 1.16 ms、平滑滚动 P95 2.39 ms、跳转 P95 12.20 ms；冷启动（standby 清缓存 + 2.5 s 稳定、explorer/wscript 降权中完整性、1 预热 + 5 次）软件路径 P95 **118.06 ms**、默认 D3D11 P95 **125.86 ms**；热启动 P95 75.1–75.2 ms；UI tick P95 3.22–3.48 ms（另有一轮单次 4.14 ms 记录在原始数据）；工作集约 95.6–95.9 MB（按 ADR-0014 跳过门禁，数据保留）。
- 管理员端到端：`WinTask.ElevationProbe` 验证 UAC Helper 提权结束受限目标进程 PASS；IFEO 使用本机临时受信自签代码签名证书验证 enable → `taskmgr.exe` 被 WinTask 接管（无原生 taskmgr）→ disable 恢复 PASS；ETW 管理员测试 PASS；测试后证书、IFEO 键与测试目录已清理。
- 真实窗口：托盘宿主与悬停卡片显示/移出隐藏通过（截图核对 CPU/内存/进程数卡片）；UIA 读取 20 个虚拟化行、8 列表头与汇总、Ctrl+K 命令面板、中文文本输入过滤；Narrator 进程可启动共存（未验证朗读）。
- 发布交付：便携 ZIP 7,747,546 字节、NSIS 安装包 5,939,366 字节（静默安装/运行/卸载冒烟通过：文件、64 位卸载注册表项、全用户快捷方式、应用启动哈希与发布文件一致，卸载后目录/键/快捷方式清除）、SBOM（36 组件）、THIRD-PARTY-NOTICES、RELEASE-NOTES、SHA256SUMS 校验通过。更新通道注入机制与签名流程（临时自签证书验证 exe/setup 签名均为 Valid）通过。

## 影响

- 代码：`src/WinTask.Windows/WindowsTrayIcon.cs`、`Interop/TrayNative.cs`、`Interop/NativeMethods.cs`、`EtwNetworkSource.cs`、`UpdateChannelConfig.cs`、`WindowsServiceAdapters.cs`、`NetworkProbe.cs`、`WinTask.Windows.csproj`；`src/WinTask.UI/TrayStatusText.cs`；`src/WinTask.Desktop/Program.cs`。
- 测试/工具：新增 `tests/WinTask.ElevationProbe`、`scripts/measure-cold-start.ps1`、`scripts/update-channel.ps1`，扩充集成/Headless 测试至 105 项；`WinTask.slnx` 加入探针项目。
- 依赖：无新增 NuGet/运行时依赖；仍不修改 AwAUI 源码。
- 未验证/外部项：EV 证书（当前发布产物未签名）、官方更新 URL 与生产公私钥保管、Win11 Mica 实机、VM 矩阵（ADR-0014 不做）、中文 IME 组合输入与 Narrator 实读、200% DPI 实机（离屏黄金图已覆盖）。
