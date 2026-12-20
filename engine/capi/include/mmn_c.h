/* mmn_c.h — C API of the MixMeister 8 engine (Windows x64 DLL & cross-platform shared library).
 *
 * Rules: strings are UTF-8. What `const char*` returns belongs to the object that gave it and
 * is valid until the next call on that object or until it is freed. Errors are returned in
 * `err` (may be NULL) as text that must be freed with mmn_free_string.
 */
#ifndef MMN_C_H
#define MMN_C_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#  if defined(MMN_C_SHARED)
#    if defined(MMN_C_EXPORTS)
#      define MMN_API __declspec(dllexport)
#    else
#      define MMN_API __declspec(dllimport)
#    endif
#  else
#    define MMN_API
#  endif
#else
#  if defined(__GNUC__) || defined(__clang__)
#    define MMN_API __attribute__((visibility("default")))
#  else
#    define MMN_API
#  endif
#endif

#ifdef __cplusplus
extern "C" {
#endif

MMN_API void mmn_free_string(char* s);
MMN_API void mmn_free_audio(float* p);
MMN_API const char* mmn_version(void);

/* ---------- .mmp playlists ---------------------------------------------------------------------- */

typedef struct mmn_playlist mmn_playlist;

MMN_API mmn_playlist* mmn_playlist_new(void);
MMN_API mmn_playlist* mmn_playlist_open(const char* path, char** err);
MMN_API void mmn_playlist_free(mmn_playlist* p);
/* The whole playlist as JSON (tracks, segments, markers, effects). */
MMN_API const char* mmn_playlist_json(mmn_playlist* p);
/* Replaces the playlist with the one described in JSON (same schema as mmn_playlist_json). What the JSON
 * does not describe (uninterpreted bytes) is kept from the previous playlist, track by track. */
MMN_API int mmn_playlist_set_json(mmn_playlist* p, const char* json, char** err);
MMN_API int mmn_playlist_save(mmn_playlist* p, const char* path, char** err);

/* Tweaks (per-track presets in the library: RIFF "MMDM"). */
/* Track `track` as a Tweak; free `out` with mmn_free_string. 0 = ok. */
MMN_API int mmn_playlist_tweak_blob(mmn_playlist* p, int track, unsigned char** out, size_t* len, char** err);
/* Appends (in the engine) the track of a Tweak to the end of the playlist and returns its JSON (with its "_src"),
 * so it can be put in place of another with mmn_playlist_set_json. Free with mmn_free_string. */
MMN_API char* mmn_playlist_add_tweak_track(mmn_playlist* p, const unsigned char* blob, size_t len, char** err);

/* ---------- Audio ---------------------------------------------------------------------------- */

/* Envelope for drawing the waveform: `bins` absolute maxima (0..1), mono.
 * Returns the duration in seconds, or < 0 if it could not be read. */
MMN_API double mmn_audio_peaks(const char* path, float* out, size_t bins, char** err);

/* Per-band waveform: `out` receives bins * 4 values (overall peak, bass < 200 Hz,
 * mids 200 Hz–2 kHz, treble > 2 kHz), mono. Returns the duration in seconds. */
MMN_API double mmn_audio_peaks3(const char* path, float* out, size_t bins, char** err);

/* Samples to add to a system decoder's timeline to land on the MixMeister 7.8 timeline. */
MMN_API long mmn_audio_mm_offset(const char* path);

/* Decodes any supported audio file (MP3, WAV, and on Windows M4A/AAC/ALAC/FLAC/WMA/AIFF via
 * Media Foundation) onto the MixMeister 7.8 timeline as interleaved stereo float32 PCM.
 * If `target_sr > 0` and differs from native rate, resamples cleanly with Kaiser sinc.
 * Free `*out_interleaved` with `mmn_free_audio`. Returns 0 on success. */
MMN_API int mmn_audio_decode_stereo(const char* path, int target_sr,
                                    float** out_interleaved, size_t* out_frames,
                                    int* out_sr, char** err);

/* Encodes interleaved stereo float32 PCM to an AAC/M4A file (Windows Media Foundation Sink Writer).
 * Returns 0 on success. */
MMN_API int mmn_audio_encode_aac(const char* path, const float* interleaved_stereo,
                                 size_t frames, int sample_rate, int bitrate, char** err);

/* Analysis of one track (tempo, grid, key) as JSON. Free with mmn_free_string. */
MMN_API char* mmn_analyze_json(const char* path, char** err);

/* ---------- Built-in effects (replace the original AIR/NewBlue & macOS AU ones) ------------- */

#define MMN_FX_FLANGER       1   /* rate, depth, feedback, mix */
#define MMN_FX_PHASER        2   /* rate, depth, feedback, stages, mix */
#define MMN_FX_FUZZWAH       3   /* drive, wah freq, resonance, lfo rate, lfo depth, mix */
#define MMN_FX_FILTERGATE    4   /* cutoff, resonance, type (LP/BP/HP), gate rate, gate depth, mix */
#define MMN_FX_STEREOIZER    5   /* width, haas, mix */
#define MMN_FX_GAIN          6   /* zipper-free gain: value = gain / 4 (0.25 = 0 dB) */
#define MMN_FX_LIMITER       7   /* master lookahead limiter: threshold (-12..0 dB), release */
#define MMN_FX_DISTORTION    8   /* drive, squared, cubic, shape mix, bit crush, crush mix, mix */
#define MMN_FX_NONLIN_REVERB 9   /* decay, damping, pre-delay, size, gain, mix */
#define MMN_FX_DELAY        10   /* time, feedback, fdbk damp, mix */
#define MMN_FX_REVERB       11   /* decay, damping, pre-delay, gain, mix */
#define MMN_FX_PARAMETRIC_EQ 12  /* frequency, Q, gain */
#define MMN_FX_MULTILIMIT   13   /* input, output, low, low-mid, high-mid, high, attack, release */
#define MMN_FX_PEAK_LIMITER 14   /* attack, release, gain */
#define MMN_FX_COMPRESSOR   15   /* threshold, headroom, attack, release, gain */
#define MMN_FX_LOWPASS      16   /* cutoff, resonance */
#define MMN_FX_HIGHPASS     17   /* cutoff, resonance */
#define MMN_FX_EQ3          18   /* 3-band DJ EQ: bass, mid, treble (normalized -50..+12 dB) */

typedef struct mmn_fx mmn_fx;
MMN_API int mmn_fx_param_count(int kind);
MMN_API float mmn_fx_param_default(int kind, int param);
MMN_API mmn_fx* mmn_fx_new(int kind, double sample_rate, int channels);
MMN_API void mmn_fx_free(mmn_fx* fx);
/* Normalized parameters 0..1. They may be changed from another thread while processing. */
MMN_API void mmn_fx_set(mmn_fx* fx, int param, float value);
MMN_API float mmn_fx_get(mmn_fx* fx, int param);
MMN_API void mmn_fx_reset(mmn_fx* fx);
/* Delay introduced by the effect (samples): only the lookahead limiter. */
MMN_API int mmn_fx_latency(mmn_fx* fx);
/* Processes in place; `right` may be NULL (mono). */
MMN_API void mmn_fx_process(mmn_fx* fx, float* left, float* right, int frames);

/* ---------- Real-time / offline pitch-preserving time stretcher (WSOLA) --------------------- */

typedef struct mmn_stretcher mmn_stretcher;
MMN_API mmn_stretcher* mmn_stretcher_new(double sample_rate);
MMN_API void mmn_stretcher_free(mmn_stretcher* st);
MMN_API void mmn_stretcher_reset(mmn_stretcher* st);
/* Renders `out_frames` of stereo interleaved float32 audio from `src_interleaved` (stereo, `src_frames`)
 * starting at `src_pos_frames`, advancing at `rate` (tempo multiplier) while preserving pitch
 * (or shifting pitch by `pitch_ratio` = 2^(semitones/12)). Supports `reversed != 0`. */
MMN_API void mmn_stretcher_render(mmn_stretcher* st,
                                  const float* src_interleaved, size_t src_frames,
                                  double src_pos_frames, double rate, double pitch_ratio,
                                  int reversed, float* out_interleaved, int out_frames);

/* ---------- Loudness (ITU-R BS.1770-4 / EBU R128) -------------------------------------------- */

typedef struct mmn_loud mmn_loud;
MMN_API mmn_loud* mmn_loud_new(double sample_rate, int channels);
MMN_API void mmn_loud_free(mmn_loud* m);
MMN_API void mmn_loud_add(mmn_loud* m, const float* left, const float* right, int frames);
MMN_API double mmn_loud_integrated(mmn_loud* m);     /* LUFS, with gates */
MMN_API double mmn_loud_momentary(mmn_loud* m);      /* LUFS, last 400 ms */
MMN_API double mmn_loud_shortterm(mmn_loud* m);      /* LUFS, last 3 s */
MMN_API double mmn_loud_truepeak_db(mmn_loud* m);    /* dBTP (x4 oversampling) */

/* ---------- Windows WASAPI Audio Output ------------------------------------------------------ */

typedef struct mmn_wasapi_stream mmn_wasapi_stream;
typedef void (*mmn_audio_callback)(float* interleaved_stereo, int frames, void* userdata);

/* Lists active audio render endpoints as JSON: [{"id":"...","name":"...","is_default":bool}].
 * Free with mmn_free_string. */
MMN_API char* mmn_wasapi_list_outputs_json(void);

/* Starts shared-mode WASAPI stereo float32 playback on `device_id` (NULL or "" = system default).
 * `actual_sr` receives the active playback sample rate. */
MMN_API mmn_wasapi_stream* mmn_wasapi_start(const char* device_id, int preferred_sr,
                                            mmn_audio_callback cb, void* userdata,
                                            int* actual_sr, char** err);
MMN_API void mmn_wasapi_stop(mmn_wasapi_stream* stream);

#ifdef __cplusplus
}
#endif
#endif
