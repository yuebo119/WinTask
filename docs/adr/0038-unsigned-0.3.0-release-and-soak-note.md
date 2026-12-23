# ADR-0038：0.3.0 未签名发布与 7 天 soak 记录

- 状态：已接受（用户 2026-12-24 决定执行完整发布流程）
- 日期：2026-12-24
- 关联：ADR-0014、ADR-0018、ADR-0020、ADR-0024、`docs/wintask-0.3.0-verification.md`、`docs/release-notes-0.3.0.md`、`docs/wintask-task-list.md`、`.github/workflows/release.yml`

## 背景

0.3.0 的功能、视觉/交互收口、ADR-0036/0037 分组修复与最终本地发布前验证已完成（237/237 测试、42/42 本地黄金截图、格式与漏洞审计、NativeAOT `WinTask.exe` 27,035,136 字节、性能与启动探针、15.3 s soak 冒烟）。仓库未配置 `WINTASK_SIGNING_CERT_BASE64`/`WINTASK_SIGNING_CERT_PASSWORD` 等 EV 签名凭据，发布产物保持未签名。原发布门禁要求完整 7 天 soak 与 EV 代码签名；发布前仅完成 15.3 s 冒烟，未在发布候选机上执行 7 天连贯运行。2026-12-24 用户指示重新准备 0.3.0 并「走完整的发布流程」。

## 决策

1. **未签名正式发布 0.3.0**：沿用 ADR-0018/0020/0024 的单文件发布模型与 GitHub Releases 更新流程，GitHub Release 顶层仅发布 `WinTask.exe` 与 `SHA256SUMS.txt`。Windows 可能提示“未知发布者”或 SmartScreen，在发布说明与 README 中如实说明。`release.ps1 -SigningCertThumbprint` 与 production secrets 签名支持保留，后续提供 EV 证书后可签名发布。
2. **7 天 soak 未在发布前执行**：如实记录为未验证项，不声称通过，不删除或放宽测试断言与阈值；保留 `scripts/soak.ps1` 与 15.3 s 冒烟记录，完整 7 天 soak 在发布后/发布候选机补跑并另行归档。
3. **发布执行**：推送 `main` 与 annotated tag `v0.3.0`（消息仅 `0.3.0`），由 `.github/workflows/release.yml` 复用 CI 全量验证、在 `production` 环境审批后构建并创建 GitHub Release；Release 正文使用 `docs/release-notes-0.3.0.md`。
4. **其余门禁保持**：已测性能指标（排序/平滑/跳转/热启动/UI tick）通过，工作集与 7 天 soak 实测记录保留；空闲工作集门禁（启动探针 114.2–119.9 MB / 私有 73.2–76.1 MB，高于 80 MB）如实记录为已知未达标项；测试、黄金截图、格式、漏洞、英文扫描与 AOT 按最终复验结果记录。

## 影响

- 同步 `CHANGELOG.md`、`README.md`/`README.en.md`、`SECURITY.md`、`docs/wintask-0.3.0-verification.md`、`docs/wintask-task-list.md`、`docs/README.md`、`docs/adr/README.md` 为 0.3.0 已发布（未签名）状态，并注明 7 天 soak 未执行与空闲工作集门禁未达标。
- `docs/release-notes-0.3.0.md` 作为 GitHub Release 正文。
- 后续 EV 签名、7 天 soak 与工作集优化结果作为独立补录，不修改本 ADR 的历史事实。

## 备选与取舍

- **等待 EV 证书后再发布**：当前无签名凭据，用户指示执行完整发布流程，未采用。
- **先完成 7 天 soak 再发布**：会推迟约 7 天，用户指示现在发布，未采用；未验证事实保留在发布说明与验证记录中。
- **发布预发布版本**：需要改版本号与工作流版本校验，用户要求正式 0.3.0，未采用。
