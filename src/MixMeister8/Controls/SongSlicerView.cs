using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MixMeister8.Audio;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Controls;

/// <summary>
/// Song Slicer (Beat Slicer) bottom tab: original BPM badge (drag or double-click),
/// measure/beat grid canvas, white grid-shift arrows, stretch handles, and metronome preview.
/// </summary>
public sealed class SongSlicerView : Grid
{
    public BpmBadge Badge { get; } = new();
    private readonly TextBlock _title = new() { FontSize = 10.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    public SlicerCanvas Canvas { get; } = new();
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly List<Button> _buttons = new();

    public Action<int>? OnSaveAsTweak { get; set; }

    public SongSlicerView()
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(154) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Border { Padding = new Thickness(8, 6, 8, 6) };
        left.SetResourceReference(Border.BackgroundProperty, "PanelRaisedBrush");
        var stack = new StackPanel { Orientation = Orientation.Vertical };

        var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var lbl = new TextBlock { Text = "ORIG BPM", FontSize = 9, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        DockPanel.SetDock(Badge, Dock.Right);
        topRow.Children.Add(Badge);
        topRow.Children.Add(lbl);
        stack.Children.Add(topRow);

        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _title.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(_title);

        Button MakeBtn(string text, string tip, Action click)
        {
            var b = new Button
            {
                Content = text, ToolTip = tip, Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(0, 0, 4, 4),
                FontSize = 10.5, MinWidth = 28, Height = 22, Cursor = Cursors.Hand,
            };
            b.Click += (_, _) => click();
            _buttons.Add(b);
            return b;
        }

        var row1 = new WrapPanel();
        row1.Children.Add(MakeBtn("▶", "Play preview with metronome", () => Canvas.PreviewPlay()));
        row1.Children.Add(MakeBtn("■", "Stop preview", () => Canvas.PreviewStop()));
        row1.Children.Add(MakeBtn("⚑", "Add Measure Start Marker", () => Canvas.AddMeasureStartMarker()));
        row1.Children.Add(MakeBtn("💾", "Save measure markers as a Tweak", () =>
        {
            if (MixSession.Shared.SelectedTrack is int i) OnSaveAsTweak?.Invoke(i);
        }));
        row1.Children.Add(MakeBtn("↺", "Restore default measure markers (analysis)", () => Canvas.RestoreTemplate()));
        row1.Children.Add(MakeBtn("✕", "Delete all measure markers", () => Canvas.DeleteAllMeasureMarkers()));
        stack.Children.Add(row1);

        left.Child = stack;
        SetColumn(left, 0);
        Children.Add(left);

        Canvas.Owner = this;
        _scroll.Content = Canvas;
        SetColumn(_scroll, 1);
        Children.Add(_scroll);

        Badge.OnCommit = v => Canvas.SetBpm(v);

        MixSession.Shared.SelectionChanged += () => Dispatcher.BeginInvoke(Reload);
        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(Reload);
        Waveforms.Shared.WaveformReady += _ => Dispatcher.BeginInvoke(Canvas.InvalidateVisual);
        Theme.Changed += () => Dispatcher.BeginInvoke(() => { Badge.InvalidateVisual(); Canvas.InvalidateVisual(); });
        Reload();
    }

    public void Reload()
    {
        var s = MixSession.Shared;
        int? i = s.SelectedTrack is int sel && sel >= 0 && sel < s.Doc.Tracks.Count ? sel : null;
        Canvas.TrackIndex = i;
        if (i is int idx)
        {
            var t = s.Doc.Tracks[idx];
            var lib = s.LibraryItemFor(t);
            string nm = !string.IsNullOrEmpty(lib?.Title) ? lib.Title : t.Title;
            _title.Text = $"{idx + 1} - \"{nm}\"";
            Badge.Value = t.BarUs > 0 ? 240e6 / t.BarUs : (t.OriginalBpm ?? t.Bpm);
        }
        else
        {
            _title.Text = "Select a track";
            Badge.Value = 0;
        }
        Badge.IsEnabled = i.HasValue;
        foreach (var b in _buttons) b.IsEnabled = i.HasValue;
        Canvas.ResetDraft();
        Canvas.InvalidateMeasure();
        Canvas.InvalidateVisual();
    }
}

public sealed class BpmBadge : Grid
{
    private double _value;
    private (Point Pt, double Val)? _drag;
    private TextBox? _editor;
    private readonly Border _pill;
    private readonly TextBlock _txt;

    public Action<double>? OnCommit { get; set; }

    public double Value
    {
        get => _value;
        set { _value = value; UpdateLabel(); }
    }

    public BpmBadge()
    {
        Width = 60;
        Height = 20;
        ToolTip = "Original BPM (drag to adjust, double-click to type)";
        Cursor = Cursors.SizeNS;
        _pill = new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1) };
        _pill.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        _pill.SetResourceReference(Border.BorderBrushProperty, "GridStrongBrush");
        _txt = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        _txt.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _pill.Child = _txt;
        Children.Add(_pill);
        UpdateLabel();
    }

    private void UpdateLabel() => _txt.Text = _value > 0 ? _value.ToString("F2", CultureInfo.InvariantCulture) : "—";

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsEnabled || _value <= 0) return;
        if (e.ClickCount == 2) { BeginEdit(); e.Handled = true; return; }
        _drag = (e.GetPosition(this), _value);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        double k = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.002 : 0.02;
        Value = Math.Clamp(d.Val + ((p.X - d.Pt.X) - (p.Y - d.Pt.Y)) * k, 20.0, 300.0);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag is not { } d) return;
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (Math.Abs(_value - d.Val) > 1e-4) OnCommit?.Invoke(Math.Round(_value * 100.0) / 100.0);
    }

    private void BeginEdit()
    {
        if (_editor is not null) return;
        _editor = new TextBox
        {
            Text = _value.ToString("F2", CultureInfo.InvariantCulture),
            FontFamily = new FontFamily("Consolas"), FontSize = 10.5, TextAlignment = TextAlignment.Center,
            Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center,
        };
        _editor.KeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Enter) CommitEdit();
            else if (ke.Key == Key.Escape) EndEdit();
        };
        _editor.LostFocus += (_, _) => CommitEdit();
        Children.Add(_editor);
        _editor.Focus();
        _editor.SelectAll();
    }

    private void CommitEdit()
    {
        if (_editor is null) return;
        string raw = _editor.Text.Replace(',', '.');
        EndEdit();
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is >= 20 and <= 300)
        {
            Value = v;
            OnCommit?.Invoke(v);
        }
    }

    private void EndEdit()
    {
        if (_editor is null) return;
        Children.Remove(_editor);
        _editor = null;
    }
}

public sealed class SlicerCanvas : FrameworkElement
{
    public const double RulerHeight = 16;
    private enum DragMode { Shift, StretchStart, StretchEnd, Marker }

    public SongSlicerView? Owner { get; set; }
    public int? TrackIndex { get; set; }
    private double _zoom = 1.0;
    private double _cursor;
    private (List<long> Markers, long Bar)? _draft;
    private (DragMode Mode, double StartSec, List<long> Orig, long Bar, int MarkerIdx)? _drag;
    private readonly SlicerPreview _preview = new();
    private readonly DispatcherTimer _previewTimer;

    public SlicerCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _previewTimer.Tick += (_, _) => { if (_preview.IsPlaying) InvalidateVisual(); else _previewTimer.Stop(); };
        ContextMenu = BuildContextMenu();
    }

    private ContextMenu BuildContextMenu()
    {
        var cm = new ContextMenu();
        var add = new MenuItem { Header = "Add Measure Start Marker" };
        add.Click += (_, _) => AddMeasureStartMarker();
        var del = new MenuItem { Header = "Delete All Measure Markers" };
        del.Click += (_, _) => DeleteAllMeasureMarkers();
        cm.Items.Add(add);
        cm.Items.Add(del);
        return cm;
    }

    public void ResetDraft() { _draft = null; _drag = null; }

    private PLTrack? Track => TrackIndex is int i && i >= 0 && i < MixSession.Shared.Doc.Tracks.Count ? MixSession.Shared.Doc.Tracks[i] : null;
    private string? AudioPath => TrackIndex is int i ? MixSession.Shared.AudioPath(i) : null;
    private double Duration
    {
        get
        {
            if (AudioPath is { } p && Waveforms.Shared.Get(p) is { } w) return w.Seconds;
            return (Track?.LengthUs ?? 0) * 1e-6;
        }
    }
    private List<long> Markers => _draft?.Markers ?? (Track?.BeatMarkersUs.OrderBy(x => x).ToList() ?? new());
    private long BarUs => _draft?.Bar ?? (Track?.BarUs ?? 0);

    private double Pps => Duration > 0 ? ActualWidth / Duration : 1.0;
    private double XOf(double s) => s * Pps;
    private double TimeOf(double px) => px / Math.Max(1e-6, Pps);

    protected override Size MeasureOverride(Size availableSize)
    {
        double baseW = double.IsInfinity(availableSize.Width) ? 800 : Math.Max(400, availableSize.Width);
        double h = double.IsInfinity(availableSize.Height) ? 100 : Math.Max(60, availableSize.Height);
        return new Size(baseW * _zoom, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Theme.Brush(Theme.Background), null, new Rect(0, 0, w, h));

        if (Track is null || Duration <= 0)
        {
            dc.DrawText(new FormattedText("Select a track on the timeline or in the playlist.", CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight, Theme.UiFont, 11, Theme.Brush(Theme.TextDim), dpi), new Point(12, 24));
            return;
        }

        var mSec = Markers.Select(x => x * 1e-6).ToList();
        var g = SlicerGrid.Build(mSec, BarUs * 1e-6, Duration);
        var body = new Rect(0, RulerHeight, w, Math.Max(10, h - RulerHeight));

        if (g.Measures.Count > 0)
        {
            double a = g.Measures[0].T;
            double b = mSec.Count == 1 ? Duration : g.Measures[^1].T;
            dc.DrawRectangle(Theme.Brush(Theme.WithAlpha(Theme.Accent, 0.28)), null,
                             new Rect(XOf(a), body.Top, Math.Max(1, XOf(b) - XOf(a)), body.Height));
        }

        if (AudioPath is { } ap && Waveforms.Shared.Get(ap) is { } wave && wave.Seconds > 0)
        {
            var waveBr = Theme.Brush(Theme.WithAlpha(Theme.Accent, 0.9));
            double baseY = body.Bottom - 2, amp = Math.Max(4, body.Height - 6);
            for (double px = 0; px < w; px += 1)
            {
                int bin = (int)(TimeOf(px) / wave.Seconds * wave.Peaks.Length);
                if (bin < 0 || bin >= wave.Peaks.Length) continue;
                double a = wave.Peaks[bin] * amp;
                dc.DrawRectangle(waveBr, null, new Rect(px, baseY - a, 1, Math.Max(1, a)));
            }
        }

        var beatBr = Theme.Brush(Theme.WithAlpha(Theme.AccentDeep, 0.55));
        foreach (double b in g.Beats) dc.DrawRectangle(beatBr, null, new Rect(XOf(b), body.Top, 1, body.Height));
        var measBr = Theme.Brush(Theme.WithAlpha(Theme.Background, 0.55));
        foreach (var mm in g.Measures) dc.DrawRectangle(measBr, null, new Rect(XOf(mm.T), body.Top, 1, body.Height));

        dc.DrawRectangle(Theme.Brush(Theme.Header), null, new Rect(0, 0, w, RulerHeight));
        if (g.Measures.Count > 0)
        {
            double a = g.Measures[0].T;
            double b = mSec.Count == 1 ? Duration : g.Measures[^1].T;
            dc.DrawRectangle(Theme.Brush(Theme.Accent), null, new Rect(XOf(a), RulerHeight - 5, Math.Max(1, XOf(b) - XOf(a)), 5));
        }

        var ancBr = Theme.Brush(Theme.Anchor);
        var txtBr = Theme.Brush(Theme.Text);
        foreach (var l in g.Labels)
        {
            double px = XOf(l.T);
            dc.DrawRectangle(ancBr, null, new Rect(px, RulerHeight, 1.5, body.Height));
            var flag = new StreamGeometry();
            using (var gg = flag.Open())
            {
                gg.BeginFigure(new Point(px, RulerHeight), true, true);
                gg.LineTo(new Point(px + 7, RulerHeight + 4), true, false);
                gg.LineTo(new Point(px, RulerHeight + 8), true, false);
            }
            flag.Freeze();
            dc.DrawGeometry(ancBr, null, flag);
            dc.DrawText(new FormattedText($"{l.N}:0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.MonoBoldFont, 8.5, txtBr, dpi),
                        new Point(px + 3, 1));
        }

        // White grid-shift arrows on first & last marker
        var arrowTargets = new List<double>();
        if (mSec.Count > 0) arrowTargets.Add(XOf(mSec[0]));
        if (mSec.Count > 1) arrowTargets.Add(XOf(mSec[^1]));
        foreach (double px in arrowTargets)
        {
            var arr = new StreamGeometry();
            using (var gg = arr.Open())
            {
                gg.BeginFigure(new Point(px - 7, 8), true, true);
                gg.LineTo(new Point(px - 2, 4), true, false);
                gg.LineTo(new Point(px - 2, 12), true, false);
                gg.BeginFigure(new Point(px + 7, 8), true, true);
                gg.LineTo(new Point(px + 2, 4), true, false);
                gg.LineTo(new Point(px + 2, 12), true, false);
            }
            arr.Freeze();
            dc.DrawGeometry(Brushes.White, null, arr);
        }

        double curX = XOf(_preview.IsPlaying ? _preview.Position : _cursor);
        dc.DrawRectangle(Theme.Brush(Theme.Playhead), null, new Rect(curX - 0.75, 0, 1.5, h));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var p = e.GetPosition(this);
        var m = Markers;
        _drag = null;
        if (m.Count > 0)
        {
            var xs = m.Select(v => XOf(v * 1e-6)).ToList();
            if (p.Y < RulerHeight)
            {
                if (Math.Abs(p.X - xs[0]) < 9 || (m.Count > 1 && Math.Abs(p.X - xs[^1]) < 9))
                    _drag = (DragMode.Shift, TimeOf(p.X), m, BarUs, -1);
                else if (m.Count > 2)
                {
                    int best = Enumerable.Range(1, m.Count - 2).OrderBy(idx => Math.Abs(xs[idx] - p.X)).First();
                    if (Math.Abs(xs[best] - p.X) < 6) _drag = (DragMode.Marker, TimeOf(p.X), m, BarUs, best);
                }
            }
            else
            {
                if (m.Count > 1 && Math.Abs(p.X - xs[^1]) < 5) _drag = (DragMode.StretchEnd, TimeOf(p.X), m, BarUs, -1);
                else if (Math.Abs(p.X - xs[0]) < 5) _drag = (m.Count > 1 ? DragMode.StretchStart : DragMode.Shift, TimeOf(p.X), m, BarUs, -1);
            }
        }
        if (_drag is not null) { CaptureMouse(); return; }
        _cursor = Math.Clamp(TimeOf(p.X), 0, Duration);
        if (_preview.IsPlaying) PreviewPlay();
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        double now = TimeOf(e.GetPosition(this).X);
        switch (d.Mode)
        {
            case DragMode.Shift:
                long dt = (long)((now - d.StartSec) * 1e6);
                _draft = (d.Orig.Select(v => v + dt).ToList(), d.Bar);
                break;
            case DragMode.StretchEnd:
            {
                long a = d.Orig[0], z = d.Orig[^1];
                long nz = Math.Max(a + 200_000, (long)(now * 1e6));
                double k = (double)(nz - a) / Math.Max(1, z - a);
                _draft = (d.Orig.Select(v => a + (long)((v - a) * k)).ToList(), (long)(d.Bar * k));
                break;
            }
            case DragMode.StretchStart:
            {
                long a = d.Orig[0], z = d.Orig[^1];
                long na = Math.Min(z - 200_000, (long)(now * 1e6));
                double k = (double)(z - na) / Math.Max(1, z - a);
                _draft = (d.Orig.Select(v => z - (long)((z - v) * k)).ToList(), (long)(d.Bar * k));
                break;
            }
            case DragMode.Marker:
            {
                var copy = new List<long>(d.Orig);
                copy[d.MarkerIdx] = Math.Clamp((long)(now * 1e6), d.Orig[d.MarkerIdx - 1] + 50_000, d.Orig[d.MarkerIdx + 1] - 50_000);
                _draft = (copy, d.Bar);
                break;
            }
        }
        if (_draft is { } dr && dr.Bar > 0 && Owner is not null) Owner.Badge.Value = 240e6 / dr.Bar;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag is null) return;
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_draft is { } dr && TrackIndex is int idx) Commit(idx, dr.Markers, dr.Bar, "Song Slicer");
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        _cursor = Math.Clamp(TimeOf(e.GetPosition(this).X), 0, Duration);
        InvalidateVisual();
        base.OnMouseRightButtonDown(e);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15 : 1.0 / 1.15), 1.0, 64.0);
            InvalidateMeasure();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space) { if (_preview.IsPlaying) PreviewStop(); else PreviewPlay(); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    private void Commit(int i, List<long> markers, long barUs, string actionName)
    {
        var s = MixSession.Shared;
        if (i < 0 || i >= s.Doc.Tracks.Count) return;
        var old = s.Doc.Tracks[i];
        _draft = null;
        bool tempoChanged = barUs != old.BarUs && barUs > 0;
        Action<PLDocument> change = d =>
        {
            d.Tracks[i].BeatMarkersUs = markers.OrderBy(x => x).ToList();
            d.Tracks[i].BarUs = barUs;
            if (tempoChanged)
            {
                double bpm = Math.Round(240e6 / barUs * 1000.0) / 1000.0;
                d.Tracks[i].Bpm = bpm;
                d.Tracks[i].OriginalBpm = bpm;
                foreach (var li in d.Tracks[i].Layer)
                    if (li.IsMarker && li.Marker!.Type == MarkerKind.OriginalTempo) li.Marker.Value = bpm;
            }
        };
        if (tempoChanged) s.Mutate(actionName, change);
        else s.MutateLight(actionName, change);
    }

    public void SetBpm(double v)
    {
        if (TrackIndex is not int i || Track is not { } tr || v <= 0) return;
        long nb = (long)Math.Round(240e6 / v);
        var rescaled = SlicerGrid.Rescale(tr.BeatMarkersUs.OrderBy(x => x).ToList(), tr.BarUs, nb);
        Commit(i, rescaled, nb, "Change Original BPM");
    }

    public void AddMeasureStartMarker()
    {
        if (TrackIndex is not int i) return;
        var m = Markers;
        long at = (long)Math.Round(_cursor * 1e6);
        if (m.Any(x => Math.Abs(x - at) < 20_000)) return;
        m.Add(at);
        long b = BarUs > 0 ? BarUs : (long)Math.Round(240e6 / Math.Max(1.0, Track?.Bpm ?? 120.0));
        Commit(i, m, b, "Add Measure Start Marker");
    }

    public void DeleteAllMeasureMarkers()
    {
        if (TrackIndex is int i) Commit(i, new(), BarUs, "Delete All Measure Markers");
    }

    public void RestoreTemplate()
    {
        if (TrackIndex is not int i || AudioPath is not { } p) return;
        Task.Run(() =>
        {
            var a = AnalysisCache.AnalyzeCached(p);
            if (a is null || a.Bpm <= 0) return;
            double beat = 60.0 / a.Bpm, barS = 4.0 * beat;
            double m0 = a.FirstBeatS + a.Downbeat * beat;
            int n = Math.Max(1, (int)Math.Floor((a.Seconds - m0) / barS));
            Dispatcher.BeginInvoke(() => Commit(i, [(long)(m0 * 1e6), (long)((m0 + n * barS) * 1e6)], (long)(barS * 1e6), "Restore Default Measure Markers"));
        });
    }

    public void PreviewPlay()
    {
        if (Track is not { } tr || AudioPath is not { } p) return;
        Player.Shared.Stop();
        var g = SlicerGrid.Build(Markers.Select(x => x * 1e-6).ToList(), BarUs * 1e-6, Duration);
        _preview.Play(p, _cursor, g.Beats, g.Measures.Select(x => x.T).ToHashSet());
        _previewTimer.Start();
    }

    public void PreviewStop()
    {
        if (_preview.IsPlaying) _cursor = _preview.Position;
        _preview.Stop();
        _previewTimer.Stop();
        InvalidateVisual();
    }
}
