# ADR-0006：测试框架迁移到 TUnit（Microsoft.Testing.Platform）

- 状态：已接受
- 日期：2026-12-20
- 关联：`AGENTS.md` §4、ADR-0005、`docs/wintask-test-performance-plan.md`、`docs/wintask-phase0-verification.md`、`Directory.Packages.props`、`global.json`

## 背景

- 用户于 2026-12-20 明确要求：“测试框架使用 TUnit 替换 xunit，测试栈全部换成 TUnit 栈”。
- 迁移前三个测试项目（`WinTask.Domain.Tests`、`WinTask.Engine.Tests`、`WinTask.UI.HeadlessTests`）使用 `Microsoft.NET.Test.Sdk 18.13.0` + `xunit 2.9.3` + `xunit.runner.visualstudio 4.0.2`。
- 2026-12-20 核对 NuGet：TUnit 最新版为 **1.95.9**（同时提供 `TUnit.Core`、`TUnit.Engine`、`TUnit.Assertions` 等 1.95.9）。TUnit 构建在 Microsoft.Testing.Platform（MTP）之上，不支持 VSTest；官方要求测试项目使用 `OutputType=Exe`，只引用 `TUnit` 包，不能同时引用 `Microsoft.NET.Test.Sdk`。
- .NET 10+ SDK 支持 `dotnet test` 的 MTP 模式：在 `global.json` 配置 `"test": { "runner": "Microsoft.Testing.Platform" }` 后，`dotnet test` 直接运行 MTP 测试应用（无需 `TestingPlatformDotnetTestSupport` 或旧式 `--` 分隔）。

## 决策

- `Directory.Packages.props` 仅保留测试包 `TUnit 1.95.9`；移除 `Microsoft.NET.Test.Sdk`、`xunit`、`xunit.runner.visualstudio`。
- 三个测试项目统一设置 `<OutputType>Exe</OutputType>`，引用 `TUnit`；`WinTask.UI.HeadlessTests` 继续引用 `AwAUI.Headless`。`WinTask.Performance` 与 `WinTask.AotSmoke` 是控制台探针，不属于测试框架，保持原样。
- `global.json` 增加 `"test": { "runner": "Microsoft.Testing.Platform" }`；CI 使用 `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` 运行 TUnit/MTP 测试。
- 测试代码迁移到 TUnit 惯用写法：
  - `[Fact]` → `[Test]`，测试方法改为 `async Task`；
  - xUnit 静态断言 → `await Assert.That(actual)...` 流式断言；
  - 顺序敏感的集合比较使用 `IsEquivalentTo(expected, CollectionOrdering.Matching)`；
  - 单元素断言使用 `HasSingleItem()`，容差断言使用 `IsCloseTo(expected, tolerance)`，异常断言使用 `await Assert.That(() => ...).Throws<T>()`；
  - `ProcessTableHeadlessTests` 标注 `[NotInParallel("HeadlessUi")]`，避免共享 `ShadcnTheme`/Headless 状态的用例并行互相干扰；Domain/Engine 纯逻辑用例保持 TUnit 默认并行。
- 不引入 VSTest、`coverlet.collector`/`coverlet.msbuild`：TUnit 自带 Microsoft.Testing.Extensions.CodeCoverage 与 TRX 扩展；后续覆盖率使用 TUnit 内置扩展（`--coverage`/`--report-trx`）。
- 风险：TUnit 1.95.x 为 0.x 之后快速演进的测试框架，升级须重跑全部测试并更新验证记录；依赖版本由中央包管理与锁文件固定。

## 影响

- 已更新：`Directory.Packages.props`、`global.json`、三个测试项目的 `.csproj` 与 `packages.lock.json`、三个测试文件、`.github/workflows/ci.yml`、任务清单/Phase 0 验证记录/测试计划/架构依赖白名单/技术方案/AwAUI 方案/README/CHANGELOG 与 ADR 索引。
- 验证：TUnit 在 MTP 模式下发现并运行 **15/15** 用例（Domain 4、Engine 6、UI Headless 5；0 失败、0 跳过），Release 构建 0 警告 / 0 错误；断言与原 xUnit 测试保持同等判据，未删减测试或弱化断言。
- 非运行时依赖：TUnit 仅用于测试项目，不进入 `WinTask.exe` 运行时白名单或发布产物。

## 备选与取舍

- **保留 xUnit 并升级到 xUnit v3**：不符合用户明确要求使用 TUnit 栈。
- **TUnit 但使用 VSTest 兼容模式（`TestingPlatformDotnetTestSupport=true`）**：官方将 .NET 10+ 的 VSTest 模式视为旧路径，且需保留额外 MSBuild 配置；采用 `global.json` 的 MTP 原生模式。
- **将性能/AOT 探针也改为 TUnit 测试**：它们是独立控制台测量/冒烟程序，依赖命令行参数与 JSON 输出，改为测试框架会改变用途，本次不迁移。
