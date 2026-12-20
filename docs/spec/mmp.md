# `.mmp` playlist format (MixMeister 7.x) — specification

Format studied for interoperability (Directive 2009/24/EC, art. 6). It does not come from MixMeister
code: it comes from **observing files** and from **controlled experiments**. Starting from a one-track
playlist, a single element was added in MixMeister Studio 7.8 from the menu
(volume, treble, midrange, bass, label, loop, cut, reverse, pitch, overlay), it was saved,
and compared. The files from those experiments are in `engine/validacion/mmp-experimentos/`.

Implementation: `engine/include/mmn/mmp.hpp`. Validation: **652 of 652 real playlists are read and
rewritten byte-identical** (`mmn mmp-check`): 627 from the SWAT DJ's library (2008-2026,
made on Windows and on Mac, 10 445 tracks), 3 from the research corpus, the installer
sample, and 11 from the experiments.

Everything is *little-endian*. Strings are UTF-16LE with a trailing zero. Positions are in
**microseconds of the original audio** (checked against the real MP3 duration: the *Red Lights*
segment ends at 200 306 939 µs and the MP3 lasts 200.28 s).

## Tree

```
RIFF "MXMP"
├─ LIST "TRKL"                    track list, in playback order
│  └─ LIST "TRKI"  (one per track)
│     ├─ TRKH   56 B              track header
│     ├─ TRKF                     audio path (as it was saved: C:\…, Z:\…, /Users/…, \\host\…)
│     ├─ TRSI   (optional)        intro transition (“Beatmix 8”, “Beatmix Full”, “Simple Crossfade”, “No Transition”…)
│     ├─ TRSO   (optional)        outro transition
│     ├─ LIST "TKTM"              original tempo map (Beat Slicer)
│     │  ├─ TKTH  8 B             i64: microseconds per bar → BPM = 240·10⁶ / value
│     │  ├─ TRKM  32 B × n        bar markers (type 0x10000000)
│     │  └─ TRKS  32 B            the whole track (may come before or between the TRKMs: order is preserved)
│     ├─ LIST "TKEL"              track effects
│     │  └─ EFXT  × n
│     └─ LIST "TKLY"              mix layer: markers and segments, in the order they were in
│        ├─ TRKM  32/36/38… B
│        └─ TRKS  32 B (primary) or 52 B (overlay)
├─ LIST "GLBL"                    mix settings
│  ├─ GBIN  8 B                   +0 u32 8 · +4 f32 master volume (dB)
│  └─ EFXT  × n                   master effects
└─ MMVR  12 B                     +0 u32 12 · +4 u32, +8 u32: version (7.8 Mac writes 0x00070000 0x00040001)
```

## TRKH — track header (56 bytes)

| Offset | Type | Meaning | How it is known |
|---|---|---|---|
| +0 | u32 | 0x38 (size) | fixed on 10 445 tracks |
| +8 | 16 B | **audio identifier** = catalog `ZMUSICFILEID` (in hex, in the same order) | Alexia: `FBC2F3E7-C031-9914-…` in both |
| +24 | u32 | **BPM × 1000** | 139 985 on the 139.985 BPM track |
| +32 | u16 | 2 | fixed |
| +34 | u16 | **style: 1 primary, 2 overlay** | *overlay* experiment |
| +36 | u16 | 1 | fixed |
| +38 | u16 | **mix style: 0x22 beatmix, 0x11 simple** | *Preset - Simple* experiment (29-10-2026) |
| +40 | f32 | **pitch adjustment (semitones)** | *key* experiment: 2.0 |
| +44 | u32 | 1 (14 tracks with 4) | unconfirmed |
| +48 | i32 | **effect (instance) whose Effects Parameter Markers are shown** on the track; −2 = none | 10 473 tracks without effects: −2; with effects: their instance; when adding an effect the original sets it |
| +52 | u32 | **parameter in view** (0xFFF = Enable/Bypass) | same |

What is not confirmed is kept as-is when rewriting.

## TRKM — marker (32 bytes; labels, more)

| Offset | Type | Meaning |
|---|---|---|
| +0 | u16 | 0x20 |
| +2 | u16 | 1 |
| +4 | u32 | **type** (table) |
| +8 | i64 | position (µs of the original audio) |
| +16 | u32 | flag 0/1 |
| +20 | f32 | value: dB (volume, equalization) or BPM (tempo) |
| +24 | u32 | labels: characters of the text including the zero |
| +32 | UTF-16 | labels: text |

| Type | MixMeister element | Value | Confirmed |
|---|---|---|---|
| 0x00000001 | intro anchor (*Intro*) | — | one appears per primary track; the intro fade starts on it |
| 0x00000002 | outro anchor (*Outro*) | — | the automatic outro fade starts on it |
| 0x00000080 | default mix volume (intro) | dB (−50 … 0) | observed: ramp −50 → −6 → 0 dB at the intro anchor |
| 0x00000100 | default mix volume (outro) | dB | base experiment: 0, −6, −50 dB at the end |
| 0x00008000 | Add Volume Marker | dB | experiment |
| 0x00010000 | Add Treble Marker | dB | experiment |
| 0x00020000 | Add Midrange Marker | dB | experiment |
| 0x00040000 | Add Bass Marker | dB | experiment |
| 0x01000000 | Add Tempo Marker | BPM | base experiment (139.99) |
| 0x02000000 | Add Original Tempo Marker | BPM | = 240·10⁶ / TKTH |
| 0x04000000 | Add Label Marker | text (“1”, “2”… by default) | experiment |
| 0x08000000 | Add Effects Parameter Marker | | present in real playlists; experiment still missing |
| 0x10000000 | bar marker (Beat Slicer) | — | in TKTM; sometimes copied into TKLY |
| 0x40000000 | Add Loop Start Marker | — | experiment |
| 0x80000000 | Add Loop End Marker | — | experiment |

## TRKS — segment (32 bytes; overlays, 52)

| Offset | Type | Meaning |
|---|---|---|
| +0 | u16 | 0x20 |
| +2 | u16 | bit 0: **backwards** (*Reverse*) |
| +4 | u32 | 1 primary track · 2 overlay |
| +8 | i64 | start in the audio (µs) |
| +16 | i64 | end in the audio (µs) |
| +24 | i64 | start point: the start, or the end if reversed |
| +32 | u16, u16 | overlays: 2, 0x12 |
| +36 | i32 | overlays: mix bar where it falls |
| +40 | f32 | overlays: bar fraction |
| +44 | f64 | overlays: 1.0 (speed) |

*Split Segment at Cursor* turns one TRKS into two contiguous ones (the second starts 1 µs after the
end of the first).

## EFXT — effect

| Offset | Type | Meaning |
|---|---|---|
| +0 | u32 | 36 (header) |
| +4 | u32 | plug-in VST identifier |
| +20 | u32 | position in the rack |
| +24 | u32 | flags |
| +28 | u32 | parameter bytes |
| +32 | u32 | characters of the name, including the zero |
| +36 | f32 × n | normalized parameters 0..1 |
| then | UTF-16 | name (“MultiLimit”, “NewBlue dj Stereoizer”, “NewBlue dj Parametric EQ”, “TBK3 Stereo”…) |

The original effects are licensed third-party plug-ins (AIR, NewBlue) that MixMeister 8
cannot include. The playlist keeps them intact and MixMeister 8 maps them to equivalent
built-in effects by their identifier (pending: mapping table).

## Effect on part of a track (experiment exp-tramo.mmp, 29-10-2026)

Highlight bars 20–40 of a track and drop AIR Flanger on top: the EFXT is added to the track with
**flags = 1** (disabled) and four Effects Parameter Markers of the Enable/Bypass parameter (flag =
instance << 12 | 0xFFF): **0** at the start and **1** 2 µs later; **1** at the end and **0** 2 µs later
(34.302041 / 34.302043 s and 68.580136 / 68.580138 s). Between markers the value is interpolated, so the
effect plays only on the section. AIR store their parameters as their own state block (115 bytes
in AIR Flanger), not as loose f32s.

## Tweaks (ZTRACKPRESET.ZTRACKPRESETDATA of the library)

RIFF **“MMDM”** with the track’s children as they go in the playlist (TRKH, TRKF, TRSI/TRSO, LIST TKTM,
LIST TKEL, LIST TKLY) and, after that, **the TKLY TRKM/TRKS loose again**. Effects are renumbered
from instance 2 (EFXT, flags of their markers, and TRKH +48). MixMeister 8 generates the same block
byte for byte (2262 of 2262 in the test). Dialog: Load (applies immediately), Save, Save As (asks “Tweak
Name:”), Set As Default (“(Default)” in the second column), Rename, Delete; the three presets (Beatmix,
Simple, No Transition) cannot be saved, renamed, or deleted. Quick Save Tweak saves “Quick Save”
and sets it as default. ZCATALOG.ZDEFAULTTRACKPRESET points to the default Tweak.

*Preset - Simple* on a beatmix track: removes effects and their automation, the automatic volumes, and
the tempo marker; anchors at the start of the sound and almost at the end; TRKH +38 = 0x11.

## Pending experiment

tempo markers from the ruler; the unconfirmed TRKH fields (+44);
the exact position of the *Preset - Simple* and *Preset - No Transition* anchors; the content of the 13 custom transition types
(“Simple Custom”, “Beatmix Custom”), which store their settings in the markers.
