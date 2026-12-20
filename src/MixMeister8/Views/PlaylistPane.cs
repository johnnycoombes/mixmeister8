using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MixMeister8.Audio;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Views;

/// <summary>
/// Top-right pane: transport controls (Play/Pause, Stop, Prev, Next, Mix Now), Export / Burn CD buttons,
/// and the playlist table with per-row editable TRANSITION pills and red missing-audio highlighting.
/// </summary>
public sealed class PlaylistPane : Grid
{
    private readonly Button _playBtn = new() { Content = "▶", ToolTip = "Play/Pause (Space)", Width = 28, Height = 22, FontSize = 11 };
    private readonly Button _stopBtn = new() { Content = "■", ToolTip = "Stop", Width = 26, Height = 22, FontSize = 11 };
    private readonly Button _prevBtn = new() { Content = "⏮", ToolTip = "Previous Track", Width = 26, Height = 22, FontSize = 11 };
    private readonly Button _nextBtn = new() { Content = "⏭", ToolTip = "Next Track", Width = 26, Height = 22, FontSize = 11 };
    private readonly Button _mixNowBtn = new() { Content = "Mix Now", ToolTip = "Mix Now (F6)", Padding = new Thickness(7, 1, 7, 1), Height = 22, FontSize = 10.5 };
    private readonly Button _exportBtn = new() { Content = "Export…", ToolTip = "Export playlist to file", Padding = new Thickness(7, 1, 7, 1), Height = 22, FontSize = 10.5 };
    private readonly Button _burnBtn = new() { Content = "Burn CD…", ToolTip = "Burn Playlist onto an Audio CD", Padding = new Thickness(7, 1, 7, 1), Height = 22, FontSize = 10.5 };
    private readonly ListView _table = new() { BorderThickness = new Thickness(0), AllowDrop = true, SelectionMode = SelectionMode.Single };

    private List<(string Key, double Width)> _visibleCols;
    private bool _suppressSelection;

    public Action? OnPlayPause { get; set; }
    public Action? OnStop { get; set; }
    public Action? OnPreviousTrack { get; set; }
    public Action? OnNextTrack { get; set; }
    public Action? OnMixNow { get; set; }
    public Action? OnExport { get; set; }
    public Action? OnBurnCd { get; set; }
    public Action<int, string>? OnTransitionChanged { get; set; }
    public Action<int>? OnPlayFromRow { get; set; }
    public Action<string[]>? OnDropLibraryPaths { get; set; }
    public Action? OnDeleteSelected { get; set; }
    public Action? OnFindSimilar { get; set; }
    public Action? OnTweaks { get; set; }
    public Action? OnQuickSaveTweak { get; set; }

    public sealed class PlaylistRowVm
    {
        public int RowIndex { get; init; }
        public string Index => (RowIndex + 1).ToString(CultureInfo.InvariantCulture);
        public string Title { get; init; } = "";
        public string Artist { get; init; } = "";
        public string Bpm { get; init; } = "";
        public string Key { get; init; } = "";
        public string KeyCode { get; init; } = "";
        public string Transition { get; set; } = "";
        public List<string> TransitionChoices { get; init; } = new();
        public bool TransitionEnabled { get; init; }
        public Brush TransitionBg { get; init; } = Brushes.DarkOliveGreen;
        public string Album { get; init; } = "";
        public string Time { get; init; } = "";
        public string Year { get; init; } = "";
        public string Genre { get; init; } = "";
        public string Composer { get; init; } = "";
        public string FileName { get; init; } = "";
        public string DateAdded { get; init; } = "";
        public string Rating { get; init; } = "";
        public string Comments { get; init; } = "";
        public string Track { get; init; } = "";
        public string BitRate { get; init; } = "";
        public string Label { get; init; } = "";
        public string User1 { get; init; } = "";
        public string User2 { get; init; } = "";
        public Brush RowForeground { get; init; } = Brushes.White;
        public string ToolTipText { get; init; } = "";
    }

    public PlaylistPane()
    {
        SetResourceReference(BackgroundProperty, "PanelBrush");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 0, 6, 0) };
        header.SetResourceReference(Border.BackgroundProperty, "HeaderBrush");
        header.SetResourceReference(Border.BorderBrushProperty, "GridStrongBrush");

        var bar = new DockPanel { LastChildFill = false };
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in new[] { _playBtn, _stopBtn, _prevBtn, _nextBtn, _mixNowBtn })
        {
            b.Margin = new Thickness(0, 0, 4, 0);
            left.Children.Add(b);
        }
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _exportBtn.Margin = new Thickness(0, 0, 4, 0);
        right.Children.Add(_exportBtn);
        right.Children.Add(_burnBtn);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);

        _playBtn.Click += (_, _) => OnPlayPause?.Invoke();
        _stopBtn.Click += (_, _) => OnStop?.Invoke();
        _prevBtn.Click += (_, _) => OnPreviousTrack?.Invoke();
        _nextBtn.Click += (_, _) => OnNextTrack?.Invoke();
        _mixNowBtn.Click += (_, _) => OnMixNow?.Invoke();
        _exportBtn.Click += (_, _) => OnExport?.Invoke();
        _burnBtn.Click += (_, _) => OnBurnCd?.Invoke();

        header.Child = bar;
        SetRow(header, 0);
        Children.Add(header);

        _table.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        _table.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _table.SelectionChanged += (_, _) =>
        {
            if (_suppressSelection) return;
            MixSession.Shared.SelectedTrack = _table.SelectedIndex >= 0 ? _table.SelectedIndex : null;
        };
        _table.MouseDoubleClick += (_, _) =>
        {
            if (_table.SelectedIndex >= 0) OnPlayFromRow?.Invoke(_table.SelectedIndex);
        };
        _table.DragOver += OnDragOver;
        _table.Drop += OnDrop;
        _table.ContextMenu = BuildContextMenu();

        SetRow(_table, 1);
        Children.Add(_table);

        _visibleCols = Columns.LoadLayout("Playlist", Columns.PlaylistKeys, ["Index", "Title", "Artist", "Bpm", "Transition", "Key"]);
        RebuildColumns();

        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(Reload);
        MixSession.Shared.SelectionChanged += () => Dispatcher.BeginInvoke(SyncSelection);
        Player.Shared.StateChanged += () => Dispatcher.BeginInvoke(UpdatePlayIcon);
        Theme.Changed += () => Dispatcher.BeginInvoke(() => { UpdatePlayIcon(); Reload(); });

        Reload();
    }

    private ContextMenu BuildContextMenu()
    {
        var cm = new ContextMenu();
        void Add(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        Add("Delete", () => OnDeleteSelected?.Invoke());
        cm.Items.Add(new Separator());
        Add("Find Similar Tracks", () => OnFindSimilar?.Invoke());
        cm.Items.Add(new Separator());
        Add("Tweaks...", () => OnTweaks?.Invoke());
        Add("Quick Save Tweak", () => OnQuickSaveTweak?.Invoke());
        return cm;
    }

    private void UpdatePlayIcon()
    {
        bool playing = Player.Shared.IsPlaying;
        _playBtn.Content = playing ? "⏸" : "▶";
        _playBtn.Foreground = Theme.Brush(playing ? Theme.Accent : Theme.Text);
    }

    public void ToggleColumn(string key)
    {
        if (!Columns.PlaylistKeys.Contains(key)) return;
        int idx = _visibleCols.FindIndex(c => c.Key == key);
        if (idx >= 0) { if (_visibleCols.Count > 1) _visibleCols.RemoveAt(idx); }
        else { _visibleCols.Add((key, Columns.Def(key)?.Width ?? 80)); }
        Columns.SaveLayout("Playlist", Columns.PlaylistKeys, _visibleCols);
        RebuildColumns();
    }

    private void RebuildColumns()
    {
        var gv = new GridView { AllowsColumnReorder = true };
        var headerMenu = new ContextMenu();
        foreach (string k in Columns.PlaylistKeys)
        {
            var d = Columns.Def(k);
            if (d is null) continue;
            var mi = new MenuItem { Header = d.Value.Title, IsCheckable = true, IsChecked = _visibleCols.Any(c => c.Key == k) };
            string ck = k;
            mi.Click += (_, _) => ToggleColumn(ck);
            headerMenu.Items.Add(mi);
        }
        gv.ColumnHeaderContextMenu = headerMenu;

        foreach (var (key, width) in _visibleCols)
        {
            var def = Columns.Def(key);
            if (def is null) continue;
            var col = new GridViewColumn { Header = def.Value.Title, Width = width };
            if (key == "Transition")
            {
                var cb = new FrameworkElementFactory(typeof(ComboBox));
                cb.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(PlaylistRowVm.TransitionChoices)));
                cb.SetBinding(Selector.SelectedItemProperty, new Binding(nameof(PlaylistRowVm.Transition)) { Mode = BindingMode.TwoWay });
                cb.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(PlaylistRowVm.TransitionEnabled)));
                cb.SetValue(Control.FontSizeProperty, 10.5);
                cb.SetValue(FrameworkElement.HeightProperty, 20.0);
                cb.SetValue(FrameworkElement.WidthProperty, Math.Max(90, width - 10));
                cb.AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler(OnTransitionComboChanged));
                col.CellTemplate = new DataTemplate { VisualTree = cb };
            }
            else
            {
                var factory = new FrameworkElementFactory(typeof(TextBlock));
                factory.SetBinding(TextBlock.TextProperty, new Binding(key));
                factory.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(PlaylistRowVm.RowForeground)));
                factory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
                factory.SetValue(TextBlock.FontSizeProperty, 11.5);
                if (def.Value.Numeric)
                {
                    factory.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
                    factory.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
                }
                col.CellTemplate = new DataTemplate { VisualTree = factory };
            }
            gv.Columns.Add(col);
        }
        _table.View = gv;
    }

    private void OnTransitionComboChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || sender is not ComboBox cb || cb.DataContext is not PlaylistRowVm vm || cb.SelectedItem is not string name) return;
        var tracks = MixSession.Shared.Doc.Tracks;
        if (vm.RowIndex >= 0 && vm.RowIndex < tracks.Count && tracks[vm.RowIndex].TransitionOut != name)
            OnTransitionChanged?.Invoke(vm.RowIndex, name);
    }

    public void Reload()
    {
        var s = MixSession.Shared;
        var rows = new List<PlaylistRowVm>(s.Doc.Tracks.Count);
        var txtBr = Theme.Brush(Theme.Text);
        var ovBr = Theme.Brush(Theme.Volume);
        var errBr = Theme.Brush(Theme.Bass);

        for (int i = 0; i < s.Doc.Tracks.Count; i++)
        {
            var t = s.Doc.Tracks[i];
            var lib = s.LibraryItemFor(t);
            string? found = s.AudioPath(i);
            double tempo = s.Layout.Items.FirstOrDefault(x => x.Index == i)?.Tempo ?? t.Bpm;

            string keyTxt = "";
            if (lib?.KeyNote is int kn)
            {
                int shifted = ((kn + (int)Math.Round(t.KeySemitones)) % 12 + 12) % 12;
                var tmp = lib.Clone();
                tmp.KeyNote = shifted;
                keyTxt = tmp.KeyText;
            }

            string curTr = t.TransitionOut ?? (i == s.Doc.Tracks.Count - 1 ? "" : Transitions.Default);
            var choices = Transitions.Names.ToList();
            if (!string.IsNullOrEmpty(curTr) && !choices.Contains(curTr)) choices.Add(curTr);

            rows.Add(new PlaylistRowVm
            {
                RowIndex = i,
                Title = !string.IsNullOrEmpty(lib?.Title) ? lib.Title : t.Title,
                Artist = lib?.Artist ?? "",
                Bpm = tempo.ToString("F1", CultureInfo.InvariantCulture),
                Key = keyTxt,
                KeyCode = lib?.KeyCode ?? "",
                Transition = curTr,
                TransitionChoices = choices,
                TransitionEnabled = !t.Overlay && i < s.Doc.Tracks.Count - 1,
                TransitionBg = Theme.Brush(t.Overlay ? Theme.Overlay : Theme.AccentDeep),
                Album = lib?.Album ?? "",
                Time = lib?.TimeText ?? "",
                Year = lib?.Year ?? "",
                Genre = lib?.Genre ?? "",
                Composer = lib?.Composer ?? "",
                FileName = t.Path,
                DateAdded = lib?.DateAdded?.ToShortDateString() ?? "",
                Rating = lib is not null ? new('★', Math.Clamp(lib.Rating, 0, 5)) : "",
                Comments = lib?.Comments ?? "",
                Track = lib is { TrackNumber: > 0 } ? lib.TrackNumber.ToString(CultureInfo.InvariantCulture) : "",
                BitRate = lib is { Bitrate: > 0 } ? (lib.Bitrate / 1000).ToString(CultureInfo.InvariantCulture) : "",
                Label = lib?.Label ?? "",
                User1 = lib?.User1 ?? "",
                User2 = lib?.User2 ?? "",
                RowForeground = found is not null ? (t.Overlay ? ovBr : txtBr) : errBr,
                ToolTipText = found ?? $"Audio not found: {t.Path}",
            });
        }

        _suppressSelection = true;
        try
        {
            _table.ItemsSource = rows;
            SyncSelection();
        }
        finally { _suppressSelection = false; }
    }

    private void SyncSelection()
    {
        _suppressSelection = true;
        try
        {
            if (MixSession.Shared.SelectedTrack is int i && i >= 0 && i < _table.Items.Count)
            {
                _table.SelectedIndex = i;
                _table.ScrollIntoView(_table.SelectedItem);
            }
            else _table.SelectedIndex = -1;
        }
        finally { _suppressSelection = false; }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(LibraryPane.LibraryItemDragFormat) || e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(LibraryPane.LibraryItemDragFormat) is string[] paths && paths.Length > 0)
        {
            OnDropLibraryPaths?.Invoke(paths);
            e.Handled = true;
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            Library8.Shared.Add(files);
            OnDropLibraryPaths?.Invoke(files);
            e.Handled = true;
        }
    }
}
