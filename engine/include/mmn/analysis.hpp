// mmn/analysis.hpp — rhythmic analysis: novelty, tempo, grid, and bar.
#pragma once
#include <array>
#include <cstddef>
#include <span>
#include <vector>

namespace mmn {

/// Onset (novelty) envelope. value[t] corresponds to instant time(t).
struct OnsetEnvelope {
    double hop_s = 0;        ///< seconds between samples
    double offset_s = 0;     ///< instant of sample 0 of `full`
    double low_offset_s = 0; ///< instant of sample 0 of `low` (bass responds earlier)
    std::vector<float> full; ///< full band, normalized to max 1
    std::vector<float> low;  ///< bass (< 150 Hz), normalized to max 1
    /// Log spectrum in logarithmic bands (30 Hz - 8 kHz), one row per frame: bands[t*n_bands + b].
    /// Used to measure timbre/harmony changes between beats (bar, structure).
    std::size_t n_bands = 0;
    std::vector<float> bands;
    double frame_offset_s = 0;  ///< instant of frame 0 of `bands`
    [[nodiscard]] double time(std::size_t t) const { return offset_s + static_cast<double>(t) * hop_s; }
    [[nodiscard]] double duration() const { return full.empty() ? 0.0 : time(full.size() - 1); }
};

OnsetEnvelope onset_envelope(std::span<const float> mono, int sample_rate);

struct TempoCandidate {
    double bpm = 0;
    double score = 0;   ///< evidence without prior
    double weighted = 0; ///< evidence × metric-level prior
};

struct TempoOptions {
    double min_bpm = 60, max_bpm = 200;
    double prior_center_bpm = 120;   ///< no longer used by the metric level (learned rule); kept for anyone who wants it
    double prior_sigma_oct = 0.5;    ///< prior width, in octaves
    /// MixMeister reading range: the final tempo is folded by octaves into [fold_min, fold_max).
    /// On 4175 tracks with their .mxm, MixMeister never reports less than 82 BPM and only 7 go above 162
    /// (a DnB at 174 is read as 87). Folding raises level accuracy from 96.9% to 98.0%.
    /// fold_max_bpm = 0 disables it ("real" tempo, unfolded).
    double fold_min_bpm = 80, fold_max_bpm = 166;
};

/// Global tempo candidates sorted by `weighted`, descending.
std::vector<TempoCandidate> tempo_candidates(const OnsetEnvelope& env, const TempoOptions& opt = {});

/// Constant-tempo grid.
struct BeatGrid {
    double bpm = 0;
    double first_beat_s = 0;   ///< first beat >= 0
    int downbeat = 0;          ///< index (0-3) of the beat that opens the bar, from the sound (learned rule)
    long first_sounding_beat = 0;  ///< index of the first sounding beat (bar 1)
    long last_sounding_beat = 0;   ///< index of the last sounding beat
    double confidence = 0;     ///< peak versus background, 0 = no pulse
    [[nodiscard]] double period() const { return 60.0 / bpm; }
    [[nodiscard]] double beat_time(long k) const { return first_beat_s + static_cast<double>(k) * period(); }
};

/// Phase features of a grid (t0, period P), averages over all of its beats:
/// [0-3] attack in sub-bass (30-90 Hz), bass (90-250), mids (250-2k), treble (2k-8k);
/// [4-7] decay in those same bands (level at +30 ms minus level at +150 ms).
std::array<double, 8> phase_features(const OnsetEnvelope& env, double t0, double period);

/// On-beat versus off-beat score: positive if the grid at t0 is on the beat.
double phase_score(const OnsetEnvelope& env, double t0, double period);

/// Score of a grid versus the other three at a quarter-beat (the largest is chosen).
double quarter_score(const OnsetEnvelope& env, double t0, double period);

/// Bar features: for each position j = 0..3 (beat k with k % 4 == j on the grid),
/// means centered across positions of: [0-3] attack in sub-bass, bass, mids, treble;
/// [4] harmonic change (90 Hz-2 kHz, sustained part of the beat, only what appears);
/// [5] bar novelty (spectrum of the next 4 beats versus the previous 4);
/// [6] level jump between those two bars; [7] 1 if j is the first sounding beat.
constexpr std::size_t kBarFeatures = 8;
std::array<std::array<double, kBarFeatures>, 4> bar_features(const OnsetEnvelope& env, double first_beat_s,
                                                             double period, long first_sounding_beat);

/// Metric-level candidate (family T, 2T, T/2, 3T/2, 2T/3 of the best tempo) with its features:
/// [0] log of pulse strength under each beat; [1] strength at the half-beat versus
/// the beat; [2] log of grid coherence versus that of the best candidate;
/// [3] x = log2(bpm/120); [4] x²; [5] log of the bass pulse.
constexpr std::size_t kLevelFeatures = 6;
struct LevelCandidate {
    double bpm = 0;
    std::array<double, kLevelFeatures> f{};
};
std::vector<LevelCandidate> level_candidates(const OnsetEnvelope& env, const std::vector<TempoCandidate>& cands,
                                             const TempoOptions& opt = {});

/// Refines period and phase around `bpm0` by phase coherence over the whole track.
BeatGrid refine_grid(const OnsetEnvelope& env, double bpm0);

/// Mix windows in phrases of `phrase` beats (8 bars = 32), as MixMeister:
/// the entry starts on the first sounding bar; the exit ends on the last whole
/// phrase (counted from the entry) that fits before the track stops sounding, + 4 beats.
/// Against the library .mxm files (195 tracks): exact entry 60% (±1 bar: 88%);
/// exact exit 77%.
struct MixWindows {
    long entry_beat = 0;   ///< beat index where the entry window starts
    long exit_beat = 0;    ///< beat index where the exit window starts
    int phrase = 32;       ///< length of each window, in beats
};
MixWindows mix_windows(const BeatGrid& g, int phrase = 32);

/// Everything together: envelope → candidates → grid → bar.
struct RhythmAnalysis {
    OnsetEnvelope env;
    std::vector<TempoCandidate> candidates;
    BeatGrid grid;
};
RhythmAnalysis analyze_rhythm(std::span<const float> mono, int sample_rate, const TempoOptions& opt = {});

}  // namespace mmn
