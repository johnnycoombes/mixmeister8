# MMStudio Next engine

Audio, analysis, and mixing engine written from scratch in C++20. It contains no
MixMeister, mm2027, or GPL project code. Third-party code is only two headers: **minimp3**
(CC0) to decode MP3 and **doctest** (MIT) for the tests. On Windows x64 it uses
Windows Media Foundation for M4A/AAC/ALAC/FLAC/WMA/AIFF decoding & AAC encoding,
and WASAPI for low-latency audio output, compiling to `mmn_c.dll` and `mmn.exe`.

## Build and test (Windows x64)

```powershell
cmake -S . -B build-win64 -A x64 -DCMAKE_BUILD_TYPE=Release
cmake --build build-win64 --config Release --parallel
.\build-win64\Release\mmn_tests.exe
```

## Use

```bash
./build/mmn analyze [--json] track.mp3            # tempo, first beat, bar, confidence
./build/mmn key [--chroma] track.mp3              # key and Camelot
./build/mmn transicion a.mp3 b.mp3 mix.wav        # A → B beat-aligned in time and bar
./build/mmn sesion playlist.mmp mix.wav folder…   # whole MixMeister session + .cue
./build/mmn mxm track.mxm                         # reads a MixMeister analysis
./build/mmn compare track.mp3 track.mxm           # the engine vs MixMeister
```

Diagnostics and refitting (for anyone who wants to redo the learned rules with another library):
`phasediag`, `bardiag`, `leveldiag`, `mixdiag` and the scripts in `tools/`
(`ajustar_fase.py`, `ajustar_compas.py`, `ajustar_nivel.py`, `evaluar_tonalidad.py`,
`validar.sh`).

## What's here

| | |
|---|---|
| `include/mmn/audio.hpp` | `Buffer`, read audio, write WAV, mono, sinc-Kaiser resampling |
| `include/mmn/dsp.hpp` | radix-2 FFT (complex and real), Hann, spectrogram |
| `include/mmn/analysis.hpp` | spectral novelty, tempo, metric level, grid, phase, bar, mix windows |
| `include/mmn/key.hpp` | chromagram, profiles, key, Camelot, MIREX |
| `include/mmn/stretch.hpp` | tempo change without pitch change (WSOLA) guided by a beat map |
| `include/mmn/mix.hpp` | transition and N-track session, with limiter |
| `include/mmn/mxm.hpp`, `mmp.hpp` | reading of MixMeister formats |
| `apps/mmn.cpp` | command line |
| `tests/` | tests with known truth |
| `docs/ENGINE.md`, `docs/VALIDATION.md` | design and measured figures |
| `validacion/` | per-track results against the real library and GiantSteps |

## Learned rules, not imposed

Phase, bar, and metric level are decided with small regressions (3 to 8 named features)
fitted to what MixMeister stored on 178-212 real tracks, and measured on tracks that did
not go into the fit. Key profiles were learned from the 604 annotated GiantSteps
tracks. Each rule carries in the code its provenance, its accuracy, and how to redo it.
