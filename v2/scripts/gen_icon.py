#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""Generate high-resolution KillChrome v2 Windows .ico matching the KillChrome tray badge."""

from __future__ import annotations

import os
from pathlib import Path
import sys

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

from PIL import Image, ImageDraw, ImageFont


def _find_segoe_bold() -> Path | None:
    win_root = Path(os.environ.get("SystemRoot", r"C:\Windows"))
    for name in ("segoeuib.ttf", "SegoeUIBold.ttf", "arialbd.ttf"):
        candidate = win_root / "Fonts" / name
        if candidate.exists():
            return candidate
    return None


def render_badge_rgba(size: int = 1024) -> Image.Image:
    """
    Reproduce TrayApp.CreateTrayIcon geometry cleanly at high resolution:
    - Slate circular background (#1E293B)
    - Emerald outer ring (#10B981)
    - Centered bold white 'K'
    - Emerald bottom-right status dot (#10B981)
    """
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    slate = (30, 41, 59, 255)
    emerald = (16, 185, 129, 255)
    white = (255, 255, 255, 255)

    # Match the 32x32 tray layout proportions scaled cleanly to `size`
    scale = size / 32.0
    bg_box = (1 * scale, 1 * scale, 31 * scale, 31 * scale)
    draw.ellipse(bg_box, fill=slate)

    ring_width = max(2, int(round(2.5 * scale)))
    ring_box = (2 * scale, 2 * scale, 30 * scale, 30 * scale)
    draw.ellipse(ring_box, outline=emerald, width=ring_width)

    font_path = _find_segoe_bold()
    font_px = int(round(16.5 * scale))
    if font_path is not None:
        font = ImageFont.truetype(str(font_path), font_px)
    else:
        font = ImageFont.load_default()

    cx = 16.0 * scale
    cy = 15.6 * scale
    bbox = draw.textbbox((0, 0), "K", font=font)
    tw = bbox[2] - bbox[0]
    th = bbox[3] - bbox[1]
    tx = cx - tw / 2.0 - bbox[0]
    ty = cy - th / 2.0 - bbox[1]
    draw.text((tx, ty), "K", font=font, fill=white)

    dot_box = (21.5 * scale, 21.5 * scale, 30.0 * scale, 30.0 * scale)
    draw.ellipse(dot_box, fill=emerald)
    return img


def generate_icon(output_ico: Path, output_preview: Path | None = None) -> dict:
    engine_dir = Path.home() / ".gemini" / "config" / "skills" / "icon_shortcut_master" / "scripts"
    badge = render_badge_rgba(1024)

    if engine_dir.is_dir():
        sys.path.insert(0, str(engine_dir))
        from engine.converter import convert_image_to_ico

        res = convert_image_to_ico(
            badge,
            str(output_ico),
            str(output_preview) if output_preview else None,
            auto_crop_bbox=True,
            padding_ratio=0.0,
        )
        return res

    sizes = [(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)]
    base_256 = badge.resize((256, 256), Image.Resampling.LANCZOS)
    output_ico.parent.mkdir(parents=True, exist_ok=True)
    base_256.save(str(output_ico), format="ICO", sizes=sizes)
    if output_preview:
        output_preview.parent.mkdir(parents=True, exist_ok=True)
        base_256.save(str(output_preview), format="PNG")
    return {
        "ico_path": str(output_ico.resolve()),
        "preview_path": str(output_preview.resolve()) if output_preview else None,
        "sizes": sizes,
    }


def main() -> int:
    v2_root = Path(__file__).resolve().parent.parent
    ico_path = v2_root / "assets" / "KillChrome_v2.ico"
    preview_path = v2_root / "assets" / "KillChrome_v2_preview.png"
    res = generate_icon(ico_path, preview_path)
    print(f"[OK] Generated ICO: {res['ico_path']} (sizes: {len(res['sizes'])})")
    if res.get("preview_path"):
        print(f"[OK] Preview PNG  : {res['preview_path']}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

