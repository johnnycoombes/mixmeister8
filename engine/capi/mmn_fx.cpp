// MixMeister 8 built-in effects (all 18 native C++20 DSP engines — zero allocations while processing).
// All parameters arrive normalized 0..1; here they are converted to their physical units.
#include "mmn_c.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <vector>

namespace {

constexpr double kPi = 3.14159265358979323846;

inline double expmap(double v, double lo, double hi) { return lo * std::pow(hi / lo, std::clamp(v, 0.0, 1.0)); }
inline double lin(double v, double lo, double hi) { return lo + (hi - lo) * std::clamp(v, 0.0, 1.0); }
inline double db_to_lin(double db) { return std::pow(10.0, db / 20.0); }

/// State-variable filter (TPT, Zavalishin): low-pass, band-pass, and high-pass at once.
struct Svf {
    double ic1 = 0, ic2 = 0;
    void run(double x, double g, double k, double& lp, double& bp, double& hp) {
        const double a1 = 1.0 / (1.0 + g * (g + k)), a2 = g * a1, a3 = g * a2;
        const double v3 = x - ic2;
        const double v1 = a1 * ic1 + a2 * v3;
        const double v2 = ic2 + a2 * ic1 + a3 * v3;
        ic1 = 2.0 * v1 - ic1;
        ic2 = 2.0 * v2 - ic2;
        lp = v2;
        bp = v1;
        hp = x - k * v1 - v2;
    }
};

struct Biquad {
    double b0 = 1, b1 = 0, b2 = 0, a1 = 0, a2 = 0;
    double z1 = 0, z2 = 0;
    double run(double x) {
        const double y = b0 * x + z1;
        z1 = b1 * x - a1 * y + z2;
        z2 = b2 * x - a2 * y;
        return y;
    }
    void reset() { z1 = z2 = 0; }
    void set_peaking(double sr, double fc, double q, double gain_db) {
        fc = std::clamp(fc, 15.0, sr * 0.45);
        q = std::clamp(q, 0.1, 24.0);
        const double A = std::pow(10.0, gain_db / 40.0);
        const double w0 = 2.0 * kPi * fc / sr;
        const double cw = std::cos(w0), sw = std::sin(w0);
        const double alpha = sw / (2.0 * q);
        const double a0 = 1.0 + alpha / A;
        b0 = (1.0 + alpha * A) / a0;
        b1 = (-2.0 * cw) / a0;
        b2 = (1.0 - alpha * A) / a0;
        a1 = (-2.0 * cw) / a0;
        a2 = (1.0 - alpha / A) / a0;
    }
    void set_lowshelf(double sr, double fc, double gain_db) {
        fc = std::clamp(fc, 15.0, sr * 0.45);
        const double A = std::pow(10.0, gain_db / 40.0);
        const double w0 = 2.0 * kPi * fc / sr;
        const double cw = std::cos(w0), sw = std::sin(w0);
        const double alpha = sw * 0.5 * std::sqrt(2.0);
        const double s2 = 2.0 * std::sqrt(A) * alpha;
        const double a0 = (A + 1.0) + (A - 1.0) * cw + s2;
        b0 = (A * ((A + 1.0) - (A - 1.0) * cw + s2)) / a0;
        b1 = (2.0 * A * ((A - 1.0) - (A + 1.0) * cw)) / a0;
        b2 = (A * ((A + 1.0) - (A - 1.0) * cw - s2)) / a0;
        a1 = (-2.0 * ((A - 1.0) + (A + 1.0) * cw)) / a0;
        a2 = ((A + 1.0) + (A - 1.0) * cw - s2) / a0;
    }
    void set_highshelf(double sr, double fc, double gain_db) {
        fc = std::clamp(fc, 15.0, sr * 0.45);
        const double A = std::pow(10.0, gain_db / 40.0);
        const double w0 = 2.0 * kPi * fc / sr;
        const double cw = std::cos(w0), sw = std::sin(w0);
        const double alpha = sw * 0.5 * std::sqrt(2.0);
        const double s2 = 2.0 * std::sqrt(A) * alpha;
        const double a0 = (A + 1.0) - (A - 1.0) * cw + s2;
        b0 = (A * ((A + 1.0) + (A - 1.0) * cw + s2)) / a0;
        b1 = (-2.0 * A * ((A - 1.0) + (A + 1.0) * cw)) / a0;
        b2 = (A * ((A + 1.0) + (A - 1.0) * cw - s2)) / a0;
        a1 = (2.0 * ((A - 1.0) - (A + 1.0) * cw)) / a0;
        a2 = ((A + 1.0) - (A - 1.0) * cw - s2) / a0;
    }
    void set_lowpass(double sr, double fc, double q) {
        fc = std::clamp(fc, 15.0, sr * 0.47);
        q = std::clamp(q, 0.2, 20.0);
        const double w0 = 2.0 * kPi * fc / sr;
        const double cw = std::cos(w0), sw = std::sin(w0);
        const double alpha = sw / (2.0 * q);
        const double a0 = 1.0 + alpha;
        b0 = (1.0 - cw) * 0.5 / a0;
        b1 = (1.0 - cw) / a0;
        b2 = (1.0 - cw) * 0.5 / a0;
        a1 = (-2.0 * cw) / a0;
        a2 = (1.0 - alpha) / a0;
    }
    void set_highpass(double sr, double fc, double q) {
        fc = std::clamp(fc, 10.0, sr * 0.47);
        q = std::clamp(q, 0.2, 20.0);
        const double w0 = 2.0 * kPi * fc / sr;
        const double cw = std::cos(w0), sw = std::sin(w0);
        const double alpha = sw / (2.0 * q);
        const double a0 = 1.0 + alpha;
        b0 = (1.0 + cw) * 0.5 / a0;
        b1 = -(1.0 + cw) / a0;
        b2 = (1.0 + cw) * 0.5 / a0;
        a1 = (-2.0 * cw) / a0;
        a2 = (1.0 - alpha) / a0;
    }
};

struct CombFilter {
    std::vector<float> buf;
    std::size_t idx = 0;
    double store = 0;
    void init(std::size_t n) { buf.assign(std::max<std::size_t>(1, n), 0.f); idx = 0; store = 0; }
    void reset() { std::fill(buf.begin(), buf.end(), 0.f); idx = 0; store = 0; }
    double run(double in, double fb, double damp) {
        const double out = buf[idx];
        store = out * (1.0 - damp) + store * damp;
        buf[idx] = static_cast<float>(in + store * fb);
        if (++idx >= buf.size()) idx = 0;
        return out;
    }
};

struct AllpassFilter {
    std::vector<float> buf;
    std::size_t idx = 0;
    void init(std::size_t n) { buf.assign(std::max<std::size_t>(1, n), 0.f); idx = 0; }
    void reset() { std::fill(buf.begin(), buf.end(), 0.f); idx = 0; }
    double run(double in) {
        const double b = buf[idx];
        const double out = -in + b;
        buf[idx] = static_cast<float>(in + b * 0.5);
        if (++idx >= buf.size()) idx = 0;
        return out;
    }
};

struct Fx {
    int kind = 0;
    double sr = 44100;
    int ch = 2;
    std::array<float, 8> p{};        // normalized parameters
    std::array<double, 8> s{};       // smoothed values
    double phase = 0;
    // delay (flanger, stereoizer, delay, reverb pre-delay, limiter)
    std::vector<float> buf[2];
    std::size_t w = 0;
    double fb[2] = {0, 0};
    double damp_lp[2] = {0, 0};
    // phaser
    double ap[2][12] = {};
    double pfb[2] = {0, 0};
    // fuzz-wah, filter gate
    Svf svf[2];
    double gate = 1;
    // zipper-free gain and lookahead limiter
    double gain = -1;               // -1 = not started
    double lim_gain = 1, lim_target = 1;
    int lim_hold = 0;
    std::size_t lim_len = 0;
    // biquads (parametric EQ, LP/HP, 3-band EQ, multiband crossovers)
    Biquad bq[2][6];
    // dynamics (compressor, peak limiter, 4-band multilimit)
    double env[4] = {0, 0, 0, 0};
    double dyn_gain[4] = {1, 1, 1, 1};
    // reverb / non-lin reverb (4 combs + 2 allpasses per channel)
    CombFilter combs[2][4];
    AllpassFilter allpasses[2][2];
    double rev_gate = 0;
};

int count(int kind) {
    switch (kind) {
    case MMN_FX_FLANGER: return 4;
    case MMN_FX_PHASER: return 5;
    case MMN_FX_FUZZWAH: return 6;
    case MMN_FX_FILTERGATE: return 6;
    case MMN_FX_STEREOIZER: return 3;
    case MMN_FX_GAIN: return 1;
    case MMN_FX_LIMITER: return 2;
    case MMN_FX_DISTORTION: return 7;
    case MMN_FX_NONLIN_REVERB: return 6;
    case MMN_FX_DELAY: return 4;
    case MMN_FX_REVERB: return 5;
    case MMN_FX_PARAMETRIC_EQ: return 3;
    case MMN_FX_MULTILIMIT: return 8;
    case MMN_FX_PEAK_LIMITER: return 3;
    case MMN_FX_COMPRESSOR: return 5;
    case MMN_FX_LOWPASS: return 2;
    case MMN_FX_HIGHPASS: return 2;
    case MMN_FX_EQ3: return 3;
    default: return 0;
    }
}

const float kDefaults[19][8] = {
    {},
    {0.35f, 0.6f, 0.6f, 0.5f},                                           // 1: flanger
    {0.3f, 0.7f, 0.5f, 0.4f, 0.5f},                                      // 2: phaser
    {0.4f, 0.4f, 0.5f, 0.35f, 0.7f, 1.0f},                               // 3: fuzz-wah
    {0.55f, 0.3f, 0.0f, 0.5f, 0.0f, 1.0f},                               // 4: filter gate
    {0.5f, 0.2f, 1.0f},                                                  // 5: stereoizer
    {0.25f},                                                             // 6: gain (0.25 = 0 dB)
    {0.975f, 0.5f},                                                      // 7: master lookahead limiter
    {0.65f, 0.4f, 0.4f, 0.5f, 0.0f, 0.0f, 0.5f},                         // 8: distortion
    {0.438f, 0.336f, 0.543f, 0.5f, 0.5f, 0.3f},                          // 9: non-lin reverb
    {0.684f, 0.7f, 1.0f, 0.5f},                                          // 10: delay
    {0.585f, 0.481f, 0.543f, 0.5f, 0.25f},                               // 11: reverb
    {0.566f, 0.434f, 0.5f},                                              // 12: parametric EQ
    {0.5f, 0.5f, 0.78f, 0.68f, 0.67f, 0.64f, 0.827f, 0.436f},            // 13: multilimit
    {0.731f, 0.776f, 0.5f},                                              // 14: peak limiter
    {0.333f, 0.123f, 0.303f, 0.282f, 0.5f},                              // 15: compressor
    {1.0f, 0.333f},                                                      // 16: low-pass
    {0.0f, 0.333f},                                                      // 17: high-pass
    {50.0f / 62.0f, 50.0f / 62.0f, 50.0f / 62.0f},                       // 18: 3-band EQ (0 dB each)
};

/// Zipper-free gain: follows the requested value sample by sample (3 ms time constant). At a stable
/// 0 dB it does not touch the audio (the result is bit-identical).
void process_gain(Fx& f, float* io[2], int nc, int n) {
    const double target = 4.0 * f.p[0];
    if (f.gain < 0) f.gain = target;
    if (f.gain == target && target == 1.0) return;
    const double a = 1.0 - std::exp(-1.0 / (0.003 * f.sr));
    for (int i = 0; i < n; ++i) {
        f.gain += (target - f.gain) * a;
        if (std::fabs(f.gain - target) < 1e-7) f.gain = target;
        for (int c = 0; c < nc; ++c) io[c][i] = static_cast<float>(io[c][i] * f.gain);
    }
}

/// Master lookahead limiter (1.5 ms): below the threshold it lets the audio through
/// untouched (only delayed); above it, it lowers the gain before the peak arrives.
void process_limiter(Fx& f, float* io[2], int nc, int n) {
    const double thr = std::pow(10.0, lin(f.p[0], -12.0, 0.0) / 20.0);
    const double rel = 1.0 - std::exp(-1.0 / (expmap(f.p[1], 0.02, 0.5) * f.sr));
    const std::size_t L = f.lim_len, B = f.buf[0].size();
    const double att = 1.0 - std::exp(-5.0 / static_cast<double>(std::max<std::size_t>(1, L)));
    for (int i = 0; i < n; ++i) {
        double peak = 0;
        for (int c = 0; c < nc; ++c) peak = std::max(peak, static_cast<double>(std::fabs(io[c][i])));
        const double req = peak > thr ? thr / peak : 1.0;
        if (req < f.lim_target) { f.lim_target = req; f.lim_hold = static_cast<int>(L); }
        else if (f.lim_hold > 0) --f.lim_hold;
        else if (f.lim_target < 1.0) { f.lim_target += (1.0 - f.lim_target) * rel; if (f.lim_target > 1.0 - 1e-6) f.lim_target = 1.0; }
        if (f.lim_target < f.lim_gain) f.lim_gain += (f.lim_target - f.lim_gain) * att;
        else f.lim_gain = f.lim_target;
        const std::size_t rp = (f.w + B - L) % B;
        for (int c = 0; c < nc; ++c) {
            f.buf[c][f.w] = io[c][i];
            const float d = f.buf[c][rp];
            if (f.lim_gain == 1.0) io[c][i] = d;
            else {
                const double y = d * f.lim_gain;
                io[c][i] = static_cast<float>(std::clamp(y, -thr, thr));
            }
        }
        f.w = (f.w + 1) % B;
    }
}

void process(Fx& f, float* l, float* r, int n) {
    float* io[2] = {l, r ? r : l};
    const int nc = r ? 2 : 1;
    if (f.kind == MMN_FX_GAIN) { process_gain(f, io, nc, n); return; }
    if (f.kind == MMN_FX_LIMITER) { process_limiter(f, io, nc, n); return; }
    // Per-block parameter smoothing (avoids clicks when automating).
    const double a = 1.0 - std::exp(-static_cast<double>(n) / (0.02 * f.sr));
    for (int i = 0; i < 8; ++i) f.s[i] += (f.p[i] - f.s[i]) * a;
    const auto& s = f.s;

    switch (f.kind) {
    case MMN_FX_FLANGER: {
        const double rate = expmap(s[0], 0.03, 6.0), depth = s[1], feedback = lin(s[2], -0.95, 0.95), mix = s[3];
        const double maxd = 0.008 * f.sr, mind = 0.0002 * f.sr;
        const std::size_t L = f.buf[0].size();
        for (int i = 0; i < n; ++i) {
            f.phase += rate / f.sr;
            if (f.phase >= 1.0) f.phase -= 1.0;
            for (int c = 0; c < nc; ++c) {
                const double ph = f.phase + (c ? 0.25 : 0.0);
                const double lfo = 0.5 - 0.5 * std::cos(2.0 * kPi * ph);
                const double d = mind + (maxd - mind) * depth * lfo;
                double rp = static_cast<double>(f.w) - d;
                while (rp < 0) rp += static_cast<double>(L);
                const std::size_t i0 = static_cast<std::size_t>(rp) % L, i1 = (i0 + 1) % L;
                const double fr = rp - std::floor(rp);
                const double del = f.buf[c][i0] * (1.0 - fr) + f.buf[c][i1] * fr;
                const double x = io[c][i];
                f.buf[c][f.w] = static_cast<float>(x + feedback * del);
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * 0.5 * (x + del));
            }
            f.w = (f.w + 1) % L;
        }
        break;
    }
    case MMN_FX_PHASER: {
        const double rate = expmap(s[0], 0.03, 6.0), depth = s[1], feedback = lin(s[2], 0.0, 0.92), mix = s[4];
        const int stages = 2 * (1 + std::clamp(static_cast<int>(s[3] * 6), 0, 5));
        for (int i = 0; i < n; ++i) {
            f.phase += rate / f.sr;
            if (f.phase >= 1.0) f.phase -= 1.0;
            for (int c = 0; c < nc; ++c) {
                const double ph = f.phase + (c ? 0.25 : 0.0);
                const double lfo = 0.5 - 0.5 * std::cos(2.0 * kPi * ph);
                const double fc = expmap(lfo * depth, 180.0, 180.0 + 6000.0 * std::max(0.05, depth));
                const double t = std::tan(kPi * std::min(fc, f.sr * 0.45) / f.sr);
                const double coef = (t - 1.0) / (t + 1.0);
                const double x = io[c][i];
                double y = x + feedback * f.pfb[c];
                for (int k = 0; k < stages; ++k) {
                    const double out = coef * y + f.ap[c][k];
                    f.ap[c][k] = y - coef * out;
                    y = out;
                }
                f.pfb[c] = y;
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * 0.5 * (x + y));
            }
        }
        break;
    }
    case MMN_FX_FUZZWAH: {
        const double drive = db_to_lin(lin(s[0], 0.0, 36.0)), q = lin(s[2], 0.7, 12.0), lrate = s[3] < 0.02 ? 0.0 : expmap(s[3], 0.1, 8.0);
        const double ldepth = s[4], mix = s[5];
        const double norm = std::tanh(drive);
        for (int i = 0; i < n; ++i) {
            if (lrate > 0) { f.phase += lrate / f.sr; if (f.phase >= 1.0) f.phase -= 1.0; }
            const double lfo = lrate > 0 ? (0.5 - 0.5 * std::cos(2.0 * kPi * f.phase)) : 0.5;
            const double pos = std::clamp(s[1] + (lfo - 0.5) * ldepth, 0.0, 1.0);
            const double fc = expmap(pos, 350.0, 2600.0);
            const double g = std::tan(kPi * fc / f.sr), k = 1.0 / q;
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i];
                const double fz = std::tanh(drive * x) / norm;
                double lp, bp, hp;
                f.svf[c].run(fz, g, k, lp, bp, hp);
                const double y = bp * k * (1.0 + 0.25 * std::sqrt(q));
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * y);
            }
        }
        break;
    }
    case MMN_FX_FILTERGATE: {
        const double fc = expmap(s[0], 30.0, 18000.0), q = lin(s[1], 0.6, 14.0), rate = expmap(s[3], 0.25, 16.0), depth = s[4], mix = s[5];
        const int type = std::clamp(static_cast<int>(s[2] * 3), 0, 2);
        const double g = std::tan(kPi * std::min(fc, f.sr * 0.45) / f.sr), k = 1.0 / q;
        const double slew = 1.0 - std::exp(-1.0 / (0.003 * f.sr));
        for (int i = 0; i < n; ++i) {
            f.phase += rate / f.sr;
            if (f.phase >= 1.0) f.phase -= 1.0;
            const double target = f.phase < 0.5 ? 1.0 : 1.0 - depth;
            f.gate += (target - f.gate) * slew;
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i];
                double lp, bp, hp;
                f.svf[c].run(x, g, k, lp, bp, hp);
                const double y = (type == 0 ? lp : type == 1 ? bp : hp) * f.gate;
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * y);
            }
        }
        break;
    }
    case MMN_FX_STEREOIZER: {
        if (nc < 2) break;
        const double width = s[0] * 2.0, haas = s[1] * 0.02 * f.sr, mix = s[2];
        const std::size_t L = f.buf[0].size();
        for (int i = 0; i < n; ++i) {
            const double L0 = io[0][i], R0 = io[1][i];
            const double m = 0.5 * (L0 + R0);
            double side = 0.5 * (L0 - R0);
            f.buf[0][f.w] = static_cast<float>(side);
            const std::size_t rp = (f.w + L - static_cast<std::size_t>(haas)) % L;
            const double delayed = f.buf[0][rp];
            side = side * width + delayed * 0.35 * std::min(1.0, width);
            f.w = (f.w + 1) % L;
            io[0][i] = static_cast<float>((1.0 - mix) * L0 + mix * (m + side));
            io[1][i] = static_cast<float>((1.0 - mix) * R0 + mix * (m - side));
        }
        break;
    }
    case MMN_FX_DISTORTION: {
        const double drive = db_to_lin(lin(s[0], -20.0, 20.0));
        const double sq = lin(s[1], 0.0, 20.0) * 0.15;
        const double cu = lin(s[2], 0.0, 20.0) * 0.15;
        const double shape_mix = s[3], crush = s[4], crush_mix = s[5], mix = s[6];
        const double levels = std::pow(2.0, lin(1.0 - crush, 2.0, 16.0));
        for (int i = 0; i < n; ++i) {
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i];
                const double d = x * drive;
                const double shaped = std::tanh(d + sq * d * std::fabs(d) + cu * d * d * d);
                double y = (1.0 - shape_mix) * std::tanh(d) + shape_mix * shaped;
                if (crush_mix > 1e-4) {
                    const double q = std::round(y * levels) / levels;
                    y = (1.0 - crush_mix) * y + crush_mix * q;
                }
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * y);
            }
        }
        break;
    }
    case MMN_FX_DELAY: {
        const double delay_s = expmap(s[0], 0.01, 2.0);
        const double feedback = lin(s[1], -0.95, 0.95);
        const double damp_hz = expmap(s[2], 200.0, 20000.0);
        const double mix = s[3];
        const double lp_a = 1.0 - std::exp(-2.0 * kPi * damp_hz / f.sr);
        const std::size_t L = f.buf[0].size();
        const double ds = std::clamp(delay_s * f.sr, 1.0, static_cast<double>(L - 2));
        for (int i = 0; i < n; ++i) {
            double rp = static_cast<double>(f.w) - ds;
            if (rp < 0) rp += static_cast<double>(L);
            const std::size_t i0 = static_cast<std::size_t>(rp) % L, i1 = (i0 + 1) % L;
            const double fr = rp - std::floor(rp);
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i];
                const double del = f.buf[c][i0] * (1.0 - fr) + f.buf[c][i1] * fr;
                f.damp_lp[c] += (del - f.damp_lp[c]) * lp_a;
                f.buf[c][f.w] = static_cast<float>(x + feedback * f.damp_lp[c]);
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * del);
            }
            f.w = (f.w + 1) % L;
        }
        break;
    }
    case MMN_FX_NONLIN_REVERB:
    case MMN_FX_REVERB: {
        const bool nonlin = (f.kind == MMN_FX_NONLIN_REVERB);
        const double decay = nonlin ? expmap(s[0], 0.1, 6.0) : expmap(s[0], 0.2, 12.0);
        const double damp_s = nonlin ? expmap(s[1], 0.05, 6.0) : expmap(s[1], 0.1, 12.0);
        const double pre_s = expmap(s[2], 0.001, 0.25);
        const double gain = db_to_lin(lin(nonlin ? s[4] : s[3], -20.0, 20.0));
        const double mix = nonlin ? s[5] : s[4];
        const double fb_gain = std::clamp(std::pow(10.0, -3.0 * 0.035 / std::max(0.05, decay)), 0.1, 0.96);
        const double damp = std::clamp(1.0 - std::min(1.0, damp_s / std::max(0.1, decay)) * 0.7, 0.05, 0.85);
        const std::size_t L = f.buf[0].size();
        const std::size_t pre = std::clamp<std::size_t>(static_cast<std::size_t>(pre_s * f.sr), 1, L - 1);
        const double gate_rel = 1.0 - std::exp(-1.0 / (std::max(0.05, decay * 0.35) * f.sr));
        for (int i = 0; i < n; ++i) {
            double mono_abs = 0;
            for (int c = 0; c < nc; ++c) mono_abs = std::max(mono_abs, std::fabs(static_cast<double>(io[c][i])));
            if (nonlin) {
                if (mono_abs > f.rev_gate) f.rev_gate = mono_abs;
                else f.rev_gate += (mono_abs - f.rev_gate) * gate_rel;
            }
            const double gate_g = nonlin ? std::clamp((f.rev_gate - 0.004) * 50.0, 0.0, 1.0) : 1.0;
            const std::size_t rp = (f.w + L - pre) % L;
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i];
                f.buf[c][f.w] = static_cast<float>(x);
                const double pre_x = f.buf[c][rp] * 0.25;
                double wet = 0;
                for (int k = 0; k < 4; ++k) wet += f.combs[c][k].run(pre_x, fb_gain, damp);
                for (int k = 0; k < 2; ++k) wet = f.allpasses[c][k].run(wet);
                wet *= gate_g * gain;
                io[c][i] = static_cast<float>((1.0 - mix) * x + mix * wet);
            }
            f.w = (f.w + 1) % L;
        }
        break;
    }
    case MMN_FX_PARAMETRIC_EQ: {
        const double fc = expmap(s[0], 20.0, 20000.0);
        const double q = expmap(s[1], 0.1, 20.0);
        const double gdb = lin(s[2], -20.0, 20.0);
        if (std::fabs(gdb) < 1e-4) break;
        for (int c = 0; c < nc; ++c) {
            f.bq[c][0].set_peaking(f.sr, fc, q, gdb);
            for (int i = 0; i < n; ++i) io[c][i] = static_cast<float>(f.bq[c][0].run(io[c][i]));
        }
        break;
    }
    case MMN_FX_LOWPASS: {
        const double fc = expmap(s[0], 20.0, 20000.0);
        const double res_db = lin(s[1], -20.0, 40.0);
        const double q = 0.7071 * std::pow(10.0, std::clamp(res_db, -12.0, 24.0) / 20.0);
        if (fc >= 19950.0 && std::fabs(res_db) < 0.2) break;
        for (int c = 0; c < nc; ++c) {
            f.bq[c][0].set_lowpass(f.sr, fc, q);
            for (int i = 0; i < n; ++i) io[c][i] = static_cast<float>(f.bq[c][0].run(io[c][i]));
        }
        break;
    }
    case MMN_FX_HIGHPASS: {
        const double fc = expmap(s[0], 10.0, 20000.0);
        const double res_db = lin(s[1], -20.0, 40.0);
        const double q = 0.7071 * std::pow(10.0, std::clamp(res_db, -12.0, 24.0) / 20.0);
        if (fc <= 10.5 && std::fabs(res_db) < 0.2) break;
        for (int c = 0; c < nc; ++c) {
            f.bq[c][0].set_highpass(f.sr, fc, q);
            for (int i = 0; i < n; ++i) io[c][i] = static_cast<float>(f.bq[c][0].run(io[c][i]));
        }
        break;
    }
    case MMN_FX_PEAK_LIMITER: {
        const double att = 1.0 - std::exp(-1.0 / (expmap(s[0], 0.001, 0.03) * f.sr));
        const double rel = 1.0 - std::exp(-1.0 / (expmap(s[1], 0.001, 0.06) * f.sr));
        const double gain = db_to_lin(lin(s[2], -40.0, 40.0));
        const double thr = 0.966;  // -0.3 dBFS
        for (int i = 0; i < n; ++i) {
            double peak = 0;
            for (int c = 0; c < nc; ++c) peak = std::max(peak, std::fabs(io[c][i] * gain));
            const double target = peak > thr ? thr / peak : 1.0;
            f.dyn_gain[0] += (target - f.dyn_gain[0]) * (target < f.dyn_gain[0] ? att : rel);
            for (int c = 0; c < nc; ++c) io[c][i] = static_cast<float>(std::clamp(io[c][i] * gain * f.dyn_gain[0], -1.0, 1.0));
        }
        break;
    }
    case MMN_FX_COMPRESSOR: {
        const double thr_db = lin(s[0], -40.0, 20.0);
        const double headroom = lin(s[1], 0.1, 40.0);
        const double att = 1.0 - std::exp(-1.0 / (expmap(s[2], 0.0001, 0.2) * f.sr));
        const double rel = 1.0 - std::exp(-1.0 / (expmap(s[3], 0.01, 3.0) * f.sr));
        const double makeup = db_to_lin(lin(s[4], -40.0, 40.0));
        const double ratio = 1.0 + 40.0 / std::max(1.0, headroom);
        for (int i = 0; i < n; ++i) {
            double peak = 0;
            for (int c = 0; c < nc; ++c) peak = std::max(peak, static_cast<double>(std::fabs(io[c][i])));
            f.env[0] += (peak - f.env[0]) * (peak > f.env[0] ? att : rel);
            const double lvl_db = f.env[0] > 1e-6 ? 20.0 * std::log10(f.env[0]) : -120.0;
            double gr_db = 0;
            if (lvl_db > thr_db) gr_db = -(lvl_db - thr_db) * (1.0 - 1.0 / ratio);
            const double g = db_to_lin(gr_db) * makeup;
            for (int c = 0; c < nc; ++c) io[c][i] = static_cast<float>(io[c][i] * g);
        }
        break;
    }
    case MMN_FX_MULTILIMIT: {
        const double in_g = db_to_lin(lin(s[0], -40.0, 40.0));
        const double out_g = db_to_lin(lin(s[1], -40.0, 40.0));
        const double th[4] = {
            db_to_lin(lin(s[2], -100.0, 0.0)),
            db_to_lin(lin(s[3], -100.0, 0.0)),
            db_to_lin(lin(s[4], -100.0, 0.0)),
            db_to_lin(lin(s[5], -100.0, 0.0)),
        };
        const double att = 1.0 - std::exp(-1.0 / (expmap(s[6], 0.001, 0.2) * f.sr));
        const double rel = 1.0 - std::exp(-1.0 / (expmap(s[7], 0.01, 3.0) * f.sr));
        for (int c = 0; c < nc; ++c) {
            f.bq[c][0].set_lowpass(f.sr, 200.0, 0.7071);
            f.bq[c][1].set_lowpass(f.sr, 1200.0, 0.7071);
            f.bq[c][2].set_lowpass(f.sr, 5000.0, 0.7071);
        }
        for (int i = 0; i < n; ++i) {
            double bands[2][4];
            double peaks[4] = {0, 0, 0, 0};
            for (int c = 0; c < nc; ++c) {
                const double x = io[c][i] * in_g;
                const double b0 = f.bq[c][0].run(x);
                const double l1 = f.bq[c][1].run(x);
                const double l2 = f.bq[c][2].run(x);
                bands[c][0] = b0;
                bands[c][1] = l1 - b0;
                bands[c][2] = l2 - l1;
                bands[c][3] = x - l2;
                for (int b = 0; b < 4; ++b) peaks[b] = std::max(peaks[b], std::fabs(bands[c][b]));
            }
            for (int b = 0; b < 4; ++b) {
                const double tgt = peaks[b] > th[b] ? th[b] / peaks[b] : 1.0;
                f.dyn_gain[b] += (tgt - f.dyn_gain[b]) * (tgt < f.dyn_gain[b] ? att : rel);
            }
            for (int c = 0; c < nc; ++c) {
                const double sum = bands[c][0] * f.dyn_gain[0] + bands[c][1] * f.dyn_gain[1] +
                                   bands[c][2] * f.dyn_gain[2] + bands[c][3] * f.dyn_gain[3];
                io[c][i] = static_cast<float>(sum * out_g);
            }
        }
        break;
    }
    case MMN_FX_EQ3: {
        const double bass_db = lin(s[0], -50.0, 12.0);
        const double mid_db = lin(s[1], -50.0, 12.0);
        const double treb_db = lin(s[2], -50.0, 12.0);
        if (std::fabs(bass_db) < 0.02 && std::fabs(mid_db) < 0.02 && std::fabs(treb_db) < 0.02) break;
        for (int c = 0; c < nc; ++c) {
            f.bq[c][0].set_lowshelf(f.sr, 180.0, bass_db);
            f.bq[c][1].set_peaking(f.sr, 1000.0, 0.8, mid_db);
            f.bq[c][2].set_highshelf(f.sr, 4500.0, treb_db);
            for (int i = 0; i < n; ++i) {
                double x = io[c][i];
                if (std::fabs(bass_db) >= 0.02) x = f.bq[c][0].run(x);
                if (std::fabs(mid_db) >= 0.02) x = f.bq[c][1].run(x);
                if (std::fabs(treb_db) >= 0.02) x = f.bq[c][2].run(x);
                io[c][i] = static_cast<float>(x);
            }
        }
        break;
    }
    default: break;
    }
}

}  // namespace

struct mmn_fx { Fx f; };

extern "C" {

int mmn_fx_param_count(int kind) { return count(kind); }

float mmn_fx_param_default(int kind, int param) {
    if (kind < 1 || kind > 18 || param < 0 || param >= 8) return 0;
    return kDefaults[kind][param];
}

mmn_fx* mmn_fx_new(int kind, double sample_rate, int channels) {
    if (count(kind) == 0) return nullptr;
    auto* x = new mmn_fx;
    x->f.kind = kind;
    x->f.sr = sample_rate > 0 ? sample_rate : 44100;
    x->f.ch = channels;
    for (int i = 0; i < 8; ++i) {
        x->f.p[static_cast<std::size_t>(i)] = kDefaults[kind][i];
        x->f.s[static_cast<std::size_t>(i)] = kDefaults[kind][i];
    }
    // Allocate delay buffer sized appropriately for the effect kind.
    double buf_s = 0.05;
    if (kind == MMN_FX_DELAY) buf_s = 2.1;
    else if (kind == MMN_FX_REVERB || kind == MMN_FX_NONLIN_REVERB) buf_s = 0.3;
    const std::size_t len = static_cast<std::size_t>(x->f.sr * buf_s) + 16;
    x->f.buf[0].assign(len, 0.f);
    x->f.buf[1].assign(len, 0.f);
    x->f.lim_len = static_cast<std::size_t>(x->f.sr * 0.0015);
    if (kind == MMN_FX_REVERB || kind == MMN_FX_NONLIN_REVERB) {
        const double sc = x->f.sr / 44100.0;
        const int comb_l[4] = {1116, 1188, 1277, 1356};
        const int ap_l[2] = {556, 441};
        for (int c = 0; c < 2; ++c) {
            const int spread = c ? 23 : 0;
            for (int k = 0; k < 4; ++k) x->f.combs[c][k].init(static_cast<std::size_t>((comb_l[k] + spread) * sc));
            for (int k = 0; k < 2; ++k) x->f.allpasses[c][k].init(static_cast<std::size_t>((ap_l[k] + spread) * sc));
        }
    }
    return x;
}

void mmn_fx_free(mmn_fx* x) { delete x; }

void mmn_fx_set(mmn_fx* x, int param, float value) {
    if (x && param >= 0 && param < 8) x->f.p[static_cast<std::size_t>(param)] = std::clamp(value, 0.f, 1.f);
}

float mmn_fx_get(mmn_fx* x, int param) {
    return (x && param >= 0 && param < 8) ? x->f.p[static_cast<std::size_t>(param)] : 0.f;
}

void mmn_fx_reset(mmn_fx* x) {
    if (!x) return;
    auto& f = x->f;
    for (auto& b : f.buf) std::fill(b.begin(), b.end(), 0.f);
    f.w = 0;
    f.phase = 0;
    f.fb[0] = f.fb[1] = 0;
    f.damp_lp[0] = f.damp_lp[1] = 0;
    f.pfb[0] = f.pfb[1] = 0;
    for (auto& a : f.ap) for (double& v : a) v = 0;
    f.svf[0] = f.svf[1] = Svf{};
    f.gate = 1;
    f.gain = -1;
    f.lim_gain = f.lim_target = 1;
    f.lim_hold = 0;
    for (auto& ch_bq : f.bq) for (auto& q : ch_bq) q.reset();
    for (double& e : f.env) e = 0;
    for (double& g : f.dyn_gain) g = 1;
    for (auto& cc : f.combs) for (auto& c : cc) c.reset();
    for (auto& aa : f.allpasses) for (auto& a : aa) a.reset();
    f.rev_gate = 0;
}

int mmn_fx_latency(mmn_fx* x) { return x && x->f.kind == MMN_FX_LIMITER ? static_cast<int>(x->f.lim_len) : 0; }

void mmn_fx_process(mmn_fx* x, float* left, float* right, int frames) {
    if (x && left && frames > 0) process(x->f, left, right, frames);
}

}  // extern "C"
