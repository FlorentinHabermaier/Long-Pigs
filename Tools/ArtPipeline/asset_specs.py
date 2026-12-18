"""Per-asset table for the image -> 3D pipeline (used by gen3d.py, blender_cleanup.py, compare_sheet.py).

Sizes come from Docs/3D-Assets.md and GameBootstrap footprints; 1 cell = BuildingSystem.CellSize = 1 m.
  fit = "footprint": scale uniformly so X/Y fit w*fill x d*fill cells (height follows, h is only a sanity check)
  fit = "height":    scale uniformly so the height is h (characters)
  fit = "width":     scale uniformly so the longest horizontal side is w (prop line-ups)
views = "multi" (sheet views if present, else concept) or "concept" (always the single concept image)
budget = target triangle count (Meshy target_polycount, Tripo face_limit, Blender decimate).
"""
import csv
import os

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
CELL_SIZE = 1.0  # Assets/00_Scripts/BuildingSystem.cs: public const float CellSize = 1f;

SPECS = {
    "Pen":                dict(fit="footprint", w=3, d=3, h=0.7,  budget=8000, fill=0.97),
    "Harvestry":          dict(fit="footprint", w=2, d=2, h=1.8,  budget=8000, fill=0.97),
    "Butchery":           dict(fit="footprint", w=3, d=2, h=1.9,  budget=8000, fill=0.97),
    "FeedStore":          dict(fit="footprint", w=2, d=2, h=1.5,  budget=8000, fill=0.97),
    "Dispatchery":        dict(fit="footprint", w=2, d=2, h=1.3,  budget=8000, fill=0.97),
    "Conveyor":           dict(fit="footprint", w=1, d=1, h=0.12, budget=2000, fill=1.0),
    "ConveyorStraight":   dict(fit="footprint", w=1, d=1, h=0.12, budget=2000, fill=1.0),
    "ConveyorCurveLeft":  dict(fit="footprint", w=1, d=1, h=0.12, budget=2000, fill=1.0),
    "ConveyorCurveRight": dict(fit="footprint", w=1, d=1, h=0.12, budget=2000, fill=1.0),
    "LongPig":            dict(fit="height", h=1.0, budget=3000),
    # Props: the sheet views are a thin line-up, so only the isometric concept is sent (views="concept").
    "Props":              dict(fit="width", w=3.0, budget=8000, views="concept"),
}
DEFAULT_SPEC = dict(fit="footprint", w=1, d=1, h=1.0, budget=8000, fill=0.97, views="multi")

# Sheet views used for 3D (BOTTOM is cut too but not sent to the providers).
VIEW_NAMES = ["front", "right", "back", "left", "top", "bottom"]


def spec(asset_id):
    s = dict(DEFAULT_SPEC)
    s.update(SPECS.get(asset_id, {}))
    return s


def read_prompts():
    """Rows of prompts.tsv as dicts: id, subject, file, source ('' or 'variant:<SheetId>:<index>')."""
    rows = []
    with open(os.path.join(HERE, "prompts.tsv"), newline="", encoding="utf-8") as f:
        for r in csv.reader(f, delimiter="\t"):
            if not r or not r[0].strip() or r[0].startswith("#"):
                continue
            r += [""] * (4 - len(r))
            rows.append(dict(id=r[0].strip(), subject=r[1], file=r[2], source=r[3].strip()))
    return rows


def all_ids():
    return [r["id"] for r in read_prompts()]
