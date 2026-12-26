# AGENTS.md

WinTask 是高性能、低延迟、低内存的 Windows 任务管理器替代品；C# 15 / .NET 11 NativeAOT + AwAUI + Shadcn + Tailwind v4 + Lucide + SQLite（0.3.0）；单 `WinTask.exe` 多子模式。核心原则：性能优先、功能分层延迟；UI 永不等待；数据可解释；默认安全；单文件；MIT、免费开源、零遥测。

目标平台 Windows 10 22H2 x64（19045）最低，Windows 11 23H2+ 主力，ARM64 后续；只做 Windows，不写兼容层或跨平台测试。版本规则：`0.1.0` 首发，`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加，`0.x.y` 只修缺陷/安全/小体验，`1.0.0` 需用户人工确认。

## 权威文档与检查入口

规范与指标口径索引见 `docs/README.md`；冲突时按其中权威顺序取更具体规范，重大决策补 ADR。
自动守卫：`tests/WinTask.ArchitectureTests` 与 `.github/workflows/ci.yml`；新增可自动化规则优先加测试，不要只写说明。
常用命令（TUnit/Microsoft.Testing.Platform，net11.0，C# preview）：
`dotnet build WinTask.slnx -c Release`、`dotnet test --solution WinTask.slnx -c Release`、`dotnet format WinTask.slnx --verify-no-changes`。

## 架构、数据与实现规则

- 单向数据流：全量快照为骨架 + ETW 事件增量 + 元数据按需；查询只读快照；命令异步经策略/权限管线，不直接改快照。
- 分层：`WinTask.Domain`（纯模型，只依赖 BCL）→ `WinTask.Engine`（端口）→ `WinTask.Windows`（互操作适配器）/`WinTask.Storage`；`WinTask.UI` 只依赖 Domain/Engine 与 AwAUI；`WinTask.Desktop` 是唯一组合根。UI 禁止直接 P/Invoke/`Microsoft.Win32`；互操作只放在 `WinTask.Windows/Interop/`，使用 `LibraryImport`；WinRT 仅限 `WinTask.Windows/Bluetooth/`（ADR-0053，ArchitectureTests 强制）。
- 内存：列式 SoA `ProcessColumns` + `SnapshotPool`/`SnapshotLease` 池化不可变快照 + 独立元数据缓存；禁止无租约共享；最后持有者归还池。
- 采样：`SamplingCoordinator` 固定节拍（前台 1 s/后台 5 s）、常驻源 worker 单飞、源预算 min(interval×40%,300 ms)、发布截止 min(interval×50%,400 ms)、无 barrier 最新值发布、源级新鲜度（ADR-0052）；不可用不显示 0。
- 错误：预期失败走结构化 `Result<T>` + `WinTaskError`；异常只留给 bug/不可恢复；边界统一翻译，不把系统堆栈抛给 UI。
- 指标：CPU 标准口径 `Δ进程CPU时间 ÷ (ΔWall × 逻辑处理器数) × 100`；内存默认 Private Working Set；GPU/NPU 取最忙引擎并显示引擎名；磁盘活动时间与吞吐分开；网络 ETW 按 PID，无法归属显示未知；电源使用情况为 5 档语义估算，不显示瓦数；**N/A/`—` 永远排在最后（升序降序一致）；真实 0 与 N/A 严格区分；不插值、不伪造**。完整口径见 `docs/wintask-metrics-spec.md`。
- AOT/依赖：禁止运行期反射、`Type.GetType`、`dynamic`、EF Core、Newtonsoft、WMI/System.Management；JSON 用 `JsonSerializerContext` 源生成，互操作用 `LibraryImport`；新增运行时依赖写 ADR 并更新架构文档；不修改 AwAUI 源码。
- 依赖版本：以 `Directory.Packages.props` 与 `packages.lock.json` 为准（`--locked-mode`）；新增/升级依赖须写 ADR、验证构建/测试/漏洞审计，并在提交说明注明预览版及风险。

## AwAUI 与 UI 规则

- 只使用 Shadcn 一套组件栈，不混用其他组件栈或主题体系；不在页面里打补丁；标记硬规则（内建标签、class/Class 大小写、无 `LucideIcon`、`@foreach` 必须 `@key`、`AwAUIMarkupBuiltInNamespaces=none`）由 ArchitectureTests 校验。
- 窗口用 `WindowOptions`（`DesktopApplicationLifetime`/`SingleViewApplicationLifetime`）；`State<T>` 承载离散 UI/快照状态，高频循环/`OnScroll`/`OnPointerMove` 不重建元素树或改 `State<T>`，走 `DrawingSurface` + `InvalidatePaint`、`VisualProps` 纯合成拖拽、`SetStyleOverride` 等零重建路径。
- 实际 UI 模式：进程表用自绘虚拟化 `ProcessTable`（列式行视图 + 语义池），服务/启动/连接表用固定行高 `ManagementVirtualizer`，列表只挂载可见行 + overscan；UI 布局、Sheet 尺寸、默认列、热图、确认矩阵、快捷键、无障碍、本地化按 `docs/README.md` 规格；实现状态以代码与验证记录为准。

## 安全、权限与隐私

- 默认标准权限；按次 UAC Helper；无常驻服务/驱动/内核传感器；不默认管理员或替换任务管理器；零遥测；仅版本更新检查（默认延迟 15 s，可关闭）访问 GitHub Releases；日志只写本地且脱敏，不记录命令行/用户名/URL 参数/文件路径。
- 提权 Helper：命名管道 + `PIPE_REJECT_REMOTE_CLIENTS` + 显式 ACL；校验 PID/映像路径/Authenticode 签名/用户 SID/会话/高完整性/一次性 nonce；单次连接、单命令、执行后退出；命令白名单 + `ProcessKey` + 有界参数；破坏性操作不自动重试。
- IFEO：默认关闭；启用前 UAC+自检；写 `Debugger` 前备份；不删除 `taskmgr.exe`；安全模式不启用；一键恢复。
- 更新：GitHub Releases 官方 HTTPS；校验 `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode；稳定 SemVer 与 tag/资产一致性；未签名构建需确认；更新器等待旧进程退出、5 s 健康窗口，失败回滚并保留旧版。

## 测试、性能与交付

- 测试分层：Domain/Engine/ViewLogic 纯单元（TUnit）；UI 用 AwAUI.Headless 与 GoldenShots 离屏截图/英文扫描；Windows 集成测试随 CI 在 windows-2022 执行（VM 矩阵按 ADR-0014 不做）；性能门禁在物理基准机，CI 跑性能冒烟。
- 质量门禁：`dotnet format --verify-no-changes`、SDK 分析器 warnings-as-errors、AOT/trim 警告清零、`dotnet list package --vulnerable`、单测全过；Domain/Engine/ViewLogic 行覆盖目标 ≥80%（需本地报告）。
- 性能门禁：冷启动 ≤400 ms、热启动 ≤150 ms、切页 ≤50 ms、1000 行滚动 60 fps（P95 ≤16.7 ms）、排序 ≤100 ms、选中/键盘 ≤16 ms、UI tick ≤4 ms、空闲 CPU ≤0.2% 单核、空闲工作集 ≤80 MB（目标 60 MB）；预热 1 次 + 正式 5 次取 P95；同机回退 >10% 判失败；原始数据随版本归档；7 天 soak 仅冒烟验证。
- 禁止删测试、弱化断言、跳过测试或压制警告；用当前源码与新产物验证，缺数据/未执行不算通过；交付说明写清改动与取舍、实际验证与结果、未验证项、外部效应。
- 改动前复述目标/验收标准；只改必要范围，保留用户未提交改动；跨模块/权限/数据/兼容性/不可逆变更先查影响与恢复方法，必要时先更新文档/ADR。
- 不做：内核驱动/内核传感器、CPU/主板温度、跨平台兼容层与测试；`docs/screenshots/`、`artifacts/`、`TestResults/`、`local/` 等按 `.gitignore` 排除，不当作源码或规格。

## 仓库与提交规则

- 手工命令用 Windows PowerShell 写法；工具 Shell 按实时环境判断。
- 不提交密钥、签名材料（`*.pfx`/`*.snk`/`*.key`）、个人数据、未脱敏日志、命令行/用户名/URL 参数。
- 自动提交（用户 2026-12-20 授权）：完成可验证逻辑单元后直接 `git add <本任务文件>` 与 `git commit`，信息用中文 `类型(范围)：描述`（全角冒号、首行 ≤100 字符），按功能聚合；首次提交需用户授权；提交前查 `git status` 并运行最小验证（构建/测试/格式等），验证失败不提交；只暂存本任务文件，不夹带密钥、签名材料、个人数据、`bin/`、`obj/`、`artifacts/`、日志或临时脚本；无法区分用户改动时只暂存本任务文件并列出；中间态/草稿不提交并说明；推送、发布、部署、外部上传、合并需单独授权；收口保持工作区干净并列出提交哈希、摘要与已验证结果。
