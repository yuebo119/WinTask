# ADR-0020：单文件发布模型与 GitHub Releases 更新流程

- 状态：已接受（2026-12-22 用户决定）
- 日期：2026-12-22
- 关联：ADR-0018、ADR-0019、`scripts/release.ps1`、`.github/workflows/release.yml`、`docs/wintask-security-ipc-design.md` §5、`src/WinTask.Windows/GitHubReleaseUpdateService.cs`、`src/WinTask.Windows/UpdateVerifier.cs`

## 背景

0.1.0 发布后，用户提出两点要求：以后 Release 只发布 NativeAOT 单文件程序 `WinTask.exe` 与 `SHA256SUMS.txt`；关于页的更新改为检查 GitHub 仓库的 Release 页，发现新版本后可以完成下载、校验与更新。原有更新机制基于需要发布时注入的签名清单（`UpdateChannelConfig` + ECDSA P-256 manifest），0.1.0 未配置该通道，用户也不希望继续维护额外的更新清单发布链路。原发布流程还包含 NSIS 安装包、便携 ZIP 与顶层说明文档，发布面偏大。

## 决策

1. **Release 顶层仅两个资产**：`WinTask.exe`（NativeAOT 单文件）与 `SHA256SUMS.txt`（仅一条 `WinTask.exe` 的 SHA-256）。不再发布 NSIS 安装包、便携 ZIP、`RELEASE-NOTES-*.md`、`THIRD-PARTY-NOTICES.md` 顶层附件。
2. **移除安装包/便携包打包**：删除 `packaging/wintask.nsi`，`scripts/release.ps1` 只产出单文件与校验和；发布时显式传入 `-p:Version=<version>` 使文件/产品版本与发布版本一致。`RELEASE-NOTES` 仍由 Release 正文（`body_path`）展示；许可证与第三方声明内嵌于应用关于页，仓库内仍保留 `LICENSE`/`THIRD-PARTY-NOTICES.md`。
3. **SBOM 继续作为 CI 产物归档**：`generate-sbom.ps1` 输出到 `artifacts/release/sbom/`，由 `actions/upload-artifact` 保存，不进入 Release。
4. **已发布 v0.1.0 同步与重发**：先移除 `v0.1.0` Release 的安装包与便携 ZIP 并改为单文件资产；随后按用户 2026-12-22 要求以最新主分支代码重新构建、重新打包、重新打 `v0.1.0` tag 并重发 0.1.0（Release 顶层仅 `WinTask.exe` + `SHA256SUMS.txt`，0.1.0 构建包含本 ADR 的 GitHub Releases 更新流程与 ADR-0021 关于页）。
5. **GitHub Releases 更新发现**：`WindowsUpdateCoordinator` 固定官方仓库 `https://github.com/yuebo119/WinTask`，手动请求 `https://api.github.com/repos/yuebo119/WinTask/releases/latest`；要求 HTTPS、官方主机、稳定版本（忽略 draft/prerelease）、拒绝同版本/降级；发布页与资产 URL 必须匹配官方仓库 `releases/download/<tag>/WinTask.exe` 与 `SHA256SUMS.txt`。
6. **下载与校验**：仅接受同时包含 `WinTask.exe` 与 `SHA256SUMS.txt` 的正式 Release；解析校验和并严格校验格式（重复/缺失/格式错误拒绝）；若 GitHub API 提供资产 `digest`（`sha256:`）则与校验和交叉校验；下载限制 256 MB、5 分钟超时，校验大小、PE 头（`MZ`）、SHA-256 与 Authenticode 策略：签名有效接受，未签名接受但标记 `IsSigned=false` 并要求用户在界面明确确认，签名无效拒绝。
7. **安全更新器**：点击“重启并更新”时，将当前 exe 复制到 `%LOCALAPPDATA%\WinTask\updates\updater\WinTask-updater.exe` 作为临时更新器并启动（参数含包路径、目标路径、期望 SHA-256、父进程 PID）；旧进程退出后更新器再次校验 SHA-256 与签名策略、替换目标并保留 `.old` 备份；新版本启动失败时自动回滚并重启旧版。目标目录不可写时直接拒绝并提示手动替换。
8. **UI 状态机**：`AppModel` 维护 `Idle/Checking/UpToDate/Available/Downloading/Ready/Installing/Failed/Unsupported`，支持取消下载、进度节流更新、未签名确认提示与失败保留当前版本；不自动检查、不上报遥测。
9. **移除旧更新清单链路**：删除 `UpdateChannelConfig.cs`、`scripts/update-channel.ps1`、`UpdateService`/manifest 签名代码与发布工作流中的 `WINTASK_UPDATE_CHANNEL_CONFIG_JSON` 注入步骤；保留 `UpdateInstaller` 与更新器能力。

## 影响

- `scripts/release.ps1`、`.github/workflows/release.yml`、`CONTRIBUTING.md`、`README.md`、`README.en.md`、`docs/release-notes-0.1.0.md`、`docs/wintask-security-ipc-design.md` §5、`docs/wintask-task-list.md`、`docs/wintask-0.1.0-verification.md`、`CHANGELOG.md` 同步。
- 新增 `GitHubReleaseUpdateService.cs`、简化 `UpdateVerifier.cs`、新增 `UpdaterRunner`；`SubModes --updater` 接受 `--sha256` 与 `--wait-pid`。
- 测试：Windows 集成测试覆盖 Release 解析/版本比较/资产 URL 校验/校验和解析/摘要交叉校验/下载哈希校验/安装器与更新器；Headless 覆盖关于页更新状态机与未签名确认；总计 109 项测试。黄金截图 29 张（新增 `about-update-1240x800.png`）。
- 安全边界变化：更新真实性由 GitHub 官方 HTTPS + 仓库固定 + SHA-256SUMS/资产摘要 + 可选 Authenticode 保障；未签名发布阶段以明确用户确认作为过渡，EV 签名可用后自动升级为有效签名校验；旧的离线 ECDSA manifest 机制不再内置。

## 备选与取舍

- **保留 NSIS/便携 ZIP 与说明附件**：与用户“只发布单文件和校验和”的要求冲突，且维护面更大；未采用。
- **保留 ECDSA 签名清单并叠加 GitHub Releases**：需要额外离线签名与清单托管流程，与 GitHub Releases 作为唯一更新源的方案重复；用户要求由 GitHub Release 页检查更新，未采用。
- **原地自替换当前 exe**：Windows 上运行中的 exe 无法被覆盖；采用临时更新器副本 + 等待父进程退出 + `.old` 备份/回滚。
- **未签名更新直接安装**：风险不可接受；要求明确确认并在界面持续标注未签名构建，未采用静默安装。
