#!/usr/bin/env python3
"""Contact sheet Art/Generated/compare.png: one row per asset, columns = concept | <provider previews...>.

Usage: compare_sheet.py [--providers trellis,meshy,tripo] [ids...]
Columns are the providers given (default: every provider folder in Art/Generated with previews); rows are the
ids given (default: every id in prompts.tsv that has at least one preview).
"""
import argparse
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from asset_specs import ROOT, all_ids  # noqa: E402

GEN = os.path.join(ROOT, "Art", "Generated")
CELL_W, CELL_H, LABEL_W, HEAD_H = 360, 280, 170, 36
BG, CELL_BG, INK = (40, 40, 44), (214, 214, 218), (240, 240, 240)


def font(size):
    for p in ("/System/Library/Fonts/Supplemental/Arial.ttf", "/System/Library/Fonts/Helvetica.ttc",
              "/Library/Fonts/Arial.ttf"):
        if os.path.exists(p):
            try:
                return ImageFont.truetype(p, size)
            except OSError:
                pass
    return ImageFont.load_default()


def fit(im, w, h):
    im = im.convert("RGBA")
    s = min(w / im.width, h / im.height)
    im = im.resize((max(1, int(im.width * s)), max(1, int(im.height * s))), Image.LANCZOS)
    cell = Image.new("RGBA", (w, h), CELL_BG + (255,))
    cell.alpha_composite(im, ((w - im.width) // 2, (h - im.height) // 2))
    return cell


def crop_preview(path):
    """Previews have a flat grey background: crop to the object so small models stay readable."""
    im = Image.open(path).convert("RGB")
    bg = im.getpixel((2, 2))
    diff = Image.eval(im.convert("L"), lambda v: 0)  # placeholder same size
    px = im.load()
    w, h = im.size
    xs, ys = [], []
    step = 4
    for y in range(0, h, step):
        for x in range(0, w, step):
            p = px[x, y]
            if abs(p[0] - bg[0]) + abs(p[1] - bg[1]) + abs(p[2] - bg[2]) > 24:
                xs.append(x)
                ys.append(y)
    del diff
    if not xs:
        return im
    pad = 16
    return im.crop((max(0, min(xs) - pad), max(0, min(ys) - pad), min(w, max(xs) + pad), min(h, max(ys) + pad)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("ids", nargs="*")
    ap.add_argument("--providers", default="")
    ap.add_argument("--out", default=os.path.join(GEN, "compare.png"))
    a = ap.parse_args()
    if a.providers:
        provs = [p for p in a.providers.split(",") if p]
    else:
        provs = [p for p in ("trellis", "meshy", "tripo") if os.path.isdir(os.path.join(GEN, p, "previews"))]
    ids = a.ids or [i for i in all_ids()
                    if any(os.path.exists(os.path.join(GEN, p, "previews", f"{i}.png")) for p in provs)]
    if not ids:
        sys.exit("no previews found (run blender_cleanup.py first)")
    cols = ["concept"] + provs
    W, H = LABEL_W + CELL_W * len(cols), HEAD_H + CELL_H * len(ids)
    sheet = Image.new("RGBA", (W, H), BG + (255,))
    d = ImageDraw.Draw(sheet)
    f, fs = font(20), font(13)
    for c, name in enumerate(cols):
        d.text((LABEL_W + c * CELL_W + 10, 8), name, fill=INK, font=f)
    for r, aid in enumerate(ids):
        y = HEAD_H + r * CELL_H
        d.text((10, y + 10), aid, fill=INK, font=f)
        for c, name in enumerate(cols):
            x = LABEL_W + c * CELL_W
            if name == "concept":
                p = os.path.join(ROOT, "Art", "Concepts", "Views", aid, "concept.png")
                im = Image.open(p) if os.path.exists(p) else None
            else:
                p = os.path.join(GEN, name, "previews", f"{aid}.png")
                im = crop_preview(p) if os.path.exists(p) else None
            cell = fit(im, CELL_W - 6, CELL_H - 6) if im else Image.new("RGBA", (CELL_W - 6, CELL_H - 6), (70, 70, 74, 255))
            sheet.alpha_composite(cell, (x + 3, y + 3))
            if name != "concept":
                rp = os.path.join(GEN, name, "fbx", f"{aid}.report.json")
                if os.path.exists(rp):
                    with open(rp, encoding="utf-8") as fh:
                        rep = json.load(fh)
                    sz = "x".join(f"{v:.2f}" for v in rep.get("size_m", []))
                    txt = f"{rep.get('tris_out', '?')} tris  {sz} m  yaw {rep.get('yaw')} ({rep.get('yaw_source')})"
                    d.rectangle((x + 3, y + CELL_H - 24, x + CELL_W - 3, y + CELL_H - 3), fill=(0, 0, 0, 150))
                    d.text((x + 8, y + CELL_H - 21), txt, fill=INK, font=fs)
            elif im is None:
                d.text((x + 10, y + CELL_H // 2), "missing", fill=INK, font=fs)
    sheet.convert("RGB").save(a.out, optimize=True)
    print("->", os.path.relpath(a.out, ROOT), f"({len(ids)} rows, columns: {', '.join(cols)})")


if __name__ == "__main__":
    main()
