# ADR-0055：网络页 Wi-Fi 字段、字节速率、IPv6 单行与设备性能卡可用性显隐

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[ADR-0053](0053-bluetooth-readonly-page-and-winrt-exception.md)、[ADR-0054](0054-bluetooth-visible-only-when-radio-on-and-connected-battery.md)、[wintask-metrics-spec.md](../wintask-metrics-spec.md) §4.2、[wintask-ui-ux-spec.md](../wintask-ui-ux-spec.md) §4.1/§4.5、`tests/WinTask.UI.HeadlessTests/ProcessTableHeadlessTests.cs`、`tests/WinTask.GoldenShots/Program.cs`

## 背景

用户实机截图反馈四点：

1. 以太网页面仍显示 `SSID`、`信号强度` 两行（均为 `—`）；只有 Wi-Fi 连接才应显示这两行。
2. IPv6 长地址（如 8 组完整地址）在概览统计的右侧字段列换行到最后两位；需要单行显示。
3. 现有 `发送/接收` 以 `Kbps/Mbps` 显示，不够直观；希望保留原速率显示的同时补充 `KB/s`/`MB/s` 这类更直观的实时速度。
4. GPU、无线网卡、电池、蓝牙等设备性能页应在能正常访问、读得到状态时才显示；读不到状态（例如蓝牙关闭）时不应显示卡片，也不应出现“未检测到活动适配器”占位卡。

## 决策

1. **无线标识与 Wi-Fi 字段行**
   - `NetworkAdapterMetrics` 追加 `IsWireless`（接口类型 `IF_TYPE_IEEE80211 = 71` 为 true）与 `HasWirelessStatus`（本次 `WlanQueryInterface(wlan_intf_opcode_current_connection)` 成功解析当前连接状态为 true），由 `NetworkProbe`/`NetworkMetricsSource` 写入，不进入 CLI/MCP JSON、历史或导出 schema。
   - 网络概览仅在 `adapter.IsWireless == true` 时显示 `SSID` 与 `信号强度` 两行；已连接 Wi-Fi 但元数据不可解码/缺失时仍显示两行并取值 `—`（真实 `0%` 显示 `0%`）。
   - 以太网/VPN/虚拟适配器不显示 `SSID`、`信号强度` 两行；`DNS 名称` 始终显示（缺失 `—`）。

2. **IPv6 单行显示**
   - 概览硬件字段行标记 `.wt-hw-row.is-ipv6` / `.wt-hw-val.is-ipv6`，采用 `white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 11px; letter-spacing: -0.02em`（窄窗 `10px`/`9.5px`）；整行设置 `title` 为完整地址。详情卡片 `.wt-kv-value.is-ipv6` 同样单行省略（`11px`，窄窗 `10.5px`）并设置完整地址 `title`。原值完整保留在文本/无障碍内容中，不修改/截短数据本身，敏感信息开关仍按原逻辑脱敏。

3. **直观字节速率副行（保留现有速率）**
   - 新增 `MetricFormatter.FormatNetworkByteRate(double? mbps)`：基于同一 `SendMbps`/`ReceiveMbps` 以 1000 进制网络单位换算（1 Mbps = 125 KB/s），输出 `B/s`/`KB/s`/`MB/s`/`GB/s`/`TB/s`，缩放后保留 1 位小数，`null → —`，真实 0 显示 `0 B/s`，负值按 0 处理。
   - 概览统计卡 `发送`/`接收` 的原 `Kbps/Mbps` 主值（`FormatNetworkRate`）保持不变；在各自 `.wt-sr-val` 下方增加 `.wt-sr-alt` 副行显示字节速率（如 `1.0 KB/s`、`10.0 MB/s`）。详情页“流量统计”保留 `发送速率`/`接收速率`，并新增 `发送速度`/`接收速度` 两项同口径字节速率。
   - 不新增采样源；曲线、tooltip、侧栏副标题、进程表网络列口径不变。

4. **设备性能卡可用性显隐（统一规则）**
   - **网络（含无线网卡）**：移除“未检测到活动适配器”占位资源卡；只为 `system.NetworkAdapters` 中的活动适配器建卡。无线适配器仅在 `HasWirelessStatus == true` 时显示（Wi-Fi 关闭/断开/状态读取失败时隐藏）；以太网/虚拟适配器保持由探针侧过滤活动接口的既有规则。
   - **GPU**：仅为 `UtilizationPercent.HasValue` 的适配器建卡（真实 `0%` 可用，不隐藏；PDH/驱动不可访问、读不到状态时隐藏）。每张卡独立判断。
   - **电池**：仅在 `IsPresent && ChargePercent.HasValue` 时建卡（真实 `0%` 可用；未检测到电池或电量状态不可读时隐藏）。
   - **蓝牙**：沿用 ADR-0054，仅 `IsPresent && RadioState == On` 时显示。
   - **选中回落**：按资源 `Id` 保持当前选中页。选中的资源仅因其他卡片显隐而位移时继续保留；当前设备页消失时临时回退到列表首项并缓存缺失资源 `Id`，该设备恢复且选中索引未被用户改选时恢复原页；用户主动改选后以新选择为准。侧栏标题、统计与无障碍同步更新。

5. **验证**
   - Domain：`FormatNetworkByteRate` 的 null/0/小流量/KB/s/MB/s/GB/s/负值边界。
   - Headless：Wi-Fi 与以太网字段行差异、Wi-Fi 缺测 `—` 与真实 `0%`、概览字节速率副行与详情速度行、IPv6 概览/详情单行与 `title`、960×600 适配、GPU/无线/电池/蓝牙不可用隐藏与真实 0 恢复、选中资源消失/恢复与回落。
   - Windows 集成：真实 `NetworkMetricsSource` 的 802.11 适配器 `IsWireless` 与 `HasWirelessStatus` 一致性。
   - GoldenShots 英文扫描夹具中 Wi-Fi 字段行保持可扫描；验证记录见 `docs/wintask-0.4.0-verification.md` §44。

## 影响

- 正：以太网页面不再出现无关的 SSID/信号行；IPv6 不再折行；发送/接收同时提供 `Kbps/Mbps` 与直观 `KB/s/MB/s`；不可用设备的性能卡与空网络占位消失，也避免选中卡消失后误落到无关资源。
- 不改：网络/GPU/电池采样源、底层指标定义、历史/导出/CLI/MCP 字段、蓝牙可见性（ADR-0054）、采样前后台间隔与两档语义。
- 限制：无线状态字段依赖 Native Wifi API，WLAN 服务不可用时无线性能卡按“检测不到状态”隐藏；IPv6 窄窗使用省略号并保留 `title`，极窄宽度下不保证完整字符串逐字可见。
