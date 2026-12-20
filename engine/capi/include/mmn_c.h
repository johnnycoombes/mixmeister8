/* mmn_c.h — C API of the MixMeister 8 engine, for the app (Swift) and any other client.
 *
 * Rules: strings are UTF-8. What `const char*` returns belongs to the object that gave it and
 * is valid until the next call on that object or until it is freed. Errors are returned in
 * `err` (may be NULL) as text that must be freed with mmn_free_string.
 */
#ifndef MMN_C_H
#define MMN_C_H

#include <stddef.h>
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

void mmn_free_string(char* s);
const char* mmn_version(void);

/* ---------- .mmp playlists ---------------------------------------------------------------------- */

typedef struct mmn_playlist mmn_playlist;

mmn_playlist* mmn_playlist_new(void);
mmn_playlist* mmn_playlist_open(const char* path, char** err);
void mmn_playlist_free(mmn_playlist* p);
/* The whole playlist as JSON (tracks, segments, markers, effects). */
const char* mmn_playlist_json(mmn_playlist* p);
/* Replaces the playlist with the one described in JSON (same schema as mmn_playlist_json). What the JSON
 * does not describe (uninterpreted bytes) is kept from the previous playlist, track by track. */
int mmn_playlist_set_json(mmn_playlist* p, const char* json, char** err);
int mmn_playlist_save(mmn_playlist* p, const char* path, char** err);

/* Tweaks (per-track presets in the library: RIFF "MMDM"). */
/* Track `track` as a Tweak; free `out` with mmn_free_string. 0 = ok. */
int mmn_playlist_tweak_blob(mmn_playlist* p, int track, unsigned char** out, size_t* len, char** err);
/* Appends (in the engine) the track of a Tweak to the end of the playlist and returns its JSON (with its "_src"),
 * so it can be put in place of another with mmn_playlist_set_json. Free with mmn_free_string. */
char* mmn_playlist_add_tweak_track(mmn_playlist* p, const unsigned char* blob, size_t len, char** err);

/* ---------- Audio ---------------------------------------------------------------------------- */

/* Envelope for drawing the waveform: `bins` absolute maxima (0..1), mono.
 * Returns the duration in seconds, or < 0 if it could not be read. */
double mmn_audio_peaks(const char* path, float* out, size_t bins, char** err);

/* Samples to add to the position in a file read with Core Audio (AVAudioFile) to
 * land on the MixMeister 7.8 timeline, the one used by its playlist marks and by the engine
 * analysis. Only MP3s differ (Info/Xing frame and encoder delay). */
long mmn_audio_mm_offset(const char* path);

/* Analysis of one track (tempo, grid, key) as JSON. Free with mmn_free_string. */
char* mmn_analyze_json(const char* path, char** err);

/* ---------- Built-in effects (replace the original AIR/NewBlue ones) ----------------------- */

#define MMN_FX_FLANGER 1     /* rate, depth, feedback, mix */
#define MMN_FX_PHASER 2      /* rate, depth, feedback, stages, mix */
#define MMN_FX_FUZZWAH 3     /* drive, wah freq, resonance, lfo rate, lfo depth, mix */
#define MMN_FX_FILTERGATE 4  /* cutoff, resonance, type (LP/BP/HP), gate rate, gate depth, mix */
#define MMN_FX_STEREOIZER 5  /* width, haas, mix */
#define MMN_FX_GAIN 6        /* zipper-free gain: value = gain / 4 (0.25 = 0 dB) */
#define MMN_FX_LIMITER 7     /* lookahead limiter: threshold (−12..0 dB), release */

typedef struct mmn_fx mmn_fx;
int mmn_fx_param_count(int kind);
float mmn_fx_param_default(int kind, int param);
mmn_fx* mmn_fx_new(int kind, double sample_rate, int channels);
void mmn_fx_free(mmn_fx* fx);
/* Normalized parameters 0..1. They may be changed from another thread while processing. */
void mmn_fx_set(mmn_fx* fx, int param, float value);
float mmn_fx_get(mmn_fx* fx, int param);
void mmn_fx_reset(mmn_fx* fx);
/* Delay introduced by the effect (samples): only the limiter. */
int mmn_fx_latency(mmn_fx* fx);
/* Processes in place; `right` may be NULL (mono). */
void mmn_fx_process(mmn_fx* fx, float* left, float* right, int frames);

/* ---------- Loudness (ITU-R BS.1770-4 / EBU R128) -------------------------------------------- */

typedef struct mmn_loud mmn_loud;
mmn_loud* mmn_loud_new(double sample_rate, int channels);
void mmn_loud_free(mmn_loud* m);
void mmn_loud_add(mmn_loud* m, const float* left, const float* right, int frames);
double mmn_loud_integrated(mmn_loud* m);     /* LUFS, with gates */
double mmn_loud_momentary(mmn_loud* m);      /* LUFS, last 400 ms */
double mmn_loud_shortterm(mmn_loud* m);      /* LUFS, last 3 s */
double mmn_loud_truepeak_db(mmn_loud* m);    /* dBTP (×4 oversampling) */

/* Per-band waveform: `out` receives bins × 4 values (overall peak, bass < 200 Hz,
 * mids 200 Hz–2 kHz, treble > 2 kHz), mono. Returns the duration in seconds. */
double mmn_audio_peaks3(const char* path, float* out, size_t bins, char** err);

#ifdef __cplusplus
}
#endif
#endif
