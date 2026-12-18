#!/bin/bash
# Generates one concept image with Codex (OpenAI image generation) in the Long Pigs UI style.
# Usage: gen_concept.sh <Id>   (reads Tools/ArtPipeline/prompts.tsv, writes Art/Concepts/<Id>.png)
# Needs: codex CLI logged in (codex login). Reference: the UI design screen + the current Blender preview.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
SRC="$(awk -F'\t' -v id="$1" '$1==id{print $4}' "$ROOT/Tools/ArtPipeline/prompts.tsv")"
case "$SRC" in variant:*) echo "$1 is cut from a variant sheet by prep_views.py ($SRC), nothing to generate"; exit 0;; esac
ID="$1"
LINE="$(awk -F'\t' -v id="$ID" '$1==id' "$ROOT/Tools/ArtPipeline/prompts.tsv")"
[ -n "$LINE" ] || { echo "unknown asset $ID" >&2; exit 1; }
SUBJECT="$(echo "$LINE" | cut -f2)"; OUT="$(echo "$LINE" | cut -f3)"
mkdir -p "$ROOT/Art/Concepts"
REF=( -i "$ROOT/Docs/UI/design/UI - Interaction.png" )
[ -f "$ROOT/Art/Previews/$ID.png" ] && REF+=( -i "$ROOT/Art/Previews/$ID.png" )
cd "$ROOT/Art/Concepts"
cat <<P | codex exec --skip-git-repo-check -s workspace-write "${REF[@]}" - > "$ROOT/Art/Concepts/.$ID.log" 2>&1
Generate ONE image with your image generation tool (do not write code to draw it).
Subject: game asset concept for a cartoon farm management game: $SUBJECT.
Composition: the asset alone, centred, isometric 3/4 view from above (about 35 degrees, camera looking from the front-left),
whole asset visible with margin, plain flat light-grey background, no ground plane, no cast shadow on the background, no text, no UI.
Art style: exactly match the hand-painted warm cartoon style of the first attached image (the game's UI): painted wood with visible grain,
chunky soft shapes, warm honey/orange wood, brick red, cream, soft painted lighting, subtle brush texture.
If a second image is attached, use it only as a reference for layout, proportions and props, not for style.
Save the final PNG as $OUT in the current directory (overwrite) and reply with the path.
P
test -s "$ROOT/Art/Concepts/$OUT" && echo "ok $OUT"
