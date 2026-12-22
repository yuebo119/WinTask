# ADR-0018：0.1.0 未签名正式发布（EV 签名与生产更新通道顺延）

- 状态：已接受（2026-12-22 用户决定）
- 日期：2026-12-22
- 关联：ADR-0004、ADR-0014、`docs/wintask-task-list.md`、`docs/wintask-0.1.0-verification.md`、`docs/release-notes-0.1.0.md`、`.github/workflows/release.yml`

## 背景

0.1.0 的本地实现、验证与打包已完成（108/108 测试、28/28 黄金截图、NativeAOT 单文件 17,852,416 字节、AOT 冒烟、性能冒烟、NSIS 安装包与本机安装/卸载冒烟）；按 ADR-0014 跳过空闲工作集门禁、72 h soak 与 VM 测试。G-07 仍要求 EV 代码签名，但发布前本机与 GitHub `production` 环境均没有 EV 证书与生产更新通道配置（更新清单 URL/ECDSA P-256 公钥）；GitHub 仓库 `yuebo119/WinTask` 尚为空仓库，未推送 `main` 或 `v0.1.0` tag。

2026-12-22 用户明确选择：以未签名 0.1.0 正式版发布，更新 README/CHANGELOG/发布说明/关于页中的“发布候选”文案并如实保留未签名与未配置更新通道说明，授权推送 `main` 与 `v0.1.0` tag 触发发布工作流。

## 决策

1. **发布 0.1.0 正式版**：版本号保持 `0.1.0`，`CHANGELOG.md` 将原 Unreleased 开发/整理条目并入 `[0.1.0]`；README、README.en、`docs/release-notes-0.1.0.md` 与关于页发布通道徽章（`正式版` / `Release`）同步为正式版文案。
2. **未做 EV 代码签名**：本次发布包（`WinTask.exe` 与 `WinTask-0.1.0-setup.exe`）保持未签名；文档如实说明 Windows 可能提示“未知发布者”/SmartScreen 警告。`release.ps1 -SigningCertThumbprint` 与 GitHub `production` secrets 的签名支持保留，后续版本可提供签名包。
3. **不注入生产更新通道**：本次构建不嵌入更新清单 URL/公钥（`UpdateChannelConfig` 保持空配置），“检查更新”提示未配置且不发起网络请求；`scripts/update-channel.ps1` 与配置注入机制保留。
4. **发布执行**：推送 `main` 与 `v0.1.0` tag，由 `.github/workflows/release.yml` 复用 CI 全量验证、在 `production` 环境审批（required reviewer `yuebo119`）后构建便携 ZIP、NSIS 安装包、SBOM、校验和与 GitHub Release。
5. **门禁记录**：G-07 的 EV 签名在 0.1.0 按用户决定顺延为后续外部项，其余可本地验证的门禁保持通过；不修改测试断言、阈值与测量口径。ADR-0014 的工作集/soak/VM 决定继续有效。

## 影响

- 关于页文案与 `docs/screenshots/about-1240x800.png` 黄金截图更新；Headless 断言同步（108/108 通过）。
- README/README.en、`CHANGELOG.md`、`docs/release-notes-0.1.0.md`、`docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`、`SECURITY.md`、`docs/README.md` 同步为正式发布状态与未签名/无更新通道说明。
- 修复 `packages.lock.json` 在 AOT 发布后含 RID/ILCompiler 条目导致 `dotnet restore --locked-mode` 报 NU1004 的问题（以普通还原生成锁文件为准）。
- 后续发布（0.1.x/0.2.0）可在提供 EV 证书与生产更新通道后签名并启用更新；是否以新版本号补签名包由后续决定。

## 备选与取舍

- **等待 EV 证书后再发布**：证书获取周期不确定，0.1.0 本地验证与交付已完成；用户明确选择先发布未签名正式版，未采用。
- **发布 `0.1.0-rc.1` 预发布**：需要改版本号/发布说明文件名与发布工作流版本校验；用户选择正式版 0.1.0，未采用。
- **放宽或删除 G-07 的 EV 签名要求**：保留原门禁文字与签名支持，仅记录本次发布按用户决定顺延 EV 签名，避免后续版本失去门禁；未删除门禁。
