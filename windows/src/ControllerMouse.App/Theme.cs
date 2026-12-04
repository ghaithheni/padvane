using System.Windows;
using System.Windows.Media;
using ControllerMouse.Core;

namespace ControllerMouse.App;

/// <summary>Colours as application resources (used with DynamicResource, so a theme change updates everything live).</summary>
public static class Theme
{
    static readonly Dictionary<string, Dictionary<string, string>> Palettes = new()
    {
        ["dark"] = new()
        {
            ["Bg"] = "#0e1014", ["Panel"] = "#161920", ["Panel2"] = "#1f232c", ["Border"] = "#2a2f3a", ["Text"] = "#e8eaf0",
            ["Muted"] = "#8a92a6", ["Body"] = "#1a1e26", ["Deep"] = "#12151b", ["ToastBg"] = "#1b1f27",
            ["Warn"] = "#fbbf24", ["WarnBg"] = "#352a0c", ["Info"] = "#60a5fa", ["Danger"] = "#f87171",
        },
        ["light"] = new()
        {
            ["Bg"] = "#eceff4", ["Panel"] = "#ffffff", ["Panel2"] = "#eef1f6", ["Border"] = "#d3d9e3", ["Text"] = "#161a22",
            ["Muted"] = "#5f6779", ["Body"] = "#e4e8ef", ["Deep"] = "#f7f8fb", ["ToastBg"] = "#ffffff",
            ["Warn"] = "#b45309", ["WarnBg"] = "#fdf0d5", ["Info"] = "#2563eb", ["Danger"] = "#dc2626",
        },
    };

    /// <summary>accent name -> (colour on dark, colour on light)</summary>
    public static readonly (string Name, string Dark, string Light)[] Accents =
    [
        ("green", "#4ade80", "#16a34a"), ("blue", "#60a5fa", "#2563eb"), ("purple", "#a78bfa", "#7c3aed"),
        ("orange", "#fb923c", "#ea580c"), ("pink", "#f472b6", "#db2777"), ("teal", "#2dd4bf", "#0d9488"),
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
        Set("OnAccent", Dark ? Parse("#0e1014") : Colors.White);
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
