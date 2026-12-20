// mmn/dsp.hpp — FFT, windows, and spectrogram.
#pragma once
#include <complex>
#include <cstddef>
#include <memory>
#include <span>
#include <vector>

namespace mmn {

using cfloat = std::complex<float>;

/// Iterative radix-2 FFT. Size a power of two. Unnormalized in either direction.
/// real_forward uses an internal buffer: an Fft object must not be used from two threads at once.
class Fft {
public:
    explicit Fft(std::size_t n);
    [[nodiscard]] std::size_t size() const noexcept { return n_; }
    void forward(std::span<cfloat> x) const;   ///< in place, exp(-i...)
    void inverse(std::span<cfloat> x) const;   ///< in place, exp(+i...), without dividing by n
    /// Transform of a real signal of n samples: n/2+1 bins.
    void real_forward(std::span<const float> in, std::span<cfloat> out) const;

private:
    void run(std::span<cfloat> x, bool inv) const;
    std::size_t n_;
    std::vector<cfloat> tw_;           // twiddles of size n
    std::vector<std::size_t> rev_;     // bit-reversal permutation for n
    std::vector<cfloat> tw_real_;      // real post-process twiddles (n)
    std::vector<std::size_t> rev_h_;   // permutation for n/2
    std::vector<cfloat> tw_h_;         // twiddles for n/2
    mutable std::vector<cfloat> scratch_;  // real_forward buffer
    struct Native;                         // on macOS, vDSP (Accelerate): the system FFT
    std::shared_ptr<Native> native_;
};

/// Periodic Hann window.
std::vector<float> hann(std::size_t n);

/// Magnitude spectrogram: frames × (n_fft/2+1). Frame t starts at t*hop
/// (zero-padded by n_fft/2 in front to center the frame on t*hop).
struct Spectrogram {
    std::size_t n_fft = 0, hop = 0, bins = 0, frames = 0;
    int sample_rate = 0;
    std::vector<float> mag;  ///< row t: mag[t*bins + k]
    [[nodiscard]] const float* row(std::size_t t) const { return &mag[t * bins]; }
    [[nodiscard]] double frame_time(std::size_t t) const { return static_cast<double>(t * hop) / sample_rate; }
};
Spectrogram stft_mag(std::span<const float> x, int sample_rate, std::size_t n_fft, std::size_t hop);

}  // namespace mmn
