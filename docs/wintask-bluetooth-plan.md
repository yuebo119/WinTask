# WinTask 性能页蓝牙支持方案

| 项目 | 内容 |
|---|---|
| 文档版本 | v2.0（2026-12-26，逐项审计后重写：删减多余项、补齐延迟加载与回退缺口、给出最优范围） |
| 状态 | 方案稿，**未实施** |
| 目标版本 | 待排期（独立功能增量，不混入正确性修复提交） |
| 约束变更 | 用户于 2026-12-26 明确放宽“无 WinRT”约束；仅允许 `WinTask.Windows` 蓝牙适配层使用，Domain/Engine/UI 仍禁止直接引用 WinRT |
| 目标界面 | 参考用户提供的 Windows 11 任务管理器“性能 → 蓝牙”页面 |

## 0. 审计结论与取舍总览

**最优方案**：保留“Windows 自带公开接口 + 只读 + 参考截图 UI”的核心，把实现收窄为：

1. WinRT 只做三件不可替代的事：**Radio 状态、Classic/BLE 双 selector 枚举、AEP 设备属性读取**；
2. Win32 只补三件 WinRT 不直接提供的事：**适配器名称/厂商、可连接、可发现**；
3. **按需启动**：只有性能页可见时才刷新蓝牙（默认 TTL 2 s），离开性能页后零 WinRT 调用；
4. UI 只做参考图对应的单页只读结构，不实现电量、事件 Watcher、设备详情、写操作和历史记录。

### 0.1 逐项审计表

| 原方案条目 | 裁定 | 理由 |
|---|---|---|
| 只用 Windows 公开接口、无第三方蓝牙库/外部进程/管理员权限 | **保留（核心）** | 唯一符合 WinTask 约束且能覆盖 BLE/Radio 的路线；预装 Windows API 零分发成本 |
| WinRT 仅限 `WinTask.Windows` 蓝牙适配层 + ADR/AGENTS/ArchitectureTests | **保留并前置** | 放宽约束必须有可执行白名单，否则依赖扩散到 Domain/UI，违反分层 |
| WinRT 依赖与 TFM 升级（原写 `net11.0-windows10.0.26100.0`、显式锁定 CsWinRT/preview） | **修订** | 不预先绑定 26100/preview：最低 OS 是 19041，优先尝试 `net11.0-windows10.0.19041.0` + 稳定投影；仅 B0 实测证明需要时显式锁定 CsWinRT；版本以包锁与 AOT 实测为准 |
| WinRT `BluetoothAdapter`/`Radio.State` + Win32 `BluetoothGetRadioInfo` | **保留** | 参考图需要适配器名称/地址/厂商/无线电状态/可连接/可发现；WinRT Radio 成功与探测验证；Win32 补 WinRT 缺失的字段 |
| 多适配器/多无线电遍历 | **删除（首版）** | 截图只展示单个默认适配器；桌面/笔记本蓝牙通常一个；首版只取默认适配器，多适配器列为未来扩展，避免句柄/映射复杂度 |
| Win32 `BluetoothIsConnectable`/`BluetoothIsDiscoverable` | **保留（带限制）** | 参考图“可连接/可发现”无等价 WinRT 字段；社区/微软问答存在状态滞后反馈，缺失或无线电非 On 时显示 `—`，不做强保证 |
| Classic + BLE 双 selector + `FindAllAsync(selector, properties)` | **保留（核心）** | `BluetoothFindFirstDevice` 不返回 BLE；本机正式 csproj 探针已验证双 selector 属性查询、2+1 去重为 2，与参考图一致 |
| `FromIdAsync` 逐设备回退 | **删除（首版）** | 会引入 UI 线程限制、潜在连接副作用与句柄管理；属性查询已验证可行，失败时退化为仅名称/地址或 `—`，不主动打开设备 |
| AEP 属性查询长列表 | **收缩** | 首版只需 `DeviceAddress`、`IsConnected`、`Bluetooth.Cod.Major`、`Bluetooth.Le.Appearance`；去掉未使用的 `IsPaired`/`IsPresent`/`Cod.Minor`/`AddressType`/`Category`/`Manufacturer` 查询 |
| 设备类别枚举（10 类） | **收缩** | 保留有证据/常见类别：`Audio`、`Computer`、`Phone`、`Network`、`Peripheral`、`Wearable`、`Other`、`OtherLowEnergy`；其余 CoD 大类归 `Other`，不引入未验证的细分标签 |
| Domain 模型：`BatteryPercent`、设备级 `IsPresent`、`IsPaired`、`ManufacturerId`、经典/LE 能力字段、`RadioState.Unavailable` | **删除** | 首版 UI 不使用；配对列表来自 pairing selector，`IsPaired` 恒真冗余；`Unavailable` 由 `BluetoothMetrics.IsPresent=false` 表达；能力字段无展示用途 |
| GATT/AEP 电量（B4） | **移出本方案** | 参考图无电量；仅部分设备支持且涉及 GATT 连接/线程限制；若未来有需求，单独立项评估，不进入首版范围 |
| `DeviceWatcher`/状态事件实时刷新 | **删除（首版）/未来按测量再议** | 事件驱动增加 WinRT 生命周期、线程、AOT 泛型封送复杂度；性能页可见时 2 s TTL 轮询足以覆盖变化，离开页面即停止，成本更低 |
| `SamplingCoordinator` 每拍无条件读取蓝牙源 | **补强为按需激活** | 原方案遗漏“用户不看性能页/bluetooth 页时的后台开销”；改为 AppModel 在进入/离开性能页时调用 `SetActive(true/false)`，非活动态 `ReadAsync` 只返回缓存/未知，零 WinRT 调用 |
| 无线电关闭时回退“系统主机名”作为适配器名 | **删除** | 主机名不保证等于蓝牙 Radio 名称，属于伪造风险；应显示上次成功缓存或 `—` |
| 侧栏蓝牙卡绘制迷你图 | **明确禁止** | 无历史/无百分比，不得调用 `Charts.MiniChart` 伪造 0 曲线；使用图标/静态强调瓦片 |
| 蓝牙页沿用“概览/详情”分段 | **修订：蓝牙不显示该分段** | 参考图无此切换，且首版无独立详情内容；蓝牙始终显示概览，从其他资源切到蓝牙不受 `PerfDetail` 残留影响 |
| 适配器/Radio/设备/统计/只读/隐私/脱敏 UI 规格 | **保留并细化** | 与参考图及现有 `PerformancePage`/`ShellTokens`/`SensitiveDisplay`/`Loc` 对齐；补齐蓝牙无图表、空态、关闭态、窄窗和 aria 约束 |
| Headless/集成/真机矩阵/性能门禁/AOT 验证 | **保留并精炼** | 保留关键状态矩阵；删除电量/事件相关用例；新增“非活动态零 WinRT 调用、激活刷新、无伪造回退”测试；24H2/25H2 只做可选抽查，主力为 Win10 19045 + 一个 Win11 23H2+ 目标 |
| 历史 SQLite/导出/MCP/CLI/托盘 | **保持范围外** | 性能页实时展示不扩展存储与外部接口，避免 schema/兼容成本 |

## 1. 目标与范围

### 1.1 目标

在不引入第三方蓝牙库、外部进程或管理员权限的前提下，为 WinTask 性能页增加**只读蓝牙监控页**：

- 蓝牙适配器名称、地址、厂商；
- 无线电状态：开启/关闭/禁用/未知；
- 可连接、可发现状态；
- 已配对/已连接设备列表（经典蓝牙 + BLE），含名称、地址、类别、连接状态；
- 已连接数、已配对总数（按地址去重）；
- 按参考截图布局和 WinTask 现有设计体系呈现，支持浅/深色、窄窗、中英文与无障碍。

### 1.2 明确不做

- 配对、取消配对、连接/断开、删除设备、开关无线电；
- 附近设备发现/扫描（不 inquiry、不使用 BLE 广播 watcher）；
- 厂商私有协议、电量、RSSI、吞吐曲线、信号图；
- 蓝牙历史记录、导出、CLI/MCP schema 扩展；
- 多适配器选择（首版只默认适配器）；
- 事件驱动 Watcher、独立详情页/Sheet、写操作确认流程。

## 2. 证据与约束

### 2.1 官方接口事实

| 事项 | 官方事实 |
|---|---|
| 桌面应用可用性 | `Windows.Devices.Bluetooth` 支持 Win32 桌面应用；未打包桌面应用无需 manifest 声明即可访问；打包应用需 `bluetooth` capability |
| 经典接口不覆盖 BLE | `BluetoothFindFirstDevice` 文档明确不查找 BLE 设备；BLE 必须用 WinRT `BluetoothDevice`/`BluetoothLEDevice` 路径 |
| Radio 只读授权 | `Radio` 枚举与 `State` 读取无需 `RequestAccessAsync()`；`RequestAccessAsync` 仅控制 `SetStateAsync` 修改前权限 |
| `BluetoothAdapter.GetRadioAsync` | Win32 桌面应用需原生架构匹配（x64 系统使用 x64 构建；ARM64 后续发布需 ARM64 原生构建） |
| 设备属性 | `DeviceInformation.FindAllAsync(selector, additionalProperties)` 支持 AEP 属性：`System.Devices.Aep.DeviceAddress`、`IsConnected`、`Bluetooth.Cod.Major`、`Bluetooth.Le.Appearance` 等 |
| 适配器/可连接信息 | Win32 `BluetoothGetRadioInfo` 提供名称/地址/厂商编号；`BluetoothIsConnectable`/`BluetoothIsDiscoverable` 提供可连接/可发现 |

参考：
- [Windows.Devices.Bluetooth Namespace](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth?view=winrt-26100)
- [BluetoothAdapter](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothadapter?view=winrt-26100)
- [BluetoothLEDevice](https://learn.microsoft.com/en-us/uwp/api/windows.devices.bluetooth.bluetoothledevice?view=winrt-26100)
- [Radio / RequestAccessAsync](https://learn.microsoft.com/en-us/uwp/api/windows.devices.radios.radio?view=winrt-26100)
- [BluetoothFindFirstDevice（不查找 BLE）](https://learn.microsoft.com/en-us/windows/win32/api/bluetoothapis/nf-bluetoothapis-bluetoothfindfirstdevice)
- [Bluetooth functions](https://learn.microsoft.com/en-us/windows/win32/bluetooth/bluetooth-functions)
- [Devices（Windows 属性系统）](https://learn.microsoft.com/en-us/windows/win32/properties/devices-bumper)

### 2.2 本机只读探针（Win10 19045 x64，未打包 x64）

已在仓库外临时目录验证（未改系统设置、未改仓库）：

- `BluetoothAdapter.GetDefaultAsync()` 成功；`adapter.GetRadioAsync()` 返回 `Radio`（Kind=Bluetooth，State=Off）；`Radio.GetRadiosAsync()` 也能枚举；
- 正式 csproj（带 Windows SDK 投影与显式 CsWinRT 探针）下 `FindAllAsync(selector, properties)` 成功：
  - 经典配对 selector 返回 2 个设备；LE 配对 selector 返回 1 个；
  - 1 个为音频类（`Cod.Major=4`），另一个经典 `Cod.Major=0` 且 LE `Appearance=0`；
  - 按地址归并后 2 个设备，`IsConnected=False`，与参考图“0 已连接 / 2 已配对”及“音频设备 / 其他 (BLE)”一致；
- 无线电为 Off 时属性枚举仍成功；
- 已发现的实现风险：
  - 最小文件式 C# 探针调用 `FindAllAsync(selector, string[] props)` 报 `InvalidCastException 0x80004002`；正式 csproj 通过，**B0 必须在正式工程及 AOT 发布物中复验**；
  - 无线电 Off 时 `BluetoothDevice.FromIdAsync` 报 `0x800710DF`，`BluetoothLEDevice.FromIdAsync` 抛 `NullReferenceException`；因此首版不依赖 `FromIdAsync`；
  - 无线电 On 后的已连接状态、BLE 连接切换、休眠恢复仍需真机对照。

## 3. 可实现程度（审计后）

| 能力 | 程度 | 说明 |
|---|---|---|
| 适配器名称/地址/厂商 | 完全 | WinRT 适配器地址 + Win32 `BluetoothGetRadioInfo` 名称/地址/`BTH_MFG_*` 厂商映射；不可得显示 `—`/上次成功值，不回退主机名 |
| 无线电状态 | 完全 | WinRT `Radio.State`：`On/Off/Disabled/Unknown`；只读不需要权限 |
| 可连接/可发现 | 基本完全 | Win32 查询；无线电非 On/API 失败显示 `—`；不保证所有设备驱动一致 |
| 经典 + BLE 配对/连接设备 | 完全 | 双 selector + AEP 属性；本机已验证去重后数量与截图一致 |
| 设备类别 | 可做 | CoD Major + LE Appearance；未知归 Other/OtherLowEnergy；不追求未验证的细分 |
| 连接状态 | 高（依赖 AEP 属性） | 缺失为 `null` 显示 `—`；`FromIdAsync` 不在首版使用 |
| 实时更新 | 足够 | 性能页可见时 2 s TTL 刷新；离开页面停止；不引入事件 Watcher |
| 电量/信号/吞吐 | 不做 | 无参考图要求或公开稳定来源；电量移出本方案 |
| 写操作 | 不做 | 配对/断开/删除/开关无线电不在范围 |

## 4. 架构与数据模型

### 4.1 分层

```
WinTask.Domain（纯 DTO/枚举；无 WinRT）
  └─ BluetoothMetrics / BluetoothDeviceMetrics / BluetoothRadioState / BluetoothDeviceCategory
        ↑
WinTask.Engine（端口与采样协调；无 WinRT）
  ├─ IBluetoothSource（ReadAsync + SetActive）
  ├─ SamplingSources 末尾可选 Bluetooth 源
  ├─ SourceNames.Bluetooth / SourceHealthTracker
  └─ SamplingCoordinator 写入 SystemMetrics.Bluetooth
        ↑
WinTask.Windows/Bluetooth/（唯一允许 WinRT 的目录）
  └─ WindowsBluetoothSource
       ├─ WinRT：BluetoothAdapter / Radio / DeviceInformation
       └─ Win32 Interop：bthprops.cpl（名称/厂商/可连接/可发现）
        ↑
WinTask.Desktop（组合根：同一实例注入 SamplingSources 与 AppRuntime/AppModel 激活入口）
        ↑
WinTask.UI/PerformancePage（只消费快照，不接触 WinRT）
```

### 4.2 最小 Domain 模型

```csharp
public enum BluetoothRadioState { Unknown, Off, On, Disabled }

public enum BluetoothDeviceCategory
{
    Audio, Computer, Phone, Network, Peripheral, Wearable, Other, OtherLowEnergy
}

public sealed record BluetoothDeviceMetrics(
    string Name,
    string Address,                      // 规范化 XX:XX:XX:XX:XX:XX；UI 经 SensitiveDisplay
    BluetoothDeviceCategory Category,
    bool IsLowEnergy,
    bool? IsConnected);                  // 未知为 null，不伪造 false

public sealed record BluetoothMetrics
{
    public static BluetoothMetrics Unavailable { get; } = new();
    public bool IsPresent { get; init; } // 是否检测到默认蓝牙适配器；false 时性能页不显示资源卡
    public BluetoothRadioState RadioState { get; init; } = BluetoothRadioState.Unknown;
    public string? AdapterName { get; init; }
    public string? Address { get; init; }
    public string? Manufacturer { get; init; }
    public bool? Connectable { get; init; }
    public bool? Discoverable { get; init; }
    public IReadOnlyList<BluetoothDeviceMetrics> Devices { get; init; } = [];
}
```

- `SystemMetrics` 尾部追加 `public BluetoothMetrics Bluetooth { get; init; } = BluetoothMetrics.Unavailable;`（不改变现有字段位置/JSON/历史兼容）；
- 删除原方案中的 `BatteryPercent`、设备级 `IsPresent`/`IsPaired`、`ManufacturerId`、`IsClassicSupported`/`IsLowEnergySupported`、`RadioState.Unavailable`、`Imaging`/`Toy`/`Health` 类别；
- `IBluetoothSource`：

```csharp
public interface IBluetoothSource : IDisposable
{
    ValueTask<Result<BluetoothMetrics>> ReadAsync(CancellationToken cancellationToken = default);
    void SetActive(bool active); // AppModel 根据性能页是否可见调用
}
```

- `SamplingSources` 尾部增加 `IBluetoothSource? Bluetooth = null`；无蓝牙源时行为与当前版本完全一致；
- `SourceNames.Bluetooth = "bluetooth"`，接入现有 `SamplingCoordinator` 并行任务、源预算、健康退避和 `SourceHealthTracker`；
- 不修改历史表/`.wtrace`/CLI/MCP。

### 4.3 依赖、TFM 与 AOT（B0 决策点）

1. 写 ADR（建议 ADR-0051）并更新约束文档：
   - `AGENTS.md` 明确 WinRT 仅允许位于 `WinTask.Windows/Bluetooth/`；
   - `tests/WinTask.ArchitectureTests` 增加命名空间/程序集守卫；禁止 Domain/Engine/UI/Storage 引用 `Windows.Devices.*` 等 WinRT；
   - 保留“仅 `WinTask.Windows/Interop` 使用 `LibraryImport`”“无反射/`dynamic`/WMI/第三方蓝牙库”；
2. 目标框架与包：**优先最小改动**
   - 先尝试 `WinTask.Windows` 及所需引用链使用 `net11.0-windows10.0.19041.0` + `TargetPlatformMinVersion=10.0.19041.0` + 可用的稳定 Windows SDK 投影；
   - 仅当 AOT/数组封送/源生成确实需要时，显式固定官方 `Microsoft.Windows.CsWinRT`；不预先升级到 26100 或锁定 preview；
   - 本机探针曾使用 `net11.0-windows10.0.26100.0` + `WindowsSdkPackageVersion=10.0.26100.67-preview` + CsWinRT 2.3.1；若环境只能获取预览投影，按 AGENTS 在 ADR 和提交说明记录；
   - 更新 `Directory.Packages.props`、`packages.lock.json` 及所有受 TFM/传递引用影响的项目；
3. AOT 与发布：
   - 官方 AOT 支持基线为 CsWinRT 2.1.1+ / 对应 Windows SDK 投影；避免跨 WinRT ABI 传自定义类型、集合表达式；WinRT 返回值立即转 Domain DTO；
   - 跑 Release 构建、全量测试、`PublishAot`、AOT 冒烟；记录单文件大小、冷/热启动、空闲 CPU/工作集；
   - 若正式工程 AOT 下 WinRT 不可行，**停止在 B0**，不引入手工 ABI 拼装、external 进程或未公开接口；可另行评估仅 Win32 的降级方案（不包含 BLE/精确 Radio 状态）。

## 5. 数据采集设计（精简版）

### 5.1 适配器与无线电

1. **WinRT**
   - `BluetoothAdapter? adapter = await BluetoothAdapter.GetDefaultAsync()`；异常或 null → `IsPresent=false`；
   - `Radio? radio = await adapter.GetRadioAsync()`；成功则读取 `Kind`、`State`；失败/null 时回退 `Radio.GetRadiosAsync()` 中第一个 `RadioKind.Bluetooth`；
   - 只读；**禁止调用 `RequestAccessAsync`/`SetStateAsync`**；
   - 只读取 `Radio.State`；不订阅 `StateChanged`（首版 TTL 轮询）。
2. **Win32 适配器信息**
   - `BluetoothFindFirstRadio` → 取首个 radio（首版单默认适配器）；`BluetoothGetRadioInfo` 读 `szName`、`address`、`manufacturer`；
   - `BluetoothIsConnectable(hRadio)` / `BluetoothIsDiscoverable(hRadio)` 读可连接/可发现；
   - `manufacturer` 按 `BTH_MFG_*` 小型映射表转显示名（Intel/Broadcom/Qualcomm/Microsoft 等常见厂商；未知显示“未知”或十六进制）；
   - 无线电 Off/无句柄/调用失败：适配器地址可回退 `BluetoothAdapter.BluetoothAddress`；名称/厂商保持 `—` 或同会话上次成功值（**不用主机名伪造**）；可连接/可发现 `—`；
   - 关闭顺序：`CloseHandle(hRadio)`、`BluetoothFindRadioClose(hFind)`（`finally` 保证）。
3. **状态映射**
   - `On → 已开启`；`Off → 已关闭`；`Disabled → 已禁用`；`Unknown → —`（或“未知”，按 UI 文案规范）；
   - 无适配器：`IsPresent=false`，性能页不显示蓝牙资源卡。

### 5.2 设备列表（Classic + BLE）

- 选择器：
  - 经典：`BluetoothDevice.GetDeviceSelectorFromPairingState(true)`
  - BLE：`BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)`
- 仅请求 4 个 AEP 属性：
  - `System.Devices.Aep.DeviceAddress`
  - `System.Devices.Aep.IsConnected`
  - `System.Devices.Aep.Bluetooth.Cod.Major`
  - `System.Devices.Aep.Bluetooth.Le.Appearance`
- 处理：
  1. **地址规范化**：AEP 地址字符串转大写冒号格式；无效/缺失时从 `DeviceInformation.Id` 解析；仍无则使用名称作为弱标识，不与其他设备合并；
  2. **合并去重**：两路由结果按规范化地址合并；同地址设备优先保留经典有效 `Cod.Major` 类别，`IsLowEnergy=true`；去重后列表即配对设备全集；
  3. **名称**：`DeviceInformation.Name`；空时显示地址或“未知设备”；
  4. **连接状态**：AEP `IsConnected` → `bool?`；缺失保持 `null`，UI 显示 `—`；
  5. **类别**：
     - 经典 `Cod.Major`：`4` → Audio；`1` → Computer；`2` → Phone；`3` → Network；`5` → Peripheral；`7` → Wearable；其余 → Other；
     - 经典类别缺失/0 且 `IsLowEnergy` → `OtherLowEnergy`（UI 文案 `其他 (BLE)`）；
     - 仅 LE 且提供有效 Appearance 类别时可按公开类别映射（未识别归 `OtherLowEnergy`）；不对未验证细分做额外标签；
     - 本机判定：音频设备 `Cod.Major=4` → Audio；`Cod.Major=0` + LE `Appearance=0` → OtherLowEnergy，与截图标签一致；
  6. **排序**：已连接优先（`IsConnected == true`），其余按名称、再按地址稳定排序；UI 不随刷新跳动；
  7. **失败回退**：
     - 属性查询失败：用无属性 `FindAllAsync(selector)` 仅显示名称/地址或显示空列表+“蓝牙设备信息不可用”；不调用 `FromIdAsync`、不建立连接；
     - 无属性时不能判断连接/类型时显示 `—`/`其他`，不伪造；
  8. **禁止项**：不 inquiry、不启动 BLE 扫描、不配对/删除、不调用 `SetStateAsync`/`RequestAccessAsync`。

### 5.3 按需刷新与采样集成

- **激活条件**：`AppModel` 在进入性能页时调用 `Bluetooth.SetActive(true)`，离开性能页调用 `SetActive(false)`；性能页内任一资源选中都保持激活（侧栏需要显示蓝牙计数）；其他页面不刷新；
- **非活动态**：`WindowsBluetoothSource.ReadAsync` 立即返回最近缓存或 `Unavailable`，**零 WinRT/Win32 调用**；
- **活动态**：
  - 缓存 TTL 默认 2 秒（常量，可调）；`ReadAsync` 命中缓存直接返回；过期触发一次异步刷新；
  - 单飞（SemaphoreSlim/Interlocked）防止重叠；首次激活立即触发刷新；源超时/取消由 `SamplingCoordinator` 的源预算兜底；
  - 刷新成功替换不可变快照；失败记录 `SourceHealthTracker` 并保留上次成功值到 TTL 上限；超过 TTL 返回 `Unavailable`/空字段，显示 `—`，不伪造 0；
  - 不新增常驻线程；异步调用在后台线程池执行；禁止 UI/采样线程同步等待；
  - 不写历史数据库，不写日志敏感字段；
- **可选扩展**：仅当实测 2 s 轮询开销超预算或产品明确要求即时刷新时，再评估 `DeviceWatcher`/`Radio.StateChanged`，不在首版实现。

## 6. UI/UX 规格（参考截图 + 统一设计体系）

全部复用现有 `PerformancePage`、`ShellStyles` token、`UiKit`/`Loc`/`SensitiveDisplay`，不引入新视觉风格。

### 6.1 侧栏资源卡

- `PerformanceResourceKind.Bluetooth`（新增）；`Id = "bluetooth"`；仅在 `IsPresent=true` 时加入资源列表；默认位于 Battery 之后，可沿用现有资源排序/拖动持久化；
- 卡片：
  - 图标：蓝牙矢量图标（Lucide 图标/现有图标体系）；
  - 标题：`蓝牙`；副标题：适配器名称（缺失 `—`）；
  - 数值：`{connected} 已连接 / {paired} 已配对`；
  - 颜色：蓝色强调（与现有 `ResourceColor`/主题 token 一致，亮/暗色自动适配）；
  - **无曲线**：蓝牙 `SeriesA/SeriesB` 为空；`BuildSidebar` 对 Bluetooth 使用静态图标/强调瓦片，不调用 `Charts.MiniChart` 伪造 0 线；
- 选中/悬停/拖动/键盘 Alt+↑↓/aria-label 沿用现有资源列表实现。

### 6.2 页头与模式

- 标题 `蓝牙`；标题右侧适配器名称；
- 副标题 `已配对和已连接的设备`；右侧计数 `{connected} / {paired}`；
- **不显示“概览/详情”分段**（参考图无此切换）；`BuildHeader` 对 Bluetooth 跳过 `BuildPerfSeg`；`BuildMain` 始终显示概览，`PerfDetail` 不影响蓝牙；从蓝牙切回其他资源恢复其原有概览/详情状态；
- 标题/副标题省略规则、字号与间距沿用性能页页头；不使用 GPU 专属控件。

### 6.3 设备列表卡片

- 卡片沿用现有信息卡边框/圆角/背景/内边距；
- 每行：
  - 左侧连接状态圆点（已连接：主题/成功强调；已断开：muted；未知：弱化/空心）；
  - 名称（主文本、粗体；长文本单行省略 + title/aria 完整名）；
  - 次行：`{类别} | {地址}`（地址等宽字体，经 `SensitiveDisplay.Text` 脱敏）；
  - 右侧状态：`已连接` / `已断开` / `—`；
- 排序按 §5.2；行高/悬停沿用现有列表项；
- 空状态：`没有已配对或已连接的设备`；
- 设备多时列表内部滚动，不撑破整页；
- 只读：无连接/断开/配对/删除按钮或右键写操作；无行操作菜单；
- 无障碍：每行 `aria-label` 包含名称、类别、脱敏地址、连接状态。

### 6.4 底部统计

沿用性能页统计卡样式，两列布局：

| 左列（2×2） | 右列（字段行） |
|---|---|
| `已连接`：已连接设备数（未知时 `—`） | `适配器名称`：适配器名/`—` |
| `已配对`：去重后配对总数（数据源有效且无设备为 `0`） | `蓝牙地址`：经 `SensitiveDisplay` 脱敏/`—` |
| `可连接`：`是`/`否`/`—` | `制造商`：映射后的厂商/`—` |
| `可发现`：`是`/`否`/`—` | `无线电状态`：`已开启`/`已关闭`/`已禁用`/`—` |

- 数字/字段字号与层级复用性能页现有统计规范；
- 无线电 Off/Disabled 时 `可连接`/`可发现` 显示 `—`（若 Win11 目标机确认任务管理器显示 `否`，再按规格统一；当前不猜）；
- 数据源不可用/无缓存时显示 `—`，不显示伪 0；
- 浅/深色、高对比、减少动效、960 最小窗口与窄布局均复用现有 token/断点。

### 6.5 本地化与测试

- 新增中英文 key：标题、副标题、设备数、空态、类别、连接/断开、可连接/可发现、适配器字段、状态、未知值；
- 不写死中文；英文扫描通过；
- Headless 用例（合成 `BluetoothMetrics`）：
  - `IsPresent=false` 不显示资源卡；
  - 有适配器：侧栏/页头/设备行/统计值正确；
  - 0 设备空态；2 设备（1 连接、1 断开、1 未知连接）；排序稳定；
  - 无线电 Off/Disabled/Unknown 字段映射；
  - 类别 Audio/OtherLowEnergy/Other 文案；
  - 脱敏开/关影响地址、不影响其他字段；
  - 蓝牙页无概览/详情分段、无迷你图/无 ChartArea；
  - 窄窗（960×600）无溢出；
  - 从蓝牙切换其他资源与 PerfDetail 状态互不污染；
- 可见 UI 变化后更新 Headless/黄金截图基线（按现有金标准流程）。

## 7. 性能、资源与回退

- **零后台成本**：只有性能页可见时才刷新；离开页面立即停止；蓝牙源非活动态不调用 WinRT/Win32；
- 活动态 TTL 2 s（可调）轮询；设备列表通常 <20 项，内存与 UI 开销可忽略；
- 首次进入性能页异步刷新，不阻塞页面构建；预算/超时由现有 `SamplingCoordinator` 管理；
- 失败降级与健康状态接入 `SourceHealthTracker`，不拖慢其他源/快照；
- 无新增历史表/遥测/常驻线程；WinRT 对象、`Radio`、`BluetoothAdapter`、设备列表引用及时释放；
- 回滚：蓝牙源与 UI 分支均可独立移除；无 `IBluetoothSource` 时 `SystemMetrics.Bluetooth=Unavailable`，性能页行为与当前版本一致；
- 验收门禁：现有格式/构建/串行测试/英文扫描/漏洞审计/AOT 冒烟/性能冒烟不回退；记录蓝牙激活态刷新 P95、空闲 CPU、工作集与 AOT 体积/启动数据。

## 8. 安全与隐私

- 标准权限；不调用 UAC/管理员接口、不写注册表/系统设置；
- 不修改无线电/设备：不调用 `RequestAccessAsync`、`SetStateAsync`、配对/解除配对/连接/断开/删除接口；
- 不扫描附近设备：不使用 `BluetoothLEAdvertisementWatcher`、不发起 inquiry；
- 不调用 `FromIdAsync`/GATT（首版），避免打开设备连接或 UI 线程副作用；
- 地址在 UI、aria-label、复制文本中统一经 `SensitiveDisplay`（关闭“显示敏感信息”显示“已脱敏”）；
- 不将设备名/地址写入日志、历史、导出或遥测；失败仅记录通用错误类别。

## 9. 测试与验收清单

### 9.1 单元测试（无硬件）

- 类别映射（CoD Major/LE 回退/未知）；
- 地址规范化/跨源去重/无效地址；
- 设备排序（已连接优先、名称/地址稳定）；
- 计数与显示格式（已连接/已配对、`—`、状态映射）；
- 源状态机（非活动零调用、激活刷新、TTL 缓存、单飞、失败保留/过期清空）；
- 模型无冗余字段、无可选未实现字段。

### 9.2 Headless/UI 测试

- §6.5 全部用例；另测蓝牙页无图表/无概览详情分段、只读无额外操作、英文文案存在；
- 如共享性能侧栏布局变化，更新黄金截图并逐项评审差异。

### 9.3 Windows 集成/真机（Win10 19045 x64 + Win11 23H2+ 各一台，标准用户）

1. 无蓝牙硬件：`IsPresent=false`，无异常；
2. 蓝牙关闭：RadioState=Off，已配对设备仍可枚举（已验证），连接/可连接/可发现按实际/`—`；
3. 蓝牙开启无设备：`0 已配对`、空态；
4. 经典音频设备已配对未连接：名称/地址/类型/已断开；
5. BLE/双模设备已配对未连接：去重、`其他 (BLE)`/正确类别；
6. 已连接经典/BLE 设备：状态与计数更新；
7. 无线电切换/连接切换/设备增删：2 s TTL 内（或约定延迟）更新；
8. 非活动页面：无蓝牙刷新/无异常 CPU/句柄增长；进入/离开性能页切换；
9. 关闭“显示敏感信息”脱敏；英文界面；
10. 与任务管理器对照并记录差异与未支持项。

### 9.4 发布门禁

- `dotnet restore --locked-mode`、Release 构建、`dotnet format --verify-no-changes`、串行全量测试、英文扫描、漏洞审计、AOT 冒烟/发布、性能冒烟；
- 记录 AOT 单文件字节数/SHA、冷/热启动、空闲 CPU/工作集、蓝牙刷新耗时 P95；与冻结基线对比；
- 若 AOT 失败，停止发布并回滚 B0 依赖改动，不删测试/弱化断言。

## 10. 实施阶段与交付物

| 阶段 | 工作 | 交付/退出 |
|---|---|---|
| **B0 约束与可行性门** | ADR-0051；AGENTS/架构测试白名单；最小 TFM/依赖尝试（先 19041 稳定投影，必要时 CsWinRT）；正式工程验证 `FindAllAsync(selector, props)`、Radio、TTL/Active 无 WinRT 非活动态、`PublishAot` 冒烟；记录 AOT 体积/启动/工作集 | AOT 冒烟可运行且属性查询/Radio 成功；否则停止并回滚依赖，不进入 UI/功能实现 |
| **B1 Domain/Engine/UI 骨架** | 最小模型/`IBluetoothSource`/采样源可选接入/`SystemMetrics.Bluetooth`；`PerformancePage` 蓝牙资源卡/页头/列表/统计/空态/本地化/脱敏/无图表/无概览详情；合成数据单测与 Headless；必要时黄金截图 | 合成测试与 UI 测试通过；无硬件依赖；不影响现有资源 |
| **B2 正式 Windows 采集** | `WindowsBluetoothSource`：适配器/Radio、双 selector 属性、去重/分类、Win32 适配器信息与可连接/可发现、活动态 TTL/单飞/失败降级；Desktop/AppModel 按需激活接线；集成测试 | Win10/Win11 对照矩阵通过；非活动零调用；标准权限无写操作 |
| **B3 规格与收口** | 更新 `wintask-ui-ux-spec.md`、`wintask-metrics-spec.md`（如需指标口径）、ADR-0051、`wintask-0.4.0-verification.md`；全量门禁、截图、AOT/性能复验；记录限制与未验证项 | 全部门禁通过；文档同步；可独立回滚 |

**后续独立机会（不在本方案）**：多适配器、电量（GATT/AEP）、事件驱动刷新、设备详情/复制；每项需独立 ADR、收益/成本证据与测试。

## 11. 风险与待验证

| 风险 | 影响 | 应对/验证 |
|---|---|---|
| WinRT/CsWinRT NativeAOT 兼容与体积 | B0 不通过 | B0 实机 `PublishAot` 验证；版本锁定/记录；失败即停止并回滚，不引入私有/外部方案 |
| AEP 属性数组封送在 AOT 下行为 | 属性查询失败 | 正式工程 B0 复验；失败则退化为无属性列表或停止，不逐设备 `FromIdAsync` |
| `Radio.GetRadioAsync` 原生架构要求 | 跨架构无 radio | x64 构建满足 x64；ARM64 后续需原生 ARM64 构建；文档记录 |
| 无线电关闭时 Win32 信息不可用 | 名称/厂商/可连接缺失 | 地址用 WinRT 回退；其余显示 `—` 或同会话上次成功值，不用主机名伪造 |
| AEP 属性缺失/驱动差异 | 连接/类别未知 | 未知显示 `—`/Other；真机矩阵记录差异 |
| Win32 可连接/可发现状态不一致 | 个别机器显示偏差 | 仅按 API 返回值显示；不从其他信号猜测；限制写入验证记录 |
| 2 s 轮询开销或 TTL 选择 | CPU/延迟 | B2 实测 P95；必要时调 TTL；超过预算再单独评估事件驱动 |
| 隐藏/重复/临时设备 | 列表波动 | 按地址去重、稳定排序、TTL 刷新；真机观察 |
| WinRT 依赖预览版/新增包 | 构建稳定性/审查 | 优先稳定版；必要时按 AGENTS 记录风险、更新锁文件与 ADR |
| 与任务管理器分类/状态细节差异 | 对照不完全一致 | 公开接口可解释映射；不模仿内部启发式；验证记录列明 |

## 12. 验收定义

1. 未实施前：仓库不含蓝牙实现代码；本方案为唯一实施依据；
2. 实施完成后：
   - 无适配器时不显示蓝牙资源卡；
   - 有适配器时，性能页蓝牙页呈现参考图结构：侧栏卡、页头、设备列表、底部统计与适配器信息；
   - 设备列表与计数来自系统公开接口并去重，与本机系统设置/任务管理器可对照；
   - 无线电/key字段缺失显示 `—`，不伪造 0/连接/电量；
   - 仅性能页可见时刷新，离开后零 WinRT 调用；标准权限、无写操作、无扫描、无日志敏感数据；
   - 浅/深色、高对比、960×600、中英文、Headless/截图/性能/AOT/漏洞门禁通过；
   - Win10 19045 与 Win11 23H2+ 真机验证记录完整，差异与未支持项明确。

## 13. 变更记录

| 版本 | 日期 | 变更 |
|---|---|---|
| v1.0 | 2026-12-26 | 初版：基于 WinRT 放宽与只读探针，给出数据模型、采集、UI、测试与阶段计划 |
| v2.0 | 2026-12-26 | 逐项审计重写：新增按需激活（性能页可见时才刷新）与零后台调用；删除电量/GATT、DeviceWatcher/事件、`FromIdAsync` 回退、主机名回退、冗余模型字段、多适配器、未验证类别、26100/preview 预设；明确蓝牙无概览/详情分段与无图表；收缩 AEP 属性与测试矩阵；补强 B0 AOT/依赖门禁、失败策略、验收定义 |
