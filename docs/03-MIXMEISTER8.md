# MixMeister 8 — parity plan and status

Goal: continue MixMeister. Same workflow as **MixMeister Fusion 7.8**, all of its menus and
functions, a refreshed look, version 8, native on current macOS (Intel and Apple Silicon), and that
any MixMeister file (`.mmp` playlists, `.mxm` analyses, the library) opens and works
the same. Personal use: if it is ever distributed, it needs another name (the trademark is inMusic’s).

How it is done: the **workflow** is copied (menus, dialogs, observed behavior, formats), not
the code. Fusion and Studio 7.8 are the same program (the same 29 nibs; Studio disables parts),
so the specification comes from the Fusion nibs (`spec/menus-fusion.md`, `spec/ui-nibs.md`),
from its manual (120 pages), and from experiments in MixMeister Studio 7.8 installed on the Mac Pro.

## Phases

| Phase | Content | Status |
|---|---|---|
| **0. Formats** | lossless `.mmp` read/write; catalog; `.mxm`; preferences | **done**: 652/652 byte-identical playlists, also going through the API |
| **1. Skeleton** | exact menus (generated from the nib), window with library/playlist/timeline/rack, library from the MixMeister catalog, open/save/append playlists, recents, inherited columns and widths, 2/4/6/8 strips, zoom, ruler, Snap To, per-track transitions, undo | **done** (see below) |
| 2. Playback | Play/Pause, Stop, Jog, Previous/Next, Mix Now, preview, meters, selectable output (Audio Output Configuration), volume/EQ/pitch/tempo by markers, tempo ramps inside each track, master limiter | **done**, tested on the Mac Pro (7 transport steps); pending: tempo drag in beatmix transitions, reversed segments |
| 3. Timeline editing | drag tracks and anchors, volume/EQ/label/loop/effect markers (add, move, edit, delete), Split, Reverse, Solo, overlays, tempo markers on the ruler, Snap | |
| 4. Dialogs | Edit Tag (tap, ½×, 2×, key), Track Settings, Tweaks and Quick Save, Smart Playlist, Find Similar, categories, Clean Up/Import/Export Library, Add Files (analysis with the engine), Preferences | |
| 5. Song Slicer and effects | Beat Slicer with metronome; Effects Rack with built-in effects equivalent to the original’s (AIR/NewBlue cannot be included); automated parameters | **done** (see below), including effect on part of a track, Tweaks, and AIR parameters |
| 6. Live and output | dual output (main and preview), Perform/Pause, Fade and Cue Next, Mix Performance Now, Push/Drag Tempo, MIDI Learn and templates, MIDI clock | |
| 7. Export | to file (AIFF/WAV/AAC, by songs or by labels), to Music (iTunes), gapless audio CD (CUE/BIN + system burner), buttons at the top right of the playlist; print library and playlist | **done** except MP3 (macOS has no encoder) and print; physical CD burning still needs testing with a connected burner |

## Phase 1 — what the app already does

- **Menus**: the 12 menus and 10 contextual menus from the nib, with titles, order, separators, shortcuts
  (F6, F10–F12, ⌃G, ⌃W, V/T/M/B…) and original selectors. Changes: the name “MixMeister 8” and removal of
  “Buy Now…” and “Register Online…”. What is not yet implemented appears disabled.
- **Library**: reads the MixMeister library (a copy, never the original), with search,
  categories, sort, KEY and KEYCODE (circle of fifths from A minor = ①, checked against the
  real library) and the visible columns and widths you had in MixMeister.
- **Playlist**: open, append (Append), save, and save as, in `.mmp` format that MixMeister 7
  opens again. Finds the audio even if the path is from another computer (Windows, another disk):
  file identifier in the library, same name next to the playlist, name in the
  library. Tracks without audio appear in red.
- **Timeline**: tracks placed as in MixMeister (the intro anchor on the outro
  anchor of the previous one), waveforms, segments, volume and EQ envelopes, tempo, labels,
  loops, and anchors; ruler in bars or time; 2/4/6/8 strips; zoom; CURRENT/REMAINING/TOTAL.
- **Checked with Spinning310** (24 tracks) against MixMeister 7.8: same keys, same BPM
  on 19 of 21 visible rows, same layout, total duration 47:06 vs 47:34. What is
  missing in the last two figures is the tempo ramps (phase 2).

## Tempo (tempo bar and Master BPM)

- Tempo bar under the strips: tempo markers (green) and original tempo markers (dim green);
  right-click: Add Tempo Marker / Add Original Tempo Marker; on a marker: Edit / Delete; double
  click: edit the value.
- Master BPM: the tempo at the cursor; arrows (0.1 BPM) or typing: leaves tempo markers at the cursor.
- Playlist BPM column: tempo at the middle of the track. Spinning310: 19 of 21 rows equal to MixMeister
  7.8 (rows 13 and 21 depend on tempo drag in beatmix transitions).

## Effects (Effects Rack) — checked on the Mac Pro

- Effects list (Effects tab of the library, View › Effects): “Name - Manufacturer”, like the
  original. 15 built-in effects — the 7 from the original with their function (Distortion, Non-Lin Reverb, Delay,
  Fuzz-Wah, Flanger, Filter Gate, Phaser) and Reverb, Parametric EQ, Stereoizer, MultiLimit, Limiter,
  Compressor, Low-Pass, High-Pass — plus all effect Audio Units installed on the Mac (35 on the
  Mac Pro: FabFilter, iZotope…), just as the original accepted VSTs from other manufacturers.
- They drag onto a track (track effect), onto the timeline background (master), or onto the rack;
  double-click: onto the selected track.
- Rack: on the left Master Output or the track, the effects dropdown, the parameters
  dropdown (Enable/Bypass and the parameters), and Clear Automation on this parameter / for this effect / Show the
  Effect Control Panel (the Audio Unit interface). On the right one module per effect: Enable/Bypass,
  name, and knobs (drag; ⇧ fine; double-click = default value). Delete or right-click › Delete.
- Automation: with the mix playing, moving the knob of the chosen parameter records markers
  0x08000000 (flag = instance << 12 | parameter; 0xFFF = Enable/Bypass) and they appear on the track (cyan).
- Format (EFXT): plugin_id = 4-letter code (the built-in ones “M8xx”), slot = instance number,
  flags bit 0 = disabled, normalized parameters. The original’s effects are kept intact and
  play with their built-in equivalent (MultiLimit → Limiter).
- Tests: all 15 load; export with each one different from dry (correlation 0.62–0.99) and
  Flanger at 0 identical to dry; saved playlist = original + 86 bytes of the EFXT; MixMeister 7.8 opens
  that playlist (it leaves the built-in effect unloaded, with no error).

## Effect on part of a track, Tweaks, and AIR effects — checked against MixMeister 7.8 (29-10-2026)

- **Effect on a section:** dragging on a track highlights it (snapped to Tools › Snap To, which now
  applies); dropping an effect inside puts it only there: effect disabled + four
  Enable/Bypass markers (0 and 1 at the start, 1 and 0 at the end, the second of each pair 2 µs later), like the
  original. Original effects honor Enable/Bypass with a 10 ms fade (previously they always played).
  Tests: the playlist saved by the original and a section made in MM8 differ only in that section.
- **Tweaks** (Tools › Tweaks… ⌃W, Quick Save Tweak ⌃S, and in the playlist, timeline, and
  library menus): dialog with Load, Save, Save As, Set As Default, Rename, Delete, Cancel (undoes what was
  loaded), and OK; Beatmix, Simple, and No Transition presets; TWEAKED column (“>”); the song enters
  a playlist with its default Tweak. Same format as the original (RIFF “MMDM”): the Tweak that
  MM8 generates is **byte-identical** to the one MixMeister 7.8 saved, and loading it leaves the track sounding the same.
  MM8 does not write to the MixMeister library: it stores its Tweaks in `~/Library/Application Support/
  MixMeister 8/Tweaks/` and copies the original’s there the first time.
- **AIR effects:** the rack shows their parameters with the original’s names and order (controls by
  columns, like the original) and their real values (“ACVS” block); when edited they are saved where the
  original expects them. The main ones (Rate, Depth, Feedback, Mix, Drive…) are mapped to the equivalent
  built-in effect, including their automation. AIR Phaser Rate with its measured scale (0.1–10 Hz).
- Tools menu: the entries the nib dispatches via `handleMenuItem:` (with a tag) already go to their action.

## Song Slicer — checked against MixMeister 7.8

- Grid between bar markers (TKTM): between two markers, round(distance/bar) equal
  bars; “bar:0” ruler at each marker (Spinning310 track 2: 0, 7, 9, 16, 20, 23, 28, 31, 50,
  53, 61, 78 — same as the original).
- Original BPM (badge): drag or **double-click to type it**. Changes TKTH, the track BPM, and
  its original tempo markers; with bar ×2 the even bar markers remain (from 101.96 to 50:
  8:0, 10:0, 14:0, 25:0, like the original; the original also removes the last one, MM8 leaves it).
- White arrows: move the grid; first/last line: stretch or compress; move a loose
  marker; Add Measure Start Marker, Delete All Measure Markers, Restore default (analysis),
  preview with metronome (original clicks). Save Measure Markers as Tweak opens the Tweaks dialog.

## Audio tempo vs mix tempo (fixed)

- A track’s speed is mix tempo / audio tempo (TRKH). The original tempo
  marker is the tempo at which it sounds in the mix. With this Spinning310 lasts 47:33 (original 47:34; previously
  47:04). Double-click a BPM on the tempo bar: it is typed right there.

## Still to find out (by experiment)

- When MixMeister labels a transition “Simple Custom” or “Beatmix Custom” (the playlist stores
  “No Transition” or “Beatmix 8”).
- Playback order of segments reordered by hand (Spinning310, track 3).
- Major keys in the catalog (all keys in the current library are minor).
- AIR parameter scales (except AIR Phaser Rate): today they are mapped by knob position.
- Exact anchors of the Simple and No Transition presets.

## Build (on the Mac, Terminal)

```bash
cd ~/dev/mm8/mmstudio-next
swift build -c release && app/bundle.sh
open "build/MixMeister 8.app"
```
