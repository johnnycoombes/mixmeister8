using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MixMeister8.Audio;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;
using MixMeister8.Core.Mix;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Views;

/// <summary>Themed modal dialogs for MixMeister 8 Windows x64.</summary>
public static class Dialogs
{
    private static Window MakeWindow(Window? owner, string title, double width, double height = double.NaN) => new()
    {
        Title = title,
        Width = width,
        Height = double.IsNaN(height) ? double.NaN : height,
        SizeToContent = double.IsNaN(height) ? SizeToContent.Height : SizeToContent.Manual,
        Owner = owner,
        WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        ResizeMode = ResizeMode.NoResize,
        Background = Theme.Brush(Theme.Panel),
        Foreground = Theme.Brush(Theme.Text),
    };

    public static string? PromptText(Window? owner, string title, string prompt, string initial = "")
    {
        var w = MakeWindow(owner, title, 340);
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock { Text = prompt, Margin = new Thickness(0, 0, 0, 6), Foreground = Theme.Brush(Theme.Text) });
        var tb = new TextBox { Text = initial, Margin = new Thickness(0, 0, 0, 12), Padding = new Thickness(4, 3, 4, 3) };
        sp.Children.Add(tb);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 76, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 76, IsCancel = true };
        ok.Click += (_, _) => { w.DialogResult = true; w.Close(); };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        w.Content = sp;
        w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
        return w.ShowDialog() == true ? tb.Text.Trim() : null;
    }

    public static void RevealInExplorer(string path)
    {
        try
        {
            if (File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    // ---------- Tweaks Dialog ----------

    public static void ShowTweaks(Window? owner, int? trackIndex, LibraryItem? item)
    {
        var s = MixSession.Shared;
        var libItem = item ?? (trackIndex is int ti && ti < s.Doc.Tracks.Count ? s.LibraryItemFor(s.Doc.Tracks[ti]) : null);
        string fileId = trackIndex is int idx && idx < s.Doc.Tracks.Count ? s.Doc.Tracks[idx].FileId : (libItem?.FileId ?? "");
        if (string.IsNullOrEmpty(fileId)) return;

        var w = MakeWindow(owner, "Tweaks", 430, 320);
        var root = new Grid { Margin = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        string hdr = libItem is not null
            ? $"\"{libItem.Title}\" by {(string.IsNullOrEmpty(libItem.Artist) ? "unknown" : libItem.Artist)}"
            : (trackIndex is int t2 ? $"\"{s.Doc.Tracks[t2].Title}\" by unknown" : "");
        var titleTxt = new TextBlock { Text = hdr, Margin = new Thickness(0, 0, 0, 8), TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetRow(titleTxt, 0);
        root.Children.Add(titleTxt);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });

        var list = new ListBox { Margin = new Thickness(0, 0, 10, 0), Background = Theme.Brush(Theme.Background), Foreground = Theme.Brush(Theme.Text) };
        Grid.SetColumn(list, 0);
        body.Children.Add(list);

        var actions = new StackPanel();
        var btnLoad = new Button { Content = "Load", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        var btnSave = new Button { Content = "Save", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        var btnSaveAs = new Button { Content = "Save As...", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        var btnDefault = new Button { Content = "Set As Default", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        var btnRename = new Button { Content = "Rename", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        var btnDelete = new Button { Content = "Delete", Margin = new Thickness(0, 0, 0, 5), Height = 25 };
        foreach (var b in new[] { btnLoad, btnSave, btnSaveAs, btnDefault, btnRename, btnDelete }) actions.Children.Add(b);
        Grid.SetColumn(actions, 1);
        body.Children.Add(actions);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        var cancel = new Button { Content = "Cancel", Width = 84, Height = 26, Margin = new Thickness(0, 0, 6, 0), IsCancel = true };
        var ok = new Button { Content = "OK", Width = 84, Height = 26, IsDefault = true };
        footer.Children.Add(cancel);
        footer.Children.Add(ok);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        List<string> names = new();
        int loads = 0;

        string? SelectedName() => list.SelectedIndex >= 0 && list.SelectedIndex < names.Count ? names[list.SelectedIndex] : null;
        void UpdateButtons()
        {
            string? sel = SelectedName();
            bool own = sel is not null && !TweakStore.Presets.Contains(sel);
            btnLoad.IsEnabled = trackIndex.HasValue && sel is not null;
            btnSave.IsEnabled = trackIndex.HasValue && own;
            btnSaveAs.IsEnabled = trackIndex.HasValue;
            btnDefault.IsEnabled = sel is not null;
            btnRename.IsEnabled = own;
            btnDelete.IsEnabled = own;
        }
        void ReloadList(string? selectName = null)
        {
            names = TweakStore.Names(fileId);
            string? def = TweakStore.DefaultName(fileId);
            list.Items.Clear();
            foreach (string n in names) list.Items.Add(n == def ? $"{n}   (Default)" : n);
            int si = selectName is not null ? names.IndexOf(selectName) : 0;
            list.SelectedIndex = Math.Clamp(si, 0, Math.Max(0, names.Count - 1));
            UpdateButtons();
        }

        list.SelectionChanged += (_, _) => UpdateButtons();
        list.MouseDoubleClick += (_, _) => { if (btnLoad.IsEnabled) btnLoad.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); };

        btnLoad.Click += (_, _) =>
        {
            if (trackIndex is int ti && SelectedName() is { } nm && TweakStore.LoadIntoSession(nm, ti)) loads++;
        };
        btnSave.Click += (_, _) =>
        {
            if (trackIndex is int ti && SelectedName() is { } nm && !TweakStore.Presets.Contains(nm))
            { TweakStore.SaveFromSession(nm, ti); ReloadList(nm); }
        };
        btnSaveAs.Click += (_, _) =>
        {
            if (trackIndex is not int ti) return;
            string? nm = PromptText(w, "Save Tweak", "Tweak Name:");
            if (!string.IsNullOrEmpty(nm) && !TweakStore.Presets.Contains(nm))
            { TweakStore.SaveFromSession(nm, ti); ReloadList(nm); }
        };
        btnDefault.Click += (_, _) =>
        {
            if (SelectedName() is { } nm) { TweakStore.SetDefault(fileId, nm); ReloadList(nm); }
        };
        btnRename.Click += (_, _) =>
        {
            if (SelectedName() is { } old && !TweakStore.Presets.Contains(old))
            {
                string? nm = PromptText(w, "Rename Tweak", "New Name:", old);
                if (!string.IsNullOrEmpty(nm) && !TweakStore.Presets.Contains(nm)) { TweakStore.Rename(fileId, old, nm); ReloadList(nm); }
            }
        };
        btnDelete.Click += (_, _) =>
        {
            if (SelectedName() is { } nm && !TweakStore.Presets.Contains(nm)) { TweakStore.Delete(fileId, nm); ReloadList(); }
        };
        ok.Click += (_, _) => { w.DialogResult = true; w.Close(); };
        cancel.Click += (_, _) =>
        {
            for (int k = 0; k < loads && s.Undo.CanUndo; k++) s.PerformUndo();
            w.Close();
        };

        ReloadList();
        w.Content = root;
        w.ShowDialog();
    }

    // ---------- Audio Output Configuration (WASAPI) ----------

    public static void ShowAudioOutputConfig(Window? owner)
    {
        var devices = EngineApi.ListWasapiOutputs();
        var w = MakeWindow(owner, "Audio Output Configuration", 440);
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock
        {
            Text = "Choose Windows WASAPI audio devices. Preview (headphones) is used when cueing tracks from the library.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12), Foreground = Theme.Brush(Theme.TextDim),
        });

        var mainCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        var prevCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 14) };
        mainCombo.Items.Add("(System Default)");
        prevCombo.Items.Add("(Same as Main)");
        foreach (var d in devices)
        {
            string label = d.IsDefault ? $"{d.Name} (Default)" : d.Name;
            mainCombo.Items.Add(label);
            prevCombo.Items.Add(label);
        }

        int mIdx = devices.FindIndex(d => d.Id == AppSettings.Current.MainOutputDeviceId);
        mainCombo.SelectedIndex = mIdx >= 0 ? mIdx + 1 : 0;
        int pIdx = devices.FindIndex(d => d.Id == AppSettings.Current.PreviewOutputDeviceId);
        prevCombo.SelectedIndex = pIdx >= 0 ? pIdx + 1 : 0;

        sp.Children.Add(new TextBlock { Text = "Main output (speakers):", Margin = new Thickness(0, 0, 0, 4) });
        sp.Children.Add(mainCombo);
        sp.Children.Add(new TextBlock { Text = "Preview output (headphones):", Margin = new Thickness(0, 0, 0, 4) });
        sp.Children.Add(prevCombo);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        ok.Click += (_, _) => { w.DialogResult = true; w.Close(); };
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);

        w.Content = sp;
        if (w.ShowDialog() != true) return;

        AppSettings.Current.MainOutputDeviceId = mainCombo.SelectedIndex > 0 ? devices[mainCombo.SelectedIndex - 1].Id : null;
        AppSettings.Current.PreviewOutputDeviceId = prevCombo.SelectedIndex > 0 ? devices[prevCombo.SelectedIndex - 1].Id : null;
        AppSettings.Current.Save();
        Player.Shared.ApplyOutputDevice();
    }

    // ---------- Add Files To Library ----------

    public static void ShowAddFiles(Window? owner)
    {
        var w = MakeWindow(owner, "Add Music Files To The Library", 440);
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock
        {
            Text = "MixMeister 8 supports MP3, WAV, M4A/AAC, FLAC, AIFF, and WMA.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        });

        var bFiles = new Button { Content = "Add audio files...", Height = 28, Margin = new Thickness(0, 0, 0, 6) };
        var bFolder = new Button { Content = "Add a folder (including subfolders)...", Height = 28, Margin = new Thickness(0, 0, 0, 6) };
        var bMonitor = new Button { Content = "Automatically add files by monitoring folders...", Height = 28, Margin = new Thickness(0, 0, 0, 10) };
        var bCancel = new Button { Content = "Cancel", Width = 80, HorizontalAlignment = HorizontalAlignment.Right, IsCancel = true };

        bFiles.Click += (_, _) =>
        {
            w.Close();
            var dlg = new OpenFileDialog
            {
                Multiselect = true,
                Title = "Add Music Files",
                Filter = "Audio Files|*.mp3;*.wav;*.m4a;*.aac;*.flac;*.aif;*.aiff;*.wma|All Files|*.*",
            };
            if (dlg.ShowDialog(owner) == true) Library8.Shared.Add(dlg.FileNames);
        };
        bFolder.Click += (_, _) =>
        {
            w.Close();
            var dlg = new OpenFolderDialog { Title = "Select Music Folder", Multiselect = true };
            if (dlg.ShowDialog(owner) == true) Library8.Shared.Add(dlg.FolderNames);
        };
        bMonitor.Click += (_, _) => { w.Close(); ShowMonitorFolders(owner); };

        sp.Children.Add(bFiles);
        sp.Children.Add(bFolder);
        sp.Children.Add(bMonitor);
        sp.Children.Add(bCancel);
        w.Content = sp;
        w.ShowDialog();
    }

    public static void ShowMonitorFolders(Window? owner)
    {
        var lib = Library8.Shared;
        var w = MakeWindow(owner, "Monitored Folders", 440);
        var sp = new StackPanel { Margin = new Thickness(14) };
        var info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        void Refresh() => info.Text = lib.Monitored.Count == 0
            ? "No folders are being monitored. New songs placed in monitored folders are automatically added and analyzed."
            : "Monitored folders:\n" + string.Join("\n", lib.Monitored);
        Refresh();
        sp.Children.Add(info);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var addBtn = new Button { Content = "Add Folder...", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
        var clearBtn = new Button { Content = "Stop Monitoring All", Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) };
        var okBtn = new Button { Content = "OK", Width = 70, IsDefault = true, IsCancel = true };

        addBtn.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = "Monitor Music Folder", Multiselect = true };
            if (dlg.ShowDialog(w) == true) { lib.Monitor(dlg.FolderNames); Refresh(); }
        };
        clearBtn.Click += (_, _) => { lib.StopMonitoringAll(); Refresh(); };
        btns.Children.Add(addBtn);
        btns.Children.Add(clearBtn);
        btns.Children.Add(okBtn);
        sp.Children.Add(btns);
        w.Content = sp;
        w.ShowDialog();
    }

    // ---------- Export to File Dialog ----------

    private static readonly (string Label, double? Lufs)[] NormTargets =
    [
        ("No", null), ("-14 LUFS (streaming)", -14), ("-11 LUFS", -11), ("-9 LUFS (club)", -9), ("-16 LUFS (podcast)", -16),
    ];

    public static void ShowExportFile(Window? owner)
    {
        var s = MixSession.Shared;
        if (s.Doc.Tracks.Count == 0) { MessageBox.Show(owner, "The playlist is empty.", "MixMeister 8"); return; }
        Player.Shared.Pause();

        var w = MakeWindow(owner, "Export Playlist to File", 450);
        var sp = new StackPanel { Margin = new Thickness(14) };

        var kindCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
        foreach (Exporter.Kind k in Enum.GetValues<Exporter.Kind>()) kindCombo.Items.Add(Exporter.KindTitle(k));
        kindCombo.SelectedIndex = Math.Clamp(AppSettings.Current.ExportKind, 0, kindCombo.Items.Count - 1);

        var srCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 8) };
        srCombo.Items.Add("44.1 kHz (CD)");
        srCombo.Items.Add("48 kHz (video)");
        srCombo.SelectedIndex = AppSettings.Current.ExportSampleRate == 48000 ? 1 : 0;

        var normCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var (lbl, _) in NormTargets) normCombo.Items.Add(lbl);
        normCombo.SelectedIndex = Math.Clamp(AppSettings.Current.ExportNormalizeIndex, 0, normCombo.Items.Count - 1);

        var splitCheck = new CheckBox { Content = "Create separate files for:", Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(0, 0, 0, 4) };
        var rSongs = new RadioButton { Content = "Each song", IsChecked = true, IsEnabled = false, Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(20, 0, 0, 2) };
        var rLabels = new RadioButton { Content = "Each track using label markers", IsEnabled = false, Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(20, 0, 0, 8) };
        splitCheck.Checked += (_, _) => { rSongs.IsEnabled = rLabels.IsEnabled = true; };
        splitCheck.Unchecked += (_, _) => { rSongs.IsEnabled = rLabels.IsEnabled = false; };

        var estTxt = new TextBlock { Foreground = Theme.Brush(Theme.TextDim), Margin = new Thickness(0, 0, 0, 12) };
        void UpdateEst()
        {
            var k = (Exporter.Kind)Math.Max(0, kindCombo.SelectedIndex);
            int sr = srCombo.SelectedIndex == 1 ? 48000 : 44100;
            double mb = s.Layout.Total / 60.0 * Exporter.BytesPerMinute(k, sr) / 1e6;
            estTxt.Text = $"Estimated Disk Space Required: {mb:F0} MB";
        }
        kindCombo.SelectionChanged += (_, _) => UpdateEst();
        srCombo.SelectionChanged += (_, _) => UpdateEst();
        UpdateEst();

        sp.Children.Add(new TextBlock { Text = "Format:", Margin = new Thickness(0, 0, 0, 3) });
        sp.Children.Add(kindCombo);
        sp.Children.Add(new TextBlock { Text = "Sample rate:", Margin = new Thickness(0, 0, 0, 3) });
        sp.Children.Add(srCombo);
        sp.Children.Add(new TextBlock { Text = "Loudness normalization (EBU R128):", Margin = new Thickness(0, 0, 0, 3) });
        sp.Children.Add(normCombo);
        sp.Children.Add(splitCheck);
        sp.Children.Add(rSongs);
        sp.Children.Add(rLabels);
        sp.Children.Add(estTxt);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var go = new Button { Content = "Export...", Width = 90, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        go.Click += (_, _) => { w.DialogResult = true; w.Close(); };
        btns.Children.Add(go);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        w.Content = sp;

        if (w.ShowDialog() != true) return;

        var kind = (Exporter.Kind)Math.Max(0, kindCombo.SelectedIndex);
        string ext = Exporter.KindExtension(kind);
        var save = new SaveFileDialog
        {
            Title = "Export Playlist to File",
            FileName = Path.GetFileNameWithoutExtension(s.Title),
            DefaultExt = "." + ext,
            Filter = $"{Exporter.KindTitle(kind)}|*.{ext}|All Files|*.*",
        };
        if (save.ShowDialog(owner) != true) return;

        var split = splitCheck.IsChecked == true ? (rSongs.IsChecked == true ? Exporter.Split.Songs : Exporter.Split.Labels) : Exporter.Split.None;
        var opt = new Exporter.Options
        {
            SampleRate = srCombo.SelectedIndex == 1 ? 48000 : 44100,
            NormalizeLufs = NormTargets[Math.Clamp(normCombo.SelectedIndex, 0, NormTargets.Length - 1)].Lufs,
        };
        AppSettings.Current.ExportKind = kindCombo.SelectedIndex;
        AppSettings.Current.ExportSampleRate = opt.SampleRate;
        AppSettings.Current.ExportNormalizeIndex = normCombo.SelectedIndex;
        AppSettings.Current.Save();

        RunWithProgress(owner, opt.NormalizeLufs.HasValue ? "Measuring loudness and exporting..." : "Exporting the mix...",
            prog => Exporter.ToFiles(save.FileName, kind, split, s.Layout, s.Doc, s.AudioPath, opt, prog),
            urls =>
            {
                if (urls.Count > 0) RevealInExplorer(urls[0]);
                if (!string.IsNullOrEmpty(Exporter.LastWarning))
                    MessageBox.Show(owner, Exporter.LastWarning, "Export finished with loudness warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            });
    }

    // ---------- Burn CD / CUE+BIN Image Dialog ----------

    public static void ShowBurnCd(Window? owner)
    {
        var s = MixSession.Shared;
        if (s.Doc.Tracks.Count == 0) { MessageBox.Show(owner, "The playlist is empty.", "MixMeister 8"); return; }
        Player.Shared.Pause();

        var w = MakeWindow(owner, "Audio CD Image (CUE/BIN)", 420);
        var sp = new StackPanel { Margin = new Thickness(14) };
        sp.Children.Add(new TextBlock
        {
            Text = $"Mix duration: {(int)s.Layout.Total / 60}:{(int)s.Layout.Total % 60:D2} (fits an 80-minute Audio CD).\nGenerates a gapless 16-bit 44.1 kHz CUE/BIN image ready for burning.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        var rSongs = new RadioButton { Content = "Automatically split into tracks (each song)", IsChecked = true, Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(0, 0, 0, 4) };
        var rLabels = new RadioButton { Content = "Split into tracks at Label Markers", Foreground = Theme.Brush(Theme.Text), Margin = new Thickness(0, 0, 0, 12) };
        sp.Children.Add(rSongs);
        sp.Children.Add(rLabels);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var go = new Button { Content = "Create CUE/BIN...", Width = 120, IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", Width = 80, IsCancel = true };
        go.Click += (_, _) => { w.DialogResult = true; w.Close(); };
        btns.Children.Add(go);
        btns.Children.Add(cancel);
        sp.Children.Add(btns);
        w.Content = sp;

        if (w.ShowDialog() != true) return;
        var folder = new OpenFolderDialog { Title = "Select Destination Folder for CD Image (CUE/BIN)" };
        if (folder.ShowDialog(owner) != true) return;

        var split = rSongs.IsChecked == true ? Exporter.Split.Songs : Exporter.Split.Labels;
        RunWithProgress(owner, "Creating gapless Audio CD image (CUE/BIN)...",
            prog => [Exporter.CdImage(folder.FolderName, split, s.Layout, s.Doc, s.AudioPath, prog)],
            urls => { if (urls.Count > 0) RevealInExplorer(urls[0]); });
    }

    // ---------- Progress Modal ----------

    public static void RunWithProgress(Window? owner, string statusText, Func<Func<double, bool>, List<string>> work, Action<List<string>> onDone)
    {
        var w = MakeWindow(owner, "Status", 400);
        var sp = new StackPanel { Margin = new Thickness(16) };
        sp.Children.Add(new TextBlock { Text = statusText, Margin = new Thickness(0, 0, 0, 10) });
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 18, Margin = new Thickness(0, 0, 0, 12) };
        sp.Children.Add(bar);
        bool cancelled = false;
        var cancelBtn = new Button { Content = "Cancel", Width = 80, HorizontalAlignment = HorizontalAlignment.Right };
        cancelBtn.Click += (_, _) => { cancelled = true; cancelBtn.IsEnabled = false; };
        sp.Children.Add(cancelBtn);
        w.Content = sp;

        w.Loaded += (_, _) =>
        {
            Task.Run(() =>
            {
                try
                {
                    var result = work(f =>
                    {
                        w.Dispatcher.BeginInvoke(() => bar.Value = Math.Clamp(f, 0, 1));
                        return !cancelled;
                    });
                    w.Dispatcher.BeginInvoke(() => { w.Close(); onDone(result); });
                }
                catch (OperationCanceledException)
                {
                    w.Dispatcher.BeginInvoke(w.Close);
                }
                catch (Exception ex)
                {
                    w.Dispatcher.BeginInvoke(() =>
                    {
                        w.Close();
                        if (!cancelled) MessageBox.Show(owner, ex.Message, "Export failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    });
                }
            });
        };
        w.ShowDialog();
    }
}
