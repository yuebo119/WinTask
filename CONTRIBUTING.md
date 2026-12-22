# Contributing to WinTask

感谢参与 WinTask。提交贡献即表示你同意以 MIT License 授权你的贡献。

## 先读文档

1. [docs/wintask-architecture-design.md](docs/wintask-architecture-design.md) — 架构与 Q1–Q14 决策
2. [docs/wintask-task-list.md](docs/wintask-task-list.md) — 版本范围与验收
3. [docs/wintask-ui-ux-spec.md](docs/wintask-ui-ux-spec.md) — UI/UX 规范
4. [docs/wintask-context-menu-spec.md](docs/wintask-context-menu-spec.md) — 右键菜单矩阵
5. [docs/wintask-layout-and-drag-spec.md](docs/wintask-layout-and-drag-spec.md) — 窗口适配与拖拽交互
6. [docs/wintask-metrics-spec.md](docs/wintask-metrics-spec.md) — 指标口径
7. [docs/wintask-test-performance-plan.md](docs/wintask-test-performance-plan.md) — 测试与性能门禁
8. [docs/wintask-security-ipc-design.md](docs/wintask-security-ipc-design.md) — 权限/IPC/安全
9. [docs/wintask-implementation-readiness-audit.md](docs/wintask-implementation-readiness-audit.md) — 实现就绪审计与开工清单
10. [docs/adr/README.md](docs/adr/README.md) — 架构决策记录（重大变更先补 ADR）
11. [AGENTS.md](AGENTS.md) — AI/自动化协作约定（同样适用于人类贡献者）

## 开发原则

- **性能优先、功能分层延迟**：UI 永不等待采样/磁盘/ETW/UAC；不在 UI 线程做 P/Invoke/IO。
- **单一数据流**：快照为骨架 + ETW 增量 + 元数据按需；查询只读快照；命令走策略/权限管线。
- **不伪造数据**：不可用显示 `—`/N/A，不显示假 0；估算必须标注。
- **AOT/裁剪友好**：禁止运行期反射、`dynamic`、`Type.GetType`、EF Core、Newtonsoft、WMI；使用源生成（System.Text.Json、CsWin32、`GeneratedComInterface`、`LibraryImport`）。
- **AwAUI 只用公共 API**：不修改 AwAUI 源码；不混用其他组件栈或主题体系。
- **默认安全**：标准权限；按次 UAC；无服务/驱动；默认离线；零遥测；日志脱敏。
- **不复制 AGPL 代码**：竞品仅用于行为/设计研究，代码必须 clean-room。

## 工作流程

1. 开 issue 或在 PR 描述中说明目标、范围外事项与验收标准。
2. 小步提交，保持构建与测试通过；每个逻辑变更配测试。
3. 本地检查（脚手架落地后）：

```powershell
dotnet format WinTask.slnx --verify-no-changes
# 可选：awaui CLI 已安装时
awaui format --check .
awaui check .
dotnet build WinTask.slnx -c Release
dotnet test --solution WinTask.slnx
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

4. PR 必须通过 CI 门禁：格式、分析器、单测、Headless/黄金截图、AOT 分析、依赖审计；性能门禁在自托管物理基准机执行。
5. 提交信息用简体中文，说明真实改动与目的；不提交无关文件。
6. `docs/wintask-ultimate-analysis.md` 已纳入版本管理，内容更新需与实现/规格同步并保持脱敏；原型截图 `prototype/screenshots/` 仅本地保留。

## GitHub 工作流

- `.github/workflows/ci.yml`：push/PR 到 `main` 运行，唯一 required check 为 `build-test`（gitleaks、locked restore、构建、格式、测试、英文扫描、依赖漏洞审计、AOT 冒烟、桌面 AOT 发布、性能冒烟）。
- `.github/workflows/release.yml`：推送 `vX.Y.Z` tag 或手动指定已有 tag 触发；复用 CI 全量验证后进入 `production` 环境审批，构建 NSIS 安装包与便携 ZIP、生成 `SHA256SUMS.txt` 并创建 GitHub Release（Release 顶层仅发布安装包、便携 ZIP 与校验和；CycloneDX SBOM 归档为 CI 产物；安装包/便携包内保留 README、LICENSE、RELEASE-NOTES 与 THIRD-PARTY-NOTICES）。发布前需保证 `AppRuntime.Version`、`CHANGELOG.md` 版本段与 `docs/release-notes-X.Y.Z.md` 一致。
- 可选发布配置：`production` 环境 secrets `WINTASK_SIGNING_CERT_BASE64` / `WINTASK_SIGNING_CERT_PASSWORD`（代码签名 PFX）、`WINTASK_UPDATE_CHANNEL_CONFIG_JSON`（更新清单配置），以及仓库 variable `WINTASK_TIMESTAMP_SERVER`；未配置时产物不签名且不注入更新通道。

## 文档与决策

- 架构/权限/数据口径变更必须先更新对应文档或 ADR，再改代码。
- 新增运行时依赖必须更新 `docs/wintask-architecture-design.md` 依赖白名单并说明理由。
- 新版本功能必须同步 `docs/wintask-task-list.md` 的验收标准。

## 报告问题

- 普通缺陷/功能请求：GitHub Issues（使用模板）。
- 安全问题：不要公开 issue，按 [SECURITY.md](SECURITY.md) 私下报告。
