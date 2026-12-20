# Proposed architecture and roadmap

Working name: **MMStudio Next**. “MixMeister” is an inMusic trademark: it is fine
for personal use, not for publishing.

## Layers — the modern reflection of the original’s

| Original (binary classes) | New |
|---|---|
| AppKit + custom BMP skins (MmSkin, MmKnob, MmSliderCtrl, MmVuMeter) | SwiftUI + AppKit where needed; dark mode; native arm64 |
| Controllers (TimelineController, PlaylistController, TweaksController…) | Observable models in Swift, one per panel |
| Service interfaces (IMixManager, IPerformPlayManager, IPreviewPlayManager, ICategoryManager, IMidiManager) | The same five services, as Swift protocols on the core C API |
| Engine (MmEngine, MmSongSlicer, Resampler) | **Own engine from scratch** in `engine/` (C++20). Decision of 20-10-2026: mm2027 is not reused |
| “Pf” analysis (CProfileBuilder, BeatPattern, KeyDetector, Fingerprint) | `engine/` — rhythm done and validated (`engine/docs/VALIDATION.md`); key and structure pending |
| Core Data `MmCatalog.mom` + `ProfileWorkItem` queue | SQLite with migrations; the analysis queue in parallel, not persisted in series |
| QTKit / Fraunhofer MP3 | AVFoundation to read and to export AAC; MP3 with an encoder whose license has been reviewed |
| VST2 + 7 AIR | AUv3 hosting (`AVAudioUnit`) + a few built-in effects |
| CoreMIDI + `miditemplates.xml` | CoreMIDI with *MIDI learn*; own templates |
| DiscRecording, ScriptingBridge/iTunes, PACE | Out; import from Apple Music and rekordbox |

## Backward compatibility

Always read, without asking for anything: the MixMeister catalog, the `.mxm` files, and the `.mmp` files.
Writing `.mmp` is desirable so you can go back to the original while they coexist.

## Engine status (20-10-2026)

Done and validated in `engine/`: audio I/O, FFT, rhythm (tempo, phase, bar), key,
mix windows, WSOLA, transitions, and `.mmp` sessions → WAV + CUE. Figures in
`engine/docs/VALIDATION.md`. Next: real-time playback (dual output), the 13
transition types in `transitions.xml`, writing `.mmp`, and the app (M0 below).

## Roadmap

Each milestone is considered finished when its rows in `01-FUNCTIONAL-MAP.md` go to
✅ **with a test that measures it**, not when the screen exists.

| Milestone | Content | Rows it closes |
|---|---|---|
| M0 | Skeleton: app + linked core + SQLite library that imports MixMeister’s | Library: add, columns, search |
| M1 | Segments: split, crop, extend, reverse, solo, fine snap | Timeline |
| M2 | Automation with several points (volume and 3 bands) | Timeline |
| M3 | Full live: dual output, Mix Now, stop and cue, performed tracks | Live |
| M4 | AUv3 effects per track and on the master, with parameter markers | Effects |
| M5 | Full library: categories, smart playlists, tags, Tweaks | Library, Playlist |
| M6 | Outputs: MP3/AAC, write `.mmp`; MIDI and *learn* | Outputs, Live |

## Risks

- **Encoding MP3**: LAME is LGPL; link it dynamically or export AAC by default.
- **AUv3**: hosting third-party plug-ins inside the audio thread requires isolating them; a plug-in that hangs must not take down the live set.
- **Dual output**: two audio devices with different clocks drift; either an aggregate device, or a 4-channel card.
