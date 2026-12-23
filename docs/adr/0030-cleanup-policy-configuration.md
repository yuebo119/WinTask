# ADR-0030：本地数据清理策略配置与后台调度

- 状态：已接受
- 日期：2026-12-23
- 关联：ADR-0029、`src/WinTask.Domain/Settings.cs`、`src/WinTask.Storage/LocalDataCleanup.cs`、`src/WinTask.Desktop/Program.cs`、`src/WinTask.UI/Overlays.cs`

## 背景

ADR-0029 实现了 GUI 启动时清理过期临时文件与旧 SQLite 原生库哈希目录。用户要求：

1. 把清理配置放到设置页，可选择清理策略（启动时/退出时/定时/手动等）、频率与残留判定时间，并让用户理解清理逻辑；
2. 确认启动时删除是否会造成界面卡顿。

原实现位于窗口创建前的启动关键路径（读取内嵌资源计算哈希 + 目录扫描/删除）：虽然通常只有毫秒级，但在磁盘/杀毒软件较慢或旧原生库较大时可能延迟窗口就绪。设置页也没有对应入口与手动清理能力。

## 决策

1. **新增 `CleanupSettings`**（`AppSettings.Cleanup`，schemaVersion 保持 1，向后兼容）：
   - `Trigger`：`OnStartup`（默认，推荐）、`OnExit`、`OnStartupAndExit`、`Periodic`、`Manual`；
   - `StaleTempMinutes`：10 / 60（默认）/ 1440 / 10080 分钟；
   - `PeriodicIntervalHours`：1 / 6 / 24（默认）小时，仅 `Periodic` 使用；
   - `RemoveOldNativeVersions`：默认开启。
   - `Normalize()` 将非法值回退默认值。
2. **后台调度**：
   - 启动：窗口就绪后 1.5 s 由 `Timer` 触发，在 `Task.Run` 后台线程执行；`OnStartupAndExit` 同时启用退出清理；
   - 退出：`RunGui` 的 `finally` 执行一次（失败仅记日志，不阻塞退出）；
   - 定时：`WinTaskApp` 每 15 s 检查一次，达到 `PeriodicIntervalHours` 后在后台线程执行；
   - 手动：设置页“立即清理”通过 `AppRuntime.LocalDataCleanup` 委托在后台线程执行，结果以 Toast 提示；
   - `LocalDataCleanup` 内部加锁串行化，避免手动/定时/退出并发；不受支持或非正的阈值回退为 1 小时；失败（占用/权限）直接跳过。
3. **白名单保持不变**：仍严格匹配 WinTask 自有精确文件名（`settings.json.tmp-<32 位小写十六进制 GUID>`、`rules.json.tmp-<32 位小写十六进制 GUID>`、`e_sqlite3.dll.<32 位小写十六进制 GUID>.tmp`）与 `native` 下仅含自有文件的旧哈希目录；不触碰历史数据库、导出/导入、设置、日志、`.corrupt` 备份或其他用户文件。
4. **设置页新增“清理”分类**：清理时机、残留判定时间、定时清理间隔（仅定时显示）、清理旧版 SQLite 原生库、立即清理按钮；说明清理逻辑、白名单、后台执行与失败跳过行为，并提示策略/阈值修改在下次对应时机生效。清理数量写入本地日志与 Toast（不含路径）。
5. **关于启动卡顿**：启动清理已移出启动关键路径，不再延迟窗口就绪；典型清理耗时在毫秒级，后台执行不阻塞采样与界面。

## 影响

- `settings.json` 新增 `cleanup` 对象；旧配置加载时补默认值（默认启动后后台清理，残留阈值 1 小时）。
- 清理日志类别为 `cleanup`，仅在清理数量 > 0 时记录。
- 验证：Engine 测试覆盖设置往返/归一化与白名单清理；Headless 测试覆盖设置页、策略切换与手动清理；AOT 实测默认启动/仅手动/退出三种策略（见 `docs/wintask-0.3.0-verification.md` §3.17）。

## 备选与取舍

- **保持无条件同步启动清理**：实现简单但位于启动关键路径；改为延迟后台执行。
- **每个刷新 tick/实时清理**：无收益且增加 I/O；提供启动/退出/定时/手动即可。
- **清理配置单独文件**：增加 schema/迁移成本；并入 `settings.json` 更一致。
- **服务端/遥测上传清理统计**：违反零遥测；仅写本地日志与界面提示。
