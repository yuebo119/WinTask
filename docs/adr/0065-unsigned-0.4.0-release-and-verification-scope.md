# ADR-0065：0.4.0 未签名发布与验证范围

- 状态：已接受（用户 2026-12-29 指示全面准备 0.4.0 发布；推送/tag 待执行）
- 日期：2026-12-29
- 关联：ADR-0014、ADR-0018、ADR-0020、ADR-0024、ADR-0038、`docs/wintask-0.4.0-verification.md`、`docs/release-notes-0.4.0.md`、`docs/wintask-task-list.md`、`.github/workflows/release.yml`

## 背景

0.4.0 在 0.3.0 基础上完成了统一行悬停详情卡、自然光石墨灰暗色主题、性能页 V18 与 GPU 页对齐、统一应用分组规则（Work Unit/包身份/受控进程树/规范化路径）、全局搜索中心、UWP/打包应用身份与 Catalog 信任、管理页统一排序与虚拟化、历史页异步加载、默认折叠与分区级联、最小窗口 800×520 布局、AwAUI 0.3.25 升级、DrawingSurface 图表迁移、默认软件渲染、真实 GUI 内存治理、全链路深审计以及 NativeAOT 生产版内存优化（AOT-M-01～M-12）。最终本地门禁已通过：Release 构建 0 警告/0 错误、667/667 测试、75/75 黄金截图、格式/英文扫描、漏洞审计、AotSmoke，`scripts/release.ps1 -Version 0.4.0 -Publish` 产出 NativeAOT 单文件 `WinTask.exe` 31,709,184 字节（SHA-256 `78cbf63e32644d70b2944f43692021b358fc8a3a618650c91c3615ccaa1ac4e1`，构建于 `b2b19ec`）与 42 组件 SBOM。

仓库未配置 `WINTASK_SIGNING_CERT_BASE64`/`WINTASK_SIGNING_CERT_PASSWORD` 等 EV 签名凭据，发布产物保持未签名。0.4.0 仍存在若干未完成/环境未验证项与已记录的指标口径差异。2026-12-29 用户指示“全面准备发布新版本，0.4.0”，按既有发布模型准备定版文档、版本号、发布候选产物与门禁记录；推送、tag 与 GitHub Release 需单独授权后执行。

## 决策

1. **未签名正式发布 0.4.0**：沿用 ADR-0018/0020/0024/0038 的单文件发布模型与 GitHub Releases 更新流程，GitHub Release 顶层仅发布 `WinTask.exe` 与 `SHA256SUMS.txt`。Windows 可能提示“未知发布者”或 SmartScreen，在发布说明与 README 中如实说明。`release.ps1 -SigningCertThumbprint` 与 production secrets 签名支持保留，后续提供 EV 证书后可签名发布。
2. **版本与文档定版**：版本号统一为 `0.4.0`（`AppRuntime.DefaultVersion` 单一来源；`.wtrace` Manifest/导出、`release.ps1`/`generate-sbom.ps1` 默认版本、README/README.en 徽章与 `assets/branding/wintask-badge.svg`、`THIRD-PARTY-NOTICES.md`、`SECURITY.md` 与关于页/英文扫描测试断言同步）；新增 `docs/release-notes-0.4.0.md`、CHANGELOG `[0.4.0]` 段与 `docs/wintask-0.4.0-verification.md` §63 最终门禁记录；同步文档索引、任务清单 0.4-008 与剩余项状态。
3. **发布执行**：推送 `main` 与 annotated tag `v0.4.0`（消息仅 `0.4.0`），由 `.github/workflows/release.yml` 复用 CI 全量验证、在 `production` 环境审批后构建并创建 GitHub Release；Release 正文使用 `docs/release-notes-0.4.0.md`。上述外部操作在用户单独授权后执行。
4. **验证范围与已记录缺口**：
   - **总 WS ≤80 MB 门禁未达标**：最终 AOT 产物 idle 60 s WS 144.3–145.7 MB / 私有 99.8–101.6 MB / PrivateWS 84.6–86.0 MB；当前 `AwAUI + NativeAOT + 软件渲染` 架构下总 WS ≤80 MB 不可达。2026-12-29 用户（AOT-M-11）明确选择维持总 WS ≤80 MB 口径，不修改 AGENTS/测试计划/门禁阈值，按差异接受与监测项记录，不声称通过。
   - **0.4-006 外部哈希信誉查询未实现**：未纳入 0.4.0，移至 0.5+ 候选（需先补 ADR）；未对外新增任何默认联网行为。
   - **0.4-004 人工可访问性验收**：自动化对比度/层级/ARIA/键盘回归与 2026-12-26 用户 200% DPI/高对比/长文本实机确认已完成；Narrator/NVDA 与中文 IME 人工验收仍待补充，不声称已全部通过。
   - **7 天 soak**：2026-12-26 用户实机反馈 7 天 soak 未发现问题（未记录具体峰值数值）；2026-12-29 最终构建未重新执行完整 7 天 soak，不补写推测数据；`scripts/soak.ps1` 保留供发布后补跑。
   - **环境未验证项**：Win11 23H2+ 实机与 Mica、管理员会话实时 ETW 流、100%/200% DPI 实机、指定物理基准机正式性能门禁、外部 MCP 客户端实机联调沿用既有未验证项；D3D11 可选后端的 10 分钟长跑观察保留，默认软件渲染决策不变（ADR-0063）。
   - **启动/soak 探针**：最终候选（`b2b19ec`）实测 5 次启动探针首轮 133.9 ms、预热 4 次平均 158.5 ms / P95 179.4 ms（本轮主机并发负载下 windowReady 高于 ≤150 ms 门禁；同源候选 `f3f5547` 早前一轮 120.6 ms / P95 125.4 ms 通过）、`mainToReady` 52.7–74.8 ms、UI tick P95 0.05–0.06 ms、工作集 142.7–144.9 MB；15 s soak 冒烟（实际 20.3 s）完成，工作集 73,736,192→78,647,296 字节、私有 50,278,400→53,129,216 字节、句柄 598→682，无崩溃/退出。完整 7 天 soak 未在最终构建重跑，不声称通过。
   - **Windows Server 2022/旧版 Windows 10 兼容**：进程私有工作集计数在 `PROCESS_MEMORY_COUNTERS_EX2` 不提供字段时回退 PDH `\Process(*)\Working Set - Private`；Work Unit PDH 计数器集合不可用时返回空成功并由既有身份回退接管；CI 单测以 `-- --maximum-parallel-tests 1` 串行执行，全部断言保留。
5. **其余门禁保持**：667/667 串行测试、75/75 黄金截图（`TestResults/golden-20261229-release-0.4.0`，0 像素容差；相对上一基线仅标题栏版本标识像素变化）、`dotnet format --verify-no-changes`、`--check-english`、漏洞审计（17 项目无已知漏洞）、AotSmoke 与发布候选产物 CLI 冒烟通过；未删除测试、弱化断言或压制警告。

## 影响

- 同步 `CHANGELOG.md`、`README.md`/`README.en.md`、`SECURITY.md`、`THIRD-PARTY-NOTICES.md`、`assets/branding/wintask-badge.svg`、`docs/README.md`、`docs/wintask-task-list.md`、`docs/wintask-0.4.0-verification.md`、`docs/adr/README.md` 为 0.4.0 发布准备状态与上述验证范围。
- `docs/release-notes-0.4.0.md` 作为 GitHub Release 正文；release 工作流产物的版本、校验和与 SBOM 由 tag 重新构建后以 Release 的 `SHA256SUMS.txt` 为准。
- 发布候选 SHA-256、大小与探针结果记录在验证记录中，不因 tag 重建而视为最终 Release 校验和。

## 备选与取舍

- **等待 EV 证书后再发布**：当前无签名凭据，沿用既有未签名发布先例，未采用。
- **先完成 0.4-006 外部哈希信誉查询与人工无障碍验收再发布**：0.4-006 需要先设计隐私边界（ADR），0.4-004 的人工屏幕阅读器/IME 验收依赖环境与人力；用户要求先全面准备 0.4.0，未采用，按已有记录如实列为未完成/待补项。
- **调整总 WS 门禁口径为 PrivateWS**：AOT-M-11 用户明确选择维持总 WS ≤80 MB 口径并记录差异接受，未采用改口径。
- **发布预发布版本**：需要改版本号与工作流版本校验，用户要求正式 0.4.0，未采用。
