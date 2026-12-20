# MixMeister 8 — improvements over the original (performance, stability, quality, features)

Once MixMeister 7.8’s workflow is copied, this is what MixMeister 8 does better. Each point
says how it was measured on the Mac Pro (macOS 26, 32 cores) with Spinning310 (24 tracks, 47:33).

## Done and measured (21-10-2026)

### Audio quality
| Improvement | Before | Now | How it is checked |
|---|---|---|---|
| Bit-exact path: a track at its tempo and in its key does not go through tempo change, nor through EQ if it has no markers | all went through AUNewTimePitch (phase vocoder) and EQ | identical to the decoded audio: 1 764 000 of 1 764 000 samples, 0 offset | `--nulltest` vs `afconvert` |
| Volume without steps (own DSP, 3 ms smoothing; at 0 dB it does not touch the audio) | `player.volume` in jumps every 23 ms (file) or 16 ms (live): “zipper” on fades | maximum jump between samples ÷3.3 in the worst test case | engine test |
| Transparent master limiter (1.5 ms lookahead, −0.3 dBFS threshold) | Apple Peak Limiter with fixed −1 dB: the whole mix 1 dB quieter and processed | below the threshold, identical (66-sample delay, subtracted on export) | engine test and `--nulltest` |
| TPDF dither when going to 16 bits (file and CD) | truncation without dither (distortion on quiet passages) | white noise at −96 dB | code |
| 24-bit WAV and AIFF | 16-bit only | selectable in Export | — |
| Higher-quality tempo change (overlap 16, previously 8) | — | fewer artifacts on tracks with changed tempo | — |
| **Sync of tracks with changed tempo** (live and on export) | they drifted from their place: −155 ms (at 0.98), +188 ms (at 1.04), +41 ms (at 1.0001) in 5 min | ±3 ms in 5 min on all of them | `--synctest` + transient measurement |
| Sync on a real playlist (Spinning310, compared with each track’s original audio) | tracks 6 and 8: +27…+92 ms | 0…2 ms | `--where` + `onset3.py` |

**Why they drifted:** AUNewTimePitch advances in integer input hops of 4096/overlap
samples, so the real speed is round(H·v)/H (measured and checked with 0.98, 1.0417, and 1.10, at
overlap 8 and 16); and at speed exactly 1.0 it changes mode and its delay jumps. MixMeister 8 keeps
count of the audio it actually consumes with that model, compares it with where it should be according to the mix, and
asks at each moment for the integer hop that corrects it (never 1.0). Cost: tracks at nearly
exact speed 1 no longer take the AU’s internal shortcut; live, the whole mix uses ~18% of one core
(serial render of Spinning310: 526 s for 47:33). Measuring it with `playerTime(forNodeTime:)` is not useful: it is a linear conversion
of the clock, it does not count what was consumed (checked).

### Speed
| Improvement | Before | Now |
|---|---|---|
| Parallel export: each track on its own engine (without cutting it), final sum with master and limiter | 280.6 s (a single core) | 18.7 s (×15), same as the serial render (offset ≤ 0.4 ms) |
| Waveforms in disk cache | 1.57 s when opening Spinning310 | 0.60 s |

### Stability
- Audio device change (unplug, change sample rate): the graph is rebuilt and
  playback continues where it was (AVAudioEngineConfigurationChange).
- Recovery copy every minute with unsaved changes; if the app closes abruptly, on reopen
  it offers to recover it (checked with `--crashtest`).

### New features
- Library: with a track selected in the playlist, those that mix well with it are highlighted
  (compatible key on the circle of fifths and BPM within 6%, or double/half).
- Six skins (View › Skin).

## Second batch (21-10-2026): the 7 proposals, done and measured

| # | Improvement | Measured result on the Mac |
|---|---|---|
| 1 | **Loudness normalization** on export (No / −14 / −11 / −9 / −16 LUFS, true peak ≤ −1 dBTP) and **LUFS meter** (short-term, 3 s) next to the VU meters | base.mmp to −14 → −14.02 LUFS; to −9 → −9.17 (peak −1.5 dBTP). Own BS.1770-4 meter = ffmpeg ebur128 ±0.1 LU |
| 2 | **Frequency waveform** (bass red, mids green, treble blue), View › Color Waveforms | kicks are visible; the disk cache stores the bands |
| 3 | **Find Similar** (key + BPM + genre; with BPM more than ~15% away it does not suggest) and **Tools › Order Playlist for Harmonic Flow** | Spinning310: average compatibility between consecutive tracks 0.375 → 0.635 |
| 4 | **Record the live session** (Playback › Record Mix…, ⌥⌘R): 24-bit WAV of the master output | 4.00 s recorded in 4 s of playback |
| 5 | **48 kHz and FLAC** (and 24-bit WAV/AIFF) | FLAC at 48 kHz correct (ffprobe) |
| 6 | **Less CPU live**: only tracks near the cursor are mounted; the cursor redraws only its strip; the waveform is walked only in the dirty region and in color it is grouped into 64 colors | Spinning310 live: at 5 min 115% → 22% of one core; at 31 min 104% → 33%. Tracks mounted at once: 4–6 instead of 22 |
| 7 | **Automatic regression tests** (`sh tests/regresion.sh`, 16 checks) | see below |

**Normalization when a large boost is needed:** if reaching the target would push peaks past −1 dBTP,
gain goes before the limiter (ceiling −1.5 dBFS) and is searched by the secant method (up to 3 measurements,
±0.2 LU), because the limiter compresses and loudness rises less than the gain. If the limiter has
to cut more than 6 dB, a warning appears at the end (“it may sound crushed”). Real example: base.mmp
has 42% of its blocks with peaks within 6 dB of maximum; to reach −9 LUFS you need
+16.9 dB before the limiter (≈ 11 dB of cut), and a warning is shown.

**CPU:** live cost was not the audio but the drawing: the cursor redrew the whole
timeline 60 times per second, and the color waveform created one color per pixel that Core Animation
processed one by one (measured with `sample`: 98% of the main thread in `CA::Transaction::commit`).

### Regression tests (`tests/regresion.sh`, on the Mac)
Built-in effects (15) · round trip of all .mmp playlists without changing a byte (640 of 640) ·
bit-exact (882 000 of 882 000 samples) · sync at 117.6 / 120.016 / 125 BPM (≤ 10 ms in 5 min) ·
parallel export = serial render · normalization to −14 and −9 LUFS (±0.5 LU, ≤ −1 dBTP) ·
live playback · recording · recovery copy after abrupt close · export of the
large playlist (< 40 s) · sort by flow · Find Similar · live CPU (< 60%).

## Third batch (29-10-2026): BPM engine and parallel analysis

Measured against MixMeister `.mxm` files on the **4175 tracks** of SWAT DJ's and against GiantSteps
(detail in `engine/docs/VALIDATION.md`).

| | Before (20-10) | Now |
|---|---|---|
| Same metric level (BPM) as MixMeister | 96.8% | **98.0%** |
| Phase equal to MixMeister (< 0.1 beats) | 77.3% | **89.5%** |
| Bar equal (with phase correct) | 82.8% | **87.2%** |
| BPM, phase, and bar correct at once | 62% | **76.4%** |
| Analysis time per track | 3.0 s | **2.1 s** (24 at once) |
| Add 1225 files to the library (Add Files) | one by one | **53 s**, all with BPM and key |

- **Same “clock” as MixMeister**: audio is placed with the same advance as the original
  decoder (MP3 with or without LAME/Xing header, M4A, WAV); playback, Song Slicer
  preview, and export use that same offset.
- **MixMeister range**: tempos folded to 80-166 BPM, like the original (DnB at 87).
- **Quarter-beat phase and bar** with rules refitted on 3400-3500 real tracks.
- **Parallel and cached analysis**: Add Files analyzes with all cores minus two, with
  progress and a stop button; what has been analyzed is not repeated (cache by file and engine version).
  The app’s figures match the command-line engine’s (checked on GiantSteps).

## Next (proposed)

1. ~~Parallel BPM/key analysis~~ — done (third batch).
2. **MP3** on export when there is a license-free encoder on macOS.
3. ~~Effect on part of a track and Save as Tweak~~ — done and checked against MixMeister 7.8.
