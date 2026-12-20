# MixMeister catalog (library) — specification

Where it is, on a Mac with MixMeister Studio 7.8:

```
~/Library/Application Support/MixMeister Technology/MixMeister Engine Studio 7/catalog.mdb
```

(Fusion: `MixMeister Engine 7`.) It is a **Core Data SQLite** database (WAL mode: it comes with
`catalog.mdb-wal` and `catalog.mdb-shm`). The model is in `core-data.md`. MixMeister 8 reads it
read-only from a copy made with SQLite’s backup API, which includes pending
WAL data, so it never touches the original database.

## ZCATALOG — one row per music file

| Column | Meaning | Example / rule |
|---|---|---|
| Z_PK, ZCATALOGID | identifier | |
| ZFILENAME | full path | `/Users/…/CD/001/Alexia -Summer is Crazy-.mp3` |
| ZMUSICFILEID | **audio identifier**, 16 bytes in hex | same as `TRKH+8` of `.mmp` playlists |
| ZSONGTITLE, ZARTISTNAME, ZALBUMNAME, ZGENRE, ZCOMPOSER, ZLABEL, ZCOMMENTS, ZYEAR, ZUSER1, ZUSER2 | tags | library columns |
| ZTRACKNUMBER, ZRATING | track number, rating (0-5) | |
| ZBPM | tempo (float) | 137.0957 |
| ZBEATCOUNT | “Number of Beats in Music File” (Edit Tag) | 0 = automatic |
| ZKEY | note: 0 = C, 1 = C#, … 11 = B | 5 → F |
| ZKEYFLAGS | bit 0: key known | in this library all detected keys are shown as minor (F m, F#m, A m) |
| ZSAMPLECOUNT, ZSAMPLERATE | duration in samples | 10 732 032 / 44 100 = 4:03 |
| ZBITRATE | bits per second | 128 000 |
| ZFILETYPE | 1 = MP3 (the rest, pending) | |
| ZDATEADDED, ZFILELASTWRITTEN, ZLASTUPDATED | Core Data dates: seconds since 2001-01-01 | −63114076800 = “never” |
| ZDEFAULTTRACKPRESET | default Tweak (→ ZTRACKPRESET) | |
| ZPENDINGUPDATE, ZPENDINGDEFAULTMIXCLEAR | pending work | |
| ZTHUMBNAIL | thumbnail (BLOB) | |

## Other tables

- **ZCATEGORY** (ZCATEGORYNAME, ZCATEGORYGLOBALID) and **Z_1CATEGORY** (track ↔ category).
- **ZTRACKPRESET** — the *Tweaks*: ZTRACKPRESETNAME, ZTRACKPRESETDATA (BLOB), ZSMALLFINGERPRINT, ZCATALOG.
- **ZMONTAGEPRESET** — custom transitions: ZNAME, ZTRANSITIONID, ZTRANSITIONLENGTH, ZSTYLEID, ZFLAGS.
- **ZPROFILEWORKITEM** — analysis queue.

## Preferences

`~/Library/Preferences/com.mixmeister.MixMeisterStudio.plist`: order and width of each column of
the library and the playlist (`Catalog<Col>ColumnOrder/Width`, −1 = hidden), number of timeline
strips, grid snap type, output configuration, plots folder,
recent playlists, and splitter positions. MixMeister 8 imports them the first time to
start with the same layout.
