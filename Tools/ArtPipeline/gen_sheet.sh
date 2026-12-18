#!/bin/bash
# Multi-view sheets with Codex, based on the approved concept image (Art/Concepts/<Id>.png).
# Usage: gen_sheet.sh <Id>            -> Art/Concepts/Sheets/<Id>_Views.png   (front, right, back / left, top, bottom)
#        gen_sheet.sh Conveyor variants -> Art/Concepts/Sheets/Conveyor_Variants.png
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
SRC="$(awk -F'\t' -v id="$1" '$1==id{print $4}' "$ROOT/Tools/ArtPipeline/prompts.tsv")"
case "$SRC" in variant:*) echo "$1 is cut from a variant sheet by prep_views.py ($SRC), nothing to generate"; exit 0;; esac
ID="$1"; MODE="${2:-views}"
SUBJECT="$(awk -F'\t' -v id="$ID" '$1==id{print $2}' "$ROOT/Tools/ArtPipeline/prompts.tsv")"
[ -n "$SUBJECT" ] || { echo "unknown asset $ID" >&2; exit 1; }
OUTDIR="$ROOT/Art/Concepts/Sheets"; mkdir -p "$OUTDIR"; cd "$OUTDIR"
STYLE="Art style: identical to the attached concept image (same object, same colours, same hand-painted warm cartoon look, same materials and details). Plain flat light-grey background, no ground plane, no cast shadows, no text, no labels, no numbers, no UI."
if [ "$MODE" = "variants" ]; then
  OUT="${ID}_Variants.png"
  TASK="A tile-set sheet of conveyor belt pieces, all built exactly like the attached conveyor tile (same rails, belt, rollers, chevron arrow), every piece exactly one square tile, all seen from the SAME isometric 3/4 view from above, arranged side by side in one row with even spacing, chevron arrows always showing the running direction:
(1) straight piece, (2) 90-degree curve turning LEFT, (3) 90-degree curve turning RIGHT."
else
  OUT="${ID}_Views.png"
  TASK="An orthographic turnaround / reference sheet of this single game asset: $SUBJECT.
Show the SAME object six times in a clean 3 x 2 grid, equal scale, centred in each cell, orthographic (no perspective), even spacing:
top row: FRONT view, RIGHT side view, BACK view; bottom row: LEFT side view, TOP view (straight down), BOTTOM view (straight up from below).
Keep every detail consistent between the views (it will be used to build a 3D model)."
fi
cat <<P | codex exec --skip-git-repo-check -s workspace-write -i "$ROOT/Art/Concepts/$ID.png" - > "$OUTDIR/.$OUT.log" 2>&1
Generate ONE image with your image generation tool (do not write code to draw it), landscape 3:2.
$TASK
$STYLE
Save the final PNG as $OUT in the current directory (overwrite) and reply with the path.
P
test -s "$OUTDIR/$OUT" && echo "ok $OUT"
