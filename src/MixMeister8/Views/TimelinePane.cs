using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MixMeister8.Audio;
using MixMeister8.Controls;
using MixMeister8.Core.Library;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Views;

/// <summary>
/// Center Timeline pane: toolbar (Snap, Strips, CURRENT/REMAINING/TOTAL pill, Master BPM + stepper,
/// logarithmic Zoom slider), StripControls on the left, scrollable TimelineView, and MeterView on the right.
/// </summary>
public sealed class TimelinePane : Grid
{
    public TimelineView Timeline { get; } = new();
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly ToggleButton _snapBtn = new() { Content = "Snap", FontSize = 10.5, Padding = new Thickness(8, 1, 8, 1), Height = 22, ToolTip = "Snap To Beat (Ctrl+Shift+B)" };
    private readonly ComboBox _stripsCombo = new() { FontSize = 10.5, Height = 22, Width = 80 };
    private readonly Border _pill = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 1, 10, 1), Height = 19, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _statusTxt = new() { FontFamily = new FontFamily("Consolas"), FontSize = 10.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _bpmBox = new() { Width = 58, Height = 20, FontFamily = new FontFamily("Consolas"), FontSize = 11, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Master BPM: type a tempo or use ▲▼ (adds a tempo marker at cursor)" };
    private readonly Slider _zoomSlider = new() { Minimum = 0, Maximum = 1, Value = 0.35, Width = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly StripControlsView _stripControls = new();
    private readonly MeterView _meters = new();
    private bool _suppressStrips;

    public Action? OnSnapToggled { get; set; }
    public Action<double, double>? OnMasterTempoSet { get; set; }

    public TimelinePane()
    {
        SetResourceReference(BackgroundProperty, "BgBrush");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(8, 0, 8, 0) };
        header.SetResourceReference(Border.BackgroundProperty, "HeaderBrush");
        header.SetResourceReference(Border.BorderBrushProperty, "GridStrongBrush");

        var bar = new DockPanel { LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _snapBtn.IsChecked = AppSettings.Current.SnapToBeat;
        _snapBtn.Margin = new Thickness(0, 0, 6, 0);
        _snapBtn.Click += (_, _) => OnSnapToggled?.Invoke();

        foreach (string s in new[] { "2 Strips", "4 Strips", "6 Strips", "8 Strips" }) _stripsCombo.Items.Add(s);
        _stripsCombo.Margin = new Thickness(0, 0, 10, 0);
        _stripsCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressStrips || _stripsCombo.SelectedIndex < 0) return;
            MixSession.Shared.Strips = new[] { 2, 4, 6, 8 }[_stripsCombo.SelectedIndex];
        };

        _pill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _statusTxt.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
        _pill.Child = _statusTxt;

        left.Children.Add(_snapBtn);
        left.Children.Add(_stripsCombo);
        left.Children.Add(_pill);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var bpmLbl = new TextBlock { Text = "BPM", FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        bpmLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _bpmBox.SetResourceReference(Control.BackgroundProperty, "PanelRaisedBrush");
        _bpmBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _bpmBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) CommitTypedBpm(); };

        var upBtn = new Button { Content = "▲", Width = 18, Height = 20, FontSize = 8, Padding = new Thickness(0), Margin = new Thickness(2, 0, 1, 0) };
        var dnBtn = new Button { Content = "▼", Width = 18, Height = 20, FontSize = 8, Padding = new Thickness(0), Margin = new Thickness(0, 0, 10, 0) };
        upBtn.Click += (_, _) => StepBpm(+0.1);
        dnBtn.Click += (_, _) => StepBpm(-0.1);

        var zoomLbl = new TextBlock { Text = "ZOOM", FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        zoomLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        _zoomSlider.ValueChanged += (_, _) => ApplyZoom();

        right.Children.Add(bpmLbl);
        right.Children.Add(_bpmBox);
        right.Children.Add(upBtn);
        right.Children.Add(dnBtn);
        right.Children.Add(zoomLbl);
        right.Children.Add(_zoomSlider);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);

        header.Child = bar;
        SetRow(header, 0);
        Children.Add(header);

        var main = new Grid();
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        main.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });

        SetColumn(_stripControls, 0);
        main.Children.Add(_stripControls);

        _scroll.Content = Timeline;
        SetColumn(_scroll, 1);
        main.Children.Add(_scroll);

        SetColumn(_meters, 2);
        main.Children.Add(_meters);

        SetRow(main, 1);
        Children.Add(main);

        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(UpdateView);
        Player.Shared.Tick += () => Dispatcher.BeginInvoke(OnPlayerTick);
        Theme.Changed += () => Dispatcher.BeginInvoke(UpdateView);

        ApplyZoom();
        UpdateView();
    }

    public void SetSnapChecked(bool on) => _snapBtn.IsChecked = on;

    public void UpdateView()
    {
        var s = MixSession.Shared;
        _suppressStrips = true;
        int idx = Array.IndexOf(new[] { 2, 4, 6, 8 }, s.Strips);
        _stripsCombo.SelectedIndex = idx >= 0 ? idx : 1;
        _suppressStrips = false;
        _stripControls.Strips = s.Strips;
        ShowTempo();
        UpdateStatus();
    }

    public void ShowTempo()
    {
        var L = MixSession.Shared.Layout;
        if (L.MasterBpm <= 0) { if (!_bpmBox.IsFocused) _bpmBox.Text = "—"; return; }
        if (!_bpmBox.IsFocused) _bpmBox.Text = L.TempoAt(Timeline.Playhead).ToString("F2", CultureInfo.InvariantCulture);
    }

    private void CommitTypedBpm()
    {
        string raw = _bpmBox.Text.Replace(',', '.');
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is >= 20 and <= 300)
            OnMasterTempoSet?.Invoke(Math.Round(v * 100.0) / 100.0, Timeline.Playhead);
        Timeline.Focus();
    }

    private void StepBpm(double delta)
    {
        double cur = MixSession.Shared.Layout.TempoAt(Timeline.Playhead);
        if (cur <= 0) cur = 120;
        double next = Math.Clamp(Math.Round((cur + delta) * 100.0) / 100.0, 20.0, 300.0);
        OnMasterTempoSet?.Invoke(next, Timeline.Playhead);
    }

    public void UpdateStatus()
    {
        var s = MixSession.Shared;
        double total = s.Layout.Total;
        double cur = Math.Min(Timeline.Playhead, total);
        int idx = s.Layout.Items.LastOrDefault(x => !x.Overlay && x.MixStart <= cur)?.Index + 1 ?? (s.Doc.Tracks.Count == 0 ? 0 : 1);
        static string Hms(double t) => $"{(int)t / 3600:D2}:{(int)t / 60 % 60:D2}:{(int)t % 60:D2}";
        string rec = Player.Shared.IsRecording ? $"   ● REC {Hms(Player.Shared.RecordedSeconds)}" : "";
        _statusTxt.Text = $"CURRENT {Hms(cur)}({idx})   REMAINING {Hms(Math.Max(0, total - cur))}   TOTAL {Hms(total)}({s.Doc.Tracks.Count}){rec}";
    }

    private void OnPlayerTick()
    {
        var p = Player.Shared;
        Timeline.Playhead = p.Position;
        _meters.LeftLevel = p.PeakL;
        _meters.RightLevel = p.PeakR;
        _meters.Lufs = p.IsPlaying ? p.ShortTermLufs : double.NegativeInfinity;
        _meters.InvalidateVisual();
        UpdateStatus();
        ShowTempo();

        if (p.IsPlaying)
        {
            double px = Timeline.XOf(p.Position);
            if (px > _scroll.HorizontalOffset + _scroll.ViewportWidth - 60 || px < _scroll.HorizontalOffset)
                _scroll.ScrollToHorizontalOffset(Math.Max(0, px - _scroll.ViewportWidth * 0.25));
        }
    }

    private void ApplyZoom()
    {
        Timeline.Pps = 0.5 * Math.Pow(400.0, _zoomSlider.Value);
        UpdateStatus();
    }

    public void ZoomBy(double factor)
    {
        _zoomSlider.Value = Math.Clamp(_zoomSlider.Value + Math.Log(factor) / Math.Log(400.0), 0.0, 1.0);
        ApplyZoom();
    }
}

/// <summary>Bottom pane switching between Song Slicer and Effects Rack.</summary>
public sealed class BottomPane : Grid
{
    public SongSlicerView Slicer { get; } = new();
    public EffectsRackView Rack { get; } = new();
    private readonly Button _slicerBtn = new() { Content = "Song Slicer", FontSize = 10.5, Padding = new Thickness(8, 1, 8, 1), Height = 20 };
    private readonly Button _rackBtn = new() { Content = "Effects Rack", FontSize = 10.5, Padding = new Thickness(8, 1, 8, 1), Height = 20 };
    public int ActiveTab { get; private set; }

    public BottomPane()
    {
        SetResourceReference(BackgroundProperty, "PanelBrush");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(25) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 0, 6, 0) };
        bar.SetResourceReference(Border.BackgroundProperty, "HeaderBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "GridStrongBrush");

        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _slicerBtn.Margin = new Thickness(0, 0, 4, 0);
        _slicerBtn.Click += (_, _) => ShowTab(0);
        _rackBtn.Click += (_, _) => ShowTab(1);
        sp.Children.Add(_slicerBtn);
        sp.Children.Add(_rackBtn);
        bar.Child = sp;

        SetRow(bar, 0);
        Children.Add(bar);

        var body = new Grid();
        body.Children.Add(Slicer);
        body.Children.Add(Rack);
        SetRow(body, 1);
        Children.Add(body);

        Theme.Changed += () => Dispatcher.BeginInvoke(UpdateButtons);
        ShowTab(AppSettings.Current.BottomTab);
    }

    public void ShowTab(int idx)
    {
        ActiveTab = idx == 0 ? 0 : 1;
        Slicer.Visibility = ActiveTab == 0 ? Visibility.Visible : Visibility.Collapsed;
        Rack.Visibility = ActiveTab == 1 ? Visibility.Visible : Visibility.Collapsed;
        AppSettings.Current.BottomTab = ActiveTab;
        AppSettings.Current.Save();
        if (ActiveTab == 0) Slicer.Reload(); else Rack.Reload();
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _slicerBtn.Background = Theme.Brush(ActiveTab == 0 ? Theme.AccentDeep : Theme.PanelRaised);
        _rackBtn.Background = Theme.Brush(ActiveTab == 1 ? Theme.AccentDeep : Theme.PanelRaised);
        _slicerBtn.Foreground = Theme.Brush(Theme.Text);
        _rackBtn.Foreground = Theme.Brush(Theme.Text);
    }
}
