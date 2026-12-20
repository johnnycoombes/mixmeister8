using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MixMeister8.Audio;
using MixMeister8.Controls;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Views;

/// <summary>
/// Top-left pane: Library and Effects tabs, Add Files button, background analysis progress,
/// Category filter (including Find Similar), instant search, and MixMeister columns.
/// </summary>
public sealed class LibraryPane : Grid
{
    public const string LibraryItemDragFormat = "MixMeister8.LibraryPaths";

    private readonly Button _libTab = new() { Content = "Library", FontSize = 11, Padding = new Thickness(8, 2, 8, 2), Height = 22 };
    private readonly Button _fxTab = new() { Content = "Effects", FontSize = 11, Padding = new Thickness(8, 2, 8, 2), Height = 22 };
    private readonly Button _addBtn = new() { Content = "+", ToolTip = "Add Files To Library...", FontSize = 12, FontWeight = FontWeights.Bold, Width = 24, Height = 22 };
    private readonly TextBlock _progressTxt = new() { FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Button _stopBtn = new() { Content = "✕", ToolTip = "Stop analysis (resumes next launch)", FontSize = 10, Width = 20, Height = 20, Visibility = Visibility.Collapsed };
    private readonly ComboBox _category = new() { Width = 148, Height = 22, FontSize = 11 };
    private readonly TextBox _search = new() { Width = 160, Height = 22, FontSize = 11, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Search Library" };
    private readonly ListView _table = new() { BorderThickness = new Thickness(0), AllowDrop = true, SelectionMode = SelectionMode.Extended };
    private readonly ListBox _effectsList = new() { BorderThickness = new Thickness(0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _empty = new() { Text = "The MixMeister library will appear here.\nClick + or drag audio files/folders here to add music.", FontSize = 12, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    private List<LibraryItem> _rows = new();
    private List<(string Key, double Width)> _visibleCols;
    private LibraryItem? _similarTo;
    private LibraryItem? _reference;
    private bool _suppressFilter;
    private Point _dragStart;

    public bool ShowingEffects => _effectsList.Visibility == Visibility.Visible;
    public IReadOnlyList<LibraryItem> SelectedItems => _table.SelectedItems.Cast<LibraryRowVm>().Select(r => r.Item).ToList();
    public LibraryItem? FirstSelectedItem => SelectedItems.FirstOrDefault();

    public Action? OnAddFiles { get; set; }
    public Action? OnAddSelectedToPlaylist { get; set; }
    public Action<LibraryItem>? OnTweaks { get; set; }

    public sealed class LibraryRowVm
    {
        public required LibraryItem Item { get; init; }
        public Brush RowBackground { get; init; } = Brushes.Transparent;
        public Brush KeyCodeBrush { get; init; } = Brushes.Gray;
        public Brush BpmBrush { get; init; } = Brushes.White;
        public FontWeight KeyWeight { get; init; } = FontWeights.Normal;

        public string Title => string.IsNullOrEmpty(Item.Title) ? Path.GetFileName(Item.Path) : Item.Title;
        public string Artist => Item.Artist;
        public string Bpm => Item.Bpm > 0 ? Item.Bpm.ToString("F1", CultureInfo.InvariantCulture) : "";
        public string Album => Item.Album;
        public string Time => Item.TimeText;
        public string Key => Item.KeyText;
        public string KeyCode => Item.KeyCode;
        public string Tweaked => TweakStore.HasTweaks(Item.FileId) ? ">" : "";
        public string Year => Item.Year;
        public string Genre => Item.Genre;
        public string Composer => Item.Composer;
        public string FileName => Item.Path;
        public string DateAdded => Item.DateAdded?.ToShortDateString() ?? "";
        public string Rating => new('★', Math.Clamp(Item.Rating, 0, 5));
        public string Comments => Item.Comments;
        public string Track => Item.TrackNumber > 0 ? Item.TrackNumber.ToString(CultureInfo.InvariantCulture) : "";
        public string BitRate => Item.Bitrate > 0 ? (Item.Bitrate / 1000).ToString(CultureInfo.InvariantCulture) : "";
        public string Label => Item.Label;
        public string User1 => Item.User1;
        public string User2 => Item.User2;
        public string Playlist => "";
    }

    public LibraryPane()
    {
        SetResourceReference(BackgroundProperty, "PanelBrush");
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(6, 0, 6, 0) };
        header.SetResourceReference(Border.BackgroundProperty, "HeaderBrush");
        header.SetResourceReference(Border.BorderBrushProperty, "GridStrongBrush");

        var bar = new DockPanel { LastChildFill = false };
        var leftGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _libTab.Margin = new Thickness(0, 0, 2, 0);
        _fxTab.Margin = new Thickness(0, 0, 8, 0);
        _addBtn.Margin = new Thickness(0, 0, 6, 0);
        _progressTxt.Margin = new Thickness(4, 0, 4, 0);
        _progressTxt.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");

        _libTab.Click += (_, _) => ShowTab(0);
        _fxTab.Click += (_, _) => ShowTab(1);
        _addBtn.Click += (_, _) => OnAddFiles?.Invoke();
        _stopBtn.Click += (_, _) => Library8.Shared.Cancel();

        leftGroup.Children.Add(_libTab);
        leftGroup.Children.Add(_fxTab);
        leftGroup.Children.Add(_addBtn);
        leftGroup.Children.Add(_progressTxt);
        leftGroup.Children.Add(_stopBtn);
        DockPanel.SetDock(leftGroup, Dock.Left);
        bar.Children.Add(leftGroup);

        var rightGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _category.Margin = new Thickness(0, 0, 6, 0);
        _category.SelectionChanged += (_, _) => { if (!_suppressFilter) Filter(); };
        _search.TextChanged += (_, _) => { if (!_suppressFilter) Filter(); };
        rightGroup.Children.Add(_category);
        rightGroup.Children.Add(_search);
        DockPanel.SetDock(rightGroup, Dock.Right);
        bar.Children.Add(rightGroup);

        header.Child = bar;
        SetRow(header, 0);
        Children.Add(header);

        // Library table
        _table.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        _table.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _table.MouseDoubleClick += (_, _) => OnAddSelectedToPlaylist?.Invoke();
        _table.PreviewMouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(_table);
        _table.MouseMove += OnTableMouseMove;
        _table.DragOver += OnTableDragOver;
        _table.Drop += OnTableDrop;
        _table.ContextMenu = BuildLibraryContextMenu();

        var body = new Grid();
        body.Children.Add(_table);
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        body.Children.Add(_empty);

        // Effects list
        _effectsList.SetResourceReference(Control.BackgroundProperty, "PanelBrush");
        _effectsList.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        foreach (var fx in FxCatalog.All) _effectsList.Items.Add(fx.ListName);
        _effectsList.MouseDoubleClick += (_, _) =>
        {
            if (_effectsList.SelectedItem is string name)
                EffectsActions.Add(name, MixSession.Shared.SelectedTrack);
        };
        _effectsList.PreviewMouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(_effectsList);
        _effectsList.MouseMove += OnEffectsMouseMove;
        body.Children.Add(_effectsList);

        SetRow(body, 1);
        Children.Add(body);

        _visibleCols = Columns.LoadLayout("Catalog", Columns.LibraryKeys, ["Title", "Artist", "Bpm", "Album", "Time", "Key", "KeyCode"]);
        RebuildColumns();

        MixSession.Shared.LibraryChanged += () => Dispatcher.BeginInvoke(Reload);
        MixSession.Shared.SelectionChanged += () => Dispatcher.BeginInvoke(UpdateReference);
        Library8.Shared.ProgressChanged += () => Dispatcher.BeginInvoke(UpdateProgress);
        TweakStore.TweaksChanged += _ => Dispatcher.BeginInvoke(Filter);
        Theme.Changed += () => Dispatcher.BeginInvoke(() => { UpdateTabVisuals(); Filter(); });

        ShowTab(0);
        Reload();
    }

    private ContextMenu BuildLibraryContextMenu()
    {
        var cm = new ContextMenu();
        void AddItem(string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => act();
            cm.Items.Add(mi);
        }
        AddItem("Add to End of Playlist", () => OnAddSelectedToPlaylist?.Invoke());
        cm.Items.Add(new Separator());
        AddItem("Preview Song", () => { if (FirstSelectedItem is { } it) Player.Shared.PreviewPlay(it.Path); });
        AddItem("Stop Previewing", () => Player.Shared.PreviewStop());
        cm.Items.Add(new Separator());
        AddItem("Find Similar Tracks", () => { if (FirstSelectedItem is { } it) ShowSimilar(it); });
        AddItem("Tweaks...", () => { if (FirstSelectedItem is { } it) OnTweaks?.Invoke(it); });
        cm.Items.Add(new Separator());
        AddItem("Delete from Library", () =>
        {
            var paths = SelectedItems.Select(x => x.Path).ToList();
            if (paths.Count > 0) Library8.Shared.Remove(paths);
        });
        return cm;
    }

    public void ShowTab(int idx)
    {
        bool fx = idx == 1;
        _effectsList.Visibility = fx ? Visibility.Visible : Visibility.Collapsed;
        _table.Visibility = fx ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = fx || MixSession.Shared.Catalog.Items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        _addBtn.Visibility = fx ? Visibility.Collapsed : Visibility.Visible;
        _category.Visibility = fx ? Visibility.Collapsed : Visibility.Visible;
        _search.Visibility = fx ? Visibility.Collapsed : Visibility.Visible;
        UpdateTabVisuals();
    }

    private void UpdateTabVisuals()
    {
        bool fx = ShowingEffects;
        _libTab.Background = Theme.Brush(fx ? Theme.PanelRaised : Theme.AccentDeep);
        _fxTab.Background = Theme.Brush(fx ? Theme.AccentDeep : Theme.PanelRaised);
        _libTab.Foreground = Theme.Brush(Theme.Text);
        _fxTab.Foreground = Theme.Brush(Theme.Text);
    }

    public void ToggleColumn(string key)
    {
        if (!Columns.LibraryKeys.Contains(key)) return;
        int idx = _visibleCols.FindIndex(c => c.Key == key);
        if (idx >= 0) { if (_visibleCols.Count > 1) _visibleCols.RemoveAt(idx); }
        else { _visibleCols.Add((key, Columns.Def(key)?.Width ?? 80)); }
        Columns.SaveLayout("Catalog", Columns.LibraryKeys, _visibleCols);
        RebuildColumns();
    }

    public bool IsColumnVisible(string key) => _visibleCols.Any(c => c.Key == key);

    private void RebuildColumns()
    {
        var gv = new GridView { AllowsColumnReorder = true };
        var headerMenu = new ContextMenu();
        foreach (string k in Columns.LibraryKeys)
        {
            var d = Columns.Def(k);
            if (d is null) continue;
            var mi = new MenuItem { Header = d.Value.Title, IsCheckable = true, IsChecked = IsColumnVisible(k) };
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
            var factory = new FrameworkElementFactory(typeof(TextBlock));
            factory.SetBinding(TextBlock.TextProperty, new Binding(key));
            factory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            factory.SetValue(TextBlock.FontSizeProperty, key == "KeyCode" ? 13.0 : 11.5);
            if (def.Value.Numeric)
            {
                factory.SetValue(TextBlock.FontFamilyProperty, new FontFamily("Consolas"));
                factory.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            }
            if (key == "KeyCode") factory.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(LibraryRowVm.KeyCodeBrush)));
            else if (key == "Bpm") factory.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(LibraryRowVm.BpmBrush)));
            if (key is "Key" or "KeyCode") factory.SetBinding(TextBlock.FontWeightProperty, new Binding(nameof(LibraryRowVm.KeyWeight)));
            col.CellTemplate = new DataTemplate { VisualTree = factory };
            gv.Columns.Add(col);
        }
        _table.View = gv;
    }

    public void Reload()
    {
        _suppressFilter = true;
        try
        {
            string? prev = _category.SelectedItem as string;
            _category.Items.Clear();
            _category.Items.Add("(Entire Library)");
            foreach (string c in MixSession.Shared.Catalog.Categories) _category.Items.Add(c);
            if (prev is not null && _category.Items.Contains(prev)) _category.SelectedItem = prev;
            else _category.SelectedIndex = 0;
        }
        finally { _suppressFilter = false; }
        Filter();
    }

    public void ShowSimilar(LibraryItem reference)
    {
        ShowTab(0);
        _suppressFilter = true;
        try
        {
            RemoveSimilarCategoryItem();
            _similarTo = reference;
            string name = string.IsNullOrEmpty(reference.Title) ? Path.GetFileName(reference.Path) : reference.Title;
            _category.Items.Add($"Similar to «{name}»");
            _category.SelectedIndex = _category.Items.Count - 1;
        }
        finally { _suppressFilter = false; }
        Filter();
    }

    private void RemoveSimilarCategoryItem()
    {
        if (_category.Items.Count > 0 && (_category.Items[^1] as string)?.StartsWith("Similar to ") == true)
            _category.Items.RemoveAt(_category.Items.Count - 1);
    }

    private void UpdateReference()
    {
        var s = MixSession.Shared;
        _reference = s.SelectedTrack is int sel && sel >= 0 && sel < s.Doc.Tracks.Count
            ? s.LibraryItemFor(s.Doc.Tracks[sel])
            : null;
        Filter();
    }

    private void UpdateProgress()
    {
        var L = Library8.Shared;
        _progressTxt.Visibility = L.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        _stopBtn.Visibility = L.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        _progressTxt.Text = L.IsBusy ? $"Analyzing {L.Done + 1} of {L.Total}..." : "";
    }

    private void Filter()
    {
        string q = _search.Text.Trim();
        if (_similarTo is not null && _category.SelectedIndex != _category.Items.Count - 1)
        {
            _similarTo = null;
            _suppressFilter = true;
            RemoveSimilarCategoryItem();
            _suppressFilter = false;
        }
        string? cat = _category.SelectedIndex > 0 && _similarTo is null ? _category.SelectedItem as string : null;
        var all = MixSession.Shared.Catalog.Items;

        var filtered = all.Where(it =>
            (cat is null || it.Categories.Contains(cat)) &&
            (string.IsNullOrEmpty(q) ||
             it.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             it.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             it.Album.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             it.Genre.Contains(q, StringComparison.OrdinalIgnoreCase) ||
             it.Path.Contains(q, StringComparison.OrdinalIgnoreCase)));

        if (_similarTo is { } refItem)
        {
            _rows = filtered
                .Where(it => !string.Equals(it.Path, refItem.Path, StringComparison.OrdinalIgnoreCase) && Similarity.BpmScore(it.Bpm, refItem.Bpm) >= 0.25)
                .Select(it => (Item: it, Score: Similarity.Score(it, refItem)))
                .Where(x => x.Score >= 0.45)
                .OrderByDescending(x => x.Score)
                .Select(x => x.Item)
                .ToList();
        }
        else
        {
            _rows = filtered.ToList();
        }

        var textBr = Theme.Brush(Theme.Text);
        var accBr = Theme.Brush(Theme.Accent);
        var compatBg = Theme.Brush(Theme.WithAlpha(Theme.Accent, 0.16));

        _table.ItemsSource = _rows.Select(it =>
        {
            bool hasRef = _reference is not null && !string.Equals(_reference.Path, it.Path, StringComparison.OrdinalIgnoreCase);
            bool keyOk = hasRef && Similarity.KeyCompatible(it, _reference!);
            bool bpmOk = hasRef && Similarity.BpmCompatible(it, _reference!);
            return new LibraryRowVm
            {
                Item = it,
                RowBackground = keyOk && bpmOk ? compatBg : Brushes.Transparent,
                KeyCodeBrush = Theme.Brush(Theme.KeyColor(it.KeyCodeNumber)),
                BpmBrush = bpmOk ? accBr : textBr,
                KeyWeight = keyOk ? FontWeights.Bold : FontWeights.Normal,
            };
        }).ToList();

        var itemStyle = new Style(typeof(ListViewItem));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, new Binding(nameof(LibraryRowVm.RowBackground))));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, textBr));
        _table.ItemContainerStyle = itemStyle;

        _empty.Visibility = ShowingEffects || all.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTableMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var diff = e.GetPosition(_table) - _dragStart;
        if (Math.Abs(diff.X) < 6 && Math.Abs(diff.Y) < 6) return;
        var paths = SelectedItems.Select(x => x.Path).ToArray();
        if (paths.Length == 0) return;
        DragDrop.DoDragDrop(_table, new DataObject(LibraryItemDragFormat, paths), DragDropEffects.Copy);
    }

    private void OnEffectsMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var diff = e.GetPosition(_effectsList) - _dragStart;
        if (Math.Abs(diff.X) < 6 && Math.Abs(diff.Y) < 6) return;
        if (_effectsList.SelectedItem is string name)
            DragDrop.DoDragDrop(_effectsList, new DataObject(TimelineView.EffectDragFormat, name), DragDropEffects.Copy);
    }

    private void OnTableDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTableDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            Library8.Shared.Add(files);
            e.Handled = true;
        }
    }
}
