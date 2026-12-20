# Engine validation — status as of 29-10-2026

Everything below comes from running `build/mmn_tests`, `mmn`, and the scripts in `tools/` on
real data; nothing is estimated. Per-track results are in `../validacion/`.

## Platforms

| Where | Compiler | Tests | Warnings |
|---|---|---|---|
| Cloud, Linux x86_64 | gcc 13 and clang 18 | 21 cases, 97 checks | 0 |
| **macOS 26.6, Intel Mac Pro** | Apple clang (Xcode) | same | 0 |

## Tests with known truth

| Test | Criterion | Result |
|---|---|---|
| Complex / real FFT vs direct DFT | relative error < 2e-5 | pass |
| Resampling, WAV round trip | | pass |
| Tempo at 120, 128, 133.3 and 174 BPM | \|ΔBPM\| < 0.01 | pass |
| First-beat phase | ±2 ms | pass (−0.3 … +0.6 ms) |
| Human jitter, 22 050 / 48 000 Hz, noise with no pulse | | pass |
| First beat that sounds after silence | exact | pass |
| Key: 24 synthetic keys, Camelot, MIREX | ≥ 22/24 | pass |
| WSOLA at speed 1 | identical (< 1e-5) | pass |
| WSOLA: pitch at 0.92 / 1.05 / 1.12 | < 1 Hz on 440 | pass |
| WSOLA: requested tempo / ramp map with no drift | ±0.05 BPM / ±15 ms | pass |
| Transition 124 → 130 | each side at its tempo, hits aligned | pass |
| `.mmp` reader and audio lookup by name | | pass |

Known warning: on a synthetic groove with silence in front, the learned bar rule
can shift the bar by one beat (`WARN` in the test). On real music it is right 79% of the time.

## Against MixMeister — full library (4175 tracks with their `.mxm`, 29-10-2026)

The whole SWAT DJ's folder: each file (MP3, M4A, WAV) against the `.mxm` that
MixMeister 7.8 wrote. On the Mac Pro, 24 in parallel (`/tmp/mm8val.sh`, summary with
`tools/resumen2.py`). Each column is an engine version on the same 4175 tracks.

| | v5 (20-10) | v7 | v8 | **v9 (current)** |
|---|---|---|---|---|
| Same metric level | 96.8% | 96.8% | 98.0% | **98.0%** (4091) |
| Phase (< 0.1 beats) | 77.3% | 86.3% | 86.0% | **89.5%** |
| Bar (with phase correct) | 82.8% | 84.0% | 84.0% | **87.2%** |
| All three correct | 62% | 70.2% | 70.8% | **76.4%** |
| Time per track (4.4 min average, 24 at once) | 3.03 s | 2.12 s | 2.10 s | **2.11 s** |
| Whole library | 540 s | 384 s | 381 s | **382 s** |

What changed at each step:

- **v6-v7, MixMeister timeline.** The phase offset was mostly from the decoder:
  MixMeister advances the audio 375 samples relative to minimp3 and, depending on the MP3 header,
  adds or does not add the encoder delay (LAME/Xing/Info); on M4A it is 282 samples behind
  Core Audio; WAV unchanged. With that, median offset −0.23 ms (MP3), −0.85 ms (M4A),
  +0.18 ms (WAV); 70% of tracks within 10 ms of MixMeister. Also FFT, grid, and
  envelope with Accelerate (vDSP/vForce): 30% less time.
- **v8, MixMeister range.** On the 4175 tracks MixMeister never gives less than 82 BPM and only 7
  go above 162: it reads a 174 DnB as 87. The engine folds by octaves to [80, 166)
  (`TempoOptions::fold_min_bpm/fold_max_bpm`; `MMN_FOLD=0` in `mmn` for unfolded tempo).
- **v9, quarter-beat phase and refitted bar.** New rule (`quarter_score`): the four
  grids at P/4 compete (8 attack/decay features per band + kick) and it only switches if another wins
  by a 0.25 margin. Cross-validation 89.4% (without it 86.6%). Bar: 7 features on 3492
  tracks, margin 1 vs the convention; cross-validation 87.0% (previously 83.9%).

What remains: 84 tracks at another level (66 with no simple relation: classical, ambient, 3 s
countdown clips, where MixMeister's figure is arbitrary; 7 at 4:3), 156 more than 0.1 BPM from
MixMeister (live rock with drifting tempo, and studio tracks where the engine gives the round
figure — 128.002, 150.000 — and MixMeister does not), and 190 off-beat.

## GiantSteps Tempo (661 annotated EDM tracks, unfolded tempo)

| Engine | Accuracy1 (±4%) | Accuracy2 (also ×2, ×½, ×3, ×⅓) | Time per track (2 min) |
|---|---|---|---|
| v9 | **83.1%** | **93.9%** | 0.83 s |

Accuracy1 misses are almost all octave (×2: 45, ×½: 27), which is exactly where
GiantSteps annotations hesitate between 87 and 174. `tools/gs_tempo.py`.

## Against MixMeister — first library (212 tracks, 83-163 BPM, 20-10-2026)

Each track against the `.mxm` that MixMeister wrote. On the Mac Pro, 16 in parallel.

| | v1 (morning) | **v5 (current)** |
|---|---|---|
| Files read | 188 (no `.m4a`) | **212** |
| Same metric level | 96.3% | **98.6%** (209/212) |
| Tempo difference, median | 0.0051 BPM | **0.0047 BPM** |
| Phase (< 0.1 beats) | 55.8% | **85.6%** |
| Bar (when phase is correct) | 58.4% | **79.3%** |
| Time per track (average 3 min 50 s) | 2.5 s | 2.3 s |

The three learned rules, with their cross-validation (tracks that did not go into the fit):

| Rule | Features | Cross-validation | Before |
|---|---|---|---|
| Phase: on-beat or off-beat | 8 (attack and decay per band) | **88.9%** ± 5.6 | 60% |
| *(v9) Quarter-beat phase* | *8 + kick, 3412 tracks* | *89.4%* | *86.6%* |
| *(v9) Bar* | *7 + convention, 3492 tracks* | *87.0%* | *83.9%* |
| Bar | 3 (bass, harmony, novelty) + convention | **78.6%** | 60% |
| Metric level | 6 (pulse, coherence, distance to 120) | **99.5%** | 98.6% |

The 11 installer demos, which went into no fit: 11/11 on tempo and phase, 9/11
on bar.

**Where we disagree with MixMeister on tempo, the new engine is often right**: loops with the
tempo in the name, `lostsoul_135` (MixMeister 134.31 / new 134.98), `drm125` (125.28 /
124.98), `FHP_130` (128.67 / 129.81).

**3 level misses remain**: “Drive (83 Bpm)” doubled, one in a 3:4 relation (105 vs 140)
and one at 87.5 vs 91. The last two are outside the candidate family.

## Key — GiantSteps Key (604 hand-annotated tracks)

| Method | MIREX |
|---|---|
| First chromagram (all bins, log amplitude) | 0.16 (chance) |
| Peak chromagram + tuning + harmonics, Temperley profile | 0.444 |
| same, Krumhansl profile | 0.542 |
| **same, learned profiles (10-fold cross-validation)** | **0.652** ± 0.047 |

0.652 is in the range of the best published classical profile methods (0.65-0.66).
Neural networks reach ~0.74.

## Mix windows — against the `.mxm` files (195 tracks)

| | Result |
|---|---|
| 32-beat windows (8 bars) in MixMeister | 98% |
| Outro end at an integer number of phrases from the intro | 97% |
| Intro: our rule exact / ±1 bar | 60% / 88% |
| Outro: our rule exact | 77% |

## Mix — checked by measuring the output

*Take a Ride* (120) → *The Other Side* (128): start 119.996 BPM, overlap 124.6 (center of
the ramp), end 128.004; peak 0.98, no clipped samples.
MixMeister sample playlist (5 tracks, 3:49): each section at its tempo (130 / 130 / 130 /
130 / 135), levels −10 to −13 dBFS, no clipping.

## Own errors found and fixed during validation

- Phase locked to the off-beat by the hi-hats (and later by the bass): learned rule.
- Bar: onset search window shifted relative to the real peak.
- FFT: `std::complex<float>::operator*` called `__mulsc3` (70% of the time).
- Key: chromagram flattened by the drums.
- Mix: clipping in the overlap (two tracks in phase); limiter with lookahead.
- WAV test that wrote to the current folder (failed when run from `/`).
- `mmn phasediag`: read the band of frame −1 on tracks that start on the first frame; it
  crashed and `xargs` cut the diagnosis at the first 405 tracks.
- Decoder phase offset (375 samples + LAME delay): see the MixMeister timeline
  above.

## Pending

- Bar on tracks with anacrusis or irregular intro (remaining 13% on the full library).
- Phase: 190 of 4091 off-beat; the rest of the offsets, mostly on tracks with drifting tempo.
- Variable tempo (live): today the grid is constant-tempo.
- The 13 transition types in `transitions.xml` (today, constant-power crossfade).
- Writing `.mmp`; real-time playback; interface.
