#!/bin/sh
# Compare the engine with MixMeister .mxm files: each audio file with its .mxm beside it (same name).
# Usage: sh tools/validar.sh folder [folder...]   (needs a compiled build/mmn)
set -e
D="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${OUT:-validacion.tsv}"
: > "$OUT"
for dir in "$@"; do
  for a in "$dir"/*.mp3 "$dir"/*.wav; do
    [ -f "$a" ] || continue
    m="${a%.*}.mxm"
    [ -f "$m" ] && "$D/build/mmn" tsv "$a" "$m" >> "$OUT" || true
  done
done
python3 "$D/tools/resumen.py" "$OUT"
