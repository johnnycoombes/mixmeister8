# MixMeister 8

Continuation of **MixMeister Fusion 7.8** with the same workflow and the same files, a refreshed look, and version 8 (plan and status: `docs/03-MIXMEISTER8.md`). Native rebuild on macOS (Intel and Apple
Silicon), with an analysis and mixing engine written from scratch and validated against what
MixMeister itself left in your library.

Repository: https://github.com/osalgado50/mixmeister8 (formerly `mmstudio-next`; on the Mac the
working folder is still `~/dev/mm8/mmstudio-next`).

MixMeister is *end-of-life*: the binary is Intel-only and **macOS 27 is the last version
with Rosetta 2 for Intel apps**.

## Status

| Piece | Status | Measured against |
|---|---|---|
| Audio reading | MP3, WAV; on macOS also M4A/AAC/ALAC/AIFF/FLAC | — |
| Tempo | **98.6%** at the same metric level, median **0.005 BPM** | 212 tracks with their `.mxm` |
| Phase (where the beat falls) | **86%** | same |
| Bar | **79%** | same |
| Key + Camelot | MIREX **0.652** | 604 tracks from GiantSteps Key |
| Mix windows (8 bars) | in 60% exact / 88% ±1 bar; out 77% | 195 tracks with their `.mxm` |
| Tempo change without changing pitch | WSOLA; pitch < 1 Hz error at ±12% | synthetic tests |
| Transition between two tracks | tempo ramp, square hits, no clipping | tests + listening |
| MixMeister `.mmp` sessions | read, audio is found, rendered with `.cue` | sample playlist from the installer |
| `.mmp` playlists: lossless **read and write** | 652/652 byte-identical | 627 real playlists 2008-2026 + experiments in MixMeister 7.8 |
| MixMeister 8 app (phase 1) | exact menus, library, playlist, timeline | Spinning310 vs MixMeister 7.8 |
| Live playback | phase 2 | — |

Full figures and method: `engine/docs/VALIDATION.md`.

## Structure

- `engine/` — the engine (C++20, no dependencies except two headers: minimp3 and doctest).
- `docs/00-INSTALLER.md` — what is inside the MixMeister `.pkg` and why it has no future as-is.
- `docs/01-FUNCTIONAL-MAP.md` — the 56 functions of the original and their status: the parity list.
- `docs/02-ARCHITECTURE.md` — new layers vs the original ones.
- `docs/03-MIXMEISTER8.md` — phased parity plan and app status.
- `app/` and `Package.swift` — the macOS app (Swift/AppKit on the engine).
- `docs/spec/` — interface (29 nibs), complete Fusion menus, `.mmp` format, catalog, data model and strings, decoded.
- `tools/` — installer extraction (`extraer.sh` and helpers).

## Build and test (on the Mac, Terminal)

```bash
cd engine
cmake -S . -B build -DCMAKE_BUILD_TYPE=Release
cmake --build build -j
./build/mmn_tests
```

## Use

```bash
./build/mmn analyze track.mp3                  # tempo, phase, bar
./build/mmn key track.mp3                      # key and Camelot
./build/mmn transicion a.mp3 b.mp3 mix.wav     # A → B beat-aligned
./build/mmn sesion playlist.mmp mix.wav ~/Music   # a whole MixMeister session (+ .cue)
```

## Legal boundary

Metadata, resources, and data files of the original are read and its behavior is studied
(Directive 2009/24/EC, art. 5.3), and its formats are read for interoperability (art. 6).
Code is not decompiled to copy it, PACE Eden is not touched, and the original's brand, skins,
icons, effects, or texts are not reused. The engine contains no MixMeister, mm2027,
or GPL project code.

- [docs/04-IMPROVEMENTS.md](docs/04-IMPROVEMENTS.md): improvements over the original (audio quality, sync, speed, stability, LUFS, recording, FLAC/48 kHz, suggestions) with their measurements.
- [tests/regresion.sh](tests/regresion.sh): end-to-end regression tests on the Mac (`sh tests/regresion.sh` from the repository folder, with the app built in `build/`).
