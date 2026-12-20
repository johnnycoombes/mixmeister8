using System.Collections.Concurrent;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Engine;

namespace MixMeister8.Core.Mix;

/// <summary>
/// Unified stereo float32 mix engine shared by live WASAPI playback and offline export.
/// Pipeline per track: decoded audio -> WSOLA time/pitch stretcher -> [3-band EQ] ->
/// click-free gain -> track effects -> sum -> master gain -> master effects -> lookahead limiter.
/// </summary>
public sealed unsafe class MixRenderer : IDisposable
{
    private static readonly ConcurrentDictionary<(string Path, int Sr), (float[] Samples, int Frames)> DecodeCache = new();

    public static void ClearDecodeCache() => DecodeCache.Clear();

    public static (float[] Samples, int Frames)? LoadAudio(string? path, int sampleRate)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        return DecodeCache.GetOrAdd((path, sampleRate), key =>
        {
            var (data, frames, _) = EngineApi.DecodeStereo(key.Path, key.Sr);
            return (data, frames);
        });
    }

    private sealed class TrackChain : IDisposable
    {
        public int Index;
        public MixLayout.Item Item = null!;
        public float[] Samples = Array.Empty<float>();
        public int Frames;
        public double PitchRatio = 1.0;
        public List<(double T, double Val)> Volume = new();
        public List<(double T, double Val)> Bass = new();
        public List<(double T, double Val)> Mid = new();
        public List<(double T, double Val)> Treble = new();
        public bool HasEq;
        public nint Stretcher;
        public nint EqFx;
        public nint GainFx;
        public List<FxInstance> Effects = new();

        public void Dispose()
        {
            if (Stretcher != 0) { NativeEngine.mmn_stretcher_free(Stretcher); Stretcher = 0; }
            if (EqFx != 0) { NativeEngine.mmn_fx_free(EqFx); EqFx = 0; }
            if (GainFx != 0) { NativeEngine.mmn_fx_free(GainFx); GainFx = 0; }
            foreach (var fx in Effects) fx.Dispose();
            Effects.Clear();
        }
    }

    private readonly object _lock = new();
    private readonly int _sr;
    private readonly MixLayout _layout;
    private PLDocument _doc;
    private readonly List<TrackChain> _chains = new();
    private readonly List<FxInstance> _masterFx = new();
    private nint _limiter;
    private nint _loudness;
    private double _position;
    private float[] _tmpInterleaved = new float[2048 * 2];
    private float[] _trkL = new float[2048];
    private float[] _trkR = new float[2048];
    private float[] _mixL = new float[2048];
    private float[] _mixR = new float[2048];
    private bool _disposed;

    public int SampleRate => _sr;
    public int ChainCount => _chains.Count;
    public double Position => Volatile.Read(ref _position);
    public float PeakL { get; private set; }
    public float PeakR { get; private set; }
    public double ShortTermLufs { get; private set; } = double.NegativeInfinity;
    public int LatencyFrames => _limiter != 0 ? NativeEngine.mmn_fx_latency(_limiter) : 0;

    public double PreGainDb { get; set; }
    public double? LimiterCeilingDb { get; set; }

    public MixRenderer(MixLayout layout, PLDocument doc, Func<int, string?> audioPath, int sampleRate,
                       bool enableMaster = true, int? onlyTrack = null, double preGainDb = 0, double? ceilingDb = null)
    {
        _layout = layout;
        _doc = doc.Clone();
        _sr = sampleRate > 0 ? sampleRate : 44100;
        PreGainDb = preGainDb;
        LimiterCeilingDb = ceilingDb;

        if (enableMaster)
        {
            _limiter = NativeEngine.mmn_fx_new(NativeEngine.FX_LIMITER, _sr, 2);
            double ceil = ceilingDb ?? -0.3;
            float threshNorm = (float)Math.Clamp((ceil + 12.0) / 12.0, 0.0, 1.0);
            NativeEngine.mmn_fx_set(_limiter, 0, threshNorm);
            NativeEngine.mmn_fx_set(_limiter, 1, 0.5f);
            _loudness = NativeEngine.mmn_loud_new(_sr, 2);
            foreach (var e in _doc.MasterEffects)
            {
                var r = FxCatalog.Resolve(e);
                if (r.Type is not null) _masterFx.Add(new FxInstance(e, r, _sr));
            }
        }

        foreach (var item in layout.Items)
        {
            if (onlyTrack.HasValue && item.Index != onlyTrack.Value) continue;
            if (item.Index < 0 || item.Index >= _doc.Tracks.Count || item.Segments.Count == 0) continue;
            var audio = LoadAudio(audioPath(item.Index), _sr);
            if (audio is null) continue;
            var t = _doc.Tracks[item.Index];
            var chain = new TrackChain
            {
                Index = item.Index,
                Item = item,
                Samples = audio.Value.Samples,
                Frames = audio.Value.Frames,
                PitchRatio = Math.Pow(2.0, t.KeySemitones / 12.0),
                Volume = EnvOf(t, MarkerKind.Volume, MarkerKind.AutoVolume, MarkerKind.AutoVolumeIn),
                Bass = EnvOf(t, MarkerKind.Bass),
                Mid = EnvOf(t, MarkerKind.Mid),
                Treble = EnvOf(t, MarkerKind.Treble),
                Stretcher = NativeEngine.mmn_stretcher_new(_sr),
                GainFx = NativeEngine.mmn_fx_new(NativeEngine.FX_GAIN, _sr, 2),
            };
            chain.HasEq = chain.Bass.Count > 0 || chain.Mid.Count > 0 || chain.Treble.Count > 0;
            if (chain.HasEq) chain.EqFx = NativeEngine.mmn_fx_new(NativeEngine.FX_EQ3, _sr, 2);
            foreach (var e in t.Effects)
            {
                var r = FxCatalog.Resolve(e);
                if (r.Type is null) continue;
                var fx = new FxInstance(e, r, _sr);
                LoadAutomation(t, fx);
                chain.Effects.Add(fx);
            }
            _chains.Add(chain);
        }
    }

    private static List<(double T, double Val)> EnvOf(PLTrack t, params uint[] types)
    {
        return t.Markers
            .Where(m => types.Contains(m.Type))
            .StableSorted(m => m.PosUs)
            .Select(m => (m.PosUs * 1e-6, m.Value))
            .ToList();
    }

    private static void LoadAutomation(PLTrack t, FxInstance fx)
    {
        fx.Automation.Clear();
        var byParam = new Dictionary<int, List<(double T, double Val)>>();
        foreach (var m in t.Markers)
        {
            if (m.Type != MarkerKind.EffectParam || (m.Flag >> 12) != fx.Slot) continue;
            int p = (int)(m.Flag & 0xFFF);
            if (!byParam.TryGetValue(p, out var list)) byParam[p] = list = new();
            list.Add((m.PosUs * 1e-6, m.Value));
        }
        foreach (var (param, list) in byParam)
            fx.Automation.Add((param, list.StableSorted(x => x.T)));
    }

    /// <summary>Updates effect parameters and automation live without interrupting playback.</summary>
    public void RefreshEffects(PLDocument latest)
    {
        lock (_lock)
        {
            _doc = latest.Clone();
            foreach (var fx in _masterFx)
            {
                var e = _doc.MasterEffects.FirstOrDefault(x => x.Slot == fx.Slot);
                if (e is not null) fx.ApplyEffect(e);
            }
            foreach (var c in _chains)
            {
                if (c.Index >= _doc.Tracks.Count) continue;
                var t = _doc.Tracks[c.Index];
                foreach (var fx in c.Effects)
                {
                    var e = t.Effects.FirstOrDefault(x => x.Slot == fx.Slot);
                    if (e is not null)
                    {
                        fx.ApplyEffect(e);
                        LoadAutomation(t, fx);
                    }
                }
            }
        }
    }

    public void Seek(double mixSeconds)
    {
        lock (_lock)
        {
            Volatile.Write(ref _position, Math.Max(0, mixSeconds));
            foreach (var c in _chains)
            {
                if (c.Stretcher != 0) NativeEngine.mmn_stretcher_reset(c.Stretcher);
                if (c.EqFx != 0) NativeEngine.mmn_fx_reset(c.EqFx);
                if (c.GainFx != 0) NativeEngine.mmn_fx_reset(c.GainFx);
                foreach (var fx in c.Effects) fx.Reset();
            }
            foreach (var fx in _masterFx) fx.Reset();
            if (_limiter != 0) NativeEngine.mmn_fx_reset(_limiter);
        }
    }

    private static double EvalEnvelope(List<(double T, double Val)> env, double t, double fallback = 0)
    {
        if (env.Count == 0) return fallback;
        if (t <= env[0].T) return env[0].Val;
        for (int i = 1; i < env.Count; i++)
        {
            if (t < env[i].T)
            {
                var a = env[i - 1];
                var b = env[i];
                double dt = b.T - a.T;
                if (dt < 1e-9) return b.Val;
                return a.Val + (b.Val - a.Val) * (t - a.T) / dt;
            }
        }
        return env[^1].Val;
    }

    private void EnsureBuffers(int frames)
    {
        if (_mixL.Length < frames)
        {
            _mixL = new float[frames];
            _mixR = new float[frames];
            _trkL = new float[frames];
            _trkR = new float[frames];
            _tmpInterleaved = new float[frames * 2];
        }
    }

    /// <summary>Renders `frames` stereo samples at the current position into planar left/right buffers.</summary>
    public void RenderPlanar(float[] outL, float[] outR, int frames)
    {
        lock (_lock)
        {
            if (_disposed || frames <= 0) return;
            EnsureBuffers(frames);
            Array.Clear(_mixL, 0, frames);
            Array.Clear(_mixR, 0, frames);

            double tNow = _position;
            double blockDur = (double)frames / _sr;
            double tMid = tNow + blockDur * 0.5;

            foreach (var c in _chains)
            {
                // Keep effects tails ringing up to 6 s after segment end; skip completely outside window.
                if (tNow + blockDur < c.Item.MixStart - 0.01 || tNow > c.Item.MixEnd + 6.0) continue;

                Array.Clear(_trkL, 0, frames);
                Array.Clear(_trkR, 0, frames);

                var seg = c.Item.Segments.FirstOrDefault(s => tMid >= s.MixStart && tMid < s.MixEnd);
                bool hasAudio = seg is not null && c.Frames > 0;
                double srcTime = seg is not null ? seg.Source(c.Item, tNow) : c.Item.ToSource(tNow);

                if (hasAudio && seg is not null)
                {
                    double rate = c.Item.RateAt(tMid);
                    double srcPosFrames = srcTime * _sr;
                    fixed (float* srcPtr = c.Samples, dstPtr = _tmpInterleaved)
                    {
                        NativeEngine.mmn_stretcher_render(c.Stretcher, srcPtr, (nuint)c.Frames,
                                                          srcPosFrames, rate, c.PitchRatio,
                                                          seg.Reversed ? 1 : 0, dstPtr, frames);
                    }
                    // Mask samples outside the segment boundaries cleanly.
                    for (int i = 0; i < frames; i++)
                    {
                        double ti = tNow + (double)i / _sr;
                        if (ti >= seg.MixStart && ti < seg.MixEnd)
                        {
                            _trkL[i] = _tmpInterleaved[2 * i];
                            _trkR[i] = _tmpInterleaved[2 * i + 1];
                        }
                    }
                }

                // 3-band DJ EQ
                if (c.HasEq && c.EqFx != 0)
                {
                    double bDb = EvalEnvelope(c.Bass, srcTime, 0);
                    double mDb = EvalEnvelope(c.Mid, srcTime, 0);
                    double tDb = EvalEnvelope(c.Treble, srcTime, 0);
                    NativeEngine.mmn_fx_set(c.EqFx, 0, (float)Math.Clamp((bDb + 50.0) / 62.0, 0.0, 1.0));
                    NativeEngine.mmn_fx_set(c.EqFx, 1, (float)Math.Clamp((mDb + 50.0) / 62.0, 0.0, 1.0));
                    NativeEngine.mmn_fx_set(c.EqFx, 2, (float)Math.Clamp((tDb + 50.0) / 62.0, 0.0, 1.0));
                    fixed (float* l = _trkL, r = _trkR)
                        NativeEngine.mmn_fx_process(c.EqFx, l, r, frames);
                }

                // Volume envelope (click-free gain)
                if (c.GainFx != 0)
                {
                    double vDb = EvalEnvelope(c.Volume, srcTime, 0);
                    double lin = vDb <= -49.5 ? 0.0 : Math.Pow(10.0, vDb / 20.0);
                    NativeEngine.mmn_fx_set(c.GainFx, 0, (float)Math.Clamp(lin / 4.0, 0.0, 1.0));
                    fixed (float* l = _trkL, r = _trkR)
                        NativeEngine.mmn_fx_process(c.GainFx, l, r, frames);
                }

                // Track effects + parameter automation
                foreach (var fx in c.Effects)
                {
                    foreach (var (param, env) in fx.Automation)
                    {
                        double val = EvalEnvelope(env, srcTime, 0);
                        if (param == 0xFFF)
                        {
                            fx.Bypass = val < 0.5;
                        }
                        else if (fx.Resolved.Native)
                        {
                            if (param < fx.Type.Params.Count) fx.SetParam(param, (float)val);
                        }
                        else if (fx.AirMap is not null && fx.AirMap.TryGetValue(param, out var mapped))
                        {
                            if (mapped.TargetParam < fx.Type.Params.Count)
                                fx.SetParam(mapped.TargetParam, (float)mapped.Convert(val));
                        }
                    }
                    fx.Process(_trkL, _trkR, frames);
                }

                for (int i = 0; i < frames; i++)
                {
                    _mixL[i] += _trkL[i];
                    _mixR[i] += _trkR[i];
                }
            }

            // Master gain
            double masterDb = _doc.MasterGainDb + PreGainDb;
            if (Math.Abs(masterDb) > 1e-4)
            {
                float mg = (float)Math.Pow(10.0, masterDb / 20.0);
                for (int i = 0; i < frames; i++) { _mixL[i] *= mg; _mixR[i] *= mg; }
            }

            // Master effects
            foreach (var fx in _masterFx) fx.Process(_mixL, _mixR, frames);

            // Master lookahead limiter
            if (_limiter != 0)
            {
                fixed (float* l = _mixL, r = _mixR)
                    NativeEngine.mmn_fx_process(_limiter, l, r, frames);
            }

            // Metering (L/R peak + BS.1770-4 short-term LUFS)
            float pL = 0, pR = 0;
            for (int i = 0; i < frames; i++)
            {
                float al = MathF.Abs(_mixL[i]);
                float ar = MathF.Abs(_mixR[i]);
                if (al > pL) pL = al;
                if (ar > pR) pR = ar;
                outL[i] = _mixL[i];
                outR[i] = _mixR[i];
            }
            PeakL = pL;
            PeakR = pR;
            if (_loudness != 0)
            {
                fixed (float* l = _mixL, r = _mixR)
                    NativeEngine.mmn_loud_add(_loudness, l, r, frames);
                ShortTermLufs = NativeEngine.mmn_loud_shortterm(_loudness);
            }

            Volatile.Write(ref _position, tNow + blockDur);
        }
    }

    public void RenderInterleaved(float* interleavedStereo, int frames)
    {
        EnsureBuffers(frames);
        RenderPlanar(_trkL, _trkR, frames);
        for (int i = 0; i < frames; i++)
        {
            interleavedStereo[2 * i] = _trkL[i];
            interleavedStereo[2 * i + 1] = _trkR[i];
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var c in _chains) c.Dispose();
            _chains.Clear();
            foreach (var fx in _masterFx) fx.Dispose();
            _masterFx.Clear();
            if (_limiter != 0) { NativeEngine.mmn_fx_free(_limiter); _limiter = 0; }
            if (_loudness != 0) { NativeEngine.mmn_loud_free(_loudness); _loudness = 0; }
        }
        GC.SuppressFinalize(this);
    }

    ~MixRenderer() => Dispose();
}
