using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MixMeister8.Audio;
using MixMeister8.Core.Effects;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Session;
using MixMeister8.Themes;

namespace MixMeister8.Controls;

/// <summary>
/// Custom rotary knob control: drag up/down (Shift for fine), double-click resets to default,
/// scroll wheel adjusts, green accent arc shows normalized value 0..1.
/// </summary>
public sealed class KnobControl : FrameworkElement
{
    public const double KnobWidth = 100;
    public const double KnobHeight = 32;

    private double _value;
    private bool _tracked;
    private (double StartY, double StartVal)? _drag;

    public double Value { get => _value; set { _value = Math.Clamp(value, 0.0, 1.0); InvalidateVisual(); } }
    public string ParamName { get; set; } = "";
    public double DefaultValue { get; set; }
    public Func<double, string> FormatText { get; set; } = v => v.ToString("F2", CultureInfo.InvariantCulture);
    public bool Tracked { get => _tracked; set { _tracked = value; InvalidateVisual(); } }
    public Action<double, bool>? OnChanged { get; set; }

    public KnobControl()
    {
        Width = KnobWidth;
        Height = KnobHeight;
        Cursor = Cursors.SizeNS;
        Theme.Changed += () => Dispatcher.BeginInvoke(InvalidateVisual);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var center = new Point(15, 16);
        dc.DrawEllipse(Theme.Brush(Theme.Background), null, center, 11, 11);

        DrawArc(dc, center, 9, 225, -45, Theme.GridStrong, 3);
        double endAngle = 225.0 - 270.0 * _value;
        DrawArc(dc, center, 9, 225, endAngle, Theme.Accent, 3);

        double rad = endAngle * Math.PI / 180.0;
        var ptrPen = new Pen(Theme.Brush(Theme.Text), 1.5);
        ptrPen.Freeze();
        dc.DrawLine(ptrPen, center, new Point(center.X + 6 * Math.Cos(rad), center.Y - 6 * Math.Sin(rad)));

        dc.DrawText(new FormattedText(ParamName, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.UiFont, 8.5,
                    Theme.Brush(_tracked ? Theme.Accent : Theme.TextDim), dpi) { MaxTextWidth = Width - 32, Trimming = TextTrimming.CharacterEllipsis },
                    new Point(30, 2));
        dc.DrawText(new FormattedText(FormatText(_value), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Theme.MonoBoldFont, 9.5,
                    Theme.Brush(Theme.Text), dpi) { MaxTextWidth = Width - 32, Trimming = TextTrimming.CharacterEllipsis },
                    new Point(30, 15));
    }

    private static void DrawArc(DrawingContext dc, Point c, double r, double startDeg, double endDeg, Color color, double thickness)
    {
        if (Math.Abs(endDeg - startDeg) < 0.5) return;
        double a0 = startDeg * Math.PI / 180.0;
        double a1 = endDeg * Math.PI / 180.0;
        var p0 = new Point(c.X + r * Math.Cos(a0), c.Y - r * Math.Sin(a0));
        var p1 = new Point(c.X + r * Math.Cos(a1), c.Y - r * Math.Sin(a1));
        bool large = Math.Abs(startDeg - endDeg) > 180.0;
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(p0, false, false);
            g.ArcTo(p1, new Size(r, r), 0, large, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        var pen = new Pen(Theme.Brush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { Value = DefaultValue; OnChanged?.Invoke(Value, true); e.Handled = true; return; }
        _drag = (e.GetPosition(this).Y, Value);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag is not { } d || e.LeftButton != MouseButtonState.Pressed) return;
        double k = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.001 : 0.006;
        Value = Math.Clamp(d.StartVal + (d.StartY - e.GetPosition(this).Y) * k, 0.0, 1.0);
        OnChanged?.Invoke(Value, false);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag is null) return;
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        OnChanged?.Invoke(Value, true);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Value = Math.Clamp(Value + (e.Delta > 0 ? 0.02 : -0.02), 0.0, 1.0);
        OnChanged?.Invoke(Value, true);
        e.Handled = true;
    }
}

/// <summary>One effect module card inside the Effects Rack.</summary>
public sealed class RackModuleControl : Border
{
    public PLEffect Effect { get; }
    public FxCatalog.Resolved Resolved { get; }
    public List<KnobControl> Knobs { get; } = new();
    public int ParamOffset => !Resolved.Native && AirEffects.ParamNames(Effect) is not null ? AirEffects.Offset : 0;

    private readonly Border _headerBar;
    private readonly Border _led;
    private bool _selected;

    public bool Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            BorderBrush = Theme.Brush(_selected ? Theme.Accent : Theme.GridStrong);
            _headerBar.Background = Theme.Brush(_selected ? Theme.AccentDeep : Theme.Header);
        }
    }

    public Action? OnSelect { get; set; }
    public Action? OnToggle { get; set; }
    public Action? OnDelete { get; set; }

    public List<(string Name, double Default, Func<double, string> Format)> ShownParams()
    {
        if (Resolved.Native && Resolved.Type is { } t)
            return t.Params.Take(18).Select(p => (p.Name, p.DefaultNorm, (Func<double, string>)p.FormatText)).ToList();
        if (AirEffects.ParamNames(Effect) is { } airNames)
            return airNames.Select((n, idx) => (n, 0.5, AirEffects.FormatText(Effect, idx))).ToList();
        return Enumerable.Range(0, Math.Min(12, Effect.Params.Count))
            .Select(i => ($"Param {i + 1}", 0.5, (Func<double, string>)(v => $"{v * 100:F0} %"))).ToList();
    }

    public RackModuleControl(PLEffect effect, FxCatalog.Resolved resolved)
    {
        Effect = effect;
        Resolved = resolved;
        CornerRadius = new CornerRadius(Theme.Radius);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(4, 4, 4, 4);
        VerticalAlignment = VerticalAlignment.Top;
        Background = Theme.Brush(Theme.PanelRaised);
        BorderBrush = Theme.Brush(Theme.GridStrong);

        var root = new StackPanel { Orientation = Orientation.Vertical };
        _headerBar = new Border
        {
            Height = 20, Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(Theme.Radius, Theme.Radius, 0, 0),
            Background = Theme.Brush(Theme.Header),
        };
        var hrow = new DockPanel();
        _led = new Border
        {
            Width = 11, Height = 11, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = "Enable/Bypass this Effect",
        };
        _led.MouseLeftButtonDown += (_, e) => { OnToggle?.Invoke(); e.Handled = true; };
        DockPanel.SetDock(_led, Dock.Left);
        hrow.Children.Add(_led);

        string title = Resolved.Native ? effect.Name : (Resolved.Type is { } st ? $"{effect.Name}  →  {st.Name}" : $"{effect.Name} (no equivalent)");
        hrow.Children.Add(new TextBlock
        {
            Text = title, FontSize = 10.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Brush(Theme.Text), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        _headerBar.Child = hrow;
        root.Children.Add(_headerBar);

        var ps = ShownParams();
        int cols = Math.Max(1, (ps.Count + 1) / 2);
        var grid = new Grid { Margin = new Thickness(4, 4, 4, 4), MinWidth = Math.Max(170, cols * KnobControl.KnobWidth) };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(KnobControl.KnobHeight + 2) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(KnobControl.KnobHeight + 2) });
        for (int c = 0; c < cols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(KnobControl.KnobWidth) });

        int off = ParamOffset;
        for (int i = 0; i < ps.Count; i++)
        {
            var p = ps[i];
            var k = new KnobControl
            {
                ParamName = p.Name,
                DefaultValue = p.Default,
                FormatText = p.Format,
                Value = off + i < effect.Params.Count ? effect.Params[off + i] : p.Default,
            };
            Grid.SetColumn(k, i / 2);
            Grid.SetRow(k, i % 2);
            grid.Children.Add(k);
            Knobs.Add(k);
        }
        root.Children.Add(grid);
        Child = root;

        SetEnabled((effect.Flags & 1) == 0);
        MouseLeftButtonDown += (_, _) => OnSelect?.Invoke();

        var cm = new ContextMenu();
        var del = new MenuItem { Header = "Delete" };
        del.Click += (_, _) => OnDelete?.Invoke();
        cm.Items.Add(del);
        ContextMenu = cm;
    }

    public void SetEnabled(bool on) => _led.Background = Theme.Brush(on ? Theme.Accent : Theme.GridStrong);
}

/// <summary>
/// Effects Rack bottom tab: Master Output or selected track effects, dropdowns for selecting
/// the parameter shown/recorded on the timeline, Clear Automation buttons, and horizontal rack cards.
/// </summary>
public sealed class EffectsRackView : Grid
{
    private readonly TextBlock _title = new() { Text = "Master Output", FontSize = 11, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ComboBox _effectCombo = new() { FontSize = 10.5, Height = 22, ToolTip = "Effects" };
    private readonly ComboBox _paramCombo = new() { FontSize = 10.5, Height = 22, ToolTip = "Effect Parameters (shown on timeline & recorded during playback)" };
    private readonly StackPanel _modulesHost = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
    private readonly TextBlock _emptyHint = new() { Text = "Drag an effect here or onto a track (View → Effects)", FontSize = 11, Margin = new Thickness(14) };
    private readonly List<RackModuleControl> _modules = new();
    private readonly Dictionary<uint, double> _lastRecord = new();
    private bool _suppressPopups;
    private string _structure = "";

    public int? TargetTrack { get; private set; }
    public uint? SelectedSlot { get; private set; }

    public EffectsRackView()
    {
        AllowDrop = true;
        Focusable = true;
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(154) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Border { Padding = new Thickness(8, 6, 8, 6) };
        left.SetResourceReference(Border.BackgroundProperty, "PanelRaisedBrush");
        var col = new StackPanel { Orientation = Orientation.Vertical };
        _title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _title.Margin = new Thickness(0, 0, 0, 5);
        _effectCombo.Margin = new Thickness(0, 0, 0, 5);
        _paramCombo.Margin = new Thickness(0, 0, 0, 5);

        _effectCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressPopups) return;
            var fx = CurrentEffects();
            if (_effectCombo.SelectedIndex >= 0 && _effectCombo.SelectedIndex < fx.Count)
                SelectSlot(fx[_effectCombo.SelectedIndex].Slot);
        };
        _paramCombo.SelectionChanged += (_, _) => { if (!_suppressPopups) SyncTracked(); };

        var btns = new StackPanel { Orientation = Orientation.Horizontal };
        Button Btn(string label, string tip, Action act)
        {
            var b = new Button { Content = label, ToolTip = tip, FontSize = 10, Padding = new Thickness(5, 2, 5, 2), Margin = new Thickness(0, 0, 4, 0), Height = 22 };
            b.Click += (_, _) => act();
            return b;
        }
        btns.Children.Add(Btn("◌", "Clear Automation on this parameter", ClearParamAutomation));
        btns.Children.Add(Btn("⊘", "Clear Automation for this effect", ClearEffectAutomation));
        btns.Children.Add(Btn("⚙", "Show Effect Control Panel", ShowControlPanel));

        col.Children.Add(_title);
        col.Children.Add(_effectCombo);
        col.Children.Add(_paramCombo);
        col.Children.Add(btns);
        left.Child = col;
        SetColumn(left, 0);
        Children.Add(left);

        var rightGrid = new Grid();
        rightGrid.SetResourceReference(Grid.BackgroundProperty, "PanelBrush");
        _emptyHint.SetResourceReference(TextBlock.ForegroundProperty, "TextDimBrush");
        var scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = _modulesHost,
        };
        rightGrid.Children.Add(_emptyHint);
        rightGrid.Children.Add(scroll);
        SetColumn(rightGrid, 1);
        Children.Add(rightGrid);

        MixSession.Shared.SelectionChanged += () => Dispatcher.BeginInvoke(Reload);
        MixSession.Shared.PlaylistChanged += () => Dispatcher.BeginInvoke(Reload);
        MixSession.Shared.EffectsChanged += () => Dispatcher.BeginInvoke(Reload);
        Theme.Changed += () => Dispatcher.BeginInvoke(() => { _structure = ""; Reload(); });
        Reload();
    }

    private List<PLEffect> CurrentEffects()
    {
        var d = MixSession.Shared.Doc;
        if (TargetTrack is int t && t >= 0 && t < d.Tracks.Count) return d.Tracks[t].Effects;
        return d.MasterEffects;
    }

    public void Reload()
    {
        var s = MixSession.Shared;
        TargetTrack = s.SelectedTrack is int sel && sel >= 0 && sel < s.Doc.Tracks.Count ? sel : null;
        if (TargetTrack is int t)
        {
            var tr = s.Doc.Tracks[t];
            var lib = s.LibraryItemFor(tr);
            string nm = !string.IsNullOrEmpty(lib?.Title) ? lib.Title : tr.Title;
            _title.Text = $"{t + 1} - \"{nm}\"";
        }
        else _title.Text = "Master Output";

        var fx = CurrentEffects();
        if (SelectedSlot is null || !fx.Any(e => e.Slot == SelectedSlot.Value))
            SelectedSlot = fx.Count > 0 ? fx[0].Slot : null;

        string key = $"{TargetTrack ?? -1}|" + string.Join(",", fx.Select(e => $"{e.Slot}:{e.PluginId}:{e.Params.Count}"));
        if (key == _structure)
        {
            for (int i = 0; i < Math.Min(_modules.Count, fx.Count); i++)
            {
                var m = _modules[i];
                var e = fx[i];
                m.SetEnabled((e.Flags & 1) == 0);
                int off = m.ParamOffset;
                for (int k = 0; k < m.Knobs.Count; k++)
                    if (off + k < e.Params.Count && Math.Abs(m.Knobs[k].Value - e.Params[off + k]) > 1e-6)
                        m.Knobs[k].Value = e.Params[off + k];
                m.Selected = e.Slot == SelectedSlot;
            }
        }
        else
        {
            _structure = key;
            RebuildModules(fx);
        }
        _emptyHint.Visibility = fx.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RebuildPopups(fx);
    }

    private void RebuildModules(List<PLEffect> fx)
    {
        _modulesHost.Children.Clear();
        _modules.Clear();
        foreach (var e in fx)
        {
            var m = new RackModuleControl(e, FxCatalog.Resolve(e)) { Selected = e.Slot == SelectedSlot };
            uint slot = e.Slot;
            m.OnSelect = () => SelectSlot(slot);
            m.OnToggle = () => ToggleEnable(slot);
            m.OnDelete = () => DeleteEffect(slot);
            int off = m.ParamOffset;
            for (int i = 0; i < m.Knobs.Count; i++)
            {
                int pi = i;
                m.Knobs[i].OnChanged = (val, done) => KnobChanged(slot, pi, off + pi, val, done);
            }
            _modulesHost.Children.Add(m);
            _modules.Add(m);
        }
        UpdateTrackedKnob();
    }

    private void RebuildPopups(List<PLEffect> fx)
    {
        _suppressPopups = true;
        try
        {
            _effectCombo.Items.Clear();
            foreach (var e in fx) _effectCombo.Items.Add(e.Name);
            int selIdx = fx.FindIndex(e => e.Slot == SelectedSlot);
            _effectCombo.SelectedIndex = selIdx;
            _effectCombo.IsEnabled = fx.Count > 0;

            int prevParam = _paramCombo.SelectedIndex;
            _paramCombo.Items.Clear();
            if (SelectedSlot is uint sl && _modules.FirstOrDefault(m => m.Effect.Slot == sl) is { } mod)
            {
                _paramCombo.Items.Add("Enable/Bypass");
                foreach (var p in mod.ShownParams()) _paramCombo.Items.Add(p.Name);
                var tp = MixSession.Shared.TrackedParam;
                if (tp is not null && tp.Value.Slot == sl)
                    _paramCombo.SelectedIndex = tp.Value.Param == 0xFFF ? 0 : Math.Min(_paramCombo.Items.Count - 1, tp.Value.Param + 1);
                else if (prevParam >= 0 && prevParam < _paramCombo.Items.Count)
                    _paramCombo.SelectedIndex = prevParam;
                else
                    _paramCombo.SelectedIndex = 0;
            }
            _paramCombo.IsEnabled = _paramCombo.Items.Count > 0;
        }
        finally { _suppressPopups = false; }
        SyncTracked();
    }

    private void SelectSlot(uint slot)
    {
        SelectedSlot = slot;
        foreach (var m in _modules) m.Selected = m.Effect.Slot == slot;
        RebuildPopups(CurrentEffects());
    }

    private void SyncTracked()
    {
        var s = MixSession.Shared;
        TrackedParam? next = (TargetTrack is int t && SelectedSlot is uint sl && _paramCombo.SelectedIndex >= 0)
            ? new TrackedParam(t, sl, _paramCombo.SelectedIndex == 0 ? 0xFFF : _paramCombo.SelectedIndex - 1)
            : null;
        s.TrackedParam = next;
        UpdateTrackedKnob();
    }

    private void UpdateTrackedKnob()
    {
        var tp = MixSession.Shared.TrackedParam;
        foreach (var m in _modules)
            for (int i = 0; i < m.Knobs.Count; i++)
                m.Knobs[i].Tracked = tp is not null && tp.Value.Slot == m.Effect.Slot && tp.Value.Param == i;
    }

    private void EditEffect(string name, uint slot, bool coalesce, Action<PLEffect> edit)
    {
        int? tgt = TargetTrack;
        MixSession.Shared.MutateLight(name, d =>
        {
            var list = tgt is int t && t < d.Tracks.Count ? d.Tracks[t].Effects : d.MasterEffects;
            var fx = list.FirstOrDefault(e => e.Slot == slot);
            if (fx is not null) edit(fx);
        }, coalesce);
        Player.Shared.EffectsChanged();
    }

    private void KnobChanged(uint slot, int param, int index, double value, bool done)
    {
        if (SelectedSlot != slot) SelectSlot(slot);
        EditEffect("Effect Parameter", slot, coalesce: true, e =>
        {
            while (e.Params.Count <= index) e.Params.Add(0);
            e.Params[index] = value;
        });

        // Live automation recording when playback is active on the tracked parameter
        var s = MixSession.Shared;
        var p = Player.Shared;
        if (!p.IsPlaying || TargetTrack is not int t || s.TrackedParam is not { } tp || tp.Track != t || tp.Slot != slot || tp.Param != param) return;
        var item = s.Layout.Items.FirstOrDefault(x => x.Index == t);
        if (item is null || item.Segments.Count == 0) return;
        double now = p.Position;
        if (now < item.MixStart || now >= item.MixEnd) return;
        uint key = (slot << 12) | (uint)param;
        if (_lastRecord.TryGetValue(key, out double last) && now - last < 0.1 && !done) return;
        _lastRecord[key] = now;
        var seg = item.Segments.FirstOrDefault(sg => now >= sg.MixStart && now < sg.MixEnd) ?? item.Segments[0];
        double src = seg.Source(item, now);
        s.MutateLight("Record Effect Parameter", d =>
        {
            d.Tracks[t].Layer.Add(PLLayerItem.FromMarker(new PLMarker
            {
                Type = MarkerKind.EffectParam, PosUs = (long)(src * 1e6), Flag = key, Value = value,
            }));
        }, coalesce: true);
        Player.Shared.EffectsChanged();
    }

    private void ToggleEnable(uint slot) => EditEffect("Enable/Bypass", slot, false, e => e.Flags ^= 1);

    private void DeleteEffect(uint slot)
    {
        int? tgt = TargetTrack;
        MixSession.Shared.Mutate("Delete Effect", d =>
        {
            if (tgt is int t && t < d.Tracks.Count)
            {
                d.Tracks[t].Effects.RemoveAll(e => e.Slot == slot);
                d.Tracks[t].Layer.RemoveAll(li => li.IsMarker && li.Marker!.Type == MarkerKind.EffectParam && (li.Marker.Flag >> 12) == slot);
            }
            else d.MasterEffects.RemoveAll(e => e.Slot == slot);
        });
    }

    private void ClearParamAutomation()
    {
        if (TargetTrack is not int t || MixSession.Shared.TrackedParam is not { } tp || tp.Track != t) return;
        uint key = (tp.Slot << 12) | (uint)tp.Param;
        MixSession.Shared.MutateLight("Clear Automation", d =>
        {
            d.Tracks[t].Layer.RemoveAll(li => li.IsMarker && li.Marker!.Type == MarkerKind.EffectParam && li.Marker.Flag == key);
        });
        Player.Shared.EffectsChanged();
    }

    private void ClearEffectAutomation()
    {
        if (TargetTrack is not int t || SelectedSlot is not uint slot) return;
        MixSession.Shared.MutateLight("Clear Automation", d =>
        {
            d.Tracks[t].Layer.RemoveAll(li => li.IsMarker && li.Marker!.Type == MarkerKind.EffectParam && (li.Marker.Flag >> 12) == slot);
        });
        Player.Shared.EffectsChanged();
    }

    private void ShowControlPanel()
    {
        if (SelectedSlot is not uint slot) return;
        var mod = _modules.FirstOrDefault(m => m.Effect.Slot == slot);
        if (mod is null) return;

        var win = new Window
        {
            Title = mod.Effect.Name, Width = 420, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this), ResizeMode = ResizeMode.NoResize,
            Background = Theme.Brush(Theme.Panel), Foreground = Theme.Brush(Theme.Text),
        };
        var sp = new StackPanel { Margin = new Thickness(14) };
        var ps = mod.ShownParams();
        int off = mod.ParamOffset;
        for (int i = 0; i < ps.Count; i++)
        {
            int idx = i;
            var p = ps[i];
            double cur = off + i < mod.Effect.Params.Count ? mod.Effect.Params[off + i] : p.Default;
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
            var nameLbl = new TextBlock { Text = p.Name, Width = 110, VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Text) };
            var valLbl = new TextBlock { Text = p.Format(cur), Width = 75, TextAlignment = TextAlignment.Right, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, Foreground = Theme.Brush(Theme.Accent) };
            var slider = new Slider { Minimum = 0, Maximum = 1, Value = cur, VerticalAlignment = VerticalAlignment.Center };
            slider.ValueChanged += (_, ev) =>
            {
                valLbl.Text = p.Format(ev.NewValue);
                KnobChanged(slot, idx, off + idx, ev.NewValue, true);
            };
            DockPanel.SetDock(nameLbl, Dock.Left);
            DockPanel.SetDock(valLbl, Dock.Right);
            row.Children.Add(nameLbl);
            row.Children.Add(valLbl);
            row.Children.Add(slider);
            sp.Children.Add(row);
        }
        win.Content = sp;
        win.Show();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if ((e.Key == Key.Delete || e.Key == Key.Back) && SelectedSlot is uint sl) { DeleteEffect(sl); e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(TimelineView.EffectDragFormat) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(TimelineView.EffectDragFormat) && e.Data.GetData(TimelineView.EffectDragFormat) is string name)
        {
            EffectsActions.Add(name, TargetTrack);
            e.Handled = true;
        }
    }
}

public static class EffectsActions
{
    public static Action? OnShowEffectsRack { get; set; }

    public static bool Add(string listName, int? toTrack, (double A, double B)? range = null)
    {
        var type = FxCatalog.All.FirstOrDefault(t => t.ListName == listName || t.Name == listName);
        if (type is null) return false;
        var s = MixSession.Shared;
        var e = FxCatalog.NewEffect(type, s.Doc);
        var marks = new List<PLMarker>();
        if (toTrack is int t && range is { } rg && rg.B > rg.A &&
            s.Layout.Items.FirstOrDefault(x => x.Index == t) is { } item && item.Segments.Count > 0)
        {
            long SrcUs(double m)
            {
                var seg = item.Segments.FirstOrDefault(sg => m >= sg.MixStart && m <= sg.MixEnd) ?? item.Segments[0];
                return (long)Math.Round(seg.Source(item, m) * 1e6);
            }
            uint flag = (e.Slot << 12) | 0xFFF;
            long pa = SrcUs(Math.Max(rg.A, item.MixStart));
            long pb = SrcUs(Math.Min(rg.B, item.MixEnd));
            marks.Add(new PLMarker { Type = MarkerKind.EffectParam, PosUs = pa, Flag = flag, Value = 0.0 });
            marks.Add(new PLMarker { Type = MarkerKind.EffectParam, PosUs = pa + 2, Flag = flag, Value = 1.0 });
            marks.Add(new PLMarker { Type = MarkerKind.EffectParam, PosUs = pb, Flag = flag, Value = 1.0 });
            marks.Add(new PLMarker { Type = MarkerKind.EffectParam, PosUs = pb + 2, Flag = flag, Value = 0.0 });
            e.Flags |= 1;
        }

        s.Mutate(marks.Count == 0 ? "Add Effect" : "Add Effect to Selection", d =>
        {
            if (toTrack is int ti && ti >= 0 && ti < d.Tracks.Count)
            {
                d.Tracks[ti].Effects.Add(e);
                foreach (var mk in marks) d.Tracks[ti].Layer.Add(PLLayerItem.FromMarker(mk));
                d.Tracks[ti].FxViewSlot = (int)e.Slot;
                d.Tracks[ti].FxViewParam = 0xFFF;
            }
            else d.MasterEffects.Add(e);
        });
        s.SelectedTrack = toTrack;
        OnShowEffectsRack?.Invoke();
        s.NotifyEffectsChanged();
        return true;
    }
}
