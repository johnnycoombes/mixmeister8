# MMStudio Next engine — design

Engine written from scratch, in C++20, with no MixMeister or mm2027 code.
Third-party dependencies, only two and header-only: **minimp3** (CC0, decode
MP3) and **doctest** (MIT, tests). FFT, resampling, analysis, and mixing are original.

## Modules

| Module | What it does | Contract |
|---|---|---|
| `audio` | `Buffer` (planar, float32), read MP3/WAV, write WAV, mono | Reads at the native sample rate; never changes length without saying so |
| `dsp` | real/complex radix-2 FFT, windows, STFT, windowed sinc resampling | FFT exact to 1e-5 against direct DFT |
| `analysis/onset` | novelty envelope: log-compressed spectral flux in bands | One sample every `hop` (≈5.8 ms) |
| `analysis/tempo` | global tempo: autocorrelation + harmonic comb with a DJ prior | Returns scored candidates, not just one |
| `analysis/grid` | constant-tempo grid: fine period and phase by phase coherence | BPM error < 0.01 on fixed-tempo material |
| `analysis/downbeat` | first beat of the bar (phase 0-3) | |
| `formats/mxm` | MixMeister `.mxm` reader (interoperability) | Detects the two counter variants |
| CLI `mmn` | `analyze`, `mxm`, `compare` | Readable output and `--json` |

## Why a constant grid first

The dance music MixMeister mixed is fixed-tempo; the original stores
**one** BPM per track with four decimals (128.0008). The way to reach that
precision is not counting loose beats, but searching for the period and phase that
maximize onset energy under a rigid grid across the whole
track: the more bars, the finer the period. Variable-tempo
tracking will come later, as a per-section refinement.

## Validation

- **Synthetic**: clicks at known BPM (with noise, offset, and swing) → BPM and phase error.
- **Against MixMeister**: the 11 demos with their `.mxm`, and the real library (212) when there is access to the audio.
- Main metric: |ΔBPM| and **metric level** accuracy (do not confuse 64 with 128).
