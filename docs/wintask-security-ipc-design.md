# WinTask 安全与权限 / IPC 设计

**威胁模型、提权 Helper、进程动作保护、IFEO、更新与日志安全**

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.5（2026-12-26，Catalog 签名校验补齐（ADR-0048）：共享文件信任校验器先验证内嵌 Authenticode，仅无内嵌签名且允许时回退 Windows Catalog（SHA-256→SHA-1）；进程元数据/详情/启动项识别 Catalog 签名，更新/更新器/IFEO/受保护服务/提权对端保持 embedded-only 严格边界；内嵌签名无效不被 Catalog 覆盖） |
| 产品 | WinTask（开发期统一名称；对外公开品牌待商业化前再评估） |
| 适用范围 | 0.1.0–0.3.0 实现级威胁模型与设计；0.4+ 预留 |
| 关联文档 | `docs/wintask-architecture-design.md`、`docs/wintask-task-list.md`、`docs/wintask-metrics-spec.md`、`docs/wintask-ui-ux-spec.md`、`docs/wintask-context-menu-spec.md`、`docs/wintask-layout-and-drag-spec.md`、`docs/wintask-test-performance-plan.md` |
| 原则 | 默认标准权限；按次提权；不装服务/驱动；默认离线、零遥测；日志脱敏；失败不伪造、不重试破坏性操作 |

---

## 0. 安全目标与边界

### 0.1 安全属性

1. **默认不可越权**：默认中等完整性，不自动提权；只有明确动作经 UAC 才获得管理员能力。
2. **按次、单命令、可审计**：提权 Helper 每次只执行一条白名单命令，执行后退出，审计留痕。
3. **不伪造、不越权**：标准权限不可见的数据显示 `—`/N/A，不伪造 0，不默认提权。
4. **可恢复、可卸载**：不删除 `taskmgr.exe`；IFEO 替换可一键恢复；卸载清理。
5. **供应链与更新**：GitHub Releases 官方 HTTPS + `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode（可选 EV 签名）；启动延迟检查可配置、关于页可手动检查；失败即拒并保留旧版，更新器失败回滚。
6. **零遥测与隐私**：默认不联网（仅可配置的启动更新检查与手动更新访问 GitHub Releases）；日志脱敏、不记录命令行/用户名/URL 参数/完整路径；历史/转储仅本地。

### 0.2 威胁模型

**资产**：进程身份与操作权限、系统设置（IFEO、服务、启动项）、用户凭据（不落盘）、历史数据、更新通道。

**信任边界**

| 边界 | 说明 | 主要威胁 |
|---|---|---|
| 外部网络 | 仅官方更新站点 HTTPS | 中间人、重放、恶意更新包 |
| 提权边界 | 标准用户进程 → UAC → 管理员 Helper | 伪造调用者、任意命令执行、参数注入 |
| 同机进程 | 其他用户/低完整性进程 | 管道/命名对象抢占、命令行窥探、日志读取 |
| 本地文件 | 设置、日志、历史、导出包 | 篡改、DLL 劫持、日志泄露 |
| 系统对象 | 进程、服务、注册表、IFEO | 误杀关键进程、覆盖第三方 Debugger、破坏系统 |
| 更新产物 | `WinTask.exe`、`SHA256SUMS.txt`、SBOM、可选 Authenticode 签名 | 伪造校验和/签名、降级、篡改 |

**典型攻击场景**

1. 同机低完整性进程试图冒充主进程连接提权管道，让 Helper 执行危险命令。
2. 恶意进程抢占命名管道或读取审计日志/导出包中的敏感字段。
3. 伪造/篡改更新包、校验和或 Release 资产，诱导 WinTask 替换为恶意版本。
4. 用户误操作结束关键进程；或恶意脚本通过运行新任务/替换 TM 扩大权限。
5. 第三方安全软件把 IFEO/替换机制误判为恶意行为。

**对抗设计**：显式 ACL + 调用者多因素校验、命令白名单、结构化校验、签名校验、关键进程硬保护、日志脱敏、默认关闭高危功能、可恢复。

---

## 1. 权限模型

### 1.1 完整性与身份

- 默认中等完整性（Medium IL）；不默认管理员；按次 UAC；可选“以管理员身份重启”（设置/菜单）。管理员重启先保存设置，再以 `Verb=runas` 与 `--elevated-restart` 启动新实例；新实例等待旧实例释放单实例互斥锁后接管并持有守卫；仅在新进程成功创建后关闭旧实例；用户取消 UAC（Win32 1223）时旧实例继续运行并提示，不改变当前权限。
- 进程身份统一用 `ProcessKey = (uint Pid, long CreationTime100ns)`，所有操作/审计/选择/历史用复合身份，防 PID 复用误判。
- 标准权限可读：本用户进程、NT 快照大部分字段、PDH GPU/NPU/磁盘、SMBIOS、IP Helper 适配器信息、NVMe Health Log/ATA SMART 标准 IOCTL（设备/权限可得时）、电池 IOCTL。
- 需要管理员：结束其他用户/管理员进程（按次 UAC Helper）、服务写操作、HKLM 启动项、跨用户句柄/模块、ETW 每进程网络、IFEO 写入、全量连接断开、深挖/转储/WCT/UAC 虚拟化（0.3.0 已实现）；服务/启动项/连接/高级进程操作在主进程内直接调用对应 Win32 API，权限不足返回结构化 `NeedsElevation` 并提示在“设置 → 权限”以管理员身份重启后重试；磁盘 SMART/健康在设备或权限不支持时显示 `—` 与原因，不自动提权。
- 不可得：跨用户命令行/签名/模块、SMART/健康不可得字段（按需读取，失败 `—`，不伪造 0）。

### 1.2 权限动作分级

| 级别 | 动作 | 权限 | 确认 |
|---|---|---|---|
| L0 | 查看/搜索/排序/复制、命令面板/设置/主题、托盘与热键开关 | 标准权限 | 否 |
| L0.5 | 本用户普通进程结束/优先级/效率/暂停、运行新任务（标准权限 CreateProcess）、切换到窗口、打开文件位置 | 标准权限（本用户进程） | 单进程否；批量/树是；运行新任务通过输入对话框 |
| L1 | 结束其他用户/管理员进程、设置跨用户属性 | 管理员（按次 Helper） | 按 7.1 矩阵 |
| L1.5 | 服务启停/启动类型、启动项禁用/删除、断开连接、句柄/模块深挖 | 管理员（按次 Helper） | 删除/断开二次确认 |
| L2 | 写 IFEO（替换 TM）、更新替换 | 管理员（按次 Helper）/ 用户确认的更新器 | UAC + 自检/签名校验 |

### 1.3 关键进程硬保护名单

直接拒绝结束/暂停/改优先级；PPL 受保护进程直接拒绝；冻结进程拒绝暂停/恢复；`Realtime` 需确认。

| 名称 | PID/说明 | 处理 |
|---|---|---|
| System Idle Process | 0 | 硬拒绝 |
| System | 4 | 硬拒绝 |
| Secure System | 受保护 | 硬拒绝 |
| Registry | 系统保护进程 | 硬拒绝 |
| Memory Compression | 内存压缩 | 硬拒绝 |
| smss | 会话管理器 | 硬拒绝 |
| csrss | 控制台服务 | 硬拒绝 |
| wininit | 登录进程 | 硬拒绝 |
| services | 服务控制管理器 | 硬拒绝 |
| lsass | 安全机构 | 硬拒绝 |
| winlogon | 登录管理 | 硬拒绝 |
| dwm | 桌面窗口管理器 | 硬拒绝 |
| WinTask 自身 | 本应用 | 硬拒绝 |
| 其他 PPL | 受保护进程 | 硬拒绝 |
| svchost / explorer / 其他系统进程 | 普通系统进程 | 允许，但需确认；explorer 有“重启资源管理器” |

- 判定方式：快照进程属性 + `IsProtectedProcess`（PPL）能力探测；保护名单内置并带版本；列表变更需测试确认。
- 操作前校验 `ProcessKey` 创建时间；已退出/被替换的进程不执行，返回结构化错误。

---

## 2. 提权 Helper（`--elevated-helper`）

### 2.1 进程模型

- 同一 `WinTask.exe` 子模式；无常驻服务；每次需要提权时由系统 UAC 启动。
- 只接受白名单命令；执行一条命令后退出；不驻留、不监听、不保存状态。
- 主进程（标准权限）创建命名管道服务端；Helper（管理员）做客户端连接。

### 2.2 IPC 通道

**管道名**：`\\.\pipe\WinTask.Helper.<sessionId>.<nonce>`

- `sessionId`：当前交互会话标识；`nonce`：每次提权请求生成的随机数。
- 属性：`PIPE_REJECT_REMOTE_CLIENTS`（拒绝远程/SMB）；消息模式；显式 SDDL：

```text
D:P(A;;GA;;;<currentUserSID>(OW,ND,NL));(A;;GA;;;SY);(A;;GA;;;BA)
```

- 主进程端：监听管道、校验客户端；Helper 端：连接并认证。
- 消息限制：单条 ≤64 KiB；总连接一次；超时（默认 10 s；转储/WCT 等高级诊断在主进程内按各自超时执行并单独确认）。

### 2.3 调用者校验（多因素）

Helper 收到命令前，主进程端/Helper 端共同校验：

1. 客户端 PID：`GetNamedPipeClientProcessId`，打开进程句柄。
2. 映像路径：必须是受保护目录中的 `WinTask.exe`（绝对路径，无 `..`/可写目录）。
3. Authenticode 签名：有效、链完整、与已发布签名一致（不依赖路径哈希）。
4. 用户 SID：客户端令牌用户 SID == 请求用户 SID。
5. 会话 ID：等于当前交互会话。
6. 完整性级别：客户端进程必须为高完整性（提权 Helper）；不匹配拒绝。
7. 一次性 nonce：Helper 启动参数中的 nonce 与管道名/请求一致；已用 nonce 拒绝。

- 任一校验失败：拒绝、记录脱敏审计、返回结构化错误；不执行命令。
- 不依赖环境变量/可写目录传递敏感信息；nonce 可放在启动参数（同一用户可见），但校验仍包含 PID/签名/会话/完整性。

### 2.4 协议与命令白名单

**消息头**（固定）

```text
{
  "protocolVersion": 1,
  "commandId": "end-process",
  "requestId": "uuid",
  "nonce": "hex",
  "payload": { "processKey": { "pid": 1234, "birth": 9876543210 }, "options": {...} }
}
```

- `protocolVersion`：协议版本；不匹配拒绝。
- `payload`：只接受白名单字段；多余字段拒绝。
- 响应：`{ "requestId": "...", "ok": true/false, "errorCode": "...", "stage": "...", "nativeCode": 0 }`。

**0.1.0 白名单命令**

| commandId | 参数 | 说明 |
|---|---|---|
| `end-process` | `processKey` | 结束单个进程 |
| `end-process-tree` | `processKey` | 结束进程树（用户确认后发起） |
| `set-priority` | `processKey`, `priorityClass` | 设置基础优先级 |
| `set-efficiency-mode` | `processKey`, `mode` | 效率模式（支持平台） |
| `suspend` / `resume` | `processKey` | 暂停/恢复（冻结进程拒绝） |
| `restart-explorer` | 无 | 结束并重启 `explorer.exe`（仅资源管理器，确认后执行） |
| `taskmanager-enable` | 无 | 写入 IFEO（启用替换，UAC+自检） |
| `taskmanager-disable` | 无 | 恢复 IFEO/删除本应用 Debugger 值 |

- 高级进程操作（CPU 亲和性、I/O/内存优先级、CPU 集）与窗口操作由主进程直接调用 Win32 API（受保护进程置灰、权限不足返回结构化错误并提示管理员重启），不新增 Helper 命令；Helper 白名单当前固定为以上 7 条进程命令 + IFEO 子命令。

- **确认绑定**：破坏性命令（批量结束、进程树、重启资源管理器、服务/启动项写、断开连接、转储）必须在 UI 确认后携带一次性确认 nonce/requestId；Helper 校验该 nonce 与命令参数一致，拒绝未经确认的调用。
- **Helper 二次校验**：Helper 内重新读取目标身份/保护名单/PPL/冻结状态/进程树成员与 `Realtime` 标志；不信任主进程快照；命中保护名单直接拒绝。
- **运行新任务**：标准权限 `CreateProcessW` 由用户明确输入程序/参数，不自动提权、不通过 shell 拼接；日志不记录命令行；需要管理员时仅通过“以管理员身份重启”或 UAC 明确路径，不开放任意提权命令。

**禁止**

- 任意路径/命令行/脚本参数；`ShellExecute` 任意程序；写注册表任意位置；删除文件任意路径。
- 服务/启动项/连接/文件占用/高级诊断当前不经 Helper 提权：直接调用系统 API，权限不足返回结构化错误并引导管理员重启；若未来改为 Helper 命令，必须先扩展白名单与协议版本并更新本文档。

### 2.5 执行与错误

- 单命令、单连接、执行后退出；不自动重试破坏性操作；失败返回结构化错误码 + 阶段 + 原生码（不泄露系统堆栈原文）。
- 超时：默认 10 s；超时终止 Helper，返回部分/失败；UI 区分有效/估算/不可用/过期。
- 参数校验失败、白名单外、`ProcessKey` 无效、目标已退出、保护名单命中：分别返回错误码，UI 给可读解释。
- 审计日志：时间、commandId、目标 `ProcessKey`（PID+创建时间）、结果、错误码；不记录命令行/路径/参数敏感值。

---

## 3. 进程动作安全

- **身份核验**：操作前用快照/重新查询校验 `ProcessKey`（PID + 创建时间）；不匹配则视为目标已变化，拒绝或刷新确认。
- **关键进程**：见 1.3 硬保护名单；PPL 直接拒绝。
- **冻结进程**：拒绝暂停/恢复；UI 提示“进程已冻结”。
- **Realtime**：需用户确认；默认不允许自动设置。
- **结束前影响预览**：批量/进程树/跨用户进程显示进程名/PID/用户/资源影响；不暴露命令行/路径等敏感字段（预览按 7.1 矩阵脱敏）。
- **不误杀**：不将窗口/分组标题作为动作目标；批量动作按 `ProcessKey` 去重；关键进程硬拒绝。
- **TOCTOU**：所有破坏性操作在 Helper 内再次校验 `ProcessKey` 与白名单，不直接信任主进程快照。
- **窗口/路径动作**：`切换到窗口` 校验窗口 PID/创建时间，仅置前可见窗口；`打开文件位置` 仅接受快照中的规范化可执行路径（缺失/`—` 置灰），不拼接任意命令行；复制内容不写日志。
- **右键/命令面板/菜单一致性**：所有入口共享同一命令策略、确认矩阵与禁用原因；命令面板不能绕过权限/保护校验。

---

## 4. 任务管理器替换（IFEO）安全

### 4.1 状态

- 默认关闭；设置中一键启用/恢复；卸载自动恢复；安全模式不启用。

### 4.2 启用流程

1. 用户在设置中确认开启 → 系统 UAC → 提权 Helper 执行 `taskmanager-enable`。
2. Helper 自检：
   - `WinTask.exe` 位于受保护目录（Program Files / Program Files (x86) / Common Program Files），文件签名有效；
   - `--launcher --task-manager` 子模式可执行（可自检不实际启动）；
   - 目标路径存在、无尾随参数注入、路径规范化。
3. 检查注册表 `HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\taskmgr.exe`：
   - 若已有 `Debugger` 值且不属于 WinTask → 拒绝并说明冲突，不覆盖；
   - 若已有组策略/企业策略 → 拒绝；
   - 记录/备份原值（若存在）。
4. 写入 `Debugger = "<ProgramFiles>\WinTask\WinTask.exe" --launcher --task-manager`（引号与参数规范）。
5. 不删除/不改名 `taskmgr.exe`；不向受保护目录写入；不修改系统文件。

### 4.3 Launcher 行为

- `--launcher --task-manager`：启动 WinTask 主窗口，设 `HIGH_PRIORITY_CLASS`，并：
  - 检查自身完整性与签名；
  - 若自检失败/文件缺失 → 回退启动原生 `taskmgr.exe`；
  - 正常启动后显示 WinTask；不静默退出。
- 冲突/AV 提示：设置与帮助说明可能被安全软件标记；提供恢复/热键替代（`Ctrl+Alt+Esc` 可配置，但替换 TM 默认关闭）。

### 4.4 恢复与卸载

- 恢复：Helper 删除/还原原 `Debugger` 值；启动原生 `taskmgr.exe`。
- 卸载：卸载器调用恢复；不残留 IFEO 值；不删除系统文件。
- 验证：启用/恢复/卸载/安全模式回退、第三方 Debugger 冲突拒绝、AV 拦截说明。

---

## 5. 更新与安装安全

### 5.1 更新来源与签名（ADR-0020 / ADR-0031）

- 发布模型：GitHub Release 顶层仅发布 NativeAOT 单文件 `WinTask.exe` 与 `SHA256SUMS.txt`；EV Authenticode 证书可用时用于签名 `WinTask.exe`。
- 更新发现：请求官方仓库 `https://github.com/yuebo119/WinTask` 的 `releases/latest`（`https://api.github.com/repos/yuebo119/WinTask/releases/latest`）；固定 HTTPS 官方仓库，忽略 draft/prerelease，仅接受稳定版本且拒绝同版本/降级。支持关于页“检查更新”手动触发，以及“设置 → 更新”配置的启动后延迟检查（默认开启、延迟 5/15/30/60 秒默认 15 秒，可关闭）；启动检查失败静默、不弹警告。启动检查发现新版本时不再弹出模态对话框，而是把标题栏版本号变为“更新 vX.Y.Z”入口；点击开始下载并显示百分比，下载完成后变为“重启更新”，点击由临时更新器替换并自动重新启动（签名更新直接重启；未签名更新仍需在提醒中明确确认）。手动检查仍显示 Toast 与关于页/更新页状态。
- 资产约束：仅接受该 Release 中名为 `WinTask.exe` 与 `SHA256SUMS.txt` 的资产，且下载 URL 必须位于 `https://github.com/yuebo119/WinTask/releases/download/<tag>/` 且 tag 与 Release 的 `TagName` 一致、`Version` 与 `TagName` 稳定 SemVer 一致；`SHA256SUMS.txt` 必须包含且仅包含一条有效的 `WinTask.exe` SHA-256；若 GitHub API 提供资产 `digest`（`sha256:`）必须与之一致。
- 完整性：下载后校验大小（≤256 MB）、PE 头、SHA-256；仅内嵌 Authenticode 有效才接受为“签名”（更新/更新器不使用 Catalog 校验替代），未签名则标记为未签名构建并要求用户在关于页/更新提醒中明确确认后安装，签名无效直接拒绝。EV 签名普及后未签名更新将不再提供。
- 旧版更新清单（ECDSA manifest/`UpdateChannelConfig`）及 `scripts/update-channel.ps1` 已移除；0.1.0 重发构建已包含 GitHub Releases 更新流程（2026-12-22），启动检查与更新流程加固见 ADR-0031（2026-12-23）。

### 5.2 校验与安装

1. 检查 Release → 校验版本、TagName 与官方 URL/tag 归属 → 读取 `SHA256SUMS.txt` 并交叉校验 GitHub 资产摘要 → 下载 `WinTask.exe` → 校验大小/PE 头/SHA-256/Authenticode 策略。
2. 任何一项失败：拒绝更新，保留旧版本；不回退到不完整状态；超时/取消/离线不改动当前安装。
3. 安装：当前 exe 复制到 `%LOCALAPPDATA%\WinTask\updates\updater\WinTask-updater.exe` 作为临时更新器，带包路径/目标路径/期望 SHA-256/父 PID 启动；等待旧进程退出后更新器再次校验哈希与签名策略，替换目标并保留 `.old` 备份；启动新版本后 5 秒健康窗口（存活或正常退出视为成功并删除 `.old`，否则回滚并重启旧版）；任何早期校验/替换失败在更新器模式下重新启动旧版本。标题栏 “重启更新” 仅在 Ready 阶段出现，点击后设置 Installing 状态并退出旧进程；更新器在后台完成替换和新版本重启，不要求用户再次操作。
4. 目标目录不可写时直接拒绝并提示手动替换；不自动提权、不静默安装、不上报遥测；启动更新检查仅访问 GitHub Releases 公开元数据与 `SHA256SUMS.txt`，可在设置关闭。
5. 发布物：单文件 SHA-256 公开在 `SHA256SUMS.txt`；SBOM/第三方声明由 CI 产物归档；更新检查与下载只访问 GitHub 官方域名。

---

## 6. 日志、隐私与本地数据

### 6.1 日志

- 路径：`%LOCALAPPDATA%\WinTask\logs`；普通日志 10 MB × 3 滚动；提权审计日志保留 30 天。
- 文件权限：仅当前用户/管理员；不继承可写共享。
- 禁止记录：命令行、用户名、URL 参数、完整文件路径、进程参数敏感字段；只记时间、动作、目标 `ProcessKey`、结果、错误码。
- 诊断信息：关于页可“复制脱敏诊断信息”（含权限、源健康与计量摘要，不含命令行/路径/URL）；日志仅本地滚动保存，不提供自动上传。

### 6.2 崩溃转储

- 进程转储仅写入用户选择/默认用户目录并需确认，不自动重试、不自动上传；崩溃转储本地保存，默认不联网。

### 6.3 零遥测

- 零遥测：不采集/不上报使用数据或设备标识；默认外部连接仅为可配置的启动更新检查（仅 GitHub Releases 公开元数据与 `SHA256SUMS.txt`，可在设置 → 更新关闭）与手动更新检查/下载；进程转储与历史/诊断只本地。
- 测试：离线运行（关闭启动检查/无手动操作）期间无外联；更新检查只访问 GitHub Releases；下载仅在用户确认后发生。

### 6.4 本地存储

- 设置 JSON（`%LOCALAPPDATA%\WinTask\settings.json`）与列/窗口偏好：仅当前用户 ACL；原子写、schema 版本、大小上限（≤1 MB）、损坏回退默认并保留损坏副本；不含凭据；13 分类设置与规则文件 `rules.json` 均采用原子写。
- 历史（0.3.0）：SQLite 位于 `%LOCALAPPDATA%\WinTask\history\`；仅当前用户 ACL；查询连接只读；导出包 SHA-256 校验；默认脱敏命令行/用户/路径等字段（`--no-redact` 可关闭）；`.wtrace` 为 ZIP + `manifest.json` + `history.db`。
- `.wtrace` 导入安全：仅读取固定条目 `manifest.json`/`history.db`（不按条目路径解压，避免 ZIP 路径穿越）；manifest ≤1 MB，校验 `formatVersion`/`schemaVersion` 与数据库 SHA-256；导入副本规范为 DELETE 日志模式后只读打开并校验 `frames` 表；不执行包内任何代码。解压后数据库体积上限与恶意触发器/视图加固列为后续安全加固项。
- 清理策略：仅删除严格白名单内的过期临时文件（`settings.json.tmp-<GUID>`、`rules.json.tmp-<GUID>`、`e_sqlite3.dll.<GUID>.tmp`）与仅含自有文件的旧哈希目录；支持启动/退出/定时/仅手动策略，后台执行、失败跳过，不触碰历史/导出/设置/日志/其他用户文件。
- 单文件内嵌 SQLite：`e_sqlite3.dll` 作为资源嵌入 exe，首次使用按 SHA-256 校验后释放到 `%LOCALAPPDATA%\WinTask\native\<sha256>\` 并预加载；临时文件写入 + 校验 + 原子替换，损坏自动重写，加载失败返回结构化错误并降级历史功能。
- 临时导出：用户目录临时文件，删除/失败清理；不写 Program Data 公共可写位置；诊断信息不含用户名/路径/命令行/网络地址。
- 隐私字段：SMBIOS 序列号脱敏、MAC/IP 仅本地显示不写日志；历史导出默认脱敏；全局命令面板仅索引本地内存/已加载数据，连接端点、路径等显示遵循“显示敏感信息”脱敏，不写日志、不联网。

### 6.5 托盘、热键、登录启动与单实例

- 托盘/全局热键/登录启动均为可选，默认不写开机启动项；启用时只写 HKCU Run 或启动文件夹（用户可见/可撤销），不写 HKLM。
- 全局热键 `Ctrl+Alt+Esc` 注册失败/冲突时提示并保留应用菜单入口，不静默失败。
- 单实例通过每用户命名互斥/管道校验会话与用户 SID；二次启动只唤醒已有窗口，不接受外部任意命令。
- 命令面板/应用菜单/经典菜单/右键菜单统一走同一命令策略与确认矩阵；设置对话框校验输入范围，不持久化任意未校验字段。

---

## 7. 0.2.0 / 0.3.0 安全边界（已实现）

### 7.1 0.2.0（服务/启动项/连接/文件占用）

- 服务：SCM 启停/重启/暂停/恢复、启动类型、删除；受保护服务/自身硬拒绝，删除/停止/重启需确认；权限不足返回结构化 `NeedsElevation` 并提示管理员重启；不经 Helper。
- 启动项：HKCU/HKLM Run、启动文件夹、应用包任务、计划任务启停/删除；删除/禁用需确认，应用包仅禁用；HKLM/全用户项权限不足返回结构化错误并提示管理员重启。
- 连接：IPv4 TCP 断开需确认；IPv6/UDP 拒绝并说明；2 s 刷新、隐藏系统连接与按应用分组；断开在主进程内调用 `SetTcpEntry`。
- 文件占用：Restart Manager 优先，批量失败二分隔离；`--file-handle-scan` 单文件 exe 辅助子模式按卷序列号+文件 ID 扫描兜底（过滤非磁盘对象、15 s 超时终止、流式部分结果）；只读查询，不修改文件。
- 高级进程操作（亲和性/I/O/内存优先级/CPU 集）与窗口操作在主进程内调用系统 API，受保护进程置灰，权限不足提示管理员重启；不新增 Helper 命令。

### 7.2 0.3.0（历史/Why Slow/WCT/签名哈希/CLI/MCP/清理/更新）

- 历史导出 `.wtrace`：ZIP + manifest + SQLite + SHA-256；默认脱敏，导入固定条目读取、版本/哈希校验并只读打开副本（详见 6.4）；本地完成。
- WCT：`OpenThreadWaitChainSession`/`GetThreadWaitChain`，2.5 s 超时与结构化错误（权限不足/超时/进程退出），不常驻。转储：`MiniDumpWriteDump`，校验身份/路径、不覆盖、不自动重试、仅写入用户选择/默认用户目录并需确认；UAC 虚拟化查询/切换需确认，权限不足结构化提示。
- 签名/哈希（ADR-0048 补齐 Catalog）：共享 `WindowsFileTrust` 先在后台验证内嵌 Authenticode（`WinVerifyTrust`）；内嵌签名无效/不受信任直接判无效，不以 Catalog 覆盖；仅当无内嵌签名（`TRUST_E_NOSIGNATURE` 等）且调用方允许时回退 Windows Catalog：`CryptCATAdminAcquireContext2`（SHA-256，必要时 SHA-1）→ `CryptCATAdminCalcHashFromFileHandle2` → `CryptCATAdminEnumCatalogFromHash` → `CryptCATCatalogInfoFromContext` → `WinVerifyTrust(WTD_CHOICE_CATALOG)`；匹配目录但校验失败判无效，无目录判未签名，API 不可用判不可用；所有 CATADMIN/CATINFO/文件句柄释放。进程元数据/详情/启动项/常规签名默认允许 Catalog；更新校验与更新器、GitHub Release 下载包、IFEO 启用与受保护签名、受保护服务可执行文件、提权 Helper 对端校验固定 `allowCatalog:false`（仅内嵌签名有效才可信）。仍用 CNG SHA-256 计算文件哈希；外部哈希信誉查询尚未实现（未默认联网）。
- CLI/JSON（`WinTask.exe --cli` 子模式）：只读命令（processes/performance/services/startup/history/diagnosis/version）与导出（history csv/json/wtrace、diagnosis csv/json）；固定 `schemaVersion=1` 信封；默认脱敏、存在文件需 `--overwrite`、临时文件原子替换；不暴露凭据；`--lang zh|en|system`。
- MCP（默认关闭）：JSON-RPC 2.0 只读，白名单 4 工具（`list_processes`/`get_performance`/`query_history`/`get_diagnosis`）；同用户命名管道（`PipeOptions.CurrentUserOnly`，单客户端，64 KiB 行上限，默认 5 s 超时）；需在设置中开启，下次启动监听；字段过滤、无写工具、不对外暴露端口。
- 启动更新检查与更新器：默认延迟 15 s 检查 GitHub Releases 稳定版（可配 5/15/30/60 s 或关闭；失败静默；取消记住版本）；下载前校验版本/TagName/资产 URL tag 归属；下载后校验大小/PE 头/SHA-256/Authenticode 策略；更新器等待旧进程退出 15 s、再校验哈希/签名、替换并保留 `.old`，5 s 健康窗口失败回滚并重启旧版；不自动提权、不上报遥测。
- 清理策略与内嵌原生库：见 6.4；启动清理在窗口就绪后约 1.5 s 后台执行，不阻塞启动。
- 分组只读数据源（ADR-0050）：`PdhWorkUnitSource` 仅读取标准权限可用的 PDH `Work Unit` Host/App Owner Process ID，`IsProcessCritical` 复用元数据查询句柄；均为只读公开 API，不新增权限、提权、服务、驱动、COM/WinRT 或日志字段；源失败按每源预算/健康退避降级回退包/树/路径，绝不伪造 0；owner/宿主 Pid 仅用于当拍身份解析与诊断，不作为永久权限或身份凭据；组键仅内部/UI 折叠使用，不写入日志、复制文本或详情显示。

### 7.3 接口安全原则

- 所有跨边界接口（管道、CLI、MCP、导出包、历史查询）都有版本、长度上限、超时、结构化错误、白名单字段、审计。
- 任何跨用户/写操作必须再校验 `ProcessKey`/目标 ID + 用户确认；不因 UI 快照变化而误操作。

---

## 8. 分发与部署安全

- 发布模型：GitHub Release 仅提供单文件 `WinTask.exe` 与 `SHA256SUMS.txt`；无需安装、不默认注册服务/驱动、不写系统目录；EV Authenticode 证书可用时用于签名 `WinTask.exe`。
- 更新替换：临时更新器复制到 `%LOCALAPPDATA%\WinTask\updates\updater\`，等待旧进程退出并校验后替换；目标目录不可写直接拒绝并提示手动替换；不自动提权。
- 反恶意/反劫持：不从可写目录加载原生库；内嵌 `e_sqlite3.dll` 校验 SHA-256 后释放到当前用户目录；`CreateProcess` 使用绝对路径与身份校验。
- 卸载：删除 `WinTask.exe` 即卸载；`%LOCALAPPDATA%\WinTask` 下设置、日志、历史与原生库缓存需手动删除；IFEO 替换可通过设置一键恢复，不删除 `taskmgr.exe`。

---

## 9. 安全验收（对应测试计划）

| 验收 | 判据 |
|---|---|
| 默认权限 | 标准用户默认不提权；不可用数据 `—`/N/A；无伪造 0 |
| Helper 调用者校验 | 伪造 PID/路径/SID/会话/完整性/nonce 全部拒绝；白名单外命令拒绝 |
| Helper 协议 | 超大消息/超长字段/版本不符拒绝；单命令执行后退出；超时终止 |
| 审计日志 | 提权动作有记录；无命令行/用户名/URL/路径；文件权限正确 |
| IFEO | 启用/恢复/卸载/安全模式/第三方冲突/AV 提示全部验证；不删 taskmgr.exe |
| 更新 | 版本/TagName/资产 URL tag 不一致、校验和/签名错误、降级/篡改全部拒绝；失败保留旧版可回滚 |
| 零遥测 | 无遥测上报；仅手动或可配置启动更新检查时访问 GitHub Releases |
| 日志脱敏 | 复制脱敏诊断信息与日志不含敏感字段 |
| 关键进程 | 保护名单/PPL/冻结/Realtime 行为正确 |
| 设置/本地数据 | settings/列配置 ACL、schema/大小/迁移/损坏回退；历史/导出脱敏与 `.wtrace` 版本/哈希/结构校验；清理严格白名单；内嵌原生库 SHA-256 校验释放 |
| 托盘/热键/单实例 | 仅 HKCU 启动项、热键冲突降级、二次启动仅唤醒窗口、不接受任意命令 |
| 命令入口一致性 | 右键/命令面板/菜单/快捷键走同一策略、确认与保护；无绕过路径 |
| 高级诊断/更新 | WCT 超时与结构化错误；转储路径/确认/不重试；UAC 虚拟化确认与权限提示；更新器 5 s 健康窗口回滚；CLI/MCP 只读白名单与字段过滤 |
| 文件签名/Catalog | Catalog 签名的系统 `cmd.exe` 展示“有效”，`allowCatalog:false` 严格路径返回“未签名”；篡改副本/未签名/缺失文件分别为“无效/未签名/不可用”；内嵌签名无效不被 Catalog 覆盖；更新/IFEO/提权路径始终 embedded-only |

---

## 10. 变更记录

| 版本 | 日期 | 内容 |
|---|---|---|
| v1.0 | 2026-12-20 | 首版：威胁模型、权限模型、UAC Helper IPC/白名单、进程动作、IFEO、更新、日志、0.2/0.3 预留 |
| v1.1 | 2026-12-20 | 实现就绪审计对齐：标准权限 SMART/适配器读取与降级、确认 nonce/Helper 二次校验、运行新任务/窗口动作策略、托盘/热键/登录启动/单实例/设置与 `.wtrace` 安全、更新密钥轮换、验收表补充 |
| v1.2 | 2026-12-22 | 更新流程改为 GitHub Releases 检查 + `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode 策略 + 临时更新器替换与 `.old` 回滚（ADR-0020）；移除旧 ECDSA 清单更新通道 |
| v1.3 | 2026-12-24 | 对齐 0.3.0 实现：Helper 实际 7 条白名单 + IFEO、服务/启动/连接/高级操作不经 Helper 的权限与重启引导、CLI/MCP 实际边界、`.wtrace` 导入实际校验与后续加固项、清理白名单、单文件内嵌 SQLite 校验释放、更新器 5 s 健康窗口与启动更新检查 |
| v1.4 | 2026-12-26 | 版本胶囊更新入口：启动检查不弹模态、标题栏版本号按 available/downloading/ready 状态提示下载与重启更新，签名包点击后由更新器自动替换重启，未签名包仍需确认；更新失败/回滚策略不变 |
| v1.5 | 2026-12-26 | ADR-0048：共享 Catalog 文件信任校验器（内嵌优先、SHA-256→SHA-1 回退、无效内嵌不降级、句柄释放）；展示路径识别 Catalog 签名，更新/IFEO/提权等安全路径保持 embedded-only；补充签名验收项 |
