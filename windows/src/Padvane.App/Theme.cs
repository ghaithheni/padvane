using System.Windows;
using System.Windows.Media;
using Padvane.Core;

namespace Padvane.App;

/// <summary>Colours as application resources (used with DynamicResource, so a theme change updates everything live).</summary>
public static class Theme
{
    // Graphite (dark) and Chalk (light). Bg is the navigation rail, Panel the page, Tile a group of settings on it,
    // Panel2 the controls themselves. Body/Deep colour the controller picture.
    static readonly Dictionary<string, Dictionary<string, string>> Palettes = new()
    {
        ["dark"] = new()
        {
            ["Bg"] = "#191c23", ["Panel"] = "#20242d", ["Tile"] = "#282d38", ["TileHover"] = "#2f3441", ["Panel2"] = "#323846", ["Border"] = "#3b4252",
            ["Text"] = "#edf0f5", ["Muted"] = "#9aa3b5", ["Body"] = "#2b313d", ["Deep"] = "#1d2129", ["ToastBg"] = "#262b35",
            ["Warn"] = "#f5b84a", ["WarnBg"] = "#3a3020", ["Info"] = "#7cb3ff", ["Danger"] = "#ff8a8a",
        },
        ["light"] = new()
        {
            ["Bg"] = "#e5e8ee", ["Panel"] = "#f3f5f8", ["Tile"] = "#ffffff", ["TileHover"] = "#f7f8fb", ["Panel2"] = "#e9ecf2", ["Border"] = "#d3d8e1",
            ["Text"] = "#1a1e27", ["Muted"] = "#5d6679", ["Body"] = "#dfe3ea", ["Deep"] = "#ffffff", ["ToastBg"] = "#ffffff",
            ["Warn"] = "#a5590a", ["WarnBg"] = "#fbefd9", ["Info"] = "#2563eb", ["Danger"] = "#c62f2f",
        },
    };

    /// <summary>accent name -> (colour on dark, colour on light). The names are stored in settings: keep them.</summary>
    public static readonly (string Name, string Dark, string Light)[] Accents =
    [
        ("cobalt", "#8297ff", "#3a52e0"), ("green", "#5dd39e", "#11845a"), ("teal", "#4fcfd8", "#0b8590"),
        ("purple", "#b294ff", "#7244dc"), ("pink", "#ff8fb6", "#cc2f6b"), ("orange", "#ffb25e", "#bd5f08"),
    ];

    public static readonly (string Label, double Scale)[] Sizes = [("Normal", 1.0), ("Large", 1.12), ("Extra large", 1.25)];

    public static bool Dark { get; private set; } = true;
    public static Color AccentColor { get; private set; }
    public static event Action? Changed;

    public static Color C(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;
    public static SolidColorBrush B(string key) => (SolidColorBrush)Application.Current.Resources[key];

    public static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static Color Blend(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    public static void Apply(Settings cfg)
    {
        var name = Palettes.ContainsKey(cfg.Theme) ? cfg.Theme : "dark";
        Dark = name == "dark";
        var res = Application.Current.Resources;
        void Set(string key, Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            res[key] = brush;
            res[key + "Color"] = c;
        }
        foreach (var (key, hex) in Palettes[name])
            Set(key, Parse(hex));
        var acc = Accents.FirstOrDefault(a => a.Name == cfg.Accent);
        if (acc.Name is null)
            acc = Accents[0];
        AccentColor = Parse(Dark ? acc.Dark : acc.Light);
        var panel = Parse(Palettes[name]["Panel"]);
        Set("Accent", AccentColor);
        Set("AccentBg", Blend(panel, AccentColor, Dark ? 0.17 : 0.13));
        Set("AccentHi", Dark ? Blend(AccentColor, Colors.White, 0.35) : Blend(AccentColor, Colors.Black, 0.18));
        Set("OnAccent", Dark ? Parse("#141720") : Colors.White);
        Set("Focus", Dark ? Blend(AccentColor, Colors.White, 0.2) : AccentColor);
        Changed?.Invoke();
    }

    public static Brush ToneBrush(Tone tone) => tone switch
    {
        Tone.On => B("Accent"),
        Tone.Paused => B("Warn"),
        Tone.Off => B("Muted"),
        _ => B("Info"),
    };
}
