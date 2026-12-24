# Contributing to WinTask

感谢参与 WinTask。提交贡献即表示你同意以 MIT License 授权你的贡献。

## 先读

- [AGENTS.md](AGENTS.md) — AI/自动化协作约定（同样适用于人类贡献者）
- [docs/README.md](docs/README.md) — 权威文档与规格索引
- [docs/adr/README.md](docs/adr/README.md) — 架构决策记录（重大变更先补 ADR）

## 工作流程

1. 开 issue 或在 PR 描述中说明目标、范围外事项与验收标准；填写 PR 模板。
2. 小步提交，保持构建与测试通过；每个逻辑变更配测试，不删测试/弱化断言/压制警告。
3. 本地检查：

```powershell
dotnet format WinTask.slnx --verify-no-changes
dotnet build WinTask.slnx -c Release
dotnet test --solution WinTask.slnx
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

4. 提交信息用简体中文说明真实改动与目的；不提交密钥、签名材料、个人数据、未脱敏日志与无关文件。
5. 架构/权限/数据口径或新增运行时依赖先更新对应文档/ADR 与依赖白名单；实现、测试与文档保持同步。

CI 与发布门禁见 [.github/workflows/ci.yml](.github/workflows/ci.yml) 与 [.github/workflows/release.yml](.github/workflows/release.yml)；安全版本与依赖规则由 `tests/WinTask.ArchitectureTests` 自动校验。

## 报告问题

- 普通缺陷/功能请求：GitHub Issues（使用模板）。
- 安全问题：不要公开 issue，按 [SECURITY.md](SECURITY.md) 私下报告。
