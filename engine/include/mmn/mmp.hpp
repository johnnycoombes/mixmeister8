// mmn/mmp.hpp — MixMeister playlists (.mmp, RIFF "MXMP"): lossless read and write.
//
// Format studied for interoperability (Directive 2009/24/EC, art. 6) by observing files
// saved by MixMeister; full specification in docs/spec/mmp.md. Two layers:
//
//   1. `Riff`: the chunk tree as-is. Reading and writing back without touching anything yields the same
//      file byte for byte (checked against 627 real playlists from 2008 to 2026).
//   2. `Playlist`: what it means — tracks, segments, markers, tempo, effects. Each piece
//      keeps its original bytes and only rewrites the fields that change, so what we still
//      do not understand survives an edit.
#pragma once
#include <array>
#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace mmn {

// ---------------------------------------------------------------- layer 1: RIFF tree ----------

struct RiffChunk {
    std::string id;                      ///< "TRKH", "LIST"…
    std::string type;                    ///< LIST/RIFF only: "TRKI", "MXMP"…
    std::vector<std::uint8_t> data;      ///< leaves only
    std::vector<RiffChunk> children;     ///< LIST/RIFF only
    bool is_list() const { return id == "LIST" || id == "RIFF"; }
    const RiffChunk* find(const std::string& id_or_type) const;
};

/// Throws std::runtime_error if the file is not well-formed RIFF.
RiffChunk parse_riff(const std::vector<std::uint8_t>& bytes);
std::vector<std::uint8_t> serialize_riff(const RiffChunk& root);

std::vector<std::uint8_t> read_file(const std::string& path);
void write_file(const std::string& path, const std::vector<std::uint8_t>& bytes);

/// UTF-16LE with trailing zero ⇄ UTF-8.
std::string from_utf16(const std::vector<std::uint8_t>& d, std::size_t off = 0, std::size_t len = SIZE_MAX);
std::vector<std::uint8_t> to_utf16(const std::string& utf8);

// ---------------------------------------------------------------- layer 2: meaning ---------

/// Marker types (TRKM, field +4). Confirmed by adding each one in MixMeister and comparing.
enum MarkerType : std::uint32_t {
    kIntroAnchor = 0x00000001,      ///< intro anchor (where the mix with the previous track starts)
    kOutroAnchor = 0x00000002,      ///< outro anchor
    kAutoVolumeIn = 0x00000080,     ///< volume set by the default mix (in)
    kAutoVolume = 0x00000100,       ///< volume set by the default mix (fade-out)
    kVolume = 0x00008000,           ///< Add Volume Marker (dB)
    kTreble = 0x00010000,           ///< Add Treble Marker (dB)
    kMidrange = 0x00020000,         ///< Add Midrange Marker (dB)
    kBass = 0x00040000,             ///< Add Bass Marker (dB)
    kTempo = 0x01000000,            ///< Add Tempo Marker (BPM)
    kOriginalTempo = 0x02000000,    ///< Add Original Tempo Marker (BPM)
    kLabel = 0x04000000,            ///< Add Label Marker (text)
    kEffectParam = 0x08000000,      ///< Add Effects Parameter Marker
    kMeasure = 0x10000000,          ///< Beat Slicer bar marker
    kLoopStart = 0x40000000,        ///< Add Loop Start Marker
    kLoopEnd = 0x80000000,          ///< Add Loop End Marker
};
const char* marker_name(std::uint32_t type);

struct Marker {
    std::uint32_t type = 0;
    std::int64_t pos_us = 0;        ///< microseconds in the original audio
    std::uint32_t flag = 0;         ///< +16 (0/1); for volume/EQ, 1 = point already adjusted by the user
    float value = 0;                ///< dB, BPM… depending on the type
    std::string label;              ///< kLabel only
    std::vector<std::uint8_t> raw;  ///< original bytes (empty if new)
    std::vector<std::uint8_t> encode() const;
    static Marker decode(const std::vector<std::uint8_t>& d);
};

/// Track segment (TRKS). A track starts with one; “Split Segment at Cursor” splits it in two.
struct Segment {
    bool reversed = false;          ///< “Reverse”: played from src_end toward src_start
    std::uint32_t kind = 1;         ///< 1 main track, 2 overlay (carries the fields below)
    std::int64_t src_start_us = 0, src_end_us = 0;
    std::int64_t anchor_us = 0;     ///< start point: src_start, or src_end if reversed
    // Overlays only (52 bytes):
    std::int32_t overlay_measure = 0;  ///< mix bar where it lands
    float overlay_fraction = 0;        ///< fraction of a bar
    double overlay_rate = 1.0;
    std::vector<std::uint8_t> raw;
    std::vector<std::uint8_t> encode() const;
    static Segment decode(const std::vector<std::uint8_t>& d);
};

/// VST effect of a track or of the master (EFXT).
struct Effect {
    std::uint32_t plugin_id = 0;    ///< 4-character VST identifier
    std::uint32_t slot = 0;         ///< +20
    std::uint32_t flags = 0;        ///< +24
    std::vector<float> params;      ///< normalized values 0..1
    std::string name;
    std::vector<std::uint8_t> raw;
    std::string plugin_code() const;  ///< "NdrV"… readable
    std::vector<std::uint8_t> encode() const;
    static Effect decode(const std::vector<std::uint8_t>& d);
};

struct PlaylistTrack {
    std::string path;               ///< stored path (Windows or Mac, as-is)
    std::string transition_in, transition_out;  ///< empty if there is no TRSI/TRSO
    bool has_transition_in = false, has_transition_out = false;
    std::array<std::uint8_t, 16> file_id{};     ///< identifies the audio (= ZMUSICFILEID in the catalog)
    double bpm = 0;                 ///< TRKH +24 / 1000
    bool overlay = false;           ///< Track Settings → Overlay Track
    float key_semitones = 0;        ///< Track Settings → Key Adjustment
    /// TRKH +48/+52: effect (instance) and parameter whose Effects Parameter Markers are shown on the
    /// track (−2 = none; 0xFFF = Enable/Bypass). Checked: when an effect is added MixMeister sets
    /// its instance and 0xFFF; on 10,473 tracks without effects it is −2.
    std::int32_t fx_view_slot = -2;
    std::uint32_t fx_view_param = 0;
    /// TRKH +38: track mix style (0x22 beatmix, 0x11 simple; Preset - Simple experiment).
    std::uint16_t mix_style = 0x22;
    std::vector<std::uint8_t> header_raw;  ///< full TRKH (56 bytes)

    // Original tempo map (TKTM): bar duration and Beat Slicer markers.
    std::int64_t bar_us = 0;        ///< TKTH: microseconds per bar; BPM = 240e6 / bar_us
    std::vector<Marker> beat_markers;
    std::vector<Segment> source_segments;  ///< TRKS of TKTM (the whole track)
    std::vector<bool> tempo_order;  ///< order read in TKTM (true = TRKS); kept when writing

    std::vector<Effect> effects;    ///< TKEL
    // Mix layer (TKLY): markers and segments, in the order they were stored.
    struct LayerItem { bool is_segment; Marker marker; Segment segment; };
    std::vector<LayerItem> layer;

    double original_bpm() const { return bar_us > 0 ? 240e6 / static_cast<double>(bar_us) : 0; }
    std::vector<Marker> markers(std::uint32_t type) const;
    std::vector<Segment> segments() const;
};

struct Playlist {
    std::vector<PlaylistTrack> tracks;
    float master_gain_db = 0;              ///< GBIN
    std::vector<Effect> master_effects;    ///< GLBL/EFXT
    std::array<std::uint32_t, 2> version{0x00070000, 0x00040001};  ///< MMVR (the one 7.8 writes)
    RiffChunk source;                      ///< tree as read: uninterpreted data is kept from here
};

Playlist read_playlist(const std::string& path);
Playlist parse_playlist(const std::vector<std::uint8_t>& bytes);
/// Rebuilds the file from the model. With no model changes, the output is identical to what was read.
std::vector<std::uint8_t> serialize_playlist(const Playlist& p);
void write_playlist(const std::string& path, const Playlist& p);

// ---------------------------------------------------------------- Tweaks ---------------------
// A Tweak (ZTRACKPRESET.ZTRACKPRESETDATA in the library) is RIFF "MMDM" with the track content
// as it appears in the playlist (TRKH, TRKF, TRSI/TRSO, TKTM, TKEL, TKLY) and, after that, the
// TKLY markers and segments again as loose chunks. Effects are renumbered from 2 (with their markers and
// TRKH +48). Checked with a Tweak saved by MixMeister 7.8 (docs/spec/mmp.md).
std::vector<std::uint8_t> encode_tweak(PlaylistTrack t);
PlaylistTrack decode_tweak(const std::vector<std::uint8_t>& bytes);
/// Changes the instance numbers of the track's effects (`map[old] = new`) in the EFXT chunks,
/// in their Effects Parameter Markers, and in TRKH +48.
void renumber_effects(PlaylistTrack& t, const std::vector<std::pair<std::uint32_t, std::uint32_t>>& map);

// ---------------------------------------------------------------- compatibility --------------

struct MmpTrack {
    std::string path;
    std::string transition_in, transition_out;
    std::array<std::uint8_t, 16> hash{};
    std::size_t tempo_markers = 0;
};
/// Per-track summary (for session rendering). Throws std::runtime_error if it is not RIFF/MXMP.
std::vector<MmpTrack> read_mmp(const std::string& path);

/// Finds a track's audio even if the stored path no longer exists (another machine, another
/// disk, Windows): first the path as-is; otherwise the same file name (case-insensitive)
/// inside `search_dirs`, recursively. Empty if it is not found.
std::string resolve_track(const std::string& stored, const std::vector<std::string>& search_dirs);

}  // namespace mmn
