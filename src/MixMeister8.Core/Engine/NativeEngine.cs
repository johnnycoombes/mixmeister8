using System.Runtime.InteropServices;
using System.Text;

namespace MixMeister8.Core.Engine;

/// <summary>
/// Direct P/Invoke bindings to the native C++20 MixMeister 8 engine (mmn_c.dll on Windows x64,
/// libmmn_c.so on Linux for automated tests).
/// </summary>
public static unsafe class NativeEngine
{
    private const string LibName = "mmn_c";

    // Built-in DSP effect kinds (mmn_c.h)
    public const int FX_FLANGER = 1;
    public const int FX_PHASER = 2;
    public const int FX_FUZZWAH = 3;
    public const int FX_FILTERGATE = 4;
    public const int FX_STEREOIZER = 5;
    public const int FX_GAIN = 6;
    public const int FX_LIMITER = 7;
    public const int FX_DISTORTION = 8;
    public const int FX_NONLIN_REVERB = 9;
    public const int FX_DELAY = 10;
    public const int FX_REVERB = 11;
    public const int FX_PARAMETRIC_EQ = 12;
    public const int FX_MULTILIMIT = 13;
    public const int FX_PEAK_LIMITER = 14;
    public const int FX_COMPRESSOR = 15;
    public const int FX_LOWPASS = 16;
    public const int FX_HIGHPASS = 17;
    public const int FX_EQ3 = 18;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void AudioCallback(float* interleavedStereo, int frames, nint userdata);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_free_string(nint s);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_free_audio(float* p);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_version();

    // ---------- .mmp playlists ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_playlist_new();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_playlist_open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_playlist_free(nint p);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_playlist_json(nint p);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_playlist_set_json(nint p, [MarshalAs(UnmanagedType.LPUTF8Str)] string json, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_playlist_save(nint p, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_playlist_tweak_blob(nint p, int track, out nint outBlob, out nuint len, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_playlist_add_tweak_track(nint p, byte* blob, nuint len, out nint err);

    // ---------- Audio ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_audio_peaks([MarshalAs(UnmanagedType.LPUTF8Str)] string path, float* outBuf, nuint bins, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_audio_peaks3([MarshalAs(UnmanagedType.LPUTF8Str)] string path, float* outBuf, nuint bins, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_audio_mm_offset([MarshalAs(UnmanagedType.LPUTF8Str)] string path);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_audio_decode_stereo([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int targetSr,
                                                     out float* outInterleaved, out nuint outFrames,
                                                     out int outSr, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_audio_encode_aac([MarshalAs(UnmanagedType.LPUTF8Str)] string path, float* interleavedStereo,
                                                  nuint frames, int sampleRate, int bitrate, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_analyze_json([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out nint err);

    // ---------- Built-in effects ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_fx_param_count(int kind);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern float mmn_fx_param_default(int kind, int param);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_fx_new(int kind, double sampleRate, int channels);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_fx_free(nint fx);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_fx_set(nint fx, int param, float value);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern float mmn_fx_get(nint fx, int param);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_fx_reset(nint fx);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mmn_fx_latency(nint fx);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_fx_process(nint fx, float* left, float* right, int frames);

    // ---------- Real-time / offline WSOLA stretcher ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_stretcher_new(double sampleRate);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_stretcher_free(nint st);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_stretcher_reset(nint st);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_stretcher_render(nint st, float* srcInterleaved, nuint srcFrames,
                                                   double srcPosFrames, double rate, double pitchRatio,
                                                   int reversed, float* outInterleaved, int outFrames);

    // ---------- Loudness (ITU-R BS.1770-4 / EBU R128) ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_loud_new(double sampleRate, int channels);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_loud_free(nint m);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_loud_add(nint m, float* left, float* right, int frames);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_loud_integrated(nint m);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_loud_momentary(nint m);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_loud_shortterm(nint m);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern double mmn_loud_truepeak_db(nint m);

    // ---------- Windows WASAPI audio output ----------

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_wasapi_list_outputs_json();

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint mmn_wasapi_start([MarshalAs(UnmanagedType.LPUTF8Str)] string? deviceId,
                                               int preferredSr, AudioCallback cb, nint userdata,
                                               out int actualSr, out nint err);

    [DllImport(LibName, CallingConvention = CallingConvention.Cdecl)]
    public static extern void mmn_wasapi_stop(nint stream);

    // ---------- Helpers ----------

    public static string TakeOwnedString(nint ptr)
    {
        if (ptr == 0) return string.Empty;
        try { return Marshal.PtrToStringUTF8(ptr) ?? string.Empty; }
        finally { mmn_free_string(ptr); }
    }

    public static string ReadBorrowedString(nint ptr)
        => ptr == 0 ? string.Empty : (Marshal.PtrToStringUTF8(ptr) ?? string.Empty);

    public static EngineException TakeError(nint errPtr)
        => new(errPtr == 0 ? "Unknown engine error" : TakeOwnedString(errPtr));
}

public sealed class EngineException : Exception
{
    public EngineException(string message) : base(message) { }
}
