// mmn_stretch_rt.cpp — real-time and offline streaming WSOLA pitch-preserving time stretcher.
// When rate == 1.0 && pitch_ratio == 1.0 && !reversed, copies input bit-identically.
#include "mmn_c.h"

#include <algorithm>
#include <cmath>
#include <cstring>
#include <vector>

namespace {

constexpr double kPi = 3.14159265358979323846;

inline void sample_linear(const float* src, std::size_t frames, double pos, float& l, float& r) {
    if (pos < 0.0 || frames == 0) { l = r = 0.0f; return; }
    const auto i0 = static_cast<std::size_t>(pos);
    if (i0 >= frames) { l = r = 0.0f; return; }
    const std::size_t i1 = std::min(i0 + 1, frames - 1);
    const float f = static_cast<float>(pos - static_cast<double>(i0));
    l = src[2 * i0] * (1.0f - f) + src[2 * i1] * f;
    r = src[2 * i0 + 1] * (1.0f - f) + src[2 * i1 + 1] * f;
}

}  // namespace

struct mmn_stretcher {
    double sr = 44100.0;
    int grain = 2048;       // even Hann window length (~46 ms)
    int hop = 1024;         // 50% overlap-add hop
    int tol = 384;          // WSOLA search radius (~8.7 ms)
    std::vector<float> win;
    // Two overlapping active grains (A and B), staggered by `hop` output frames.
    struct Grain {
        double src_start = 0;   // source sample index where grain started
        double step = 1.0;      // source sample advance per output sample (pitch_ratio)
        int dir = 1;            // +1 forward, -1 reversed
        int age = 0;            // 0 .. grain-1
        bool active = false;
    };
    Grain g[2];
    int next_spawn = 0;         // output samples until next grain spawns
    double last_src_anchor = -1e18;
    double last_dir = 1.0;
    bool initialized = false;
};

extern "C" {

mmn_stretcher* mmn_stretcher_new(double sample_rate) {
    auto* st = new mmn_stretcher;
    st->sr = sample_rate > 0 ? sample_rate : 44100.0;
    int N = static_cast<int>(std::lround(0.046 * st->sr));
    N += N & 1;
    st->grain = std::max(512, N);
    st->hop = st->grain / 2;
    st->tol = std::max(64, static_cast<int>(std::lround(0.008 * st->sr)));
    st->win.resize(static_cast<std::size_t>(st->grain));
    for (int i = 0; i < st->grain; ++i) {
        st->win[static_cast<std::size_t>(i)] = static_cast<float>(0.5 - 0.5 * std::cos(2.0 * kPi * i / st->grain));
    }
    return st;
}

void mmn_stretcher_free(mmn_stretcher* st) { delete st; }

void mmn_stretcher_reset(mmn_stretcher* st) {
    if (!st) return;
    st->g[0] = {};
    st->g[1] = {};
    st->next_spawn = 0;
    st->last_src_anchor = -1e18;
    st->initialized = false;
}

void mmn_stretcher_render(mmn_stretcher* st,
                          const float* src, size_t src_frames,
                          double src_pos_frames, double rate, double pitch_ratio,
                          int reversed, float* out, int out_frames) {
    if (!out || out_frames <= 0) return;
    std::memset(out, 0, static_cast<std::size_t>(out_frames) * 2 * sizeof(float));
    if (!st || !src || src_frames == 0) return;

    const double p = std::clamp(pitch_ratio > 0 ? pitch_ratio : 1.0, 0.25, 4.0);
    const double r = std::clamp(rate > 0 ? rate : 1.0, 0.1, 4.0);
    const int dir = reversed ? -1 : 1;

    // Fast bit-identical path when playing forward at 1.0x tempo and 1.0x pitch.
    if (!reversed && std::fabs(r - 1.0) < 1e-5 && std::fabs(p - 1.0) < 1e-5) {
        st->initialized = false;
        const long long base = std::llround(src_pos_frames);
        for (int i = 0; i < out_frames; ++i) {
            const long long k = base + i;
            if (k >= 0 && static_cast<std::size_t>(k) < src_frames) {
                out[2 * i] = src[2 * k];
                out[2 * i + 1] = src[2 * k + 1];
            }
        }
        return;
    }

    // If caller jumped to a new position (seek), reset overlap state cleanly.
    if (!st->initialized || std::fabs(src_pos_frames - st->last_src_anchor) > st->grain * 4.0 || dir != st->last_dir) {
        st->g[0] = {src_pos_frames - dir * p * st->hop, p, dir, st->hop, true};
        st->g[1] = {src_pos_frames, p, dir, 0, true};
        st->next_spawn = st->hop;
        st->initialized = true;
    }
    st->last_dir = dir;

    const int N = st->grain, H = st->hop, tol = st->tol;
    const auto mono_at = [&](long long idx) -> float {
        if (idx < 0 || static_cast<std::size_t>(idx) >= src_frames) return 0.0f;
        return 0.5f * (src[2 * idx] + src[2 * idx + 1]);
    };

    for (int i = 0; i < out_frames; ++i) {
        if (st->next_spawn <= 0) {
            // Find whichever slot is free (or oldest) and spawn a new WSOLA-aligned grain.
            int slot = (!st->g[0].active || st->g[0].age >= N) ? 0 : 1;
            int other = 1 - slot;
            const double nominal = src_pos_frames + dir * r * i;
            double chosen = nominal;
            if (st->g[other].active) {
                // Natural continuation of the active overlapping grain at its midpoint.
                const double natural = st->g[other].src_start + st->g[other].dir * st->g[other].step * st->g[other].age;
                if (std::fabs(natural - nominal) <= tol * 0.5) {
                    chosen = natural;
                } else {
                    // Coarse-to-fine cross-correlation search over [-tol, +tol] around nominal.
                    const long long nat_i = std::llround(natural);
                    const long long nom_i = std::llround(nominal);
                    const int step = std::max(2, tol / 32);
                    const int cmp_len = std::min(H / 2, 256);
                    auto score = [&](long long cand) -> double {
                        double c = 0.0;
                        for (int k = 0; k < cmp_len; k += 4) {
                            c += static_cast<double>(mono_at(cand + dir * k)) * mono_at(nat_i + dir * k);
                        }
                        return c;
                    };
                    long long best = nom_i;
                    double best_c = -1e300;
                    for (int d = -tol; d <= tol; d += step) {
                        const double sc = score(nom_i + d);
                        if (sc > best_c) { best_c = sc; best = nom_i + d; }
                    }
                    const long long center = best;
                    for (int d = -step; d <= step; ++d) {
                        const double sc = score(center + d);
                        if (sc > best_c) { best_c = sc; best = center + d; }
                    }
                    chosen = static_cast<double>(best);
                }
            }
            st->g[slot] = {chosen, p, dir, 0, true};
            st->next_spawn = H;
        }

        float sumL = 0.0f, sumR = 0.0f, wSum = 0.0f;
        for (int s = 0; s < 2; ++s) {
            auto& gr = st->g[s];
            if (!gr.active) continue;
            const float w = st->win[static_cast<std::size_t>(gr.age)];
            const double pos = gr.src_start + gr.dir * gr.step * gr.age;
            float l = 0, rch = 0;
            sample_linear(src, src_frames, pos, l, rch);
            sumL += l * w;
            sumR += rch * w;
            wSum += w;
            if (++gr.age >= N) gr.active = false;
        }
        if (wSum > 1e-6f) {
            const float inv = 1.0f / wSum;
            out[2 * i] = sumL * inv;
            out[2 * i + 1] = sumR * inv;
        }
        --st->next_spawn;
    }

    st->last_src_anchor = src_pos_frames + dir * r * out_frames;
}

}  // extern "C"
