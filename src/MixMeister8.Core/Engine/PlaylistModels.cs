using System.Text.Json;
using System.Text.Json.Serialization;

namespace MixMeister8.Core.Engine;

public static class MarkerKind
{
    public const uint IntroAnchor = 0x1;
    public const uint OutroAnchor = 0x2;
    public const uint AutoVolumeIn = 0x80;
    public const uint AutoVolume = 0x100;
    public const uint Volume = 0x8000;
    public const uint Treble = 0x10000;
    public const uint Mid = 0x20000;
    public const uint Bass = 0x40000;
    public const uint Tempo = 0x0100_0000;
    public const uint OriginalTempo = 0x0200_0000;
    public const uint Label = 0x0400_0000;
    public const uint EffectParam = 0x0800_0000;
    public const uint Measure = 0x1000_0000;
    public const uint LoopStart = 0x4000_0000;
    public const uint LoopEnd = 0x8000_0000;
}

public sealed class PLMarker
{
    [JsonPropertyName("_src")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Src { get; set; }

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "marker";

    [JsonPropertyName("type")]
    public uint Type { get; set; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    [JsonPropertyName("pos_us")]
    public long PosUs { get; set; }

    [JsonPropertyName("flag")]
    public uint Flag { get; set; }

    [JsonPropertyName("value")]
    public double Value { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    public PLMarker Clone() => (PLMarker)MemberwiseClone();
}

public sealed class PLSegment
{
    [JsonPropertyName("_src")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Src { get; set; }

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "segment";

    [JsonPropertyName("reversed")]
    public bool Reversed { get; set; }

    [JsonPropertyName("class")]
    public uint Class { get; set; } = 1;

    [JsonPropertyName("src_start_us")]
    public long SrcStartUs { get; set; }

    [JsonPropertyName("src_end_us")]
    public long SrcEndUs { get; set; }

    [JsonPropertyName("anchor_us")]
    public long AnchorUs { get; set; }

    [JsonPropertyName("overlay_measure")]
    public int OverlayMeasure { get; set; }

    [JsonPropertyName("overlay_fraction")]
    public double OverlayFraction { get; set; }

    [JsonPropertyName("overlay_rate")]
    public double OverlayRate { get; set; } = 1.0;

    public PLSegment Clone() => (PLSegment)MemberwiseClone();
}

[JsonConverter(typeof(PLLayerItemConverter))]
public sealed class PLLayerItem
{
    public PLMarker? Marker { get; init; }
    public PLSegment? Segment { get; init; }
    public bool IsSegment => Segment is not null;
    public bool IsMarker => Marker is not null;

    public static PLLayerItem FromMarker(PLMarker m) => new() { Marker = m };
    public static PLLayerItem FromSegment(PLSegment s) => new() { Segment = s };

    public PLLayerItem Clone() => IsSegment
        ? FromSegment(Segment!.Clone())
        : FromMarker(Marker!.Clone());
}

public sealed class PLLayerItemConverter : JsonConverter<PLLayerItem>
{
    public override PLLayerItem Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;
        var kind = root.TryGetProperty("kind", out var k) ? k.GetString() : "marker";
        if (kind == "segment")
        {
            var seg = root.Deserialize<PLSegment>(options) ?? new PLSegment();
            return PLLayerItem.FromSegment(seg);
        }
        var mk = root.Deserialize<PLMarker>(options) ?? new PLMarker();
        return PLLayerItem.FromMarker(mk);
    }

    public override void Write(Utf8JsonWriter writer, PLLayerItem value, JsonSerializerOptions options)
    {
        if (value.IsSegment) JsonSerializer.Serialize(writer, value.Segment!, options);
        else JsonSerializer.Serialize(writer, value.Marker!, options);
    }
}

public sealed class PLEffect
{
    [JsonPropertyName("plugin_id")]
    public uint PluginId { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }

    [JsonPropertyName("slot")]
    public uint Slot { get; set; }

    [JsonPropertyName("flags")]
    public uint Flags { get; set; }

    [JsonPropertyName("params")]
    public List<double> Params { get; set; } = new();

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    public PLEffect Clone() => new()
    {
        PluginId = PluginId,
        Code = Code,
        Slot = Slot,
        Flags = Flags,
        Params = new List<double>(Params),
        Name = Name,
    };
}

public sealed class PLTrack
{
    [JsonPropertyName("_src")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Src { get; set; }

    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("transition_in")]
    public string? TransitionIn { get; set; }

    [JsonPropertyName("transition_out")]
    public string? TransitionOut { get; set; }

    [JsonPropertyName("file_id")]
    public string FileId { get; set; } = "";

    [JsonPropertyName("bpm")]
    public double Bpm { get; set; }

    [JsonPropertyName("original_bpm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? OriginalBpm { get; set; }

    [JsonPropertyName("bar_us")]
    public long BarUs { get; set; }

    [JsonPropertyName("length_us")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LengthUs { get; set; }

    [JsonPropertyName("overlay")]
    public bool Overlay { get; set; }

    [JsonPropertyName("key_semitones")]
    public double KeySemitones { get; set; }

    [JsonPropertyName("beat_markers_us")]
    public List<long> BeatMarkersUs { get; set; } = new();

    [JsonPropertyName("effects")]
    public List<PLEffect> Effects { get; set; } = new();

    [JsonPropertyName("layer")]
    public List<PLLayerItem> Layer { get; set; } = new();

    [JsonPropertyName("fx_view_slot")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? FxViewSlot { get; set; }

    [JsonPropertyName("fx_view_param")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? FxViewParam { get; set; }

    [JsonPropertyName("mix_style")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MixStyle { get; set; }

    [JsonIgnore]
    public IEnumerable<PLMarker> Markers => Layer.Where(x => x.IsMarker).Select(x => x.Marker!);

    [JsonIgnore]
    public IEnumerable<PLSegment> Segments => Layer.Where(x => x.IsSegment).Select(x => x.Segment!);

    public IEnumerable<PLMarker> MarkersOf(uint type) => Markers.Where(m => m.Type == type);

    [JsonIgnore]
    public string FileName
    {
        get
        {
            int idx = Path.LastIndexOfAny(['/', '\\']);
            return idx >= 0 && idx + 1 < Path.Length ? Path[(idx + 1)..] : Path;
        }
    }

    [JsonIgnore]
    public string Title => System.IO.Path.GetFileNameWithoutExtension(FileName);

    public PLTrack Clone() => new()
    {
        Src = Src,
        Path = Path,
        TransitionIn = TransitionIn,
        TransitionOut = TransitionOut,
        FileId = FileId,
        Bpm = Bpm,
        OriginalBpm = OriginalBpm,
        BarUs = BarUs,
        LengthUs = LengthUs,
        Overlay = Overlay,
        KeySemitones = KeySemitones,
        BeatMarkersUs = new List<long>(BeatMarkersUs),
        Effects = Effects.Select(e => e.Clone()).ToList(),
        Layer = Layer.Select(l => l.Clone()).ToList(),
        FxViewSlot = FxViewSlot,
        FxViewParam = FxViewParam,
        MixStyle = MixStyle,
    };
}

public sealed class PLDocument
{
    [JsonPropertyName("format")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Format { get; set; } = "mmp";

    [JsonPropertyName("version")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<uint>? Version { get; set; }

    [JsonPropertyName("master_gain_db")]
    public double MasterGainDb { get; set; }

    [JsonPropertyName("master_effects")]
    public List<PLEffect> MasterEffects { get; set; } = new();

    [JsonPropertyName("tracks")]
    public List<PLTrack> Tracks { get; set; } = new();

    public PLDocument Clone() => new()
    {
        Format = Format,
        Version = Version is null ? null : new List<uint>(Version),
        MasterGainDb = MasterGainDb,
        MasterEffects = MasterEffects.Select(e => e.Clone()).ToList(),
        Tracks = Tracks.Select(t => t.Clone()).ToList(),
    };
}

public sealed class TrackAnalysis
{
    [JsonPropertyName("bpm")] public double Bpm { get; set; }
    [JsonPropertyName("first_beat_s")] public double FirstBeatS { get; set; }
    [JsonPropertyName("downbeat")] public int Downbeat { get; set; }
    [JsonPropertyName("first_sounding_beat")] public double FirstSoundingBeat { get; set; }
    [JsonPropertyName("confidence")] public double Confidence { get; set; }
    [JsonPropertyName("entry_beat")] public double EntryBeat { get; set; }
    [JsonPropertyName("exit_beat")] public double ExitBeat { get; set; }
    [JsonPropertyName("seconds")] public double Seconds { get; set; }
    [JsonPropertyName("sample_rate")] public int SampleRate { get; set; }
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("camelot")] public string Camelot { get; set; } = "";
    [JsonPropertyName("key_tonic")] public int KeyTonic { get; set; }
    [JsonPropertyName("key_minor")] public bool KeyMinor { get; set; }
}

/// <summary>Waveform envelope: total peak per bin and bass/mid/treble per bin.</summary>
public sealed class Wave
{
    public float[] Peaks { get; }
    public float[] Bands { get; }
    public double Seconds { get; }

    public Wave(float[] peaks, float[] bands, double seconds)
    {
        Peaks = peaks;
        Bands = bands;
        Seconds = seconds;
    }

    /// <summary>4x4x4 frequency palette index (0..63): bass red, mids green, treble blue.</summary>
    public int ColorIndex(int bin)
    {
        if (bin < 0 || 3 * bin + 2 >= Bands.Length) return 0;
        float l = Bands[3 * bin], m = Bands[3 * bin + 1], h = Bands[3 * bin + 2];
        float mx = MathF.Max(MathF.Max(l, m), MathF.Max(h, 1e-6f));
        static int Q(float v, float max) => Math.Min(3, (int)(v / max * 4f));
        return Q(l, mx) * 16 + Q(m, mx) * 4 + Q(h, mx);
    }

    public static (byte R, byte G, byte B) PaletteRgb(int i)
    {
        double l = (i / 16) / 3.0;
        double m = ((i / 4) % 4) / 3.0;
        double h = (i % 4) / 3.0;
        return (
            (byte)Math.Round((0.25 + 0.75 * l) * 255.0),
            (byte)Math.Round((0.25 + 0.75 * m) * 255.0),
            (byte)Math.Round((0.30 + 0.70 * h) * 255.0)
        );
    }
}

public sealed class AudioOutputDevice
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("is_default")] public bool IsDefault { get; set; }
}

public static class SequenceExtensions
{
    /// <summary>Stable sort preserving relative order of equal keys (critical for Enable/Bypass markers 2 us apart).</summary>
    public static List<T> StableSorted<T, TKey>(this IEnumerable<T> src, Func<T, TKey> keySelector) where TKey : IComparable<TKey>
        => src.OrderBy(keySelector).ToList(); // LINQ OrderBy is guaranteed stable in .NET
}
