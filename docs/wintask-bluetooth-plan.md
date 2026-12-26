# WinTask 性能页蓝牙支持方案

| 项目 | 内容 |
|---|---|
| 文档版本 | v1.0（2026-12-26） |
| 状态 | 方案稿，**未实施**；只描述设计、接口边界、UI 规格与实施步骤 |
| 目标版本 | 待排期（建议作为 0.4.x 独立功能增量，不混入既有正确性修复提交） |
| 关联约束变更 | 用户于 2026-12-26 明确放宽“无 WinRT”约束；仅用于蓝牙适配层，Domain/Engine/UI 仍不得直接引用 WinRT |
| 目标界面 | 参考用户提供的 Windows 11 任务管理器“性能 → 蓝牙”页面（侧栏蓝牙卡片、已配对/已连接设备列表、底部统计与适配器信息） |

## 1. 目标与范围

### 1.1 目标

在不引入第三方蓝牙库、外部进程、管理员权限、常驻服务或驱动的前提下，使用 Windows 自带的公开接口，为 WinTask 性能页增加**只读蓝牙监控页**：

- 蓝牙适配器：名称、蓝牙地址、厂商、地址能力；
- 无线电：开启/关闭/禁用/未知，以及可连接、可发现状态；
- 设备列表：经典蓝牙与 BLE 的已配对/已连接设备，含名称、地址、设备类别、连接状态；
- 计数：已连接数、已配对总数（按地址去重后）；
- 事件与刷新：异步、非阻塞、有界缓存；设备/无线电变化后更新；
- UI：对齐参考图的信息结构，并统一到 WinTask 性能页现有视觉与设计 token。

### 1.2 明确范围外

- 配对新设备、取消配对、删除设备、主动连接/断开、开关蓝牙无线电、断开/测试服务等写操作；
- 扫描附近未配对设备（不发起 inquiry、不使用 BLE 广播扫描）；
- 厂商私有协议、RSSI 历史、蓝牙吞吐曲线、信号强度图表；
- 蓝牙电量（**可选后置增强**：仅支持系统已提供或设备 GATT Battery Service 可读的已连接设备，见 §5.4）；
- 历史数据库记录/导出字段扩展（首版只进入实时 `SystemMetrics` 快照，不进入 `.wtrace` 历史 schema）；
- 非 Windows 实现。

## 2. 约束与已验证事实

### 2.1 技术与安全约束

- 只使用 Windows 自带、公开、有官方文档的接口：WinRT `Windows.Devices.Bluetooth`、`Windows.Devices.Bluetooth.GenericAttributeProfile`、`Windows.Devices.Enumeration`、`Windows.Devices.Radios`，以及 Win32 `bluetoothapis`（`bthprops.cpl`）/PnP 公开属性；
- 不新增第三方蓝牙库（不使用 32feet/InTheHand、Bleak 等），不调用 PowerShell 或外部进程；
- WinRT 仅允许在 `src/WinTask.Windows` 的蓝牙适配层使用；Domain/Engine/UI/Storage 仍禁止 WinRT 类型；
- Win32 互操作仍在 `src/WinTask.Windows/Interop/` 使用 `LibraryImport`；不恢复 `DllImport`、反射、`dynamic`、WMI；
- 默认标准权限；不写系统设置、不发配对/解除配对请求；只读；
- 不记录设备名、蓝牙地址等个人/设备信息到日志；UI 地址受现有 `SensitiveDisplay`（“显示敏感信息”）控制；
- 数据缺失显示 `—` 或未知，不伪造 `0`、已连接状态或电量。

### 2.2 官方公开接口能力（已查证）

| 事项 | 公开接口事实 |
|---|---|
| 桌面应用可用性 | `Windows.Devices.Bluetooth` 命名空间文档明确：支持 UWP、Windows App SDK 与 **Win32 桌面应用**；打包应用需声明 `bluetooth` capability，**未打包桌面应用无需清单声明即可访问** |
| 经典设备 API 限制 | `BluetoothFindFirstDevice` 文档明确**不查找 BLE 设备**；BLE 需使用 Windows Runtime 蓝牙 LE API（`BluetoothLEDevice`） |
| 无线电状态读取 | `Radio.GetRadiosAsync()`/`Radio.State` 的文档说明：枚举与状态读取不需要 `Radio.RequestAccessAsync()` 授权；`RequestAccessAsync` 仅在修改状态 `SetStateAsync` 前需要 |
| `BluetoothAdapter.GetRadioAsync` | Win32 桌面应用调用时，只有**原生架构**应用才能取得 radio 实例（x64 系统使用 x64 应用；ARM64 发布时需原生 ARM64 构建） |
| 设备枚举属性 | `DeviceInformation.FindAllAsync(selector, additionalProperties)` 支持通过 AEP 属性读取 `System.Devices.Aep.DeviceAddress`、`IsPaired`、`IsConnected`、`Bluetooth.Cod.Major/Minor`、`Bluetooth.Le.Appearance` 等 |
| BLE 设备详情 | `BluetoothLEDevice` 提供 `ConnectionStatus`、`Appearance`、`BluetoothAddress`、`BluetoothAddressType`、`DeviceInformation`、`Name`、`GattServices` 等公开属性；`FromIdAsync` 附带 UI 线程与连接影响说明 |

参考：
- [Windows.Devices.Bluetooth Namespace](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth?view=winrt-26100)
- [BluetoothDevice Class](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothdevice?view=winrt-26100)
- [BluetoothLEDevice Class](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothledevice?view=winrt-26100)
- [BluetoothAdapter Class / GetRadioAsync](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothadapter?view=winrt-26100)
- [Radio Class / RequestAccessAsync](https://learn.microsoft.com/en-us/uwp/api/windows.devices.radios.radio?view=winrt-26100)
- [BluetoothFindFirstDevice（不查找 BLE 的说明）](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice)
- [BluetoothGetRadioInfo / BluetoothIsConnectable / BluetoothIsDiscoverable](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/)
- [Devices（Windows 属性系统）](https://learn.microsoft.com/en-us/windows/win32/properties/devices-bumper)

### 2.3 本机只读探针结果（Win10 19045 x64，未打包 x64 应用）

> 探针在仓库外临时目录运行；未改蓝牙开关、未修改系统设置、未写入仓库。个人设备名与地址不写入本文档。

已验证（事实）：

- `BluetoothAdapter.GetDefaultAsync()` 成功返回适配器；`BluetoothAdapter.GetRadioAsync()` 返回 `Radio`，`Kind = Bluetooth`；`Radio.GetRadiosAsync()` 也成功枚举无线电；当前探针环境无线电状态为 `Off`。
- 使用 `BluetoothDevice.GetDeviceSelectorFromPairingState(true)` 与 `BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)` 分别枚举，属性查询返回：
  - 经典配对设备 2 个（含 1 个音频类设备，`Cod.Major=4`、`Cod.Minor=1`）；
  - LE 配对设备 1 个（与经典列表中的 1 个设备地址重叠）；
  - 按地址归并后 2 个设备，`IsPaired=True`、`IsConnected=False`，与参考截图 `0 已连接 / 2 已配对` 及“音频设备 / 其他 (BLE)”分类一致；
- 其中 1 个设备经典 `Cod.Major=0` 且 LE `Appearance=0`，可作为“其他 (BLE)”归类依据；
- 无线电为 `Off` 时仍可通过上述 selector + 属性查询枚举已配对设备。

实现阶段必须验证/注意（待验证与风险）：

- 最小文件式 C# 探针在 `FindAllAsync(selector, string[] properties)` 上出现 `InvalidCastException 0x80004002`（WinRT 数组封送）；改用正式 csproj + CsWinRT 投影后属性查询成功。**B0 必须在 `WinTask.Windows` 实际工程与 AOT 发布物中复验该调用。**
- 无线电关闭时 `BluetoothDevice.FromIdAsync` 失败（`0x800710DF`）、`BluetoothLEDevice.FromIdAsync` 抛 `NullReferenceException`；首版以 `FindAllAsync + AEP 属性` 为主，`FromIdAsync` 仅作可选回退，且需无线电开启/目标机验证。
- 无线电开启后的已连接状态、BLE 连接切换、休眠恢复与设备增删需在 Win10 19045/Win11 23H2+ 真机对照测试。
- `BluetoothLEDevice.FromIdAsync`、GATT 读取等接口存在 UI 线程限制；禁止在采样线程或 `Task.Run` 内直接调用未确认线程要求的接口。

## 3. 可实现程度

| 能力 | 实现程度 | 说明 |
|---|---|---|
| 适配器名称、地址、厂商 | **完全可做** | Win32 `BluetoothGetRadioInfo` 提供 `szName`/`address`/`manufacturer`（`BTH_MFG_*`）；配合 WinRT `BluetoothAdapter` 读取地址与能力 |
| 无线电开关状态 | **完全可做** | WinRT `Radio.State`：`On/Off/Disabled/Unknown`；`StateChanged` 可作为后续实时更新源 |
| 可连接 / 可发现 | **可做** | Win32 `BluetoothIsConnectable`/`BluetoothIsDiscoverable`（传入有效 `hRadio`）；部分环境下状态可能滞后，缺失时显示 `—` |
| 经典蓝牙已配对/已连接设备 | **完全可做** | WinRT `BluetoothDevice` selector + `DeviceInformation` AEP 属性；可读取名称、地址、CoD、配对/连接状态 |
| BLE 已配对/已连接设备 | **完全可做** | WinRT `BluetoothLEDevice` selector + AEP 属性；弥补 `BluetoothFindFirstDevice` 不返回 BLE 的缺口 |
| 设备类别 | **可做** | 经典 CoD Major/Minor 映射；BLE 可结合 LE Appearance 与 CoD 存在性映射（如音频、外设、可穿戴、其他 (BLE)）；未知分类回退“其他/其他 (BLE)” |
| 实时更新 | **可做** | 首版可周期 TTL 刷新；后续用 `DeviceWatcher`/`Radio.StateChanged`/设备事件降低 CPU 与延迟 |
| 已连接/已配对计数 | **可做** | 按地址去重后计数；数据源不可用显示 `—`，不伪造 0 |
| 电池百分比 | **有限（可选后置）** | 仅系统已提供 `System.Devices.BatteryLife` 或已连接且支持 GATT Battery Service（0x180F / 0x2A19）的设备；经典专属/厂商私有协议不保证 |
| RSSI、吞吐量、图表 | **不承诺** | 无稳定公开接口；参考截图也无图表，首版不显示曲线/信号图 |
| 配对/断开/删除/开关蓝牙 | **有能力但不在范围** | 涉及写操作与用户授权/确认；首版保持只读 |
| 与 Win11 任务管理器逐项一致 | **不承诺完全一致** | 任务管理器内部实现闭源；本方案以公开接口还原参考截图的数据与布局，并用真机对照校准，无法保证内部启发式完全一致 |

## 4. 总体架构

### 4.1 分层与边界

```
WinTask.Domain（纯模型，无 WinRT）
  ├─ BluetoothMetrics / BluetoothDeviceMetrics
  ├─ BluetoothRadioState / BluetoothDeviceCategory
  └─ SystemMetrics.Bluetooth
        ↑
WinTask.Engine（纯逻辑，无 WinRT）
  ├─ IBluetoothSource（Port）
  ├─ SamplingSources.Sampling Bluetooth（可选端口）
  ├─ SourceNames.Bluetooth / SourceHealthTracker
  └─ SamplingCoordinator 并行读取并写入 SystemMetrics
        ↑
WinTask.Windows/Bluetooth/（唯一 WinRT 允许目录）
  └─ WindowsBluetoothSource
       ├─ WinRT: BluetoothAdapter / Radio / DeviceInformation
       └─ Win32 Interop: BluetoothGetRadioInfo / IsConnectable / IsDiscoverable
        ↑
WinTask.Desktop（组合根注入 WindowsBluetoothSource）
        ↑
WinTask.UI/PerformancePage（只消费 SystemMetrics.Bluetooth，无 WinRT）
```

### 4.2 Domain 数据模型（建议字段）

```csharp
public enum BluetoothRadioState { Unavailable, Unknown, Off, On, Disabled }

public enum BluetoothDeviceCategory
{
    Other, OtherLowEnergy, Audio, Computer, Phone, Network,
    Peripheral, Imaging, Wearable, Toy, Health
}

public sealed record BluetoothDeviceMetrics(
    string Name,
    string Address,                 // 规范化 XX:XX:XX:XX:XX:XX；UI 负责 SensitiveDisplay
    BluetoothDeviceCategory Category,
    bool IsLowEnergy,
    bool IsPaired,
    bool? IsConnected,              // 未知为 null，不伪造 false
    bool? IsPresent = null,
    int? BatteryPercent = null);    // 可选增强；未知为 null

public sealed record BluetoothMetrics
{
    public static BluetoothMetrics Unavailable { get; } = new();
    public bool IsPresent { get; init; }
    public BluetoothRadioState RadioState { get; init; } = BluetoothRadioState.Unavailable;
    public string? AdapterName { get; init; }
    public string? Address { get; init; }
    public string? Manufacturer { get; init; }
    public ushort? ManufacturerId { get; init; }
    public bool? Connectable { get; init; }
    public bool? Discoverable { get; init; }
    public bool? IsClassicSupported { get; init; }
    public bool? IsLowEnergySupported { get; init; }
    public IReadOnlyList<BluetoothDeviceMetrics> Devices { get; init; } = [];
}
```

- `SystemMetrics` 尾部新增 `public BluetoothMetrics Bluetooth { get; init; } = BluetoothMetrics.Unavailable;`，保持现有位置参数/JSON/历史兼容；
- `IBluetoothSource.ReadAsync(CancellationToken)` 返回 `ValueTask<Result<BluetoothMetrics>>`；
- `SamplingSources` 尾部追加 `IBluetoothSource? Bluetooth = null`，不破坏已有构造调用；
- `SamplingCoordinator` 并行读取蓝牙源并将结果写入新快照；源失败/无蓝牙时使用 `BluetoothMetrics.Unavailable` 并记录 `SourceHealthTracker`；
- 不进入历史 SQLite 表；`CliRunner`/MCP/托盘等调用方不需要修改，除非后续需要展示。

### 4.3 WinRT 约束落地（实施时必须先做）

1. 新增 ADR（建议 ADR-0051：蓝牙性能页与 WinRT 约束放宽）并同步 `AGENTS.md`/架构文档：仅 `WinTask.Windows/Bluetooth/` 可使用 WinRT；其他项目禁止；
2. `ArchitectureTests` 增加守卫：WinRT 命名空间/程序集引用仅允许出现在白名单目录；`WinRT` 相关依赖仅允许 `WinTask.Windows`；
3. 目标框架与依赖（需实测锁定）：
   - `WinTask.Windows` 及引用链中的 Windows 项目评估升级至 `net11.0-windows10.0.26100.0`（或满足 Windows SDK 投影要求的目标平台版本），设置 `TargetPlatformMinVersion=10.0.19041.0` 保持 Win10 22H2 最低支持基线；
   - `WindowsSdkPackageVersion` 固定为稳定版（探针环境为 `10.0.26100.67-preview`，正式项目优先稳定版；若只能使用预览版，按 AGENTS 在 ADR/提交说明注明）；
   - 如 AOT/投影需要，显式锁定 `Microsoft.Windows.CsWinRT`（探针使用 2.3.1；官方 AOT 支持要求 CsWinRT 2.1.1+ 与对应 SDK 投影），更新 `Directory.Packages.props`/`packages.lock.json`；
   - 对受影响项目跑 `dotnet restore --locked-mode`、`dotnet build -c Release`、全量测试、`PublishAot` 和 AOT 冒烟；记录单文件大小、启动、工作集变化；
   - 不跨 WinRT ABI 传递自定义类型、集合表达式、反射/`dynamic`；WinRT 返回值在 `WindowsBluetoothSource` 内立即转换为 Domain DTO；
   - 若无法在 NativeAOT 下稳定使用 WinRT 投影，评估回退：仅保留 Win32 经典蓝牙核心（丧失 BLE/精确 Radio 状态），不采用未文档化私有接口或外部进程。**不得优先采用手工 WinRT ABI 拼装**（复杂度与维护风险过高）。

## 5. 数据采集设计

### 5.1 适配器与无线电

1. **WinRT 适配器与无线电**
   - `BluetoothAdapter? adapter = await BluetoothAdapter.GetDefaultAsync()`；失败/无适配器 → `IsPresent=false`/`Unavailable`；
   - `Radio? radio = await adapter.GetRadioAsync()`；读取 `Kind`、`State`、`Name`；`Kind != Bluetooth` 或失败时回退 `Radio.GetRadiosAsync()` 筛选 `RadioKind.Bluetooth`；
   - 读取 `Radio.State` 不需要 `RequestAccessAsync`；**禁止调用 `SetStateAsync`**；
   - 读取适配器地址、`IsClassicSupported`、`IsLowEnergySupported`、角色能力等（可选字段）。
2. **Win32 适配器信息**
   - `BluetoothFindFirstRadio`/`BluetoothFindNextRadio`/`BluetoothFindRadioClose`；`BluetoothGetRadioInfo` 读取 `szName`、`address`、`manufacturer`；
   - `manufacturer` 按 `BTH_MFG_*` 映射友好厂商名（Intel、Microsoft、Broadcom、Qualcomm 等；未知显示十六进制或“未知”）；
   - `BluetoothIsConnectable(hRadio)`/`BluetoothIsDiscoverable(hRadio)` 读取可连接/可发现；
   - 无线电 `Off` 时 Win32 radio 枚举可能返回 `ERROR_NO_MORE_ITEMS`（社区实测 `0x103`）；此时保留 WinRT 适配器地址，适配器名称回退系统主机名/上次成功值，厂商/可连接/可发现显示 `—`；**不得伪造**；
   - 所有 Win32 句柄在 `finally` 中释放。
3. **状态映射**
   - `RadioState.On → On`（已开启）
   - `RadioState.Off → Off`（已关闭）
   - `RadioState.Disabled → Disabled`（已禁用）
   - `RadioState.Unknown → Unknown`（显示 `—`/未知）

### 5.2 已配对/已连接设备（Classic + BLE）

选择器：

- 经典：`BluetoothDevice.GetDeviceSelectorFromPairingState(true)`
- BLE：`BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)`

优先调用：

```csharp
var properties = new[]
{
    "System.Devices.Aep.DeviceAddress",
    "System.Devices.Aep.IsPaired",
    "System.Devices.Aep.IsConnected",
    "System.Devices.Aep.Bluetooth.Cod.Major",
    "System.Devices.Aep.Bluetooth.Cod.Minor",
    "System.Devices.Aep.Bluetooth.Le.Appearance",
    "System.Devices.Aep.Bluetooth.Le.AddressType",
    "System.Devices.Aep.Category",
    "System.Devices.Manufacturer",
};
DeviceInformationCollection list = await DeviceInformation.FindAllAsync(selector, properties);
```

处理步骤：

1. **地址规范化**：`System.Devices.Aep.DeviceAddress` 可能是 `xx:xx:xx:xx:xx:xx` 字符串；统一转大写并用 `:` 分隔；无地址时从 `DeviceId` 或 selector 条目 ID 解析；仍无则保留条目但以名称作为弱标识，不参与跨源去重误合并；
2. **合并去重**：经典列表与 LE 列表按规范化地址合并为单个 `BluetoothDeviceMetrics`；同一设备同时具有经典和 LE 关联时保留 `IsLowEnergy=true` 并保留经典侧有效 CoD 信息；按地址排序，展示时已连接优先；
3. **配对/连接**：
   - `IsPaired` 来自 AEP `System.Devices.Aep.IsPaired`（无值时回退 `DeviceInformation.Pairing?.IsPaired`，再回退 selector 语境）；
   - `IsConnected` 来自 AEP `System.Devices.Aep.IsConnected`（缺失为 `null`，UI 显示 `—`）；
   - `Name` 来自 `DeviceInformation.Name`；空值回退地址或本地化“未知设备”；
4. **类别映射**：
   - 经典 `Cod.Major`：`4` → 音频设备；`1` → 计算机；`2` → 电话；`3` → 网络；`5` → 外设；`6` → 影像；`7` → 可穿戴；`8` → 玩具；`9` → 健康；其他/0 → 其他；
   - BLE：若同时存在经典有效类别优先采用经典类别；仅 LE 或经典 `Cod.Major=0`/缺失时，结合 `Le.Appearance` 分类，否则归为 `OtherLowEnergy`（UI 文案 `其他 (BLE)`）；
   - 分类映射表放 Domain/Engine 纯函数，含合成单测（覆盖 `Cod.Major=4`、`Cod.Major=0 + LE Appearance=0` 等）；
5. **回退策略**：
   - 若属性查询在目标运行时不支持：先尝试无属性 `FindAllAsync(selector)` 获取名称/ID，再按设备按需解析；不以大量 `FromIdAsync` 连接设备；
   - `FromIdAsync` 只在无线电 On 且确认线程要求满足时使用（BLE 的 `FromIdAsync` 需在合适 UI 线程/调度上下文调用），结果必须缓存并释放 `IDisposable` 设备对象；
   - 属性缺失/拒绝访问 → 保留可用字段，未知显示 `—`，不抛异常给 UI；
6. **禁止项**：不调用 `BluetoothLEAdvertisementWatcher`、不发起 classic inquiry、不枚举附近未配对设备、不尝试配对/连接。

### 5.3 刷新与事件模型

首版推荐 **周期 TTL + 事件驱动可选升级**：

- `WindowsBluetoothSource` 缓存不可变 `BluetoothMetrics` 快照；
- `ReadAsync` 若缓存未过期（建议 2–5 s；可根据测量调整）直接返回；过期则异步刷新（同一时刻仅一个刷新 in-flight，防止并发重叠）；
- 首次读取可以异步完成；失败/超时按源健康降级，保留最近成功值到 TTL 上限，过期后返回 `Unavailable`/已知无适配器状态，不伪造零值；
- 后续增强（B4）：使用 `DeviceWatcher`（设备 Added/Updated/Removed）、`Radio.StateChanged`、`ConnectionStatusChanged`/`NameChanged` 事件驱动缓存失效；事件回调仅更新缓存/标记脏，不直接操作 UI；合并 200–500 ms 抖动后由下一拍快照读取；
- 所有 WinRT 对象与异步操作在后台完成；`ReadAsync` 不得在 UI 或采样热路径执行同步阻塞等待；
- 蓝牙源加入 `SamplingSources` 后由 `SamplingCoordinator` 并行调度，遵守源预算/超时/健康退避；
- 不写历史数据库；不新增常驻线程（必要时复用线程池/采样协调器现有并发）；`Dispose` 取消订阅并释放 watcher/对象。

### 5.4 可选增强：设备电量（后置，不阻塞首版）

- 首先读取 AEP 属性 `System.Devices.BatteryLife`（若系统/驱动已提供，无需主动连接设备）；
- 对已连接且支持 GATT Battery Service 的设备（UUID `0x180F`，Battery Level 特征 `0x2A19`）：
  - 按需懒加载，仅对已连接设备；读取 0–100 单字节；
  - 遵循线程要求（部分调用需 UI 线程/调度上下文），不阻塞页面；
  - 缓存并限频，设备断开/失败显示 `—`，不重试风暴；
- 仅作为“支持设备的电量”呈现；不承诺全设备；不实现厂商私有电量协议。

## 6. UI/UX 规格（参考截图 + 当前设计体系统一）

实现必须在现有 `PerformancePage`/`ShellStyles` token 体系内扩展，不另建视觉主题。

### 6.1 资源侧栏（`PerformanceResourceKind.Bluetooth`）

- 资源 ID：`"bluetooth"`；插入顺序：位于电池之后（现有资源排序设置可拖动）；
- 显示条件：适配器存在（`IsPresent=true`）时显示；无蓝牙硬件不显示资源卡；
- 卡片内容：
  - 图标/图形：蓝牙矢量图标；蓝色强调色（建议沿用主色蓝，如 `#3b82f6`，暗/亮色主题通过现有 token 调整）；
  - 标题：`蓝牙`；
  - 副标题：适配器名称（不可用显示 `—`）；
  - 数值：`{connected} 已连接 / {paired} 已配对`（小字/次值样式与现有资源卡一致）；
  - **不显示百分比、不伪造迷你曲线**：无历史序列时以空白/纯色强调瓦片显示图标或静态底线，不调用 `Charts.MiniChart` 伪造 0 值波浪；
- 选中态、悬停态、拖动排序、键盘 Alt+↑/↓、aria-label 复用现有资源列表逻辑；拖动仅纵向，逻辑与电量/CPU 资源一致。

### 6.2 页头

- 左侧标题：`蓝牙`；右侧显示适配器名称；
- 副标题：`已配对和已连接的设备`；右侧数量：`{connected} / {paired}`（已连接 / 已配对）；
- 布局与字体层级沿用现有性能页页头（`wt-perf-head`、标题 20 px/600、右侧模型/自适应省略）；窄窗允许截断省略，不换行溢出；
- 不显示无意义的“概览/详情”额外复杂控件；现有概览/详情分段若保留，蓝牙详情页复用与概览相同的信息结构或给出只读补充字段，必须保证 `PerfDetail=true` 不崩溃。

### 6.3 设备列表卡片

- 卡片采用现有 `.wt-card`/信息卡片边框、圆角、背景与间距（不新造卡片样式）；
- 每条设备行（自左到右）：
  1. 小状态圆点（连接状态：已连接使用主题/成功强调，已断开使用 muted；未知使用弱化空心或 muted）；
  2. 名称（粗体，主文本；长名称单行省略并保留完整 tooltip/aria）；
  3. 次行：`{类别} | {地址}`（地址使用等宽字体并经过 `SensitiveDisplay.Text`；如“音频设备 | XX:XX:…”，“其他 (BLE) | …”）；
  4. 右侧状态文本：`已连接` / `已断开` / `—`；
- 排序：已连接优先，其后按名称/地址稳定排序；每次快照重建时保持稳定，避免选中/滚动跳动；
- 空状态：`没有已配对或已连接的设备`（居中/左对齐按现有空状态组件样式）；
- 设备较多时列表区域内滚动，不撑破整页布局；
- 只读：无连接、断开、配对、删除操作；不出现危险菜单；
- 行悬停/选中使用现有 token；`role`/`aria-label` 表达设备名称、类别、地址（脱敏后）、连接状态。

### 6.4 底部统计卡片

沿用性能页底部统计视觉体系（右侧/底部全宽统计块按当前页面布局模式），内容分两列：

| 区域 | 字段 | 说明 |
|---|---|---|
| 左列 2×2 | `已连接` | 去重后 `IsConnected == true` 数量；数据源不可用/未知时 `—` |
| | `已配对` | 去重后设备总数；无设备且数据源有效时为 `0` |
| | `可连接` | `是` / `否` / `—` |
| | `可发现` | `是` / `否` / `—` |
| 右列 | `适配器名称` | 适配器名；未知 `—` |
| | `蓝牙地址` | 经 `SensitiveDisplay` 脱敏；未知 `—` |
| | `制造商` | 映射后的厂商名；未知 `—` |
| | `无线电状态` | `已开启` / `已关闭` / `已禁用` / `—` |

- 数字采用性能页动态数值层级（大号数值/现有 KPI 样式），字段标签与正文层级沿用现有统计卡；
- 无线电关闭时，`可连接`/`可发现` 显示 `—`（如目标机/任务管理器验证为 `否` 再按规格统一）；
- 无适配器时资源卡隐藏；源异常但已有最近成功缓存时按 TTL 保留并标注不可用状态，过期后 `—`；
- 浅色/深色主题、高对比模式、减少动效均复用现有 token，不新增动画。

### 6.5 本地化、可访问性与测试

- 新增中英文资源（例如 `蓝牙`/`Bluetooth`、`已配对和已连接的设备`/`Paired and connected devices`、`已连接`/`Connected`、`已配对`/`Paired`、`可连接`/`Connectable`、`可发现`/`Discoverable`、`适配器名称`/`Adapter name`、`蓝牙地址`/`Bluetooth address`、`制造商`/`Manufacturer`、`无线电状态`/`Radio status`、设备类别词条、空状态与状态文案）；
- 地址全部接入 `SensitiveDisplay`；设备名称按参考截图保留（若后续隐私评审要求纳入脱敏，另更新规格）；
- 键盘焦点/触控目标/aria-label 沿用性能页组件规范；
- 浅色/深色/高对比/窄窗（960×600 最小窗口、960–1280 断点）布局检查；
- Headless 测试使用合成 `BluetoothMetrics`（开/关/禁用、无设备、2 设备、已连接、未知连接、长名称、脱敏开启/关闭）；
- 如页面进入截图基线，纳入 `GoldenShots` 并新增浅/深色蓝牙页基线；不修改既有截图除非共享资源侧栏新增项影响布局（需按现有金标准流程评审）。

## 7. 性能、线程与资源预算

- 蓝牙设备通常 <20 个，**数据量可以忽略**；主要成本是 WinRT 枚举/属性查询与驱动异常时的阻塞风险；
- 刷新不是每拍必须执行：TTL 缓存（建议 2–5 s 起步，实测后定值）+ 单飞刷新；`SamplingCoordinator` 只读取缓存，不阻塞 1 s 采样节拍；
- 事件驱动升级后无周期枚举，仅事件触发脏标记；
- 源失败/超时记录健康并退避；不得在 UI 线程执行同步等待；
- 所有 WinRT/COM/文件句柄用 `try/finally`/`using` 释放；不建立持久 GATT 连接（首版不做电量）；
- 不进入历史/导出/遥测；不新增常驻线程；不改变托盘/命令面板等既有热路径；
- 性能验收：与现有基线对比 600/1000 行无回归；空闲 CPU/工作集不因蓝牙源显著增加；首次打开蓝牙页可异步填充，不阻塞 UI 首帧；AOT 单文件体积变化记录在 ADR/验证记录。

## 8. 安全、权限与隐私

- **无权限提升**：默认标准权限即可；不调用 UAC、Helper 或管理员接口；
- **不修改无线电**：不调用 `Radio.RequestAccessAsync`/`SetStateAsync`，不打开/关闭蓝牙；
- **不改设备状态**：不配对、不解除配对、不连接/断开、不删除设备、不修改任何注册表/系统设置；
- **不扫描**：不发起 inquiry/LE 广播扫描，不收集附近设备；只读系统已配对/已连接设备；
- **隐私**：不写日志、不写入遥测/外部服务；地址在 UI 与复制文本中统一走 `SensitiveDisplay`；不把蓝牙设备名/地址写入默认导出或错误文案；
- **失效安全**：API 不可用、无线电禁用、设备属性缺失均显示 `—`/空态，不显示伪造的 0、已连接或电量。

## 9. 测试与验收

### 9.1 单元测试（Domain/Engine，无硬件依赖）

- 类别映射：经典 CoD Major/Minor 各分类、`Cod.Major=0` + LE Appearance、LE-only 默认 `OtherLowEnergy`、空值/未知值；
- 地址规范化与跨源去重：大写、分隔符、无效/缺失地址、重叠地址取经典信息；
- 计数：已连接/已配对、未知连接不误计为已连接；
- 显示字符串：`已连接/已配对`、缺失值 `—`、无线电状态映射；
- 数据源状态：失败保留缓存/TTL 过期清空、单飞刷新、无适配器隐藏资源；
- UI 逻辑（Headless）：合成 `SystemMetrics.Bluetooth` 下资源卡显隐、页头/列表/统计数值、空态、脱敏开/关、浅/深色/窄窗不溢出、只读无危险操作。

### 9.2 Windows 集成测试（真机/条件跳过）

- 无蓝牙硬件：返回 `IsPresent=false`/`Unavailable`，不抛异常；
- 无线电 Off：可枚举已配对设备（已验证），RadioState=Off，不伪造连接数；
- 无线电 On：适配器名称/地址/厂商/可连接/可发现/RadioState 对照系统设置与任务管理器；
- 已配对未连接（经典 + BLE/双模）与已连接设备：列表数量、去重、名称、类别、连接状态、计数；
- 连接/断开/设备增删/无线电开关切换：TTL 或事件更新延迟在目标范围；
- 休眠恢复/蓝牙服务异常：不泄漏句柄、不崩溃、失败降级。

### 9.3 性能/发布门禁

- 现有全量门禁：`dotnet restore --locked-mode`、Release build、`dotnet format --verify-no-changes`、串行全量测试、英文扫描、漏洞审计、AOT 冒烟/发布、性能冒烟；
- AOT 发布物在干净 Win10 19045 与 Win11 23H2+ 启动，验证 WinRT 投影可运行、无裁剪导致的类型/方法缺失；
- 记录 AOT 体积、冷/热启动、空闲 CPU/工作集、蓝牙刷新 P95；不回退既有门禁（门禁定义见 `docs/wintask-test-performance-plan.md`）；
- 新依赖（Windows SDK 投影/CsWinRT）写入 ADR，并记录版本锁定与预览版风险（若使用）。

### 9.4 真机对照矩阵

Win10 19045 x64（最低基线）与 Win11 23H2+/24H2/25H2：

1. 无蓝牙适配器；
2. 蓝牙关闭；
3. 蓝牙开启、无配对设备；
4. 经典音频设备已配对未连接；
5. BLE/双模设备已配对未连接（对照“其他 (BLE)”）；
6. 经典设备已连接；
7. BLE 设备已连接（如可用）；
8. 多设备混合 + 连接/断开切换；
9. 关闭“显示敏感信息”后的 UI 脱敏；
10. 无管理员权限普通用户账户。

与原生任务管理器对照字段：设备数（已配对/已连接）、设备顺序与类别（需可解释）、适配器名/地址/厂商、无线电状态、可连接/可发现；差异逐条记录为“公开 API 限制/未知/待验证”，不硬编码不可解释特例。

## 10. 分阶段实施计划

| 阶段 | 内容 | 退出/回滚条件 |
|---|---|---|
| **B0 规格、ADR 与 AOT 尖刺** | 新增 ADR-0051 与约束文档/架构守卫；锁定 TFM/CsWinRT 版本；在正式工程验证 `FindAllAsync(selector, properties)`、Radio、AOT 发布与 UI 线程限制 | 编译/测试/ AOT 冒烟通过；记录体积与风险；不满足则停止并回退依赖，不改默认功能 |
| **B1 数据模型与 UI 骨架** | Domain 模型/端口/`SystemMetrics`/采样源可选接线；`PerformancePage` 蓝牙资源卡/页头/设备列表/统计与本地化、Headless 合成测试、设计 token 对齐 | 合成数据测试与浅/深/窄窗截图通过；无硬件依赖 |
| **B2 Windows 适配器（只读核心）** | `WindowsBluetoothSource`：WinRT 适配器/Radio/双 selector 属性枚举；Win32 适配器信息与可连接/可发现；TTL 缓存/降级/健康 | 本机 Win10 与 Win11 真机矩阵通过；无权限提升；现有性能门禁不回退 |
| **B3 收口与金标准** | 事件驱动刷新可选（DeviceWatcher/StateChanged）；补充 GoldenShots 蓝牙页基线；全量门禁、AOT 发布验证、验证记录与规格同步（UI/指标/ADR） | 全部门禁通过；未验证项/限制写入文档；可独立回退蓝牙源与资源卡 |
| **B4 可选增强（后置）** | 设备电量（AEP BatteryLife / GATT Battery Service 按需读取）；更多设备能力只在证据充分时加入 | 仅对支持设备显示；不得引入连接副作用；失败显示 `—`；独立评审 |

**回滚**：首版蓝牙资源完全可选（无 `Bluetooth` 源时 `SystemMetrics.Bluetooth=Unavailable`，UI 不显示资源卡）；可独立移除 `WindowsBluetoothSource`、Domain 字段与性能页资源分支，不影响现有资源/历史/命令/权限。

## 11. 风险与待验证清单

| 风险/待验证 | 影响 | 缓解 |
|---|---|---|
| WinRT/CsWinRT 与 NativeAOT 单文件兼容性 | 构建/体积/运行风险 | B0 先做真实 `PublishAot` 验证；锁定版本、记录体积；失败可回退 Win32 只读子集或停止 |
| 属性数组封送在 AOT/裁剪下行为 | 属性查询失败 | 正式工程验证；回退无属性枚举 + 可用属性/单设备按需查询，不过度打开连接 |
| `FromIdAsync`/GATT 的 UI 线程要求 | 后台线程崩溃/失败 | 首版核心只用 `FindAllAsync` AEP 属性；详情/电量仅在合适线程按需调用 |
| 无线电关闭时 Win32 信息不可得 | 适配器名/厂商/可连接缺失 | WinRT 地址可用，其余显示 `—`/回退主机名；不伪造 |
| AEP 属性因设备/驱动缺失 | 类别/连接状态未知 | `IsConnected=null → —`；类别回退 `Other/OtherLowEnergy`；真机矩阵记录 |
| 与任务管理器的内部规则不一致 | 分类/状态观感差异 | 用公开字段映射并真机对照；不硬编码内部启发式；记录限制 |
| 蓝牙源阻塞/耗时 | 影响采样节拍 | 后台异步、TTL/单飞、源预算/健康退避；验收测 P95 |
| 电量固件/厂商协议差异 | 电量缺失/错误 | 仅支持设备、系统属性/GATT；未知 `—`；不承诺全设备 |
| 依赖预览版风险 | 版本稳定性/锁定 | 优先稳定版；若只能预览，ADR 注明并在验证记录标注 |

## 12. 验收定义（完整功能）

1. 无蓝牙适配器：性能页不显示蓝牙资源，应用功能无异常；
2. 有适配器：性能页侧栏出现“蓝牙”卡片；进入页面后 UI 结构与参考图一致（页头、设备列表、统计块、适配器信息）；
3. 已配对/已连接设备来自系统公开 API，按地址去重；数量与系统设置/任务管理器可对照；
4. 无线电 Off/On/Disabled/Unknown 与可连接/可发现状态真实映射；缺测显示 `—`；
5. 所有网络/设备信息只读；不触发配对/连接/扫描/开关变更；地址脱敏遵循 `SensitiveDisplay`；
6. 设备/无线电变化后页面在约定延迟内更新，不阻塞 UI、不拖慢采样；
7. 浅色/深色、高对比、最小窗口、中英文、键盘/aria 可用；Headless/截图/性能/AOT/漏洞门禁通过；
8. 真机 Win10 19045 与 Win11 23H2+ 验证记录完整，差异与未支持项（电量/信号/私有协议）明确列出。

## 13. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-26 | 初版方案：基于用户放宽 WinRT 约束与官方公开接口可行性、本机只读探针结果，定义只读蓝牙性能页的数据模型、WinRT/Win32 采集、UI 规格、性能/安全约束、测试矩阵与分阶段实施计划；未修改代码 |
