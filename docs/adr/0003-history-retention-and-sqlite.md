# ADR-0003：历史保留、容量与 SQLite 契约

- 状态：已接受
- 日期：2026-12-20
- 关联：`docs/wintask-architecture-design.md` 6.2、`docs/wintask-technical-solution.md` 5.1、`docs/wintask-metrics-spec.md` 7.1、任务清单 0.3-001..013

## 背景

历史分层在文档间存在“默认 7 天”与“Warm 30 天/2 GB”混用，且 `frames_minute` 聚合表、容量上限、`.wtrace` 兼容与 SQLite 部署未形成单一契约。

## 决策

- 历史为 0.3.0 功能，使用 **单 SQLite 数据库 + WAL**，单写线程、批量事务、预编译语句、只读查询连接；接口预留按日/月分区。
- 保留策略：
  - **默认保留 7 天**；
  - 用户可配置扩展保留至 **30 天**；
  - 容量上限默认 **2 GB**（7 天典型数据量目标 ≤1 GB）；
  - 超过 7 天的保留数据按 **1 分钟聚合**（均值/极值/占用最高进程）存入聚合表（`frames_minute` 等），原始 5 s 帧按 7 天清理；按需查询也可临时聚合；
  - 磁盘满/权限失败提示且不崩溃，清理不影响当前写入。
- 分层：Hot 10 分钟内存全采样（1 s）；Warm 5 s 帧（系统指标 + Top-20，可配 40/全部）；Cold 1 分钟聚合；Events 随保留策略。
- 数据包：`frames`、`process_samples`、`process_lifecycle`、`events`、`meta`（含 `schemaVersion`）、分钟聚合表；迁移按版本脚本执行，失败保留原库并提示。
- SQLite 依赖：`Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3`；精确版本在 `0.1-000` 依赖锁定阶段确定并写入 `Directory.Packages.props`/`packages.lock.json`；Phase 0 验证 AOT、单文件/原生库部署、`Batteries_V2.Init` 与裁剪兼容。单文件原生库部署由 ADR-0029 落地（内嵌 `e_sqlite3.dll` + 运行时校验释放加载），不改变单 exe 承诺。
- 路径与权限：`%LOCALAPPDATA%\WinTask\history\`，仅当前用户 ACL；导出 `.wtrace`（ZIP：manifest + SQLite + schema 版本 + SHA-256），导入只读并校验路径穿越/解压上限/恶意 SQLite；默认脱敏命令行/用户/路径/序列号/MAC/IP。

## 影响

- 统一任务清单 0.3-004/005/013、技术方案 5.1、AwAUI 方案历史章节、测试计划 0.3 门禁与指标规范 7.1。
- 查询 API 必须返回查询精度（秒级/分钟级）并标注缺测；不插值。
- 需要新增历史 writer/查询/保留/迁移/导出导入测试与 72 h soak 场景。

## 备选与取舍

- 默认 30 天：容量/写入压力更大且与原型“保留 7 天”不一致；改为默认 7 天、可扩展 30 天。
- 自研二进制格式：版本/恢复/压缩维护成本高，不采用；SQLite 体积/性能不达标再在接口后替换压缩实现。
- 关闭 WAL/单连接：吞吐与并发查询差，不采用。
