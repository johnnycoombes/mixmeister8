using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MixMeister8.Core.Engine;

/// <summary>
/// An .mmp playlist open in the native engine: any uninterpreted RIFF bytes are preserved on save.
/// </summary>
public sealed unsafe class EngineDocument : IDisposable
{
    private nint _handle;

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        WriteIndented = false,
    };

    public EngineDocument()
    {
        _handle = NativeEngine.mmn_playlist_new();
    }

    public EngineDocument(string path)
    {
        _handle = NativeEngine.mmn_playlist_open(path, out nint err);
        if (_handle == 0) throw NativeEngine.TakeError(err);
    }

    ~EngineDocument() => Dispose();

    public void Dispose()
    {
        if (_handle != 0)
        {
            NativeEngine.mmn_playlist_free(_handle);
            _handle = 0;
        }
        GC.SuppressFinalize(this);
    }

    public PLDocument Read()
    {
        string json = NativeEngine.ReadBorrowedString(NativeEngine.mmn_playlist_json(_handle));
        return JsonSerializer.Deserialize<PLDocument>(json, JsonOptions) ?? new PLDocument();
    }

    public void Write(PLDocument doc)
    {
        string json = JsonSerializer.Serialize(doc, JsonOptions);
        if (NativeEngine.mmn_playlist_set_json(_handle, json, out nint err) != 0)
            throw NativeEngine.TakeError(err);
    }

    public void Save(string path)
    {
        if (NativeEngine.mmn_playlist_save(_handle, path, out nint err) != 0)
            throw NativeEngine.TakeError(err);
    }

    public byte[] TweakBlob(int track)
    {
        int rc = NativeEngine.mmn_playlist_tweak_blob(_handle, track, out nint ptr, out nuint len, out nint err);
        if (rc != 0 || ptr == 0) throw NativeEngine.TakeError(err);
        try
        {
            var bytes = new byte[(int)len];
            Marshal.Copy(ptr, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            NativeEngine.mmn_free_string(ptr);
        }
    }

    public PLTrack AddTweakTrack(byte[] blob)
    {
        fixed (byte* p = blob)
        {
            nint js = NativeEngine.mmn_playlist_add_tweak_track(_handle, p, (nuint)blob.Length, out nint err);
            if (js == 0) throw NativeEngine.TakeError(err);
            string json = NativeEngine.TakeOwnedString(js);
            return JsonSerializer.Deserialize<PLTrack>(json, JsonOptions)
                ?? throw new EngineException("Failed to deserialize tweak track");
        }
    }
}

public static unsafe class EngineApi
{
    private static readonly ConcurrentDictionary<string, long> OffsetCache = new(StringComparer.OrdinalIgnoreCase);

    public static string Version => NativeEngine.ReadBorrowedString(NativeEngine.mmn_version());

    public static long MixMeisterOffset(string path)
        => OffsetCache.GetOrAdd(path, p => (long)NativeEngine.mmn_audio_mm_offset(p));

    public static (float[] Peaks, double Seconds) Peaks(string path, int bins)
    {
        var outBuf = new float[bins];
        fixed (float* p = outBuf)
        {
            double secs = NativeEngine.mmn_audio_peaks(path, p, (nuint)bins, out nint err);
            if (secs < 0) throw NativeEngine.TakeError(err);
            return (outBuf, secs);
        }
    }

    public static Wave Peaks3(string path, int bins)
    {
        var raw = new float[bins * 4];
        fixed (float* p = raw)
        {
            double secs = NativeEngine.mmn_audio_peaks3(path, p, (nuint)bins, out nint err);
            if (secs < 0) throw NativeEngine.TakeError(err);
            var peaks = new float[bins];
            var bands = new float[bins * 3];
            for (int i = 0; i < bins; i++)
            {
                peaks[i] = raw[4 * i];
                bands[3 * i] = raw[4 * i + 1];
                bands[3 * i + 1] = raw[4 * i + 2];
                bands[3 * i + 2] = raw[4 * i + 3];
            }
            return new Wave(peaks, bands, secs);
        }
    }

    public static TrackAnalysis Analyze(string path)
    {
        nint js = NativeEngine.mmn_analyze_json(path, out nint err);
        if (js == 0) throw NativeEngine.TakeError(err);
        string json = NativeEngine.TakeOwnedString(js);
        return JsonSerializer.Deserialize<TrackAnalysis>(json, EngineDocument.JsonOptions)
            ?? throw new EngineException("Failed to deserialize track analysis");
    }

    public static (float[] InterleavedStereo, int Frames, int SampleRate) DecodeStereo(string path, int targetSampleRate = 0)
    {
        int rc = NativeEngine.mmn_audio_decode_stereo(path, targetSampleRate, out float* ptr, out nuint frames, out int sr, out nint err);
        if (rc != 0 || ptr == null) throw NativeEngine.TakeError(err);
        try
        {
            int count = checked((int)frames * 2);
            var data = new float[count];
            if (count > 0)
                new ReadOnlySpan<float>(ptr, count).CopyTo(data);
            return (data, (int)frames, sr);
        }
        finally
        {
            NativeEngine.mmn_free_audio(ptr);
        }
    }

    public static void EncodeAac(string path, float[] interleavedStereo, int frames, int sampleRate, int bitrate = 256_000)
    {
        fixed (float* p = interleavedStereo)
        {
            if (NativeEngine.mmn_audio_encode_aac(path, p, (nuint)frames, sampleRate, bitrate, out nint err) != 0)
                throw NativeEngine.TakeError(err);
        }
    }

    public static List<AudioOutputDevice> ListWasapiOutputs()
    {
        string json = NativeEngine.TakeOwnedString(NativeEngine.mmn_wasapi_list_outputs_json());
        return JsonSerializer.Deserialize<List<AudioOutputDevice>>(json, EngineDocument.JsonOptions) ?? new();
    }
}
