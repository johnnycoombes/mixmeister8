using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;

namespace MixMeister8.Core.Mix;

/// <summary>MixMeister's 13 transitions with their exact stored names.</summary>
public static class Transitions
{
    public static readonly string[] Names =
    [
        "No Transition", "Simple Full", "Simple Cut", "Simple Crossfade",
        "Beatmix Full", "Beatmix Cut", "Beatmix 8", "Beatmix 16",
        "Beatmix 32", "Beatmix 64", "Beatmix Ping Pong", "Beatmix Bass Swap", "Pause",
    ];
    public const string Default = "Beatmix 8";
}

/// <summary>Default mix of a new track (32-beat intro/outro anchors and Beatmix 8 volumes).</summary>
public static class DefaultMix
{
    public static PLTrack TrackFor(LibraryItem it)
    {
        var a = AnalysisCache.AnalyzeCached(it.Path);
        double bpm = a?.Bpm is > 0 ? a.Bpm : (it.Bpm > 0 ? it.Bpm : 120.0);
        double beat = 60.0 / bpm;
        double first = a?.FirstBeatS ?? 0;
        double len = a?.Seconds is > 0 ? a.Seconds : it.Seconds;
        double entry = first + (a?.EntryBeat ?? 0) * beat;
        double exit = a is not null ? first + a.ExitBeat * beat : Math.Max(entry, len - 32 * beat);
        static long Us(double t) => (long)Math.Round(t * 1e6);

        var layer = new List<PLLayerItem>
        {
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.IntroAnchor, PosUs = Us(entry) }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.OutroAnchor, PosUs = Us(exit) }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolumeIn, PosUs = Us(entry - 0.25 * beat), Value = -50 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolumeIn, PosUs = Us(entry), Value = -6 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolumeIn, PosUs = Us(entry + 32 * beat), Value = 0 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolume, PosUs = Us(exit), Value = 0 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolume, PosUs = Us(exit + 32 * beat), Value = -6 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.AutoVolume, PosUs = Us(exit + 32.25 * beat), Value = -50 }),
            PLLayerItem.FromSegment(new PLSegment { Reversed = false, Class = 1, SrcStartUs = 0, SrcEndUs = Us(len), AnchorUs = 0, OverlayMeasure = 0, OverlayFraction = 0, OverlayRate = 1 }),
            PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.OriginalTempo, PosUs = Us(first), Value = bpm }),
        };

        var beats = new List<long>();
        for (double t = first; t < len; t += 4 * beat * 8) beats.Add(Us(t));

        return new PLTrack
        {
            Path = it.Path,
            FileId = it.FileId,
            Bpm = bpm,
            OriginalBpm = bpm,
            BarUs = Us(4 * beat),
            LengthUs = Us(len),
            Overlay = false,
            KeySemitones = 0,
            BeatMarkersUs = beats,
            Effects = new(),
            Layer = layer,
        };
    }

    public static void LinkTransitions(PLDocument d)
    {
        int n = d.Tracks.Count;
        for (int i = 0; i < n; i++)
        {
            if (i < n - 1)
            {
                string name = d.Tracks[i].TransitionOut ?? d.Tracks[i + 1].TransitionIn ?? Transitions.Default;
                d.Tracks[i].TransitionOut = name;
                d.Tracks[i + 1].TransitionIn = name;
            }
            else
            {
                d.Tracks[i].TransitionOut = null;
            }
            if (i == 0) d.Tracks[i].TransitionIn = null;
        }
    }
}

/// <summary>Song Slicer beat grid builder and BPM rescaler.</summary>
public static class SlicerGrid
{
    public sealed class Grid
    {
        public List<(double T, int N)> Measures { get; } = new();
        public List<double> Beats { get; } = new();
        public List<(double T, int N)> Labels { get; } = new();
    }

    public static Grid Build(IReadOnlyList<double> markers, double bar, double end)
    {
        var g = new Grid();
        if (markers.Count == 0 || bar <= 0.05) return g;
        int k = 0;
        for (int i = 0; i < markers.Count - 1; i++)
        {
            double a = markers[i], b = markers[i + 1];
            int n = Math.Max(1, (int)Math.Round((b - a) / bar));
            double len = (b - a) / n;
            g.Labels.Add((a, k));
            for (int j = 0; j < n; j++)
            {
                g.Measures.Add((a + j * len, k + j));
                for (int q = 0; q < 4; q++) g.Beats.Add(a + (j + q / 4.0) * len);
            }
            k += n;
        }
        double last = markers[^1];
        g.Labels.Add((last, k));
        if (markers.Count == 1)
        {
            double t = markers[0];
            while (t < end)
            {
                g.Measures.Add((t, k));
                for (int q = 0; q < 4; q++) g.Beats.Add(t + q * bar / 4.0);
                t += bar;
                k++;
            }
        }
        else
        {
            g.Measures.Add((last, k));
            g.Beats.Add(last);
        }
        return g;
    }

    public static List<long> Rescale(IReadOnlyList<long> markers, double oldBar, double newBar)
    {
        if (markers.Count <= 1 || oldBar <= 0 || newBar <= 0) return markers.ToList();
        double r = oldBar / newBar;
        (int P, int Q)? frac = null;
        for (int q = 1; q <= 4; q++)
            for (int p = 1; p <= 4; p++)
                if (p != q && Math.Abs((double)p / q - r) / r < 0.03 && frac is null)
                    frac = (p, q);
        if (frac is null) return markers.ToList();
        var (fp, fq) = frac.Value;
        long m0 = markers[0];
        var res = new List<long>();
        for (int i = 0; i < markers.Count; i++)
        {
            if (i == 0) { res.Add(markers[i]); continue; }
            int k = (int)Math.Round((markers[i] - m0) / oldBar);
            if ((k * fp) % fq == 0) res.Add(markers[i]);
        }
        return res;
    }
}

/// <summary>Harmonic and tempo compatibility scoring + harmonic flow ordering.</summary>
public static class Similarity
{
    public static bool KeyCompatible(LibraryItem a, LibraryItem b)
    {
        if (a.KeyCodeNumber is not int n || b.KeyCodeNumber is not int m) return false;
        if (a.Minor != b.Minor) return n == m;
        int d = Math.Abs(n - m);
        return d == 0 || d == 1 || d == 11;
    }

    public static bool BpmCompatible(LibraryItem a, LibraryItem b)
    {
        if (a.Bpm <= 0 || b.Bpm <= 0) return false;
        double[] mults = [1.0, 2.0, 0.5];
        return mults.Any(m => Math.Abs(a.Bpm * m - b.Bpm) / b.Bpm < 0.06);
    }

    public static double KeyScore(LibraryItem a, LibraryItem b)
    {
        if (a.KeyCodeNumber is not int n || b.KeyCodeNumber is not int m) return 0.4;
        if (a.Minor != b.Minor) return n == m ? 0.85 : 0.0;
        int d = Math.Min(Math.Abs(n - m), 12 - Math.Abs(n - m));
        return d switch { 0 => 1.0, 1 => 0.85, 2 => 0.3, _ => 0.0 };
    }

    public static double BpmScore(double a, double b)
    {
        if (a <= 0 || b <= 0) return 0.3;
        double d = Math.Min(Math.Abs(a - b) / b, Math.Min(Math.Abs(a * 2 - b) / b, Math.Abs(a * 0.5 - b) / b));
        return Math.Max(0.0, 1.0 - d / 0.08);
    }

    public static double Score(LibraryItem a, LibraryItem b)
    {
        double t = BpmScore(a.Bpm, b.Bpm);
        return (0.5 * KeyScore(a, b) + 0.5 * t) * (t > 0 ? 1.0 : 0.3)
             + (!string.IsNullOrEmpty(a.Genre) && a.Genre == b.Genre ? 0.05 : 0.0);
    }

    public static List<int> FlowOrder(IReadOnlyList<LibraryItem?> items)
    {
        if (items.Count <= 2) return Enumerable.Range(0, items.Count).ToList();
        var order = new List<int> { 0 };
        var left = new HashSet<int>(Enumerable.Range(1, items.Count - 1));
        while (left.Count > 0)
        {
            var cur = items[order[^1]];
            int best = -1;
            double bestScore = double.NegativeInfinity;
            foreach (int idx in left.OrderBy(x => x))
            {
                double sc = cur is not null && items[idx] is not null ? Score(items[idx]!, cur) : 0.0;
                if (sc > bestScore) { bestScore = sc; best = idx; }
            }
            order.Add(best);
            left.Remove(best);
        }
        return order;
    }

    public static double TotalFlow(IReadOnlyList<LibraryItem?> items)
    {
        double sum = 0;
        for (int i = 1; i < items.Count; i++)
            if (items[i - 1] is not null && items[i] is not null)
                sum += Score(items[i - 1]!, items[i]!);
        return sum;
    }
}
