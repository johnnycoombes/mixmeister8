using System.Windows;
using System.Windows.Media;
using MixMeister8.Core.Engine;
using MixMeister8.Core.Library;

namespace MixMeister8.Themes;

/// <summary>
/// MixMeister 8 skins (View -> Skin): Graphite, Classic, Midnight, Amber, Neon, Light Studio.
/// Marker colors remain the original MixMeister Fusion palette across every skin.
/// </summary>
public sealed class Skin
{
    public required string Name { get; init; }
    public required bool Dark { get; init; }
    public required Color Background { get; init; }
    public required Color Panel { get; init; }
    public required Color PanelRaised { get; init; }
    public required Color Header { get; init; }
    public required Color Grid { get; init; }
    public required Color GridStrong { get; init; }
    public required Color Text { get; init; }
    public required Color TextDim { get; init; }
    public required Color Accent { get; init; }
    public required Color AccentDeep { get; init; }
    public required Color Clip { get; init; }
    public required Color ClipSelected { get; init; }
    public required Color Wave { get; init; }
    public required Color Overlay { get; init; }
    public required Color Playhead { get; init; }
    public double Radius { get; init; } = 4;

    private static Color Rgb(uint hex, double a = 1.0)
        => Color.FromArgb((byte)Math.Round(a * 255), (byte)((hex >> 16) & 255), (byte)((hex >> 8) & 255), (byte)(hex & 255));

    private static Color Gray(double w, double a = 1.0)
    {
        byte b = (byte)Math.Round(w * 255);
        return Color.FromArgb((byte)Math.Round(a * 255), b, b, b);
    }

    public static readonly IReadOnlyList<Skin> All =
    [
        new Skin
        {
            Name = "Graphite", Dark = true,
            Background = Rgb(0x131416), Panel = Rgb(0x1B1C1F), PanelRaised = Rgb(0x25262A), Header = Rgb(0x202125),
            Grid = Gray(1, 0.06), GridStrong = Gray(1, 0.13), Text = Gray(0.92), TextDim = Gray(0.56),
            Accent = Rgb(0x9EDB3D), AccentDeep = Rgb(0x598C1A),
            Clip = Rgb(0x333740), ClipSelected = Rgb(0x455733), Wave = Gray(0.78, 0.85), Overlay = Rgb(0x2E3D52), Playhead = Rgb(0xFF4D40), Radius = 4,
        },
        new Skin
        {
            Name = "Classic", Dark = true,
            Background = Rgb(0x0A0A0A), Panel = Rgb(0x2B2C2B), PanelRaised = Rgb(0x3A3B3A), Header = Rgb(0x4A4B4A),
            Grid = Gray(1, 0.07), GridStrong = Gray(1, 0.18), Text = Gray(0.95), TextDim = Gray(0.66),
            Accent = Rgb(0x8BD12B), AccentDeep = Rgb(0x4F7D14),
            Clip = Rgb(0xB9BCBF), ClipSelected = Rgb(0xB8E07A), Wave = Rgb(0x4A4E52, 0.9), Overlay = Rgb(0x8FA9C4), Playhead = Rgb(0xFFFFFF), Radius = 2,
        },
        new Skin
        {
            Name = "Midnight", Dark = true,
            Background = Rgb(0x0B1020), Panel = Rgb(0x111830), PanelRaised = Rgb(0x18213F), Header = Rgb(0x151D38),
            Grid = Rgb(0x7FA6FF, 0.07), GridStrong = Rgb(0x7FA6FF, 0.16), Text = Rgb(0xE3EAFF), TextDim = Rgb(0x7D8AB3),
            Accent = Rgb(0x3FD4F5), AccentDeep = Rgb(0x1B6E8A),
            Clip = Rgb(0x1E2A4E), ClipSelected = Rgb(0x16465A), Wave = Rgb(0xA9C4FF, 0.85), Overlay = Rgb(0x34295C), Playhead = Rgb(0xFF5C7A), Radius = 6,
        },
        new Skin
        {
            Name = "Amber", Dark = true,
            Background = Rgb(0x14110D), Panel = Rgb(0x1E1A15), PanelRaised = Rgb(0x2A241C), Header = Rgb(0x262019),
            Grid = Rgb(0xFFC27A, 0.06), GridStrong = Rgb(0xFFC27A, 0.14), Text = Rgb(0xF3E6D2), TextDim = Rgb(0x9C8B74),
            Accent = Rgb(0xFFA62B), AccentDeep = Rgb(0x9A5A0C),
            Clip = Rgb(0x3A3027), ClipSelected = Rgb(0x5A3E1C), Wave = Rgb(0xE8D3B4, 0.85), Overlay = Rgb(0x3B3A2A), Playhead = Rgb(0xFF5A36), Radius = 3,
        },
        new Skin
        {
            Name = "Neon", Dark = true,
            Background = Rgb(0x050507), Panel = Rgb(0x0C0C12), PanelRaised = Rgb(0x15151F), Header = Rgb(0x101019),
            Grid = Rgb(0xD66BFF, 0.07), GridStrong = Rgb(0xD66BFF, 0.17), Text = Rgb(0xF2EEFF), TextDim = Rgb(0x8A83A6),
            Accent = Rgb(0xFF3DB8), AccentDeep = Rgb(0x8A1A66),
            Clip = Rgb(0x1B1A2B), ClipSelected = Rgb(0x3D1640), Wave = Rgb(0x9FE8FF, 0.85), Overlay = Rgb(0x14304A), Playhead = Rgb(0x3DFFC8), Radius = 8,
        },
        new Skin
        {
            Name = "Light Studio", Dark = false,
            Background = Rgb(0xE9EBEE), Panel = Rgb(0xF6F7F9), PanelRaised = Rgb(0xFFFFFF), Header = Rgb(0xDDE1E6),
            Grid = Gray(0, 0.06), GridStrong = Gray(0, 0.14), Text = Rgb(0x1D2128), TextDim = Rgb(0x6A7280),
            Accent = Rgb(0x1E7BE0), AccentDeep = Rgb(0x0F4C91),
            Clip = Rgb(0xFFFFFF), ClipSelected = Rgb(0xD6E8FB), Wave = Rgb(0x58606C, 0.85), Overlay = Rgb(0xE6DDF7), Playhead = Rgb(0xE0352B), Radius = 5,
        },
    ];

    private static readonly Dictionary<string, string> LegacyNames = new()
    {
        ["Grafito"] = "Graphite", ["Clásico"] = "Classic", ["Medianoche"] = "Midnight",
        ["Ámbar"] = "Amber", ["Neón"] = "Neon", ["Estudio claro"] = "Light Studio",
    };

    public static Skin Named(string? stored)
    {
        if (!string.IsNullOrEmpty(stored))
        {
            if (LegacyNames.TryGetValue(stored, out var mapped)) stored = mapped;
            var hit = All.FirstOrDefault(s => string.Equals(s.Name, stored, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return All[0];
    }
}

public static class Theme
{
    public static Skin Current { get; private set; } = Skin.Named(AppSettings.Current.Skin);
    public static event Action? Changed;

    public static void SetSkin(Skin skin, bool persist = true)
    {
        Current = skin;
        if (persist) { AppSettings.Current.Skin = skin.Name; AppSettings.Current.Save(); }
        ApplyResources();
        Changed?.Invoke();
    }

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Round(Math.Clamp(a, 0, 1) * 255), c.R, c.G, c.B);

    public static Color Background => Current.Background;
    public static Color Panel => Current.Panel;
    public static Color PanelRaised => Current.PanelRaised;
    public static Color Header => Current.Header;
    public static Color Grid => Current.Grid;
    public static Color GridStrong => Current.GridStrong;
    public static Color Text => Current.Text;
    public static Color TextDim => Current.TextDim;
    public static Color Accent => Current.Accent;
    public static Color AccentDeep => Current.AccentDeep;
    public static Color Selection => WithAlpha(Current.Accent, 0.22);
    public static Color OnAccent => Current.Dark ? Current.Background : Colors.White;
    public static Color Clip => Current.Clip;
    public static Color ClipSelected => Current.ClipSelected;
    public static Color WaveColor => Current.Wave;
    public static Color Overlay => Current.Overlay;
    public static Color Playhead => Current.Playhead;
    public static double Radius => Current.Radius;

    private static bool LightClip => Current.Clip.R * 0.299 + Current.Clip.G * 0.587 + Current.Clip.B * 0.114 > 140;
    public static Color ClipText => LightClip ? Color.FromRgb(25, 28, 32) : Text;
    public static Color ClipSelectedInk => (Current.ClipSelected.R * 0.299 + Current.ClipSelected.G * 0.587 + Current.ClipSelected.B * 0.114 > 140)
        ? Color.FromRgb(20, 24, 28) : Text;

    // Original MixMeister Fusion marker colors
    public static readonly Color Volume = Color.FromRgb(69, 168, 255);
    public static readonly Color Bass = Color.FromRgb(245, 84, 77);
    public static readonly Color Mid = Color.FromRgb(184, 115, 250);
    public static readonly Color Treble = Color.FromRgb(255, 209, 64);
    public static Color Tempo => Current.Dark ? Color.FromRgb(82, 224, 133) : Color.FromRgb(26, 148, 69);
    public static readonly Color Anchor = Color.FromRgb(255, 140, 51);
    public static Color Label => Current.Dark ? Color.FromRgb(242, 242, 242) : Color.FromRgb(51, 51, 51);
    public static readonly Color Loop = Color.FromRgb(250, 107, 158);
    public static readonly Color Effect = Color.FromRgb(92, 224, 242);

    public static readonly Typeface UiFont = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface UiBoldFont = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public static readonly Typeface MonoFont = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public static readonly Typeface MonoBoldFont = new(new FontFamily("Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static readonly SolidColorBrush[] WavePalette = Enumerable.Range(0, 64).Select(i =>
    {
        var (r, g, b) = Wave.PaletteRgb(i);
        return Brush(Color.FromArgb(242, r, g, b));
    }).ToArray();

    public static readonly SolidColorBrush[] WavePaletteDim = Enumerable.Range(0, 64).Select(i =>
    {
        var (r, g, b) = Wave.PaletteRgb(i);
        return Brush(Color.FromArgb(215, r, g, b));
    }).ToArray();

    public static Color KeyColor(int? keyCodeNumber)
    {
        if (keyCodeNumber is not int n) return TextDim;
        double h = ((n - 1) % 12) / 12.0 + 0.18;
        h -= Math.Floor(h);
        return HsvToRgb(h, 0.62, 0.95);
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        double c = v * s;
        double x = c * (1 - Math.Abs((h * 6) % 2 - 1));
        double m = v - c;
        var (r, g, b) = (int)(h * 6) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static void ApplyResources()
    {
        if (Application.Current is null) return;
        var res = Application.Current.Resources;
        res["BgBrush"] = Brush(Background);
        res["PanelBrush"] = Brush(Panel);
        res["PanelRaisedBrush"] = Brush(PanelRaised);
        res["HeaderBrush"] = Brush(Header);
        res["GridBrush"] = Brush(Grid);
        res["GridStrongBrush"] = Brush(GridStrong);
        res["TextBrush"] = Brush(Text);
        res["TextDimBrush"] = Brush(TextDim);
        res["AccentBrush"] = Brush(Accent);
        res["AccentDeepBrush"] = Brush(AccentDeep);
        res["OnAccentBrush"] = Brush(OnAccent);
        res["SelectionBrush"] = Brush(Selection);
    }
}
