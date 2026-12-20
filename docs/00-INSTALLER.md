# The MixMeister Studio 7.8 installer, opened

Source: `MixMeister Studio.pkg` (143.6 MB). Extracted with `tools/xar_extract.py` +
`gzip | cpio`; nibs with REA 6.7 (`decode-interface-builder`); binary inventoried
with REA + Ghidra 12.1.4. All reproducible with `tools/extraer.sh`.

## The package

| Item | Value |
|---|---|
| Format | xar “flat package”, made with *Packages* 1.2.10 |
| Components | one: `com.mixmeister.pkg.MixMeisterStudio` v7.8, installs to `/` as root |
| Required architecture | `hostArchitectures="x86_64"` |
| Installed size | 297 136 582 bytes, 150 files (204 entries including folders) |
| Pre/postinstall scripts | **none** (the `Scripts` archive is an empty cpio) |
| Main binary | identical to the `.app` you already have (SHA-256 `f0dffccf4d9fae16…`) |

Installing does nothing more than copy `MixMeister Studio.app` to `/Applications`.
What the program needs (`Library/Application Support/MixMeister` folder,
Core Data catalog) it creates itself on launch.

## What it contains

| Block | Size | What it is |
|---|---|---|
| 7 VST2 “AIR” effects (Delay, Distortion, Filter Gate, Flanger, Fuzz-Wah, Non-Lin Reverb, Phaser) | 246.2 MB · **82.9%** | inMusic/AIR plug-ins, universal x86_64+arm64 binaries. Licensed; not reused |
| `MixMeister Studio` binary | 7.2 MB | Mach-O **x86_64 only**. 2 793 functions, 5 663 strings, 121 Objective-C classes, C++ (libc++) |
| PACE Eden 5.8.1 | ~0.5 MB | `__Pace_Eden.bundle`, `PlugIns/__Pace_Eden/libWrapHelper.dylib`, `wraptool.winfo`, activation screens. **Out of scope** |
| Skins | 15.5 MB | `skin`, `skinactive`, `skindisabled`, `skindown`, `skinhover` (BMP 3.1 MB each), `knobstrip`, 4 controller sets (*mixmeister/omni/stealth/total control*) |
| 11 demo MP3s + `sample playlist.mmp` | 14.5 MB | Test corpus already used by mm2027 |
| Interface | 30 nibs (26 dialogs + MainMenu in 3 variants) | See `spec/ui-nibs.md` |
| Data | | `FactoryDefaults.plist`, `MmCatalog.mom`, `transitions.xml` (13 transitions), `miditemplates.xml`, `MetHigh/MetLow.wav` (metronome), `watermark.raw` (demo watermark) |
| Manual | 132 p. | `MMFusionForMac.pdf` — it is the **Fusion** one (2009): Studio and Fusion are the same code with a different icon, splash, and limits |

## How it was built (Info.plist)

Xcode 13.1, macOS 12.0 SDK, build machine macOS 12.4 (21F79), minimum
macOS 10.11. `NSRequiresAquaSystemAppearance = YES`: it does not support dark mode.
A single document type: `.mmp` (“MixMeister Playlist”, Editor role).

## Why it has no future as-is

It links 23 libraries. The ones that condemn it:

| Dependency | Problem | Substitute in the new project |
|---|---|---|
| x86_64-only binary | Lives on Rosetta 2, and **macOS 27 is the last version with Rosetta for Intel apps** | Native arm64 build (+ optional x86_64) |
| `QTKit` | API retired years ago | `AVFoundation` |
| `Carbon` | Legacy API | AppKit / SwiftUI |
| `ScriptingBridge` (iTunes) | iTunes no longer exists | Import from Apple Music (XML) and from rekordbox |
| VST2 | Steinberg retired the VST2 SDK | AUv3 (and built-in effects) |
| `DiscRecording` | Burning audio CDs: residual | Low priority |
| PACE Eden | DRM tied to a service that no longer sells | None: the new project is yours |

## What was done and what was not

Metadata, resources, and data files of the package were read (nibs, plists,
Core Data model, strings, manual) and the class and library table of the binary.
Code was **not** decompiled and nothing of PACE was touched. See “Legal boundary” in the
README.
