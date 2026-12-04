namespace Padvane.Core;

/// <summary>Everything a button can do, the default layouts and how buttons are named.</summary>
public static class Actions
{
    public static readonly (string Id, string Label)[] All =
    [
        ("none", "-  Nothing"),
        ("left_click", "Left click / drag"),
        ("right_click", "Right click"),
        ("middle_click", "Middle click"),
        ("double_click", "Double click"),
        ("precision", "Precision - slow cursor (hold)"),
        ("boost", "Boost - fast cursor (hold)"),
        ("toggle", "Pause / resume mouse mode"),
        ("keyboard", "Controller keyboard (toggle)"),
        ("osk", "Windows on-screen keyboard"),
        ("radial_menu", "Quick menu (hold, point stick)"),
        ("find_cursor", "Find cursor (highlight it)"),
        ("enter", "Enter"),
        ("escape", "Escape"),
        ("backspace", "Backspace"),
        ("space", "Space"),
        ("tab", "Tab"),
        ("up", "Arrow up"),
        ("down", "Arrow down"),
        ("left", "Arrow left"),
        ("right", "Arrow right"),
        ("alt_tab", "Switch window (Alt+Tab)"),
        ("task_view", "Task view (Win+Tab)"),
        ("start_menu", "Start menu"),
        ("show_desktop", "Show desktop (Win+D)"),
        ("close_window", "Close window (Alt+F4)"),
        ("browser_back", "Back (browser)"),
        ("browser_forward", "Forward (browser)"),
        ("new_tab", "New tab (Ctrl+T)"),
        ("close_tab", "Close tab (Ctrl+W)"),
        ("reopen_tab", "Reopen closed tab (Ctrl+Shift+T)"),
        ("next_tab", "Next tab (Ctrl+Tab)"),
        ("prev_tab", "Previous tab (Ctrl+Shift+Tab)"),
        ("refresh", "Refresh (F5)"),
        ("fullscreen", "Fullscreen (F11)"),
        ("f_key", "F key (fullscreen in video players)"),
        ("zoom_in", "Zoom in (Ctrl +)"),
        ("zoom_out", "Zoom out (Ctrl -)"),
        ("copy", "Copy (Ctrl+C)"),
        ("paste", "Paste (Ctrl+V)"),
        ("undo", "Undo (Ctrl+Z)"),
        ("screenshot", "Screenshot (Win+Shift+S)"),
        ("play_pause", "Media play / pause"),
        ("next_track", "Media next track"),
        ("prev_track", "Media previous track"),
        ("vol_up", "Volume up"),
        ("vol_down", "Volume down"),
        ("mute", "Mute"),
    ];

    public static readonly IReadOnlyDictionary<string, string> Label = All.ToDictionary(a => a.Id, a => a.Label);
    public static readonly IReadOnlySet<string> Hold = new HashSet<string> { "precision", "boost", "radial_menu" };

    public static bool IsKnown(string? id) => id is not null && Label.ContainsKey(id);

    /// <summary>Actions that fit the quick menu (one press, nothing held).</summary>
    public static readonly (string Id, string Label)[] OneShot = [.. All.Where(a => !Hold.Contains(a.Id))];

    public static readonly string[] RadialSlots = ["Top", "Top-right", "Right", "Bottom-right", "Bottom", "Bottom-left", "Left", "Top-left"];

    /// <summary>Starting points for a new app profile: which programs it covers and its button changes.</summary>
    public static readonly (string Name, string[] Apps, Dictionary<string, Dictionary<string, string>> Buttons)[] ProfileTemplates =
    [
        ("Browser", ["chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe"],
         new()
         {
             ["generic"] = new() { ["7"] = "prev_tab", ["8"] = "next_tab", ["3"] = "new_tab", ["9"] = "close_tab" },
             ["xinput"] = new() { ["LT"] = "prev_tab", ["RT"] = "next_tab", ["Y"] = "new_tab", ["Back"] = "close_tab" },
         }),
        ("Video player", ["vlc.exe", "mpc-hc64.exe", "mpc-hc.exe", "mpc-be64.exe", "potplayermini64.exe", "wmplayer.exe", "video.ui.exe", "microsoft.media.player.exe"],
         new()
         {
             ["generic"] = new() { ["3"] = "play_pause", ["Up"] = "vol_up", ["Down"] = "vol_down", ["7"] = "prev_track", ["8"] = "next_track", ["9"] = "f_key" },
             ["xinput"] = new() { ["Y"] = "play_pause", ["Up"] = "vol_up", ["Down"] = "vol_down", ["LT"] = "prev_track", ["RT"] = "next_track", ["Back"] = "f_key" },
         }),
        ("Blank", [], new() { ["generic"] = [], ["xinput"] = [] }),
    ];

    public static readonly string[] DefaultRadial =
        ["keyboard", "start_menu", "task_view", "show_desktop", "screenshot", "close_window", "play_pause", "mute"];

    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> DefaultMappings =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["xinput"] = new Dictionary<string, string>
            {
                ["A"] = "left_click", ["B"] = "right_click", ["X"] = "keyboard", ["Y"] = "enter",
                ["LB"] = "precision", ["RB"] = "boost", ["LT"] = "browser_back", ["RT"] = "browser_forward",
                ["Back"] = "alt_tab", ["Start"] = "toggle", ["LS"] = "middle_click", ["RS"] = "radial_menu",
                ["Up"] = "up", ["Down"] = "down", ["Left"] = "left", ["Right"] = "right",
                ["Misc"] = "screenshot", ["Touchpad"] = "find_cursor",
            },
            ["generic"] = new Dictionary<string, string>
            {
                ["2"] = "left_click", ["1"] = "right_click", ["4"] = "keyboard", ["3"] = "enter",
                ["5"] = "precision", ["6"] = "boost", ["7"] = "browser_back", ["8"] = "browser_forward",
                ["9"] = "alt_tab", ["10"] = "toggle", ["11"] = "middle_click", ["12"] = "find_cursor",
                ["13"] = "radial_menu", ["14"] = "screenshot",
                ["Up"] = "up", ["Down"] = "down", ["Left"] = "left", ["Right"] = "right",
            },
        };

    /// <summary>What each physical button does while the controller keyboard is open.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> KeyboardRoles =
        new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["generic"] = new Dictionary<string, string>
            {
                ["2"] = "press", ["1"] = "backspace", ["3"] = "space", ["5"] = "shift", ["6"] = "symbols",
                ["7"] = "caret_left", ["8"] = "caret_right", ["10"] = "enter", ["4"] = "close", ["9"] = "close",
                ["11"] = "click", ["12"] = "click",
            },
            ["xinput"] = new Dictionary<string, string>
            {
                ["A"] = "press", ["B"] = "backspace", ["Y"] = "space", ["LB"] = "shift", ["RB"] = "symbols",
                ["LT"] = "caret_left", ["RT"] = "caret_right", ["Start"] = "enter", ["X"] = "close", ["Back"] = "close",
                ["LS"] = "click", ["RS"] = "click",
            },
        };

    public static readonly IReadOnlySet<string> KeyboardRepeat =
        new HashSet<string> { "press", "backspace", "space", "caret_left", "caret_right" };

    // ---- keys ----
    const ushort Back = 0x08, Tab = 0x09, Return = 0x0D, Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Esc = 0x1B,
                 Space = 0x20, Left = 0x25, Up = 0x26, Right = 0x27, Down = 0x28, Win = 0x5B, F4 = 0x73,
                 Plus = 0xBB, Minus = 0xBD;

    /// <summary>action -> (keys pressed together, repeat while held)</summary>
    public static readonly IReadOnlyDictionary<string, (ushort[] Keys, bool Repeat)> Keys =
        new Dictionary<string, (ushort[], bool)>
        {
            ["enter"] = ([Return], false),
            ["escape"] = ([Esc], false),
            ["backspace"] = ([Back], true),
            ["space"] = ([Space], false),
            ["tab"] = ([Tab], true),
            ["up"] = ([Up], true),
            ["down"] = ([Down], true),
            ["left"] = ([Left], true),
            ["right"] = ([Right], true),
            ["alt_tab"] = ([Alt, Tab], false),
            ["task_view"] = ([Win, Tab], false),
            ["start_menu"] = ([Win], false),
            ["show_desktop"] = ([Win, 0x44], false),
            ["close_window"] = ([Alt, F4], false),
            ["browser_back"] = ([0xA6], false),
            ["browser_forward"] = ([0xA7], false),
            ["zoom_in"] = ([Ctrl, Plus], true),
            ["zoom_out"] = ([Ctrl, Minus], true),
            ["copy"] = ([Ctrl, 0x43], false),
            ["paste"] = ([Ctrl, 0x56], false),
            ["undo"] = ([Ctrl, 0x5A], true),
            ["screenshot"] = ([Win, Shift, 0x53], false),
            ["new_tab"] = ([Ctrl, 0x54], false),
            ["close_tab"] = ([Ctrl, 0x57], false),
            ["reopen_tab"] = ([Ctrl, Shift, 0x54], false),
            ["next_tab"] = ([Ctrl, Tab], true),
            ["prev_tab"] = ([Ctrl, Shift, Tab], true),
            ["refresh"] = ([0x74], false),
            ["fullscreen"] = ([0x7A], false),
            ["f_key"] = ([0x46], false),
            ["play_pause"] = ([0xB3], false),
            ["next_track"] = ([0xB0], false),
            ["prev_track"] = ([0xB1], false),
            ["vol_up"] = ([0xAF], true),
            ["vol_down"] = ([0xAE], true),
            ["mute"] = ([0xAD], false),
        };

    // ---- names ----
    /// <summary>Extra buttons some controllers have, in the order they are listed.</summary>
    public static readonly string[] Extras = ["Guide", "Misc", "Touchpad", "P1", "P2", "P3", "P4"];

    static readonly Dictionary<string, Dictionary<string, string>> StyleLabels = new()
    {
        ["xbox"] = new()
        {
            ["A"] = "A", ["B"] = "B", ["X"] = "X", ["Y"] = "Y", ["LB"] = "LB  (left bumper)", ["RB"] = "RB  (right bumper)",
            ["LT"] = "LT  (left trigger)", ["RT"] = "RT  (right trigger)", ["Back"] = "Back / View",
            ["Start"] = "Start / Menu", ["LS"] = "Left stick press", ["RS"] = "Right stick press",
            ["Guide"] = "Xbox button", ["Misc"] = "Share button",
        },
        ["playstation"] = new()
        {
            ["A"] = "✕  Cross", ["B"] = "○  Circle", ["X"] = "□  Square", ["Y"] = "△  Triangle", ["LB"] = "L1", ["RB"] = "R1",
            ["LT"] = "L2", ["RT"] = "R2", ["Back"] = "Share / Create", ["Start"] = "Options",
            ["LS"] = "L3  (left stick press)", ["RS"] = "R3  (right stick press)", ["Guide"] = "PS button",
            ["Misc"] = "Mute button", ["Touchpad"] = "Touchpad press",
        },
        ["nintendo"] = new()
        {
            // positions: the bottom button of a Nintendo controller is B, the right one is A
            ["A"] = "B", ["B"] = "A", ["X"] = "Y", ["Y"] = "X", ["LB"] = "L", ["RB"] = "R", ["LT"] = "ZL", ["RT"] = "ZR",
            ["Back"] = "−  (minus)", ["Start"] = "+  (plus)", ["LS"] = "Left stick press", ["RS"] = "Right stick press",
            ["Guide"] = "Home button", ["Misc"] = "Capture button",
        },
    };
    static readonly Dictionary<string, string> CommonLabels = new()
    {
        ["Guide"] = "Home / guide button", ["Misc"] = "Extra button", ["Touchpad"] = "Touchpad press",
        ["P1"] = "Back paddle  (right, upper)", ["P2"] = "Back paddle  (right, lower)",
        ["P3"] = "Back paddle  (left, upper)", ["P4"] = "Back paddle  (left, lower)",
        ["Up"] = "D-pad up", ["Down"] = "D-pad down", ["Left"] = "D-pad left", ["Right"] = "D-pad right",
    };
    /// <summary>Typical layout of Switch-style generic pads (the live highlight shows the truth).</summary>
    static readonly Dictionary<string, string> GenericHints = new()
    {
        ["1"] = "B", ["2"] = "A", ["3"] = "Y", ["4"] = "X", ["5"] = "L", ["6"] = "R", ["7"] = "ZL", ["8"] = "ZR",
        ["9"] = "-", ["10"] = "+", ["11"] = "left stick press", ["12"] = "right stick press", ["13"] = "Home", ["14"] = "Capture",
    };

    public static string ButtonLabel(string profile, string id, string style = "xbox")
    {
        if (profile == "xinput")
        {
            if (StyleLabels.GetValueOrDefault(style)?.TryGetValue(id, out var l) == true) return l!;
            if (CommonLabels.TryGetValue(id, out var c)) return c;
            return StyleLabels["xbox"].GetValueOrDefault(id, id);
        }
        if (CommonLabels.TryGetValue(id, out var d)) return d;
        return GenericHints.TryGetValue(id, out var h) ? $"Button {id}  ({h})" : $"Button {id}";
    }

    public static string ShortLabel(string profile, string id, string style = "xbox")
    {
        if (id is "Up" or "Down" or "Left" or "Right") return "D-" + id.ToLowerInvariant();
        if (profile == "xinput")
        {
            var l = ButtonLabel(profile, id, style);
            int cut = l.IndexOf("  ", StringComparison.Ordinal);   // "LB  (left bumper)" -> "LB", "✕  Cross" -> "✕"
            l = cut > 0 ? l[..cut] : l;
            return l switch { "Left stick press" => "L-stick", "Right stick press" => "R-stick", _ => l };
        }
        if (!GenericHints.TryGetValue(id, out var h)) return $"Btn {id}";
        return h switch { "left stick press" => "L-stick", "right stick press" => "R-stick", _ => h };
    }

    /// <summary>"Left click / drag" -> "Left click", "Precision - slow cursor (hold)" -> "Precision".</summary>
    public static string ShortAction(string? act)
    {
        var label = act is not null && Label.TryGetValue(act, out var l) ? l : "?";
        return label.Split(" (")[0].Split(" - ")[0].Trim();
    }

    public static MouseButton? MouseButtonFor(string act) => act switch
    {
        "left_click" => MouseButton.Left,
        "right_click" => MouseButton.Right,
        "middle_click" => MouseButton.Middle,
        _ => null,
    };
}
