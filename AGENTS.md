# AGENTS.md

本文件是 WinTask 项目中 AI 代理与自动化工具的协作约定，也适用于人类贡献者。开发期统一名称 **WinTask**；对外公开品牌、商标与商店名称待商业化前再评估。

## 1. 项目定位

- 目标：高性能、低延迟、低内存的 **Windows 任务管理器替代品**；先做好 Windows，再扩展到 Linux/macOS。
- 技术栈：**C# 15 / .NET 11 NativeAOT + AwAUI + Shadcn + Tailwind v4 + Lucide + SQLite（0.3.0）**；单 `WinTask.exe` 多子模式。
- 目标平台：Windows 10 22H2 x64（19045）最低；Windows 10 LTSC 2021 做 .NET 11 官方支持验证；Windows 11 23H2+ 主力；ARM64 后续。
- 核心原则：**性能优先、功能分层延迟**；UI 永不等待；数据可解释；默认安全；单文件；MIT；完全免费开源、零遥测。
- 版本规则：`0.1.0` 首发；`0.2.0`/`0.3.0`/`0.4.0` 逐项叠加；`0.x.y` 只修缺陷/安全/小体验；`1.0.0` 必须用户人工确认。

## 2. 权威文档顺序

冲突时按以下顺序取更具体的规范：

1. `docs/wintask-architecture-design.md` — 架构与 Q1–Q14 决策
2. `docs/wintask-task-list.md` — 版本范围与验收表
3. `docs/wintask-ui-ux-spec.md` — UI/UX 细节
4. `docs/wintask-context-menu-spec.md` — 各页面右键菜单与平铺入口
5. `docs/wintask-layout-and-drag-spec.md` — 窗口尺寸适配、拖拽交互与响应式排版
6. `docs/wintask-metrics-spec.md` — 指标口径/单位/缺失语义
7. `docs/wintask-security-ipc-design.md` — 权限/IPC/安全
8. `docs/wintask-test-performance-plan.md` — 测试与性能门禁
9. `docs/wintask-technical-solution.md` — 技术方案汇总
10. `docs/awaui-dotnet11-technical-plan.md` — AwAUI 技术方案与 CLI 说明

完整索引见 `docs/README.md`；关键决策记录见 `docs/adr/`。

## 3. 仓库规则

- **不提交**：密钥、签名材料（`*.pfx`/`*.snk`/`*.key`）、个人数据、未脱敏日志、命令行/用户名/URL 参数。
- 提交前检查 `git status`；只提交本任务文件；提交信息用简体中文，说明真实改动与目的。
- 首次提交需用户明确授权；用户已在 2026-12-20 明确授权任务进行中的自动提交（见 3.1）；推送/发布仍需单独授权。
- 运行命令一律使用 Windows PowerShell 写法；本机工具 Shell 按实时环境判断。

### 3.1 任务进行中的自动提交（用户 2026-12-20 明确授权）

- 在实现任务执行过程中，每完成一个可验证的逻辑单元（构建/测试/格式/文档链接等最小验证通过，且差异只属于该单元），直接执行 `git add <本任务相关文件>` 与 `git commit`，无需逐次询问；提交信息使用中文「类型(范围)：描述」，中文全角冒号，首行 ≤100 字符，说明真实改动与目的。
- 逻辑单元按功能聚合，禁止一个文件一提交；相关文档、测试与代码可随对应功能同一提交。中间态或仍在迭代的设计草稿不提交，并在回复中说明。
- 自动提交只暂存本任务文件；不得夹带用户未提交改动、密钥/签名材料、`bin/`、`obj/`、`artifacts/`、日志或临时脚本。发现工作区有无法区分的用户改动时，只暂存明确属于本任务的文件，并在回复中列出。
- 提交前运行可执行的最小验证（构建、测试、格式检查、文档链接检查等）；验证失败不提交，先修复或说明阻塞。
- 推送、发布、部署、外部上传、合并 PR 仍需单独明确授权；强推、硬重置、批量删除等危险操作不自动执行。
- 收口时工作区应保持干净（仅保留 .gitignore 排除的本地文件），并在最终回复中列出本次提交哈希、改动摘要与已验证结果。

## 4. 架构与实现规则

- **单向数据流**：全量快照为骨架 + ETW 事件增量 + 元数据按需；查询只读快照；命令异步经策略/权限管线，不直接改快照。
- **分层**：`WinTask.Domain`（纯模型，只依赖 BCL）→ `WinTask.Engine`（端口接口）→ `WinTask.Windows`（互操作适配器）→ `WinTask.Storage`；`WinTask.UI` 只依赖 Domain/Engine 视图模型与 AwAUI；`WinTask.Desktop` 是唯一组合根。UI 禁止直接 P/Invoke/`Microsoft.Win32`。
- **内存**：SoA 结构数组 + 池化不可变快照租约 + 独立元数据缓存；禁止无租约共享；最后持有者归还池。
- **采样**：专用采样线程，前台 1 s / 后台 5 s；每源健康 + 预算超时 + 降级/旧值/缺测；有界队列丢旧；不可用不显示 0。
- **错误**：预期失败走结构化 `Result<T, WinTaskError>`；异常只留给 bug/不可恢复；边界统一翻译，不把系统堆栈抛给 UI。
- **AOT/裁剪**：禁止运行期反射、`Type.GetType`、`dynamic`、EF Core、Newtonsoft、WMI/System.Management；使用源生成（System.Text.Json、CsWin32、`GeneratedComInterface`、`LibraryImport`）。
- **依赖**：运行时白名单仅 AwAUI/Shadcn/Tailwind/Charts/Lucide、`Microsoft.Data.Sqlite`（0.3.0）；新增必须写 ADR 并更新架构文档；不修改 AwAUI 源码。
- **依赖版本**：项目引用的包或库如果没有明确版本说明（ADR、任务要求或显式锁定），默认使用最新版本与最新特性；允许使用预览版（preview/prerelease）。实际解析出的版本须通过构建与测试验证后锁定，并在提交说明中注明预览版及风险；已有明确版本说明或 ADR 锁定的依赖按该说明执行。

## 5. AwAUI / Shadcn 硬规则

- 只有 6 个内建标签：`div`、`text`、`span`、`img`、`svg`、`input`；不输出 HTML 标签。
- 内建标签用小写 `class="..."`；C#/`.awaui` 组件用 PascalCase `Class="..."`。
- 没有 `<LucideIcon>` 组件；用 `<Icon Document="@LucideIcons.X" Size="16px" />`。
- 窗口用 `WindowOptions`（`DesktopApplicationLifetime`/`SingleViewApplicationLifetime`），不要 `new Window { Width = ... }`。
- Shadcn 项目 csproj 设 `<AwAUIMarkupBuiltInNamespaces>none</AwAUIMarkupBuiltInNamespaces>`，避免组件标签冲突。
- `@foreach` 必须 `@key`；`State<List<T>>` 用 `Update(...)` 替换引用，不原地 Add。
- 16 ms 循环/`OnScroll`/`OnPointerMove` 内不改 `State<T>`；高频数值/滚动用 `BindVisual`、`SetStyleOverride`、`InvalidatePaint` 等零重建路径。
- 列表 >100 项用虚拟化（`ItemsRepeater`/`Virtualizer`）；行高固定；保持 O(1) StyleSharing。
- 只使用 Shadcn 一套组件栈；不混用其他组件栈或主题体系。

## 6. UI 实现规则（对应 UI/UX 规范）

- 当前布局（0.3.0）：现代无边框壳层/经典菜单栏（`文件/选项/查看/帮助`）+ 标签页（进程/性能/服务/启动/连接/历史，全部启用）+ 底部状态栏；设置 13 分类；历史页、Why Slow 诊断、规则、清理/更新与只读 CLI/MCP 均已实现（0.1.0 历史占位行为已由 0.2.0/0.3.0 替代）。
- 进程页全宽表格；双击/右键/Enter 打开默认 448 px、可拖 360–640 px 的非模态详情 Sheet（≤860 px 底部抽屉）；不设独立用户页。
- 性能页：页面内左侧资源列表 + 右侧大图 + 统计卡；硬件/电池详情用非模态 Sheet；图表默认 60 s。
- 默认列：名称、状态、CPU、内存、磁盘、网络、GPU、电源使用情况（估算）；列头系统汇总；全部列可点击排序、拖动换位与拖动边界调宽（无横向滚动条）；语义热图。
- 数字格式/单位/N/A 排序以 `docs/wintask-metrics-spec.md` 为准；`—`/N/A 永远排最后，0 与 N/A 严格区分。
- 危险动作确认矩阵、关键进程硬保护、快捷键、无障碍与本地化按 UI/安全文档执行。

## 7. 指标与数据规则

- CPU 标准口径：`Δ进程CPU时间 ÷ (ΔWall × 逻辑处理器数) × 100`；旧 TM CPU Utility 为近似对照，不伪造。
- 内存默认 Private Working Set；系统使用中 = 物理总量 − 可用；共享页不重复计入。
- GPU/NPU 取最忙引擎并显示引擎名；磁盘活动时间与吞吐分开；网络 ETW 按 PID，无法归属显示未知。
- 电源使用情况为 5 档语义估算，不显示瓦数。
- 采样/时间/缺失/过期语义见指标文档；不插值、不伪造。

## 8. 权限与安全规则

- 默认标准权限；按次 UAC Helper；无常驻服务/驱动；默认不替换任务管理器。
- 提权 Helper：命名管道 + `PIPE_REJECT_REMOTE_CLIENTS` + 显式 ACL；校验 PID/映像路径/Authenticode 签名/用户 SID/会话/高完整性/一次性 nonce；单次连接、单命令、执行后退出。
- 命令白名单 + `ProcessKey` + 有界参数；不接受任意路径/命令行；破坏性操作不自动重试。
- IFEO：默认关闭；启用前 UAC+自检；写 `Debugger` 前备份；不删除 `taskmgr.exe`；安全模式不启用；一键恢复。
- 更新：GitHub Releases 官方 HTTPS（启动延迟检查可配置，默认开启；关于页可手动检查）+ `SHA256SUMS.txt`/资产摘要/SHA-256/Authenticode 校验；稳定 SemVer 与 tag/资产一致性校验；未签名构建需确认；更新器等待旧进程退出、5 s 健康窗口，失败回滚并保留旧版。
- 日志：只写本地；不记录命令行/用户名/URL 参数/文件路径；零遥测。

## 9. 测试与性能规则

- 测试对象：Domain/Engine/ViewLogic 纯单元；UI 用 AwAUI.Headless + 黄金截图；Windows 集成在 VM；性能在物理基准机。
- 质量门禁：`dotnet format --verify-no-changes`、SDK 分析器 warnings-as-errors、AOT/trim 警告清零、`dotnet list package --vulnerable`、单测全过。
- 覆盖率：Domain/Engine/ViewLogic 行覆盖 ≥80%；UI 用 Headless 关键路径与黄金截图替代硬覆盖率。
- 性能门禁：冷启动 ≤400 ms、热启动 ≤150 ms、切页 ≤50 ms、1000 行滚动 60 fps（P95 ≤16.7 ms）、排序 ≤100 ms、选中/键盘 ≤16 ms、UI tick ≤4 ms、空闲 CPU ≤0.2% 单核、空闲工作集 ≤80 MB（目标 60 MB）。
- 性能测量：预热 1 次 + 正式 5 次取 P95；同机基线回退 >10% 判失败；原始数据随版本归档。
- 禁止用删测试、弱化断言、跳过测试（TUnit `Skip`）或压制警告取得通过。

## 10. 常用命令（脚手架落地后）

```powershell
dotnet build WinTask.slnx -c Release
dotnet test --solution WinTask.slnx
dotnet format --verify-no-changes
awaui format --check .
awaui check .
dotnet publish src/WinTask.Desktop -c Release -r win-x64 -p:PublishAot=true
```

AwAUI CLI 是开发/CI 便利层，不是构建必需；正常 `dotnet build` 会自动编译 `.awaui`。详见 `docs/awaui-dotnet11-technical-plan.md` 1.4 节。

## 11. AwAUI UI 验证流程

- 修改 UI 前：`awaui debug snapshot --project <project>`（复用已有窗口/会话，不要猜 session）。
- 修改后：`awaui debug verify --since <revision> --project <project>`；视觉类加 `--screenshot` 核对。
- 失败时查 `awaui debug logs --project <project>`；不要把重启/超时/普通重绘当作已验证热重载。
- 截图/日志可能含隐私数据，只留本地。

## 12. 不做的事

- 不修改 AwAUI 源码；不在页面里打补丁。
- 不引入 EF Core、反射 ORM、WMI、dynamic、运行期代码生成。
- 不默认安装服务/驱动；不默认管理员；不默认替换任务管理器；不默认联网/遥测。
- 不为 Linux/macOS 写兼容层或跨平台测试（0.1.0–0.3.0 只做 Windows）。
- 不做内核传感器/内核驱动（0.1.0–0.3.0）；不做 CPU/主板温度。
- 不提交密钥、签名材料、个人数据与未脱敏日志；原型截图等本地产物按 `.gitignore` 排除。

## 13. 交付要求

- 改动前先复述目标与验收标准；改动后用当前源码和新产物实际验证。
- 交付说明：改动与取舍、实际验证与结果、未验证项、外部效应。
- 涉及权限/数据/兼容性/跨模块/不可逆变更，先查影响与恢复方法，必要时先更新文档/ADR。
