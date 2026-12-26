# ADR-0054：蓝牙仅在开启时显示，已连接设备电量只读展示（PnP 设备属性）

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[ADR-0053](0053-bluetooth-readonly-page-and-winrt-exception.md)（蓝牙只读页与 WinRT 窄例外，电量/可见性由本 ADR 修订）、[wintask-metrics-spec.md](../wintask-metrics-spec.md) §6.4、[wintask-ui-ux-spec.md](../wintask-ui-ux-spec.md) §4.8、`src/WinTask.Windows/Bluetooth/BluetoothBatteryProbe.cs`、`tests/WinTask.Windows.IntegrationTests/BluetoothTests.cs`

## 背景

BT-05 初始实现仅在 `BluetoothMetrics.IsPresent=false` 时隐藏蓝牙资源卡，因此无线电关闭时仍会显示“蓝牙”卡和页面；用户要求**蓝牙关闭时隐藏，仅在蓝牙打开时显示**。同时用户要求**显示已连接蓝牙设备的电量**；ADR-0053 首版曾明确不做电量/GATT，现按用户显式需求重新决策。

本机（Windows 10 19045 x64，标准用户，Intel 蓝牙适配器，蓝牙耳机已连接）只读验证：Windows 在 System 类 PnP 双模蓝牙耳机节点上发布设备属性 `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`（`DEVPROP_TYPE_BYTE`，值 100）；该属性随连接状态存在，可经 `cfgmgr32` 只读查询，无需连接设备或 GATT 访问。

## 决策

1. **可见性**：性能页仅在 `BluetoothMetrics.IsPresent && BluetoothMetrics.RadioState == BluetoothRadioState.On` 时加入蓝牙资源卡/页面。`Off`、`Disabled`、`Unknown`（未确认开启）均隐藏且不出现在侧栏；当前选中蓝牙时资源消失则回退到列表首项（CPU）。蓝牙源仍于性能页可见期间按 TTL 2 s 刷新（含无线电关闭时），以自动发现无线电开启并在开启后重新显示；关闭期间非活动态仍零蓝牙平台调用不变。
2. **Domain 电量字段（仅追加）**：`BluetoothDeviceMetrics` 追加可选 `int? BatteryPercent = null`（0–100 为真实值，未知 `null`）；只有 `IsConnected == true` 的设备由采集源附带电量，已断开/未知连接设备保持 `null`，UI 不展示缓存旧电量。不进入 CLI/MCP JSON、历史、`.wtrace`、导出或托盘。
3. **电量来源（只读、标准权限、非 GATT）**：
   - 仅枚举 PnP 设备实例 ID（`CM_Get_Device_ID_List_SizeW`/`CM_Get_Device_ID_ListW`，有界 4M 字符/16,384 设备），对包含设备 12 位十六进制地址 token 的节点读取属性 `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2`（`CM_Locate_DevNodeW` + `CM_Get_DevNode_PropertyW`）。
   - 只接受整数属性类型（Byte/Int16/UInt16/Int32/UInt32/Int64/UInt64）且原始值 0–100；缺失、非法、超界、错误类型返回 `null` 并在 UI 显示 `—`，不伪造 0%。
   - 不调用 GATT（`GetGattServicesAsync`/`ReadValueAsync`）、`FromIdAsync`/`FromBluetoothAddressAsync`、不配对/连接/断开、不写无线电、不订阅事件；PnP 调用在采集后台刷新路径执行，不阻塞 UI 线程。
   - 互操作声明仍只放 `src/WinTask.Windows/Interop/NativeMethods.Bluetooth.cs`（`LibraryImport`），读取逻辑位于 `WinTask.Windows/Bluetooth/BluetoothBatteryProbe.cs`，符合 ADR-0053 的目录约束。
4. **采集调用顺序（Win10 19045 实测约束）**：设备枚举（经典 selector → `FindAllAsync(selector, props)` → LE selector → `FindAllAsync`）必须在 `BluetoothAdapter.GetDefaultAsync()`、`GetRadioAsync()`、`Radio.GetRadiosAsync()` 与 `BluetoothFindFirstRadio` **之前**执行；上述任一调用先执行会让经典 `FindAllAsync(selector, properties)` 挂起直至超时。每次 WinRT 调用仍设 2.5 s 超时并按既有规则降级。
5. **UI 展示**：设备行右侧状态下方为电量行（仅已连接设备）：电池图标 + `86%` 或 `—`（未知/未发布）；`title`/`aria-label` 使用 `电量 86%` / `电量 —`（英文 `Battery 86%` / `Battery —`）。已断开/未知连接设备不显示电量行；无图表、无历史、无写操作；空态与底部统计卡结构不变。
6. **文档与测试**：更新指标口径 §6.4、UI 规格 §4.8、ADR 索引与验证记录 §43；新增电量属性解析/地址匹配/模型缺省测试、UI 隐藏（Off/Disabled/Unknown）与电量显示/脱敏/未知值测试，以及 `--bluetooth-probe` 的电量只读统计（只输出计数与数值，不输出设备名/地址）。

## 影响

- 本机实机探针（Release，无线电 On，蓝牙耳机已连接）：`connectedCount=1`、`connectedBatteryKnownCount=1`、`connectedBatteryValues=100`，设备类别 `Audio=1`、`OtherLowEnergy=1`，经典属性查询成功。
- 性能页在无线电关闭时隐藏蓝牙卡；开启后下一次源刷新（≤TTL 2 s 或首次激活触发）自动出现。
- 不新增依赖、服务、驱动或权限；不修改历史/CLI/MCP/导出契约。

## 备选与取舍

- GATT Battery Service（0x180F/0x2A19）直读：需要连接/打开设备，且经典耳机仅双模或厂商路径才可用；与只读、无连接副作用、无 `FromIdAsync` 约束冲突，未采用。
- 在已断开设备上显示缓存的 PnP 电量：PnP 属性可能保留旧值（实测断开后仍读到 100），会误导且可能过期，故只对当前已连接设备展示。
- 把电量加入底部统计卡：多连接设备时语义不明（总和/最低/列表），首版在每台已连接设备行展示更准确。
- 仅在 `RadioState != Off`（含 Unknown）时显示：未知可能并非开启，违背“只有打开才显示”，故严格要求 `On`。
- 轮询 `BluetoothLEDevice.FromIdAsync`/GATT 或修改无线电状态：增加权限/连接副作用及 WinRT 异常风险，不采用。
