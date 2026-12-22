# ADR-0019：发布资产精简（Release 顶层只保留安装包、便携 ZIP 与校验和）

- 状态：已接受（2026-12-22 用户决定）
- 日期：2026-12-22
- 关联：ADR-0018、`docs/release-notes-0.1.0.md`、`docs/wintask-task-list.md`、`scripts/release.ps1`、`.github/workflows/release.yml`、`packaging/wintask.nsi`

## 背景

0.1.0 的 GitHub Release 顶层同时发布了 `RELEASE-NOTES-0.1.0.md`、`THIRD-PARTY-NOTICES.md`、`wintask-0.1.0-sbom.cdx.json`、安装包、便携 ZIP 与 `SHA256SUMS.txt` 共 6 个文件。其中发布说明已经由 Release 正文（`body_path: docs/release-notes-X.md`）完整呈现；许可声明已经随安装包/便携包分发并内嵌于应用“关于”页；SBOM 对普通下载者没有直接用途，且使 `SHA256SUMS.txt` 与 Release 下载列表冗长。

## 决策

1. **GitHub Release 顶层资产只保留 3 个**：`WinTask-<version>-setup.exe`、`wintask-<version>-win-x64-portable.zip`、`SHA256SUMS.txt`。
2. **不再作为 Release 顶层附件发布**：`RELEASE-NOTES-<version>.md`（改由 Release 正文按 `docs/release-notes-<version>.md` 渲染）、`THIRD-PARTY-NOTICES.md`、`wintask-<version>-sbom.cdx.json`。
3. **包内保留合规与离线文档**：安装目录（NSIS）与便携 ZIP 继续包含 `README.md`、`LICENSE`、`RELEASE-NOTES.md`、`THIRD-PARTY-NOTICES.md`；应用“关于”页继续内嵌完整 MIT 与第三方许可声明。
4. **SBOM 改由 CI 构建产物归档**：`scripts/release.ps1` 将生成的 CycloneDX SBOM 移至 `artifacts/release/sbom/wintask-<version>-sbom.cdx.json`，不进入便携 ZIP/NSIS 安装包，也列入 `actions/upload-artifact` 的 `release-<version>`；但不进入 GitHub Release。
5. **脚本与工作流同步**：`release.ps1` 清理旧版遗留的顶层附件、生成两条记录的 `SHA256SUMS.txt`；`release.yml` 校验顶层资产集合、校验便携包包含必需文档且不含 SBOM，并只把 3 个资产交给 `action-gh-release`。
6. **已发布 v0.1.0 同步**：从已发布的 `v0.1.0` Release 移除上述 3 个顶层附件，重新上传仅含安装包与便携 ZIP 的 `SHA256SUMS.txt`，并用更新后的发布说明刷新 Release 正文；已发布二进制本身不更换。

## 影响

- 用户下载列表只保留安装包、便携 ZIP 与校验和；许可与说明仍在安装目录/便携包/关于页可查。
- `docs/wintask-0.1.0-verification.md`、`docs/wintask-task-list.md`、`CONTRIBUTING.md`、`CHANGELOG.md` 与 `docs/README.md` 同步资产清单与校验文件数。
- SBOM 仍可经 GitHub Actions 构建产物获取，满足供应链审计追溯；不影响运行功能与已有运行包内容（0.1.0 已发布的便携 ZIP 内仍带有当时生成的 SBOM，属于历史构建产物）。

## 备选与取舍

- **保持 6 个 Release 附件**：不改动现状，但下载列表冗余、发布说明重复；用户明确要求去掉可精简的附件，未采用。
- **把 SBOM 彻底删除不归档**：无法满足供应链审计/G-07 的 SBOM 可获取性；改为 CI 产物归档，未采用。
- **从安装目录/便携包也移除 THIRD-PARTY-NOTICES.md 与 RELEASE-NOTES.md**：会削弱离线许可声明与说明获取渠道，且增加第三方许可合规风险；未采用。
