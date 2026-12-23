# ADR-0029：NativeAOT 单文件内嵌 SQLite 原生库

- 状态：已接受
- 日期：2026-12-23
- 关联：ADR-0002、ADR-0003、ADR-0025、ADR-0027、`src/WinTask.Storage/SqliteNativeLoader.cs`、`src/WinTask.Storage/WinTask.Storage.csproj`、`src/WinTask.Desktop/WinTask.Desktop.csproj`

## 背景

0.3.0 引入 `Microsoft.Data.Sqlite` 11.0.1 + `SQLite` 3.55.0 后，NativeAOT 发布目录除 `WinTask.exe` 外还会输出 `e_sqlite3.dll`。只复制 `WinTask.exe` 运行历史功能会因找不到原生库抛出 `TypeInitializationException`，破坏 ADR-0002/ADR-0020 的单文件交付承诺。

NativeAOT 不支持 CoreCLR 单文件发布器的 `IncludeNativeLibrariesForSelfExtract`：.NET 团队明确该机制只为 CoreCLR 单文件打包器保留、未为 NativeAOT 实现，且官方建议将原生库静态链接进可执行文件。SQLite NuGet 包只提供 Windows 动态库（无 `.lib` 静态库/合并源码）。

## 决策

1. **内嵌原生库**：`WinTask.Storage` 构建时通过 `SQLite` 包的 `GeneratePathProperty` 定位包目录，把当前目标 RID 的 `e_sqlite3.dll`（已支持 `win-x64`，预留 `win-arm64`）作为 `WinTask.Storage.Native.e_sqlite3.dll` 嵌入程序集资源。
2. **运行时校验释放并加载**：`SqliteNativeLoader.EnsureLoaded()` 在打开历史库前执行一次：
   - 开发/测试输出若存在旁置 `e_sqlite3.dll` 或 `runtimes/<rid>/native/e_sqlite3.dll`，直接 `NativeLibrary.Load`（保持 CoreCLR 测试与开发运行不变、不产生释放副作用）；
   - 否则计算内嵌资源 SHA-256，释放到 `%LOCALAPPDATA%\WinTask\native\<sha256>\e_sqlite3.dll`：临时文件写入、哈希校验后原子替换；已有同哈希文件直接复用；损坏文件会被重写；
   - 使用 `NativeLibrary.Load` 预加载后，SQLitePCLRaw provider 的 `DllImport("e_sqlite3")` 绑定到已加载模块；
   - 加载或释放失败返回结构化 `Result` 失败（历史功能降级并记录日志，不崩溃）。
3. **启动清理**：`LocalDataCleanup.RunOnStartup()` 在 GUI 启动时清理，只匹配 WinTask 自有精确命名：
   - 根目录超过 1 小时的 `settings.json.tmp-<32 位小写十六进制 GUID>` 与 `rules.json.tmp-<32 位小写十六进制 GUID>`（`SettingsStore` / `JsonRuleStore` 原子写入临时文件）；
   - `native` 各哈希目录内超过 1 小时的 `e_sqlite3.dll.<32 位小写十六进制 GUID>.tmp`（保留 1 小时内的在途写入；不匹配用户其他 `*.tmp-*` / `*.tmp` 文件）；
   - `native` 下名称为 64 位小写十六进制且不同于当前内嵌哈希的旧版本目录：仅当其为普通目录、不含子目录/重解析点且只包含 `e_sqlite3.dll` 或上述 native 临时文件时逐个删除文件再删除空目录；遇到任何其他文件或子目录则整体跳过；
   - `native` 根目录或目标目录为重解析点时跳过；被其他进程占用或无权限时忽略并留待下次启动重试；
   - 清理数量在启动日志中记录（仅计数，不含路径）；清理失败绝不阻塞启动。
4. **发布输出排除旁置 DLL**：`WinTask.Desktop` 在 `PublishAot=true` 时从 `ResolvedFileToPublish` 移除 `e_sqlite3.dll`；Release 交付仍为单 `WinTask.exe` + `SHA256SUMS.txt`。
5. 新增回归测试 `Storage_embeds_sqlite_native_library_for_single_file_release`（内嵌 PE 原生库资源）与 `Startup_cleanup_removes_stale_temp_files_and_obsolete_native_versions`（1 小时阈值、当前哈希目录/非哈希目录保留、旧哈希目录删除、含额外文件的旧目录/近似文件名保留）。

## 影响

- AOT `WinTask.exe` 体积 **24,573,952 → 26,633,728 字节**（约 +2.0 MB，对应 `e_sqlite3.dll` 2,048,512 字节、资源对齐与启动清理代码）。
- 首次使用历史库时在 `%LOCALAPPDATA%\WinTask\native\<sha256>\` 释放官方 SQLite 3.55.0 原生库（约 2.05 MB）；后续启动复用并校验哈希；SQLite 升级后使用新哈希目录，旧哈希目录由下次 GUI 启动清理。释放目录位于当前用户配置目录，写入失败时历史功能降级。
- 启动清理使 `%LOCALAPPDATA%\WinTask\` 中的异常退出临时文件与旧原生库目录不再无限累积。
- 提取文件不随 exe 签名，但每次加载前校验内嵌 SHA-256（`CryptographicOperations.FixedTimeEquals`），降低被替换/损坏的风险。
- 验证：发布目录不再包含 `e_sqlite3.dll`；仅复制 `WinTask.exe` 到临时目录并在全新 `%LOCALAPPDATA%` 运行，`--cli history --json --range 1h` 返回 `ok:true`，`--software` 启动探针可创建 `history.sqlite` 且日志无历史库错误；破坏已释放 DLL 后再次运行会自动重写为正确哈希并查询成功。

## 备选与取舍

- **保持旁置 `e_sqlite3.dll`**：违背单 exe 交付与更新流程（`release.ps1` 只复制 `WinTask.exe`），不采用。
- **`IncludeNativeLibrariesForSelfExtract=true`**：仅 CoreCLR 单文件打包器支持，NativeAOT 静默忽略，不采用。
- **静态链接 SQLite**：需自带/编译 `sqlite3.c` 并复刻官方编译选项与 MSVC 工具链，构建复杂度与升级成本高；可作为后续彻底移除运行时释放的优化项。
- **改用纯托管 SQLite**：无成熟 AOT 友好实现且偏离已锁定依赖，不采用。
