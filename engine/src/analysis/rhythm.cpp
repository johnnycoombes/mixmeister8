#ifdef __APPLE__
#include <Accelerate/Accelerate.h>
#endif
#include "mmn/analysis.hpp"

#include "mmn/dsp.hpp"

#include <algorithm>
#include <array>
#include <cmath>
#include <complex>
#include <numbers>
#include <numeric>

namespace mmn {
namespace {

constexpr double kTwoPi = 2.0 * std::numbers::pi;
/// Delay of the bass flux peak relative to the attack, as a fraction of the window.
/// Calibrated the same way as kOnsetLag (see onset_envelope).
constexpr double kLowOnsetLag = 0.38;
/// Margin by which the quarter-beat rule changes the chosen phase (cross-validation).
constexpr double kQuarterMargin = 0.25;

void normalize_max(std::vector<float>& v) {
    const float m = v.empty() ? 0.0f : *std::max_element(v.begin(), v.end());
    if (m > 0)
        for (auto& x : v) x /= m;
}

/// Subtracts the moving average (odd window `w`) and rectifies: keeps only what stands out.
void detrend(std::vector<float>& v, std::size_t w) {
    if (v.empty()) return;
    std::vector<double> pre(v.size() + 1, 0.0);
    for (std::size_t i = 0; i < v.size(); ++i) pre[i + 1] = pre[i] + v[i];
    std::vector<float> out(v.size());
    const std::size_t h = w / 2;
    for (std::size_t i = 0; i < v.size(); ++i) {
        const std::size_t a = i >= h ? i - h : 0, b = std::min(v.size(), i + h + 1);
        const double mean = (pre[b] - pre[a]) / static_cast<double>(b - a);
        out[i] = std::max(0.0f, static_cast<float>(v[i] - mean));
    }
    v.swap(out);
}

double interp(std::span<const float> v, double x) {
    if (x < 0) return 0;
    const auto i = static_cast<std::size_t>(x);
    if (i + 1 >= v.size()) return 0;
    const double f = x - static_cast<double>(i);
    return v[i] + f * (v[i + 1] - v[i]);
}

/// Biased autocorrelation up to `max_lag`, normalized by r[0].
std::vector<double> autocorr(std::span<const float> v, std::size_t max_lag) {
    std::vector<double> r(max_lag + 1, 0.0);
    // Via FFT: O(n log n).
    std::size_t n = 1;
    while (n < 2 * v.size()) n <<= 1;
    const Fft fft(n);
    std::vector<cfloat> x(n);
    const double mean = std::accumulate(v.begin(), v.end(), 0.0) / static_cast<double>(std::max<std::size_t>(1, v.size()));
    for (std::size_t i = 0; i < v.size(); ++i) x[i] = static_cast<float>(v[i] - mean);
    fft.forward(x);
    for (auto& c : x) c = std::norm(c);
    fft.inverse(x);
    const double r0 = x[0].real();
    if (r0 <= 0) return r;
    for (std::size_t k = 0; k <= max_lag && k < n; ++k) r[k] = x[k].real() / r0;
    return r;
}

/// Phase coherence of the envelope at frequency `f` (Hz): Σ env·e^{-i2πft}.
/// Hand-written complex arithmetic: std::complex<double>::operator*= checks infs and NaNs on every
/// product (__muldc3) and was a quarter of the analysis time.
std::complex<double> coherence(const OnsetEnvelope& e, double f) {
    double ar = 0, ai = 0;
    const double sr = std::cos(-kTwoPi * f * e.hop_s), si = std::sin(-kTwoPi * f * e.hop_s);
    double wr = std::cos(-kTwoPi * f * e.offset_s), wi = std::sin(-kTwoPi * f * e.offset_s);
    for (float x : e.full) {
        ar += x * wr, ai += x * wi;
        const double t = wr * sr - wi * si;
        wi = wr * si + wi * sr, wr = t;
    }
    return {ar, ai};
}

/// Score of a grid of period P: fundamental + eighths + sixteenths, in a single
/// pass (the 2nd and 4th harmonic twiddles are the square and fourth power of the 1st).
double grid_score(const OnsetEnvelope& e, double period) {
    const double f = 1.0 / period;
    double a1r = 0, a1i = 0, a2r = 0, a2i = 0, a4r = 0, a4i = 0;
    const double sr = std::cos(-kTwoPi * f * e.hop_s), si = std::sin(-kTwoPi * f * e.hop_s);
    double wr = std::cos(-kTwoPi * f * e.offset_s), wi = std::sin(-kTwoPi * f * e.offset_s);
    std::size_t n = 0;
    for (float x : e.full) {
        const double w2r = wr * wr - wi * wi, w2i = 2 * wr * wi;
        const double w4r = w2r * w2r - w2i * w2i, w4i = 2 * w2r * w2i;
        a1r += x * wr, a1i += x * wi;
        a2r += x * w2r, a2i += x * w2i;
        a4r += x * w4r, a4i += x * w4i;
        const double t = wr * sr - wi * si;
        wi = wr * si + wi * sr, wr = t;
        if ((++n & 4095) == 0) {  // no modulus drift on long tracks
            const double m = 1.0 / std::sqrt(wr * wr + wi * wi);
            wr *= m, wi *= m;
        }
    }
    return std::hypot(a1r, a1i) + 0.5 * std::hypot(a2r, a2i) + 0.25 * std::hypot(a4r, a4i);
}

}  // namespace

std::array<double, 8> phase_features(const OnsetEnvelope& e, double t0, double P) {
    std::array<double, 8> out{};
    const std::size_t nb = e.n_bands;
    if (!nb || P <= 0) return out;
    const std::size_t frames = e.bands.size() / nb;
    // Group of each band by its center frequency (log bands from 30 Hz to 8 kHz).
    std::vector<int> group(nb);
    std::array<int, 4> members{};
    for (std::size_t b = 0; b < nb; ++b) {
        const double lo = 30.0 * std::pow(8000.0 / 30.0, double(b) / double(nb));
        const double hi = 30.0 * std::pow(8000.0 / 30.0, double(b + 1) / double(nb));
        const double c = std::sqrt(lo * hi);
        group[b] = c < 90 ? 0 : c < 250 ? 1 : c < 2000 ? 2 : 3;
        ++members[group[b]];
    }
    auto B = [&](long f, std::size_t b) { return static_cast<double>(e.bands[static_cast<std::size_t>(f) * nb + b]); };
    long n = 0;
    std::array<double, 8> acc{};
    for (double t = std::fmod(t0, P); t + 0.2 < e.duration(); t += P) {
        const auto i = static_cast<long>(std::floor((t - e.frame_offset_s) / e.hop_s));
        const long f30 = std::lround((t + 0.030) / e.hop_s), f150 = std::lround((t + 0.150) / e.hop_s);
        if (i < 2 || f150 >= static_cast<long>(frames) || i + 2 >= static_cast<long>(frames)) continue;
        for (std::size_t b = 0; b < nb; ++b) {
            double flux = 0;  // maximum of the positive flux in ±1 frame
            for (long f = i - 1; f <= i + 2; ++f) flux = std::max(flux, B(f, b) - B(f - 1, b));
            acc[group[b]] += flux / members[group[b]];
            acc[4 + group[b]] += (B(f30, b) - B(f150, b)) / members[group[b]];
        }
        ++n;
    }
    if (n)
        for (int k = 0; k < 8; ++k) out[k] = acc[k] / static_cast<double>(n);
    return out;
}

double phase_score(const OnsetEnvelope& e, double t0, double P) {
    // Weights of a logistic regression on 181 real tracks paired with their MixMeister .mxm
    // (on-beat versus off-beat). 10-fold cross-validation: 88.9% ± 5.6%.
    // Reading: sub-bass and mids in favor (kick, snare), treble against (hi-hat on the
    // off-beat), fast bass decay in favor (kick body versus sustained bass).
    // Redo with: mmn phasediag + engine/tools/ajustar_fase.py
    static constexpr std::array<double, 8> w{5.7279, 0.2792, 3.5734, -3.7351, -1.1405, 1.4199, -1.0003, 1.3352};
    const auto f = phase_features(e, t0, P);
    double s = 0;
    for (int k = 0; k < 8; ++k) s += w[k] * f[k];
    return s;
}


double quarter_score(const OnsetEnvelope& e, double t0, double P) {
    // Softmax regression over the 4 quarter-beat positions (0 = MixMeister's),
    // with the 8 phase_features and the kick pulse (√bass·band). Fitted with
    // `mmn phasediag4` on 3412 real tracks at the same level as MixMeister. With margin 0.25,
    // cross-validation 89.4% (the grid without this rule: 86.6%). Reading: the kick decides;
    // bass and mid attack in favor, slow sub-bass decay against (sustained bass).
    // Redo with: tools/ajustar_fase4.py
    static constexpr std::array<double, 9> w{1.6652, 2.9040, 2.4094, 0.4949, -0.8188, 1.7893, -1.1165, 1.3350, 5.7210};
    const auto f = phase_features(e, t0, P);
    double s = 0;
    for (int k = 0; k < 8; ++k) s += w[k] * f[k];
    double kick = 0;
    long n = 0;
    for (double t = std::fmod(t0, P); t + 0.2 < e.duration(); t += P, ++n) {
        const double lo = interp(e.low, (t - e.low_offset_s) / e.hop_s), fu = interp(e.full, (t - e.offset_s) / e.hop_s);
        kick += std::sqrt(std::max(0.0, lo * fu));
    }
    return s + w[8] * (n ? kick / static_cast<double>(n) : 0.0);
}

std::array<std::array<double, kBarFeatures>, 4> bar_features(const OnsetEnvelope& e, double b0, double P,
                                                             long first_sounding) {
    std::array<std::array<double, kBarFeatures>, 4> out{};
    const std::size_t nb = e.n_bands;
    if (!nb || P <= 0) return out;
    const std::size_t frames = e.bands.size() / nb;
    std::vector<int> group(nb);
    std::array<int, 4> members{};
    for (std::size_t b = 0; b < nb; ++b) {
        const double lo = 30.0 * std::pow(8000.0 / 30.0, double(b) / double(nb));
        const double hi = 30.0 * std::pow(8000.0 / 30.0, double(b + 1) / double(nb));
        const double c = std::sqrt(lo * hi);
        group[b] = c < 90 ? 0 : c < 250 ? 1 : c < 2000 ? 2 : 3;
        ++members[group[b]];
    }
    auto B = [&](std::size_t f, std::size_t b) { return static_cast<double>(e.bands[f * nb + b]); };
    auto frame_of = [&](double t) {
        return static_cast<std::size_t>(std::clamp((t - e.frame_offset_s) / e.hop_s, 0.0, double(frames - 1)));
    };
    // Per beat: attack by group, sustained spectrum, and full spectrum of the beat.
    struct Beat { std::array<double, 4> flux{}; std::vector<double> sustain, whole; };
    std::vector<Beat> beats;
    for (double t = b0; t + P <= e.duration(); t += P) {
        Beat bt;
        bt.sustain.assign(nb, 0.0);
        bt.whole.assign(nb, 0.0);
        // Attack peak: with a ~46 ms window the flux of a hit at t peaks before t,
        // so it is searched from t-30 ms to t+12 ms.
        // FIXED-length window: if it depended on rounding, at 128 BPM (80.75 frames per
        // beat) it would change from 7 to 8 frames with a 4-beat pattern, exactly the bar's.
        const auto nwin = static_cast<std::size_t>(std::lround(0.042 / e.hop_s));
        const std::size_t i0 = frame_of(t - 0.030), i1 = i0 + nwin;
        if (i0 >= 1 && i1 + 1 < frames)
            for (std::size_t b = 0; b < nb; ++b) {
                double fl = 0;
                for (std::size_t f = i0; f <= i1; ++f) fl = std::max(fl, B(f, b) - B(f - 1, b));
                bt.flux[group[b]] += fl / members[group[b]];
            }
        const auto nbeat = static_cast<std::size_t>(std::max(2.0, std::floor(P / e.hop_s)));  // fixed length
        const std::size_t w0 = frame_of(t), w1 = std::min(frames, w0 + nbeat), s0 = w0 + nbeat / 4;
        for (std::size_t f = w0; f < w1; ++f)
            for (std::size_t b = 0; b < nb; ++b) {
                bt.whole[b] += B(f, b) / double(w1 - w0);
                if (f >= s0) bt.sustain[b] += B(f, b) / double(std::max<std::size_t>(1, w1 - s0));
            }
        beats.push_back(std::move(bt));
    }
    std::array<std::array<double, kBarFeatures>, 4> acc{};
    std::array<int, 4> cnt{};
    for (std::size_t k = 4; k + 4 <= beats.size(); ++k) {
        std::array<double, kBarFeatures> f{};
        for (int g = 0; g < 4; ++g) f[g] = beats[k].flux[g];
        for (std::size_t b = 0; b < nb; ++b)
            if (group[b] == 1 || group[b] == 2) f[4] += std::max(0.0, beats[k].sustain[b] - beats[k - 1].sustain[b]);
        double nov = 0, step = 0;
        for (std::size_t b = 0; b < nb; ++b) {
            double after = 0, before = 0;
            for (std::size_t q = 0; q < 4; ++q) after += beats[k + q].whole[b] / 4, before += beats[k - 1 - q].whole[b] / 4;
            nov += std::max(0.0, after - before);
            step += (after - before) / double(nb);
        }
        f[5] = nov;
        f[6] = step;
        const auto j = k % 4;
        for (std::size_t q = 0; q < kBarFeatures; ++q) acc[j][q] += f[q];
        ++cnt[j];
    }
    for (int j = 0; j < 4; ++j)
        for (std::size_t q = 0; q < kBarFeatures; ++q) out[j][q] = cnt[j] ? acc[j][q] / cnt[j] : 0.0;
    // Center across positions: what matters is which beat stands out, not the track level.
    for (std::size_t q = 0; q + 1 < kBarFeatures; ++q) {
        double m = 0;
        for (int j = 0; j < 4; ++j) m += out[j][q] / 4;
        for (int j = 0; j < 4; ++j) out[j][q] -= m;
    }
    const long fs = ((first_sounding % 4) + 4) % 4;
    for (int j = 0; j < 4; ++j) out[j][7] = (j == fs) ? 1.0 : 0.0;
    return out;
}

OnsetEnvelope onset_envelope(std::span<const float> mono, int sr) {
    // ~46 ms window: the nearest power of two (not the next one up: at 48 kHz that would be 85 ms).
    std::size_t n_fft = 1;
    while (n_fft * 3 < static_cast<std::size_t>(sr * 0.046 * 2)) n_fft <<= 1;
    const auto hop = static_cast<std::size_t>(std::lround(sr * 0.0058));
    const Spectrogram s = stft_mag(mono, sr, n_fft, hop);
    const double bin_hz = static_cast<double>(sr) / static_cast<double>(n_fft);
    const auto k_lo = static_cast<std::size_t>(std::ceil(30 / bin_hz));
    const auto k_bass = static_cast<std::size_t>(150 / bin_hz);
    const auto k_hi = std::min(s.bins - 1, static_cast<std::size_t>(16000 / bin_hz));

    OnsetEnvelope e;
    e.hop_s = static_cast<double>(hop) / sr;
    // Flux at t measures the change between frames t-1 and t, centered on (t-1)·hop and t·hop.
    // With a Hann window the flux grows before the attack reaches the center: the peak
    // leads by a fixed fraction of the window. kOnsetLag is calibrated with synthetic
    // attacks (tests/test_rhythm.cpp, "Exact tempo and phase on a clean groove").
    constexpr double kOnsetLag = 0.205;
    e.offset_s = -0.5 * e.hop_s + kOnsetLag * static_cast<double>(n_fft) / sr;
    e.low_offset_s = -0.5 * e.hop_s + kLowOnsetLag * static_cast<double>(n_fft) / sr;
    e.frame_offset_s = 0.0;
    // Logarithmic bands for harmonic/timbral analysis.
    e.n_bands = 48;
    std::vector<std::size_t> edge(e.n_bands + 1);
    for (std::size_t b = 0; b <= e.n_bands; ++b)
        edge[b] = std::min(s.bins - 1, static_cast<std::size_t>(30.0 * std::pow(8000.0 / 30.0, double(b) / double(e.n_bands)) / bin_hz));
    e.bands.assign(s.frames * e.n_bands, 0.0f);
    e.full.assign(s.frames, 0.0f);
    e.low.assign(s.frames, 0.0f);
    std::vector<float> prev(s.bins, 0.0f), cur(s.bins);
    for (std::size_t t = 0; t < s.frames; ++t) {
        const float* m = s.row(t);
#ifdef __APPLE__
        {   // vForce: vectorized log1p (half the cost of the envelope)
            const int cnt = static_cast<int>(k_hi - k_lo + 1);
            const float c100 = 100.0f;
            vDSP_vsmul(m + k_lo, 1, &c100, &cur[k_lo], 1, static_cast<vDSP_Length>(cnt));
            vvlog1pf(&cur[k_lo], &cur[k_lo], &cnt);
        }
#else
        for (std::size_t k = k_lo; k <= k_hi; ++k) cur[k] = std::log1p(100.0f * m[k]);  // only what is used
#endif
        for (std::size_t b = 0; b < e.n_bands; ++b) {
            const std::size_t a0 = edge[b], a1 = std::max(edge[b] + 1, edge[b + 1]);
            float acc = 0;
            for (std::size_t k = a0; k < a1; ++k) acc += m[k];
            e.bands[t * e.n_bands + b] = std::log1p(100.0f * acc / static_cast<float>(a1 - a0));
        }
        if (t > 0) {
            float full = 0, low = 0;
            for (std::size_t k = k_lo; k <= k_hi; ++k) {
                const float d = cur[k] - prev[k];
                if (d > 0) {
                    full += d;
                    if (k <= k_bass) low += d;
                }
            }
            e.full[t] = full;
            e.low[t] = low;
        }
        prev.swap(cur);
    }
    const auto w = static_cast<std::size_t>(std::lround(0.4 / e.hop_s)) | 1u;
    detrend(e.full, w);
    detrend(e.low, w);
    normalize_max(e.full);
    normalize_max(e.low);
    return e;
}

std::vector<TempoCandidate> tempo_candidates(const OnsetEnvelope& e, const TempoOptions& o) {
    std::vector<TempoCandidate> out;
    if (e.full.size() < 64) return out;
    const double max_lag_s = 4 * 60.0 / o.min_bpm;
    const auto max_lag = std::min(e.full.size() - 1, static_cast<std::size_t>(max_lag_s / e.hop_s) + 2);
    const auto r = autocorr(e.full, max_lag);
    auto ac = [&](double lag) {
        const auto i = static_cast<std::size_t>(lag);
        if (i + 1 >= r.size()) return 0.0;
        const double f = lag - static_cast<double>(i);
        return std::max(0.0, r[i] + f * (r[i + 1] - r[i]));
    };
    // Comb: a tempo T explains peaks at its period multiples (1, 2, 3, 4 beats).
    std::vector<TempoCandidate> curve;
    for (double bpm = o.min_bpm; bpm <= o.max_bpm + 1e-9; bpm += 0.05) {
        const double lag = 60.0 / bpm / e.hop_s;
        // Only power-of-two multiples (4/4 structure): with 3 the comb rewards
        // triplets and 174 BPM is read as 116.
        const double s = ac(lag) + 0.5 * ac(2 * lag) + 0.25 * ac(4 * lag);
        const double oct = std::log2(bpm / o.prior_center_bpm) / o.prior_sigma_oct;
        curve.push_back({bpm, s, s * std::exp(-0.5 * oct * oct)});
    }
    // Local maxima of the weighted curve.
    for (std::size_t i = 1; i + 1 < curve.size(); ++i)
        if (curve[i].weighted >= curve[i - 1].weighted && curve[i].weighted > curve[i + 1].weighted) out.push_back(curve[i]);
    std::sort(out.begin(), out.end(), [](auto& a, auto& b) { return a.weighted > b.weighted; });
    if (out.size() > 8) out.resize(8);
    return out;
}

namespace {

/// Fine period and phase around bpm0 (no confidence or bar).
BeatGrid fit_grid(const OnsetEnvelope& e, double bpm0) {
    BeatGrid g;
    if (e.full.empty() || bpm0 <= 0) return g;
    auto score_bpm = [&](double bpm) { return grid_score(e, 60.0 / bpm); };
    // 1) Sweep over ±1.5%. The 4th-harmonic peak is ~15/duration BPM wide: the step
    //    is chosen to land inside it at least three times.
    const double step = std::clamp(5.0 / std::max(1.0, e.duration()), 0.005, 0.04);
    double best = bpm0, best_s = -1;
    for (double b = bpm0 * 0.985; b <= bpm0 * 1.015; b += step) {
        const double s = score_bpm(b);
        if (s > best_s) best_s = s, best = b;
    }
    // 2) Golden-section search in ±step down to 1e-5 BPM.
    double lo = best - step, hi = best + step;
    const double phi = (std::sqrt(5.0) - 1) / 2;
    double x1 = hi - phi * (hi - lo), x2 = lo + phi * (hi - lo);
    double f1 = score_bpm(x1), f2 = score_bpm(x2);
    while (hi - lo > 1e-5) {
        if (f1 > f2) hi = x2, x2 = x1, f2 = f1, x1 = hi - phi * (hi - lo), f1 = score_bpm(x1);
        else lo = x1, x1 = x2, f1 = f2, x2 = lo + phi * (hi - lo), f2 = score_bpm(x2);
    }
    g.bpm = 0.5 * (lo + hi);
    const double P = g.period();

    // 3) Phase: that of the fundamental, refined by maximizing the sum of attacks under the grid.
    const double ph0 = std::fmod(-std::arg(coherence(e, 1.0 / P)) / kTwoPi * P + 10 * P, P);
    // A kick is bass AND a broadband attack at once: the product distinguishes the kick from
    // off-beat bass (bass only) and from an open hi-hat (treble only).
    auto phase_score = [&](double b0) {
        double s = 0;
        for (double t = b0; t <= e.duration(); t += P) {
            const double lo = interp(e.low, (t - e.low_offset_s) / e.hop_s);
            const double fu = interp(e.full, (t - e.offset_s) / e.hop_s);
            s += std::sqrt(lo * fu);
        }
        return s;
    };
    // The full-band fundamental can lock onto the off-beat: search the
    // whole period.
    double b0 = ph0, bs = -1;
    for (double d = -0.5 * P; d < 0.5 * P; d += e.hop_s / 4) {
        const double c = std::fmod(ph0 + d + P, P);
        const double s = phase_score(c);
        if (s > bs) bs = s, b0 = c;
    }
    // 4) On-beat or off-beat: the learned rule decides by comparing the two grids.
    const double other = std::fmod(b0 + 0.5 * P, P);
    if (mmn::phase_score(e, other, P) > mmn::phase_score(e, b0, P)) b0 = other;
    // 5) Quarter-beats: the four grids at P/4 compete with the quarter rule; it only
    //    switches if another wins by a clear margin. Then the attack is refined in ±P/12.
    {
        std::array<double, 4> sc{};
        for (int j = 0; j < 4; ++j) sc[j] = mmn::quarter_score(e, std::fmod(b0 + j * 0.25 * P, P), P);
        const int best = static_cast<int>(std::max_element(sc.begin(), sc.end()) - sc.begin());
        if (best != 0 && sc[best] - sc[0] > kQuarterMargin) {
            const double c0 = std::fmod(b0 + best * 0.25 * P, P);
            double bb = c0, bsc = -1;
            for (double d = -P / 12; d <= P / 12; d += e.hop_s / 4) {
                const double c = std::fmod(c0 + d + P, P);
                const double s = phase_score(c);
                if (s > bsc) bsc = s, bb = c;
            }
            b0 = bb;
        }
    }
    g.first_beat_s = b0;
    return g;
}

/// Mean attack strength (bass + full band) right under each beat of the grid.
double pulse_strength(const OnsetEnvelope& e, const BeatGrid& g) {
    double s = 0;
    long n = 0;
    for (double t = g.first_beat_s; t <= e.duration(); t += g.period(), ++n) {
        s += interp(e.low, (t - e.low_offset_s) / e.hop_s) + 0.5 * interp(e.full, (t - e.offset_s) / e.hop_s);
    }
    return n ? s / static_cast<double>(n) : 0.0;
}

}  // namespace

BeatGrid refine_grid(const OnsetEnvelope& e, double bpm0) {
    BeatGrid g = fit_grid(e, bpm0);
    if (g.bpm <= 0) return g;
    auto score_bpm = [&](double bpm) { return grid_score(e, 60.0 / bpm); };
    const double P = g.period(), b0 = g.first_beat_s;

    // 4) Confidence: peak versus the grid median over the whole tempo range.
    std::vector<double> bg;
    for (double b = 60; b <= 200; b += 0.53) bg.push_back(score_bpm(b));
    std::nth_element(bg.begin(), bg.begin() + bg.size() / 2, bg.end());
    const double med = bg[bg.size() / 2];
    g.confidence = med > 0 ? std::max(0.0, (score_bpm(g.bpm) / med - 1.0) / 4.0) : 0.0;

    // 5) Bar, with the MixMeister and DJ convention: bar 1 is the first
    //    beat that actually sounds. (On the original's 11 demos, all of its mix
    //    points fall on multiples of 4 beats counted from there.) A beat "sounds" if its
    //    kick attack exceeds half the track median.
    std::vector<double> strength;
    for (double t = b0; t <= e.duration(); t += P) {
        const double lo = interp(e.low, (t - e.low_offset_s) / e.hop_s);
        const double fu = interp(e.full, (t - e.offset_s) / e.hop_s);
        strength.push_back(std::sqrt(lo * fu));
    }
    if (!strength.empty()) {
        auto sorted = strength;
        std::nth_element(sorted.begin(), sorted.begin() + sorted.size() / 2, sorted.end());
        const double med = sorted[sorted.size() / 2];
        std::size_t k = 0;
        while (k < strength.size() && strength[k] < 0.5 * med) ++k;
        if (k == strength.size()) k = 0;
        g.downbeat = static_cast<int>(k % 4);
        g.first_sounding_beat = static_cast<long>(k);
        std::size_t last = strength.size();
        while (last > 0 && strength[last - 1] < 0.5 * med) --last;
        g.last_sounding_beat = last > 0 ? static_cast<long>(last - 1) : static_cast<long>(strength.size()) - 1;
    }

    // 6) Bar from the sound, with the convention as the starting point. Softmax regression
    //    over 7 features per position: attack in 4 bands, harmonic change, novelty, and
    //    level jump between bars. Fitted with `mmn bardiag` on 3492 real tracks with their .mxm
    //    (those that are in phase). It only leaves the convention if the sound beats it by a
    //    clear margin. Cross-validation: 87.0% (convention alone: 73.3%; the previous rule,
    //    3 features and 178 tracks: 83.9%). Redo with: tools/ajustar_compas.py
    {
        static constexpr std::array<double, 7> w{1.0281, 2.0642, 1.6384, -0.9658, 0.0170, 3.0999, -46.3705};
        constexpr double kMargin = 1.0;
        const auto f = bar_features(e, b0, P, g.first_sounding_beat);
        std::array<double, 4> sc{};
        for (int j = 0; j < 4; ++j)
            for (std::size_t q = 0; q < w.size(); ++q) sc[j] += w[q] * f[j][q];
        const int best = static_cast<int>(std::max_element(sc.begin(), sc.end()) - sc.begin());
        if (sc[best] - sc[g.downbeat] > kMargin) g.downbeat = best;
    }
    return g;
}

MixWindows mix_windows(const BeatGrid& g, int phrase) {
    MixWindows w;
    w.phrase = phrase;
    const long f = g.first_sounding_beat;
    w.entry_beat = f + ((g.downbeat - f) % 4 + 4) % 4;  // first sounding bar
    const long room = g.last_sounding_beat + 4 - w.entry_beat;
    const long phrases = std::max(2L, room / phrase);   // at least entry and exit
    w.exit_beat = w.entry_beat + (phrases - 1) * phrase;
    return w;
}

std::vector<LevelCandidate> level_candidates(const OnsetEnvelope& e, const std::vector<TempoCandidate>& cands,
                                             const TempoOptions& opt) {
    std::vector<LevelCandidate> out;
    if (cands.empty()) return out;
    // Only the family of the best candidate: the pulse decides the level, not the tempo. (With
    // dense sixteenths any grid finds attacks; letting it choose among unrelated tempos
    // turned 132 into 105.) With 3:2 and 2:3: the eighths of a 174 make
    // autocorrelation prefer 116.
    const double top = cands.front().bpm;
    std::vector<double> levels;
    auto add = [&](double b) {
        if (b < opt.min_bpm || b > opt.max_bpm) return;
        for (double l : levels)
            if (std::abs(l / b - 1) < 0.015) return;
        levels.push_back(b);
    };
    add(top), add(2 * top), add(top / 2), add(top * 1.5), add(top / 1.5);
    const double ref = grid_score(e, 60.0 / top) + 1e-12;
    for (double b : levels) {
        const BeatGrid g = fit_grid(e, b);
        if (g.bpm <= 0) continue;
        BeatGrid mid = g;
        mid.first_beat_s = std::fmod(g.first_beat_s + 0.5 * g.period(), g.period());
        const double pulse = pulse_strength(e, g) + 1e-9;
        double low = 0;
        long n = 0;
        for (double t = g.first_beat_s; t <= e.duration(); t += g.period(), ++n)
            low += interp(e.low, (t - e.low_offset_s) / e.hop_s);
        const double x = std::log2(g.bpm / 120.0);
        LevelCandidate c;
        c.bpm = g.bpm;
        c.f = {std::log(pulse), pulse_strength(e, mid) / pulse, std::log((grid_score(e, g.period()) + 1e-12) / ref),
               x, x * x, std::log((n ? low / static_cast<double>(n) : 0.0) + 1e-6)};
        out.push_back(c);
    }
    return out;
}

RhythmAnalysis analyze_rhythm(std::span<const float> mono, int sr, const TempoOptions& opt) {
    RhythmAnalysis a;
    a.env = onset_envelope(mono, sr);
    a.candidates = tempo_candidates(a.env, opt);
    if (a.candidates.empty()) return a;
    // Metric level: softmax regression over the features of level_candidates(), fitted with
    // `mmn leveldiag` on 209 real tracks with their .mxm. Cross-validation: 99.5% (the previous
    // rule, pulse × prior centered on 120, gave 98.6%). Redo: tools/ajustar_nivel.py.
    // Reading: grid coherence decides; x² penalizes moving away from 120 BPM.
    static constexpr std::array<double, kLevelFeatures> w{0.2627, 0.0144, 1.9306, -1.5359, -7.8035, 0.0965};
    double best_score = -1e300, best_bpm = a.candidates.front().bpm;
    for (const auto& c : level_candidates(a.env, a.candidates, opt)) {
        double sc = 0;
        for (std::size_t q = 0; q < kLevelFeatures; ++q) sc += w[q] * c.f[q];
        if (sc > best_score) best_score = sc, best_bpm = c.bpm;
    }
    if (opt.fold_max_bpm > 2 * opt.fold_min_bpm && best_bpm > 0) {
        while (best_bpm >= opt.fold_max_bpm) best_bpm /= 2;
        while (best_bpm < opt.fold_min_bpm) best_bpm *= 2;
    }
    a.grid = refine_grid(a.env, best_bpm);
    return a;
}

}  // namespace mmn
