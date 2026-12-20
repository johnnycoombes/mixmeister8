// mmn/mix.hpp — transition between two tracks, locked to beat and bar.
#pragma once
#include "mmn/analysis.hpp"
#include "mmn/audio.hpp"

#include <vector>

namespace mmn {

/// What the mixer needs from each track.
struct Track {
    Buffer audio;
    BeatGrid grid;
    MixWindows windows;
};

/// Analyzes a track read from disk (rhythm + windows).
Track load_track(const std::string& path);

struct TransitionInfo {
    double start_s = 0;      ///< output instant where the overlap starts
    double length_s = 0;     ///< overlap duration
    double total_s = 0;      ///< total mix duration
    double bpm_from = 0, bpm_to = 0;
};

/// A session: each track enters through its entry window while the previous one leaves through its
/// exit window (same rules as render_transition), all on a single timeline.
/// `marks` receives, per track, the output instant where it starts sounding.
struct SessionInfo {
    std::vector<double> starts;          ///< per track: start in the mix (s)
    std::vector<TransitionInfo> joins;   ///< per transition
    double total_s = 0;
};
Buffer render_session(const std::vector<Track>& tracks, SessionInfo* info = nullptr);

/// A plays at its tempo until the start of its exit window. During `phrase` beats, A (its
/// exit window) and B (its entry window) play together, beat for beat, with
/// tempo on a linear ramp from A to B and constant-power crossfade. After that B continues at its
/// tempo. The output is at A's sample rate (B is resampled if needed).
Buffer render_transition(const Track& a, const Track& b, TransitionInfo* info = nullptr);

}  // namespace mmn
