# Functional map — what MixMeister Studio does and what has to be built

Each function comes from three crossed sources: the **manual** (chapter), the
**interface** (menu / action selector in the nibs, `spec/ui-nibs.md`), and the
**classes** of the binary. The last column says where it stands today in `mm2027`, the
prior in-house work that can serve as an engine.


## Status in the new engine (`engine/`) — 20-10-2026

The new engine is written from scratch (decision of 20-10-2026) and does not reuse mm2027. The
“mm2027” column of the tables below remains as historical reference; what the
new engine already covers, measured:

| Original function | New engine |
|---|---|
| BPM / grid / bar analysis | ✅ 98.6% level, 86% phase, 79% bar (212 tracks) |
| Key and keycode | ✅ MIREX 0.652 (GiantSteps), Camelot notation |
| Intro / outro anchors (mix windows) | ✅ 8-bar phrases, like MixMeister |
| Default mix: square transition with tempo ramp | ✅ constant-power crossfade (the rest of the 13 types in `transitions.xml` still missing) |
| Tempo change without pitch change | ✅ WSOLA |
| Open `.mmp` sessions | ✅ reading; writing `.mmp` pending |
| Locate missing files | ✅ by name in the indicated folders |
| Export the mix to WAV with CUE | ✅ |
| Read M4A/AAC | ✅ on macOS |
| Live playback, interface, effects, MIDI, categories | pending |

Legend: ✅ done in mm2027 · 🟡 partial · ❌ missing · ⛔ not replicated

## 1. Library

| Function | Action in the interface | Original class | mm2027 |
|---|---|---|---|
| Add files / folders | `addFilesToLibrary:` (AddMusicFilesToLibraryDlg) | AddMusicFilesController, MmLibrary | 🟡 reads the existing catalog and analyzes |
| BPM, grid, key, structure analysis | `ProfileWorkItem` queue | MmEngineManager, CProfileBuilder | ✅ validated: 98.0% level, 89.5% phase, 87.2% bar vs MixMeister (4175 tracks) |
| Selectable columns (21) and sort | `toggleTitle:` … `toggleUser2:` | CatalogDataSource | ✅ |
| Search | `searchTextDidChange:` | LibraryController | ✅ |
| Preview in the library | `catPreviewPlay:` / `catPreviewStop:` | LibraryController | 🟡 the selected track plays |
| Categories: create, delete, add, remove | `newCategory:` `deleteCategory:` `addToCategory:` `removeFromActiveCategory:` | CategoryDataSource, AddCategoryController | ❌ |
| Smart playlists | `smartPlaylist:` (SmartPlaylist.nib) | SmartPlaylistController | ❌ |
| Edit tags | `editTag:` (EditTagDlg, 31 KB: the largest dialog) | EditTagController | ❌ |
| Find similar / keycodes | `findSimilarTracks:` | — | ✅ `siguiente` |
| Import from iTunes | `importITunes:` | ImportITunesController, iTunesController | ❌ → Apple Music XML |
| Import / export library (.txt) | `importLibrary:` `exportLibrary:` | CatImporter | ❌ (exports to rekordbox ✅) |
| Clean up library / locate missing files | `cleanUpLibrary:` (FindFileErrorDlg) | FindFileErrorController | 🟡 `mm-reparar.sh` |
| Print library / playlist | `printLibrary:` `printPlaylist:` | — | ❌ |

## 2. Playlist (mix)

| Function | Action | Class | mm2027 |
|---|---|---|---|
| New / open / append / recent | `newPlayList:` `openPlayList:` `appendPlayList:` | PlaylistController | 🟡 reads `.mmp` |
| Save `.mmp` | `savePlayList:` `savePlayListAs:` | MmPlaylist | 🟡 saves in its own format (JSON); writing `.mmp` no |
| Per-track transition (13 types in `transitions.xml`, incl. Pause, Beatmix/Simple Custom) | TRANSITION column | TransitionComboDataSource | 🟡 verify that all 13 are present |
| Track settings (tempo, pitch, gain) | `adjustTrackSettings:` (TrackSettings.nib) | AdjustTrackSettingsController | 🟡 |
| *Tweaks* and *Quick Save Tweak* (per-track presets) | `tweaks:` `quickSaveTweak:` `trackPresets:` | TweaksController, TrackPreset entity | ❌ |
| Default mix | Preferences | MontagePreset | 🟡 |

## 3. Timeline

| Function | Action | Class | mm2027 |
|---|---|---|---|
| 2 / 4 / 6 / 8 strips, zoom, time or bar ruler | `view2Strips:`… `zoomIn:` `timelineRulerMeasuresAndBeats:` | MmTimeline, MmRuler | ✅ |
| Move overlap by dragging | segment handles | MmTimelineTrack | ✅ |
| Snap to beat, ½, ¼, ⅛, 1⁄16, 1/2/4/8 bars | `snapToBeat:` … `snapTo8Measures:` | — | 🟡 bar only |
| Intro / outro anchors | IDS_TOOLTIP_INTROSPROC/OUTROSPROC | — | ✅ mix windows |
| Volume / treble / midrange / bass automation with several points | `addVolumeMarker:` `addTrebleMarker:` `addMidrangeMarker:` `addBassMarker:` | MmTrackCtrlView | ❌ today one level per track |
| Effect parameter markers | `addEffectsParameterMarker:` | MmEfxCtrlMod | ❌ |
| 1/2/4/8 loops | strip buttons | — | ✅ |
| Free loop start / end markers | `addLoopStartMarker:` `addLoopEndMarker:` | — | ❌ |
| Split segment, crop / extend | `splitSegmentAtCursor:` | — | ❌ |
| Reverse (play backwards) | `reverse:` | — | ❌ |
| Track solo | Solo button | — | ❌ |
| Tempo markers, original tempo, drag tempo | `rulerAddTempoMarker:` `dragTempo:` `pushTempo:` | — | ❌ (automatic curve ✅) |
| Change key | TrackSettings | — | ❌ |
| Synced overlay tracks | manual ch. “Primary and Overlay tracks” | — | ❌ |
| Labels on the timeline | `addLabelMarker:` | MmRulerLabel | ❌ |
| Undo / redo | `undo:` `redo:` | — | 🟡 |

## 4. Beat Slicer (Song Slicer)

| Function | Action | mm2027 |
|---|---|---|
| View grid, phrases, windows | `viewSongSlicer:` | ✅ |
| Correct phase, tempo, ÷2 ×2, bar, metronome | `addMeasureStartMarker:` `deleteAllMeasureMarkers:` | ✅ |

## 5. Effects

| Function | Action | Class | mm2027 |
|---|---|---|---|
| Per-track and master effects rack | `viewEffectsRack:` | MmEffectsRackView, MmEfxCtrl | ❌ → AUv3 |
| List of available effects | `viewEffects:` | MmEffectsList, EfxPluginDataSource | ❌ |
| Compressor / normalize volume between tracks | manual ch. “compressor” | — | ❌ |
| Sound effects | — | MmSoundEffectsController | ❌ |

## 6. Outputs

| Function | Action | mm2027 |
|---|---|---|
| Export to file (WAV) with CUE and M3U | `exportPlaylistToFile:` (SavePlaylistAudio.nib) | ✅ |
| Export to MP3 / AAC | same, “File Format” | ❌ |
| Export to iTunes / *Mobile Mix* / device | `exportPlaylistToDevice:` `exportPlaylistAsMobileMix:` | ⛔ obsolete → “Share” |
| Burn CD | `burnCD:` (CdBurnerDlg) | ❌ low priority |

## 7. Live

| Function | Action | Class | mm2027 |
|---|---|---|---|
| Play the mix live | `playPause:` `stop:` | MmEngineManager | ✅ |
| Dual output: master + headphones | StudioOutputConfigurationDlg, OutputConfigurationDlg | — | ❌ |
| *Mix Now*, stop and cue next, set next | `mixNow:` `mixPerformanceNow:` `stopAndCueNext:` `setAsNextPerformanceTrack:` | — | ❌ |
| Jog forward / backward, previous / next track | `jogForward:` `jogBackward:` `nextTrack:` `previousTrack:` | — | 🟡 |
| Show already performed tracks | `showPerformedTracks:` | — | ❌ |
| MIDI controllers and *MIDI learn* (`miditemplates.xml`) | PrefMidiController | MIDIConfigurationController | ❌ |
| VU meter, volume, and 3-band EQ per track | — | MmVuMeter | ✅ |

## 8. System

| Function | mm2027 |
|---|---|
| Preferences: Library, MIDI, Music Files, Playlist, *Plot files* | 🟡 |
| Dark mode, Retina, Apple Silicon | ✅ |
| Registration, “Buy Now”, check for updates, PACE, demo watermark | ⛔ |

## Count

| | ✅ | 🟡 | ❌ | ⛔ |
|---|---|---|---|---|
| Functions (56) | 14 | 12 | 27 | 3 |

The bulk that is still missing, in order of impact for a DJ: **automation with
several points**, **segments (split / crop / reverse / solo)**,
**live with dual output and Mix Now**, **AUv3 effects**, **categories and smart
playlists**, **export to MP3/AAC**, **MIDI**.
