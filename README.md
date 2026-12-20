# MixMeister 8 (Windows x64)

Continuation of **MixMeister Fusion 7.8** for **Windows x64**, with the same workflow and files (`.mmp` playlists, `.mxm` analyses, `catalog.mdb` library, and RIFF `MMDM` Tweaks), a refreshed multi-skin dark/light interface, and a native C++20 DSP & analysis engine.

## Architecture

- **`engine/`** — Native C++20 analysis, mixing, and DSP engine compiled to **`mmn_c.dll`** (Windows x64) and **`mmn.exe`** CLI:
  - Audio decoding: MP3 (`minimp3` with exact MixMeister 7.8 LAME Info/Xing alignment), WAV (16/24/32 PCM & float32), and M4A/AAC/ALAC/FLAC/WMA/AIFF via **Windows Media Foundation**.
  - Audio output: Low-latency shared-mode event-driven **WASAPI** (`mmn_wasapi_*`) with MMCSS `"Pro Audio"` priority, selectable Main (speakers) and Preview (headphones) endpoints.
  - Real-time & offline **WSOLA** pitch-preserving time stretcher (`mmn_stretcher_*`), with bit-identical passthrough at 1.0x speed and reversed segment playback.
  - **18 native C++20 DSP effects** (zero heap allocation while processing): Distortion, Non-Lin Reverb, Delay, Fuzz-Wah, Flanger, Filter Gate, Phaser, Reverb, Parametric EQ, Stereoizer, MultiLimit, Limiter, Compressor, Low-Pass, High-Pass, 3-Band DJ EQ, zipper-free Gain, and 1.5 ms lookahead Master Limiter.
  - ITU-R BS.1770-4 / **EBU R128** loudness & ×4 oversampled true-peak metering (`mmn_loud_*`).
  - Lossless byte-identical `.mmp` playlist read/write and RIFF `MMDM` Tweak serialization.
  - Native Windows Media Foundation **AAC/M4A** encoding.
- **`src/MixMeister8.Core/`** — `.NET 8` core library (zero external NuGet dependencies):
  - P/Invoke bindings to `mmn_c.dll` and built-in Windows `winsqlite3.dll`.
  - MixMeister 3-pass iterative `MixLayout` tempo solver, `DefaultMix`, 13 transitions, `SlicerGrid`, harmonic `Similarity` & flow ordering, `MixRenderer`, `Exporter` (WAV 16/24 with TPDF dither, AIFF 16/24, native lossless 24-bit FLAC, AAC/M4A, gapless Audio CD CUE/BIN, EBU R128 loudness normalization), `Catalog`, `Library8` (parallel background analysis + `FileSystemWatcher` monitored folders), `TweakStore`, and `MixSession` (Undo/Redo + crash recovery).
- **`src/MixMeister8/`** — `.NET 8` **WPF** Windows x64 desktop application (`MixMeister8.exe`):
  - Exact MixMeister 3-pane layout (Library/Effects | Playlist, Timeline with 2/4/6/8 strips + tempo lane + L/R & LUFS meters, Song Slicer / Effects Rack).
  - 6 live-switchable skins (Graphite, Classic, Midnight, Amber, Neon, Light Studio) and frequency-colored waveforms.
  - Full Windows keyboard shortcuts, Explorer drag-and-drop, and CLI automation modes (`--fxtest`, `--roundtrip`, `--dumpbpm`, `--exporttest`, `--lufs`, `--mmoffset`, `--skin N`).
- **`tests/MixMeister8.Tests/`** — `.NET 8` end-to-end integration test suite.
- **`docs/`** — Original specification, parity map (`docs/01-FUNCTIONAL-MAP.md`), architecture (`docs/02-ARCHITECTURE.md`), status (`docs/03-MIXMEISTER8.md`), and improvements (`docs/04-IMPROVEMENTS.md`).

## Requirements (Windows x64)

- Windows 10 (1803+) or Windows 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [CMake 3.20+](https://cmake.org/) and Visual Studio 2022 (Desktop development with C++)

## Build and run (Windows x64, PowerShell)

```powershell
# Build C++20 engine (mmn_c.dll), run C++ and .NET tests, and publish MixMeister8.exe:
.\build-win64.ps1

# Or build a standalone self-contained Windows x64 bundle (no .NET runtime required on target PC):
.\build-win64.ps1 -SelfContained

# Launch the app:
.\dist\MixMeister8-win-x64\MixMeister8.exe
```

## CLI & Engine Tools

```powershell
# Engine CLI
.\dist\MixMeister8-win-x64\mmn.exe analyze track.mp3
.\dist\MixMeister8-win-x64\mmn.exe key track.mp3
.\dist\MixMeister8-win-x64\mmn.exe transicion a.mp3 b.mp3 mix.wav
.\dist\MixMeister8-win-x64\mmn.exe sesion playlist.mmp mix.wav C:\Users\You\Music

# Regression suite
.\tests\regression.ps1
```

## Legal boundary

Metadata, resources, and data files of the original are read and its behavior is studied
(Directive 2009/24/EC, art. 5.3), and its formats are read for interoperability (art. 6).
Code is not decompiled to copy it, PACE Eden is not touched, and the original's brand, skins,
icons, effects, or texts are not reused. The engine contains no MixMeister, mm2027,
or GPL project code.
