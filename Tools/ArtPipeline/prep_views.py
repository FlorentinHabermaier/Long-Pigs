#!/usr/bin/env python3
"""Cuts the Codex concept sheets into single, background-free view images for image -> 3D.

  Art/Concepts/Sheets/<Id>_Views.png  (3 x 2: FRONT RIGHT BACK / LEFT TOP BOTTOM)
      -> Art/Concepts/Views/<Id>/{front,right,back,left,top,bottom}.png
  Art/Concepts/<Id>.png (single isometric concept)
      -> Art/Concepts/Views/<Id>/concept.png
  Art/Concepts/Sheets/Conveyor_Variants.png (one row: straight, curve left, curve right)
      -> Art/Concepts/Views/ConveyorStraight|ConveyorCurveLeft|ConveyorCurveRight/concept.png
         (rows with source "variant:Conveyor:<n>" in prompts.tsv)

Every output: trimmed to the object, grey background removed (flood fill from the cell border, so grey parts
inside the object stay), centred on a transparent 1024 x 1024 square.

Usage: prep_views.py [ids...]      (default: every id in prompts.tsv)
Needs: python3, Pillow, numpy.
"""
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from asset_specs import ROOT, VIEW_NAMES, read_prompts  # noqa: E402

CONCEPTS = os.path.join(ROOT, "Art", "Concepts")
SHEETS = os.path.join(CONCEPTS, "Sheets")
VIEWS = os.path.join(CONCEPTS, "Views")
OUT_SIZE = 1024
MARGIN = 0.06        # empty border around the object in the square output (share of OUT_SIZE)
BG_TOL = 26.0        # RGB distance to the background colour still counted as background
MIN_LINE = 3         # a row/column needs this many object pixels to count when trimming (kills specks)


def load_rgb(path):
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.float32)


def border_median(rgb, width=6):
    b = np.concatenate([rgb[:width].reshape(-1, 3), rgb[-width:].reshape(-1, 3),
                        rgb[:, :width].reshape(-1, 3), rgb[:, -width:].reshape(-1, 3)])
    return np.median(b, axis=0)


def colour_dist(rgb, colour):
    return np.sqrt(((rgb - colour) ** 2).sum(axis=2))


def find_cuts(profile, n):
    """n-1 cut positions splitting a 1D coverage profile into n parts: the emptiest spot near each k/n."""
    length = len(profile)
    win = max(4, length // 8)
    cuts = []
    for k in range(1, n):
        c = int(round(length * k / n))
        lo, hi = max(1, c - win), min(length - 1, c + win)
        seg = profile[lo:hi]
        m = seg.min()
        idx = np.flatnonzero(seg <= m + max(1, 0.02 * seg.max()))
        # middle of the run of minima closest to the nominal cut
        best = idx[np.argmin(np.abs(idx + lo - c))]
        run_lo = run_hi = best
        while run_lo - 1 in idx:
            run_lo -= 1
        while run_hi + 1 in idx:
            run_hi += 1
        cuts.append(lo + (run_lo + run_hi) // 2)
    return [0] + cuts + [length]


def flood_background(bgmask):
    """Background = bg-coloured pixels connected to the image border (4-connected), via iterative dilation."""
    reach = np.zeros_like(bgmask)
    reach[0, :] = bgmask[0, :]
    reach[-1, :] = bgmask[-1, :]
    reach[:, 0] = bgmask[:, 0]
    reach[:, -1] = bgmask[:, -1]
    while True:
        grow = reach.copy()
        grow[1:, :] |= reach[:-1, :]
        grow[:-1, :] |= reach[1:, :]
        grow[:, 1:] |= reach[:, :-1]
        grow[:, :-1] |= reach[:, 1:]
        grow &= bgmask
        if np.array_equal(grow, reach):
            return reach
        reach = grow


def drop_specks(fg, block=6, keep_share=0.02):
    """Removes small separate blobs (stray paint specks, bits of a neighbouring cell): labels the mask on a coarse
    grid (block x block pixels, 8-connected) and drops blobs with less than keep_share of the object area."""
    h, w = fg.shape
    gh, gw = (h + block - 1) // block, (w + block - 1) // block
    pad = np.zeros((gh * block, gw * block), bool)
    pad[:h, :w] = fg
    blocks = pad.reshape(gh, block, gw, block)
    count = blocks.sum(axis=(1, 3))
    occ = count > 0
    labels = np.zeros((gh, gw), np.int32)
    areas = [0]
    for sy, sx in zip(*np.nonzero(occ)):
        if labels[sy, sx]:
            continue
        lab = len(areas)
        labels[sy, sx] = lab
        stack, area = [(sy, sx)], 0
        while stack:
            y, x = stack.pop()
            area += count[y, x]
            for dy in (-1, 0, 1):
                for dx in (-1, 0, 1):
                    ny, nx = y + dy, x + dx
                    if 0 <= ny < gh and 0 <= nx < gw and occ[ny, nx] and not labels[ny, nx]:
                        labels[ny, nx] = lab
                        stack.append((ny, nx))
        areas.append(area)
    total = sum(areas)
    if total == 0:
        return fg
    keep = np.array([a >= keep_share * total for a in areas])
    keep[0] = False
    keep_blocks = keep[labels]
    full = np.repeat(np.repeat(keep_blocks, block, axis=0), block, axis=1)[:h, :w]
    return fg & full


def cut_object(rgb):
    """RGBA uint8 array of the object in rgb (background removed, trimmed) or None if the cell is empty."""
    bg = border_median(rgb)
    dist = colour_dist(rgb, bg)
    background = flood_background(dist < BG_TOL)
    fg = drop_specks(~background)
    rows = np.flatnonzero(fg.sum(axis=1) >= MIN_LINE)
    cols = np.flatnonzero(fg.sum(axis=0) >= MIN_LINE)
    if len(rows) == 0 or len(cols) == 0:
        return None
    y0, y1, x0, x1 = rows[0], rows[-1] + 1, cols[0], cols[-1] + 1
    alpha = np.where(fg, 255.0, 0.0)
    # soft 1-px edge: object pixels touching background get alpha from their distance to the bg colour
    edge = fg.copy()
    inner = fg.copy()
    inner[1:, :] &= fg[:-1, :]
    inner[:-1, :] &= fg[1:, :]
    inner[:, 1:] &= fg[:, :-1]
    inner[:, :-1] &= fg[:, 1:]
    edge &= ~inner
    alpha[edge] = np.clip((dist[edge] - BG_TOL * 0.5) / (BG_TOL * 1.5), 0.35, 1.0) * 255.0
    rgba = np.dstack([rgb, alpha])[y0:y1, x0:x1]
    return rgba.round().astype(np.uint8)


def to_square(rgba):
    im = Image.fromarray(rgba, "RGBA")
    inner = int(OUT_SIZE * (1 - 2 * MARGIN))
    s = inner / max(im.width, im.height)
    im = im.resize((max(1, round(im.width * s)), max(1, round(im.height * s))), Image.LANCZOS)
    out = Image.new("RGBA", (OUT_SIZE, OUT_SIZE), (0, 0, 0, 0))
    out.paste(im, ((OUT_SIZE - im.width) // 2, (OUT_SIZE - im.height) // 2), im)
    return out


def coverage(rgb):
    return colour_dist(rgb, border_median(rgb)) >= BG_TOL


def split_grid(rgb, cols, rows):
    fg = coverage(rgb)
    xs = find_cuts(fg.sum(axis=0).astype(float), cols)
    ys = find_cuts(fg.sum(axis=1).astype(float), rows)
    return [[(ys[r], ys[r + 1], xs[c], xs[c + 1]) for c in range(cols)] for r in range(rows)]


def save(img, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img.save(path, optimize=True)
    print("  ->", os.path.relpath(path, ROOT))


def process_single(src, dst):
    rgba = cut_object(load_rgb(src))
    if rgba is None:
        print("  !! empty image", src)
        return False
    save(to_square(rgba), dst)
    return True


def process_sheet(asset_id):
    path = os.path.join(SHEETS, f"{asset_id}_Views.png")
    if not os.path.exists(path):
        print(f"  (no sheet {os.path.relpath(path, ROOT)})")
        return
    rgb = load_rgb(path)
    grid = split_grid(rgb, 3, 2)
    names = iter(VIEW_NAMES)  # front right back / left top bottom
    for r in range(2):
        for c in range(3):
            y0, y1, x0, x1 = grid[r][c]
            name = next(names)
            rgba = cut_object(rgb[y0:y1, x0:x1])
            if rgba is None:
                print(f"  !! {asset_id}: empty cell {name}")
                continue
            save(to_square(rgba), os.path.join(VIEWS, asset_id, f"{name}.png"))


def process_variant(asset_id, source):
    _, sheet_id, idx = source.split(":")
    path = os.path.join(SHEETS, f"{sheet_id}_Variants.png")
    if not os.path.exists(path):
        print(f"  !! missing {os.path.relpath(path, ROOT)}")
        return
    rgb = load_rgb(path)
    fg = coverage(rgb)
    # pieces are in ONE row: count the separated column runs to know how many there are
    colprof = fg.sum(axis=0) >= MIN_LINE
    runs, inside = [], False
    for x, v in enumerate(colprof):
        if v and not inside:
            runs.append([x, x])
            inside = True
        elif v:
            runs[-1][1] = x
        else:
            inside = False
    # merge runs separated by tiny gaps (< 2 % of the width)
    merged = []
    for r in runs:
        if merged and r[0] - merged[-1][1] < rgb.shape[1] * 0.02:
            merged[-1][1] = r[1]
        else:
            merged.append(r)
    merged = [r for r in merged if r[1] - r[0] > rgb.shape[1] * 0.04]
    i = int(idx) - 1
    if i >= len(merged):
        print(f"  !! {asset_id}: variant {idx} not found ({len(merged)} pieces in sheet)")
        return
    x0 = 0 if i == 0 else (merged[i - 1][1] + merged[i][0]) // 2
    x1 = rgb.shape[1] if i == len(merged) - 1 else (merged[i][1] + merged[i + 1][0]) // 2
    rgba = cut_object(rgb[:, x0:x1])
    if rgba is None:
        print(f"  !! {asset_id}: empty variant cell")
        return
    img = to_square(rgba)
    save(img, os.path.join(VIEWS, asset_id, "concept.png"))


def main(argv):
    rows = read_prompts()
    want = set(argv) if argv else None
    for row in rows:
        aid = row["id"]
        if want and aid not in want:
            continue
        print(aid)
        if row["source"].startswith("variant:"):
            process_variant(aid, row["source"])
            continue
        concept = os.path.join(CONCEPTS, row["file"] or f"{aid}.png")
        if os.path.exists(concept):
            process_single(concept, os.path.join(VIEWS, aid, "concept.png"))
        else:
            print(f"  (no concept {os.path.relpath(concept, ROOT)})")
        process_sheet(aid)


if __name__ == "__main__":
    main(sys.argv[1:])
