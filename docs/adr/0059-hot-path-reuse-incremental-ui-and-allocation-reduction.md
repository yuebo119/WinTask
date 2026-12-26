# ADR-0059：热路径复用、增量 UI 更新与采集分配优化

- 状态：已接受（2026-12-27）
- 日期：2026-12-27
- 关联：[wintask-architecture-design.md](../wintask-architecture-design.md) §7.2、[wintask-0.4.0-verification.md](../wintask-0.4.0-verification.md) §50、`ProcessGrouping.cs`、`ProcessViewLogic.cs`、`ProcessTable.cs`、`ProcessPage.cs`、`ProcessTablePainter.cs`、`ProcessMetricsTracker.cs`、`PdhUtil.cs`、`PdhWorkUnitSource.cs`、`DiskMetricsSource.cs`、`EtwNetworkSource.cs`、`NetworkProbe.cs`

## 背景

整体剖析显示，快照每秒刷新时的主要开销不在指标公式本身，而在重复的数据流转与对象分配：

1. UI 每次刷新都重建 `ProcessGroupingModel`（600 进程、120 个应用组实测约 1.2–1.8 ms、约 300 KB/拍），即使只有 CPU/内存/磁盘等度量变化，分组身份、树边与显示标签完全未变。
2. `ProcessViewLogic` 应用视图为每个分组复制成员列表、分配排序索引/数组/闭包，再以 `List → ToArray` 输出可见行（约 200–300 KB/拍，搜索另产生 `Pid.ToString` 等临时字符串）。
3. `ProcessTable` 对外 props 变化即触发整棵 DOM 重建（表头/提示/语义镜像 64 槽约 52 KB/拍），而每拍变化的只是行数据、表头汇总与语义标签。
4. `ProcessMetricsTracker` 每条进程每拍调用 `Grouping.NameFor` 切路径字符串（约 27 KB/拍）；Windows 采集侧的 PDH 实例名、磁盘卷 LINQ、Work Unit 字符串、网络探测字符串和 ETW 每事件 `AddOrUpdate` 闭包也在持续产生短命对象。

同时，性能门禁要求保持既有排序/滚动/跳转延迟，不能以更大的排序元素或额外逐拍重建换取分配下降；也不能改变快照不可变、采样账本、指标口径、权限与 AOT 约束。

## 决策

1. **分组结构按身份复用（`ProcessGroupingModel.TryRebase`）**
   - 仅当新快照行数与每行位置对应的 `ProcessKey`、`ParentPid`、`SessionId`、`HasVisibleWindow`、`IsCritical`、`IdentitySource`、`Name`、`Path`、`DisplayName`、`ApplicationName`、`PackageGroupKey`、`GroupKey` 全部未变时，原地重绑 `_rows`、各 `TreeGroup.Root/Primary`、`TreeMember.Row` 与 `SingleRowInfo.Row`；任一项变化或行数变化返回 `false`，由 `AppModel` 完整重建。
   - `AppModel.RefreshFromSnapshot` 统计 `GroupingModelBuildCount`（结构重建）与新增 `GroupingModelReuseCount`（复用）；旧/新模型为同一实例时跳过 `ExpandedGroups` 迁移扫描。
   - 分组模型仍只在 UI 线程使用；度量值、状态、图标路径、聚合值继续在投影时从最新行读取，不缓存陈旧度量。

2. **应用视图投影减少临时对象但保持精确输出**
   - 折叠分组复用单个 `collapsedScratch` 列表完成排序/聚合，不再复制成员列表；仅展开或搜索命中的分组保留成员列表。
   - 单窗口应用组直接读取唯一成员；`ViewItem` 共享空成员列表并单独保存 `MemberCount`，折叠行不再为子行保留成员。
   - `SortTreeMembers` 使用 `List<TreeMember>.Sort(IComparer)`（`Index` 作为唯一并列键）；`SortViewItems` 直接排序并复用 `FirstIndex` 细目；`EmitItems` 先精确计数再一次性填充 `ProcessViewRow[]`，不再 `List → ToArray`。
   - PID 搜索使用 `stackalloc` + `TryFormat` 匹配，不分配 `Pid.ToString()`。
   - `SortRows` 保留现有数组/索引排序：实测池化 `RowSortEntry` 方案虽消除分配，但 1000 行排序 P95 变慢约 25%，不满足性能门禁，已回滚。

3. **进程表增量刷新（`ProcessTable.Sync`）**
   - `ProcessPage` 缓存 `ProcessTable` 实例；挂载后指标行、选中、搜索、比例模式、内存/网络总量变化走增量路径：更新字段、强制刷新可见语义行标签与选中态、递增 `_paintVersion` 并 `InvalidatePaint`，不重建表头/表体 DOM。
   - 表头汇总文本使用 `Text.Bind` 读取 `_summaryRevision` 的绑定节点，`Summary` 变化时只更新绑定文本；无障碍标签使用可复用 `StringBuilder` 与 `ProcessCellFormatter.AppendText` 直接追加格式化值，避免逐单元格中间字符串。
   - 结构变化（模型、列集合、列宽、行高、行数、排序、语言）仍通过 `Invalidate()` 走完整 `Build()`；列/列宽变化先 `ApplyLayoutOverride` 重写根样式轨道，保留既有列宽即时生效语义。
   - `ProcessTablePainter` 的单元格文本缓存改为包含列值/显示上下文的可跨快照缓存（上限 1024，按当前区域文化清理）；`ProcessNameUi` 缓存路径文件名（上限 1024）；两者均有界。

4. **采集热路径去分配**
   - `Grouping.NameFor` 增加路径→文件名主干与名称→去扩展名的有界缓存（各 1024），路径缓存加锁与既有路径键缓存一致。
   - 新增 `PdhUtil.VisitArray<TVisitor>`（`IPdhCounterVisitor`）以 UTF-16 span 流式访问 PDH 数组项，不创建逐项字符串/列表；`DiskMetricsSource` 改用值访问器并复用 5 个计数器字典，移除逐拍 LINQ 投影/去重与临时集合。
   - `PdhWorkUnitSource` 将 PDH 实例名放入有界字符串池并使用 `Dictionary<string,uint>.GetAlternateLookup<ReadOnlySpan<char>>` 按 span 查宿主归属，避免逐项 `new string`。
   - `EtwNetworkSource` 以 `_counterGate` 保护的普通字典替代 `ConcurrentDictionary` + 每事件闭包 `AddOrUpdate`；读取时在同一锁内生成速率并清空计数，保持计数不丢失且回调短临界区。
   - `NetworkProbe.Enumerate` 稳态只读取接口表计数器/签名（≤64 接口签名为 `stackalloc`），别名/描述/MAC 等静态元数据使用已有 5 s 拓扑缓存；仅缓存刷新或元数据槽缺失时解析字符串（保留缺失回退）。网络/磁盘/Work Unit 的输出对象仍每次发布不可变副本。

5. **契约与边界**
   - 不改变快照/列/CLI/MCP/设置/权限契约；`TryRebase` 与 `GroupingModelReuseCount` 为增量公开 API，UI 只通过 `AppModel` 使用；不新增依赖、线程、反射、动态代码生成或非公开系统接口。
   - 新增缓存全部有界，不保留进程/路径无界增长；不改变 AOT 约束（`LibraryImport`/span/源生成范围不变）。

## 影响

- **性能（本地 600 进程 / 120 应用组 Release 基准）**：刷新分组 1.757 ms/298,744 B → 0.347 ms/952 B；应用视图 106 KB/拍（原 197–308 KB）；每拍 UI 帧 1.216 ms/172,370 B → 1.073 ms/109,374 B，表头/表体增量重建期间 `TableBuildAllocatedBytes=0`；单拍 UI 总链路约 3.47 ms/668 KB → 1.93 ms/217 KB（约 −44% 时间、−68% 分配）。`BuildColumns` 分配 27,681 B → 1 B。Windows 采集实测：NT 2.1 ms（48 KB，样本数组输出）、磁盘 0.13 ms（428 B）、GPU 1.47 ms（8.5 KB）、Work Unit 0.21 ms（482 B）、网络 0.82 ms（3.9 KB）、电池 0.002 ms（280 B）。
- **门禁**：1000 行排序/滚动/跳转仍满足原有延迟门禁且与优化前同量级；70 张黄金截图与基线逐像素一致；全量测试通过；NativeAOT 仅 +13,312 字节。
- **未验证/限制**：见验证记录 §50（真实窗口/多屏/200% DPI 人工目视与空闲工作集 80 MB 门禁未复测；性能冒烟在旧预览 PID 20432 后台占用环境下采集，跳转 P95 需关旧预览后复测；ETW 每事件锁方案未在管理员高流量网络下做吞吐压测）。

## 备选与取舍

- **用新快照重建分组模型**：实现简单但每拍约 1.2–1.8 ms 与 300 KB 分配，且分组结构其实稳定；改为保留结构、仅重绑行，身份变化仍重建，未采用全量重建。
- **将分组模型整体改为索引化（TreeMember 仅存索引）**：可进一步去行视图拷贝，但会改动分组/聚合/查询全部读路径与状态迁移，收益约为每拍 <0.1 ms，风险大；采用行视图原地重绑，保持结构语义不变。
- **进程表在 `PropsEqual` 中做副作用更新并返回 true**：绕过 AwAUI 生命周期且易在 remount/测试路径失效，未采用；改为显式 `ProcessTable.Sync` + `Invalidate()` 结构重建，保留直接构造 `ProcessTable` 的测试路径。
- **池化 1000 行排序条目**：GC 分配清零但 P95 回退约 25%（引用复制 + 清零成本），违反性能门禁，回滚并保留原排序实现。
- **单元格文本缓存按 `ProcessKey` 永久缓存**：会保留陈旧值/内存增长；改为包含全部显示输入的值键控有界缓存并随区域文化清理。
- **网络探测每拍读取全部字符串**：约数 KB/拍短命字符串且 MAC 每次拼 `StringBuilder`；改为 TTL 元数据缓存 + 刷新时解析，稳态只读计数器，保留拓扑 TTL 失效语义。
