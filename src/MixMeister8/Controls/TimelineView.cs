using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MixMeister8.Audio;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Controls;

/// <summary>
/// High-performance WPF Timeline canvas: 2/4/6/8 strips, measure or time ruler, tracks with
/// frequency-colored or monochrome waveforms, volume/EQ/effect-param envelopes, tempo/label/loop/anchor
/// markers, bottom tempo lane with inline BPM edit, drag range selection, and effect drop targets.
/// </summary>
public sealed class TimelineView : FrameworkElement
{
    public const double RulerHeight = 20;
    public const double TempoLaneHeight = 20;
    public const string EffectDragFormat = "MixMeister8.EffectName";

    private double _pps = 4.0;
    private bool _rulerMeasures = true;
    private double _playhead;
    private readonly List<(int Index, Rect Rect)> _trackRects = new();
    private (int Track, double StartX)? _dragFrom;

    public double Pps
    {
        get => _pps;
        set { _pps = Math.Clamp(value, 0.2, 400.0); InvalidateMeasure(); InvalidateVisual(); }
    }

    public bool RulerMeasures
    {
        get => _rulerMeasures;
        set { _rulerMeasures = value; InvalidateVisual(); }
    }

    public double Playhead
    {
        get => _playhead;
        set { if (Math.Abs(_playhead - value) < 1e-6) return; _playhead = Math.Max(0, value); InvalidateVisual(); }
    }

    public (int Track, double A, double B)? RangeSel { get; set; }
    public (double Time, (int Track, uint Type, double Mix)? Point) LaneClick { get; private set; }

    public Func<double, double>? SnapFunc { get; set; }
    public Action<double>? OnLaneMarkerEditCommit { get; set; }
    public Action<double, (int Track, uint Type, double Mix)?>? OnLaneContextMenu { get; set; }
    public Action<int?>? OnTrackContextMenu { get; set; }
    public Action<string, int?, (double A, double B)?>? OnEffectDropped { get; set; }
    public Action<double>? OnInlineLaneEditRequest { get; set; }

    public TimelineView()
    {
        Focusable = true;
        AllowDrop = true;
        ClipToBounds = true;
        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(() => { InvalidateMeasure(); InvalidateVisual(); });
        MixSession.Shared.SelectionChanged += () => Dispatcher.BeginInvoke(InvalidateVisual);
        MixSession.Shared.ViewOptionsChanged += () => Dispatcher.BeginInvoke(InvalidateVisual);
        Waveforms.Shared.WaveformReady += _ => Dispatcher.BeginInvoke(InvalidateVisual);
        Theme.Changed += () => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    public double StripHeight => Math.Max(20, (ActualHeight - RulerHeight - TempoLaneHeight) / Math.Max(1, MixSession.Shared.Strips));
    public double LaneTop => Math.Max(RulerHeight, ActualHeight - TempoLaneHeight);
    public double XOf(double t) => t * _pps;
    public double TimeOf(double x) => x / Math.Max(0.01, _pps);

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = Math.Max(800, (MixSession.Shared.Layout.Total + 30.0) * _pps);
        double h = double.IsInfinity(availableSize.Height) ? 300 : Math.Max(120, availableSize.Height);
        return new Size(w, h);
    }

    private FormattedText MakeText(string s, Typeface tf, double size, Brush brush)
        => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var s = MixSession.Shared;
        var L = s.Layout;
        dc.DrawRectangle(Theme.Brush(Theme.Background), null, new Rect(0, 0, w, h));

        // Strips
        double sh = StripHeight;
        var panelBr = Theme.Brush(Theme.Panel);
        var bgBr = Theme.Brush(Theme.Background);
        var gridBr = Theme.Brush(Theme.Grid);
        for (int k = 0; k < s.Strips; k++)
        {
            double y = RulerHeight + k * sh;
            dc.DrawRectangle(k % 2 == 0 ? panelBr : bgBr, null, new Rect(0, y, w, sh));
            dc.DrawRectangle(gridBr, null, new Rect(0, y + sh - 1, w, 1));
        }

        DrawGrid(dc, L, w, h);
        DrawRuler(dc, L, w);

        _trackRects.Clear();
        foreach (var item in L.Items)
        {
            if (item.Index < 0 || item.Index >= s.Doc.Tracks.Count) continue;
            var t = s.Doc.Tracks[item.Index];
            double y = RulerHeight + item.Strip * sh + 3;
            double ch = Math.Max(12, sh - 6);
            double x0 = XOf(item.MixStart);
            double cw = Math.Max(2, XOf(item.MixEnd) - x0);
            var full = new Rect(x0, y, cw, ch);
            _trackRects.Add((item.Index, full));
            DrawTrack(dc, t, item, full, s.SelectedTrack == item.Index);
        }

        DrawTempoLane(dc, L, w);

        // Playhead
        double px = XOf(_playhead);
        dc.DrawRectangle(Theme.Brush(Theme.Playhead), null, new Rect(px - 0.75, 0, 1.5, h));
    }

    private void DrawGrid(DrawingContext dc, MixLayout L, double w, double h)
    {
        if (L.MasterBpm <= 0) return;
        double bar = 240.0 / L.MasterBpm;
        double step = _pps * bar < 6 ? 8.0 : (_pps * bar < 14 ? 4.0 : 1.0);
        var gridBr = Theme.Brush(Theme.Grid);
        var strongBr = Theme.Brush(Theme.GridStrong);
        double m = Math.Floor(-L.BarOrigin / bar / step) * step;
        for (int guard = 0; guard < 20000; guard++, m += step)
        {
            double px = XOf(L.BarOrigin + m * bar);
            if (px > w) break;
            if (px < 0) continue;
            dc.DrawRectangle(((int)m % 32 == 0) ? strongBr : gridBr, null, new Rect(px, RulerHeight, 1, h - RulerHeight));
        }
    }

    private void DrawRuler(DrawingContext dc, MixLayout L, double w)
    {
        dc.DrawRectangle(Theme.Brush(Theme.Header), null, new Rect(0, 0, w, RulerHeight));
        dc.DrawRectangle(Theme.Brush(Theme.GridStrong), null, new Rect(0, RulerHeight - 1, w, 1));
        var dimBr = Theme.Brush(Theme.TextDim);

        if (_rulerMeasures && L.MasterBpm > 0)
        {
            double bar = 240.0 / L.MasterBpm;
            int every = Math.Max(1, (int)Math.Ceiling(60.0 / Math.Max(0.1, _pps * bar)));
            int[] niceList = [1, 2, 4, 8, 16, 32, 64];
            int nice = niceList.FirstOrDefault(n => n >= every, 64);
            int m = (int)Math.Floor(-L.BarOrigin / bar / nice) * nice;
            for (int guard = 0; guard < 10000; guard++, m += nice)
            {
                double px = XOf(L.BarOrigin + m * bar);
                if (px > w) break;
                if (m >= 0 && px >= 0)
                {
                    dc.DrawRectangle(dimBr, null, new Rect(px, 12, 1, 8));
                    dc.DrawText(MakeText(m.ToString(CultureInfo.InvariantCulture), Theme.MonoFont, 9.5, dimBr), new Point(px + 3, 3));
                }
            }
        }
        else
        {
            double[] steps = [5, 10, 15, 30, 60, 120, 300, 600];
            double every = steps.FirstOrDefault(st => st * _pps >= 60, 600);
            for (double t = 0; XOf(t) <= w; t += every)
            {
                double px = XOf(t);
                dc.DrawRectangle(dimBr, null, new Rect(px, 12, 1, 8));
                dc.DrawText(MakeText($"{(int)t / 60}:{(int)t % 60:D2}", Theme.MonoFont, 9.5, dimBr), new Point(px + 3, 3));
            }
        }
    }

    private void DrawTrack(DrawingContext dc, PLTrack t, MixLayout.Item item, Rect full, bool selected)
    {
        var s = MixSession.Shared;
        const double header = 14;
        var fillBr = Theme.Brush(selected ? Theme.ClipSelected : (item.Overlay ? Theme.Overlay : Theme.Clip));
        var strokePen = new Pen(Theme.Brush(selected ? Theme.Accent : Theme.GridStrong), selected ? 1.5 : 1.0);
        strokePen.Freeze();
        double rad = Theme.Radius;

        string? audioPath = s.AudioPath(item.Index);
        var wave = audioPath is not null ? Waveforms.Shared.Get(audioPath) : null;
        bool colored = AppSettings.Current.ColorWaveforms;
        var monoWaveBr = Theme.Brush(selected ? Theme.WithAlpha(Theme.ClipSelectedInk, 0.85) : Theme.WaveColor);

        foreach (var seg in item.Segments)
        {
            double sx0 = XOf(seg.MixStart);
            double sw = Math.Max(2, XOf(seg.MixEnd) - sx0);
            var r = new Rect(sx0, full.Top, sw, full.Height);
            dc.DrawRoundedRectangle(fillBr, strokePen, r, rad, rad);

            if (wave is not null && wave.Seconds > 0)
            {
                double mid = r.Top + header + (r.Height - header) * 0.5;
                double amp = Math.Max(2, (r.Height - header) * 0.5 - 2);
                var palette = selected ? Theme.WavePalette : Theme.WavePaletteDim;
                int step = sw > 4000 ? 2 : 1;
                for (double px = r.Left; px < r.Right; px += step)
                {
                    double tm = TimeOf(px);
                    double src = seg.Source(item, tm);
                    int bin = (int)(src / wave.Seconds * wave.Peaks.Length);
                    if (bin < 0 || bin >= wave.Peaks.Length) continue;
                    double a = wave.Peaks[bin] * amp;
                    double bh = Math.Max(1, 2 * a);
                    var br = colored ? palette[wave.ColorIndex(bin)] : monoWaveBr;
                    dc.DrawRectangle(br, null, new Rect(px, mid - a, step, bh));
                }
            }
            else if (audioPath is null)
            {
                dc.DrawText(MakeText("Audio not found", Theme.UiFont, 10, Theme.Brush(Theme.Bass)), new Point(r.Left + 6, r.Top + header + 4));
            }
            if (seg.Reversed)
            {
                dc.DrawText(MakeText("◀ reverse", Theme.UiFont, 9, Theme.Brush(Theme.Loop)), new Point(Math.Max(r.Left + 4, r.Right - 60), r.Bottom - 14));
            }
        }

        dc.PushClip(new RectangleGeometry(full));

        // Title
        var lib = s.LibraryItemFor(t);
        string titleTxt = !string.IsNullOrEmpty(lib?.Title) ? lib.Title : t.Title;
        string artistSuffix = !string.IsNullOrEmpty(lib?.Artist) ? $" by {lib.Artist}" : "";
        string name = $"{item.Index + 1} - \"{titleTxt}\"{artistSuffix}";
        dc.DrawText(MakeText(name, Theme.UiBoldFont, 10, Theme.Brush(selected ? Theme.ClipSelectedInk : Theme.ClipText)), new Point(full.Left + 5, full.Top + 1));

        // Highlighted range
        if (RangeSel is { } rs && rs.Track == item.Index)
        {
            var hr = new Rect(XOf(rs.A), full.Top + header, Math.Max(2, XOf(rs.B) - XOf(rs.A)), full.Height - header);
            dc.DrawRectangle(Theme.Brush(Color.FromArgb(82, 0, 0, 0)), null, hr);
            var accBr = Theme.Brush(Theme.Accent);
            dc.DrawRectangle(accBr, null, new Rect(hr.Left, hr.Top, 2, hr.Height));
            dc.DrawRectangle(accBr, null, new Rect(hr.Right - 2, hr.Top, 2, hr.Height));
            dc.DrawRectangle(accBr, null, new Rect(hr.Left, hr.Top, hr.Width, 2));
        }

        // Loop shading
        var starts = t.MarkersOf(MarkerKind.LoopStart).Select(m => item.ToMix(m.PosUs * 1e-6)).OrderBy(v => v).ToList();
        var ends = t.MarkersOf(MarkerKind.LoopEnd).Select(m => item.ToMix(m.PosUs * 1e-6)).OrderBy(v => v).ToList();
        var loopBr = Theme.Brush(Theme.WithAlpha(Theme.Loop, 0.16));
        for (int i = 0; i < Math.Min(starts.Count, ends.Count); i++)
        {
            if (ends[i] > starts[i])
                dc.DrawRectangle(loopBr, null, new Rect(XOf(starts[i]), full.Top + header, XOf(ends[i]) - XOf(starts[i]), full.Height - header));
        }

        // Envelopes
        double bodyTop = full.Top + header + 2;
        double bodyH = Math.Max(8, full.Height - header - 4);
        double YForDb(double db, double range) => bodyTop + bodyH * Math.Clamp(-db / range, 0.0, 1.0);

        var volPts = t.Markers
            .Where(m => m.Type is MarkerKind.Volume or MarkerKind.AutoVolume or MarkerKind.AutoVolumeIn)
            .StableSorted(m => m.PosUs)
            .Select(m => (item.ToMix(m.PosUs * 1e-6), YForDb(m.Value, 50.0)))
            .ToList();
        DrawEnvelope(dc, volPts, Theme.Volume, full, hasBaseline: true);

        foreach (var (kind, color) in new[] { (MarkerKind.Bass, Theme.Bass), (MarkerKind.Mid, Theme.Mid), (MarkerKind.Treble, Theme.Treble) })
        {
            var eqPts = t.MarkersOf(kind).StableSorted(m => m.PosUs)
                .Select(m => (item.ToMix(m.PosUs * 1e-6), bodyTop + bodyH * 0.5 + (-m.Value / 50.0) * bodyH * 0.5))
                .ToList();
            if (eqPts.Count > 0) DrawEnvelope(dc, eqPts, color, full, hasBaseline: false);
        }

        // Effect parameter automation envelope
        if (s.TrackedParam is { } tp && tp.Track == item.Index)
        {
            uint key = (tp.Slot << 12) | (uint)tp.Param;
            var fxPts = t.Markers.Where(m => m.Type == MarkerKind.EffectParam && m.Flag == key)
                .StableSorted(m => m.PosUs)
                .Select(m => (item.ToMix(m.PosUs * 1e-6), bodyTop + bodyH * (1.0 - Math.Clamp(m.Value, 0.0, 1.0))))
                .ToList();
            if (fxPts.Count > 0) DrawEnvelope(dc, fxPts, Theme.Effect, full, hasBaseline: false);
        }

        // Tempo markers inside track
        var tempoBr = Theme.Brush(Theme.Tempo);
        foreach (var m in t.MarkersOf(MarkerKind.Tempo))
        {
            double px = XOf(item.ToMix(m.PosUs * 1e-6));
            dc.DrawRectangle(tempoBr, null, new Rect(px, full.Top + header, 1, full.Height - header));
            dc.DrawText(MakeText(m.Value.ToString("F2", CultureInfo.InvariantCulture), Theme.MonoFont, 8.5, tempoBr), new Point(px + 2, full.Bottom - 12));
        }

        // Labels
        var lblLineBr = Theme.Brush(Theme.WithAlpha(Theme.Label, 0.7));
        var lblBgBr = Theme.Brush(Theme.Label);
        var lblTxtBr = Theme.Brush(Theme.Background);
        foreach (var m in t.MarkersOf(MarkerKind.Label))
        {
            double px = XOf(item.ToMix(m.PosUs * 1e-6));
            dc.DrawRectangle(lblLineBr, null, new Rect(px, full.Top + header, 1, full.Height - header));
            var ft = MakeText(string.IsNullOrEmpty(m.Label) ? "Label" : m.Label, Theme.UiBoldFont, 9, lblTxtBr);
            var flag = new Rect(px, full.Top + header, ft.Width + 6, 12);
            dc.DrawRoundedRectangle(lblBgBr, null, flag, 2, 2);
            dc.DrawText(ft, new Point(px + 3, flag.Top));
        }

        // Intro / Outro anchors (orange triangles)
        var ancBr = Theme.Brush(Theme.Anchor);
        foreach (var (kind, right) in new[] { (MarkerKind.IntroAnchor, true), (MarkerKind.OutroAnchor, false) })
        {
            foreach (var m in t.MarkersOf(kind))
            {
                double px = XOf(item.ToMix(m.PosUs * 1e-6));
                double yb = full.Top;
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(px, yb), true, true);
                    g.LineTo(new Point(right ? px + 7 : px - 7, yb), true, false);
                    g.LineTo(new Point(px, yb + 9), true, false);
                }
                geo.Freeze();
                dc.DrawGeometry(ancBr, null, geo);
            }
        }

        dc.Pop();
    }

    private void DrawEnvelope(DrawingContext dc, List<(double T, double Y)> pts, Color color, Rect full, bool hasBaseline)
    {
        if (pts.Count == 0) return;
        var br = Theme.Brush(color);
        var pen = new Pen(br, 1.4);
        pen.Freeze();
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            var startPt = hasBaseline ? new Point(full.Left, pts[0].Y) : new Point(XOf(pts[0].T), pts[0].Y);
            g.BeginFigure(startPt, false, false);
            foreach (var (t, y) in pts) g.LineTo(new Point(XOf(t), y), true, false);
            if (hasBaseline) g.LineTo(new Point(full.Right, pts[^1].Y), true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
        foreach (var (t, y) in pts)
            dc.DrawEllipse(br, null, new Point(XOf(t), y), 3, 3);
    }

    private void DrawTempoLane(DrawingContext dc, MixLayout L, double w)
    {
        double lt = LaneTop;
        dc.DrawRectangle(Theme.Brush(Theme.Header), null, new Rect(0, lt, w, TempoLaneHeight));
        dc.DrawRectangle(Theme.Brush(Theme.GridStrong), null, new Rect(0, lt, w, 1));
        var pts = L.TempoPoints.ToList();
        if (pts.Count == 0 && L.Items.FirstOrDefault(x => !x.Overlay) is { } first)
            pts.Add(new MixLayout.TempoPoint(first.MixStart, first.Tempo, first.Index, true));
        foreach (var p in pts)
        {
            double px = XOf(p.Mix);
            if (px < -60 || px > w + 2) continue;
            var br = Theme.Brush(p.Original ? Theme.WithAlpha(Theme.Tempo, 0.55) : Theme.Tempo);
            dc.DrawRectangle(br, null, new Rect(px - 0.5, lt + 3, 1.5, 13));
            dc.DrawRectangle(br, null, new Rect(px - 4, lt + 15, 9, 1.5));
            dc.DrawText(MakeText(p.Bpm.ToString("F2", CultureInfo.InvariantCulture), Theme.MonoBoldFont, 9.5, br), new Point(px + 4, lt + 3));
        }
    }

    private (int Track, uint Type, double Mix)? FindLanePoint(double px)
    {
        var pts = MixSession.Shared.Layout.TempoPoints;
        if (pts.Count == 0) return null;
        var best = pts.OrderBy(p => Math.Abs(XOf(p.Mix) - px)).First();
        return Math.Abs(XOf(best.Mix) - px) <= 8 ? (best.Track, best.Original ? MarkerKind.OriginalTempo : MarkerKind.Tempo, best.Mix) : null;
    }

    private int? HitTrack(Point p)
    {
        for (int i = _trackRects.Count - 1; i >= 0; i--)
            if (_trackRects[i].Rect.Contains(p)) return _trackRects[i].Index;
        return null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var p = e.GetPosition(this);
        _dragFrom = null;
        if (RangeSel is not null) { RangeSel = null; InvalidateVisual(); }

        if (p.Y >= LaneTop)
        {
            LaneClick = (Math.Max(0, TimeOf(p.X)), FindLanePoint(p.X));
            if (e.ClickCount == 2 && LaneClick.Point is { } pt)
            {
                double cur = MixSession.Shared.Layout.TempoPoints
                    .FirstOrDefault(x => x.Track == pt.Track && Math.Abs(x.Mix - pt.Mix) < 1e-6).Bpm;
                if (cur > 0) OnInlineLaneEditRequest?.Invoke(cur);
                return;
            }
        }
        else if (p.Y >= RulerHeight)
        {
            int? hit = HitTrack(p);
            MixSession.Shared.SelectedTrack = hit;
            if (hit is int hi) { _dragFrom = (hi, p.X); CaptureMouse(); }
        }
        Playhead = Math.Max(0, TimeOf(p.X));
        Player.Shared.Seek(Playhead);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - d.StartX) <= 3) return;
        var tr = _trackRects.LastOrDefault(x => x.Index == d.Track);
        if (tr.Rect.IsEmpty) return;
        double Snap(double t) => SnapFunc is not null ? SnapFunc(t) : t;
        double lo = Math.Max(TimeOf(tr.Rect.Left), Snap(TimeOf(Math.Min(d.StartX, p.X))));
        double hi = Math.Min(TimeOf(tr.Rect.Right), Snap(TimeOf(Math.Max(d.StartX, p.X))));
        RangeSel = hi > lo ? (d.Track, lo, hi) : null;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        _dragFrom = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        var p = e.GetPosition(this);
        if (p.Y >= LaneTop)
        {
            LaneClick = (Math.Max(0, TimeOf(p.X)), FindLanePoint(p.X));
            OnLaneContextMenu?.Invoke(LaneClick.Time, LaneClick.Point);
            e.Handled = true;
            return;
        }
        if (p.Y >= RulerHeight)
        {
            int? hit = HitTrack(p);
            if (hit is int hi) { MixSession.Shared.SelectedTrack = hi; Playhead = Math.Max(0, TimeOf(p.X)); }
            OnTrackContextMenu?.Invoke(hit);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Space) { Player.Shared.Toggle(Playhead); e.Handled = true; }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Pps *= e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            e.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(EffectDragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(EffectDragFormat)) return;
        string? name = e.Data.GetData(EffectDragFormat) as string;
        if (string.IsNullOrEmpty(name)) return;
        var p = e.GetPosition(this);
        int? hit = (p.Y >= RulerHeight && p.Y < LaneTop) ? HitTrack(p) : null;
        (double A, double B)? range = null;
        if (RangeSel is { } r && r.Track == hit && TimeOf(p.X) >= r.A && TimeOf(p.X) <= r.B)
            range = (r.A, r.B);
        OnEffectDropped?.Invoke(name, hit, range);
        e.Handled = true;
    }
}

/// <summary>Left strip controls (VOL, BASS, MID, TREB dials and 1/2/4/8 loop buttons per strip).</summary>
public sealed class StripControlsView : FrameworkElement
{
    private int _strips = 4;
    public int Strips { get => _strips; set { _strips = Math.Max(1, value); InvalidateVisual(); } }

    public StripControlsView()
    {
        Width = 132;
        Theme.Changed += () => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.DrawRectangle(Theme.Brush(Theme.PanelRaised), null, new Rect(0, 0, w, h));
        double sh = Math.Max(20, (h - TimelineView.RulerHeight - TimelineView.TempoLaneHeight) / _strips);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var dimBr = Theme.Brush(Theme.TextDim);
        var txtBr = Theme.Brush(Theme.Text);
        var panelBr = Theme.Brush(Theme.Panel);
        var accBr = Theme.Brush(Theme.Accent);
        var gridBr = Theme.Brush(Theme.Grid);
        var strongPen = new Pen(Theme.Brush(Theme.GridStrong), 1);
        strongPen.Freeze();

        string[] knobNames = ["VOL", "BASS", "MID", "TREB"];
        string[] loops = ["1", "2", "4", "8"];

        for (int k = 0; k < _strips; k++)
        {
            double y = TimelineView.RulerHeight + k * sh;
            dc.DrawRectangle(gridBr, null, new Rect(0, y + sh - 1, w, 1));
            dc.DrawText(new FormattedText($"STRIP {k + 1}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.UiBoldFont, 9, dimBr, dpi), new Point(8, y + 4));
            for (int i = 0; i < 4; i++)
            {
                double cx = 19 + i * 30, cy = y + 31;
                dc.DrawEllipse(panelBr, strongPen, new Point(cx, cy), 11, 11);
                dc.DrawRectangle(accBr, null, new Rect(cx - 1, cy - 8, 2, 7));
                dc.DrawText(new FormattedText(knobNames[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.UiFont, 7.5, dimBr, dpi),
                            new Point(8 + i * 30 + (knobNames[i].Length == 3 ? 3 : 0), y + 43));
            }
            if (sh > 70)
            {
                for (int i = 0; i < 4; i++)
                {
                    var br = new Rect(8 + i * 26, y + 56, 22, 14);
                    dc.DrawRoundedRectangle(panelBr, null, br, 3, 3);
                    dc.DrawText(new FormattedText(loops[i], CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.UiBoldFont, 9, txtBr, dpi),
                                new Point(br.Left + 8, br.Top + 1));
                }
            }
        }
    }
}

/// <summary>Live L/R output peak meters and short-term LUFS readout.</summary>
public sealed class MeterView : FrameworkElement
{
    public float LeftLevel { get; set; }
    public float RightLevel { get; set; }
    public double Lufs { get; set; } = double.NegativeInfinity;

    public MeterView()
    {
        Width = 44;
        Theme.Changed += () => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Theme.Brush(Theme.PanelRaised), null, new Rect(0, 0, w, h));

        double barH = Math.Max(10, h - 40);
        float[] lvls = [LeftLevel, RightLevel];
        var bgBr = Theme.Brush(Theme.Background);
        for (int i = 0; i < 2; i++)
        {
            var bar = new Rect(10 + i * 14, 10, 9, barH);
            dc.DrawRectangle(bgBr, null, bar);
            double lvl = Math.Clamp(lvls[i], 0f, 1f);
            double fh = barH * lvl;
            var fill = new Rect(bar.Left, bar.Bottom - fh, bar.Width, fh);
            dc.DrawRectangle(Theme.Brush(lvl > 0.9 ? Theme.Bass : Theme.Accent), null, fill);
        }

        string txt = double.IsFinite(Lufs) && Lufs > -70 ? Lufs.ToString("F1", CultureInfo.InvariantCulture) : "—";
        var ft = new FormattedText(txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.MonoBoldFont, 9,
                                   Theme.Brush(Lufs > -9 ? Theme.Bass : Theme.Text), dpi);
        dc.DrawText(ft, new Point((w - ft.Width) * 0.5, h - 26));
        dc.DrawText(new FormattedText("LUFS", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.UiBoldFont, 7.5, Theme.Brush(Theme.TextDim), dpi),
                    new Point(9, h - 14));
    }
}
