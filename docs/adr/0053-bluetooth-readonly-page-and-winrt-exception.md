# ADR-0053：蓝牙只读性能页与 WinRT 窄例外（BT-01 B0 闸门）

- 状态：已接受（2026-12-26，B0 闸门已验证通过）
- 日期：2026-12-26
- 关联：[wintask-optimization-plan.md](../wintask-optimization-plan.md) §3.3 / §7 BT-01～BT-06、ADR-0052、ADR-0054（蓝牙仅开启时显示与已连接设备电量，修订本 ADR 首版“不做电量”与 IsPresent 可见性范围）、`src/WinTask.Windows/Bluetooth/`、`tests/WinTask.ArchitectureTests/ArchitectureGuardTests.cs`

## 背景

WinTask 采用 NativeAOT + 零新增运行期依赖约束，而蓝牙只读采集需要 WinRT 的 `Windows.Devices.Bluetooth`（经典与 BLE 双 selector、Radio 状态、AEP 属性数组）。官方事实与本地探针确认：`BluetoothFindFirstDevice` 不覆盖 BLE；`Radio` 只读无需 `RequestAccessAsync`；`DeviceInformation.FindAllAsync(selector, string[] properties)` 在未注册 `string[]` AOT shim 时会抛出 `InvalidCastException 0x80004002`（IID E2FCC7C1…）。B0 必须先在正式工程与 `PublishAot` 发布物上验证依赖、TFM、投影与封送可行，否则停止并回滚。

## 决策

1. **窄例外范围**：仅允许 `WinRT`/`Windows.Devices.*` 引用出现在 `src/WinTask.Windows/Bluetooth/`。Domain/Engine/UI/Storage/Desktop 业务代码不得引用 WinRT 类型；`Interop/` 继续只放 `LibraryImport` 声明；不新增第三方蓝牙库、外部进程、管理员默认权限或手工 ABI。
2. **目标框架**：`WinTask.Windows`、`WinTask.Desktop`、`WinTask.Windows.IntegrationTests`、`WinTask.ElevationProbe` 使用 `net11.0-windows10.0.19041.0` + `TargetPlatformMinVersion=10.0.19041.0`；不预设 26100 TFM。投影使用稳定版 SDK 包 `WindowsSdkPackageVersion=10.0.26100.87`（非 preview），并写入各自 `packages.lock.json`；还原使用 `--locked-mode`。
3. **AOT 封送兼容**：`src/WinTask.Windows/Bluetooth/BluetoothWinRtInterop.cs` 声明 `[assembly: WinRT.GeneratedWinRTExposedExternalType(typeof(string[]))]`，配合 `WinTask.Windows.csproj` 既有 `AllowUnsafeBlocks=true`，使 `FindAllAsync(selector, string[] additionalProperties)` 在正式工程与 NativeAOT 下可用；AEP 属性只请求 `DeviceAddress`、`IsConnected`、`Bluetooth.Cod.Major`、`Bluetooth.Le.Appearance` 四项。
4. **B0 探针证据（本机 Win10 19045 x64，标准用户）**：
   - 正式工程与 `PublishAot` 发布物均成功调用 `BluetoothAdapter.GetDefaultAsync()`、`Radio.GetRadiosAsync()`、经典/LE 双 selector `FindAllAsync(selector, string[] props)`；
   - 本机返回适配器 1 个、Radio 2 个、经典 2 个、LE 1 个（按地址去重 2 个，`IsConnected=False`，经典设备 Cod.Major 4，LE 设备 Cod.Major=0/Appearance=0 → 归 `OtherLowEnergy`）；
   - 无 `FromIdAsync`、无 `RequestAccessAsync`、无 `SetStateAsync`；不订阅 `StateChanged`；
   - AOT 发布冒烟退出码 0；详细字节数/SHA-256/启动与工作集记录见验证记录（BT-06）。
5. **蓝牙只读模型与按需源**：Domain/Engine 仅落地 `BluetoothMetrics`/`BluetoothDeviceMetrics`/`BluetoothRadioState`/`BluetoothDeviceCategory` 与 `IBluetoothSource`，`SystemMetrics` 尾部追加 `Bluetooth` 默认 `Unavailable`；蓝牙不进入每拍动态源 worker，仅性能页可见时按 TTL 2 s 单飞刷新，非活动态零 WinRT/Win32 调用；不写历史/导出/CLI/MCP schema，不参与托盘/更新。UI 只读、无概览/详情分段、无图表/电量/写操作，地址经 `SensitiveDisplay` 脱敏。
6. **自动化守卫**：`ArchitectureTests` 新增 WinRT 目录限制、TFM/稳定投影断言，并断言蓝牙目录确含 WinRT 引用（避免守卫空转）。`AGENTS.md` 同步窄例外说明。

## 影响

- 全解决方案 Windows 项目 TFM 升级到 `net11.0-windows10.0.19041.0`，锁文件更新；无新增 NuGet 包（SDK 投影为框架引用）。
- 回滚步骤：撤销 TFM/`WindowsSdkPackageVersion`/蓝牙目录/ADR/守卫与锁文件变更并恢复 `net11.0-windows`；B0 已通过，但 BT-02～BT-06 仍按独立功能增量可单独回退（移除源注入与 UI 分支即可回到无蓝牙行为）。

## 备选与取舍

- 使用文件式 C# 脚本/外部进程读取蓝牙：被否决（正式工程与外置封送不一致，且新增外部进程）。
- 手工拼 WinRT ABI 或引入第三方蓝牙库：被否决（违反零新增运行期依赖与 AOT 治理）。
- 将 WinRT 引用扩散到 Engine/UI 或直接缓存 WinRT 对象：被否决（分层与 AOT 风险）。
- 使用 preview SDK 投影或 TFM 26100：被否决（B0 明确不锁 preview、不预设 26100）。
