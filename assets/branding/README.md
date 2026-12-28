# WinTask 品牌图标（W-Pulse）

WinTask 的原创图标：**Windows 11 风格扁平圆角方形蓝色底 + 纯白 W 波形 + 右上角扁平活性点**。
设计目标是现代、扁平、克制，在托盘小尺寸与窗口/安装器大尺寸下保持同一辨识度，并与 WinTask 的“实时性能监测 / 任务管理”语义一致；去除高光、斜纹、内描边、投影与多色渐变等立体装饰。

> 原创资产：不包含任何第三方产品的图标、商标或素材；随 WinTask 项目以 MIT 许可发布（© 2026 WinTask contributors）。
>
> 例外：`awaui-badge.svg` 为 README 顶部 AwAUI 徽章，内嵌 AwAUI 官方 NuGet 包图标（归 AwAUI 所有，用于标识所用 UI 框架；不用于 WinTask 应用图标）。

## 设计说明

| 元素 | 说明 |
|---|---|
| 轮廓 | 圆角方形（rx≈22%），圆角外透明，适配 Windows 11 图标网格与商店规范 |
| 背景 | 扁平双色蓝垂直渐变：Azure `#3B8EF5` → Cobalt `#2563EB`；无高光、斜纹、内描边或外部阴影 |
| 主标记 | 纯白 `#FFFFFF` 连续 **W** 波形，等宽圆头描边（92/1024），同时表达 “WinTask” 与性能脉冲 |
| 活性点 | 右上角扁平圆点，静态品牌色为翡翠绿 `#34D399`；托盘实时 CPU 模式按负载变为琥珀/红色作为状态提示 |
| 一致性 | 应用图标、窗口图标、安装器与托盘图标共用同一 W-Pulse 主稿、比例与留白；托盘不再使用独立单色 W 标识 |
| 小尺寸 | 由 1024 主稿 LANCZOS 降采样；小尺寸仍保留 W 轮廓，活性点缩小为提示点 |

## 文件清单

```text
assets/branding/
├── wintask-icon.svg            # 原始矢量主稿（1024 viewBox，透明圆角外）
├── wintask-icon-1024.png       # 原始高分辨率底稿 PNG
├── wintask-icon-512.png        # 512 px 图标
├── wintask-icon-256.png        # 嵌入 exe：窗口/关于页；README Logo
├── wintask-icon-128.png        # 嵌入 UI：品牌图
├── wintask-icon-64.png         # 64 px 图标
├── wintask-icon-48.png         # 48 px 图标
├── wintask-icon-32.png         # 32 px 图标
├── wintask-icon-24.png         # 24 px 图标
├── wintask-icon-20.png         # 20 px 图标
├── wintask-icon-16.png         # 16 px 图标
├── wintask-icon-preview.png    # 设计预览板（色板/尺寸阶梯/托盘示意）
├── wintask.ico                 # Windows 多尺寸 ICO（16,20,24,32,40,48,64,128,256）
├── wintask-tray-32.png         # 嵌入托盘图标（与主稿同一图形）
├── wintask-tray-light-16.png   # 浅色任务栏托盘图标（16/20/24/48 px）
├── wintask-tray-light-20.png
├── wintask-tray-light-24.png
├── wintask-tray-light-48.png
├── wintask-tray-dark-16.png    # 深色任务栏托盘图标（16/20/24/48 px）
├── wintask-tray-dark-20.png
├── wintask-tray-dark-24.png
├── wintask-tray-dark-48.png
├── wintask-badge-icon.svg      # 徽章专用紧凑图标（16×16，无透明留白，供 README/徽章嵌入）
├── wintask-badge.svg           # WinTask 版本徽章（flat-square，内嵌徽章图标，右侧显示当前版本号）
├── awaui-badge.svg             # README 顶部 AwAUI 徽章（内嵌 AwAUI 官方图标）
└── generate_icons.py           # 可复现生成脚本（Pillow + 本地 Chrome/Edge）
```

> 以上为仓库跟踪的全部品牌图标资产（含原始底稿、各尺寸 PNG、托盘浅/深色变体、ICO、预览板与生成脚本）。修改主稿后运行生成脚本即可重建全部资源。

## 使用规范

- **应用/安装器/快捷方式**：优先使用 `wintask.ico`（Win32 资源、NSIS、快捷方式）；窗口/关于页使用 `wintask-icon-256.png` 或 SVG。
- **UI 品牌图**：使用 `wintask-icon-128.png` 或 SVG，保留圆角透明边距。
- **托盘**：使用与主稿一致的 `wintask-tray-32.png`；浅色/深色任务栏均可直接使用，不再单独维护单色标识。
- **实时 CPU 状态**：托盘图标始终保留 W-Pulse 主体；负载 ≥50% / ≥80% 时活性点变为琥珀/红色，CPU 百分比在悬停提示与摘要中展示。
- **徽章**：README 顶部使用 `wintask-badge.svg`（flat-square 20 px 高，内嵌 `wintask-badge-icon.svg`，右侧显示当前版本号，点击跳转 GitHub 仓库）；`wintask-badge-icon.svg` 为同一 W-Pulse 比例的紧凑图标（去掉外圈透明留白，适配 14–16 px 徽章槽位），仅用于徽章/标签嵌入，不替代应用图标。版本发布时同步更新 SVG 中的版本号，`release.yml` 会校验其与发布版本一致。
- **最小尺寸**：不要低于 16 px；直接按比例缩放，不要裁切透明边距（徽章图标按自身 16×16 画布使用）。
- **不要**：拉伸、旋转、改变 W 比例、更改渐变方向，或用手绘单色 W 替换完整图标。

## 重新生成

需要 Python 3 + Pillow，以及本机 Chrome/Edge（用于把 SVG 光栅化为透明 PNG）：

```powershell
python assets/branding/generate_icons.py
```

脚本会重写 `wintask-icon-1024.png`、`wintask-icon-256.png`、`wintask-icon-128.png`、`wintask.ico`、`wintask-tray-32.png` 与 `wintask-icon-preview.png`（无头浏览器渲染超时 60 秒）；修改主稿 SVG 后重新运行即可。可通过环境变量 `WT_CHROME` 指定浏览器路径。

> 脚本未覆盖的已跟踪派生资产（512/64/48/32/24/20/16 PNG、浅/深色托盘变体与徽章 SVG）当前按冻结资产维护，不是该脚本的直接输出；更新主稿时需按本清单人工或另行重建，避免把脚本输出范围误当成全部资产。
