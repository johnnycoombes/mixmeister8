// mmn/key.hpp — global key: chromagram, profiles, and Camelot notation.
#pragma once
#include <array>
#include <span>
#include <string>

namespace mmn {

using Chroma = std::array<double, 12>;  ///< energy per pitch class, C = 0 … B = 11

/// Mean chromagram of the whole track. FFT of ~186 ms, 65 Hz - 4 kHz, log amplitude, each
/// bin split between the two nearest pitch classes (A4 = 440 Hz). Normalized to
/// max 1.
Chroma chromagram(std::span<const float> mono, int sample_rate);

/// Key profiles: weight of each degree (0 = tonic) in major and in minor.
struct KeyProfiles {
    Chroma major{}, minor{};
};
KeyProfiles profiles_krumhansl();  ///< Krumhansl & Kessler (1982)
KeyProfiles profiles_temperley();  ///< Temperley (1999)
KeyProfiles profiles_giantsteps(); ///< learned from GiantSteps Key (electronic music)
KeyProfiles profiles_default();    ///< the ones the engine uses: profiles_giantsteps()

struct Key {
    int tonic = 0;        ///< 0 = C … 11 = B
    bool minor = false;
    double score = 0;     ///< correlation with the winning profile
    double margin = 0;    ///< lead over the second key: confidence
    [[nodiscard]] std::string name() const;     ///< "A minor", "F# major"
    [[nodiscard]] std::string camelot() const;  ///< "8A", "2B"
};

/// Key by correlating the chromagram with the 24 rotated profiles.
Key estimate_key(const Chroma& c, const KeyProfiles& p = profiles_default());

/// Parses "C minor", "F# major", "Bb minor"… (GiantSteps format). tonic = -1 if it cannot.
Key parse_key(const std::string& s);

/// MIREX score: 1 equal; 0.5 fifth (same mode, ±7 semitones); 0.3 relative; 0.2 parallel.
double mirex_score(const Key& estimated, const Key& reference);

}  // namespace mmn
