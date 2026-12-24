# AGENTS.md

WinTask 是 C# / .NET 11 NativeAOT 的 Windows 任务管理器替代品；0.1.0–0.3.0 只做 Windows，不为 Linux/macOS 写兼容层或跨平台测试。

## 自动化无法检查的约定

- 优先级：性能优先、功能分层延迟，UI 永不等待采样/磁盘/ETW/UAC；数据可解释，不伪造 0、不插值。
- 规范索引见 `docs/README.md`；跨模块、权限、数据、兼容性、不可逆变更或新增依赖前先查影响与恢复方式，重大决策补 ADR。
- 只改当前任务所需的最小范围；保留用户未提交改动，不夹带无关清理；不修改 AwAUI 源码。
- 默认安全与隐私：标准权限 + 按次 UAC Helper；无常驻服务/驱动/内核传感器；不默认替换任务管理器；零遥测；只写本地脱敏日志，不记录命令行/用户名/URL 参数/文件路径。
- 验证与交付：用当前源码与新产物验证；不删测试、不弱化断言、不跳过测试、不压制警告；报告实际结果、未验证项与外部影响。
- 自动提交（用户 2026-12-20 授权）：完成可验证逻辑单元后直接 `git add <本任务文件>` 与 `git commit`，信息用中文 `类型(范围)：描述`（全角冒号、首行 ≤100 字符），按功能聚合；只暂存本任务文件，不夹带密钥、签名材料、个人数据、`bin/`、`obj/`、`artifacts/`、日志；推送、发布、部署、外部上传、合并仍需单独授权。

## 检查入口

- 自动守卫：`tests/WinTask.ArchitectureTests` 与 `.github/workflows/ci.yml`（依赖方向、依赖白名单、禁用 API、抑制注解、跳过测试、AwAUI 标记、文档链接/索引/计数、竞品名禁用）。
- 常用命令：`dotnet build WinTask.slnx -c Release`、`dotnet test --solution WinTask.slnx -c Release`、`dotnet format WinTask.slnx --verify-no-changes`。
- 指标口径见 `docs/wintask-metrics-spec.md`。
