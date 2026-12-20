// mmn/mxm.hpp — reader for MixMeister's analysis cache (.mxm, RIFF "MXM6").
// Read-only, for interoperability: recover the old analysis and measure against it.
#pragma once
#include <cstdint>
#include <optional>
#include <string>
#include <vector>

namespace mmn {

struct MxmProfile {
    std::uint32_t version = 0;
    std::uint32_t sample_rate = 0;  ///< time base of ALL positions in the profile
    float bpm = 0;
    float confidence = 0;
    std::uint64_t region_begin = 0, region_end = 0, total_samples = 0;
    std::uint32_t bitrate = 0;
    int counter_width = 0;          ///< 4 or 8: the two variants MixMeister wrote
    std::vector<std::vector<std::uint64_t>> arrays;  ///< [0] in, [1] out, [2] clock, [3] mix points
    [[nodiscard]] double seconds(std::uint64_t s) const { return sample_rate ? static_cast<double>(s) / sample_rate : 0; }
};

struct Mxm {
    std::uint32_t format_version = 0;
    std::uint32_t info_rate = 0;
    std::uint64_t info_samples = 0;
    std::optional<MxmProfile> prof;
    std::vector<std::string> chunks;  ///< identifiers in order of appearance
    [[nodiscard]] double duration_s() const { return info_rate ? static_cast<double>(info_samples) / info_rate : 0; }
};

/// Throws std::runtime_error if the file is not RIFF/MXM6.
Mxm read_mxm(const std::string& path);

}  // namespace mmn
