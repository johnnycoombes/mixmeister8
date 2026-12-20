// mmn/stretch.hpp — tempo change without pitch change (WSOLA) driven by a time map.
#pragma once
#include "mmn/audio.hpp"

#include <functional>

namespace mmn {

/// Time map: for an output instant (s), the original instant (s) that should
/// sound. Monotonically increasing. The local slope is the speed (1.05 = 5% faster).
using TimeMap = std::function<double(double)>;

struct StretchOptions {
    double frame_s = 0.040;      ///< analysis window (~40 ms)
    double tolerance_s = 0.012;  ///< search for the best continuation (±12 ms)
};

/// WSOLA: `frame_s` segments with 50% overlap and a Hann window; each segment is taken near
/// map(t) where it best continues the previous waveform. Position does not accumulate
/// drift: it is always anchored to map(t), with maximum error `tolerance_s`.
/// Returns `out_seconds` of audio with the channels and sample rate of `in`.
Buffer stretch(const Buffer& in, const TimeMap& map, double out_seconds, const StretchOptions& opt = {});

/// Shortcut: constant speed (1.0 = same; 1.1 = 10% faster and shorter).
Buffer stretch_constant(const Buffer& in, double speed, const StretchOptions& opt = {});

}  // namespace mmn
