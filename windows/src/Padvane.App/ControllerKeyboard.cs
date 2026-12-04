using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Padvane.Core;
using Padvane.Core.Windows;

namespace Padvane.App;

/// <summary>
/// The keyboard driven by the controller. It never takes the focus, so the text goes to the app you were typing
/// in. Hold the type button on a key with a dot for accents; drag the top bar to move it.
/// </summary>
internal sealed class ControllerKeyboard : OverlayWindow
{
    readonly record struct Key(string Label, string Kind, double Units = 1, string? Shifted = null);
    sealed record Cell(Rect Box, Key Key);
    sealed class Picker
    {
        public required (int R, int C) Pos;
        public required string[] Choices;
        public int Sel;
        public List<Rect> Cells = [];
    }

    static Key[] Chars(string s) => [.. s.Select(c => new Key(c.ToString(), "char"))];

    static readonly Key[] Shortcuts =
        [new("Undo", "combo", 1.5), new("Redo", "combo", 1.5), new("Cut", "combo", 1.5), new("Copy", "combo", 1.5),
         new("Paste", "combo", 1.5), new("Select all", "combo", 2), new("Tab", "combo", 1.5)];
    static readonly Dictionary<string, ushort[]> Combos = new()
    {
        ["Undo"] = [0x11, 0x5A], ["Redo"] = [0x11, 0x59], ["Cut"] = [0x11, 0x58], ["Copy"] = [0x11, 0x43],
        ["Paste"] = [0x11, 0x56], ["Select all"] = [0x11, 0x41], ["Tab"] = [0x09],
    };
    const string BackKey = "", LeftKey = "", RightKey = "", EnterKey = "";
    static Key[] BottomRow(string modeKey, string langCode) =>
        [new(modeKey, "symbols", 1.5), new(langCode, "lang", 1.5), new("space", "space", 5), new(LeftKey, "left"), new(RightKey, "right"), new(EnterKey, "enter", 2)];

    static readonly Key[][] SymbolRows =
    [
        Chars("!@#$%^&*()"),
        Chars("-_=+[]{};:"),
        [new("Shift", "shift", 1.5), .. Chars("\"~`\\|/<>€£")],
    ];

    /// <summary>The letters come from the Windows keyboard language in use, so they match the real keyboard.</summary>
    Key[][] BuildRows()
    {
        Key[] Real(LayoutKey[] row) => [.. row.Select(k => new Key(k.Plain, "char", 1, k.Shifted.Length > 0 ? k.Shifted : null))];
        Key[][] middle = layout == "sym" || lang.Rows.Any(r => r.Length == 0)
            ? SymbolRows
            : [Real(lang.Rows[0]), Real(lang.Rows[1]), [new("Shift", "shift", 1.5), .. Real(lang.Rows[2])]];
        return
        [
            Shortcuts,
            [.. Chars("1234567890"), new(BackKey, "back", 1.5)],
            .. middle,
            BottomRow(layout == "sym" ? "ABC" : "&123", lang.Code),
        ];
    }

    static readonly Dictionary<string, string> Accents = new()
    {
        ["a"] = "àáâäãåæ", ["e"] = "èéêëē", ["i"] = "ìíîï", ["o"] = "òóôöõøœ", ["u"] = "ùúûü", ["c"] = "ç", ["n"] = "ñ",
        ["y"] = "ýÿ", ["s"] = "ß", ["?"] = "¿", ["!"] = "¡", ["."] = "…", ["-"] = "–—", ["$"] = "€£¥¢", ["'"] = "’‘", ["\""] = "«»“”",
    };

    const double U = 54, G = 6, KH = 46, Pad = 18, Head = 44, Foot = 40, SKH = KH * 0.78;
    static readonly double RowW = 12 * U + 11 * G;

    readonly App app;
    readonly WindowsDesktop typing;
    readonly Canvas canvas = new();
    readonly DispatcherTimer holdTimer = new() { Interval = TimeSpan.FromMilliseconds(430) };
    readonly DispatcherTimer flashTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    readonly List<List<Cell>> keys = [];
    string layout = "abc", shift = "off";
    KeyboardLanguage lang = KeyboardLayouts.Get(KeyboardLayouts.Current());
    Key[][] rows = [];
    readonly DispatcherTimer langWatch = new() { Interval = TimeSpan.FromMilliseconds(700) };
    nint seenLayout;   // the typed-in window's layout when we last looked
    (int R, int C) sel = (3, 4);
    (int R, int C)? flash;
    (int R, int C, string[] Choices)? hold;   // type button held on a key with accents
    Picker? picker;
    bool mouseHold, overClose;
    (int X, int Y)? dragFrom, userPos;
    Rect closeBox;

    public bool IsOpen { get; private set; }

    public ControllerKeyboard(App app, WindowsDesktop typing) : base(clickThrough: false)
    {
        this.app = app;
        this.typing = typing;
        canvas.Width = RowW + 2 * Pad;
        canvas.Height = Head + SKH + 5 * KH + 5 * G + Foot + Pad;
        var frame = new Border
        {
            CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Child = canvas, Margin = new Thickness(16),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.4 },
            LayoutTransform = new ScaleTransform(Scale, Scale),
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Bg");
        frame.SetResourceReference(Border.BorderBrushProperty, "Border");
        Content = frame;
        Title = "Controller keyboard";
        holdTimer.Tick += (_, _) => OpenPicker();
        langWatch.Tick += (_, _) =>
        {
            // follow a language switch made with Win+Space or the taskbar while the keyboard is open
            // (only a real change: an app that ignores our switch request mustn't undo the language key)
            nint now = KeyboardLayouts.Current();
            if (now == 0 || now == seenLayout || hold is not null || picker is not null)
                return;
            seenLayout = now;
            if (now != lang.Hkl)
            {
                UseLanguage(KeyboardLayouts.Get(now));
                Draw();
            }
        };
        flashTimer.Tick += (_, _) =>
        {
            flashTimer.Stop();
            flash = null;
            if (IsOpen) Draw();
        };
        canvas.MouseLeftButtonDown += OnMouseDown;
        canvas.MouseLeftButtonUp += OnMouseUp;
        canvas.MouseMove += OnMouseMoved;
        canvas.Background = Brushes.Transparent;
    }

    Key[][] Rows => rows;

    /// <summary>What a key types right now (Shift, Caps lock and the keyboard language included).</summary>
    string Shown(Key k)
    {
        if (k.Kind != "char")
            return k.Label;
        string up = k.Shifted ?? k.Label.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
        return shift switch
        {
            "once" => up,
            "caps" => char.IsLetter(k.Label[0]) ? up : k.Label,
            _ => k.Label,
        };
    }

    void UseLanguage(KeyboardLanguage l)
    {
        lang = l;
        rows = BuildRows();
        int r = Math.Min(sel.R, rows.Length - 1);
        sel = (r, Math.Min(sel.C, rows[r].Length - 1));
    }

    // ---------------- open / close ----------------
    public void ShowKeyboard()
    {
        ResetHold();
        (layout, shift, sel) = ("abc", "off", (3, 4));
        nint current = seenLayout = KeyboardLayouts.Current();
        UseLanguage(current != 0 ? KeyboardLayouts.Get(current) : lang);
        IsOpen = true;
        langWatch.Start();
        Draw();
        Prepare();
        if (userPos is { } p)
            CenterOn(p.X, p.Y);
        else
        {
            var (x, y) = CursorPos();
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(x, y)).WorkingArea;
            NativeMethods.GetWindowRect(Handle, out var r);
            CenterOn(area.Left + area.Width / 2, area.Bottom - (r.Bottom - r.Top) / 2 - 12);
        }
        FadeIn(1.0, 120);
    }

    public void Dismiss()
    {
        ResetHold();
        IsOpen = false;
        langWatch.Stop();
        mouseHold = false;
        dragFrom = null;
        FadeOut(120);
    }

    void ResetHold()
    {
        holdTimer.Stop();
        hold = null;
        picker = null;
    }

    // ---------------- drawing ----------------
    void Draw()
    {
        canvas.Children.Clear();
        keys.Clear();
        double mid = Head / 2 + 2;
        Put(Text("", 15, "Accent", icon: true), Pad, mid, left: true);
        Put(Text("Keyboard", 13, "Text", bold: true), Pad + 28, mid, left: true);
        string state = lang.Name;
        if (layout == "sym")
            state += " · Symbols";
        state += shift switch { "once" => " · Shift", "caps" => " · Caps lock", _ => "" };
        Put(Text(state, 11, "Accent", bold: true), Pad + 112, mid, left: true);
        double cx = canvas.Width - Pad - 10;
        var st = app.Status;
        string typeBtn = (Actions.KeyboardRoles.GetValueOrDefault(st.Profile ?? "xinput") ?? new Dictionary<string, string>())
            .Where(kv => kv.Value == "press").Select(kv => Actions.ShortLabel(st.Profile ?? "xinput", kv.Key, st.Style)).FirstOrDefault() ?? "A";
        var hint = Text($"hold {typeBtn} on a key with a dot for accents   ·   drag here to move", 10, "Muted");
        hint.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Put(hint, cx - 30 - hint.DesiredSize.Width, mid, left: true);
        closeBox = new Rect(cx - 16, Head / 2 - 14, 32, 32);
        Put(Text("", 12, overClose ? "Text" : "Muted", icon: true), cx, mid);

        double y = Head;
        for (int r = 0; r < Rows.Length; r++)
        {
            var row = Rows[r];
            var widths = row.Select(k => k.Units * U + (k.Units - 1) * G).ToArray();
            double x = Pad + (RowW - (widths.Sum() + (row.Length - 1) * G)) / 2, kh = r == 0 ? SKH : KH;
            var cells = new List<Cell>();
            for (int c = 0; c < row.Length; c++)
            {
                var k = row[c];
                var box = new Rect(x, y, widths[c], kh);
                bool activeMod = (k.Kind == "shift" && shift != "off") || (k.Kind == "symbols" && layout == "sym");
                var (fill, fg) = flash == (r, c) ? ("AccentHi", "OnAccent")
                    : sel == (r, c) ? ("Accent", "OnAccent")
                    : activeMod ? ("AccentBg", "Accent")
                    : (k.Kind == "char" ? "Panel2" : "Body", "Text");
                var cell = new Border { Width = box.Width, Height = box.Height, CornerRadius = new CornerRadius(8), IsHitTestVisible = false };
                cell.SetResourceReference(Border.BackgroundProperty, fill);
                Canvas.SetLeft(cell, box.X);
                Canvas.SetTop(cell, box.Y);
                canvas.Children.Add(cell);
                string text = k.Kind == "shift" && shift == "caps" ? "CAPS" : Shown(k);
                bool icon = text.Length == 1 && text[0] >= '' && text[0] <= '';
                if (k.Kind == "space")
                {
                    var bar = new Border { Width = box.Width * 0.4, Height = 2, IsHitTestVisible = false };
                    bar.SetResourceReference(Border.BackgroundProperty, fg);
                    Canvas.SetLeft(bar, box.X + box.Width * 0.3);
                    Canvas.SetTop(bar, box.Bottom - 14);
                    canvas.Children.Add(bar);
                }
                else if (k.Kind == "lang")   // globe + language code, e.g. "EN"
                {
                    var globe = Text("", 13, fg, icon: true);
                    var code = Text(text, 12, fg, bold: true);
                    globe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    code.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    double w = globe.DesiredSize.Width + 6 + code.DesiredSize.Width, x0 = box.X + (box.Width - w) / 2;
                    Put(globe, x0, box.Y + box.Height / 2, left: true);
                    Put(code, x0 + globe.DesiredSize.Width + 6, box.Y + box.Height / 2, left: true);
                }
                else
                    Put(Text(text, icon ? 14 : k.Kind == "char" ? 16 : k.Kind == "combo" ? 11 : 12, fg, icon, bold: !icon), box.X + box.Width / 2, box.Y + box.Height / 2);
                if (k.Kind == "char" && Accents.ContainsKey(k.Label.ToLowerInvariant()))   // a dot: has accents
                {
                    var dot = new System.Windows.Shapes.Ellipse { Width = 4.4, Height = 4.4, IsHitTestVisible = false };
                    dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, fg == "OnAccent" ? "OnAccent" : "Muted");
                    Canvas.SetLeft(dot, box.Right - 11.2);
                    Canvas.SetTop(dot, box.Top + 5.8);
                    canvas.Children.Add(dot);
                }
                cells.Add(new Cell(box, k));
                x += widths[c] + G;
            }
            keys.Add(cells);
            y += kh + G;
        }
        if (picker is not null)
            DrawPicker();
        DrawLegend();
    }

    void Put(TextBlock t, double x, double y, bool left = false)
    {
        t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(t, left ? x : x - t.DesiredSize.Width / 2);
        Canvas.SetTop(t, y - t.DesiredSize.Height / 2);
        canvas.Children.Add(t);
    }

    /// <summary>Which controller button does what, with the names printed on this controller.</summary>
    void DrawLegend()
    {
        var st = app.Status;
        string profile = st.Profile ?? "xinput", style = st.Style;
        var roles = Actions.KeyboardRoles.GetValueOrDefault(profile) ?? new Dictionary<string, string>();
        string Btn(string role) => string.Join(" ", roles.Where(kv => kv.Value == role).Select(kv => Actions.ShortLabel(profile, kv.Key, style)).Take(1));
        string closeId = app.Cfg.Mapping(profile, st.AppProfile).FirstOrDefault(kv => kv.Value == "keyboard").Key ?? roles.FirstOrDefault(kv => kv.Value == "close").Key ?? "";
        var items = new List<(string, string)>
        {
            (Btn("press"), "Type"), (Btn("backspace"), "Delete"), (Btn("space"), "Space"), (Btn("shift"), "Shift"),
            (Btn("symbols"), "123"), ($"{Btn("caret_left")} {Btn("caret_right")}".Trim(), "Move caret"), (Btn("enter"), "Enter"),
            (closeId.Length > 0 ? Actions.ShortLabel(profile, closeId, style) : "", "Close"),
            (app.Cfg.SwapSticks ? "L-stick" : "R-stick", "Mouse"),
        };
        double x = Pad, y = canvas.Height - Foot / 2 - 4;
        foreach (var (btn, what) in items.Where(i => i.Item1.Length > 0))
        {
            var b = Text(btn, 10, "Accent", bold: true);
            b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var chip = new Border { Width = b.DesiredSize.Width + 12, Height = 18, CornerRadius = new CornerRadius(6), IsHitTestVisible = false };
            chip.SetResourceReference(Border.BackgroundProperty, "Panel2");
            Canvas.SetLeft(chip, x);
            Canvas.SetTop(chip, y - 9);
            canvas.Children.Add(chip);
            Put(b, x + 6 + b.DesiredSize.Width / 2, y);
            x += b.DesiredSize.Width + 16;
            var w = Text(what, 10, "Muted");
            Put(w, x, y, left: true);
            x += w.DesiredSize.Width + 12;
        }
    }

    // ---------------- accent picker ----------------
    string[]? AccentsFor(Key k)
    {
        if (k.Kind != "char" || !Accents.TryGetValue(k.Label.ToLowerInvariant(), out var acc))
            return null;
        bool up = Shown(k) != k.Label && char.IsLetter(k.Label[0]);
        return [Shown(k), .. acc.Select(a => up && a != 'ß' ? char.ToUpperInvariant(a).ToString() : a.ToString())];
    }

    void DrawPicker()
    {
        var p = picker!;
        var kb = keys[p.Pos.R][p.Pos.C].Box;
        int n = p.Choices.Length;
        double cw = U * 0.92, gap = 4, pad = 6, pw = n * cw + (n - 1) * gap + 2 * pad, ph = KH + 2 * pad;
        double px = Math.Max(Pad / 2, Math.Min(kb.X + kb.Width / 2 - pw / 2, canvas.Width - Pad / 2 - pw)), py = Math.Max(4, kb.Y - ph - 4);
        var outline = new Border { Width = pw + 4, Height = ph + 4, CornerRadius = new CornerRadius(14), IsHitTestVisible = false };
        outline.SetResourceReference(Border.BackgroundProperty, "Accent");
        Canvas.SetLeft(outline, px - 2);
        Canvas.SetTop(outline, py - 2);
        canvas.Children.Add(outline);
        var back = new Border { Width = pw, Height = ph, CornerRadius = new CornerRadius(12), IsHitTestVisible = false };
        back.SetResourceReference(Border.BackgroundProperty, "Bg");
        Canvas.SetLeft(back, px);
        Canvas.SetTop(back, py);
        canvas.Children.Add(back);
        p.Cells.Clear();
        for (int i = 0; i < n; i++)
        {
            var box = new Rect(px + pad + i * (cw + gap), py + pad, cw, KH);
            bool on = i == p.Sel;
            var cell = new Border { Width = box.Width, Height = box.Height, CornerRadius = new CornerRadius(8), IsHitTestVisible = false };
            cell.SetResourceReference(Border.BackgroundProperty, on ? "Accent" : "Panel2");
            Canvas.SetLeft(cell, box.X);
            Canvas.SetTop(cell, box.Y);
            canvas.Children.Add(cell);
            Put(Text(p.Choices[i], 17, on ? "OnAccent" : "Text", bold: true), box.X + box.Width / 2, box.Y + box.Height / 2);
            p.Cells.Add(box);
        }
    }

    int? PickerHit(Point pt)
    {
        if (picker is null)
            return null;
        int i = picker.Cells.FindIndex(c => c.Contains(pt));
        return i < 0 ? null : i;
    }

    void OpenPicker()
    {
        holdTimer.Stop();
        if (hold is not { } h || !IsOpen)
            return;
        picker = new Picker { Pos = (h.R, h.C), Choices = h.Choices };
        flash = null;
        Draw();
        app.Engine.Send(new BuzzCommand("menu", RumbleCategory.Nav));
    }

    void TypeChoice(string text, (int, int) pos)
    {
        typing.TypeText(text);
        if (shift == "once")
            shift = "off";
        Flash(pos);
    }

    void Choose(int i)
    {
        var p = picker!;
        picker = null;
        hold = null;
        TypeChoice(p.Choices[i], p.Pos);
    }

    bool CancelPicker()
    {
        if (picker is null && hold is null)
            return false;
        ResetHold();
        Draw();
        return true;
    }

    // ---------------- controller ----------------
    /// <summary>Type button pressed: type now, or - on a key with accents - wait to see if it's a long press.</summary>
    public void PressDown()
    {
        if (picker is not null)
        {
            Choose(picker.Sel);
            return;
        }
        var choices = AccentsFor(keys[sel.R][sel.C].Key);
        if (choices is null)
        {
            PressSelected();
            return;
        }
        hold = (sel.R, sel.C, choices);
        holdTimer.Stop();
        holdTimer.Start();
        flash = sel;
        Draw();
    }

    public void PressUp()
    {
        if (holdTimer.IsEnabled && hold is { } h)   // a short press: the plain character
        {
            holdTimer.Stop();
            hold = null;
            flash = null;
            TypeChoice(h.Choices[0], (h.R, h.C));
        }
        else if (picker is not null && hold is not null)   // let go after the picker opened: type what's selected
            Choose(picker.Sel);
    }

    public void PressRepeat()
    {
        if (hold is not null || picker is not null)
            return;
        if (keys[sel.R][sel.C].Key.Kind is not ("shift" or "symbols"))
            PressSelected();
    }

    public void Move(int dx, int dy)
    {
        if (picker is not null)
        {
            if (dx != 0)
            {
                picker.Sel = Math.Clamp(picker.Sel + dx, 0, picker.Choices.Length - 1);
                Draw();
            }
            return;
        }
        if (hold is not null)
            return;
        var (r, c) = sel;
        if (dy != 0)
        {
            var cur = keys[r][c].Box;
            double cx = cur.X + cur.Width / 2;
            r = Math.Clamp(r + dy, 0, keys.Count - 1);
            c = Enumerable.Range(0, keys[r].Count).MinBy(i => Math.Abs(keys[r][i].Box.X + keys[r][i].Box.Width / 2 - cx));
        }
        else
            c = Math.Clamp(c + dx, 0, keys[r].Count - 1);
        sel = (r, c);
        Draw();
    }

    /// <summary>A controller shortcut (delete, space, enter, shift, symbols, caret).</summary>
    public void Do(string kind)
    {
        if (CancelPicker() && kind == "back")
            return;   // B closes the accent picker without deleting anything
        Activate(kind, null, Find(kind));
    }

    (int, int)? Find(string kind)
    {
        for (int r = 0; r < keys.Count; r++)
            for (int c = 0; c < keys[r].Count; c++)
                if (keys[r][c].Key.Kind == kind)
                    return (r, c);
        return null;
    }

    void PressSelected()
    {
        var k = keys[sel.R][sel.C].Key;
        Activate(k.Kind, k.Kind == "char" ? Shown(k) : k.Label, sel);
    }

    void Activate(string kind, string? value, (int, int)? pos)
    {
        switch (kind)
        {
            case "char":
                typing.TypeText(value!);
                if (shift == "once")
                    shift = "off";
                break;
            case "combo": typing.Tap(Combos[value!]); break;
            case "space": typing.TypeText(" "); break;
            case "back": typing.Tap([0x08]); break;
            case "enter": typing.Tap([0x0D]); break;
            case "left": typing.Tap([0x25]); break;
            case "right": typing.Tap([0x27]); break;
            case "shift": shift = shift switch { "off" => "once", "once" => "caps", _ => "off" }; break;
            case "symbols":
                layout = layout == "abc" ? "sym" : "abc";
                UseLanguage(lang);
                break;
            case "lang":
                NextLanguage();
                break;
        }
        Flash(pos);
    }

#if DEBUG
    /// <summary>Development only: shows another installed language without switching any window.</summary>
    internal void PreviewLanguage(nint hkl)
    {
        UseLanguage(KeyboardLayouts.Get(hkl));
        Draw();
    }
#endif

    void NextLanguage()
    {
        var all = KeyboardLayouts.Installed();
        if (all.Count < 2)
        {
            app.Notify("Only one keyboard language is installed - add more in Windows Settings > Time & language", Tone.Info, important: true);
            return;
        }
        int i = all.ToList().FindIndex(l => l.Hkl == lang.Hkl);
        var next = all[(i + 1) % all.Count];
        seenLayout = KeyboardLayouts.Current();
        UseLanguage(next);
        KeyboardLayouts.SwitchForegroundTo(next.Hkl);   // the app being typed in follows, like Win+Space
        app.Engine.Send(new BuzzCommand("tick", RumbleCategory.Nav));
    }

    void Flash((int, int)? pos)
    {
        flash = pos;
        Draw();
        if (pos is not null)
        {
            flashTimer.Stop();
            flashTimer.Start();
        }
    }

    // ---------------- mouse ----------------
    (int R, int C)? Hit(Point pt)
    {
        for (int r = 0; r < keys.Count; r++)
            for (int c = 0; c < keys[r].Count; c++)
                if (keys[r][c].Box.Contains(pt))
                    return (r, c);
        return null;
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(canvas);
        if (closeBox.Contains(pt))
        {
            app.Engine.Send(new KeyboardToggleCommand());
            return;
        }
        if (picker is not null)
        {
            if (PickerHit(pt) is { } i)
            {
                Choose(i);
                return;
            }
            CancelPicker();   // clicking anywhere else closes the picker
        }
        if (Hit(pt) is { } hit)
        {
            sel = hit;
            mouseHold = true;
            canvas.CaptureMouse();
            PressDown();
        }
        else if (pt.Y < Head)
        {
            NativeMethods.GetWindowRect(Handle, out var r);
            var (cx, cy) = CursorPos();
            dragFrom = (cx - r.Left, cy - r.Top);
            canvas.CaptureMouse();
        }
    }

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        canvas.ReleaseMouseCapture();
        dragFrom = null;
        if (!mouseHold)
            return;
        mouseHold = false;
        if (holdTimer.IsEnabled)
            PressUp();
        else if (picker is not null && hold is not null)
        {
            hold = null;
            if (PickerHit(e.GetPosition(canvas)) is { } i)
                Choose(i);
            // otherwise the picker stays open until a choice (or anything else) is clicked
        }
    }

    void OnMouseMoved(object sender, MouseEventArgs e)
    {
        var pt = e.GetPosition(canvas);
        if (dragFrom is { } d)
        {
            var (cx, cy) = CursorPos();
            int left = cx - d.X, top = cy - d.Y;
            NativeMethods.SetWindowPos(Handle, -1, left, top, 0, 0, 0x0001 | 0x0010);
            NativeMethods.GetWindowRect(Handle, out var r);
            userPos = (left + (r.Right - r.Left) / 2, top + (r.Bottom - r.Top) / 2);
            return;
        }
        if (PickerHit(pt) is { } i && i != picker!.Sel)
        {
            picker.Sel = i;
            Draw();
        }
        bool close = closeBox.Contains(pt);
        if (close != overClose)
        {
            overClose = close;
            Draw();
        }
        canvas.Cursor = close || Hit(pt) is not null || PickerHit(pt) is not null ? Cursors.Hand : pt.Y < Head ? Cursors.SizeAll : null;
    }
}
