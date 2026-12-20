// Audio read and write. MP3 via minimp3 (CC0); WAV with our own reader;
// on Windows, M4A/AAC/ALAC/FLAC/WMA/AIFF via Windows Media Foundation.
#define MINIMP3_IMPLEMENTATION
#define MINIMP3_FLOAT_OUTPUT
#include "minimp3_ex.h"

#include "mmn/audio.hpp"
#include "../util/fs_path.hpp"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstring>
#include <fstream>
#include <numbers>
#include <stdexcept>

#if defined(_WIN32)
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <objbase.h>
#endif

namespace mmn {
namespace {

std::vector<std::uint8_t> slurp(const std::string& path) {
    std::ifstream f(fs_path(path), std::ios::binary);
    if (!f) throw std::runtime_error("cannot open: " + path);
    return {std::istreambuf_iterator<char>(f), std::istreambuf_iterator<char>()};
}

template <class T> T rd(const std::uint8_t* p) {
    T v;
    std::memcpy(&v, p, sizeof v);
    return v;
}

Buffer decode_wav(const std::vector<std::uint8_t>& d, const std::string& path) {
    if (d.size() < 12 || std::memcmp(d.data(), "RIFF", 4) || std::memcmp(d.data() + 8, "WAVE", 4))
        throw std::runtime_error("invalid WAV: " + path);
    int fmt = 0, chans = 0, rate = 0, bits = 0;
    const std::uint8_t* data = nullptr;
    std::size_t data_len = 0;
    for (std::size_t p = 12; p + 8 <= d.size();) {
        auto len = rd<std::uint32_t>(&d[p + 4]);
        const std::uint8_t* body = &d[p + 8];
        std::size_t avail = std::min<std::size_t>(len, d.size() - p - 8);
        if (!std::memcmp(&d[p], "fmt ", 4) && avail >= 16) {
            fmt = rd<std::uint16_t>(body);
            chans = rd<std::uint16_t>(body + 2);
            rate = static_cast<int>(rd<std::uint32_t>(body + 4));
            bits = rd<std::uint16_t>(body + 14);
            if (fmt == 0xFFFE && avail >= 26) fmt = rd<std::uint16_t>(body + 24);  // extensible
        } else if (!std::memcmp(&d[p], "data", 4)) {
            data = body;
            data_len = avail;
        }
        p += 8 + len + (len & 1);
    }
    if (!data || chans <= 0 || rate <= 0) throw std::runtime_error("WAV missing fmt/data: " + path);
    if (!((fmt == 1 && (bits == 16 || bits == 24 || bits == 32)) || (fmt == 3 && bits == 32)))
        throw std::runtime_error("unsupported WAV format: " + path);
    const int bps = bits / 8;
    const std::size_t n = data_len / (static_cast<std::size_t>(bps) * chans);
    Buffer b;
    b.sample_rate = rate;
    b.ch.assign(chans, std::vector<float>(n));
    for (std::size_t i = 0; i < n; ++i)
        for (int c = 0; c < chans; ++c) {
            const std::uint8_t* s = data + (i * chans + c) * bps;
            float v;
            if (fmt == 3) v = rd<float>(s);
            else if (bits == 16) v = rd<std::int16_t>(s) / 32768.0f;
            else if (bits == 24) v = static_cast<float>((std::int32_t(s[0] << 8 | s[1] << 16 | s[2] << 24)) >> 8) / 8388608.0f;
            else v = static_cast<float>(rd<std::int32_t>(s) / 2147483648.0);
            b.ch[c][i] = v;
        }
    return b;
}

/// Header of the first MP3 frame: whether it is “Xing” (VBR) or “Info” (CBR), samples per frame
/// and encoder delay from the LAME tag (in samples, already including the decoder's 529,
/// as minimp3 counts them; 0 if there is no tag).
struct Mp3Head { bool xing = false, info = false; int frame_samples = 1152, delay = 0; };
Mp3Head mp3_head(const std::uint8_t* p, std::size_t n) {
    Mp3Head h;
    const std::uint8_t* buf = p;
    std::size_t size = n;
    mp3dec_skip_id3(&buf, &size);
    int free_format = 0, frame_bytes = 0;
    const int at = mp3d_find_frame(buf, static_cast<int>(std::min<std::size_t>(size, 1 << 20)), &free_format, &frame_bytes);
    if (!frame_bytes) return h;
    const std::uint8_t* f = buf + at;
    h.frame_samples = hdr_frame_samples(f);
    uint32_t frames = 0;
    int delay = 0, padding = 0;
    if (mp3dec_check_vbrtag(f, frame_bytes, &frames, &delay, &padding) > 0) {
        const auto e = f + std::min(frame_bytes, 200);
        static constexpr char kInfo[] = {'I', 'n', 'f', 'o'};
        h.info = std::search(f, e, kInfo, kInfo + 4) != e;
        h.xing = !h.info;
        h.delay = delay;
    }
    return h;
}

/// MixMeister 7.8 decodes MP3s without trimming anything: the “Info” frame of LAME CBRs plays
/// as a silent frame and the encoder delay is not subtracted (it does skip the “Xing” of
/// VBRs). minimp3 skips both and trims the delay. Measured on 4175 library tracks
/// against their .mxm files (29-10-2026): with “Info” MixMeister's marks fell 51 ms (1152 + 1105
/// samples) later than our analysis, with “Xing” 25 ms (1105), with no header 0.
/// Samples to put in front of minimp3's output to land on the original timeline.
/// Also, its decoder delivers audio 375 samples earlier than minimp3 (−8.5 ms median across
/// the three header types, n = 3607; WAVs, with no decoder, give 0.2 ms).
constexpr int kMixMeisterMp3Advance = 375;
int mixmeister_lead(const Mp3Head& h) {
    return (h.info ? h.frame_samples : 0) + ((h.info || h.xing) ? h.delay : 0) - kMixMeisterMp3Advance;
}
/// M4A/AAC: the original (QuickTime) delivers audio 282 samples earlier than Core Audio today
/// (−6.4 ms median, n = 56).
constexpr int kMixMeisterMp4Advance = 282;

/// Puts `lead` samples of silence in front (or removes −lead from the start).
void shift_start(Buffer& b, long lead) {
    for (auto& c : b.ch) {
        if (lead > 0) c.insert(c.begin(), static_cast<std::size_t>(lead), 0.0f);
        else if (lead < 0) c.erase(c.begin(), c.begin() + std::min<std::size_t>(c.size(), static_cast<std::size_t>(-lead)));
    }
}

Buffer decode_mp3(const std::vector<std::uint8_t>& d, const std::string& path) {
    mp3dec_t dec;
    mp3dec_file_info_t info{};
    if (mp3dec_load_buf(&dec, d.data(), d.size(), &info, nullptr, nullptr) || !info.buffer || info.channels <= 0) {
        std::free(info.buffer);
        throw std::runtime_error("undecodable MP3: " + path);
    }
    Buffer b;
    b.sample_rate = info.hz;
    const std::size_t n = info.samples / info.channels;
    b.ch.assign(info.channels, std::vector<float>(n));
    for (std::size_t i = 0; i < n; ++i)
        for (int c = 0; c < info.channels; ++c) b.ch[c][i] = info.buffer[i * info.channels + c];
    std::free(info.buffer);
    shift_start(b, mixmeister_lead(mp3_head(d.data(), d.size())));
    return b;
}

double bessel_i0(double x) {
    double s = 1, t = 1;
    for (int k = 1; k < 40; ++k) {
        t *= (x / (2 * k)) * (x / (2 * k));
        s += t;
        if (t < 1e-12 * s) break;
    }
    return s;
}


#if defined(_WIN32)
/// Decodes any format Windows Media Foundation understands (M4A/AAC/ALAC, FLAC, WMA, AIFF, etc.)
/// to planar float32 PCM.
Buffer decode_media_foundation(const std::string& path) {
    struct ComMfGuard {
        bool com = false, mf = false;
        ComMfGuard() {
            const HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
            com = SUCCEEDED(hr);
            mf = SUCCEEDED(MFStartup(MF_VERSION, MFSTARTUP_LITE));
        }
        ~ComMfGuard() {
            if (mf) MFShutdown();
            if (com) CoUninitialize();
        }
    } guard;
    if (!guard.mf) throw std::runtime_error("Media Foundation failed to initialize");

    const std::wstring wpath = to_wstring(path);
    IMFSourceReader* reader = nullptr;
    if (FAILED(MFCreateSourceReaderFromURL(wpath.c_str(), nullptr, &reader)) || !reader)
        throw std::runtime_error("Media Foundation cannot open: " + path);
    struct ReaderGuard { IMFSourceReader* r; ~ReaderGuard() { if (r) r->Release(); } } rg{reader};

    reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_ALL_STREAMS), FALSE);
    reader->SetStreamSelection(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), TRUE);

    IMFMediaType* partial = nullptr;
    if (FAILED(MFCreateMediaType(&partial))) throw std::runtime_error("MFCreateMediaType failed");
    partial->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
    partial->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_Float);
    const HRESULT hrSet = reader->SetCurrentMediaType(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), nullptr, partial);
    partial->Release();
    if (FAILED(hrSet)) throw std::runtime_error("Media Foundation cannot decode to float PCM: " + path);

    IMFMediaType* actual = nullptr;
    if (FAILED(reader->GetCurrentMediaType(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), &actual)) || !actual)
        throw std::runtime_error("Media Foundation cannot query audio format: " + path);
    UINT32 ch = 0, sr = 0;
    actual->GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, &ch);
    actual->GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, &sr);
    actual->Release();
    if (ch == 0 || sr == 0) throw std::runtime_error("unknown audio format: " + path);

    Buffer b;
    b.sample_rate = static_cast<int>(sr);
    b.ch.assign(ch, {});

    for (;;) {
        DWORD flags = 0;
        IMFSample* sample = nullptr;
        const HRESULT hr = reader->ReadSample(static_cast<DWORD>(MF_SOURCE_READER_FIRST_AUDIO_STREAM), 0, nullptr, &flags, nullptr, &sample);
        if (FAILED(hr)) throw std::runtime_error("Media Foundation decode error: " + path);
        if (flags & MF_SOURCE_READERF_ENDOFSTREAM) {
            if (sample) sample->Release();
            break;
        }
        if (!sample) continue;
        IMFMediaBuffer* buf = nullptr;
        if (SUCCEEDED(sample->ConvertToContiguousBuffer(&buf)) && buf) {
            BYTE* ptr = nullptr;
            DWORD len = 0;
            if (SUCCEEDED(buf->Lock(&ptr, nullptr, &len)) && ptr && len > 0) {
                const auto* flt = reinterpret_cast<const float*>(ptr);
                const std::size_t frames = len / (sizeof(float) * ch);
                for (UINT32 c = 0; c < ch; ++c) {
                    auto& dst = b.ch[c];
                    const std::size_t base = dst.size();
                    dst.resize(base + frames);
                    for (std::size_t i = 0; i < frames; ++i) dst[base + i] = flt[i * ch + c];
                }
                buf->Unlock();
            }
            buf->Release();
        }
        sample->Release();
    }
    if (b.frames() == 0) throw std::runtime_error("no audio: " + path);
    return b;
}
#endif

}  // namespace

Buffer read_audio(const std::string& path) {
    auto d = slurp(path);
    if (d.size() >= 12 && !std::memcmp(d.data(), "RIFF", 4) && !std::memcmp(d.data() + 8, "WAVE", 4))
        return decode_wav(d, path);
#if defined(_WIN32)
    // MP4 container (m4a/aac/alac): 'ftyp' at byte 4. AIFF: 'FORM'. FLAC: 'fLaC'. WMA/ASF: 30 26 B2 75.
    const bool mp4 = d.size() >= 8 && !std::memcmp(d.data() + 4, "ftyp", 4);
    const bool asf = d.size() >= 4 && d[0] == 0x30 && d[1] == 0x26 && d[2] == 0xB2 && d[3] == 0x75;
    const bool other = d.size() >= 4 && (!std::memcmp(d.data(), "FORM", 4) || !std::memcmp(d.data(), "fLaC", 4) || asf);
    if (mp4) { auto b = decode_media_foundation(path); shift_start(b, -kMixMeisterMp4Advance); return b; }
    if (other) return decode_media_foundation(path);
#endif
    return decode_mp3(d, path);
}

long mixmeister_offset_frames(const std::string& path, bool system_decoder) {
    std::ifstream f(fs_path(path), std::ios::binary);
    if (!f) return 0;
    std::vector<std::uint8_t> d(1 << 20);
    f.read(reinterpret_cast<char*>(d.data()), static_cast<std::streamsize>(d.size()));
    d.resize(static_cast<std::size_t>(f.gcount()));
    if (!system_decoder) return 0;            // read_audio already decodes onto the original timeline
    if (d.size() >= 12 && !std::memcmp(d.data(), "RIFF", 4)) return 0;
    if (d.size() >= 8 && !std::memcmp(d.data() + 4, "ftyp", 4)) return -kMixMeisterMp4Advance;
    if (d.size() >= 4 && (!std::memcmp(d.data(), "FORM", 4) || !std::memcmp(d.data(), "fLaC", 4))) return 0;
    const Mp3Head h = mp3_head(d.data(), d.size());
    const bool lame = (h.info || h.xing) && h.delay > 0;
    return lame ? mixmeister_lead(h) : (h.info ? h.frame_samples : 0) + 529 - kMixMeisterMp3Advance;
}

void write_wav16(const std::string& path, const Buffer& b) {
    std::ofstream f(fs_path(path), std::ios::binary);
    if (!f) throw std::runtime_error("cannot write: " + path);
    const std::uint32_t n = static_cast<std::uint32_t>(b.frames()), c = b.channels();
    const std::uint32_t data = n * c * 2, rate = b.sample_rate;
    auto u32 = [&](std::uint32_t v) { f.write(reinterpret_cast<const char*>(&v), 4); };
    auto u16 = [&](std::uint16_t v) { f.write(reinterpret_cast<const char*>(&v), 2); };
    f.write("RIFF", 4); u32(36 + data); f.write("WAVEfmt ", 8); u32(16);
    u16(1); u16(static_cast<std::uint16_t>(c)); u32(rate); u32(rate * c * 2); u16(static_cast<std::uint16_t>(c * 2)); u16(16);
    f.write("data", 4); u32(data);
    std::vector<std::int16_t> row(c);
    for (std::uint32_t i = 0; i < n; ++i) {
        for (std::uint32_t k = 0; k < c; ++k)
            row[k] = static_cast<std::int16_t>(std::lrint(std::clamp(b.ch[k][i], -1.0f, 1.0f) * 32767.0f));
        f.write(reinterpret_cast<const char*>(row.data()), 2 * c);
    }
}

std::vector<float> to_mono(const Buffer& b) {
    std::vector<float> m(b.frames(), 0.0f);
    if (b.ch.empty()) return m;
    const float g = 1.0f / b.channels();
    for (const auto& c : b.ch)
        for (std::size_t i = 0; i < m.size(); ++i) m[i] += c[i] * g;
    return m;
}

std::vector<float> resample(std::span<const float> x, int from, int to) {
    if (from <= 0 || to <= 0) throw std::invalid_argument("invalid sample rate");
    if (from == to) return {x.begin(), x.end()};
    const double ratio = static_cast<double>(to) / from;
    const std::size_t n_out = static_cast<std::size_t>(std::llround(x.size() * ratio));
    const double cutoff = std::min(1.0, ratio) * 0.95;  // fraction of input Nyquist
    const int half = static_cast<int>(std::ceil(24 / cutoff));
    const double beta = 8.6, i0b = bessel_i0(beta);
    // Kernel tabulated at 1/1024 of a sample, linearly interpolated: error < 1e-6.
    constexpr int kOver = 1024;
    std::vector<double> table(static_cast<std::size_t>(half) * kOver + 2, 0.0);
    for (std::size_t i = 0; i < table.size(); ++i) {
        const double u = static_cast<double>(i) / kOver, r = u / half;
        if (r >= 1) break;
        const double a = std::numbers::pi * cutoff * u;
        const double sinc = a < 1e-12 ? 1.0 : std::sin(a) / a;
        table[i] = cutoff * sinc * bessel_i0(beta * std::sqrt(1 - r * r)) / i0b;
    }
    auto kernel = [&](double u) {
        u = std::abs(u) * kOver;
        const auto i = static_cast<std::size_t>(u);
        if (i + 1 >= table.size()) return 0.0;
        const double f = u - static_cast<double>(i);
        return table[i] + f * (table[i + 1] - table[i]);
    };
    std::vector<float> y(n_out);
    const long len = static_cast<long>(x.size());
    for (std::size_t j = 0; j < n_out; ++j) {
        const double t = j / ratio;
        const long c = static_cast<long>(std::floor(t));
        double acc = 0;
        for (long k = std::max(0L, c - half + 1); k <= std::min(len - 1, c + half); ++k) acc += x[k] * kernel(t - k);
        y[j] = static_cast<float>(acc);
    }
    return y;
}

}  // namespace mmn
