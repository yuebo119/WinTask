# WinTask 品牌图标（W-Pulse）

WinTask 的原创应用图标：**Windows 11 风格扁平圆角方形蓝色底 + 纯白 W 波形 + 右上角扁平活性点**。  
设计目标是现代、扁平、克制，在小尺寸（16 px 托盘）与商店大图（1024 px）都保持辨识度，并与 WinTask 的“实时性能监测 / 任务管理”语义一致；去除高光、斜纹、内描边、投影与多色渐变等立体装饰。

> 原创资产：不包含任何第三方产品的图标、商标或素材；随 WinTask 项目以 MIT 许可发布（© 2026 WinTask contributors）。

## 设计说明

| 元素 | 说明 |
|---|---|
| 轮廓 | 圆角方形（rx≈22%），圆角外透明，适配 Windows 11 图标网格与商店规范 |
| 背景 | 扁平双色蓝垂直渐变：Azure `#3B8EF5` → Cobalt `#2563EB`；无高光、斜纹、内描边或外部阴影 |
| 主标记 | 纯白 `#FFFFFF` 连续 **W** 波形，等宽圆头描边（92/1024），同时表达 “WinTask” 与性能脉冲 |
| 活性点 | 右上角扁平翡翠绿 `#34D399` 圆点，表达“实时 / 在线采样”；无高光/外圈，不依赖颜色也能通过位置识别 |
| 深度 | 仅保留圆角方形与轻微同色系蓝色渐变，整体扁平，贴近 Windows 11 原生图标风格 |
| 小尺寸 | 由 1024 主稿 LANCZOS 降采样；16–24 px 仍保留 W 轮廓，活性点缩小为提示点 |

## 文件清单

```text
assets/branding/
├── wintask-icon.svg            # 主稿（1024 viewBox，透明圆角外）
├── wintask.ico                 # Windows 多尺寸 ICO（16,20,24,32,40,48,64,128,256）
├── wintask-icon-256.png        # 嵌入 exe：窗口/关于页
├── wintask-icon-128.png        # 嵌入 UI：品牌图
├── svg/
│   ├── wintask-tray-light.svg  # 托盘单色标记：白色（用于深色任务栏）
│   └── wintask-tray-dark.svg   # 托盘单色标记：深色（用于浅色任务栏）
├── wintask-tray-light-32.png   # 嵌入托盘图标
├── wintask-tray-dark-32.png
└── generate_icons.py           # 可复现生成脚本（Pillow + 本地 Chrome/Edge）
```

> 其余尺寸 PNG（图标 16/20/24/32/48/64/512/1024、托盘 16/20/24/48）与 `wintask-icon-preview.png` 为按需生成产物，已由 `.gitignore` 排除；运行脚本可在本地重建，仓库只保留构建、打包与文档必需的资源。

## 使用规范

- **应用/安装器/快捷方式**：优先使用 `wintask.ico`（Win32 资源、NSIS、快捷方式）；商店与关于页使用 `wintask-icon-256.png` 或 SVG。
- **标题栏/关于页**：22–44 px 使用 SVG 或 `-32`/`-48` PNG，保留圆角透明边距。
- **托盘**：使用单色标记，跟随任务栏主题切换 `wintask-tray-light`（深色任务栏）与 `wintask-tray-dark`（浅色任务栏）；16–48 px 按 DPI 选择。
- **最小尺寸**：16 px 仅使用单色 W 或完整图标均可；不要低于 16 px。
- **留白**：图标外已含约 6% 透明边距（64/1024），不要再次裁切或加描边。
- **不要**：拉伸、旋转、改变 W 比例、更改渐变方向、把活性点换成红色（红色仅用于严重告警语义）、在图标上叠加文字。

## 重新生成

需要 Python 3 + Pillow，以及本机 Chrome/Edge（用于把 SVG 光栅化为透明 PNG）：

```powershell
python assets/branding/generate_icons.py
```

脚本会重写全部 PNG、ICO 与预览图；修改主稿 SVG 后重新运行即可。可通过环境变量 `WT_CHROME` 指定浏览器路径。
