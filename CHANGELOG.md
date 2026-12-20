# Changelog

本文件记录 WinTask 的重要变更。格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)，版本遵循项目规则：

- `0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加功能；
- `0.x.y` 只修缺陷/安全/小体验；
- `1.0.0` 必须用户人工确认后发布。

## [Unreleased]

### Added

- 规划文档：架构设计 v2.3、任务清单 v1.3、完整技术方案、AwAUI + .NET 11 技术方案、UI/UX 设计规范、指标口径规格、测试与性能验证计划、安全与权限/IPC 设计。
- 仓库基础文件：README、MIT LICENSE、CONTRIBUTING、SECURITY、docs 索引、issue/PR 模板、`.editorconfig`、`.gitattributes`、`AGENTS.md`。

### Notes

- 0.1.0 尚未发布；工程脚手架尚未创建。
- 两份本地调研文档（`docs/argus-teardown-and-strategy.md`、`docs/wintask-ultimate-analysis.md`）不进入 Git 仓库。

## [0.1.0] - 未发布

### Planned

- 单 `WinTask.exe`（NativeAOT）壳、单实例、托盘/热键可选、关窗默认退出。
- 进程页三视图（应用/树/列表）、默认 8 列（含电源估算）、详情 Sheet、多选批量动作。
- 性能页（CPU/内存/磁盘/网络/GPU/NPU/电池）+ 硬件/电池详情 Sheet。
- 顶部菜单栏 + 六页签（服务/启动/连接/历史为占位）+ 底部状态栏。
- 标准权限 + 按次 UAC Helper；替换任务管理器默认关闭；EV 签名；默认离线；zh/en。
- 全部性能门禁 G-01～G-07。
