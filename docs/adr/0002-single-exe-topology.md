# ADR-0002：单 `WinTask.exe` 多子模式与打包拓扑

- 状态：已接受
- 日期：2026-12-20
- 关联：`docs/wintask-architecture-design.md`、`docs/wintask-security-ipc-design.md`、`docs/wintask-technical-solution.md`、任务清单 0.1-001/016/017/022/027

## 背景

文档曾同时出现“单 `WinTask.exe` 多子模式”和独立的 `WinTask.Helpers.Launcher/Elevated`、`WinTask.Updater`、`WinTask.Cli` 项目设想，导致 IFEO 启动器、UAC Helper、更新器、CLI 的交付拓扑不明确；同时单文件与 EV 签名、NSIS 安装包的关系需要统一。

## 决策

- 交付拓扑以 **单 `WinTask.exe` 多子模式** 为准：
  - GUI 主模式（默认）；
  - `--elevated-helper`：按次 UAC 提权助手（单连接、单命令、执行后退出）；
  - `--launcher`：IFEO 替换入口（必要时恢复/启动主窗口）；
  - `--cli`：只读 CLI/JSON 导出（0.3.0）；
  - `--updater`：手动更新校验/应用（可先以内部模式实现）。
- 解决方案项目保持 `Domain/Windows/Engine/Storage/UI/Desktop` 与测试项目；辅助能力作为 `WinTask.Desktop` 内的子模式/内部命名空间，不默认产出随附独立 exe。若后续必须拆出独立进程，需新 ADR 说明安全与单文件契约变化。
- IFEO 写入的 `Debugger` 指向当前 `WinTask.exe --launcher`（路径带引号），不删除 `taskmgr.exe`，支持安全模式回退与一键恢复。
- 发布物：单文件 `WinTask.exe` + 便携 ZIP + NSIS 安装包（均需 EV 签名；更新清单 ECDSA P-256/SHA-256）。
- 0.3.0 SQLite 原生库（`e_sqlite3`）在单文件/AOT 下的提取或部署方式在 Phase 0/0.3 前由 spike 验证并记录；若单文件需要附带原生文件，须在 ADR-0003 中补充例外说明，不得静默改变“单 exe”承诺。

## 影响

- 移除技术方案/AwAUI 方案中把独立 Helper/Updater/Cli exe 视为必需交付的描述。
- 安全文档中的 `--elevated-helper`、`--launcher`、`--cli`、`--updater` 均映射到同一 exe 的子模式。
- 0.1-000 解决方案骨架按此拓扑创建，避免后期合并返工。

## 备选与取舍

- 独立小 NativeAOT 辅助 exe：可减小单进程攻击面，但违背单文件交付与用户预期；通过单 exe 子模式 + 命令行/管道校验与签名校验控制风险。
- 仅 NSIS 安装（不提供便携）：与已确认的“便携 + NSIS”不符，不采用。
