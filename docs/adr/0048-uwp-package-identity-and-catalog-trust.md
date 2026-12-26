# ADR-0048：UWP/打包应用窗口归属与身份聚合、Windows Catalog 文件信任校验补齐

- 状态：已接受（包键前缀 `pfn:` 与分组优先级/成员原因由 ADR-0050 修订为 `pkg:`、Work Unit 优先与 `PackageIdentity`/`AppUserModelId` 原因；窗口归属与 Catalog 校验保持不变）
- 日期：2026-12-26
- 关联：ADR-0032、ADR-0036、ADR-0037、ADR-0047、`src/WinTask.Windows/WindowsNative.cs`、`src/WinTask.Windows/WindowsPackageIdentity.cs`、`src/WinTask.Windows/WindowsFileTrust.cs`、`src/WinTask.Engine/ProcessViewLogic.cs`、`src/WinTask.UI/AppModel.cs`、`src/WinTask.UI/ProcessIconCache.cs`

## 背景

两项独立正确性缺陷：

1. **UWP/打包应用的身份与窗口归属**：`ApplicationFrameHost.exe` 持有 `ApplicationFrameWindow` 顶层窗口，原实现直接按窗口 PID 归属，导致 UWP 应用无法被识别为拥有可见窗口的应用；打包进程也没有稳定的包身份分组键、包显示名/图标来源。部分 UWP 窗口处于 DWM cloaked 状态（其他虚拟桌面或后台挂起），仍会被窗口枚举当作可见窗口。
2. **Catalog 签名误报**：大量 Windows 系统可执行文件仅由 Windows Catalog 签名，没有内嵌 Authenticode；原 `WinVerifyTrust` 流程只验证内嵌签名，把这类文件误报为“未签名”。同时详情签名、更新器、IFEO 与提权 Helper 对签名信任的要求不同，必须保持严格边界。

范围仅限正确性修复：不重写大类链分组，不改变系统宿主/Explorer 边界、服务 Session 0 主程序选择、组汇总/N/A/排序/折叠/搜索口径，不引入 WinRT、服务、驱动或新依赖。

## 决策

### 1. 窗口归属与 DWM cloaked 过滤

- 新增 `WindowsNative.GetWindowOwnerPid(hwnd)`：普通窗口返回自身 PID；若窗口类为 `ApplicationFrameWindow`，用 `FindWindowExW` 枚举其直接子 `Windows.UI.Core.CoreWindow`，返回首个 PID 不同于帧窗口的子进程 PID；无子窗口或子进程与帧同 PID 时回退原 PID（`SelectOwnerPid` 纯函数）。
- `DwmGetWindowAttribute(DWMWA_CLOAKED=14)` 成功且非 0 时视为 cloaked；查询失败按可见处理（不误隐藏普通窗口）。
- 可见窗口 PID 扫描、`FindVisibleWindowForProcess`、窗口枚举列表与窗口拾取统一使用归属 PID 并过滤 cloaked；窗口切换/最小化/最大化/关闭与前台窗口校验均按归属 PID 匹配 `ProcessKey`，避免 `ApplicationFrameHost.exe` 获得虚假可见窗口。
- 仅使用公开 Win32 API，新增声明全部位于 `Interop/` 并使用 `LibraryImport`。

### 2. 公开包身份、Manifest 解析与缓存

- 在 `Interop/NativeMethods.PackageAndTrust.cs` 以 `LibraryImport` 引入 `GetPackageFullName`、`GetPackageFamilyName`、`GetApplicationUserModelId`、`GetPackagePathByFullName`（kernel32）以及 Catalog 验证 API（wintrust）。
- `PackageIdentityProbe.Read(handle)` 在已有进程句柄上读取包全名、包族名与 AUMID；字符串缓冲上限 1024 字符，包路径上限 4096 字符，失败/无包返回空；缺失包族名时从包全名或 AUMID 推导。
- `PackageManifestCache` 以包全名为键、上限 256 项的有界 FIFO 缓存 `AppxManifest.xml` 解析结果。
- `AppxManifestParser` 仅解析可读且 ≤1 MiB 的清单：`DtdProcessing.Prohibit`、`XmlResolver=null`、文档字符上限 1 MiB、节点上限 50,000；`AppListEntry="none"`（位于 `VisualElements` 或 `Application`）不计入可见应用；可见应用数 >1 判为多应用包。
- 显示名只接受 ≤256 字符的纯文本（拒绝 `ms-resource:`/`ms-resource://`/`@{`，返回空回退现有友好名）；Logo 按 `Square44x44Logo → Square150x150Logo → Logo → SmallLogo → Square30x30Logo → Wide310x150Logo` 再 `Properties/Logo` 查找，只接受位于包根目录内、存在、≤2 MiB 的 `.png`。
- `PngIconDecoder` 提供无新依赖的有界 PNG 解码：仅 8-bit 灰度/RGB/索引/RGBA、非隔行、≤256×256、IDAT ≤4 MiB，校验块长度与尺寸，支持 5 种 PNG filter；损坏/不支持/解码失败返回 null，回退现有可执行文件/shell 图标。
- `ProcessIconCache` 在 `knownPath` 变化（例如 exe 路径后到包 Logo 路径）时重新请求；旧图标在新图标就绪前保持显示，同一路径不重复请求。

### 3. 包分组键、根选择与显示回退

- `Grouping.PackageKeyFor(metadata)`：单应用包使用 `pfn:<PackageFamilyName>`；多应用包（`PackageIsMultiApp`）使用 `aumid:<AUMID>`；仅缺失包族名时从全名/AUMID 推导；无包身份返回 null。仅默认 `AppIdentityTree` 分组使用包键，`ExecutableName` 旧口径保持按 exe 分组。
- 打包进程不参与普通父子树链接与聚合，按包键独立预分组，包键排序保证结果与快照行顺序无关。包根优先级：拥有可见窗口 > 非系统宿主 > 创建时间更早 > PID 更小；根原因 `MainWindow`（有可见窗口）或 `GroupRoot`，其余成员为 `SameIdentity`。
- 单个无可见窗口的打包后台进程保持平铺行（不生成一项折叠分组）；有可见窗口的单进程包保持单进程应用平铺；多成员包形成可折叠分组，组内存在可见窗口成员即归入“应用”分区。
- 显示名/图标：元数据 `PackageDisplayName` 优先于普通 `DisplayName`/`ApplicationName`；包组标题取主程序/根成员的包显示名，否则沿用既有主程序标题/文件基名回退，绝不采纳 helper 角色；组行与进程行携带 `PackageLogoPath`，PNG 解码失败回退 exe/shell 图标。
- 元数据到达使包组键从 exe 名切换到 `pfn:`/`aumid:` 时，`AppModel.RefreshFromSnapshot` 通过 `MigrateExpandedGroupsForSnapshot` 将旧 key 的展开状态迁移到新 key 并清理失效 key，避免已展开分组突然折叠。详情/分组菜单/选择/导航/图标路径统一使用 mode-aware `GroupKeyOf`。

### 4. 共享文件信任校验器与严格安全边界

- `WindowsFileTrust.Verify(path, allowCatalog)` 先验证内嵌 Authenticode：
  - 成功（`hr == 0`）→ `Signed=true, Valid=true, Kind=Embedded`，并尝试提取签名者；
  - 内嵌签名无效/不受信任 → 返回 `Invalid`，不降级覆盖；
  - `TRUST_E_NOSIGNATURE` 等无内嵌签名 → 仅当 `allowCatalog=true` 才尝试 Catalog；严格模式直接返回未签名。
- Catalog 路径依次使用 SHA-256、SHA-1：`CryptCATAdminAcquireContext2` → `CryptCATAdminCalcHashFromFileHandle2` → `CryptCATAdminEnumCatalogFromHash` → `CryptCATCatalogInfoFromContext` → `WinVerifyTrust`（`WTD_CHOICE_CATALOG`，清理 state）。匹配目录但校验失败 → Invalid；无任何目录 → Unsigned；API 不可用/异常 → Unknown。所有 CATADMIN/CATINFO/文件句柄在 `finally` 中释放。
- `WindowsNative.GetSignatureStatus(path, allowCatalog=true)` 统一映射：有效→“有效”、Unknown→“不可用”、Unsigned→“未签名”、其余→“无效”。
- 调用边界：
  - 允许 Catalog（默认 `allowCatalog=true`）：进程元数据/详情签名、启动项与常规签名查询。
  - **保持 embedded-only（`allowCatalog=false`）**：更新校验与更新器包验证、GitHub Release 下载包、IFEO 启用/受保护签名、受保护服务可执行文件、提权 Helper 对端映像校验。避免仅由 Catalog 覆盖的系统二进制被当作可信更新/提权目标而降低安全门槛。
- 不新增 UI 字段或文案，签名状态仍走既有 `SignatureInfo`/显示路径；不引入外部进程、新依赖或提权需求。

## 影响

- 普通 Win32 应用、系统服务/Explorer 边界、Session 0 主程序选择、N/A/汇总/排序/折叠/搜索语义不变；旧“按可执行文件名”模式不受包键影响。
- 新增打包应用在进程页可显示正确的包显示名、PNG Logo、包分组与归属原因；仅拥有 ApplicationFrameWindow 的 UWP 应用可被识别为有可见窗口并正确执行窗口操作。
- 详情/元数据/启动项签名不再把 Catalog 签名的系统文件误报为未签名；更新、IFEO、提权等安全路径的可信判定维持更严格的内嵌签名要求。
- 新增原生声明仅位于 `WinTask.Windows/Interop/`，无运行期反射/`dynamic`/WinRT/新包；NativeAOT 单文件发布路径保持不变。
- 回退边界：包解析/解码/manifest 失败均返回空并回退现有名称/图标；Catalog 不稳定/不可用返回 Unknown/无效，不将未验证文件标为有效；各功能可按文件独立回退。

## 备选与取舍

- **不采用 `IsImmersiveProcess`**：本机核对 kernel32/kernelbase/user32 导出不存在该入口（仅部分版本内部导入），避免运行时入口缺失；使用公开包身份 API + 窗口归属即可覆盖需求。
- **不引入 WinRT `PackageManager`**：保持最小原生依赖与 NativeAOT/离线边界，直接读公开 kernel32 包身份与包目录内清单；避免新增投影运行时。
- **不引入图像库**：包 Logo 只需 ≤256×256 PNG，自带受限解码器即可满足并保持零新依赖，失败严格回退。
- **不重写普通进程树/大类链**：保留 ADR-0032/0036/0037 已验证口径，只把带包身份的进程隔离到包分组，降低回归面。
- **不把 Catalog 校验扩展到安全关键路径**：更新/IFEO/提权信任要求更高的来源约束，统一降级会扩大攻击面；因此共享校验器以显式 `allowCatalog` 区分展示与安全边界。

## 验证

- 新增 Engine 测试：包身份分组与旧模式隔离、根优先级顺序无关、pfn/aumid 推导、单后台包平铺、列字段与包显示名优先级。
- 新增 Windows 集成测试：`cmd.exe` Catalog 签名返回有效且严格模式返回未签名、篡改副本无效、普通未签名文件/缺失文件回退；`AppxManifest.xml` 合成样本（多应用、可见应用排除、`ms-resource`、路径越界、DTD、超大文件）；PNG 解码与损坏拒绝；窗口归属 `SelectOwnerPid` 纯逻辑与包身份无包回退。
- 新增 Headless 测试：包元数据到达后展开状态从 exe 键迁移到 `pfn:`；图标缓存从 exe 图标切换到包 Logo 并避免重复解析。
- 串行全量测试、格式、英文扫描、漏洞审计、黄金截图逐像素对照、性能探针与 NativeAOT 发布结果记录于 `docs/wintask-0.4.0-verification.md` §23。
- 未验证项：未在真实运行的 Win11 23H2+ 多应用 UWP 包/其他虚拟桌面 cloaked 窗口上实机抽样；真实 ApplicationFrameWindow 子 CoreWindow 枚举仅由公开 API 路径与纯逻辑断言覆盖，未捕获真实 UWP 窗口；Catalog 未覆盖 Win11 多目录场景；7 天 soak、空闲工作集 ≤80 MB 与可访问性人工验收仍按 §5 顺延。
