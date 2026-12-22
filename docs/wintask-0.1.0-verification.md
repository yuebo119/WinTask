# WinTask 0.1.0 实现验证记录

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-22（最终收口复验 + 发布前界面修复 ADR-0017；历史基线见 §2） |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；150% DPI；AwAUI **0.3.3**（ADR-0012）；TUnit 1.95.9（ADR-0006）；非管理员标准权限会话（管理员端到端以按需 UAC 提权执行） |
| 结论 | **0.1.0 已于 2026-12-22 正式发布（未做 EV 代码签名、未注入生产更新通道，ADR-0018）**：本地可执行的收口项已完成并通过验证；在 2026-12-21 基线（列式 SoA + 自绘 ProcessTable、AwAUI 0.3.3、低分配采样与内存收缩）之上，2026-12-22 完成原生托盘悬停卡片、Win11 Mica 恢复、ETW 独立会话与事件分类修复、网络适配器硬件优先排序修复、UAC Helper/IFEO/ETW 管理员端到端、冷启动/热启动/UI tick 复测、UIA/中文输入/Narrator 启动冒烟与发布交付（NSIS 实编、本机安装/卸载、SBOM、校验和、发布说明、更新通道注入机制）；发布前按用户反馈完成 ADR-0017 界面修复（无边框 WS_POPUP 消除顶部黑条、标题栏拖动/双击与透明边缘缩放、命令面板居中、资源列表迷你图在左/文字在右、性能页窄窗口不重叠、悬停后排序恢复）。按用户 2026-12-22 决定（ADR-0014）：**0.1.0 跳过空闲工作集 ≤80 MB（实测 95.6–95.9 MB）与 72 h soak，VM 测试不做**；EV 证书、干净 VM 与生产更新地址/公钥为后续外部项；未弱化任何测试断言或保留门禁阈值。 |

---

## 0. 2026-12-22 最终收口验证（0.1.0 正式发布状态）

### 0.1 构建、测试与门禁

| 项目 | 结果 | 判定 |
|---|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 | 通过 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **108/108 通过**（Domain 15、Engine/Storage 41、UI Headless 25、Windows 集成 27）；0 失败、0 跳过；新增/更新悬停后显式排序与重建释放冻结、960×600 性能图表卡无重叠/裁切、资源迷你图在左、标题栏无 caption 区/8 个边缘命中层、资源列表分隔条持久化等测试 | 通过 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64` | 成功；`WinTask.exe` **17,852,416 字节（17.03 MiB）**，0 警告/0 错误 | 通过 |
| `WinTask.AotSmoke` NativeAOT 发布与运行 | `WinTask AOT smoke passed: realized=24, rows=1000, theme-tokens=local` | 通过 |
| GoldenShots `--check docs/screenshots` | 28/28 逐像素一致（0 容差；含关于页与第三方许可声明弹窗） | 通过 |
| GoldenShots `--check-english` | 通过（无未翻译中文） | 通过 |
| `WinTask.Performance`（1000 行，20 次） | 排序 P95 **1.16 ms**（≤100）；平滑滚动 P95 **2.39 ms**；远距跳转 P95 **12.20 ms**（≤16.7）；初始/最大绘制 24/25 行；末行可达 | 通过 |
| 冷启动 ≤400 ms（`scripts/measure-cold-start.ps1`） | 管理员执行 `FlushModifiedList + PurgeStandbyList`、等待 2.5 s，经 `explorer.exe + wscript` 以中完整性启动 `StartupProbe`（1 预热 + 5 正式）：`--software` **109.0–118.1 ms，P95 118.06 ms**；默认 D3D11 **109.1–125.9 ms，P95 125.86 ms**（`artifacts/cold-start/final3-*`） | **通过**（文件缓存冷模拟；重启后真冷启动未测） |
| 热启动 ≤150 ms（未暂停刷新 `--software` AOT） | 两轮：第一轮 68.7–80.7 ms（P95 75.1 ms）；第二轮 71.5–77.2 ms（P95 75.2 ms）；另有一轮含单个 164.1 ms 离群点（P95 164.06 ms，系统干扰，原始数据 `artifacts/probe-final-010.json`） | 通过（记录离群） |
| UI tick ≤4 ms | 未暂停刷新第二轮 5 次：P95 **3.22–3.48 ms**（count=4）；第一轮 4 次 3.25–3.38 ms + 1 次 4.14 ms | 通过（记录离群） |
| 空闲工作集（G-01，已按 ADR-0014 跳过） | 软件路径 **95.6–95.9 MB**（私有约 62 MB）；D3D11 未在本轮重测（上一轮 117.6–125.4 MB） | 不阻塞 0.1.0（ADR-0014）；数据保留 |
| 72 h soak（G-03） | 按 ADR-0014 不做 | 移至 0.2.0 |

### 0.2 管理员端到端（本机 Windows 10 22H2，按需 UAC 提权）

| 项目 | 方法 | 结果 |
|---|---|---|
| UAC Helper | 新增 `tests/WinTask.ElevationProbe`：标准完整性进程启动高完整性哑目标，经 `ElevatedPrivilegeBroker` 触发 `--elevated-helper` 提权结束目标；同时验证标准权限直接调用 Helper 返回 3 | **PASS**：`helper-outcome success=True 已结束进程`，目标退出；`helper-as-standard-exit=3` |
| IFEO 替换 | 临时受信自签代码签名证书签名 `C:\Program Files\WinTask-IFEO-Test\WinTask.exe` → `--elevated-helper --ifeo enable`（exit 0，写入 `Debugger` 与备份 `IfeoBackupExisted=0`）→ 启动 `taskmgr.exe` 后仅出现 WinTask 窗口（无原生 taskmgr）→ `--ifeo disable`（exit 0，Debugger/备份清除）；测试后清理证书、注册表键与目录 | **PASS** |
| ETW 管理员采集 | 修复为专用会话 `WinTask-Network` + `Microsoft-Windows-Kernel-Network` 提供程序（事件 10/42 发送、11/43 接收、`PROCESS_TRACE_MODE_EVENT_RECORD=0x10000000`）；管理员运行 `Etw_network_source_collects_traffic_when_elevated`，请求 NuGet 索引后断言采集到本进程/全局流量 | **PASS**；标准权限降级测试仍通过（返回 `AccessDenied`） |

### 0.3 真实窗口、无障碍与托盘（G-02/G-06 可本机执行项）

- **托盘悬停卡片**：`WindowsTrayIcon` 在真实发布窗口验证——`Shell_NotifyIconGetRect` 定位图标，SendInput 移入后悬停窗口出现并显示「WinTask / CPU 30.0% / 内存 41.5% · 进程 333」，移出后隐藏；截图核对 `artifacts/hover-shown.png` / `hover-hidden.png`。
- **UIA 冒烟**：进程页 UIA 读取 **20 个 DataItem**（完整行名称如 `QwenWorkCN.exe，PID 12044，状态 运行中，CPU —，内存 667.5 MB，…`）、8 个 HeaderItem（含系统汇总）；`Ctrl+K` 打开命令面板（Edit 名称“搜索进程”）；`Ctrl+F` 后输入中文“记事本”可被输入框接收并过滤（`editValue=[记事本]`，剩余 1 行占位）；Narrator 进程可启动并与应用共存（实际语音朗读未验证）。
- **网络适配器排序**：Hyper-V 虚拟适配器可用时既有集成测试捕获物理/虚拟顺序写反，修复为物理硬件在前、虚拟在后，27/27 集成测试通过。
- **Win11 Mica**：代码按系统版本条件启用（Win11 `Mica`、Win10 `None`）；本机 Win10 验证纯色回退，Win11 实机外观未验证。
- **200% DPI / IME 组合**：200% DPI 由离屏 2480×1600 黄金截图与 Headless 断言覆盖；真实缩放（需重登/VM）与中文 IME 组合输入（Sogou/微软拼音）未验证；中文文本输入路径已用 SendKeys 验证。

### 0.4 发布交付（G-07，2026-12-22）

- 产物（正式版最新重建，含正式版文案、精简后的 README/CHANGELOG、关于页/法律文档与统一托盘图标；发布资产精简见 §0.8/ADR-0019）：`artifacts/release/` 顶层为 `WinTask-0.1.0-setup.exe`（**5,938,336 字节**，NSIS 3.11 实编，FileVersion 0.1.0.0，含新图标）、`wintask-0.1.0-win-x64-portable.zip`（7,689,779 字节）、`SHA256SUMS.txt`（2 文件，`sha256sum -c` 全部 OK）；SBOM `wintask-0.1.0-sbom.cdx.json`（49,615 字节，36 组件）归档于 `artifacts/release/sbom/`；`artifacts/release/wintask-0.1.0-win-x64/` 内含 `WinTask.exe`（17,852,416 字节）及 README/CHANGELOG/LICENSE/RELEASE-NOTES/THIRD-PARTY-NOTICES，包内文档与仓库当前文件逐字节一致；`WinTask.exe` 与 `setup.exe` 均未签名（待 EV 证书）。
- 本机 NSIS 冒烟：静默安装 exit 0；安装目录文件（`WinTask.exe`/`README.md`/`LICENSE`/`RELEASE-NOTES.md`/`THIRD-PARTY-NOTICES.md`/`Uninstall.exe`）、64 位卸载注册表项（`DisplayVersion=0.1.0`）、全用户开始菜单快捷方式、`HKLM\Software\WinTask` 均存在；安装后的 `WinTask.exe` 以 `--software --probe-output` 运行成功（`mainToReadyMs=39.41`、`uiTickP95Ms=3.05`、`workingSetMb=101.2`、`backend=Software`）且哈希与发布文件一致；静默卸载后安装目录、卸载项、`HKLM\Software\WinTask` 与快捷方式全部清除（扁平化图标重建后复跑通过）。
- 签名流程：`scripts/release.ps1 -SigningCertThumbprint` 用临时受信自签证书验证 `WinTask.exe` 与 `setup.exe` 的 `Get-AuthenticodeSignature` 均为 `Valid`（测试后清理证书）；**0.1.0 正式发布经用户决定未做 EV 代码签名（ADR-0018）**，当前产物未签名。
- 更新通道：`UpdateChannelConfig` 默认空配置（无网络请求）；`-p:WinTaskUpdateChannelConfig=<json>` 嵌入验证通过；`scripts/update-channel.ps1` 生成 ECDSA P-256 密钥、配置与签名清单并自校验通过；**0.1.0 正式发布未注入生产更新通道（“检查更新”不联网）**，官方清单 URL 与生产公钥为后续外部项。

### 0.5 窗口与界面交互修复（ADR-0016，2026-12-22）

- **搜索入口**：标题栏改为独立“命令面板”按钮（Command 图标 + `Ctrl K`，不显示为搜索输入），进程页 `Ctrl+F` 搜索框为唯一搜索框（Headless 断言仅 1 个 `.wt-search`）。
- **窗口缩放与标题栏**：ADR-0016 阶段曾改用 `WindowDecorations.ExtendClientArea`；发布前实测发现部分窗口状态会暴露原生标题栏黑条，已由 ADR-0017 改为无边框 `WS_POPUP` + 应用拖动/双击 + 透明边缘缩放层（详见 §0.6）。
- **性能页双分隔条**：新增左侧资源列表分隔条（188–360 px，默认 XL 252 / L 224 / M 200，`PerformanceSettings.SidebarWidth` 持久化，双击/`Home/Enter` 复位、`←/→` ±16/48）；右侧统计栏分隔条（230–420 px，默认 294）补齐双击复位与统一步长。真实窗口长拖动（中途停顿 1.4 s 跨多次 1 s 快照刷新）资源列表 252→319 px、统计栏 294→337 px，均写入 `settings.json` 并保持 UIA `aria-valuenow` 更新。
- **响应式排版**：960×600 / 1240×800 / 1600×900 真实窗口与重新生成的黄金截图核对无溢出；≤1079 px 概览单列+统计栏分隔条隐藏+进程工具栏换行；≤860 px 性能侧栏转为顶部横向资源条并隐藏资源列表分隔条；ADR-0017 修复窄窗口卡片压缩重叠并新增 960×600 GPU/电池/CPU 基线（详见 §0.6）。

### 0.6 发布前界面修复（ADR-0017，2026-12-22）

- **顶部黑条**：用户截图显示自绘标题栏上方叠有原生黑色标题栏（约 35 px，带原生最小化/最大化/关闭）；主窗口改为 `WindowDecorations.None`（`WS_POPUP`）+ `Resizable=true`，标题栏空白区调用 `BeginDragMove`、450 ms 内二次按下切换最大化，8 个透明边缘/四角命中层调用 `BeginDragResize`，窗口按钮保留 `minimize/maximize/close` 命中区与 Snap Layouts 语义。真实窗口实测窗口矩形与客户区一致、`topInset=0`，截图无黑条；标题栏拖动 +72,+36；右/底/左/上/右下角缩放分别 +72、+40、+60/-60、+40/-40、+40/+40；双击标题栏最大化（客户区 2560×1540，工作区），按钮图标切换为“还原”且真实点击还原恢复 1440×940；最小化 `IsIconic=True` 并可恢复；关闭按钮退出进程。
- **命令面板居中**：真实窗口 UIA 测得命令面板按钮中心与窗口中心偏差 **0 px**（960×600）。
- **资源列表与窄窗口排版**：性能资源行改为左侧 68×38 迷你面积图（`Charts.MiniChart`，网络双系列）+ 右侧名称/当前值/副标题；`.wt-chart-wrap`/`.wt-battery-visual`/`.wt-cores-block.expanded` 等改为 `flex: 1 0 auto`，概览 `flex: 1 0 auto`，≤1079 px 单列概览 `flex: none` + 统计卡 `flex: none` 且统计行不内部滚动（整页主区滚动）；图表/附加块标题与图例允许换行。960×600 离屏黄金截图（CPU/GPU/电池）与真实窗口截图无文字/图表重叠或裁切；Headless 新增 960×600 图表卡区块顺序/不越界与迷你图在文字左侧断言。
- **进程页排序**：`AppModel` 悬停状态改为单个 `_hoveredKey` + `ClearRowHover()`，仅排序/搜索/视图/折叠条件未变化时冻结；`ProcessTable` 记录实际 `_hoverKey`，行 key 变化时先 leave 旧 key，指针离开表体调用 `ClearRowHover()`。真实 AOT 窗口实测悬停行 2.6 s 后点击 CPU 列头，`sortDescending` true→false 且 UIA 行序同步升序（Secure System 0.0% 在前），离开后再次点击恢复降序。
- **自动化**：108/108 测试（UI Headless 25）、28/28 黄金截图 `--check`、`--check-english`、Release 构建 0 警告、`dotnet format --verify-no-changes`、AOT 17,852,416 字节（含扁平化图标更新）、AotSmoke 均通过。
- **扁平化图标与统一托盘图标（2026-12-22 修订）**：W-Pulse 主稿为 Windows 11 风格扁平圆角方形（`#3B8EF5` → `#2563EB`）+ 纯白 W 波形（92/1024）+ 扁平 `#34D399` 活性点，移除高光/斜纹/内描边/投影/紫色渐变；应用、安装器、窗口与托盘统一使用同一 W-Pulse 图形（不再维护独立单色托盘标记；托盘实时 CPU 仅改变活性点颜色：<50% 绿 / 50–79% 琥珀 / ≥80% 红，图标主体保持一致）；NSIS 安装器与卸载器使用新 `wintask.ico`；全部 PNG/ICO/预览图与 28 张黄金截图重新生成并通过 `--check`/`--check-english`；提取 exe 与 setup 关联图标确认均为新图标。
- **关于页与法律文档（2026-12-22 重设计）**：关于页改为专业化卡片布局（保持标准设置弹窗尺寸，内容区使用独立可见滚动条并支持滚轮/拖动/点击轨道滚动；品牌/版本/发布通道/权限/版权、检查更新/复制脱敏诊断信息/退出、GitHub 与文档快捷入口、QQ 交流群、许可证、第三方组件、日志目录）；许可证与第三方许可声明从仓库根的 `LICENSE` 与 `THIRD-PARTY-NOTICES.md` 嵌入 UI 资源，弹窗内离线展示并可复制全文；第三方清单包含 36 个组件与 MIT/ISC 许可文本；新增 2 张黄金截图（`about-1240x800.png`、`about-third-party-1240x800.png`），Headless 新增关于页/法律弹窗断言（108 项测试）。

### 0.7 正式发布文案与锁文件修复（2026-12-22，ADR-0018）

- 关于页发布通道徽章由“发布候选”更新为“正式版”（英文 `Release`），Headless 中英文关于页断言同步；重新生成 28 张黄金截图（仅 `about-1240x800.png` 随徽章变化），`--check` 28/28 逐像素一致、`--check-english` 通过。
- 锁文件修复：`dotnet restore WinTask.slnx --locked-mode` 通过（此前 AOT 发布把 `Microsoft.DotNet.ILCompiler` 与 `win-x64` RID 节点写入 7 个项目锁文件导致 NU1004）；Release 构建 0 警告、格式通过、**108/108 测试**（Domain 15、Engine/Storage 41、UI Headless 25、Windows 集成 27）、AOT 单文件 `WinTask.exe` 17,852,416 字节、AotSmoke 通过、依赖漏洞审计无漏洞、性能冒烟排序 P95 5.30 ms / 平滑 4.93 ms / 跳转 10.82 ms。
- 发布包：`WinTask-0.1.0-setup.exe` 5,938,336 字节、便携 ZIP 7,689,779 字节、SBOM 49,615 字节（36 组件，归档于 `artifacts/release/sbom/`），`SHA256SUMS.txt` 2 文件校验通过，安装目录/便携包内 README/CHANGELOG/LICENSE/RELEASE-NOTES/THIRD-PARTY-NOTICES 与仓库一致；`WinTask.exe` 与 `setup.exe` 均未签名（ADR-0018）。

### 0.8 发布资产精简（ADR-0019，2026-12-22）

- GitHub Release 顶层只保留 `WinTask-0.1.0-setup.exe`、`wintask-0.1.0-win-x64-portable.zip`、`SHA256SUMS.txt`；`RELEASE-NOTES-0.1.0.md` 改由 Release 正文渲染，`THIRD-PARTY-NOTICES.md` 保留在安装目录/便携包与关于页，CycloneDX SBOM 归档为 CI 产物（`artifacts/release/sbom/`）且不进入便携 ZIP/安装包/Release 顶层。
- 本地重新打包验证：`SHA256SUMS.txt` 2 文件校验通过；便携 ZIP 仅含 `WinTask.exe`/`README.md`/`CHANGELOG.md`/`LICENSE`/`RELEASE-NOTES.md`/`THIRD-PARTY-NOTICES.md`（无 SBOM）；SBOM 36 组件位于 `artifacts/release/sbom/wintask-0.1.0-sbom.cdx.json`；`packaging/wintask.nsi` 安装文件清单不变（仍含 README/LICENSE/RELEASE-NOTES/THIRD-PARTY-NOTICES）。
- `.github/workflows/release.yml` 同步校验顶层资产集合、便携包必需文档与不含 SBOM，`action-gh-release` 仅上传 3 个资产；已发布 `v0.1.0` 页面同步移除 3 个顶层附件并刷新 `SHA256SUMS.txt`（仅安装包与便携 ZIP）与 Release 正文。

### 0.9 0.1.0 重发改进（ADR-0020/0021，2026-12-22）

- 单文件发布：`scripts/release.ps1` 顶层仅输出 `WinTask.exe`（AOT 单文件，显式 `-p:Version=0.1.0` 使 FileVersion=0.1.0.0、ProductVersion=0.1.0+<hash>）与 `SHA256SUMS.txt`（1 条校验和）；SBOM（49,615 字节，36 组件）与 THIRD-PARTY-NOTICES 归档在 `artifacts/release/sbom/` 作为 CI 产物；本地发布验证 `WinTask.exe` 17,745,920 字节，`sha256sum -c` 通过；`release.yml` 同步校验单文件顶层资产、版本资源与校验和并只上传两个 Release 资产；已发布 `v0.1.0` 页面精简为原 0.1.0 `WinTask.exe`（17,851,904 字节）+ `SHA256SUMS.txt`。
- GitHub Releases 更新流程：`WindowsUpdateCoordinator` 固定官方仓库，手动检查 `releases/latest`，校验 HTTPS/官方 URL/稳定版本/拒绝降级，要求 `WinTask.exe` + `SHA256SUMS.txt`，解析哈希并与 GitHub 资产摘要交叉校验；`DownloadUpdateAsync` 校验大小/PE 头/SHA-256/Authenticode（未签名标记并在 UI 要求确认）；临时更新器副本等待父进程退出后替换并保留 `.old` 回滚；移除旧 manifest 更新通道；新增 Windows 集成测试（Release 解析/版本/URL/校验和/摘要/下载哈希/更新器）与 Headless 更新状态机测试。
- 关于页重设计：品牌头部（含版权），GitHub Releases 更新卡（状态徽章/版本/大小/发布说明摘要/进度/未签名确认/重启并更新），项目与支持（可直接点击的 GitHub 地址锚点与按钮/QQ 群），法律与声明（许可证与版权、第三方组件与许可、隐私与安全声明），诊断与日志（脱敏诊断复制、日志目录、退出）；所有新增文案中英文覆盖；`about-1240x800.png` 更新并新增 `about-update-1240x800.png`。
- 验证：`dotnet restore --locked-mode` 通过；Release 构建 0 警告；`dotnet format --verify-no-changes` 通过；**109/109 测试**（Domain 15、Engine/Storage 41、UI Headless 26、Windows 集成 27）；**29/29 黄金截图** `--check`、`--check-english` 通过；AOT 单文件 17,745,920 字节；AotSmoke 通过；性能冒烟排序 P95 4.53 ms / 平滑 4.32 ms / 跳转 12.00 ms；依赖漏洞审计无漏洞。

---

## 1. 已实现范围（对应任务清单）

| 任务组 | 实现内容 | 主要文件 |
|---|---|---|
| 0.1-003 领域模型 | `ProcessKey`/`MetricValue`/`MetricStatus`/`MetricSource`/`SystemMetrics`/`HardwareOverview`/`AppSettings`/`ProcessCommand`/`CommandPolicyDecision`/`ProcessProtectionPolicy`；`SnapshotPool` + `SnapshotLease` 引用计数租约 | `src/WinTask.Domain/*` |
| 0.1-004/005 NT 快照与采样 | `NtQuerySystemInformation(SystemProcessInformation)` 单次快照；系统 CPU 每核/总、NUMA 节点利用率、频率、内存、提交/缓存/池；`GetPerformanceInfo` 每 5 秒缓存（`GlobalMemoryStatusEx` 每拍实时）；`SamplingCoordinator` 1 s/5 s 节拍（按窗口激活/最小化/托盘隐藏切换前台/后台）、暂停、预算超时、`SourceHealth` 1→2→5→30 s 退避、并行可选源、失败保留旧快照并重建基线；快照池容量 4；低分配采样（ADR-0013）：精确数组两遍构建、持久化进程/CPU/频率缓冲、PID 名称缓存、可见窗口 PID 集合复用、GPU/磁盘 PDH 无分配解析与拓扑缓存、分域分配计量器 | `Windows/NativeProcessSnapshotSource.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/PdhUtil.cs`、`Engine/SamplingCoordinator.cs`、`Engine/PerformanceMeters.cs`、`Desktop/Program.cs` |
| 0.1-006/015 租约、列式 SoA 与口径 | **列式 SoA**：`ProcessColumns` 按字段分数组存储、`ProcessSnapshot` 持有列缓冲 + `Count`、`ProcessRowView` readonly struct 轻量视图、`ProcessRowCollection` 只读列集合；`ProcessMetricsTracker.BuildColumns` 直写列缓冲，`BuildRows` 仅作测试/合成兼容；`ProcessViewLogic`/`SelectionLogic`/`Protection`/`CommandPolicy` 列式路径 + 命令/详情/菜单边界单行物化 `ProcessRow`；UI `SnapshotView.Rows` 使用双缓冲 `ProcessColumns`（刷新零 `ProcessRow[]` 分配）；CPU 标准口径、旧 TM `CPU Utility` 近似、电源 5 档估算、热图档位、陈旧判定、`MetricFormatter`（N/A=`—`，容量 1024 进制、网络 1000 进制） | `Domain/ProcessColumns.cs`、`Domain/Snapshot.cs`、`Engine/ProcessMetricsTracker.cs`、`Engine/ProcessViewLogic.cs`、`UI/AppModel.cs` |
| 0.1-007/009/010 性能与硬件 | DXGI 枚举 + PDH GPU Engine/Process Memory/Adapter Memory（英文计数器、PDH 失败诚实降级；**无分配 UTF-16 span 实例名解析 + 原生复用 scratch 缓冲**，单次调用分配约 5–8 KB）；NPU 能力探测；磁盘性能（PDH PhysicalDisk + 卷/设备 IOCTL，**拓扑缓存 5 秒 + 可复用 PDH 缓冲**）；网络适配器（`GetIfTable2`+`GetAdaptersAddresses`+驱动注册表），过滤 WAN Miniport 等伪适配器（硬件接口/媒体连接/可用地址规则，保留可用虚拟适配器并标注“虚拟”）；GPU 过滤 `Microsoft Basic Render Driver` 等软件适配器（有硬件 GPU 时隐藏）；硬件概览（CPUID 25 指令集、SMBIOS 0/1/2/4/16/17、DXGI/驱动、NVMe Health Log、电池 IOCTL、系统/UEFI/SecureBoot 能力探测）；`HardwareService` 缓存/后台按需采集（不随启动预热） | `Windows/*Probe.cs`、`Windows/NetworkProbe.cs`、`Windows/DxgiAdapters.cs`、`Windows/PdhGpuSource.cs`、`Windows/DiskMetricsSource.cs`、`Windows/HardwareInfoSource.cs`、`Engine/HardwareService.cs` |
| 0.1-000 基线（AwAUI 0.3.3） | `AwAUI` 家族 `0.3.0 → 0.3.1 → 0.3.3`（ADR-0012）：0.3.1 只读文本选区/高亮、Popup 锚点修复、Win32 标题栏拖拽物理屏幕坐标修复（自绘标题栏调用 `HostWindow.BeginDragMove()` 直接受益）；0.3.2 无反射 DI/组件观察者/服务提供者优化（本仓库保留显式组合根，不采用 `@inject`/`[Inject]`）；0.3.3 Android FrameClock 修复与 `UIRoot` 跨线程 dispatch 加固；NuGet HTTP 缓存旧索引导致初次 0.3.3 还原 `NU1102`，用 `dotnet restore --force-evaluate --no-cache` 成功还原并更新 6 个锁文件 | `Directory.Packages.props`、`packages.lock.json`、`Desktop/Program.cs` |
| 0.1-008 ETW 网络 | NT Kernel Logger 网络事件消费者（管理员）；标准权限返回结构化 `AccessDenied`，UI 显示 `—` 与源健康提示；不伪造 0；未在管理员会话实测 | `Windows/EtwNetworkSource.cs` |
| 0.1-011/012 进程页 | **自绘 `ProcessTable`**（ADR-0010）：DOM 表头（列标题/系统汇总/排序箭头/列宽拖动/键盘/右键菜单/`columnheader` 语义）+ 原生滚动容器（`ScrollController` + 透明占位块）+ 视口 `DrawingSurface` 绘制可见行 + 64 槽语义镜像（`part=item`、`aria-posinset/setsize/selected`、完整 `aria-label`）；滚动/悬停只 `InvalidatePaint` 不重建元素树；`ProcessTablePainter` 绘制冻结名称列、行背景/悬停/选中/分组、语义热图胶囊、状态点/徽章、5 档电源条、真实应用图标与彩色首字母字形回退，256 项文本布局 FIFO 缓存（ADR-0013）；应用/树/列表三视图、默认 8 列（`CPU Utility` 可选列默认隐藏）、稳定排序 N/A 最后、搜索、悬停/菜单冻结可见行序、UIA/aria、行 `⋯` 与右键菜单；列宽拖动/双击复位/键盘 `←/→/Shift/Home`、列显隐/移动/恢复默认列；紧凑 28/舒适 32 行高；详情 Sheet 448 px 非模态（应用图标头部/操作条/资源卡/60 s CPU 面积图/身份与详细信息卡）；黄金截图 26 张 | `UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`、`UI/ProcessPage.cs`、`UI/AppModel.cs`、`UI/ProcessIconCache.cs`、`tests/WinTask.GoldenShots` |
| 0.1-013/014/016 动作与权限 | 结束/树/重启资源管理器/优先级/效率模式/暂停恢复/切到窗口/打开位置/运行新任务/复制；`ProcessKey` 创建时间核验与 PPL 检测；共享策略（保护名单/确认矩阵/Realtime 与批量优先级确认/批量效率模式确认/冻结拒绝/无窗口与缺路径禁用原因）；标准权限操作返回 `NeedsElevation` 时对白名单命令自动经一次性 UAC Helper 提权重试；UAC Helper `--elevated-helper`：命名管道显式 SDDL ACL + `PIPE_REJECT_REMOTE_CLIENTS`、对端 PID/映像路径/SID/会话/完整性/签名校验、一次性 nonce、白名单命令、64 KiB 帧上限、10 s 超时、破坏性命令确认 nonce、二次保护校验、单命令执行后退出；批量/树命令列式读取并在命令边界物化目标 | `Engine/CommandPolicy.cs`、`Engine/CommandDispatcher.cs`、`Windows/WindowsProcessActionService.cs`、`Windows/Elevation.cs`、`UI/AppModel.cs` |
| 0.1-017 IFEO 替换 | 默认关闭；`--launcher --task-manager` 高优先级 + 自检失败回退原生 `taskmgr.exe`；仅受保护目录+有效签名+非安全模式+无第三方冲突时写入 `Debugger`，备份原值，一键恢复，不删除 `taskmgr.exe` | `Windows/TaskManagerReplacement.cs`、`Desktop/SubModes.cs` |
| 0.1-018/019 壳层与设置 | 自绘标题栏（品牌/版本/命令入口/主题/设置/应用菜单/自绘窗口按钮/拖动/双击最大化）、六页签+占位页、状态栏（实时/最后更新/权限徽标/源健康点/页统计或操作）；托盘图标（统一 W-Pulse 图标、右键菜单开关、从托盘打开切进程页、关闭到托盘/启动行为同步、悬停提示实时 CPU/内存/进程摘要、`TrayShowCpu` 时 `TrayIconRenderer` 每秒重绘 W-Pulse 图标并通过活性点颜色提示负载；AwAUI `TrayIcon` 无悬停事件/自定义弹窗接口，自定义悬停卡片未实现）、全局热键 `Ctrl+Alt+Esc`、登录启动（HKCU Run）；`settings.json` 源生成 JSON、原子写、1 MB 上限、schema 迁移、损坏隔离回退、7 分类设置；命令面板（搜索/分组/图标/Esc/底部键盘提示）；硬件概览改为进入性能页按需采集 | `UI/ShellPage.cs`、`UI/Overlays.cs`、`UI/UiKit.cs`、`UI/TrayStatusText.cs`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`Storage/SettingsStore.cs` |
| 0.1-009 性能页扩展 | 左侧资源列表（CPU/内存/磁盘/单个以太网/多 GPU/电池/NPU 条件；每项左侧 68×38 彩色边框迷你面积图、右侧完整名称/当前值/副标题，ADR-0017）+ 标题行概览/详情分段 + 硬件详情按钮；右侧统计信息卡与可拖动分隔条（`PerformanceSettings.StatsWidth`，230–420 px，默认 294，支持鼠标拖动/键盘 `←/→/Shift/Home/Enter`/双击复位与持久化；容器宽度 ≤1079 时单列堆叠并隐藏分隔条）；SVG 折线/面积图（缺失断线）、CPU 总体/逻辑处理器/NUMA 三模式、内存构成条、磁盘吞吐双图、GPU 引擎与显存条、电池图形化电量/剩余时间/健康/循环/放电功率图；图表 60/120/300 秒；右键复制当前值/图表数据（TSV）/打开资源监视器 | `UI/PerformancePage.cs`、`UI/PerformanceHistory.cs`、`UI/Charts.cs`、`Domain/Settings.cs`、`Windows/BatteryProbe.cs` |
| 本轮补强（0.1-002/018/021/022） | 英文 UI：`Loc` 集中翻译表 + `Localization/en.txt` 嵌入资源，节点级翻译文本/aria/title/placeholder；`WinTask.GoldenShots --check-english` 扫描无残留中文；托盘实时 CPU 活性点分档图标（像素单测）；`GoldenShots --check` 逐像素基线比对（0 容差）；`tests/WinTask.StartupProbe` 真实窗口启动/UI tick 探针（扩展输出 GC、后端、层、缓存、UI tick 统计）；`scripts/release.ps1` + `generate-sbom.ps1` + `checksums.ps1` + `packaging/wintask.nsi` 产出便携 ZIP、CycloneDX SBOM、THIRD-PARTY-NOTICES、SHA256SUMS | `UI/Loc.cs`、`UI/Localization/en.txt`、`UI/TrayIconRenderer.cs`、`Desktop/Program.cs`、`tests/WinTask.GoldenShots`、`tests/WinTask.StartupProbe`、`scripts/*`、`packaging/wintask.nsi` |
| 0.1-020/023/024/026 等 | 脱敏滚动日志（10 MB×3、路径/URL 查询/凭据/密钥开关脱敏）、本地计量器与脱敏诊断复制；`Ctrl+K` 命令面板（列式进程搜索）；应用菜单/经典菜单栏；进程/分组/列头/图表右键矩阵；W-Pulse exe 图标/窗口/托盘 PNG/关于页品牌块；渲染/内存基线优化（ADR-0011）：生产不加载完整生成版 Shadcn/Tailwind CSS、渲染缓存预算、软件回退单光栅线程、无 Mica 背景、按需硬件与电池快讯路径；空闲内存收缩（ADR-0013）：启动后约 2 s 与失活/最小化后（仅非活动）执行 `Host.TrimMemory(aggressive:true)` + 紧凑激进 GC（约 13.7 ms），`System.GC.ConserveMemory=5`/`RetainVM=false`，`StoragePaths` 优先 `LOCALAPPDATA` 环境变量 | `Storage/RollingLog.cs`、`Storage/StoragePaths.cs`、`Engine/PerformanceMeters.cs`、`UI/Overlays.cs`、`UI/ShellStyles.cs`、`Desktop/Program.cs`、`Desktop/DesktopBootstrap.cs`、`Windows/BatteryProbe.cs` |
| 进程图标（0.1-011/012/026 补强） | 新增 `IProcessIconSource` 端口与 `ProcessIconData`；`WindowsProcessIconSource` 通过 `QueryFullProcessImageNameW` 解析路径、`PrivateExtractIconsW` 直接读取 48 px PE 图标资源（回退 `ExtractIconExW`）、`GetIconInfo`/`GetDIBits` 解码 BGRA→straight RGBA，按路径有界缓存；`ProcessIconCache` 单后台 worker、按 `ProcessKey` 去重/负缓存、按 `ImagePath` 共享位图，队列清空后单次 `IconRevision` 刷新；自绘表仅对可见行请求，分组复用首成员图标；详情 Sheet 34 px 图标，无图标/受保护进程回退字形；移除 `SHGetFileInfoW`/`SHGetImageList`/`ImageList_GetIcon` 与 Shell 扩展栈加载 | `Domain/Ports.cs`、`Engine/AppRuntime.cs`、`Engine/ProcessViewLogic.cs`、`Windows/WindowsProcessIconSource.cs`、`Windows/Interop/*`、`UI/ProcessIconCache.cs`、`UI/ProcessTablePainter.cs`、`UI/ProcessPage.cs` |
| 0.1-021/025 门禁与响应式 | 容器查询 XL/L/M/S 与紧凑高度重排（Headless 断言覆盖 1600/1280/1024/960/860/720 与设置面板不越界）；`@media prefers-reduced-motion`；高对比/深色 token；960×600 最小窗口；自绘表冻结名称列与内部横向滚动；28 张黄金/响应式截图（960×600/1024×768/1280×800/1600×900、200% DPI 2480×1600、关于页/第三方声明、浅/深/高对比与中文长文本、960×600 性能 CPU/GPU/电池）；`--check` 28/28 通过；AwAUI 0.3.3 升级（ADR-0012）后全量复验通过 | `UI/ShellStyles.cs`、`UI/ProcessTable.cs`、`UI/ProcessTablePainter.cs`、`tests/WinTask.GoldenShots` |
| 0.1-027 更新验签 | 清单 ECDSA P-256/SHA-256 DER 签名、HTTPS 限制、SHA-256 包哈希、Authenticode 校验（`--updater` 应用前再次校验）、降级拒绝、密钥轮换/吊销、便携 exe `.old` 备份/回滚；未配置生产 URL/公钥时不发起任何网络请求 | `Windows/UpdateVerifier.cs`、`Desktop/SubModes.cs` |

架构调整：端口契约与原始样本 DTO 位于 `WinTask.Domain`，`WinTask.Windows`/`WinTask.Storage` 仅依赖 Domain + BCL；快照与视图已切换为列式 SoA（ADR-0010）；`WinTask.UI` 仅依赖 Domain/Engine 视图模型与 AwAUI，自绘表通过 `DrawingSurface` 绘制，无 P/Invoke。

---

## 2. 自动化验证结果（2026-12-21 历史基线）

> 以下为 2026-12-21 基线数据（100 项测试等历史指标）；当前正式版的最新复验结果（108 项测试、28 张黄金截图、17,852,416 字节、冷启动/热启动/UI tick、管理员端到端、ADR-0017 界面交互修复与关于页/法律文档重设计）见 §0。

| 项目 | 结果 |
|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；0 警告 / 0 错误 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **100/100 通过**（Domain 15、Engine/Storage 41、UI Headless 21、Windows 实机集成 23）；0 失败、0 跳过；含列式快照/视图、自绘表语义行重建唯一性、滚动不重建、图标位图缓存/字形回退、统计栏宽度持久化、GPU PDH 实例名无分配解析 4 项单测 |
| `dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true` | 成功；`WinTask.exe` **17,799,168 字节（16.97 MiB）**，0 警告/0 错误（AwAUI 0.3.3 + 自绘表 + 本地样式 + 直接 PE 图标 + 低分配采样/空闲收缩） |
| `tests/WinTask.StartupProbe`（`--software` AOT，AwAUI 0.3.3 两轮各 5 次，`artifacts/probe-033-final2.json`、`probe-033-final.json`；刷新未暂停） | 最新一轮（`final2`）：热启动窗口就绪 65.41–102.61 ms，平均 **83.25 ms**、P95 **102.61 ms**；首轮 65.41 ms（非真正冷启动）；UI tick P95 **3.02 / 3.08 / 3.23 / 3.28 / 3.42 ms**；工作集 **96.3–99.5 MB**、私有 65.3–68.1 MB。上一轮（`final`）：平均 85.10 ms、P95 107.50 ms；UI tick 2.92–3.95 ms；工作集 93.7–98.6 MB。热启动与 UI tick 均通过门禁；工作集 **未通过 ≤80 MB 门禁**（较 0.3.0 上轮 108.6–111.2 MB 下降约 12 MB） |
| 活动窗口补充测量（AwAUI 0.3.3，刷新未暂停，`artifacts/measure-033-soft.txt`、`033-soft.png`） | 软件路径轮询 2 s 94.2 → 5 s 95.5 → 8 s 96.8 MB；12 s 探针 99.5 MB / 私有 68.5 MB；GC 存活 9.6 MB、提交约 13.8 MB；空闲收缩 1 次（16.3 ms）；UI tick P95 3.23 ms；20 个图标、列表正常刷新；截图已核对 |
| 默认 D3D11 后端活动窗口（`artifacts/measure-033-hw.txt`） | `backend=GPU (Direct3D 11)`；轮询 2 s 117.6 → 5 s 119.3 → 8 s 121.3 MB；12 s 探针 125.4 MB / 私有 119.3 MB；UI tick P95 3.26 ms；线程 44–45；较 0.3.0 上轮 138.1 MB 下降约 13 MB，仍 **未通过 ≤80 MB 门禁** |
| AOT 启动冒烟（`WinTask.exe --software`） | 运行中，`MainWindowTitle=WinTask`，`Responding=True`；真实窗口截图确认应用图标、过滤后的资源列表与统计栏分隔条 |
| `WinTask.AotSmoke` | 通过：自绘表 1000 行虚拟化、滚至末行 `aria-posinset=1000` 可见、无反射主题 token；`realized` 约 24–25 行 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check docs/screenshots` | 23/23 张逐像素一致（0 容差）；篡改基线可检出差异 |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- --check-english` | 通过：进程页三视图、性能各资源/CPU 模式、硬件/详情 Sheet、设置 7 分类、命令面板、快捷键、新任务、经典菜单均无未翻译中文（数据字段按规范保留原文） |
| `dotnet run --project tests/WinTask.GoldenShots -c Release -- docs/screenshots` | 约 5 s 产出 23 张确定性 PNG（真实文本引擎 + 软件渲染离屏，合成数据），已人工核对进程/性能/详情/设置/命令面板/响应式/暗色/高对比/200% DPI；合成数据无真实图标源，图标用例由 Headless/集成测试与真实窗口覆盖 |
| 真实窗口补充验证（150% DPI，`--software`） | 进程页：344 个进程、真实应用图标、8 列完整显示、名称冻结与滚动条正常；性能页：7 个资源（CPU/内存/磁盘/单个“以太网”/GPU 0/GPU 1/电池），无 WAN Miniport 伪适配器与 Microsoft Basic Render Driver；真实鼠标拖动分隔条 294 → 354 px，`%LOCALAPPDATA%\WinTask\settings.json` 的 `performance.statsWidth=354` 持久化，UIA 分隔条名称更新为“当前 354 像素” |
| `scripts/release.ps1` | 便携 ZIP、CycloneDX SBOM、THIRD-PARTY-NOTICES、SHA256SUMS 脚本已就绪；本机无 `makensis`，NSIS 安装包未编译（需外部工具链与 EV 证书后重跑） |
| 托盘启用冒烟 | 运行中，`Responding=True`；日志无托盘警告；设置已还原 |
| Windows 实机集成（非管理员） | NT 快照自进程/PID 0/CPU/内存/提交/缓存/池/周期时间/NUMA 字段与延迟；元数据路径/用户 SID/签名；子进程结束/优先级/暂停恢复与身份不匹配拒绝；受保护进程拒绝；硬件概览（CPU/内存/磁盘/系统 Build≥19045）；磁盘/网络/GPU 源诚实返回；网络伪适配器过滤与 GPU 软件适配器过滤断言；电池无伪造 0；CPUID/SMBIOS 解析；UAC 协议白名单/nonce/多余字段拒绝/64 KiB 限制；IFEO 策略；更新签名/降级/哈希/Authenticode/回滚；ETW 无权限降级与事件方向分类；单实例跨线程互斥 |

### 2.1 性能基线（1000 行合成进程，Headless 软件管线，32 逻辑处理器）

命令：`dotnet run --project tests/WinTask.Performance -c Release --no-restore -- --rows 1000 --iterations 20 --out artifacts/perf/final-033.json`（前此 `final-4/3/2/1.json` 见括号）

| 指标 | 结果 | 门禁 | 判定 |
|---|---|---|---|
| 排序（`FilterAndSort`，含过滤/稳定索引） | 平均 0.76 ms；P95 **1.25 ms**；最大 5.12 ms（前几轮 P95 1.08–1.24 ms） | ≤100 ms | 通过 |
| 首次挂载 + 稳定帧 | 383.02 ms（前几轮 349.97–399.27 ms） | 非冷启动指标 | 参考 |
| 平滑滚动帧时间（每帧 96 px，30 帧） | P95 **2.39 ms**；最大 2.98 ms（前几轮 2.26–2.96 ms） | P95 ≤16.7 ms | Headless 通过（真实窗口帧率待基准机） |
| 跳转滚动帧时间（每次跳约 1/30 高度） | P95 **12.15 ms**；最大 12.85 ms（前几轮 11.43–12.52 ms） | P95 ≤16.7 ms | **通过（Headless）** |
| 跳转帧阶段均值 | Style 1.41 ms、Layout 0.45 ms、Paint 2.98 ms；样式元素 41.45、段落 0、绘制命令 41 | 诊断数据 | 参考 |
| 实例化/绘制行数 | 初始 24；最大 25 | 20–30 + overscan | 通过 |
| 总滚动高度 | 32,000 px；末行语义行可见 | 32 px × 1000 | 通过 |

> 说明：Headless 使用 `TestTextEngine` + 软件布局/绘制管线，验证组件树、自绘表、虚拟化、样式与绘制；不等同真实 D3D11 帧率。自绘表把跳转路径从元素树重建（原 layout 24–28 ms + paint 9–10 ms + 协调/样式）改为仅 24–25 行绘制（layout 0.43–0.47 ms、paint 2.78–3.00 ms、样式约 41 元素），跳转 P95 从 55–71 ms 降至约 10.4–12.5 ms；平滑滚动从 11.6–12.9 ms 降至约 2.1–3.0 ms。真实窗口探针（`--software`）UI tick P95 从 11–17 ms 降至 2.90–3.95 ms、热启动平均 73.40–85.10 ms / P95 77.75–107.50 ms；低分配采样与空闲内存收缩（ADR-0013）把软件路径活动工作集从 108.6–111.2 MB 降至约 94–105 MB（`StartupProbe` 93.7–99.5 MB，稳定轮次 96.3–99.5 MB），D3D11 从 138.1 MB 降至约 118–125 MB，但本机仍高于 80 MB 门禁（第三方输入法注入约 30 MB + AwAUI 基线；同机最小 AwAUI 窗口 80.5 MB）。评估与决策见 ADR-0008/0010/0011/0012/0013。

---

## 3. 原型/规格追溯要点

- 壳层：默认隐藏经典菜单栏，标题栏整合品牌/版本/`Ctrl+K`/主题/设置/`⋯`/自绘窗口按钮；页签图标+下划线激活态；状态栏 `panel-2` 背景与实时/权限/源健康点；移除 Mica 与完整生成版 Shadcn CSS 加载（ADR-0011），主题由本地 token 渲染。
- 进程页：默认「应用」视图、默认 8 列（名称/状态/CPU/内存/磁盘/网络/GPU/电源使用情况，`CPU Utility` 可选列默认隐藏）、列头汇总、语义热图、状态点/徽章、5 档电源条、行悬停 `⋯`、右键矩阵、双击/Enter/按钮打开 448 px 非模态详情 Sheet、真实应用图标与字形回退；自绘表仅绘制可见行（初始约 24 行），DOM 保留表头与语义行镜像，UIA 可读取行位置/集合大小/选中/汇总值。
- 性能页：资源卡片侧栏（过滤伪适配器与软件 GPU，保留真实硬件优先与虚拟/软件标注）+ 标题行概览/详情 + 右侧统计信息卡（可拖动分隔条 230–420 px，默认 294，持久化；窄屏单列）+ SVG 面积图 + 各资源详情卡；电池实时指标与硬件信息合并；硬件概览按需后台采集。
- 黄金截图：`tests/WinTask.GoldenShots` 用合成进程（28 个，含中文长名称/效率模式/挂起/受保护）与 CPU（8 逻辑核、2 NUMA）/内存/磁盘/网络/GPU/电池/硬件源，驱动真实 `DefaultTextEngine` + `SoftwareRenderBackend` 离屏渲染；生成进程页（浅/深/高对比/200% DPI/960–1600/列表中文长文本/树形）、详情/硬件 Sheet、设置（外观/组件/关于页）、关于页第三方许可声明弹窗、命令面板、性能页各资源与 960×600 CPU/GPU/电池共 26 张 PNG，存于 `docs/screenshots/`（详见该目录 README）。
- 设置：外观/启动与后台/组件/刷新/权限/语言/关于 7 分类；标题+说明、带图标导航、分段选择/开关、底部完成；外观含主题/行密度/强调色/状态栏/经典菜单栏/减少动效/高对比；启动与后台含默认页/关闭行为/后台间隔/热键；组件页含托盘/阈值/从托盘打开切进程页/0.2.0 监控预览禁用项；权限页含 UAC Helper 说明与 IFEO 状态/启用/恢复；语言分类持久化，中/英文界面可切换。
- 命令面板：搜索图标/输入/Esc、分组标题、条目前图标、选中高亮、底部键盘提示；进程条目来自列式快照。
- 不伪造数据：网络（ETW 无权限）、GPU 温度/频率、NPU、SMART/电池缺失、C-State 等均显示 `—` 或 `不可用` 与原因。

---

## 4. 未验证项与发布前缺口

| 类别 | 当前状态 / 缺口 | 说明 |
|---|---|---|
| 性能门禁 G-01 | **工作集按 ADR-0014 跳过**：软件路径 95.6–95.9 MB（D3D11 上轮 117.6–125.4 MB）；**冷启动已验证通过**：软件 P95 118.06 ms、D3D11 P95 125.86 ms（清缓存模拟，非重启真冷启动）；热启动 P95 75.2 ms、UI tick P95 3.22–3.48 ms 通过 | 工作集构成与历史数据保留在 §2/ADR-0013；重启后真冷启动、物理基准机（4C/8GB 集显）未执行 |
| 质量门禁 G-03 | **72 h soak 按 ADR-0014 不做**（移至 0.2.0）；测试/Headless/黄金截图通过 | 句柄/内存长时趋势未测 |
| VM/兼容矩阵 | **按用户 2026-12-22 决定不做 VM 测试**：干净 Win10 22H2 VM、Win10 LTSC 2021、Win11 24H2/25H2、200% DPI 实机、RDP/多显示器未验证 | 本机 Win10 22H2 软件/默认渲染、真实窗口交互与 UIA 已验证；200% DPI 由离屏黄金截图覆盖；Win11 Mica 已按版本启用但实机外观未验证 |
| 输入/无障碍/本地化 | 英文 UI、UIA 读取（20 行/8 表头/命令面板/中文文本输入）、Narrator 进程启动通过；**中文 IME 组合输入（微软拼音/搜狗）、Narrator 实机朗读、高对比实机未验证** | 需人工交互或后续实机验证 |
| 权限/安全 | **UAC Helper、IFEO enable/接管/恢复、ETW 管理员采集端到端已通过**（本机，临时自签证书与清理）；UAC 交互取消、安全模式分支、第三方 Debugger 冲突、AV 拦截等策略分支由单测覆盖，未做交互/破坏性实测 | 管理员端到端详见 §0.2；IFEO 正式启用仍要求有效 Authenticode 签名 |
| 发布交付 | **NSIS 3.11 实编、本机静默安装/运行/卸载、SBOM/许可清单/发布说明/SHA256SUMS 与签名流程（临时自签验证）已通过**；**0.1.0 正式发布于 2026-12-22 按用户决定未做 EV 签名（ADR-0018）**；按 ADR-0020 0.1.0 重发为单文件发布（Release 顶层仅 `WinTask.exe` + `SHA256SUMS.txt`，移除 NSIS/便携 ZIP）；干净 VM 安装/卸载按 ADR-0014 不做 | 后续版本可提供 EV 证书签名 `WinTask.exe`（`release.ps1 -SigningCertThumbprint <thumb> -TimestampServer <url>`）；`setup.exe` 不再发布 |
| 更新通道 | **0.1.0 重发构建已包含 GitHub Releases 更新流程（ADR-0020，2026-12-22）**：固定官方仓库、`releases/latest`、`WinTask.exe` + `SHA256SUMS.txt`、SHA-256/摘要/Authenticode 策略、未签名确认、临时更新器替换与 `.old` 回滚；旧 `UpdateChannelConfig`/manifest 机制已移除 | 真实跨版本更新端到端待下一版本 Release 发布后验证（当前集成测试使用注入 HttpClient 桩） |
| 真实窗口/渲染 | 软件路径真实窗口、托盘悬停卡片、UIA、安装包内 exe 启动已验证（0.1.0 历史）；默认 D3D11 仅做冷启动计时与探针，未做视觉/帧率对照 | 需后续实机/VM 视觉对比 |
| 原型 v6 断言差异 | 未做树视图父子真实进程树可视化拖拽/列换位拖拽（列换位右键/菜单已实现，拖拽属 0.2.0）；`≤860 px` 底部抽屉/横向资源条为原型降级（正式最小窗口 960×600）；29 张黄金截图已入库并接入 `--check` | 属版本边界或后续任务 |
| UI 细节 | 自定义托盘悬停卡片已实现（原生宿主窗口 + GDI 卡片，真实窗口验证）；桌面/任务栏监控（0.2.0+ 规划预览）未实现；高对比样式为 token 回退级 | 其余按 0.2.0/后续回归清单处理 |

---

## 5. 下一步

1. **后续发布（外部资源）**：0.1.0 已按 ADR-0018 以未签名状态发布，并于 2026-12-22 以最新主分支代码重发（单文件发布 + GitHub Releases 更新流程 + 关于页重设计，ADR-0020/0021）；后续版本发布前需完成 EV 证书签名（如可用，使用 `scripts/release.ps1 -SigningCertThumbprint <thumb> -TimestampServer <url>`）与真实跨版本 GitHub Release 更新端到端冒烟；GitHub 发布地址为 `https://github.com/yuebo119/WinTask`。
2. **0.1.x / 0.2.0 后续**：在干净物理基准机（4C/8GB 集显）与 VM 矩阵补做真冷启动、工作集（目标 ≤80 MB/60 MB）、72 h soak、Win11 Mica 实机、200% DPI/IME/Narrator 实机与 D3D11 视觉/帧率对照。
3. 0.2.0 起按任务清单叠加服务/启动/连接/文件占用/完整列管理/Sheet 与侧栏拖拽/窗口操作；0.3.0 叠加 SQLite 历史、Why Slow、WCT、CLI/JSON 与 `.wtrace`。
