# ADR-0060：32 位进程识别回退与统一位数徽章

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[wintask-metrics-spec.md](../wintask-metrics-spec.md)、[wintask-ui-ux-spec.md](../wintask-ui-ux-spec.md)、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §53、ADR-0035、`ProcessFlagProbe.cs`、`PeImageInspector.cs`、`ProcessViewLogic.cs`、`ProcessTablePainter.cs`、`ProcessPage.cs`、`ShellStyles.cs`

## 背景

用户反馈进程列表的 32 位标识不够清楚且覆盖不完整：截图中 `AlibabaProtect.exe`、`QQPCRTP.exe`、`qmbsrv.exe`、`LenovoVantageService.exe`、`LenovoVantage-(VantageCoreAddin).exe` 等受保护/跨权限 32 位进程未标记；`腾讯电脑管家` 等混合树在主程序为 32 位时组行也不标记；原名称列徽章为 16 px 无描边低对比度标签，详情头部使用透明 `.wt-status-badge.group` 样式，表格与详情视觉不统一。

根因：

1. ADR-0035 的位数识别仅依赖 `IsWow64Process2`，需要 `OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)` 句柄；受保护/跨权限进程打开失败即视为未知（false），而对应真实映像路径现在已可由统一路径解析器取得。
2. 分组聚合仅当全部成员均为 32 位才设置 `Is32Bit`，主程序为 32 位而含 64 位辅助进程的混合组被漏标，与 Windows 任务管理器按应用主程序展示位数的语义不一致。
3. 进程表自绘徽章 16 px、`palette.Muted` 底 + `palette.MutedFg` 字、无描边；详情使用透明 group 样式，二者与统一徽章风格不一致。

## 决策

1. **位数识别回退（后台标志缓存线程）**
   - 保留已打开的活进程 `IsWow64Process2` 为权威结果（可正确处理 IL-only AnyCPU 进程实际运行位数）。
   - `OpenProcess` 失败或 `IsWow64Process2` 失败时，通过共享 `ProcessImagePathResolver.ResolveFallback(pid, processName)` 取真实映像路径，再由 `PeImageInspector` 读取 PE `Machine` 与 CLR `CorFlags`：`I386 (0x014c)` / `ARMNT (0x01c4)` 且为 native 或 CLI 含 `32BITREQUIRED`/`32BITPREFERRED` → 32 位；`AMD64`/`ARM64`/`IA64` → 非 32 位；IL-only AnyCPU 无法从文件判定 → 保持未知（false），不猜测；路径/损坏文件/读取失败 → 未知。
   - `PeImageInspector` 以有界路径缓存（512 项）记录结果，仅后台读取头/节表，不在采样或 UI 热路径执行；不新增 P/Invoke、依赖或反射。
   - `ProcessFlagCache` 队列随请求携带快照进程名；`ProcessFlagProbe.TryQuery` 保留原无参重载、新增带路径解析器重载供缓存调用。

2. **分组位数语义**
   - 统一树分组与扁平可执行文件名分组的组行 `Is32Bit` 取主程序/主进程（`Primary`，无效时回退 `Root`）的位数；子行各自保留自身位数。
   - 主程序 32 位 + 64 位辅助进程的组显示 `32 位`；主程序 64 位 + 32 位子进程的组不显示，仅子行显示。混合组不再要求全组成员 32 位。

3. **统一徽章视觉**
   - 进程表名称列 `32 位` / `32-bit` 徽章：15 px 高、3 px 圆角、10 px SemiBold、左右 4 px 内边距、`palette.BitnessBg` 底（浅色 `#F4F4F5`/暗色 `#303033`，贴近界面底色）、`palette.BitnessBorder` 1 px 描边（浅色 `#E4E4E7`/暗色 `#3D3D40`；高对比 1.5 px `palette.Border`）、`palette.MutedFg` 文字（与次要说明文字同色；高对比 token 自带 `#27272A`/`#F4F4F5`），名称列预留 46 DIP，长名称截断但徽章始终可见。2026-12-27 用户反馈浅色下徽章灰底突兀后，由 `Muted`/`Border` 调整为专用贴近底色 token；随后文字由 `Fg2` 调浅为 `MutedFg`；再次反馈进程列表徽章偏大后，由 18 px/4 px 圆角/11 px/6 px 内边距/54 DIP 预留收紧为 15 px/3 px/10 px/4 px/46 DIP（详情头部保持 18 px 徽章高度与页头其他徽章协调）。
   - 详情 Sheet 头部改用 `UiKit.Badge(Loc.T("32 位"), "bitness")` 与 `.wt-status-badge.bitness`（18 px 高、6 px 水平内边距、`--wt-bitness-bg` 底、`--wt-bitness-border` 描边、`muted-fg` 600 字重），与表格视觉一致；无障碍标签、悬停状态文本、复制/状态说明保持同步。

## 影响

- 受保护/跨权限 32 位服务进程（如 Alibaba/腾讯电脑管家/联想 Vantage 服务）在进程列表、详情和无障碍文本中正确显示位数；原生 64 位服务与 64 位 .NET 服务不被误标；IL-only AnyCPU 且句柄不可得时保守不标。
- 分组行按主程序位数显示，更接近 Windows 任务管理器的应用级位数语义；混合组展开后子行仍可区分具体位数。
- 视觉上表格/详情统一为带描边的中性徽章，明暗与高对比主题均保持可读；不改变列宽算法、排序或数据契约。
- 新增文件读取仅发生在后台标志缓存线程（带 512 项缓存），不增加采样/UI 热路径开销；无新依赖、无 AOT 障碍。

## 备选与取舍

- **仅用 `IsWow64Process2`**：受保护进程永远无法标记；本次通过可获得的真实映像路径补足。
- **用注册表/目录路径字符串猜 32 位**（如 `SysWOW64`/`Program Files (x86)`）：会把 64 位程序误判；未采用，只读真实 PE 头/CorFlags。
- **所有混合组只要有 32 位成员就标 32 位**：会让 64 位主程序带 32 位插件的组误标；改为按主程序/主进程。
- **分组 badge 继续全成员 32 位**：与用户参考的 Windows 任务管理器主程序标记不一致；改用主程序语义。
- **保持原 16 px 无描边徽章**：对比度弱且详情透明样式不一致；统一为 18 px 描边徽章。
