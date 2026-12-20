# WinTask Phase 0 实现验证记录（AwAUI / ProcessTable / AOT / 性能）

| 项目 | 内容 |
|---|---|
| 日期 | 2026-12-20 |
| 环境 | Windows 10 22H2 x64（19045）；.NET SDK 11.0.101；运行时 11.0.1；32 逻辑处理器；AwAUI **0.3.0-preview.1**（预览版，ADR-0005）；`awaui` CLI 未安装（可选） |
| 结论 | `0.1-000` 工程脚手架、依赖锁、CI 基线完成；AwAUI 0.3.0-preview.1 + Shadcn/Tailwind/Markup 可编译并在 Headless 渲染；虚拟化 `ProcessTable` 1000 行仅实现 28–33 行；NativeAOT 发布成功并启动窗口；性能基线已归档。 |

---

## 1. 解决方案与依赖

```text
WinTask.slnx
├─ src/WinTask.Domain        # ProcessKey/MetricValue/Result/ProcessRow
├─ src/WinTask.Engine        # ProcessViewLogic、ProcessRowFactory、端口接口
├─ src/WinTask.Windows       # Windows 适配器占位（仅 BCL + 互操作，不引用 UI/AwAUI）
├─ src/WinTask.Storage       # 本地数据路径占位（0.3.0 SQLite 预留）
├─ src/WinTask.UI            # ProcessTable（虚拟化 C# 组件）+ ShellPage.awaui（Shadcn/Tailwind）
├─ src/WinTask.Desktop       # 唯一组合根；WinExe；单 exe 子模式预留
└─ tests/
   ├─ WinTask.Domain.Tests
   ├─ WinTask.Engine.Tests
   ├─ WinTask.UI.HeadlessTests
   ├─ WinTask.Performance
   └─ WinTask.AotSmoke
```

- `global.json`：SDK `11.0.101`，`rollForward=latestFeature`，`allowPrerelease=false`。
- `Directory.Build.props`：`net11.0`、`LangVersion=preview`、`Nullable=enable`、`TreatWarningsAsErrors=true`、`AnalysisLevel=latest`、`ManagePackageVersionsCentrally=true`、`RestorePackagesWithLockFile=true`。
- `Directory.Packages.props`：AwAUI 家族全部锁定 **0.3.0-preview.1**（预览版，见 ADR-0005）；`WinTask.Desktop` 使用 `AwAUI.Desktop.App` + `AwAUI.Shadcn` 的 0.3 推荐入口组合；`WinTask.UI` 使用 `AwAUI` + `AwAUI.Markup` + `AwAUI.Shadcn` + `AwAUI.Tailwind` + `AwAUI.Icons.Lucide`；Headless 测试使用 `AwAUI.Headless`。
- 测试栈：TUnit **1.95.9**（ADR-0006，Microsoft.Testing.Platform）；三个测试项目设置 `OutputType=Exe` 且仅引用 `TUnit`（Headless 另引用 `AwAUI.Headless`），不再引用 `Microsoft.NET.Test.Sdk`/`xunit`/`xunit.runner.visualstudio`；`global.json` 设置 `"test": { "runner": "Microsoft.Testing.Platform" }`。
- 每个项目均有 `packages.lock.json`；重新生成不含 RID 的干净锁文件后，`dotnet restore WinTask.slnx --locked-mode` 通过。
- 组合根入口：`AwAppBuilder.Create().UseShadcnTheme().Run<WinTaskApp>(args)`；`WinTaskApp` 使用 `CreateMainView()` 与 `ConfigureMainWindow(WindowOptions)`，`--software` / `AWAUI_RENDERER=software` 由 0.3 构建器统一处理。
- `src/WinTask.Desktop/WinTask.Desktop.csproj` 嵌入 `assets/branding/wintask.ico`（ApplicationIcon）与 `wintask-icon-256.png`（WindowOptions.Icon），窗口配置 `1240×800`、最小 `960×600`、`WindowDecorations.None`、`WindowBackdrop.Mica`。
- `.github/workflows/ci.yml`：locked restore → build → format → test → vulnerability audit → AotSmoke publish/run → Desktop AOT publish → performance smoke → artifact upload。本地逐条等价命令已执行；GitHub 远端首次运行待仓库配置远程后验证。

---

## 2. 功能与 Headless 验证

| 项目 | 结果 |
|---|---|
| `dotnet build WinTask.slnx -c Release --no-restore` | 成功；**0 警告 / 0 错误** |
| `dotnet test --solution WinTask.slnx -c Release --no-build --no-restore` | **15/15 通过**（TUnit + Microsoft.Testing.Platform）：Domain 4、Engine 6、UI Headless 5；0 失败、0 跳过 |
| `dotnet format WinTask.slnx --verify-no-changes --no-restore` | 通过 |
| `dotnet list WinTask.slnx package --vulnerable --include-transitive` | 全部项目无已知漏洞包 |
| Headless：`ProcessTable` 1000 行 | 仅实现 **28** 行（滚动最大 **33** 行）；总高度 32000 px；滚动到末尾可实现第 1000 行 |
| Headless：搜索/排序 | `Blender #0001` 搜索仅 1 行；N/A 值升/降序均排最后；稳定排序通过 |
| Headless：`ShellPage.awaui` + Shadcn | `ShadcnTheme.Register()` 后正常渲染，包含虚拟化进程表与 Shadcn Badge/Button/Card/Input |
| Headless：`HeadlessPlatform` | 可创建窗口，平台名 `Headless` |
| AOT 冒烟 | `WinTask.AotSmoke.exe` **7.35 MiB（7.7 MB，7,705,600 字节）**；运行输出 `realized=28, rows=1000, shadcn=registered`，退出码 0 |

> 说明：Headless 使用 `TestTextEngine` + `RenderPipeline`（软件布局/绘制管线），验证的是组件树、虚拟化与样式/布局路径；不是 GPU 渲染帧率或真实系统采集性能。
>
> TUnit 迁移说明：全部 15 个用例改为 `async Task` + `await Assert.That(...)` 流式断言，顺序敏感集合比较使用 `IsEquivalentTo(..., CollectionOrdering.Matching)`；`ProcessTableHeadlessTests` 标注 `[NotInParallel("HeadlessUi")]` 保护共享的 `ShadcnTheme`/Headless 状态；测试报告默认输出到 `TestResults/`（已在 `.gitignore` 忽略）。

---

## 3. NativeAOT 与 Desktop 启动冒烟

- 发布命令：`dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true -o artifacts/publish/win-x64`
- 结果：成功，**0 警告 / 0 错误**；单文件 `WinTask.exe` **12.0 MiB（12.6 MB，12,599,296 字节）**（另有 PDB 等调试文件；发布归档时应排除 PDB）。
- 启动冒烟：`WinTask.exe --software` 启动 4 秒后检查：
  - `HasExited=false`、`MainWindowTitle=WinTask`、`Responding=true`
  - `WorkingSetMB=98.7`、`PrivateMB=72.3`（工作集高于 0.1.0 发布门禁 80 MB，需在 0.1.0 优化）
- 未验证：GPU 渲染路径（本次以 `--software` 启动）、多显示器/200% DPI/IME/UIA/Narrator、Mica 实机视觉核对；0.3.0-preview.1 的预览 API 仍可能在后续版本变动。

---

## 4. 性能基线（1000 行合成进程）

命令：`dotnet run --project tests/WinTask.Performance -c Release -- --rows 1000 --iterations 30 --out artifacts/perf/upgrade-awaui-0.3.0-preview.1.json`

| 指标 | 结果 | 说明 |
|---|---|---|
| 排序（`ProcessViewLogic.FilterAndSort`，1000 行） | 平均 **0.50 ms**；P95 **0.99 ms**；最大 **3.32 ms** | 远低于 0.1.0 排序门禁 ≤100 ms；含过滤/排序数组与稳定索引分配 |
| Headless 首次挂载 + 稳定帧 | **286.78 ms** | 含首次样式/布局/管线建立，不是冷启动指标；冷启动需在真实窗口探针测量 |
| 平滑滚动（每帧 96 px，30 帧） | P95 **5.31 ms**；最大 **15.96 ms** | 达到 60 fps 的 P95 ≤16.7 ms 目标（Headless 软件管线）；单帧最大有抖动，需在真实渲染路径复测 |
| 跳转滚动（每次跳约 1/30 总高度，30 帧） | P95 **28.57 ms**；最大 **31.87 ms** | 较 0.2.26 基线（P95 58.84 ms）下降约一半，但仍未达到 16.7 ms；列为 0.1.0 优化项（行复用/布局缓存/减少样式重建） |
| 实现行数 | 初始 **28**；滚动最大 **33** | 1000 行仅挂载可见行 + overscan，符合虚拟化目标（20–30 + overscan） |
| 总滚动高度 | **32000 px** | 1000 × 32 px，行高固定 |

**结论与缺口**：ProcessTable 虚拟化正确性、排序性能与 Headless 平滑滚动已达标；**跳转滚动 P95 28.57 ms、Desktop 工作集 98.7 MB、真实 GPU/窗口冷启动与 UI tick 尚未达标或未测**，属于 0.1.0 性能优化与真实基准机验证范围，不阻塞进入 0.1-001。

---

## 5. 下一步

1. 新窗口按 `docs/wintask-task-list.md` 从 `0.1-001` 开始：NativeAOT 单文件壳/组合根/单实例、现代壳层、Domain/Engine 端口与采样垂直切片。
2. Phase 0 尚需在真实环境补做：NT 快照/PDH/ETW/硬件详情/SMART/电池/托盘/热键/IFEO spike，UIA/IME/Mica/200% DPI/多屏，GPU 渲染路径与真实窗口性能探针。
3. 0.1.0 发布前评估 AwAUI 0.3 稳定版升级或记录继续使用 0.3.0-preview.1 的理由；每次 AwAUI 升级重跑本记录中的验证项。
4. 每完成一个逻辑单元按 `AGENTS.md` §3.1 自动提交，推送/发布仍需单独授权。
