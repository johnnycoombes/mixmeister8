// mmn_wasapi.cpp — Windows WASAPI low-latency audio output, device enumeration,
// and Windows Media Foundation AAC/M4A file encoding.
// On non-Windows hosts (Linux CI/unit tests), provides clean stubs so libmmn_c.so builds.
#include "mmn_c.h"
#include "../src/util/json.hpp"
#include "../src/util/fs_path.hpp"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdlib>
#include <cstring>
#include <string>
#include <thread>
#include <vector>

namespace J = mmn::json;

namespace {

char* dup_str(const std::string& s) {
    auto* p = static_cast<char*>(std::malloc(s.size() + 1));
    if (p) std::memcpy(p, s.c_str(), s.size() + 1);
    return p;
}

void set_err(char** err, const std::string& msg) {
    if (err) *err = dup_str(msg);
}

}  // namespace

#if defined(_WIN32)

#include <objbase.h>
#include <mmreg.h>
#include <audioclient.h>
#include <avrt.h>
#include <mmdeviceapi.h>
#include <propsys.h>
#include <propvarutil.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>

#ifndef AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
#define AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM 0x80000000
#endif
#ifndef AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY
#define AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY 0x08000000
#endif

namespace {

// PKEY_Device_FriendlyName = {a45c254e-df1c-4efd-8020-67d146a850e0}, pid 14
const PROPERTYKEY kPkeyDeviceFriendlyName = {
    {0xa45c254e, 0xdf1c, 0x4efd, {0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0}}, 14
};

// KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = {00000003-0000-0010-8000-00aa00389b71}
const GUID kSubtypeIeeeFloat = {
    0x00000003, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71}
};

}  // namespace

struct mmn_wasapi_stream {
    std::string device_id;
    int sample_rate = 44100;
    mmn_audio_callback cb = nullptr;
    void* userdata = nullptr;
    std::atomic<bool> running{false};
    std::atomic<bool> ready{false};
    std::string init_error;
    std::thread worker;
};

namespace {

std::string device_friendly_name(IMMDevice* dev) {
    IPropertyStore* props = nullptr;
    if (FAILED(dev->OpenPropertyStore(STGM_READ, &props)) || !props) return "Audio Output";
    PROPVARIANT var;
    PropVariantInit(&var);
    std::string name = "Audio Output";
    if (SUCCEEDED(props->GetValue(kPkeyDeviceFriendlyName, &var)) && var.vt == VT_LPWSTR && var.pwszVal) {
        name = mmn::to_utf8(var.pwszVal);
    }
    PropVariantClear(&var);
    props->Release();
    return name;
}

std::string device_id_utf8(IMMDevice* dev) {
    LPWSTR wid = nullptr;
    if (FAILED(dev->GetId(&wid)) || !wid) return {};
    std::string id = mmn::to_utf8(wid);
    CoTaskMemFree(wid);
    return id;
}

void wasapi_thread_main(mmn_wasapi_stream* s) {
    const HRESULT hrCom = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    struct ComGuard { bool ok; ~ComGuard() { if (ok) CoUninitialize(); } } com{SUCCEEDED(hrCom)};

    IMMDeviceEnumerator* enumerator = nullptr;
    IMMDevice* device = nullptr;
    IAudioClient* client = nullptr;
    IAudioRenderClient* render = nullptr;
    HANDLE ev = nullptr;
    HANDLE mmcss = nullptr;

    auto cleanup = [&]() {
        if (mmcss) { AvRevertMmThreadCharacteristics(mmcss); mmcss = nullptr; }
        if (client) { client->Stop(); client->Release(); client = nullptr; }
        if (render) { render->Release(); render = nullptr; }
        if (device) { device->Release(); device = nullptr; }
        if (enumerator) { enumerator->Release(); enumerator = nullptr; }
        if (ev) { CloseHandle(ev); ev = nullptr; }
    };

    HRESULT hr = CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
                                  __uuidof(IMMDeviceEnumerator), reinterpret_cast<void**>(&enumerator));
    if (FAILED(hr) || !enumerator) {
        s->init_error = "Failed to create MMDeviceEnumerator";
        s->ready = true;
        cleanup();
        return;
    }

    if (!s->device_id.empty()) {
        const std::wstring wid = mmn::to_wstring(s->device_id);
        hr = enumerator->GetDevice(wid.c_str(), &device);
    }
    if (!device) {
        hr = enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &device);
    }
    if (FAILED(hr) || !device) {
        s->init_error = "No Windows audio output device available";
        s->ready = true;
        cleanup();
        return;
    }

    hr = device->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, reinterpret_cast<void**>(&client));
    if (FAILED(hr) || !client) {
        s->init_error = "Failed to activate WASAPI IAudioClient";
        s->ready = true;
        cleanup();
        return;
    }

    WAVEFORMATEX* mixFmt = nullptr;
    if (SUCCEEDED(client->GetMixFormat(&mixFmt)) && mixFmt) {
        if (s->sample_rate <= 0) s->sample_rate = static_cast<int>(mixFmt->nSamplesPerSec);
        CoTaskMemFree(mixFmt);
    }
    if (s->sample_rate <= 0) s->sample_rate = 44100;

    WAVEFORMATEXTENSIBLE fmt{};
    fmt.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
    fmt.Format.nChannels = 2;
    fmt.Format.nSamplesPerSec = static_cast<DWORD>(s->sample_rate);
    fmt.Format.wBitsPerSample = 32;
    fmt.Format.nBlockAlign = 8;
    fmt.Format.nAvgBytesPerSec = fmt.Format.nSamplesPerSec * fmt.Format.nBlockAlign;
    fmt.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
    fmt.Samples.wValidBitsPerSample = 32;
    fmt.dwChannelMask = SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT;
    fmt.SubFormat = kSubtypeIeeeFloat;

    const REFERENCE_TIME hnsDuration = 200000;  // 20 ms shared-mode buffer
    const DWORD flags = AUDCLNT_STREAMFLAGS_EVENTCALLBACK |
                        AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM |
                        AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
    hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, hnsDuration, 0,
                            reinterpret_cast<const WAVEFORMATEX*>(&fmt), nullptr);
    if (FAILED(hr)) {
        // Fallback: retry without AUTOCONVERTPCM using the device's native mix sample rate.
        WAVEFORMATEX* nat = nullptr;
        if (SUCCEEDED(client->GetMixFormat(&nat)) && nat) {
            s->sample_rate = static_cast<int>(nat->nSamplesPerSec);
            fmt.Format.nSamplesPerSec = nat->nSamplesPerSec;
            fmt.Format.nAvgBytesPerSec = fmt.Format.nSamplesPerSec * fmt.Format.nBlockAlign;
            CoTaskMemFree(nat);
        }
        hr = client->Initialize(AUDCLNT_SHAREMODE_SHARED, AUDCLNT_STREAMFLAGS_EVENTCALLBACK,
                                hnsDuration, 0, reinterpret_cast<const WAVEFORMATEX*>(&fmt), nullptr);
    }
    if (FAILED(hr)) {
        s->init_error = "WASAPI IAudioClient::Initialize failed";
        s->ready = true;
        cleanup();
        return;
    }

    ev = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (!ev || FAILED(client->SetEventHandle(ev))) {
        s->init_error = "WASAPI SetEventHandle failed";
        s->ready = true;
        cleanup();
        return;
    }

    hr = client->GetService(__uuidof(IAudioRenderClient), reinterpret_cast<void**>(&render));
    if (FAILED(hr) || !render) {
        s->init_error = "WASAPI GetService(IAudioRenderClient) failed";
        s->ready = true;
        cleanup();
        return;
    }

    UINT32 bufferFrames = 0;
    client->GetBufferSize(&bufferFrames);

    // Pre-fill initial buffer with silence before starting playback.
    BYTE* initData = nullptr;
    if (SUCCEEDED(render->GetBuffer(bufferFrames, &initData)) && initData) {
        std::memset(initData, 0, static_cast<std::size_t>(bufferFrames) * 2 * sizeof(float));
        render->ReleaseBuffer(bufferFrames, 0);
    }

    DWORD taskIdx = 0;
    mmcss = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIdx);

    hr = client->Start();
    if (FAILED(hr)) {
        s->init_error = "WASAPI IAudioClient::Start failed";
        s->ready = true;
        cleanup();
        return;
    }

    s->running = true;
    s->ready = true;

    while (s->running.load(std::memory_order_relaxed)) {
        const DWORD wait = WaitForSingleObject(ev, 50);
        if (!s->running.load(std::memory_order_relaxed)) break;
        if (wait != WAIT_OBJECT_0 && wait != WAIT_TIMEOUT) break;

        UINT32 padding = 0;
        if (FAILED(client->GetCurrentPadding(&padding))) break;
        const UINT32 avail = bufferFrames > padding ? bufferFrames - padding : 0;
        if (avail == 0) continue;

        BYTE* data = nullptr;
        if (SUCCEEDED(render->GetBuffer(avail, &data)) && data) {
            auto* out = reinterpret_cast<float*>(data);
            if (s->cb) s->cb(out, static_cast<int>(avail), s->userdata);
            else std::memset(out, 0, static_cast<std::size_t>(avail) * 2 * sizeof(float));
            render->ReleaseBuffer(avail, 0);
        }
    }

    cleanup();
}

}  // namespace

extern "C" {

char* mmn_wasapi_list_outputs_json(void) {
    const HRESULT hrCom = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    struct ComGuard { bool ok; ~ComGuard() { if (ok) CoUninitialize(); } } com{SUCCEEDED(hrCom)};

    J::Array arr;
    IMMDeviceEnumerator* enumerator = nullptr;
    if (SUCCEEDED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL,
                                   __uuidof(IMMDeviceEnumerator), reinterpret_cast<void**>(&enumerator))) && enumerator) {
        std::string defId;
        IMMDevice* defDev = nullptr;
        if (SUCCEEDED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &defDev)) && defDev) {
            defId = device_id_utf8(defDev);
            defDev->Release();
        }
        IMMDeviceCollection* col = nullptr;
        if (SUCCEEDED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &col)) && col) {
            UINT count = 0;
            col->GetCount(&count);
            for (UINT i = 0; i < count; ++i) {
                IMMDevice* d = nullptr;
                if (SUCCEEDED(col->Item(i, &d)) && d) {
                    const std::string id = device_id_utf8(d);
                    const std::string name = device_friendly_name(d);
                    arr.emplace_back(J::Object{{"id", id}, {"name", name}, {"is_default", !defId.empty() && id == defId}});
                    d->Release();
                }
            }
            col->Release();
        }
        enumerator->Release();
    }
    return dup_str(J::dump(J::Value(arr)));
}

mmn_wasapi_stream* mmn_wasapi_start(const char* device_id, int preferred_sr,
                                    mmn_audio_callback cb, void* userdata,
                                    int* actual_sr, char** err) {
    auto* s = new mmn_wasapi_stream;
    if (device_id && *device_id) s->device_id = device_id;
    s->sample_rate = preferred_sr > 0 ? preferred_sr : 44100;
    s->cb = cb;
    s->userdata = userdata;
    s->worker = std::thread(wasapi_thread_main, s);
    while (!s->ready.load(std::memory_order_acquire)) {
        std::this_thread::sleep_for(std::chrono::milliseconds(1));
    }
    if (!s->init_error.empty()) {
        set_err(err, s->init_error);
        if (s->worker.joinable()) s->worker.join();
        delete s;
        return nullptr;
    }
    if (actual_sr) *actual_sr = s->sample_rate;
    return s;
}

void mmn_wasapi_stop(mmn_wasapi_stream* s) {
    if (!s) return;
    s->running.store(false, std::memory_order_release);
    if (s->worker.joinable()) s->worker.join();
    delete s;
}

int mmn_audio_encode_aac(const char* path, const float* interleaved_stereo,
                         size_t frames, int sample_rate, int bitrate, char** err) {
    if (!path || !interleaved_stereo || frames == 0 || sample_rate <= 0) {
        set_err(err, "invalid AAC encode arguments");
        return -1;
    }
    struct Guard {
        bool com = false, mf = false;
        Guard() {
            com = SUCCEEDED(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
            mf = SUCCEEDED(MFStartup(MF_VERSION, MFSTARTUP_LITE));
        }
        ~Guard() {
            if (mf) MFShutdown();
            if (com) CoUninitialize();
        }
    } g;
    if (!g.mf) { set_err(err, "Media Foundation failed to start"); return -1; }

    IMFSinkWriter* writer = nullptr;
    const std::wstring wpath = mmn::to_wstring(path);
    HRESULT hr = MFCreateSinkWriterFromURL(wpath.c_str(), nullptr, nullptr, &writer);
    if (FAILED(hr) || !writer) { set_err(err, "MFCreateSinkWriterFromURL failed"); return -1; }
    struct WGuard { IMFSinkWriter* w; ~WGuard() { if (w) w->Release(); } } wg{writer};

    IMFMediaType* outType = nullptr;
    MFCreateMediaType(&outType);
    outType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
    outType->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_AAC);
    outType->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
    outType->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, static_cast<UINT32>(sample_rate));
    outType->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
    outType->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, static_cast<UINT32>(std::max(64000, bitrate) / 8));
    DWORD streamIndex = 0;
    hr = writer->AddStream(outType, &streamIndex);
    outType->Release();
    if (FAILED(hr)) { set_err(err, "AAC encoder stream setup failed"); return -1; }

    IMFMediaType* inType = nullptr;
    MFCreateMediaType(&inType);
    inType->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
    inType->SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
    inType->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, 16);
    inType->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, static_cast<UINT32>(sample_rate));
    inType->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS, 2);
    inType->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT, 4);
    inType->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND, static_cast<UINT32>(sample_rate * 4));
    hr = writer->SetInputMediaType(streamIndex, inType, nullptr);
    inType->Release();
    if (FAILED(hr)) { set_err(err, "AAC encoder input format rejected"); return -1; }

    if (FAILED(writer->BeginWriting())) { set_err(err, "AAC BeginWriting failed"); return -1; }

    const std::size_t chunkFrames = 4096;
    std::size_t offset = 0;
    while (offset < frames) {
        const std::size_t n = std::min(chunkFrames, frames - offset);
        const DWORD bytes = static_cast<DWORD>(n * 4);
        IMFMediaBuffer* buf = nullptr;
        if (FAILED(MFCreateMemoryBuffer(bytes, &buf)) || !buf) { set_err(err, "MFCreateMemoryBuffer failed"); return -1; }
        BYTE* dst = nullptr;
        buf->Lock(&dst, nullptr, nullptr);
        auto* pcm = reinterpret_cast<std::int16_t*>(dst);
        for (std::size_t i = 0; i < n * 2; ++i) {
            const float v = std::clamp(interleaved_stereo[offset * 2 + i], -1.0f, 1.0f);
            pcm[i] = static_cast<std::int16_t>(std::lrint(v * 32767.0f));
        }
        buf->Unlock();
        buf->SetCurrentLength(bytes);

        IMFSample* sample = nullptr;
        MFCreateSample(&sample);
        sample->AddBuffer(buf);
        buf->Release();
        const LONGLONG ts = static_cast<LONGLONG>((static_cast<double>(offset) * 10000000.0) / sample_rate);
        const LONGLONG dur = static_cast<LONGLONG>((static_cast<double>(n) * 10000000.0) / sample_rate);
        sample->SetSampleTime(ts);
        sample->SetSampleDuration(dur);
        hr = writer->WriteSample(streamIndex, sample);
        sample->Release();
        if (FAILED(hr)) { set_err(err, "AAC WriteSample failed"); return -1; }
        offset += n;
    }

    if (FAILED(writer->Finalize())) { set_err(err, "AAC Finalize failed"); return -1; }
    return 0;
}

}  // extern "C"

#else  // Non-Windows host (Linux unit tests)

struct mmn_wasapi_stream { int unused = 0; };

extern "C" {

char* mmn_wasapi_list_outputs_json(void) {
    return dup_str("[]");
}

mmn_wasapi_stream* mmn_wasapi_start(const char*, int, mmn_audio_callback, void*, int*, char** err) {
    set_err(err, "WASAPI audio output is only available on Windows");
    return nullptr;
}

void mmn_wasapi_stop(mmn_wasapi_stream*) {}

int mmn_audio_encode_aac(const char*, const float*, size_t, int, int, char** err) {
    set_err(err, "Media Foundation AAC encoding is only available on Windows");
    return -1;
}

}  // extern "C"

#endif
