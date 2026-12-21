# WinTask 0.1.0 发布说明

- 发布日期：2026-12-22
- 版本：`0.1.0`（首个公开版本）
- 平台：Windows 10 22H2 x64（19045）最低；Windows 11 23H2+ 主力；x64 单文件 `WinTask.exe`
- 许可：MIT；完全免费开源、默认离线、零遥测

## 安装与运行

- **便携版**：解压 `wintask-0.1.0-win-x64-portable.zip` 后直接运行 `WinTask.exe`，无需安装、无需管理员权限。
- **安装包**：运行 `WinTask-0.1.0-setup.exe`（NSIS），默认安装到 `%ProgramFiles%\WinTask`，创建开始菜单快捷方式与卸载项；不安装服务或驱动。
- **校验**：对比发布目录中的 `SHA256SUMS.txt`；`wintask-0.1.0-sbom.cdx.json` 与 `THIRD-PARTY-NOTICES.md` 提供依赖与许可清单。
- 标准权限即可运行；需要管理员权限的进程操作按次通过 UAC Helper（同一 exe 的 `--elevated-helper` 子模式）执行，完成后立即退出。

## 主要功能

- **进程页**：应用/树/列表三视图，默认 8 列（名称、状态、CPU、内存、磁盘、网络、GPU、电源使用情况估算），冻结名称列、语义热图、系统汇总表头、排序/搜索/多选批量操作、右键菜单矩阵、448 px 非模态详情 Sheet、真实应用图标与列宽拖动。
- **性能页**：CPU/内存/磁盘/网络/GPU（多卡含核显）/电池/NPU（检测到时）资源列表、概览/详情、统计卡与可拖动分隔条、60/120/300 秒 SVG 图表、硬件详情（CPU/内存插槽/GPU/磁盘健康/NVMe/网络/电池/系统）。
- **命令与权限**：结束进程/进程树、重启资源管理器、优先级、效率模式、暂停/恢复、切换到窗口、打开位置、运行新任务、复制；保护名单与确认矩阵；标准权限 + 按次 UAC Helper；安全替换任务管理器（IFEO，默认关闭、可一键恢复）。
- **壳层与个性化**：自绘标题栏与六页签（0.1.0 启用进程/性能，其余占位标注计划版本）、`Ctrl+K` 命令面板、应用菜单/经典菜单栏、7 分类设置、托盘图标（动态 CPU 环形图标、实时悬停卡片、右键菜单）、全局热键 `Ctrl+Alt+Esc`、登录启动、中/英文界面、浅/深/高对比主题、响应式 960×600 起。
- **安全与更新**：手动 HTTPS 更新清单的 ECDSA P-256/SHA-256 验签、SHA-256 校验、Authenticode 校验与回滚；未配置更新通道时不发起任何网络请求。

## 0.1.0 验证状态

- 自动化：Release 构建 0 警告/0 错误；`dotnet format --verify-no-changes` 通过；**105/105 测试**（Domain 15、Engine/Storage 41、UI Headless 22、Windows 实机集成 27）；NativeAOT 单文件 `WinTask.exe` **17,863,680 字节（17.04 MiB）**；AotSmoke 通过；23 张黄金截图逐像素 `--check` 与 `--check-english` 通过。
- 性能：1000 行排序 P95 1.16 ms、平滑滚动 P95 2.39 ms、远距跳转 P95 12.20 ms；冷启动（清空文件缓存后中完整性直启，1 次预热 + 5 次正式）软件路径 P95 **118.06 ms**、默认 D3D11 P95 **125.86 ms**（门禁 ≤400 ms）；热启动 P95 **75.2 ms**（≤150 ms）；UI tick P95 **3.22–3.48 ms**（≤4 ms）。
- 管理员端到端：UAC Helper 提权结束受保护目标进程通过；IFEO 启用（自签测试证书受信）→ `taskmgr.exe` 由 WinTask 接管 → 一键恢复通过；ETW `Microsoft-Windows-Kernel-Network` 专用会话管理员采集到自身收发流量通过。
- 无障碍/输入：UIA 读取 20 个虚拟化行（完整行名称/列/位置）、8 列表头与汇总、`Ctrl+K` 命令面板、中文文本输入过滤，Narrator 进程可启动并共存；中文 IME 组合输入、Narrator 实际朗读与 200% DPI 实机未人工验证（200% DPI 由离屏黄金截图覆盖）。
- 门禁说明（见 ADR-0014）：按用户 2026-12-22 决定，0.1.0 跳过 G-01 空闲工作集 ≤80 MB（实测约 95.6–95.9 MB，测量保留）与 G-03 72 h soak；VM 矩阵按用户决定不做；真实冷启动与外部验证范围以 `docs/wintask-0.1.0-verification.md` 为准。

## 已知限制与发布前外部依赖

- **EV Authenticode 签名**：当前仓库环境无 EV 证书，发布脚本已支持 `-SigningCertThumbprint` 签名并校验签名状态；未提供证书时生成的二进制未签名。正式对外发布前需用 EV 证书签名 `WinTask.exe` 与 `setup.exe`。
- **更新通道**：公开构建默认不嵌入更新 URL/公钥（“检查更新”提示未配置且不联网）；发布时通过 `scripts/update-channel.ps1` 生成密钥/配置/签名清单，并以 `-p:WinTaskUpdateChannelConfig=<file>`（或 `scripts/release.ps1 -UpdateChannelConfig`）注入官方 HTTPS 清单地址与 ECDSA P-256 公钥。
- **Win11 Mica**：已按系统版本在 Win11 启用 Mica、Win10 保持纯色回退；当前实机仅验证 Win10 22H2 回退路径，Win11 实机外观未验证。
- **安装/卸载验证**：NSIS 安装包已在本机完成静默安装/运行/卸载冒烟，未在干净 Win10 22H2 VM 中复验。
- **未执行项**：G-01 空闲工作集与 72 h soak 按 ADR-0014 跳过；VM 矩阵（Win10 LTSC 2021、Win11 24H2/25H2）、中文 IME 组合输入、Narrator 实机朗读、200% DPI 实机待后续环境验证。

## 升级、回滚与卸载

- 更新仅手动触发，清单需通过内置公钥验签与包哈希/Authenticode 校验；应用失败保留 `.old` 备份可回滚。
- 卸载：设置 → 应用 → WinTask 卸载，或运行安装目录下 `Uninstall.exe`；卸载不删除 `%LOCALAPPDATA%\WinTask` 中的个人设置与日志（如需清除可手动删除）。
