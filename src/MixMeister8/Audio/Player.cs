using System.Runtime.InteropServices;
using System.Windows.Threading;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;

namespace MixMeister8.Audio;

/// <summary>
/// Live WASAPI audio player driving MixRenderer for main mix playback, library track preview
/// (using preview headphone output if configured), and real-time WAV mix recording.
/// </summary>
public sealed unsafe class Player : IDisposable
{
    public static Player Shared { get; } = new();

    private readonly object _lock = new();
    private nint _stream;
    private MixRenderer? _renderer;
    private NativeEngine.AudioCallback? _pinCallback; // keep delegate alive while WASAPI stream runs
    private int _activeSr = 44100;
    private double _position;

    // Preview player (separate WASAPI stream, can route to Preview headphones device)
    private nint _previewStream;
    private NativeEngine.AudioCallback? _previewCallback;
    private float[]? _previewSamples;
    private int _previewFrames;
    private int _previewPos;

    // Live recording
    private AudioFileWriter? _recorder;
    private readonly object _recLock = new();
    private long _recFrames;
    private float[] _recL = Array.Empty<float>();
    private float[] _recR = Array.Empty<float>();

    private DispatcherTimer? _uiTimer;

    public bool IsPlaying { get; private set; }
    public bool IsPreviewing { get; private set; }
    public double Position => _renderer is not null && IsPlaying ? _renderer.Position : _position;
    public float PeakL => _renderer is not null && IsPlaying ? _renderer.PeakL : 0f;
    public float PeakR => _renderer is not null && IsPlaying ? _renderer.PeakR : 0f;
    public double ShortTermLufs => _renderer is not null && IsPlaying ? _renderer.ShortTermLufs : double.NegativeInfinity;
    public int ChainCount => _renderer?.ChainCount ?? 0;

    public bool IsRecording { get { lock (_recLock) return _recorder is not null; } }
    public string? RecordPath { get; private set; }
    public double RecordedSeconds => _activeSr > 0 ? (double)Interlocked.Read(ref _recFrames) / _activeSr : 0;

    public event Action? Tick;
    public event Action? StateChanged;

    private Player() { }

    public void StartUiTimer(Dispatcher dispatcher)
    {
        if (_uiTimer is not null) return;
        _uiTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Normal, (_, _) =>
        {
            if (IsPlaying)
            {
                _position = Position;
                if (_position >= MixSession.Shared.Layout.Total + 0.5 && MixSession.Shared.Layout.Total > 0)
                    Stop();
                else
                    Tick?.Invoke();
            }
        }, dispatcher);
        _uiTimer.Start();
    }

    public void Toggle(double fromSeconds)
    {
        if (IsPlaying) Pause();
        else Play(fromSeconds);
    }

    public void Play(double fromSeconds)
    {
        var s = MixSession.Shared;
        if (s.Doc.Tracks.Count == 0) return;

        StopInternal(resetPosition: false);
        _position = Math.Max(0, fromSeconds);

        try
        {
            _pinCallback = OnAudioCallback;
            string? devId = AppSettings.Current.MainOutputDeviceId;
            _stream = NativeEngine.mmn_wasapi_start(devId, 44100, _pinCallback, 0, out int actualSr, out nint err);
            if (_stream == 0)
            {
                Log.Write($"WASAPI start failed: {NativeEngine.TakeError(err).Message}");
                return;
            }
            _activeSr = actualSr > 0 ? actualSr : 44100;
            lock (_lock)
            {
                _renderer = new MixRenderer(s.Layout, s.Doc, s.AudioPath, _activeSr, enableMaster: true);
                _renderer.Seek(_position);
            }
            IsPlaying = true;
            StateChanged?.Invoke();
            Tick?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write($"Player.Play error: {ex.Message}");
            Stop();
        }
    }

    public void Pause()
    {
        if (!IsPlaying) return;
        _position = Position;
        StopInternal(resetPosition: false);
        StateChanged?.Invoke();
        Tick?.Invoke();
    }

    public void Stop()
    {
        StopInternal(resetPosition: true);
        StateChanged?.Invoke();
        Tick?.Invoke();
    }

    public void Seek(double seconds)
    {
        _position = Math.Max(0, seconds);
        lock (_lock)
        {
            _renderer?.Seek(_position);
        }
        Tick?.Invoke();
    }

    public void EffectsChanged()
    {
        lock (_lock)
        {
            _renderer?.RefreshEffects(MixSession.Shared.Doc);
        }
    }

    public void ApplyOutputDevice()
    {
        if (IsPlaying) Play(Position);
    }

    private void StopInternal(bool resetPosition)
    {
        IsPlaying = false;
        nint st = _stream;
        _stream = 0;
        if (st != 0) NativeEngine.mmn_wasapi_stop(st);
        lock (_lock)
        {
            _renderer?.Dispose();
            _renderer = null;
        }
        if (resetPosition) _position = 0;
    }

    private void OnAudioCallback(float* interleavedStereo, int frames, nint userdata)
    {
        MixRenderer? r;
        lock (_lock) r = _renderer;
        if (r is null || !IsPlaying)
        {
            new Span<float>(interleavedStereo, frames * 2).Clear();
            return;
        }
        r.RenderInterleaved(interleavedStereo, frames);

        lock (_recLock)
        {
            if (_recorder is not null)
            {
                if (_recL.Length < frames) { _recL = new float[frames]; _recR = new float[frames]; }
                for (int i = 0; i < frames; i++)
                {
                    _recL[i] = interleavedStereo[2 * i];
                    _recR[i] = interleavedStereo[2 * i + 1];
                }
                _recorder.Write(_recL, _recR, 0, frames);
                Interlocked.Add(ref _recFrames, frames);
            }
        }
    }

    // ---------- Live Mix Recording ----------

    public void StartRecording(string path)
    {
        lock (_recLock)
        {
            _recorder?.Dispose();
            _recorder = new AudioFileWriter(path, AudioFileWriter.Format.Wav24, _activeSr);
            RecordPath = path;
            Interlocked.Exchange(ref _recFrames, 0);
        }
        Log.Write($"Recording mix to {path}");
        StateChanged?.Invoke();
    }

    public void StopRecording()
    {
        lock (_recLock)
        {
            _recorder?.Dispose();
            _recorder = null;
        }
        Log.Write($"Stopped recording ({RecordedSeconds:F1} s)");
        StateChanged?.Invoke();
    }

    // ---------- Library Track Preview (routes to Preview Headphones if configured) ----------

    public void PreviewPlay(string path)
    {
        PreviewStop();
        try
        {
            string? devId = AppSettings.Current.PreviewOutputDeviceId ?? AppSettings.Current.MainOutputDeviceId;
            _previewCallback = OnPreviewCallback;
            _previewStream = NativeEngine.mmn_wasapi_start(devId, 44100, _previewCallback, 0, out int sr, out nint err);
            if (_previewStream == 0) { Log.Write($"Preview WASAPI error: {NativeEngine.TakeError(err).Message}"); return; }
            var decoded = MixRenderer.LoadAudio(path, sr > 0 ? sr : 44100);
            if (decoded is null) { PreviewStop(); return; }
            _previewSamples = decoded.Value.Samples;
            _previewFrames = decoded.Value.Frames;
            _previewPos = 0;
            IsPreviewing = true;
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write($"PreviewPlay error: {ex.Message}");
            PreviewStop();
        }
    }

    public void PreviewStop()
    {
        IsPreviewing = false;
        nint st = _previewStream;
        _previewStream = 0;
        if (st != 0) NativeEngine.mmn_wasapi_stop(st);
        _previewSamples = null;
        _previewFrames = 0;
        _previewPos = 0;
        StateChanged?.Invoke();
    }

    private void OnPreviewCallback(float* interleaved, int frames, nint _)
    {
        var samples = _previewSamples;
        if (samples is null || !IsPreviewing)
        {
            new Span<float>(interleaved, frames * 2).Clear();
            return;
        }
        int avail = Math.Max(0, _previewFrames - _previewPos);
        int take = Math.Min(frames, avail);
        if (take > 0)
        {
            samples.AsSpan(_previewPos * 2, take * 2).CopyTo(new Span<float>(interleaved, take * 2));
            _previewPos += take;
        }
        if (take < frames)
        {
            new Span<float>(interleaved + take * 2, (frames - take) * 2).Clear();
            IsPreviewing = false;
        }
    }

    public void Dispose()
    {
        StopRecording();
        PreviewStop();
        StopInternal(true);
    }
}

/// <summary>
/// Song Slicer preview: plays a single track at original tempo with synthesized metronome clicks
/// on beat boundaries (higher pitch on measure downbeats).
/// </summary>
public sealed unsafe class SlicerPreview : IDisposable
{
    private nint _stream;
    private NativeEngine.AudioCallback? _cb;
    private float[]? _samples;
    private int _frames;
    private int _sr = 44100;
    private int _cursorFrame;
    private int[] _beatFrames = Array.Empty<int>();
    private HashSet<int> _downbeatFrames = new();
    private float[] _hiClick = Array.Empty<float>();
    private float[] _loClick = Array.Empty<float>();
    private int _clickAge = -1;
    private bool _clickIsDown;

    public bool IsPlaying { get; private set; }
    public double Position => _sr > 0 ? (double)Volatile.Read(ref _cursorFrame) / _sr : 0;

    public void Play(string path, double startSec, IReadOnlyList<double> beats, HashSet<double> downbeats)
    {
        Stop();
        try
        {
            _cb = OnAudio;
            string? devId = AppSettings.Current.MainOutputDeviceId;
            _stream = NativeEngine.mmn_wasapi_start(devId, 44100, _cb, 0, out int actualSr, out _);
            if (_stream == 0) return;
            _sr = actualSr > 0 ? actualSr : 44100;
            var audio = MixRenderer.LoadAudio(path, _sr);
            if (audio is null) { Stop(); return; }
            _samples = audio.Value.Samples;
            _frames = audio.Value.Frames;
            _cursorFrame = Math.Clamp((int)Math.Round(startSec * _sr), 0, Math.Max(0, _frames - 1));
            _hiClick = MakeClick(_sr, 1760, 0.6f);
            _loClick = MakeClick(_sr, 1175, 0.45f);
            _beatFrames = beats.Select(b => (int)Math.Round(b * _sr)).OrderBy(x => x).ToArray();
            _downbeatFrames = downbeats.Select(b => (int)Math.Round(b * _sr)).ToHashSet();
            _clickAge = -1;
            IsPlaying = true;
        }
        catch { Stop(); }
    }

    public void Stop()
    {
        IsPlaying = false;
        nint s = _stream;
        _stream = 0;
        if (s != 0) NativeEngine.mmn_wasapi_stop(s);
    }

    private static float[] MakeClick(int sr, double hz, float gain)
    {
        int n = (int)(sr * 0.03);
        var buf = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / sr;
            buf[i] = (float)(Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t * 140.0)) * gain;
        }
        return buf;
    }

    private void OnAudio(float* outBuf, int frames, nint _)
    {
        var samples = _samples;
        if (!IsPlaying || samples is null)
        {
            new Span<float>(outBuf, frames * 2).Clear();
            return;
        }
        int pos = _cursorFrame;
        for (int i = 0; i < frames; i++)
        {
            float l = 0, r = 0;
            if (pos >= 0 && pos < _frames)
            {
                l = samples[2 * pos];
                r = samples[2 * pos + 1];
            }
            // Check if a beat lands on `pos`
            if (Array.BinarySearch(_beatFrames, pos) >= 0)
            {
                _clickAge = 0;
                _clickIsDown = _downbeatFrames.Contains(pos);
            }
            if (_clickAge >= 0)
            {
                var clk = _clickIsDown ? _hiClick : _loClick;
                if (_clickAge < clk.Length)
                {
                    float c = clk[_clickAge++];
                    l = Math.Clamp(l + c, -1f, 1f);
                    r = Math.Clamp(r + c, -1f, 1f);
                }
                else _clickAge = -1;
            }
            outBuf[2 * i] = l;
            outBuf[2 * i + 1] = r;
            pos++;
        }
        Volatile.Write(ref _cursorFrame, pos);
        if (pos >= _frames) IsPlaying = false;
    }

    public void Dispose() => Stop();
}
