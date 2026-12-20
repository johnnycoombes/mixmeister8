// mmn/audio.hpp — audio buffers, file read and write.
#pragma once
#include <cstddef>
#include <span>
#include <string>
#include <vector>

namespace mmn {

/// Planar float32 audio at the file's native sample rate.
struct Buffer {
    int sample_rate = 0;
    std::vector<std::vector<float>> ch;  ///< one vector per channel, all the same length

    [[nodiscard]] int channels() const noexcept { return static_cast<int>(ch.size()); }
    [[nodiscard]] std::size_t frames() const noexcept { return ch.empty() ? 0 : ch[0].size(); }
    [[nodiscard]] double seconds() const noexcept {
        return sample_rate > 0 ? static_cast<double>(frames()) / sample_rate : 0.0;
    }
};

/// Reads MP3 or WAV (PCM 16/24/32-bit or float32); on macOS also M4A/AAC/ALAC, AIFF, and FLAC
/// with the system decoder. Decides by content, not by extension.
/// Throws std::runtime_error if it cannot.
Buffer read_audio(const std::string& path);

/// Samples to add to a decoder's timeline to land on MixMeister 7.8's
/// (where its playlist marks and .mxm files sit). `system_decoder`: Core Audio
/// (AVAudioFile); otherwise the read_audio decoder, which already decodes onto the original timeline (→ 0).
/// Only MP3s differ (see audio.cpp).
long mixmeister_offset_frames(const std::string& path, bool system_decoder);

/// Writes 16-bit PCM WAV, clipped to [-1, 1].
void write_wav16(const std::string& path, const Buffer& b);

/// Average of the channels.
std::vector<float> to_mono(const Buffer& b);

/// Windowed-sinc resampling (Kaiser), linear phase. Preserves duration:
/// the output is round(n * to / from) samples long.
std::vector<float> resample(std::span<const float> x, int from_rate, int to_rate);

}  // namespace mmn
