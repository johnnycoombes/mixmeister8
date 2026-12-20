#!/bin/sh
# MixMeister 8 regression tests (on the Mac, from the repository folder):
#   sh tests/regresion.sh
# End-to-end checks of what was measured by hand: formats, bit-identical quality, sync,
# parallel export, normalization, playback, recording, effects, and recovery.
# Variables (optional): LISTAS (folder with .mmp), MIX (large playlist), CORTA (short playlist), AUDIO (mp3).
cd "$(dirname "$0")/.."
A='./build/MixMeister 8.app/Contents/MacOS/MixMeister 8'
T="$(pwd)/tests"
W="$HOME/Documents/WORKS/SWAT DJ's"
LISTAS="${LISTAS:-$W}"
MIX="${MIX:-$W/CD/310/Spinning310.mmp}"
CORTA="${CORTA:-$W/_mm8exp/base.mmp}"
AUDIO="${AUDIO:-$W/CD/310/Avicii - GoodBye (Best Melodies Tribute).mp3}"
TRAMO="${TRAMO:-$W/_mm8exp/exp-tramo.mmp}"   # saved by MixMeister 7.8: AIR Flanger only on bars 20-40
TWEAK="${TWEAK:-$W/_mm8exp/tweak-original.mmdm}"  # Tweak “MM8 prueba tramo” saved by MixMeister 7.8 for that track
AIR1="${AIR1:-$W/_mm8exp/exp-air-phaser-def.mmp}"  # AIR Phaser with Rate 1.00 Hz (saved by MixMeister 7.8)
AIR2="${AIR2:-$W/_mm8exp/exp-air-phaser-rate.mmp}" # the same with Rate 3.39 Hz
R=/tmp/mm8-regresion-$$; mkdir -p $R
PY=/usr/bin/python3
pasa=0; falla=0
ok()  { echo "PASS   $1"; pasa=$((pasa+1)); }
mal() { echo "FAIL   $1"; falla=$((falla+1)); }
num() { [ -n "$1" ] && [ -n "$2" ] && awk -v a="$1" -v b="$2" 'BEGIN{exit !(a+0<=b+0)}'; }   # a <= b (empty = fail)

echo "MixMeister 8 — regression tests ($(date '+%d-%m-%Y %H:%M'))"

# 1. Built-in effects
n=$("$A" --fxtest 2>/dev/null | grep -c 'FXTEST ok')
[ "$n" -ge 15 ] && ok "built-in effects: $n of 15 load" || mal "built-in effects: only $n load"

# 2. .mmp format: every playlist, round-trip without changing a byte
rt=$("$A" --roundtrip "$LISTAS" 2>/dev/null | grep ROUNDTRIP)
echo "$rt" | awk '{exit !($2==$4 && $4>0)}' && ok ".mmp playlists: ${rt#ROUNDTRIP }" || mal ".mmp playlists: ${rt#ROUNDTRIP }"

# 3. Quality: a track at its own tempo comes out bit-identical (on the MixMeister timeline:
#    the MP3 is delayed by what the original counts extra — Info frame and encoder delay)
LEAD=$("$A" --mmoffset "$AUDIO" 2>/dev/null | grep MMOFFSET | awk '{print $2}')
"$A" --nulltest "$AUDIO" $R/null.wav > /dev/null 2>&1
afconvert -f WAVE -d LEI24 "$AUDIO" $R/ref.wav
set -- $($PY "$T/nulo.py" $R/null.wav $R/ref.wav ${LEAD:-0})
[ "$1" = "$2" ] && ok "bit-identical: $1 of $2 samples identical (MixMeister offset ${LEAD:-0} samples)" || mal "bit-identical: $1 of $2 samples identical"

# 4. Track sync with tempo changed (max 10 ms over 5 minutes)
for tempo in 117.6 120.016 125; do
  "$A" --serial --synctest "$AUDIO" $R/s.wav --synctempo $tempo > /dev/null 2>&1
  d=$($PY "$T/sincronia.py" $R/s.wav $tempo $R/ref.wav ${LEAD:-0})
  num "$d" 10 && ok "sync at $tempo BPM: max $d ms" || mal "sync at $tempo BPM: max $d ms"
done

# 5. Parallel export = serial render (short playlist)
"$A" "$CORTA" --exporttest $R/par.wav > /dev/null 2>&1
"$A" "$CORTA" --serial --exporttest $R/ser.wav > /dev/null 2>&1
d=$($PY "$T/desfase.py" $R/ser.wav $R/par.wav 2>/dev/null | sed -E 's/.*offset ([-+0-9.]+) ms/\1/' | tr -d '+' | awk '{x=$1<0?-$1:$1; if(x>m)m=x} END{print m+0}')
num "$d" 6 && ok "parallel = serial: max offset $d ms" || mal "parallel = serial: max offset $d ms"

# 6. Normalization (−14 and −9 LUFS, ±0.5 LU, true peak ≤ −1 dBTP; at −9 it must warn if it crushes)
for target in -14 -9; do
  ex=$("$A" "$CORTA" --exporttest $R/n$target.wav --wav24 --normalize $target 2>/dev/null | grep EXPORTTEST)
  set -- $("$A" --lufs $R/n$target.wav 2>/dev/null | grep LUFS)
  l=$2; tp=$4
  dif=$(awk -v a="$l" -v b="$target" 'BEGIN{d=a-b; print (d<0?-d:d)}')
  aviso=""; echo "$ex" | grep -q WARNING && aviso=" (with limiting warning)"
  if num "$tp" -0.9 && num "$dif" 0.5; then ok "normalization to $target LUFS: $l LUFS, peak $tp dBTP$aviso"
  else mal "normalization to $target LUFS: $l LUFS, peak $tp dBTP$aviso"; fi
done

# 7. Live playback and recording
out=$("$A" "$MIX" --playtest 200 --playsecs 4 --record $R/rec.wav 2>/dev/null)
echo "$out" | grep PLAYTEST | tail -1 | awk '{split($4,l,"=");exit !(l[2]>0.01)}' && ok "live playback: playing" || mal "live playback: silent"
secs=$(echo "$out" | grep RECORD | awk '{print $2}')
num 3.5 "${secs:-0}" && ok "session recording: $secs s" || mal "session recording: ${secs:-0} s"

# 8. Recovery after an abrupt quit
REC="$HOME/Library/Application Support/MixMeister 8/Recuperación.mmp"
"$A" "$MIX" --crashtest > /dev/null 2>&1
[ -f "$REC" ] && ok "recovery copy after abrupt quit" || mal "no recovery copy was left"
rm -f "$REC"; defaults delete es.mixmeister8.app "MM8 Recovery Source" 2>/dev/null

# 9. Speed: export the large playlist (< 40 s)
t0=$(date +%s); "$A" "$MIX" --exporttest $R/big.wav > /dev/null 2>&1; t=$(( $(date +%s) - t0 ))
[ "$t" -lt 40 ] && ok "large playlist export: $t s" || mal "large playlist export: $t s"

# 10. Suggestions: sorting the playlist by harmonic flow improves compatibility; Find Similar responds
of=$("$A" "$MIX" --orderflow 2>/dev/null | grep ORDERFLOW)
set -- $(echo "$of" | sed -E 's/.*tracks: ([0-9.]+) → ([0-9.]+);.*/\1 \2/')
awk -v a="$1" -v b="$2" 'BEGIN{exit !(b>a)}' && ok "sort by flow: compatibility $1 → $2" || mal "sort by flow: $of"
"$A" "$MIX" --similar 2 2>/dev/null | grep -q 'SIMILAR.*\]' && ok "Find Similar returns candidates" || mal "Find Similar returns no candidates"

# 11. Live CPU (at 31 minutes into the large playlist, 8 s average) below 60 % of one core
"$A" "$MIX" --playtest 1900 --playsecs 16 > /dev/null 2>&1 &
P=$!; sleep 6; c=0; for i in 1 2 3 4 5 6 7 8; do c=$(awk -v a="$c" -v b="$(ps -o %cpu= -p $P)" 'BEGIN{print a+b}'); sleep 1; done; wait $P
c=$(awk -v a="$c" 'BEGIN{printf "%.0f", a/8}')
num "$c" 60 && ok "live CPU: $c %" || mal "live CPU: $c %"

# 12. Effect on part of a track: the original playlist and a range created in MM8 only change there
$PY "$T/sinfx.py" "$TRAMO" $R/seco.mmp
"$A" $R/seco.mmp --exporttest $R/seco.wav > /dev/null 2>&1
"$A" "$TRAMO" --exporttest $R/orig.wav > /dev/null 2>&1
d=$($PY "$T/difftramo.py" $R/seco.wav $R/orig.wav)
echo "$d" | grep -q 'spans: 34-69$' && ok "effect on a range (original playlist): ${d#*spans: } s" || mal "effect on a range (original playlist): $d"
"$A" $R/seco.mmp --addfx 'MM8 Flanger - MixMeister 8' --fxtrack 0 --fxrange 34.3 68.6 --saveas $R/mm8.mmp > /dev/null 2>&1
"$A" $R/mm8.mmp --exporttest $R/mm8.wav > /dev/null 2>&1
d=$($PY "$T/difftramo.py" $R/seco.wav $R/mm8.wav)
m=$($PY "$T/mmpdump.py" $R/mm8.mmp | grep -c 'type 08000000.*FFF value')
echo "$d" | grep -q 'spans: 34-69$' && [ "$m" = 4 ] && ok "effect on a range (created in MM8): ${d#*spans: } s, $m markers" || mal "effect on a range (created in MM8): $d, $m markers"

# 13. Tweaks: the one MM8 generates is identical to MixMeister 7.8, and loading it leaves the track as it was
"$A" "$TRAMO" --tweakdump 1 $R/tw.mmdm > /dev/null 2>&1
cmp -s $R/tw.mmdm "$TWEAK" && ok "generated Tweak = MixMeister 7.8 ($(wc -c < "$TWEAK" | tr -d ' ') bytes)" || mal "generated Tweak differs from MixMeister 7.8"
"$A" $R/seco.mmp --tweakload 1 "MM8 prueba tramo" --exporttest $R/tw.wav > /dev/null 2>&1
d=$($PY "$T/difftramo.py" $R/orig.wav $R/tw.wav)
echo "$d" | grep -q 'none' && ok "loading the Tweak restores the effect on its range" || mal "loading the Tweak: $d"

# 14. AIR effects: their parameters (ACVS block) reach the equivalent effect: changing Rate changes the sound
"$A" "$AIR1" --exporttest $R/air1.wav > /dev/null 2>&1
"$A" "$AIR2" --exporttest $R/air2.wav > /dev/null 2>&1
d=$($PY "$T/difftramo.py" $R/air1.wav $R/air2.wav)
n=$(echo "$d" | sed -E 's/different seconds: ([0-9]+).*/\1/')
[ "${n:-0}" -gt 200 ] && ok "AIR effects: AIR Phaser Rate changes the sound ($n s different)" || mal "AIR effects: $d"

echo "---"
echo "$pasa passed, $falla failed"
rm -rf $R
[ "$falla" -eq 0 ]
