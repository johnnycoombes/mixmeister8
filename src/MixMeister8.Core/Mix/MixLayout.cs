using MixMeister8.Core.Engine;

namespace MixMeister8.Core.Mix;

/// <summary>
/// Where each track falls in the mix and at what tempo it plays at each instant.
/// Mirrors MixMeister 7.8 rules (3-pass iterative convergence, error &lt; 1 ms).
/// </summary>
public sealed class MixLayout
{
    public sealed class Seg
    {
        public double MixStart { get; set; }
        public double MixEnd { get; set; }
        public double SrcStart { get; set; }
        public double SrcEnd { get; set; }
        public bool Reversed { get; set; }
        public double Acc { get; set; }

        public double Source(Item item, double mix)
        {
            double s = SrcStart + (item.ToSource(mix) - Acc);
            return Reversed ? SrcEnd - (s - SrcStart) : s;
        }
    }

    public sealed class Item
    {
        public int Index { get; set; }
        public int Strip { get; set; }
        public bool Overlay { get; set; }
        public double Own { get; set; }
        public List<Seg> Segments { get; set; } = new();
        public double T0 { get; set; }
        public double Dt { get; set; } = 0.1;
        public double[] Src { get; set; } = Array.Empty<double>();
        public Func<double, double> TempoCurve { get; set; } = _ => 120;
        public double Tempo { get; set; } = 120;

        public double MixStart => Segments.Count > 0 ? Segments.Min(s => s.MixStart) : T0;
        public double MixEnd => Segments.Count > 0 ? Segments.Max(s => s.MixEnd) : T0;
        public double TempoAt(double mix) => TempoCurve(mix);
        public double RateAt(double mix) => Own > 0 ? TempoAt(mix) / Own : 1.0;
        public double Rate => RateAt(MixStart);

        public double ToSource(double mix)
        {
            if (Src.Length <= 1) return mix - T0;
            double x = (mix - T0) / Dt;
            if (x <= 0) return Src[0] + x * Dt * RateAt(T0);
            int k = (int)x;
            if (k >= Src.Length - 1)
                return Src[^1] + (x - (Src.Length - 1)) * Dt * RateAt(mix);
            double u = x - k;
            return Src[k] + (Src[k + 1] - Src[k]) * u;
        }

        public double ToMix(double s)
        {
            if (Src.Length <= 1) return T0 + s;
            if (s <= Src[0]) return T0 - (Src[0] - s) / Math.Max(1e-6, RateAt(T0));
            if (s >= Src[^1])
                return T0 + (Src.Length - 1) * Dt + (s - Src[^1]) / Math.Max(1e-6, RateAt(T0 + (Src.Length - 1) * Dt));
            int lo = 0, hi = Src.Length - 1;
            while (hi - lo > 1)
            {
                int m = (lo + hi) / 2;
                if (Src[m] <= s) lo = m; else hi = m;
            }
            double u = (s - Src[lo]) / Math.Max(1e-12, Src[hi] - Src[lo]);
            return T0 + (lo + u) * Dt;
        }
    }

    public readonly record struct TempoPoint(double Mix, double Bpm, int Track, bool Original);

    public List<Item> Items { get; }
    public double Total { get; }
    public double MasterBpm { get; }
    public double BarOrigin { get; }
    public List<TempoPoint> TempoPoints { get; }

    public static MixLayout Empty { get; } = new([], 0, 0, 0, []);

    private MixLayout(List<Item> items, double total, double masterBpm, double barOrigin, List<TempoPoint> tempoPoints)
    {
        Items = items;
        Total = total;
        MasterBpm = masterBpm;
        BarOrigin = barOrigin;
        TempoPoints = tempoPoints;
    }

    public static double OwnTempo(PLTrack t)
    {
        var orig = t.MarkersOf(MarkerKind.OriginalTempo).FirstOrDefault();
        return orig is not null ? orig.Value : AudioTempo(t);
    }

    public static double AudioTempo(PLTrack t)
    {
        if (t.Bpm > 0) return t.Bpm;
        if (t.OriginalBpm is > 0) return t.OriginalBpm.Value;
        return t.BarUs > 0 ? 240e6 / t.BarUs : 120.0;
    }

    public static Func<double, double> Curve(List<(double Mix, double Bpm)> pts)
    {
        var p = pts.OrderBy(x => x.Mix).ToList();
        return t =>
        {
            if (p.Count == 0) return 120.0;
            if (t <= p[0].Mix) return p[0].Bpm;
            for (int i = 1; i < p.Count; i++)
            {
                if (t < p[i].Mix)
                {
                    var a = p[i - 1];
                    var b = p[i];
                    return a.Bpm + (b.Bpm - a.Bpm) * (t - a.Mix) / Math.Max(1e-9, b.Mix - a.Mix);
                }
            }
            return p[^1].Bpm;
        };
    }

    public static MixLayout Build(PLDocument doc, int strips)
    {
        strips = Math.Max(1, strips);
        var points = new List<(double Mix, double Bpm)>();
        var lay = Pass(doc, strips, points, new Dictionary<int, List<double>>());
        for (int pass = 0; pass < 3; pass++)
        {
            var tps = lay.TempoPoints.Where(tp => !tp.Original).ToList();
            points = tps.Select(tp => (tp.Mix, tp.Bpm)).ToList();
            var owners = new Dictionary<int, List<double>>();
            foreach (var tp in tps)
            {
                if (!owners.TryGetValue(tp.Track, out var list)) owners[tp.Track] = list = new();
                list.Add(tp.Mix);
            }
            lay = Pass(doc, strips, points, owners);
        }
        return lay;
    }

    private static MixLayout Pass(PLDocument doc, int strips, List<(double Mix, double Bpm)> points,
                                  Dictionary<int, List<double>> owners)
    {
        const double us = 1e-6;
        var global = Curve(points);
        var outItems = new List<Item>();
        double? prevOutro = null;
        double? firstIntro = null;
        double master = 0.0;
        var tp = new List<TempoPoint>();

        for (int i = 0; i < doc.Tracks.Count; i++)
        {
            var t = doc.Tracks[i];
            if (t.Overlay) continue;
            var segs = t.Segments.OrderBy(s => s.SrcStartUs).ToList();
            double own = AudioTempo(t);
            double baseBpm = OwnTempo(t);
            var marks = t.MarkersOf(MarkerKind.Tempo).ToList();
            double srcStart = segs.Count > 0 ? segs[0].SrcStartUs * us : 0;
            double srcEnd = segs.Count > 0 ? segs.Max(s => s.SrcEndUs) * us : (t.LengthUs ?? 0) * us;
            var introMk = t.MarkersOf(MarkerKind.IntroAnchor).FirstOrDefault();
            var outroMk = t.MarkersOf(MarkerKind.OutroAnchor).FirstOrDefault();
            double intro = introMk is not null ? introMk.PosUs * us : srcStart;
            double outro = outroMk is not null ? outroMk.PosUs * us : srcEnd;

            var item = new Item { Index = i, Strip = i % strips, Overlay = false, Own = own };
            if (marks.Count == 0) item.TempoCurve = _ => baseBpm;
            else if (points.Count == 0) { double v = marks[0].Value; item.TempoCurve = _ => v; }
            else
            {
                var mine = owners.TryGetValue(i, out var myTimes)
                    ? points.Where(p => myTimes.Any(mt => Math.Abs(mt - p.Mix) < 1e-6)).ToList()
                    : new List<(double, double)>();
                item.TempoCurve = mine.Count == 0 ? global : Curve(mine);
            }

            bool isFirst = prevOutro is null;
            double introMix = prevOutro ?? 0;
            const double dt = 0.1;
            var fwd = new List<double> { intro };
            double tt = introMix, s = intro;
            int guard = 0;
            while (s < srcEnd + 1 && guard++ < 200_000)
            {
                s += Math.Max(0.05, item.RateAt(tt + dt * 0.5)) * dt;
                tt += dt;
                fwd.Add(s);
            }
            var back = new List<double>();
            tt = introMix; s = intro; guard = 0;
            while (s > srcStart - 1 && guard++ < 200_000)
            {
                s -= Math.Max(0.05, item.RateAt(tt - dt * 0.5)) * dt;
                tt -= dt;
                back.Add(s);
            }
            back.Reverse();
            item.T0 = introMix - back.Count * dt;
            item.Dt = dt;
            item.Src = new double[back.Count + fwd.Count];
            back.CopyTo(item.Src, 0);
            fwd.CopyTo(item.Src, back.Count);

            if (isFirst)
            {
                double startMix = item.ToMix(srcStart);
                item.T0 -= startMix;
            }
            double anchorMix = item.ToMix(intro);
            firstIntro ??= anchorMix;

            foreach (var sg in segs)
            {
                double a = sg.SrcStartUs * us, b = sg.SrcEndUs * us;
                item.Segments.Add(new Seg
                {
                    MixStart = item.ToMix(a), MixEnd = item.ToMix(b),
                    SrcStart = a, SrcEnd = b, Reversed = sg.Reversed, Acc = a,
                });
            }
            if (item.Segments.Count == 0 && srcEnd > 0)
            {
                item.Segments.Add(new Seg
                {
                    MixStart = item.ToMix(0), MixEnd = item.ToMix(srcEnd),
                    SrcStart = 0, SrcEnd = srcEnd, Reversed = false, Acc = 0,
                });
            }
            item.Tempo = item.TempoAt((item.MixStart + item.MixEnd) * 0.5);
            if (master == 0) master = item.Tempo;
            foreach (var m in marks) tp.Add(new TempoPoint(item.ToMix(m.PosUs * us), m.Value, i, false));
            foreach (var m in t.MarkersOf(MarkerKind.OriginalTempo)) tp.Add(new TempoPoint(item.ToMix(m.PosUs * us), m.Value, i, true));
            prevOutro = item.ToMix(outro);
            outItems.Add(item);
        }

        // Overlays: positioned by mix measure + fraction, following master tempo.
        double origin = firstIntro ?? 0;
        Func<double, double> masterCurve = points.Count == 0 ? (_ => master > 0 ? master : 120.0) : global;
        for (int i = 0; i < doc.Tracks.Count; i++)
        {
            var t = doc.Tracks[i];
            if (!t.Overlay) continue;
            var segs = t.Segments.ToList();
            double own = AudioTempo(t);
            var item = new Item { Index = i, Strip = i % strips, Overlay = true, Own = own, TempoCurve = masterCurve };
            double bar = 240.0 / Math.Max(1.0, masterCurve(origin));
            var f = segs.FirstOrDefault();
            double at = origin + ((f?.OverlayMeasure ?? 0) + (f?.OverlayFraction ?? 0)) * bar;
            double totalLen = segs.Sum(sg => (sg.SrcEndUs - sg.SrcStartUs) * us);
            const double dt = 0.1;
            var arr = new List<double> { 0 };
            double tt = at, s = 0.0;
            int guard = 0;
            while (s < totalLen + 1 && guard++ < 200_000)
            {
                s += Math.Max(0.05, item.RateAt(tt + dt * 0.5)) * dt;
                tt += dt;
                arr.Add(s);
            }
            item.T0 = at;
            item.Dt = dt;
            item.Src = arr.ToArray();
            double acc = 0.0;
            foreach (var sg in segs)
            {
                double len = (sg.SrcEndUs - sg.SrcStartUs) * us;
                item.Segments.Add(new Seg
                {
                    MixStart = item.ToMix(acc), MixEnd = item.ToMix(acc + len),
                    SrcStart = sg.SrcStartUs * us, SrcEnd = sg.SrcEndUs * us,
                    Reversed = sg.Reversed, Acc = acc,
                });
                acc += len;
            }
            item.Tempo = masterCurve(at);
            outItems.Add(item);
        }

        outItems.Sort((a, b) => a.Index.CompareTo(b.Index));
        double total = outItems.Count > 0 ? outItems.Max(x => x.MixEnd) : 0;
        tp.Sort((a, b) => a.Mix.CompareTo(b.Mix));
        return new MixLayout(outItems, total, master, origin, tp);
    }

    public Item? PrimaryAt(double t)
        => Items.LastOrDefault(x => !x.Overlay && x.MixStart <= t) ?? Items.FirstOrDefault(x => !x.Overlay);

    public double TempoAt(double t) => PrimaryAt(t)?.TempoAt(t) ?? MasterBpm;
}
