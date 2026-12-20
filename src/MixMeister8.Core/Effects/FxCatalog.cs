using System.Globalization;
using System.Text;
using MixMeister8.Core.Engine;

namespace MixMeister8.Core.Effects;

public sealed class FxParam
{
    public string Name { get; }
    public int Index { get; }
    public double Min { get; }
    public double Max { get; }
    public double Default { get; }
    public string Unit { get; }
    public bool IsLog { get; }
    public int Decimals { get; }
    public string[]? Steps { get; }

    public FxParam(string name, int index, double min, double max, double def,
                   string unit = "", bool log = false, int decimals = 1, string[]? steps = null)
    {
        Name = name;
        Index = index;
        Min = min;
        Max = max;
        Default = def;
        Unit = unit;
        IsLog = log;
        Decimals = decimals;
        Steps = steps;
    }

    public double Value(double n)
    {
        double x = Math.Clamp(n, 0.0, 1.0);
        return IsLog && Min > 0 ? Min * Math.Pow(Max / Min, x) : Min + (Max - Min) * x;
    }

    public double Normalized(double v)
    {
        if (Math.Abs(Max - Min) < 1e-12) return 0;
        double x = IsLog && Min > 0 && v > 0
            ? Math.Log(v / Min) / Math.Log(Max / Min)
            : (v - Min) / (Max - Min);
        return Math.Clamp(x, 0.0, 1.0);
    }

    public double DefaultNorm => Normalized(Default);

    public string FormatText(double n)
    {
        if (Steps is { Length: > 0 })
            return Steps[Math.Min(Steps.Length - 1, Math.Max(0, (int)(n * Steps.Length)))];
        double v = Value(n);
        if (Unit == "Hz" && v >= 1000) return $"{v / 1000.0:F2} kHz";
        if (Unit == "s" && v < 1) return $"{v * 1000.0:F0} ms";
        string num = v.ToString($"F{Decimals}", CultureInfo.InvariantCulture);
        return string.IsNullOrEmpty(Unit) ? num : $"{num} {Unit}";
    }
}

public sealed class FxType
{
    public string Name { get; }
    public string Vendor { get; }
    public uint Code { get; }
    public int DspKind { get; }
    public List<FxParam> Params { get; }

    public string ListName => $"{Name} - {Vendor}";

    public FxType(string name, string code, int dspKind, List<FxParam> parameters, string vendor = "MixMeister 8")
    {
        Name = name;
        Vendor = vendor;
        Code = FxCatalog.FourCC(code);
        DspKind = dspKind;
        Params = parameters;
    }
}

public static class FxCatalog
{
    public static uint FourCC(string s)
    {
        uint v = 0;
        var bytes = Encoding.ASCII.GetBytes(s);
        for (int i = 0; i < Math.Min(4, bytes.Length); i++) v = (v << 8) | bytes[i];
        return v;
    }

    public static string FourCCString(uint v)
    {
        Span<char> c = stackalloc char[4];
        for (int i = 0; i < 4; i++) c[i] = (char)((v >> (24 - 8 * i)) & 0xFF);
        return new string(c);
    }

    private static FxParam Pct(string name, int idx, double def) => new(name, idx, 0, 100, def, "%", false, 0);

    private static FxParam DspParam(int kind, string name, int idx, string unit = "%", double lo = 0, double hi = 100,
                                    bool log = false, int decimals = 0, string[]? steps = null)
    {
        var tmp = new FxParam(name, idx, lo, hi, lo, unit, log, decimals, steps);
        double defNorm = NativeEngine.mmn_fx_param_default(kind, idx);
        return new FxParam(name, idx, lo, hi, tmp.Value(defNorm), unit, log, decimals, steps);
    }

    /// <summary>All 15 built-in MixMeister 8 effects, backed by native C++20 DSP in mmn_c.dll.</summary>
    public static IReadOnlyList<FxType> BuiltIn { get; } = BuildCatalog();

    public static IReadOnlyList<FxType> All => BuiltIn;

    private static List<FxType> BuildCatalog() =>
    [
        // First 7 in MixMeister original order (matching AIR effects):
        new FxType("MM8 Distortion", "M8ds", NativeEngine.FX_DISTORTION, [
            new("Drive", 0, -20, 20, 6, "dB"),
            new("Squared", 1, 0, 20, 8, "", false, 1),
            new("Cubic", 2, 0, 20, 8, "", false, 1),
            Pct("Shape Mix", 3, 50),
            Pct("Bit Crush", 4, 0),
            Pct("Crush Mix", 5, 0),
            Pct("Mix", 6, 50),
        ]),
        new FxType("MM8 Non-Lin Reverb", "M8nr", NativeEngine.FX_NONLIN_REVERB, [
            new("Decay", 0, 0.1, 6, 0.6, "s", true, 2),
            new("Damping", 1, 0.05, 6, 0.25, "s", true, 2),
            new("Pre-Delay", 2, 0.001, 0.25, 0.02, "s", true, 1),
            new("Size", 3, 0.01, 1, 0.1, "s", true, 2),
            new("Gain", 4, -20, 20, 0, "dB"),
            Pct("Mix", 5, 30),
        ]),
        new FxType("MM8 Delay", "M8dl", NativeEngine.FX_DELAY, [
            new("Time", 0, 0.01, 2, 0.375, "s", true, 2),
            new("Feedback", 1, -100, 100, 40, "%", false, 0),
            new("Fdbk Damp", 2, 200, 20000, 20000, "Hz", true, 0),
            Pct("Mix", 3, 50),
        ]),
        new FxType("MM8 Fuzz-Wah", "M8fw", NativeEngine.FX_FUZZWAH, [
            DspParam(NativeEngine.FX_FUZZWAH, "Drive", 0, "dB", 0, 36),
            DspParam(NativeEngine.FX_FUZZWAH, "Wah", 1, "Hz", 350, 2600, true),
            DspParam(NativeEngine.FX_FUZZWAH, "Resonance", 2, "", 0.7, 12, false, 1),
            DspParam(NativeEngine.FX_FUZZWAH, "LFO Rate", 3, "Hz", 0.1, 8, true, 2),
            DspParam(NativeEngine.FX_FUZZWAH, "LFO Depth", 4),
            DspParam(NativeEngine.FX_FUZZWAH, "Mix", 5),
        ]),
        new FxType("MM8 Flanger", "M8fl", NativeEngine.FX_FLANGER, [
            DspParam(NativeEngine.FX_FLANGER, "Rate", 0, "Hz", 0.03, 6, true, 2),
            DspParam(NativeEngine.FX_FLANGER, "Depth", 1),
            DspParam(NativeEngine.FX_FLANGER, "Feedback", 2, "%", -95, 95),
            DspParam(NativeEngine.FX_FLANGER, "Mix", 3),
        ]),
        new FxType("MM8 Filter Gate", "M8fg", NativeEngine.FX_FILTERGATE, [
            DspParam(NativeEngine.FX_FILTERGATE, "Cutoff", 0, "Hz", 30, 18000, true),
            DspParam(NativeEngine.FX_FILTERGATE, "Resonance", 1, "", 0.6, 14, false, 1),
            DspParam(NativeEngine.FX_FILTERGATE, "Type", 2, "", 0, 1, false, 0, ["Low Pass", "Band Pass", "High Pass"]),
            DspParam(NativeEngine.FX_FILTERGATE, "Gate Rate", 3, "Hz", 0.25, 16, true, 2),
            DspParam(NativeEngine.FX_FILTERGATE, "Gate Depth", 4),
            DspParam(NativeEngine.FX_FILTERGATE, "Mix", 5),
        ]),
        new FxType("MM8 Phaser", "M8ph", NativeEngine.FX_PHASER, [
            DspParam(NativeEngine.FX_PHASER, "Rate", 0, "Hz", 0.03, 6, true, 2),
            DspParam(NativeEngine.FX_PHASER, "Depth", 1),
            DspParam(NativeEngine.FX_PHASER, "Feedback", 2, "%", 0, 92),
            DspParam(NativeEngine.FX_PHASER, "Stages", 3, "", 0, 1, false, 0, ["2", "4", "6", "8", "10", "12"]),
            DspParam(NativeEngine.FX_PHASER, "Mix", 4),
        ]),
        // Additional 8 built-in effects:
        new FxType("MM8 Reverb", "M8rv", NativeEngine.FX_REVERB, [
            new("Decay", 0, 0.2, 12, 2.2, "s", true, 2),
            new("Damping", 1, 0.1, 12, 1.0, "s", true, 2),
            new("Pre-Delay", 2, 0.001, 0.25, 0.02, "s", true, 1),
            new("Gain", 3, -20, 20, 0, "dB"),
            Pct("Mix", 4, 25),
        ]),
        new FxType("MM8 Parametric EQ", "M8eq", NativeEngine.FX_PARAMETRIC_EQ, [
            new("Frequency", 0, 20, 20000, 1000, "Hz", true, 0),
            new("Q", 1, 0.1, 20, 1, "", true, 2),
            new("Gain", 2, -20, 20, 0, "dB"),
        ]),
        new FxType("MM8 Stereoizer", "M8st", NativeEngine.FX_STEREOIZER, [
            DspParam(NativeEngine.FX_STEREOIZER, "Width", 0, "%", 0, 200),
            DspParam(NativeEngine.FX_STEREOIZER, "Haas", 1, "ms", 0, 20, false, 1),
            DspParam(NativeEngine.FX_STEREOIZER, "Mix", 2),
        ]),
        new FxType("MM8 MultiLimit", "M8ml", NativeEngine.FX_MULTILIMIT, [
            new("Input", 0, -40, 40, 0, "dB"),
            new("Output", 1, -40, 40, 0, "dB"),
            new("Low", 2, -100, 0, -22, "dB"),
            new("Low Mid", 3, -100, 0, -32, "dB"),
            new("High Mid", 4, -100, 0, -33, "dB"),
            new("High", 5, -100, 0, -36, "dB"),
            new("Attack", 6, 0.001, 0.2, 0.08, "s", true, 1),
            new("Release", 7, 0.01, 3, 0.12, "s", true, 1),
        ]),
        new FxType("MM8 Limiter", "M8lm", NativeEngine.FX_PEAK_LIMITER, [
            new("Attack", 0, 0.001, 0.03, 0.012, "s", true, 1),
            new("Release", 1, 0.001, 0.06, 0.024, "s", true, 1),
            new("Gain", 2, -40, 40, 0, "dB"),
        ]),
        new FxType("MM8 Compressor", "M8cp", NativeEngine.FX_COMPRESSOR, [
            new("Threshold", 0, -40, 20, -20, "dB"),
            new("Headroom", 1, 0.1, 40, 5, "dB"),
            new("Attack", 2, 0.0001, 0.2, 0.001, "s", true, 1),
            new("Release", 3, 0.01, 3, 0.05, "s", true, 1),
            new("Gain", 4, -40, 40, 0, "dB"),
        ]),
        new FxType("MM8 Low-Pass", "M8lp", NativeEngine.FX_LOWPASS, [
            new("Cutoff", 0, 20, 20000, 20000, "Hz", true, 0),
            new("Resonance", 1, -20, 40, 0, "dB"),
        ]),
        new FxType("MM8 High-Pass", "M8hp", NativeEngine.FX_HIGHPASS, [
            new("Cutoff", 0, 10, 20000, 10, "Hz", true, 0),
            new("Resonance", 1, -20, 40, 0, "dB"),
        ]),
    ];

    private static readonly (string Pattern, string Replacement)[] Substitutes =
    [
        ("Non-Lin", "MM8 Non-Lin Reverb"), ("Distortion", "MM8 Distortion"), ("Delay", "MM8 Delay"), ("Echo", "MM8 Delay"),
        ("Fuzz", "MM8 Fuzz-Wah"), ("Wah", "MM8 Fuzz-Wah"), ("Flanger", "MM8 Flanger"), ("Chorus", "MM8 Flanger"),
        ("Filter Gate", "MM8 Filter Gate"), ("Gate", "MM8 Filter Gate"), ("Phaser", "MM8 Phaser"), ("Reverb", "MM8 Reverb"),
        ("Parametric", "MM8 Parametric EQ"), ("EQ", "MM8 Parametric EQ"), ("Stereo", "MM8 Stereoizer"), ("Width", "MM8 Stereoizer"),
        ("MultiLimit", "MM8 Limiter"), ("Multiband", "MM8 MultiLimit"), ("Limit", "MM8 Limiter"), ("Compress", "MM8 Compressor"),
        ("Low Pass", "MM8 Low-Pass"), ("High Pass", "MM8 High-Pass"),
    ];

    public readonly record struct Resolved(FxType? Type, bool Native);

    public static Resolved Resolve(PLEffect e)
    {
        var exact = BuiltIn.FirstOrDefault(t => t.Code == e.PluginId);
        if (exact is not null) return new Resolved(exact, true);
        foreach (var (pat, rep) in Substitutes)
        {
            if (e.Name.Contains(pat, StringComparison.OrdinalIgnoreCase))
                return new Resolved(BuiltIn.FirstOrDefault(t => t.Name == rep), false);
        }
        return new Resolved(null, false);
    }

    public static PLEffect NewEffect(FxType type, PLDocument doc)
    {
        uint maxSlot = 0;
        foreach (var e in doc.MasterEffects) maxSlot = Math.Max(maxSlot, e.Slot);
        foreach (var tr in doc.Tracks)
            foreach (var e in tr.Effects) maxSlot = Math.Max(maxSlot, e.Slot);
        return new PLEffect
        {
            PluginId = type.Code,
            Code = FourCCString(type.Code),
            Slot = maxSlot + 1,
            Flags = 0,
            Params = type.Params.Select(p => p.DefaultNorm).ToList(),
            Name = type.Name,
        };
    }
}

/// <summary>
/// Original AIR effects (MixMeister 7.8 ACVS parameter block mapping onto MM8 built-in equivalents).
/// </summary>
public static class AirEffects
{
    public const int Offset = 20;

    public static readonly Dictionary<string, string[]> Names = new()
    {
        ["AIR Distortion"] = ["Mode", "Pre-Shape", "Drive", "Threshold", "Edge", "High Cut", "Output", "Stereo", "Mix"],
        ["AIR Non-Lin Reverb"] = ["Dry Delay", "Pre-Delay", "Time", "Diffusion", "Low Cut", "High Cut", "Width", "Shape", "Mix"],
        ["AIR Delay"] = ["Time", "Sync", "L/R Ratio", "Feedback", "Fdbk Damp", "Fdbk Reso", "Fdbk Reso Freq", "HPF", "Width", "Mix"],
        ["AIR Fuzz-Wah"] = ["Mix", "Order", "Fuzz", "Fuzz Mix", "Drive", "Tone", "Output", "Wah", "Wah Mix", "Pedal",
                            "Min Freq", "Max Freq", "Min Reso", "Max Reso", "Filter Mode", "Mod Mode", "Rate", "Depth"],
        ["AIR Flanger"] = ["Rate", "Depth", "Feedback", "Headroom", "Mix"],
        ["AIR Filter Gate"] = ["Pattern", "Rate", "Swing", "Attack", "Hold", "Release", "Filter Mode", "Cutoff", "Resonance",
                               "Env Mod", "LFO Mod", "LFO Wave", "Mix"],
        ["AIR Phaser"] = ["Rate", "Depth", "Feedback", "Offset", "Offset Type", "Model", "Mix"],
    };

    public static string[]? ParamNames(PLEffect e)
    {
        if (!Names.TryGetValue(e.Name, out var names))
            names = Names.FirstOrDefault(kv => e.Name.StartsWith(kv.Key, StringComparison.Ordinal)).Value;
        if (names is null || e.Params.Count < Offset + names.Length) return null;
        uint bits = BitConverter.SingleToUInt32Bits((float)e.Params[Offset - 1]);
        return bits == (uint)names.Length ? names : null;
    }

    public static double Value(PLEffect e, int i) => Offset + i < e.Params.Count ? e.Params[Offset + i] : 0.5;

    public static Func<double, string> FormatText(PLEffect e, int i)
    {
        if (e.Name.StartsWith("AIR Phaser", StringComparison.Ordinal) && i == 0)
            return v => $"{LogHz(v, 0.1, 10):F2} Hz";
        return v => $"{v * 100.0:F0} %";
    }

    private static double LogHz(double v, double lo, double hi) => lo * Math.Pow(hi / lo, v);
    private static double ToLogNorm(double hz, double lo, double hi) => Math.Clamp(Math.Log(hz / lo) / Math.Log(hi / lo), 0.0, 1.0);
    private static double Same(double v) => v;
    private static double Bipolar(double v) => 0.5 + 0.5 * v;

    public static readonly Dictionary<string, Dictionary<int, (int TargetParam, Func<double, double> Convert)>> ToSubstitute = new()
    {
        ["AIR Flanger"] = new() { [0] = (0, Same), [1] = (1, Same), [2] = (2, Bipolar), [4] = (3, Same) },
        ["AIR Phaser"] = new() { [0] = (0, v => ToLogNorm(LogHz(v, 0.1, 10), 0.03, 6)), [1] = (1, Same), [2] = (2, Same), [6] = (4, Same) },
        ["AIR Fuzz-Wah"] = new() { [0] = (5, Same), [4] = (0, Same), [9] = (1, Same), [13] = (2, Same), [16] = (3, Same), [17] = (4, Same) },
        ["AIR Filter Gate"] = new() { [1] = (3, Same), [6] = (2, Same), [7] = (0, Same), [8] = (1, Same), [12] = (5, Same) },
        ["AIR Distortion"] = new() { [2] = (0, Same), [8] = (6, Same) },
        ["AIR Non-Lin Reverb"] = new() { [1] = (2, Same), [2] = (0, Same), [8] = (5, Same) },
        ["AIR Delay"] = new() { [0] = (0, Same), [3] = (1, Bipolar), [4] = (2, Same), [9] = (3, Same) },
    };

    public static Dictionary<int, (int TargetParam, Func<double, double> Convert)>? Map(PLEffect e)
    {
        if (ParamNames(e) is null) return null;
        if (ToSubstitute.TryGetValue(e.Name, out var m)) return m;
        return ToSubstitute.FirstOrDefault(kv => e.Name.StartsWith(kv.Key, StringComparison.Ordinal)).Value;
    }
}

/// <summary>
/// Live DSP instance wrapping a native mmn_fx handle with a click-free 10 ms Enable/Bypass crossfade.
/// </summary>
public sealed unsafe class FxInstance : IDisposable
{
    private nint _fx;
    private readonly double _sr;
    private float _mix;
    private float[] _dryL = Array.Empty<float>();
    private float[] _dryR = Array.Empty<float>();

    public uint Slot { get; }
    public FxType Type { get; }
    public FxCatalog.Resolved Resolved { get; }
    public bool Bypass { get; set; }
    public Dictionary<int, (int TargetParam, Func<double, double> Convert)>? AirMap { get; }
    public List<(int Param, List<(double T, double Val)> Env)> Automation { get; } = new();

    public FxInstance(PLEffect effect, FxCatalog.Resolved resolved, double sampleRate)
    {
        Slot = effect.Slot;
        Resolved = resolved;
        Type = resolved.Type ?? throw new ArgumentException("Unresolved effect type");
        _sr = sampleRate;
        _fx = NativeEngine.mmn_fx_new(Type.DspKind, sampleRate, 2);
        Bypass = (effect.Flags & 1) != 0;
        _mix = Bypass ? 0f : 1f;
        AirMap = AirEffects.Map(effect);
        ApplyEffect(effect);
    }

    public void ApplyEffect(PLEffect e)
    {
        Bypass = (e.Flags & 1) != 0;
        if (!Resolved.Native && AirMap is not null)
        {
            foreach (var (airIdx, (k, conv)) in AirMap)
            {
                if (k < Type.Params.Count) SetParam(k, (float)conv(AirEffects.Value(e, airIdx)));
            }
            return;
        }
        if (!Resolved.Native) return;
        for (int i = 0; i < Type.Params.Count; i++)
            SetParam(i, (float)(i < e.Params.Count ? e.Params[i] : Type.Params[i].DefaultNorm));
    }

    public void SetParam(int param, float normalizedValue)
    {
        if (_fx != 0) NativeEngine.mmn_fx_set(_fx, param, Math.Clamp(normalizedValue, 0f, 1f));
    }

    public void Reset()
    {
        if (_fx != 0) NativeEngine.mmn_fx_reset(_fx);
    }

    public void Process(float[] left, float[] right, int frames)
    {
        if (_fx == 0 || frames <= 0) return;
        float target = Bypass ? 0f : 1f;
        if (target == 0f && _mix == 0f) return;
        fixed (float* l = left, r = right)
        {
            if (target == 1f && _mix == 1f)
            {
                NativeEngine.mmn_fx_process(_fx, l, r, frames);
                return;
            }
            if (_dryL.Length < frames) { _dryL = new float[frames]; _dryR = new float[frames]; }
            if (_mix == 0f) NativeEngine.mmn_fx_reset(_fx);
            Array.Copy(left, _dryL, frames);
            Array.Copy(right, _dryR, frames);
            NativeEngine.mmn_fx_process(_fx, l, r, frames);
            float step = 1f / MathF.Max(1f, (float)(0.01 * _sr));
            float g = _mix;
            for (int i = 0; i < frames; i++)
            {
                g = target > g ? MathF.Min(target, g + step) : MathF.Max(target, g - step);
                left[i] = _dryL[i] + (left[i] - _dryL[i]) * g;
                right[i] = _dryR[i] + (right[i] - _dryR[i]) * g;
            }
            _mix = g;
        }
    }

    public void Dispose()
    {
        if (_fx != 0) { NativeEngine.mmn_fx_free(_fx); _fx = 0; }
        GC.SuppressFinalize(this);
    }

    ~FxInstance() => Dispose();
}
