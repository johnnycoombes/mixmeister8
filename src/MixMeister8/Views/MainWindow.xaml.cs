using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using MixMeister8.Audio;
using MixMeister8.Controls;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Menus;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Views;

public partial class MainWindow : Window
{
    private readonly LibraryPane _library = new();
    private readonly PlaylistPane _playlist = new();
    private readonly TimelinePane _timelinePane = new();
    private readonly BottomPane _bottom = new();
    private readonly DispatcherTimer _autosaveTimer;
    private readonly string? _initialMmp;

    private MenuItem? _recentMenu;
    private MenuItem? _transitionsMenu;
    private MenuItem? _skinMenu;
    private MenuItem? _recordMenuItem;
    private MenuItem? _colorWaveMenuItem;
    private MenuItem? _snapMenuItem;
    private readonly Dictionary<string, MenuItem> _actionItems = new();

    private static readonly Dictionary<string, int> SnapCodes = new()
    {
        ["snapTo8Measures:"] = 7, ["snapTo4Measures:"] = 6, ["snapTo2Measures:"] = 5, ["snapTo1Measure:"] = 4,
        ["snapToHalfNote:"] = 3, ["snapToQuarterNote:"] = 1, ["snapToEighthNote:"] = 2, ["snapToSixteenthNote:"] = 8,
    };

    private static readonly Dictionary<int, double> SnapBeats = new()
    {
        [7] = 32, [6] = 16, [5] = 8, [4] = 4, [3] = 2, [1] = 1, [2] = 0.5, [8] = 0.25,
    };

    public MainWindow(string? initialMmp = null)
    {
        _initialMmp = initialMmp;
        InitializeComponent();

        if (AppSettings.Current.WindowWidth >= 1000) Width = AppSettings.Current.WindowWidth;
        if (AppSettings.Current.WindowHeight >= 640) Height = AppSettings.Current.WindowHeight;

        LibraryHost.Content = _library;
        PlaylistHost.Content = _playlist;
        TimelineHost.Content = _timelinePane;
        BottomHost.Content = _bottom;

        BuildMainMenu();
        WireCallbacks();

        Player.Shared.StartUiTimer(Dispatcher);
        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(UpdateTitle);
        MixSession.Shared.LayoutChanged += () => Dispatcher.BeginInvoke(() =>
        {
            if (Player.Shared.IsPlaying) Player.Shared.Play(Player.Shared.Position);
        });
        MixSession.Shared.EffectsChanged += () => Player.Shared.EffectsChanged();
        Player.Shared.StateChanged += () => Dispatcher.BeginInvoke(UpdateDynamicMenus);

        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _autosaveTimer.Tick += (_, _) => MixSession.Shared.Autosave();

        Loaded += OnWindowLoaded;
        Closing += OnWindowClosing;
        PreviewKeyDown += OnWindowKeyDown;
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var s = MixSession.Shared;
        s.LoadLibraryAsync();
        Library8.Shared.Start();
        s.NewPlaylist();

        bool recovered = false;
        if (File.Exists(MixSession.RecoveryPath))
        {
            string src = AppSettings.Current.RecoverySource ?? "";
            string name = string.IsNullOrEmpty(src) ? "untitled" : Path.GetFileName(src);
            var res = MessageBox.Show(this,
                $"MixMeister 8 quit without saving changes.\nThere is a recovery copy of \"{name}\". Recover it?",
                "Recover Playlist", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res == MessageBoxResult.Yes)
            {
                try { s.OpenRecovery(); recovered = true; }
                catch { s.ClearRecovery(); }
            }
            else s.ClearRecovery();
        }

        if (!string.IsNullOrEmpty(_initialMmp) && File.Exists(_initialMmp))
        {
            OpenFile(_initialMmp);
        }
        else if (!recovered && RecentFiles.List.FirstOrDefault() is { } last && File.Exists(last))
        {
            try { s.Open(last); } catch { }
        }

        _autosaveTimer.Start();
        UpdateTitle();
        UpdateDynamicMenus();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard()) { e.Cancel = true; return; }
        _autosaveTimer.Stop();
        Player.Shared.Dispose();
        MixSession.Shared.ClearRecovery();
        if (WindowState == WindowState.Normal)
        {
            AppSettings.Current.WindowWidth = Width;
            AppSettings.Current.WindowHeight = Height;
            AppSettings.Current.Save();
        }
    }

    private void UpdateTitle()
    {
        var s = MixSession.Shared;
        Title = $"MixMeister 8 - {s.Title}{(s.Dirty ? " *" : "")}";
        UpdateDynamicMenus();
    }

    private void WireCallbacks()
    {
        EffectsActions.OnShowEffectsRack = () => _bottom.ShowTab(1);
        _bottom.Slicer.OnSaveAsTweak = idx => Dialogs.ShowTweaks(this, idx, null);

        _library.OnAddFiles = () => Dialogs.ShowAddFiles(this);
        _library.OnAddSelectedToPlaylist = AddSelectedLibraryToPlaylist;
        _library.OnTweaks = item => Dialogs.ShowTweaks(this, null, item);

        _playlist.OnPlayPause = PlayPause;
        _playlist.OnStop = () => Player.Shared.Stop();
        _playlist.OnPreviousTrack = PreviousTrack;
        _playlist.OnNextTrack = NextTrack;
        _playlist.OnMixNow = MixNow;
        _playlist.OnExport = () => Dialogs.ShowExportFile(this);
        _playlist.OnBurnCd = () => Dialogs.ShowBurnCd(this);
        _playlist.OnTransitionChanged = SetTransition;
        _playlist.OnPlayFromRow = PlayFromRow;
        _playlist.OnDropLibraryPaths = AddPathsToPlaylist;
        _playlist.OnDeleteSelected = DeleteSelectedTrack;
        _playlist.OnFindSimilar = FindSimilarFromPlaylist;
        _playlist.OnTweaks = () => ShowTweaks();
        _playlist.OnQuickSaveTweak = QuickSaveTweak;

        _timelinePane.OnSnapToggled = ToggleSnapToBeat;
        _timelinePane.OnMasterTempoSet = SetMasterTempo;

        var tl = _timelinePane.Timeline;
        tl.SnapFunc = SnapTime;
        tl.OnEffectDropped = (name, track, range) => EffectsActions.Add(name, track, range);
        tl.OnInlineLaneEditRequest = curBpm =>
        {
            string? val = Dialogs.PromptText(this, "Edit Tempo Marker", "BPM (20 - 300):", curBpm.ToString("F2", CultureInfo.InvariantCulture));
            if (val is not null && double.TryParse(val.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is >= 20 and <= 300)
                SetLaneMarkerValue(v);
        };
        tl.OnLaneContextMenu = ShowLaneContextMenu;
        tl.OnTrackContextMenu = ShowTrackContextMenu;
    }

    // ---------- Menus ----------

    private void BuildMainMenu()
    {
        MainMenu.Items.Clear();
        _actionItems.Clear();
        foreach (var top in MenuSpecs.Main.Entries)
        {
            var mi = BuildMenuItem(top);
            MainMenu.Items.Add(mi);
        }
        UpdateDynamicMenus();
    }

    private MenuItem BuildMenuItem(MenuEntry entry)
    {
        var mi = new MenuItem
        {
            Header = entry.Title,
            InputGestureText = entry.Shortcut,
            Tag = entry.Action,
        };
        if (entry.Submenu is not null)
        {
            if (entry.Submenu.Title == "Open Recent Playlist") _recentMenu = mi;
            else if (entry.Submenu.Title == "Transitions") _transitionsMenu = mi;
            else if (entry.Submenu.Title == "Skin") _skinMenu = mi;

            foreach (var sub in entry.Submenu.Entries)
            {
                if (sub.IsSeparator) mi.Items.Add(new Separator());
                else mi.Items.Add(BuildMenuItem(sub));
            }
            mi.SubmenuOpened += (_, _) => UpdateDynamicMenus();
        }
        else if (entry.Action is not null)
        {
            string act = entry.Action;
            mi.Click += (_, _) => DispatchAction(act);
            _actionItems[act] = mi;
            if (act == "recordMix:") _recordMenuItem = mi;
            else if (act == "toggleColorWaveforms:") _colorWaveMenuItem = mi;
            else if (act == "snapToBeat:") _snapMenuItem = mi;
        }
        return mi;
    }

    private void UpdateDynamicMenus()
    {
        var s = MixSession.Shared;
        if (_recentMenu is not null)
        {
            _recentMenu.Items.Clear();
            foreach (string p in RecentFiles.List)
            {
                var item = new MenuItem { Header = Path.GetFileName(p), ToolTip = p };
                string cp = p;
                item.Click += (_, _) => { if (ConfirmDiscard()) OpenFile(cp); };
                _recentMenu.Items.Add(item);
            }
            if (RecentFiles.List.Count > 0) _recentMenu.Items.Add(new Separator());
            var clr = new MenuItem { Header = "Clear Menu", IsEnabled = RecentFiles.List.Count > 0 };
            clr.Click += (_, _) => { RecentFiles.Clear(); UpdateDynamicMenus(); };
            _recentMenu.Items.Add(clr);
        }

        if (_transitionsMenu is not null)
        {
            _transitionsMenu.Items.Clear();
            string? cur = s.SelectedTrack is int si && si < s.Doc.Tracks.Count ? s.Doc.Tracks[si].TransitionOut : null;
            foreach (string name in Transitions.Names)
            {
                var item = new MenuItem { Header = name, IsChecked = name == cur, IsEnabled = s.SelectedTrack.HasValue };
                string cn = name;
                item.Click += (_, _) => { if (s.SelectedTrack is int idx) SetTransition(idx, cn); };
                _transitionsMenu.Items.Add(item);
            }
        }

        if (_skinMenu is not null)
        {
            _skinMenu.Items.Clear();
            foreach (var sk in Skin.All)
            {
                var item = new MenuItem { Header = sk.Name, IsChecked = sk.Name == Theme.Current.Name };
                var csk = sk;
                item.Click += (_, _) => { Theme.SetSkin(csk); UpdateDynamicMenus(); };
                _skinMenu.Items.Add(item);
            }
        }

        if (_recordMenuItem is not null) _recordMenuItem.Header = Player.Shared.IsRecording ? "Stop Recording" : "Record Mix...";
        if (_colorWaveMenuItem is not null) _colorWaveMenuItem.IsChecked = AppSettings.Current.ColorWaveforms;
        if (_snapMenuItem is not null) _snapMenuItem.IsChecked = AppSettings.Current.SnapToBeat;

        void Check(string act, bool on) { if (_actionItems.TryGetValue(act, out var m)) m.IsChecked = on; }
        void Enable(string act, bool on) { if (_actionItems.TryGetValue(act, out var m)) m.IsEnabled = on; }

        Check("view2Strips:", s.Strips == 2);
        Check("view4Strips:", s.Strips == 4);
        Check("view6Strips:", s.Strips == 6);
        Check("view8Strips:", s.Strips == 8);
        Check("timelineRulerTime:", !_timelinePane.Timeline.RulerMeasures);
        Check("timelineRulerMeasuresAndBeats:", _timelinePane.Timeline.RulerMeasures);
        Check("viewLibrary:", !_library.ShowingEffects);
        Check("viewEffects:", _library.ShowingEffects);
        Check("viewSongSlicer:", _bottom.ActiveTab == 0);
        Check("viewEffectsRack:", _bottom.ActiveTab == 1);

        foreach (var (act, code) in SnapCodes) Check(act, AppSettings.Current.SnapPositionType == code);
        foreach (string k in Columns.LibraryKeys)
        {
            if (Columns.Def(k) is { } def) Check(def.ToggleAction, _library.IsColumnVisible(k));
        }

        bool hasTracks = s.Doc.Tracks.Count > 0;
        bool hasSel = s.SelectedTrack.HasValue;
        Enable("undo:", s.Undo.CanUndo);
        Enable("redo:", s.Undo.CanRedo);
        Enable("delete:", hasSel);
        Enable("savePlayList:", hasTracks || s.FilePath is not null);
        Enable("savePlayListAs:", hasTracks || s.FilePath is not null);
        Enable("exportPlaylistToFile:", hasTracks);
        Enable("burnCD:", hasTracks);
        Enable("playPause:", hasTracks);
        Enable("stop:", Player.Shared.IsPlaying || Player.Shared.Position > 0);
        Enable("jogForward:", hasTracks);
        Enable("jogBackward:", hasTracks);
        Enable("previousTrack:", hasTracks);
        Enable("nextTrack:", hasTracks);
        Enable("mixNow:", hasTracks);
        Enable("orderForFlow:", s.Doc.Tracks.Count > 2);
        Enable("tweaks:", hasSel || _library.SelectedItems.Count > 0);
        Enable("quickSaveTweak:", hasSel);
        Enable("addEffectsParameterMarker:", s.TrackedParam is not null && s.TrackedParam.Value.Track == s.SelectedTrack);
    }

    private void DispatchAction(string action)
    {
        var s = MixSession.Shared;
        if (Columns.ByToggle(action) is { } colDef)
        {
            _library.ToggleColumn(colDef.Key);
            UpdateDynamicMenus();
            return;
        }
        if (SnapCodes.TryGetValue(action, out int snapCode))
        {
            AppSettings.Current.SnapPositionType = snapCode;
            AppSettings.Current.Save();
            UpdateDynamicMenus();
            return;
        }

        switch (action)
        {
            case "addFilesToLibrary:": Dialogs.ShowAddFiles(this); break;
            case "newPlayList:": if (ConfirmDiscard()) { Player.Shared.Stop(); s.NewPlaylist(); UpdateTitle(); } break;
            case "openPlayList:": OpenPlaylistDialog(); break;
            case "appendPlayList:": AppendPlaylistDialog(); break;
            case "savePlayList:": SavePlaylist(saveAs: false); break;
            case "savePlayListAs:": SavePlaylist(saveAs: true); break;
            case "exportPlaylistToFile:": Dialogs.ShowExportFile(this); break;
            case "burnCD:": Dialogs.ShowBurnCd(this); break;
            case "exit:": Close(); break;

            case "undo:": s.PerformUndo(); break;
            case "redo:": s.PerformRedo(); break;
            case "delete:": DeleteSelectedTrack(); break;

            case "viewLibrary:": _library.ShowTab(0); UpdateDynamicMenus(); break;
            case "viewEffects:": _library.ShowTab(1); UpdateDynamicMenus(); break;
            case "viewSongSlicer:": _bottom.ShowTab(0); UpdateDynamicMenus(); break;
            case "viewEffectsRack:": _bottom.ShowTab(1); UpdateDynamicMenus(); break;
            case "zoomIn:": _timelinePane.ZoomBy(1.5); break;
            case "zoomOut:": _timelinePane.ZoomBy(1.0 / 1.5); break;
            case "timelineRulerTime:": _timelinePane.Timeline.RulerMeasures = false; UpdateDynamicMenus(); break;
            case "timelineRulerMeasuresAndBeats:": _timelinePane.Timeline.RulerMeasures = true; UpdateDynamicMenus(); break;
            case "view2Strips:": s.Strips = 2; UpdateDynamicMenus(); break;
            case "view4Strips:": s.Strips = 4; UpdateDynamicMenus(); break;
            case "view6Strips:": s.Strips = 6; UpdateDynamicMenus(); break;
            case "view8Strips:": s.Strips = 8; UpdateDynamicMenus(); break;
            case "toggleColorWaveforms:":
                AppSettings.Current.ColorWaveforms = !AppSettings.Current.ColorWaveforms;
                AppSettings.Current.Save();
                s.NotifyViewOptionsChanged();
                UpdateDynamicMenus();
                break;

            case "findSimilarItems:": if (_library.FirstSelectedItem is { } li) _library.ShowSimilar(li); break;
            case "findSimilarTracks:": FindSimilarFromPlaylist(); break;
            case "orderForFlow:": OrderForHarmonicFlow(); break;

            case "playPause:": PlayPause(); break;
            case "stop:": Player.Shared.Stop(); break;
            case "jogForward:": Player.Shared.Seek(Player.Shared.Position + 5); break;
            case "jogBackward:": Player.Shared.Seek(Math.Max(0, Player.Shared.Position - 5)); break;
            case "previousTrack:": PreviousTrack(); break;
            case "nextTrack:": NextTrack(); break;
            case "mixNow:": MixNow(); break;
            case "recordMix:": ToggleRecordMix(); break;

            case "snapToBeat:": ToggleSnapToBeat(); break;
            case "addVolumeMarker:": AddMarkerAtCursor(MarkerKind.Volume, 0, "Add Volume Marker"); break;
            case "addTrebleMarker:": AddMarkerAtCursor(MarkerKind.Treble, 0, "Add Treble Marker"); break;
            case "addMidrangeMarker:": AddMarkerAtCursor(MarkerKind.Mid, 0, "Add Midrange Marker"); break;
            case "addBassMarker:": AddMarkerAtCursor(MarkerKind.Bass, 0, "Add Bass Marker"); break;
            case "addLabelMarker:": AddLabelAtCursor(); break;
            case "addEffectsParameterMarker:": AddEffectsParamMarkerAtCursor(); break;
            case "addLoopStartMarker:": AddMarkerAtCursor(MarkerKind.LoopStart, 0, "Add Loop Start Marker"); break;
            case "addLoopEndMarker:": AddMarkerAtCursor(MarkerKind.LoopEnd, 0, "Add Loop End Marker"); break;
            case "splitSegmentAtCursor:": SplitSegmentAtCursor(); break;
            case "reverse:": ReverseSelectedSegment(); break;

            case "tweaks:": ShowTweaks(); break;
            case "quickSaveTweak:": QuickSaveTweak(); break;
            case "doAudioSetupDialog:": Dialogs.ShowAudioOutputConfig(this); break;

            case "help:":
                MessageBox.Show(this,
                    $"MixMeister 8 for Windows x64 — Engine {EngineApi.Version}\n\n" +
                    "Native Windows x64 continuation of MixMeister Fusion 7.8 with lossless .mmp playlist read/write, " +
                    "15 native DSP effects, WASAPI playback, EBU R128 loudness normalization, Song Slicer, and Tweaks.",
                    "About MixMeister 8", MessageBoxButton.OK, MessageBoxImage.Information);
                break;
        }
    }

    // ---------- Keyboard Shortcuts ----------

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.N: DispatchAction("newPlayList:"); e.Handled = true; break;
                case Key.O: DispatchAction("openPlayList:"); e.Handled = true; break;
                case Key.S: DispatchAction("savePlayList:"); e.Handled = true; break;
                case Key.Z: DispatchAction("undo:"); e.Handled = true; break;
                case Key.Y: DispatchAction("redo:"); e.Handled = true; break;
                case Key.W: DispatchAction("tweaks:"); e.Handled = true; break;
                case Key.Q: AddSelectedLibraryToPlaylist(); e.Handled = true; break;
                case Key.F: FindSimilarFromPlaylist(); e.Handled = true; break;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            switch (e.Key)
            {
                case Key.S: DispatchAction("savePlayListAs:"); e.Handled = true; break;
                case Key.B: ToggleSnapToBeat(); e.Handled = true; break;
                case Key.W: QuickSaveTweak(); e.Handled = true; break;
            }
        }
        else if (mods == (ModifierKeys.Control | ModifierKeys.Alt) && e.Key == Key.R)
        {
            ToggleRecordMix(); e.Handled = true;
        }
        else if (mods == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.Space: PlayPause(); e.Handled = true; break;
                case Key.F6: MixNow(); e.Handled = true; break;
                case Key.F1: DispatchAction("help:"); e.Handled = true; break;
                case Key.OemPlus: case Key.Add: _timelinePane.ZoomBy(1.5); e.Handled = true; break;
                case Key.OemMinus: case Key.Subtract: _timelinePane.ZoomBy(1.0 / 1.5); e.Handled = true; break;
                case Key.V: DispatchAction("addVolumeMarker:"); e.Handled = true; break;
                case Key.T: DispatchAction("addTrebleMarker:"); e.Handled = true; break;
                case Key.M: DispatchAction("addMidrangeMarker:"); e.Handled = true; break;
                case Key.B: DispatchAction("addBassMarker:"); e.Handled = true; break;
                case Key.L: DispatchAction("addLabelMarker:"); e.Handled = true; break;
                case Key.E: DispatchAction("addEffectsParameterMarker:"); e.Handled = true; break;
                case Key.D9: DispatchAction("addLoopStartMarker:"); e.Handled = true; break;
                case Key.D0: DispatchAction("addLoopEndMarker:"); e.Handled = true; break;
                case Key.S: DispatchAction("splitSegmentAtCursor:"); e.Handled = true; break;
                case Key.Delete: DeleteSelectedTrack(); e.Handled = true; break;
            }
        }
    }

    // ---------- File Operations ----------

    private bool ConfirmDiscard()
    {
        var s = MixSession.Shared;
        if (!s.Dirty) return true;
        var r = MessageBox.Show(this,
            $"Would you like to save your changes to \"{s.Title}\"?",
            "MixMeister 8", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (r == MessageBoxResult.Yes) { SavePlaylist(false); return !s.Dirty; }
        return r == MessageBoxResult.No;
    }

    private void OpenPlaylistDialog()
    {
        if (!ConfirmDiscard()) return;
        var dlg = new OpenFileDialog { Title = "Open MixMeister Playlist", Filter = "MixMeister Playlists (*.mmp)|*.mmp|All Files|*.*" };
        if (dlg.ShowDialog(this) == true) OpenFile(dlg.FileName);
    }

    public void OpenFile(string path)
    {
        try
        {
            Player.Shared.Stop();
            MixSession.Shared.Open(path);
            UpdateTitle();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, $"Cannot open \"{Path.GetFileName(path)}\"", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void AppendPlaylistDialog()
    {
        var dlg = new OpenFileDialog { Title = "Append MixMeister Playlist", Filter = "MixMeister Playlists (*.mmp)|*.mmp|All Files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            using var other = new EngineDocument(dlg.FileName);
            var od = other.Read();
            MixSession.Shared.Mutate("Append Playlist", d =>
            {
                foreach (var t in od.Tracks) { var copy = t.Clone(); copy.Src = null; d.Tracks.Add(copy); }
                DefaultMix.LinkTransitions(d);
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Cannot append playlist", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void SavePlaylist(bool saveAs)
    {
        var s = MixSession.Shared;
        string? target = saveAs ? null : s.FilePath;
        if (string.IsNullOrEmpty(target))
        {
            var dlg = new SaveFileDialog
            {
                Title = "Save Playlist",
                FileName = s.Title.EndsWith(".mmp", StringComparison.OrdinalIgnoreCase) ? s.Title : s.Title + ".mmp",
                DefaultExt = ".mmp",
                Filter = "MixMeister Playlists (*.mmp)|*.mmp|All Files|*.*",
            };
            if (dlg.ShowDialog(this) != true) return;
            target = dlg.FileName;
        }
        try { s.Save(target); UpdateTitle(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Cannot save playlist", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ---------- Playlist & Library Actions ----------

    private void AddSelectedLibraryToPlaylist()
    {
        var items = _library.SelectedItems.ToList();
        if (items.Count == 0) return;
        Task.Run(() =>
        {
            var baseTracks = items.Select(DefaultMix.TrackFor).ToList();
            Dispatcher.BeginInvoke(() =>
            {
                var tracks = TweakStore.WithDefaults(baseTracks, items);
                MixSession.Shared.Mutate("Add to End of Playlist", d =>
                {
                    d.Tracks.AddRange(tracks);
                    DefaultMix.LinkTransitions(d);
                });
            });
        });
    }

    private void AddPathsToPlaylist(string[] paths)
    {
        var items = paths.Select(p =>
            MixSession.Shared.Catalog.Items.FirstOrDefault(x => string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase))
            ?? new LibraryItem { Path = p, FileId = Library8.ComputeFileId(p), Title = Path.GetFileNameWithoutExtension(p) }
        ).ToList();
        if (items.Count == 0) return;
        Task.Run(() =>
        {
            var baseTracks = items.Select(DefaultMix.TrackFor).ToList();
            Dispatcher.BeginInvoke(() =>
            {
                var tracks = TweakStore.WithDefaults(baseTracks, items);
                MixSession.Shared.Mutate("Add Tracks to Playlist", d =>
                {
                    d.Tracks.AddRange(tracks);
                    DefaultMix.LinkTransitions(d);
                });
            });
        });
    }

    private void DeleteSelectedTrack()
    {
        var s = MixSession.Shared;
        if (s.SelectedTrack is not int i || i < 0 || i >= s.Doc.Tracks.Count) return;
        s.Mutate("Delete", d =>
        {
            d.Tracks.RemoveAt(i);
            DefaultMix.LinkTransitions(d);
        });
        s.SelectedTrack = null;
    }

    private void SetTransition(int row, string name)
    {
        MixSession.Shared.Mutate("Transition", d =>
        {
            if (row < 0 || row >= d.Tracks.Count - 1) return;
            d.Tracks[row].TransitionOut = name;
            d.Tracks[row + 1].TransitionIn = name;
        });
    }

    private void FindSimilarFromPlaylist()
    {
        var s = MixSession.Shared;
        if (s.SelectedTrack is int i && i < s.Doc.Tracks.Count && s.LibraryItemFor(s.Doc.Tracks[i]) is { } lib)
            _library.ShowSimilar(lib);
        else if (_library.FirstSelectedItem is { } l2)
            _library.ShowSimilar(l2);
    }

    private void OrderForHarmonicFlow()
    {
        var s = MixSession.Shared;
        var items = s.Doc.Tracks.Select(s.LibraryItemFor).ToList();
        var order = Similarity.FlowOrder(items);
        double before = Similarity.TotalFlow(items);
        double after = Similarity.TotalFlow(order.Select(i => items[i]).ToList());
        Log.Write($"flow order: compatibility {before:F2} -> {after:F2}");
        if (after <= before + 1e-9) return;
        s.Mutate("Order Playlist for Harmonic Flow", d =>
        {
            d.Tracks = order.Select(i => d.Tracks[i]).ToList();
            DefaultMix.LinkTransitions(d);
        });
    }

    // ---------- Playback ----------

    private void PlayPause() => Player.Shared.Toggle(_timelinePane.Timeline.Playhead);

    private void PlayFromRow(int row)
    {
        var it = MixSession.Shared.Layout.Items.FirstOrDefault(x => x.Index == row);
        if (it is null) return;
        MixSession.Shared.SelectedTrack = row;
        Player.Shared.Play(it.MixStart);
    }

    private List<double> TrackStarts()
        => MixSession.Shared.Layout.Items.Where(x => !x.Overlay).Select(x => x.MixStart).OrderBy(x => x).ToList();

    private void PreviousTrack()
    {
        double p = Player.Shared.Position;
        double prev = TrackStarts().LastOrDefault(t => t < p - 1.5, 0.0);
        Player.Shared.Seek(prev);
    }

    private void NextTrack()
    {
        double p = Player.Shared.Position;
        var starts = TrackStarts();
        int idx = starts.FindIndex(t => t > p + 0.05);
        if (idx >= 0) Player.Shared.Seek(starts[idx]);
    }

    private void MixNow()
    {
        double p = Player.Shared.Position;
        var s = MixSession.Shared;
        var cur = s.Layout.Items.LastOrDefault(x => !x.Overlay && x.MixStart <= p);
        if (cur is null || cur.Index >= s.Doc.Tracks.Count) return;
        var outro = s.Doc.Tracks[cur.Index].MarkersOf(MarkerKind.OutroAnchor).FirstOrDefault();
        if (outro is null) return;
        double t = cur.ToMix(outro.PosUs * 1e-6);
        if (t > p) Player.Shared.Seek(t);
    }

    private void ToggleRecordMix()
    {
        var p = Player.Shared;
        if (p.IsRecording)
        {
            string? path = p.RecordPath;
            p.StopRecording();
            if (!string.IsNullOrEmpty(path)) Dialogs.RevealInExplorer(path);
            return;
        }
        var dlg = new SaveFileDialog
        {
            Title = "Record Live Mix",
            FileName = $"Session {DateTime.Now:yyyy-MM-dd HH-mm}.wav",
            DefaultExt = ".wav",
            Filter = "WAV Audio (24-bit)|*.wav",
        };
        if (dlg.ShowDialog(this) == true) p.StartRecording(dlg.FileName);
    }

    // ---------- Timeline Markers, Segments, Snap, Tempo ----------

    private void ToggleSnapToBeat()
    {
        AppSettings.Current.SnapToBeat = !AppSettings.Current.SnapToBeat;
        AppSettings.Current.Save();
        _timelinePane.SetSnapChecked(AppSettings.Current.SnapToBeat);
        UpdateDynamicMenus();
    }

    private double SnapTime(double t)
    {
        var L = MixSession.Shared.Layout;
        if (!AppSettings.Current.SnapToBeat || L.MasterBpm <= 0) return t;
        double beats = SnapBeats.GetValueOrDefault(AppSettings.Current.SnapPositionType, 1.0);
        double step = beats * 60.0 / L.MasterBpm;
        return L.BarOrigin + Math.Round((t - L.BarOrigin) / step) * step;
    }

    private (int TrackIndex, MixLayout.Item Item, double SrcSec)? CursorOnSelectedTrack()
    {
        var s = MixSession.Shared;
        if (s.SelectedTrack is not int ti || ti < 0 || ti >= s.Doc.Tracks.Count) return null;
        var item = s.Layout.Items.FirstOrDefault(x => x.Index == ti);
        if (item is null || item.Segments.Count == 0) return null;
        double t = SnapTime(_timelinePane.Timeline.Playhead);
        var seg = item.Segments.FirstOrDefault(sg => t >= sg.MixStart && t <= sg.MixEnd) ?? item.Segments[0];
        return (ti, item, seg.Source(item, t));
    }

    private void AddMarkerAtCursor(uint kind, double value, string actionName)
    {
        if (CursorOnSelectedTrack() is not { } ctx) return;
        long posUs = (long)Math.Round(ctx.SrcSec * 1e6);
        MixSession.Shared.MutateLight(actionName, d =>
        {
            d.Tracks[ctx.TrackIndex].Layer.Add(PLLayerItem.FromMarker(new PLMarker { Type = kind, PosUs = posUs, Value = value }));
        });
    }

    private void AddLabelAtCursor()
    {
        if (CursorOnSelectedTrack() is not { } ctx) return;
        string? lbl = Dialogs.PromptText(this, "Add Label Marker", "Label text:", "Track");
        if (string.IsNullOrEmpty(lbl)) return;
        long posUs = (long)Math.Round(ctx.SrcSec * 1e6);
        MixSession.Shared.MutateLight("Add Label Marker", d =>
        {
            d.Tracks[ctx.TrackIndex].Layer.Add(PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.Label, PosUs = posUs, Label = lbl }));
        });
    }

    private void AddEffectsParamMarkerAtCursor()
    {
        var s = MixSession.Shared;
        if (s.TrackedParam is not { } tp || tp.Track >= s.Doc.Tracks.Count) return;
        var item = s.Layout.Items.FirstOrDefault(x => x.Index == tp.Track);
        var fx = s.Doc.Tracks[tp.Track].Effects.FirstOrDefault(e => e.Slot == tp.Slot);
        if (item is null || fx is null || item.Segments.Count == 0) return;
        double t = _timelinePane.Timeline.Playhead;
        var seg = item.Segments.FirstOrDefault(sg => t >= sg.MixStart && t < sg.MixEnd) ?? item.Segments[0];
        double src = seg.Source(item, t);
        int off = AirEffects.ParamNames(fx) is not null && !FxCatalog.Resolve(fx).Native ? AirEffects.Offset : 0;
        double v = tp.Param == 0xFFF ? ((fx.Flags & 1) == 0 ? 1.0 : 0.0) : (off + tp.Param < fx.Params.Count ? fx.Params[off + tp.Param] : 0.5);
        s.MutateLight("Add Effects Parameter Marker", d =>
        {
            d.Tracks[tp.Track].Layer.Add(PLLayerItem.FromMarker(new PLMarker
            {
                Type = MarkerKind.EffectParam, PosUs = (long)Math.Round(src * 1e6), Flag = (tp.Slot << 12) | (uint)tp.Param, Value = v,
            }));
        });
    }

    private void SplitSegmentAtCursor()
    {
        if (CursorOnSelectedTrack() is not { } ctx) return;
        long posUs = (long)Math.Round(ctx.SrcSec * 1e6);
        MixSession.Shared.Mutate("Split Segment", d =>
        {
            var layer = d.Tracks[ctx.TrackIndex].Layer;
            for (int i = 0; i < layer.Count; i++)
            {
                if (!layer[i].IsSegment) continue;
                var seg = layer[i].Segment!;
                if (posUs > seg.SrcStartUs + 50_000 && posUs < seg.SrcEndUs - 50_000)
                {
                    var second = seg.Clone();
                    second.Src = null;
                    second.SrcStartUs = posUs;
                    seg.SrcEndUs = posUs;
                    layer.Insert(i + 1, PLLayerItem.FromSegment(second));
                    break;
                }
            }
        });
    }

    private void ReverseSelectedSegment()
    {
        if (CursorOnSelectedTrack() is not { } ctx) return;
        long posUs = (long)Math.Round(ctx.SrcSec * 1e6);
        MixSession.Shared.Mutate("Reverse Segment", d =>
        {
            foreach (var li in d.Tracks[ctx.TrackIndex].Layer)
            {
                if (!li.IsSegment) continue;
                var seg = li.Segment!;
                if (posUs >= seg.SrcStartUs && posUs <= seg.SrcEndUs) { seg.Reversed = !seg.Reversed; break; }
            }
        });
    }

    private void SetMasterTempo(double v, double atMixSec)
    {
        var s = MixSession.Shared;
        var item = s.Layout.PrimaryAt(atMixSec);
        if (item is null || item.Index >= s.Doc.Tracks.Count) return;
        var tr = s.Doc.Tracks[item.Index];
        double src = item.ToSource(atMixSec);
        double old = item.TempoAt(atMixSec);
        s.Mutate("Change Master Tempo", d =>
        {
            var layer = d.Tracks[item.Index].Layer;
            var near = layer.FirstOrDefault(li => li.IsMarker && li.Marker!.Type == MarkerKind.Tempo && Math.Abs(li.Marker.PosUs * 1e-6 - src) < 0.5);
            if (near is not null) near.Marker!.Value = v;
            else
            {
                if (!tr.MarkersOf(MarkerKind.Tempo).Any() && src > 0.06)
                    layer.Add(PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.Tempo, PosUs = (long)Math.Round((src - 0.05) * 1e6), Value = Math.Round(old * 1000.0) / 1000.0 }));
                layer.Add(PLLayerItem.FromMarker(new PLMarker { Type = MarkerKind.Tempo, PosUs = (long)Math.Round(src * 1e6), Value = v }));
            }
        });
    }

    private (int Track, int LayerIdx, PLMarker Marker)? FindLaneMarker()
    {
        var click = _timelinePane.Timeline.LaneClick;
        if (click.Point is not { } p) return null;
        var s = MixSession.Shared;
        if (p.Track >= s.Doc.Tracks.Count) return null;
        var item = s.Layout.Items.FirstOrDefault(x => x.Index == p.Track);
        if (item is null) return null;
        var t = s.Doc.Tracks[p.Track];
        int bestIdx = -1;
        double bestDist = double.PositiveInfinity;
        for (int i = 0; i < t.Layer.Count; i++)
        {
            if (t.Layer[i].IsMarker && t.Layer[i].Marker!.Type == p.Type)
            {
                double dist = Math.Abs(item.ToMix(t.Layer[i].Marker!.PosUs * 1e-6) - p.Mix);
                if (dist < bestDist) { bestDist = dist; bestIdx = i; }
            }
        }
        return bestIdx >= 0 ? (p.Track, bestIdx, t.Layer[bestIdx].Marker!) : null;
    }

    private void SetLaneMarkerValue(double v)
    {
        if (FindLaneMarker() is not { } hit) return;
        MixSession.Shared.Mutate("Edit Tempo Marker", d => d.Tracks[hit.Track].Layer[hit.LayerIdx].Marker!.Value = v);
    }

    private void AddTempoMarkerAtLane(uint kind)
    {
        double t = _timelinePane.Timeline.LaneClick.Time;
        var item = MixSession.Shared.Layout.PrimaryAt(t);
        if (item is null || item.Index >= MixSession.Shared.Doc.Tracks.Count) return;
        double v = kind == MarkerKind.OriginalTempo ? item.Own : item.TempoAt(t);
        long posUs = (long)Math.Round(item.ToSource(t) * 1e6);
        MixSession.Shared.Mutate(kind == MarkerKind.Tempo ? "Add Tempo Marker" : "Add Original Tempo Marker", d =>
        {
            d.Tracks[item.Index].Layer.Add(PLLayerItem.FromMarker(new PLMarker { Type = kind, PosUs = posUs, Value = Math.Round(v * 1000.0) / 1000.0 }));
        });
    }

    private void ShowLaneContextMenu(double time, (int Track, uint Type, double Mix)? pt)
    {
        var cm = new ContextMenu();
        void Add(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        if (pt is null)
        {
            Add("Add Tempo Marker", () => AddTempoMarkerAtLane(MarkerKind.Tempo));
            Add("Add Original Tempo Marker", () => AddTempoMarkerAtLane(MarkerKind.OriginalTempo));
        }
        else
        {
            Add("Edit Tempo Marker...", () =>
            {
                if (FindLaneMarker() is { } hit)
                {
                    string? raw = Dialogs.PromptText(this, "Tempo Marker", "BPM (20 - 300):", hit.Marker.Value.ToString("F2", CultureInfo.InvariantCulture));
                    if (raw is not null && double.TryParse(raw.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v is >= 20 and <= 300)
                        SetLaneMarkerValue(v);
                }
            });
            Add("Delete Tempo Marker", () =>
            {
                if (FindLaneMarker() is { } hit)
                    MixSession.Shared.Mutate("Delete Tempo Marker", d => d.Tracks[hit.Track].Layer.RemoveAt(hit.LayerIdx));
            });
        }
        cm.IsOpen = true;
    }

    private void ShowTrackContextMenu(int? track)
    {
        var cm = new ContextMenu();
        void Add(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); cm.Items.Add(m); }
        if (track.HasValue)
        {
            Add("Delete Track", DeleteSelectedTrack);
            cm.Items.Add(new Separator());
            Add("Add Volume Marker (V)", () => DispatchAction("addVolumeMarker:"));
            Add("Add Treble Marker (T)", () => DispatchAction("addTrebleMarker:"));
            Add("Add Midrange Marker (M)", () => DispatchAction("addMidrangeMarker:"));
            Add("Add Bass Marker (B)", () => DispatchAction("addBassMarker:"));
            cm.Items.Add(new Separator());
            Add("Add Label Marker (L)", () => DispatchAction("addLabelMarker:"));
            Add("Add Effects Parameter Marker (E)", () => DispatchAction("addEffectsParameterMarker:"));
            cm.Items.Add(new Separator());
            Add("Add Loop Start Marker (9)", () => DispatchAction("addLoopStartMarker:"));
            Add("Add Loop End Marker (0)", () => DispatchAction("addLoopEndMarker:"));
            cm.Items.Add(new Separator());
            Add("Split Segment at Cursor (S)", SplitSegmentAtCursor);
            Add("Reverse Segment", ReverseSelectedSegment);
            cm.Items.Add(new Separator());
            Add("Tweaks...", ShowTweaks);
        }
        else
        {
            Add("2 Strips", () => DispatchAction("view2Strips:"));
            Add("4 Strips", () => DispatchAction("view4Strips:"));
            Add("6 Strips", () => DispatchAction("view6Strips:"));
            Add("8 Strips", () => DispatchAction("view8Strips:"));
        }
        cm.IsOpen = true;
    }

    private void ShowTweaks()
    {
        var s = MixSession.Shared;
        if (s.SelectedTrack is int i && i < s.Doc.Tracks.Count) Dialogs.ShowTweaks(this, i, null);
        else if (_library.FirstSelectedItem is { } it) Dialogs.ShowTweaks(this, null, it);
    }

    private void QuickSaveTweak()
    {
        if (MixSession.Shared.SelectedTrack is int i) TweakStore.QuickSave(i);
    }
}
