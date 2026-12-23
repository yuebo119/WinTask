# ADR-0031：启动更新检查与更新流程加固

- 状态：已接受
- 日期：2026-12-23
- 关联：ADR-0020、ADR-0021、ADR-0024、`src/WinTask.Domain/Settings.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/Overlays.cs`、`src/WinTask.Desktop/Program.cs`、`src/WinTask.Windows/GitHubReleaseUpdateService.cs`、`src/WinTask.Windows/UpdateVerifier.cs`

## 背景

当前更新流程从 GitHub Releases 检查最新稳定版本、校验 `SHA256SUMS.txt` 与资产 digest、下载后校验大小/PE/SHA-256/Authenticode 策略，并用临时更新器替换 exe 与 `.old` 备份回滚。用户要求：

1. 启动时择机查询最新版本；发现新版本提醒用户，可选择下载或取消，显示下载百分比，下载完成提示重启更新；
2. 检查整个更新策略与流程是否完整、可用，优化流程，确保能真实更新当前项目并在生产环境运行。

审查发现的问题：

- `Program.Main` 在新版本启动时立即删除 `WinTask.exe.old`，若新版本启动早期崩溃，更新器失去回滚备份；
- 更新器仅等 1.5 s 判定新版本存活，冷启动/杀软扫描较慢时可能误回滚；用户几秒内正常关闭也会被误判为失败；
- 更新器在哈希/签名校验失败或替换失败时直接退出，不重启旧版本，用户可能无程序可用；
- 下载前未校验 release Version 与 TagName 一致及资产 URL 的 tag 归属，路径 `v{version}` 未约束版本格式；
- 更新只支持手动检查，没有启动后延迟检查与会话级浮层提醒。

## 决策

1. **更新设置**（`AppSettings.Update`）：
   - `CheckOnStartup` 默认开启；
   - `StartupCheckDelaySeconds`：5 / 15（默认）/ 30 / 60；
   - `DismissedVersion`：记录用户取消启动提醒的版本。
   - 设置页新增“更新”分类，明确仅访问 GitHub Releases、不发送遥测/设备标识、可关闭；About 隐私声明与更新卡说明同步更新（取代 ADR-0020/0021 的“仅手动检查/默认离线”表述）。
2. **启动择机检查**：
   - `WinTaskApp` 在窗口就绪后按 `StartupCheckDelaySeconds` 启动一次性 `Timer`；到点且设置仍开启时在 UI 线程调用 `AppModel.CheckForUpdatesOnStartupAsync()`；probe 模式跳过以免影响验证；
   - 若当前已处于手动检查的 Available/Ready 状态则跳过，避免覆盖用户操作；
   - 发现新版本：打开更新提醒浮层（`UpdatePromptOpen`），显示版本、大小、发布说明摘要、“下载并更新”/“取消”；取消记录 `DismissedVersion`，同一版本下次启动不再自动提醒但仍可手动检查；启动检查的 UpToDate/失败保持静默，不弹警告 Toast；
   - 提醒浮层状态：Available（下载/取消）、Downloading（进度条+百分比+取消下载）、Ready（签名/未签名说明+重启并更新/稍后）、Failed（重试下载/关闭）、Installing（退出安装中）；Esc 关闭 Available（视为取消并记住版本）或 Ready/Failed（稍后）；
   - 下载仍由 `WindowsUpdateCoordinator` 执行，进度百分比更新 UI；手动检查仍走 About 页现有更新卡片与 Toast。
3. **更新流程加固**：
   - 移除 `Program.Main` 启动时删除 `.old`；`.old` 由更新器在健康检查通过后删除；更新器被终止时残留 `.old` 无害，下次更新会覆盖；
   - `UpdaterRunner.Apply`：先等待父进程退出（15 s），随后校验包哈希与签名策略；任何校验/替换失败在 `launchTarget` 时重启目标旧版本并返回非零；替换成功后启动新版本并等待 5 s 健康窗口：若进程仍存活或正常退出（ExitCode 0）视为成功并删除 `.old`，否则回滚并重启旧版本；
   - `WindowsUpdateCoordinator.DownloadUpdateAsync`：校验 `release.Version` 与 `release.TagName` 均为稳定 SemVer 且一致；资产 URL 路径必须匹配同一 release tag 与 `WinTask.exe`；保留官方 GitHub HTTPS、`SHA256SUMS.txt`/资产 digest、256 MB 与 5 分钟上限、PE/SHA-256/Authenticode 策略。
4. **测试与文档**：Headless 覆盖启动提醒、下载进度、取消/稍后、记住已取消版本与手动检查不弹提醒；Windows 集成覆盖版本/tag 不一致拒绝、早期失败不改目标；English scan 扩展 cleanup/update 设置与更新提醒浮层；同步 About 隐私/更新说明、README、安全文档与验证记录。

## 影响

- 默认启动后延迟（默认 15 s）访问一次 GitHub Releases API；仅获取公开版本元数据与 `SHA256SUMS.txt`，零遥测、不发送设备标识；用户可在设置 → 更新关闭。
- 更新 UI 新增全局提醒浮层与“更新”设置页；关于页手动检查/下载/重启卡片保留。
- 发布流程不变：release 顶层仅 `WinTask.exe` + `SHA256SUMS.txt`（由 `release.yml` 校验）。发布前需按既有流程更新 `AppRuntime.Version`、CHANGELOG、README 徽章与 release notes。
- 生产验证边界：真实 `--updater` 自替换在当前构建上已端到端验证；EV 签名更新与真实 GitHub 跨版本发布端到端仍待发布时验证（未签名构建需用户确认）。

## 备选与取舍

- **启动时立即检查**：与启动采样/渲染争用；采用窗口就绪后延迟 + 静默失败（25 s 超时）。
- **自动下载/静默安装**：违反用户确认与安全边界；保持用户选择下载或取消，下载完成提示重启。
- **保留启动时删除 `.old`**：破坏回滚窗口；移除并由更新器健康检查通过后清理。
- **更新器失败直接退出**：用户可能失去应用；改为早期/替换失败重启旧版。
