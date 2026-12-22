#!/usr/bin/env python3
"""Generate WinTask icon PNG/ICO/preview assets from the master SVG.

Requires: Pillow, and a local Chrome/Edge for rasterizing SVG (headless).
Run: python assets/branding/generate_icons.py

Tracked outputs: wintask-icon-1024.png, wintask-icon-256.png, wintask-icon-128.png,
wintask.ico, wintask-tray-32.png and wintask-icon-preview.png.
The tray icon is the same W-Pulse artwork as the application icon (no separate mark).
"""
from __future__ import annotations

import os
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent
MASTER = ROOT / "wintask-icon.svg"

ICON_SIZES = [256, 128]
ICO_SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]

CHROME_CANDIDATES = [
    os.environ.get("WT_CHROME", ""),
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
]


def find_chrome() -> str:
    for c in CHROME_CANDIDATES:
        if c and Path(c).exists():
            return c
    raise SystemExit("Chrome/Edge not found; set WT_CHROME to a Chromium executable")


def render_svg(svg_path: Path, out_png: Path, size: int = 1024) -> None:
    chrome = find_chrome()
    svg = svg_path.read_text(encoding="utf-8")
    html = (
        '<!DOCTYPE html><html><head><meta charset="utf-8">'
        "<style>html,body{margin:0;padding:0;background:transparent;overflow:hidden}"
        f"svg{{display:block;width:{size}px;height:{size}px}}</style></head>"
        f"<body>{svg}</body></html>"
    )
    with tempfile.TemporaryDirectory(prefix="wt-icon-") as tmp:
        tmp_path = Path(tmp)
        html_path = tmp_path / "icon.html"
        html_path.write_text(html, encoding="utf-8")
        profile = tmp_path / "profile"
        cmd = [
            chrome, "--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run",
            "--no-default-browser-check", "--default-background-color=00000000",
            "--force-device-scale-factor=1", f"--window-size={size},{size}",
            f"--user-data-dir={profile}", "--virtual-time-budget=1200",
            f"--screenshot={out_png}", html_path.as_uri(),
        ]
        subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    im = Image.open(out_png).convert("RGBA")
    if im.size != (size, size):
        raise SystemExit(f"Unexpected raster size {im.size} for {svg_path.name}")


def resize(src: Image.Image, size: int) -> Image.Image:
    return src.resize((size, size), Image.Resampling.LANCZOS)


def font(name: str, size: int) -> ImageFont.FreeTypeFont:
    for f in [
        rf"C:\Windows\Fonts\{name}",
        r"C:\Windows\Fonts\segoeui.ttf",
        r"C:\Windows\Fonts\msyh.ttc",
    ]:
        if Path(f).exists():
            try:
                return ImageFont.truetype(f, size)
            except OSError:
                continue
    return ImageFont.load_default()


def build_preview(master: Image.Image) -> None:
    W, H = 1600, 1000
    img = Image.new("RGB", (W, H), "#F4F6FA")
    d = ImageDraw.Draw(img)
    d.rectangle([W // 2, 0, W, H], fill="#0B0C10")
    d.rectangle([0, 0, W // 2, 8], fill="#3B8EF5")
    d.rectangle([W // 2, 0, W, 8], fill="#2563EB")

    f_title = font("segoeuib.ttf", 42)
    f_cn = font("msyh.ttc", 17)
    f_cn_s = font("msyh.ttc", 13)
    f_cn_b = font("msyhbd.ttc", 15)
    f_mono = font("consola.ttf", 12)

    for x0, dark in [(0, False), (W // 2, True)]:
        fg = "#0F172A" if not dark else "#F8FAFC"
        muted = "#64748B" if not dark else "#94A3B8"
        border = "#E2E8F0" if not dark else "#262832"
        sub_bg = "#FFFFFF" if not dark else "#161821"

        d.text((x0 + 54, 46), "WinTask", font=f_title, fill=fg)
        d.text((x0 + 54, 102), "W-Pulse · Windows 11 扁平化应用图标", font=f_cn, fill=muted)
        d.text((x0 + 54, 132), "纯白 W 波形 + 扁平活性点 · 扁平蓝色圆角方形 · 应用与托盘统一标识", font=f_cn_s, fill=muted)

        hero = resize(master, 270)
        img.paste(hero, (x0 + 54, 196), hero)

        # right column
        px = x0 + 356
        d.text((px, 206), "核心色板", font=f_cn_b, fill=fg)
        swatches = [("#3B8EF5", "Azure"), ("#2563EB", "Cobalt"), ("#34D399", "Live"), ("#FFFFFF", "Ink")]
        for j, (hexv, name) in enumerate(swatches):
            sx = px + j * 78
            d.rounded_rectangle([sx, 236, sx + 56, 292], radius=14, fill=hexv, outline=border)
            d.text((sx, 300), name, font=f_mono, fill=muted)
            d.text((sx, 316), hexv, font=f_mono, fill=fg)

        # size ladder
        d.text((px, 372), "尺寸阶梯", font=f_cn_b, fill=fg)
        x = px
        for s, ty in [(128, 404), (64, 466), (48, 482)]:
            im = resize(master, s)
            img.paste(im, (x, ty), im)
            d.text((x, 538), f"{s}px", font=f_mono, fill=muted)
            x += s + 28
        x = px
        for s in [32, 24, 16]:
            im = resize(master, s)
            img.paste(im, (x, 584 + (32 - s) // 2), im)
            d.text((x, 620), f"{s}", font=f_mono, fill=muted)
            x += 64

        # tray icons: same W-Pulse artwork as the application icon
        d.text((px, 684), "托盘图标（与应用图标一致，16–48 px）", font=f_cn_b, fill=fg)
        tx = px
        for s in [48, 32, 24, 20, 16]:
            plate = "#1F2937" if not dark else "#F1F5F9"
            d.rounded_rectangle([tx, 720, tx + 62, 782], radius=12, fill=plate, outline=border)
            ti = resize(master, s)
            img.paste(ti, (tx + (62 - s) // 2, 720 + (62 - s) // 2), ti)
            d.text((tx + 20, 792), f"{s}", font=f_mono, fill=muted)
            tx += 70

        # usage note card
        d.rounded_rectangle([px, 836, x0 + 744, 902], radius=12, fill=sub_bg, outline=border)
        d.text((px + 16, 850), "SVG 主稿 · PNG 1024 / 256 / 128 · ICO 16–256 · 托盘 32", font=f_cn_s, fill=fg)
        d.text((px + 16, 872), "应用、安装器与托盘共用同一标识 · 可直接用于 Win32 资源", font=f_cn_s, fill=muted)

    d.rectangle([0, H - 72, W, H], fill="#0F1117")
    d.text((54, H - 46), "WinTask Icon System · W-Pulse Flat", font=font("segoeuib.ttf", 15), fill="#F8FAFC")
    d.text((W - 470, H - 44), "Master: wintask-icon.svg · generate_icons.py", font=f_mono, fill="#94A3B8")

    img.save(ROOT / "wintask-icon-preview.png")


def main() -> None:
    with tempfile.TemporaryDirectory(prefix="wt-icon-master-") as tmp:
        tmp_path = Path(tmp)
        master_png = tmp_path / "master.png"
        render_svg(MASTER, master_png, 1024)
        master = Image.open(master_png).convert("RGBA")
        master.save(ROOT / "wintask-icon-1024.png")

        for s in ICON_SIZES:
            resize(master, s).save(ROOT / f"wintask-icon-{s}.png")

        # multi-size ICO
        ico_base = resize(master, 256)
        ico_base.save(ROOT / "wintask.ico", format="ICO", sizes=[(s, s) for s in ICO_SIZES])
        print("ICO sizes:", sorted(Image.open(ROOT / "wintask.ico").info.get("sizes", [])))

        # tray icon uses the same W-Pulse artwork as the application icon
        resize(master, 32).save(ROOT / "wintask-tray-32.png")

        build_preview(master)
        print("Generated icon assets in", ROOT)


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as exc:
        sys.exit(f"Rasterization failed: {exc}")
