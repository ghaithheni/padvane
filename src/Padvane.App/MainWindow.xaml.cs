using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Padvane.Core;

namespace Padvane.App;

public partial class MainWindow : Window
{
    static readonly (string Name, string Glyph, string Title, string Sub)[] Tabs =
    [
        ("Home", "\uE80F", "Your controller", ""),
        ("Movement", "\uE962", "Movement", "How the cursor and scrolling feel."),
        ("Buttons", "\uE7FC", "Buttons", "Choose what each button does, and what the quick menu holds."),
        ("Profiles", "\uE71D", "Profiles", "Layouts that switch on by themselves while certain apps are in front."),
        ("Controller", "\uE772", "Controller", "Connection, vibration and the on-screen overlay."),
        ("Appearance", "\uE790", "Appearance", "Theme, colour and text size."),
        ("Options", "\uE713", "Options", "Startup, admin rights, updates, backups and help."),
    ];

    readonly App app;
    readonly Settings cfg;
    readonly ControllerView view = new();
    readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Dictionary<string, RadioButton> tabs = [];
    readonly Dictionary<string, FrameworkElement> pages = [];
    string current = "Home";
    readonly ControllerMap homeMap;
    readonly TextBlock Info = new() { TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560, Margin = new Thickness(0, 6, 0, 0) };

    // Buttons tab
    readonly Dictionary<string, (Border Row, ComboBox Combo)> rows = [];
    string? rowsKey;
    IReadOnlyList<string> rowIds = [];
    string rowsProfile = "xinput", style = "xbox";
    Button? listenBtn;
    readonly DispatcherTimer listenTimeout = new() { Interval = TimeSpan.FromSeconds(8) };
    bool listening;

    public MainWindow(App app)
    {
        this.app = app;
        cfg = app.Cfg;
        InitializeComponent();
        ApplyScale();
        RestoreGeometry();

        homeMap = new ControllerMap(view);
        homeMap.ButtonClicked += id => { ShowTab("Buttons"); FocusRow(id, open: true); };
        view.HoverChanged += UpdateInfo;
        view.ButtonClicked += id => { ShowTab("Buttons"); FocusRow(id, open: true); };
        PauseBtn.Click += (_, _) => app.Engine.Send(new ToggleCommand());

        for (int i = 0; i < Tabs.Length; i++)
        {
            var (name, glyph, _, _) = Tabs[i];
            var tab = new RadioButton { Content = name, Tag = glyph, Style = (Style)FindResource("NavItem"), GroupName = "tabs", ToolTip = $"{name}  (Ctrl+{i + 1})" };
            tab.Checked += (_, _) => ShowTab(name);
            TabBar.Children.Add(tab);
            tabs[name] = tab;
        }
        BuildPages();
        PageSurface.SizeChanged += (_, _) => Reflow();
        BuildSearch();
        PreviewKeyDown += OnShortcut;
        InitSnack();
        ShowTab(current);
        OnStatus(app.Status);
        InitNotices();

        app.StatusChanged += OnStatus;
        app.Captured += OnCaptured;
        app.DetailsReady += OnDetails;
        listenTimeout.Tick += (_, _) => EndListen();
        liveTimer.Tick += (_, _) => LiveTick();
        Theme.Changed += () => NativeMethods.DarkTitleBar(new WindowInteropHelper(this).Handle, Theme.Dark);
        if (NativeMethods.MicaSupported)
        {
            // Windows 11: the app draws into the title bar area over Mica; Windows still draws the caption buttons
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 46 * Math.Clamp(cfg.UiScale, 1.0, 1.5), GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6),
                UseAeroCaptionButtons = true, CornerRadius = new CornerRadius(0),
            });
        }
        else
            PageSurface.Margin = new Thickness(0, 12, 0, 0);   // the normal title bar sits above
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.DarkTitleBar(hwnd, Theme.Dark);
            if (NativeMethods.Mica(hwnd) && HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
            {
                Background = Brushes.Transparent;   // the rail and title area show the Mica material
                target.BackgroundColor = Colors.Transparent;
            }
        };
        // a window that draws its own title area hangs past the screen edges when maximised: pull the content in
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        IsVisibleChanged += (_, _) => { if (IsVisible) liveTimer.Start(); else liveTimer.Stop(); };
        Closing += (_, e) =>
        {
            if (app.Exiting)
                return;   // quitting: close for real
            e.Cancel = true;   // closing the window keeps the app running in the tray
            Remember();
            Hide();
            EndListen();
            if (!cfg.TrayHintShown)
            {
                cfg.TrayHintShown = true;
                app.SaveSoon();
                app.Notify("Still running - find it in the system tray", Tone.Info, important: true);
            }
        };
    }

    // ---------------- window ----------------
    public void ShowFront()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    void ApplyScale()
    {
        double s = Math.Clamp(cfg.UiScale, 1.0, 1.5);
        Root.LayoutTransform = s == 1.0 ? Transform.Identity : new ScaleTransform(s, s);
        // never bigger than the screen: large text on a small, high-DPI laptop must still fit
        var work = SystemParameters.WorkArea;
        MinWidth = Math.Min(900 * s, work.Width);
        MinHeight = Math.Min(680 * s, work.Height);
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } chrome)
            chrome.CaptionHeight = 46 * s;
        if (Width < MinWidth) Width = MinWidth;
        if (Height < MinHeight) Height = MinHeight;
    }

    void RestoreGeometry()
    {
        // "WxH+X+Y", only used when it still fits on the current screens
        var parts = cfg.Geometry?.Split('+');
        if (parts is not { Length: 3 } || parts[0].Split('x') is not { Length: 2 } size)
            return;
        static bool Num(string t, out double v) => double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v);
        if (!Num(size[0], out var w) || !Num(size[1], out var h) || !Num(parts[1], out var x) || !Num(parts[2], out var y))
            return;
        if (x < SystemParameters.VirtualScreenLeft - 50 || y < SystemParameters.VirtualScreenTop - 10 ||
            x > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 ||
            y > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
            return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top, Width, Height) = (x, y, Math.Max(w, MinWidth), Math.Max(h, MinHeight));
    }

    public void Remember()
    {
        if (WindowState == WindowState.Normal && IsVisible)
        {
            cfg.Geometry = FormattableString.Invariant($"{Width:0}x{Height:0}+{Left:0}+{Top:0}");
            app.SaveSoon();
        }
    }

    // ---------------- status ----------------
    void OnStatus(EngineStatus st)
    {
        bool effective = st.Enabled && !st.AutoPaused;
        var prof = cfg.FindAppProfile(st.AppProfile);
        string kind = st.Kind + (st.Recognized ? "" : "\nNeeds a one-time setup") + (prof is null ? "" : $"\nUsing the {prof.Name} profile");
        if (!st.Connected)
        {
            SetPill("No controller", "Muted");
            Sub.Text = "Plug one in or pair it over Bluetooth - it's picked up automatically.";
        }
        else if (st.AutoPaused)
        {
            SetPill("Paused for a fullscreen app", "Warn");
            Sub.Text = kind;
        }
        else if (st.Enabled)
        {
            SetPill("Active", "Accent");
            Sub.Text = kind;
        }
        else
        {
            SetPill("Paused", "Warn");
            Sub.Text = kind;
        }
        PauseBtn.Content = effective ? "Pause" : "Resume";
        PauseBtn.IsEnabled = st.Connected;
        UpdateChip(st);

        string profile = st.Connected ? st.Profile ?? "xinput" : view.Profile ?? "xinput";
        if (st.Connected)
            style = st.Style;
        var ids = st.Connected ? st.Buttons : DefaultIds(profile);
        string key = $"{profile}|{style}|{string.Join(",", ids)}";
        if (key != rowsKey)
        {
            view.Build(profile, style, ids);
            BuildRows(profile, ids);
            rowsKey = key;
        }
        RefreshTips();
        RefreshControllerPage();
        UpdateInfo();
        RefreshHomeActions(st);
        if (driftRun is null)
            ShowDrift();   // connected or not changes what the drift check offers
        if (current == "Home")
            PageSub.Text = HomeSub(st);
        if (tourActive)
            RefreshTour();
        if (current == "Profiles" && (st.Connected ? st.AppProfile : null) != shownActive)
            RefreshProfileList();
        if (!st.Connected)
            EndListen();
    }

    static IReadOnlyList<string> DefaultIds(string profile) =>
        profile == "xinput"
            ? ["A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS", "Up", "Down", "Left", "Right"]
            : [.. Enumerable.Range(1, 14).Select(i => i.ToString()), "Up", "Down", "Left", "Right"];

    void SetPill(string text, string color)
    {
        PillText.Text = text;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, color);
    }

    void UpdateChip(EngineStatus st)
    {
        string? link = st.Connected ? st.Link : null, batt = st.Connected ? st.Battery : null;
        if (batt == "wired")
            (link, batt) = (link ?? "usb", null);
        ChipLinkIcon.Text = link switch { "bluetooth" => "", "wireless" => "", _ => "" };
        ChipLink.Text = link switch { "bluetooth" => "Bluetooth", "wireless" => "Wireless", _ => "USB" };
        ChipLinkIcon.Visibility = ChipLink.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
        if (batt is not null)
        {
            ChipBattIcon.Text = batt switch { "full" => "", "medium" => "", "low" => "", _ => "" };
            ChipBatt.Text = char.ToUpper(batt[0]) + batt[1..];
            string col = batt == "empty" ? "Danger" : batt == "low" ? "Warn" : "Text";
            ChipBatt.SetResourceReference(TextBlock.ForegroundProperty, col);
            ChipBattIcon.SetResourceReference(TextBlock.ForegroundProperty, batt is "low" or "empty" ? col : "Muted");
            ChipBattIcon.Margin = new Thickness(link is null ? 0 : 14, 0, 0, 0);
        }
        ChipBattIcon.Visibility = ChipBatt.Visibility = batt is null ? Visibility.Collapsed : Visibility.Visible;
        Chip.Visibility = link is null && batt is null ? Visibility.Collapsed : Visibility.Visible;
    }

    void LiveTick()
    {
        if (WindowState == WindowState.Minimized)
            return;
        var live = app.Engine.Live;
        var st = app.Status;
        view.Refresh(live, st.Enabled && !st.AutoPaused, cfg.Deadzone / 100.0, cfg.SwapSticks);
        TourWatch(live, st);
        if (current == "Home")
            homeMap.Refresh(live, cfg.Deadzone / 100.0, cfg.SwapSticks);
        if (current == "Controller")
            DriftTick(live);
        if (current == "Buttons")
            foreach (var (id, (row, _)) in rows)
                row.SetResourceReference(Border.BackgroundProperty, live.Pressed(id) ? "AccentBg" : "Tile");
    }

    void UpdateInfo()
    {
        var st = app.Status;
        string profile = view.Profile ?? "xinput";
        if (view.Hovered is { } id)
        {
            var map = cfg.Mapping(profile, st.AppProfile);
            Info.Text = $"{Actions.ButtonLabel(profile, id, style)}: {Actions.Label.GetValueOrDefault(map.GetValueOrDefault(id, "none"), "?")}. Click it to change it.";
        }
        else
            Info.Text = st.Connected && !st.Recognized
                ? "This controller is new to Padvane. Set it up once on the Controller page so every button works as labelled."
                : st.Connected
                ? "Press a button to see its label light up. Click a label to change what it does."
                : "These are the buttons of a typical controller. Plug yours in to see its own layout.";
    }

    /// <summary>Redraws the labels on the Home picture (and anything else that names what buttons do).</summary>
    void RefreshTips() => homeMap.Update(cfg, view.Profile ?? "xinput", style, app.Status.AppProfile);

    static string HomeSub(EngineStatus st)
    {
        if (!st.Connected)
            return "No controller connected yet.";
        string link = st.Link switch { "bluetooth" => " over Bluetooth", "wireless" => " wirelessly", "usb" => " by USB", _ => "" };
        string state = st.AutoPaused ? "Paused while a fullscreen app is in front." : st.Enabled ? "It's moving the mouse." : "Mouse control is paused.";
        return $"{st.Kind} is connected{link}. {state}";
    }

    readonly StackPanel homeActions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0) };
    string? homeActionsKey;

    /// <summary>Home always offers the one next step that fits: connect, set up, or resume.</summary>
    void RefreshHomeActions(EngineStatus st)
    {
        string key = !st.Connected ? "none" : !st.Recognized ? "setup" : st.AutoPaused ? "auto" : !st.Enabled ? "paused" : "ok";
        if (key == homeActionsKey)
            return;
        homeActionsKey = key;
        homeActions.Children.Clear();
        void Add(Button b) { b.Margin = new Thickness(0, 0, 8, 0); homeActions.Children.Add(b); }
        switch (key)
        {
            case "none":
                Add(Btn("Controller not showing up?", () => ShowTab("Controller")));
                break;
            case "setup":
                Add(Btn("Set up this controller", OpenSetup, primary: true));
                break;
            case "paused":
                Add(Btn("Resume mouse control", () => app.Engine.Send(new ToggleCommand()), primary: true));
                break;
        }
        homeActions.Visibility = homeActions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    FrameworkElement BuildHome()
    {
        // the picture grows with the window (both ways), the hint stays under it
        var p = new Grid { Margin = new Thickness(0, 8, 18, 22) };
        // these live for the whole session: take them off the previous Home before reusing them
        foreach (var kept in new FrameworkElement[] { homeActions, homeMap, Info })
            if (kept.Parent is Panel old)
                old.Children.Remove(kept);
        p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        p.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        p.Children.Add(homeActions);   // the next step sits right under the status line it answers
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(stack, 1);
        stack.Children.Add(homeMap);
        Info.Style = (Style)FindResource("Small");
        Info.FontSize = 13.5;
        Info.TextAlignment = TextAlignment.Center;
        Info.Margin = new Thickness(0, 14, 0, 0);
        stack.Children.Add(Info);
        p.Children.Add(stack);
        p.SizeChanged += (_, _) => homeMap.MaxHeight = Math.Max(220, p.ActualHeight - 50 - homeActions.ActualHeight);   // fit the height as well as the width
        RefreshTips();
        return p;
    }

    // ---------------- pages ----------------
    void ShowTab(string name)
    {
        current = name;
        if (tabs[name].IsChecked != true)
            tabs[name].IsChecked = true;
        Page.Content = pages[name];
        if (SystemParameters.ClientAreaAnimation && IsLoaded)   // a short settle-in, off when Windows animations are off
        {
            var ease = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            Page.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease });
            PageShift.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
        var tab = Tabs.First(t => t.Name == name);
        PageTitle.Text = tab.Title;
        PageSub.Text = name == "Home" ? HomeSub(app.Status) : tab.Sub;
        if (name != "Buttons")
            EndListen();
        if (name == "Controller")
            RefreshControllerPage();
        if (name == "Profiles")
            RefreshProfiles();
        if (name == "Buttons")
            FillEditBox();
    }

    void BuildPages()
    {
        searchIndex.Clear();
        FrameworkElement Build(string name, Func<FrameworkElement> make)
        {
            buildingPage = name;   // settings made now are found on this page
            try { return make(); }
            finally { buildingPage = ""; }
        }
        pages["Home"] = Build("Home", BuildHome);
        pages["Movement"] = Build("Movement", BuildMovement);
        pages["Buttons"] = Build("Buttons", BuildButtons);
        pages["Profiles"] = Build("Profiles", BuildProfiles);
        pages["Controller"] = Build("Controller", BuildController);
        pages["Appearance"] = Build("Appearance", BuildAppearance);
        pages["Options"] = Build("Options", BuildOptions);
        foreach (var page in pages.Values)
            if (page is ScrollViewer { Content: Panel panel })
                GroupTiles(panel);
        Reflow();
    }

    // ---------------- undo ----------------
    readonly DispatcherTimer snackTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    Action? undo;

    /// <summary>
    /// Makes a change at once and offers Undo for a few seconds: no "are you sure?" dialogs, and a slip costs nothing.
    /// Undo puts back every setting except the ones that belong to Windows or the window itself.
    /// </summary>
    void Undoable(string done, Action change)
    {
        var before = SettingsStore.Clone(cfg);
        change();
        undo = () =>
        {
            ApplySettings(before, ["geometry", "last_update_check", "tray_hint_shown", "onboarded", "start_with_windows", "admin_mode"]);
            app.Engine.Send(new ReloadPadsCommand());   // button setups may have changed back
        };
        SnackText.Text = done;
        Snack.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
            Snack.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        snackTimer.Stop();
        snackTimer.Start();
    }

    void HideSnack()
    {
        snackTimer.Stop();
        Snack.Visibility = Visibility.Collapsed;
        undo = null;
    }

    void InitSnack()
    {
        snackTimer.Tick += (_, _) => HideSnack();
        SnackClose.Click += (_, _) => HideSnack();
        SnackUndo.Click += (_, _) =>
        {
            var u = undo;
            HideSnack();
            if (u is null)
                return;
            u();
            app.Notify("Undone", Tone.Info);
        };
        // keep it up while the pointer is on it, so it can't vanish under someone reaching for Undo
        Snack.MouseEnter += (_, _) => snackTimer.Stop();
        Snack.MouseLeave += (_, _) => { if (Snack.IsVisible) snackTimer.Start(); };
    }

    const double ColumnMax = 1080;   // a comfortable reading width; wider windows centre the column

    /// <summary>
    /// Keeps title, notices and content in one column that is centred once the window is wider than it needs,
    /// while each page's scrollbar stays at the window edge.
    /// </summary>
    void Reflow()
    {
        double avail = PageSurface.ActualWidth - 40 - 18;
        double extra = avail > ColumnMax ? Math.Floor((avail - ColumnMax) / 2) : 0;
        Column.Margin = new Thickness(40 + extra, Column.Margin.Top, 0, 0);
        PageHead.Margin = new Thickness(0, 0, 18 + extra, 0);
        NoticeBar.Margin = new Thickness(0, NoticeBar.Margin.Top, 18 + extra, 0);
        foreach (var page in pages.Values)
        {
            if (page is ScrollViewer { Content: FrameworkElement inner })
                inner.Margin = new Thickness(inner.Margin.Left, inner.Margin.Top, 18 + extra, inner.Margin.Bottom);
            else
                page.Margin = new Thickness(0, 0, extra, 0);
        }
    }

    /// <summary>A settings row: one tile of a group.</summary>
    static Border Tile(UIElement content, Thickness? padding = null)
    {
        var b = new Border { Tag = "tile", Padding = padding ?? new Thickness(18, 13, 16, 13), Child = content };
        b.SetResourceReference(Border.BackgroundProperty, "Tile");
        return b;
    }

    /// <summary>Joins neighbouring tiles into one rounded group with hairline gaps between them.</summary>
    static void GroupTiles(Panel panel)
    {
        var kids = panel.Children.OfType<FrameworkElement>().ToList();
        for (int i = 0; i < kids.Count; i++)
        {
            if (kids[i] is not Border { Tag: "tile" } t)
                continue;
            bool prev = i > 0 && kids[i - 1] is Border { Tag: "tile" };
            bool next = i + 1 < kids.Count && kids[i + 1] is Border { Tag: "tile" };
            const double r = 10;
            t.CornerRadius = new CornerRadius(prev ? 0 : r, prev ? 0 : r, next ? 0 : r, next ? 0 : r);
            t.Margin = new Thickness(0, 0, 0, next ? 1.5 : 0);
        }
    }

    static ScrollViewer Scroll(out StackPanel panel)
    {
        panel = new StackPanel { Margin = new Thickness(0, 0, 18, 28) };
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    TextBlock Section(Panel p, string text)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource("Section") };
        if (p.Children.Count == 0)
            t.Margin = new Thickness(2, 8, 0, 10);
        p.Children.Add(t);
        Index(text, null, t);
        return t;
    }

    TextBlock Note(Panel p, string text, Thickness? margin = null)
    {
        var t = new TextBlock { Text = text, Style = (Style)FindResource("Small"), Margin = margin ?? new Thickness(0, 0, 0, 6) };
        p.Children.Add(t);
        return t;
    }

    Button Btn(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text, Style = (Style)FindResource(primary ? "PrimaryBtn" : "Btn"), Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        if (text.Length > 3 && !text.StartsWith('+'))
            Index(text.TrimEnd('…', '.'), null, b);
        return b;
    }

    void SliderRow(Panel p, string title, double min, double max, double step, Func<double> get, Action<double> set,
                   Func<double, string> fmt, string hint)
    {
        var box = new StackPanel();
        var head = new DockPanel();
        var val = new TextBlock { FontWeight = FontWeights.SemiBold, Text = fmt(get()) };
        val.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(val, Dock.Right);
        head.Children.Add(val);
        head.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H") });
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = get(), TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 2, Margin = new Thickness(0, 4, 0, 2),
        };
        AutomationProps(slider, title);
        slider.ValueChanged += (_, e) =>
        {
            set(Math.Round(e.NewValue, 2));
            val.Text = fmt(e.NewValue);
            app.SaveSoon();
        };
        box.Children.Add(head);
        box.Children.Add(slider);
        box.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Small") });
        var sliderTile = Tile(box);
        Index(title, hint, sliderTile);
        p.Children.Add(sliderTile);
    }

    ToggleButton SwitchRow(Panel p, string title, string? desc, Func<bool> get, Action<bool> set)
    {
        var row = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var sw = new ToggleButton { Style = (Style)FindResource("Switch"), IsChecked = get(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        AutomationProps(sw, title);
        sw.Click += (_, _) =>
        {
            try
            {
                set(sw.IsChecked == true);
                app.SaveSoon();
            }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                sw.IsChecked = !sw.IsChecked;
                app.Notify($"Couldn't change that setting: {e.Message}", Tone.Off, important: true);
            }
        };
        DockPanel.SetDock(sw, Dock.Right);
        row.Children.Add(sw);
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H") });
        if (desc is not null)
            text.Children.Add(new TextBlock { Text = desc, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 3, 0, 0) });
        row.Children.Add(text);
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && !IsInside(d, sw))
            {
                sw.IsChecked = !sw.IsChecked;
                sw.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
        };
        var tile = Tile(row);
        Index(title, desc, tile);
        tile.MouseEnter += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "TileHover");
        tile.MouseLeave += (_, _) => tile.SetResourceReference(Border.BackgroundProperty, "Tile");
        p.Children.Add(tile);
        return sw;
    }

    static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var x = d; x is not null; x = VisualTreeHelper.GetParent(x))
            if (x == parent)
                return true;
        return false;
    }

    void Segmented(Panel p, string title, (string Label, string Value)[] options, Func<string> get, Action<string> set)
    {
        var row = new DockPanel();
        var border = new Border { CornerRadius = new CornerRadius(9), HorizontalAlignment = HorizontalAlignment.Right };
        border.SetResourceReference(Border.BackgroundProperty, "Panel2");
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "seg_" + title;
        foreach (var (label, value) in options)
        {
            var rb = new RadioButton { Content = label, GroupName = group, Style = (Style)FindResource("Segment"), IsChecked = get() == value };
            rb.Checked += (_, _) => { if (get() != value) { set(value); app.SaveSoon(); } };
            bar.Children.Add(rb);
        }
        border.Child = bar;
        DockPanel.SetDock(border, Dock.Right);
        row.Children.Add(border);
        row.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        var segTile = Tile(row, new Thickness(18, 9, 9, 9));
        Index(title, string.Join(", ", options.Select(o => o.Label)), segTile);
        p.Children.Add(segTile);
    }

    static void AutomationProps(FrameworkElement e, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(e, name);

    // ---- Movement
    FrameworkElement BuildMovement()
    {
        var sv = Scroll(out var p);
        string Pct(double v) => $"{v:0}%";
        SliderRow(p, "Cursor speed", 4, 50, 1, () => cfg.Speed, v => cfg.Speed = (int)v, v => $"{v:0}",
                  "How fast the cursor moves with the stick pushed all the way.");
        SliderRow(p, "Precision speed  (hold)", 10, 80, 5, () => cfg.Precision, v => cfg.Precision = (int)v, Pct,
                  "Cursor speed while the precision button is held, for small targets.");
        SliderRow(p, "Boost speed  (hold)", 120, 400, 10, () => cfg.Boost, v => cfg.Boost = (int)v, Pct,
                  "Cursor speed while the boost button is held, to cross big screens.");
        SliderRow(p, "Fine control near center", 1.0, 3.5, 0.1, () => cfg.Curve, v => cfg.Curve = v, v => $"{v:0.0}",
                  "Higher = gentle tilts move the cursor more slowly and precisely.");
        SliderRow(p, "Stick deadzone", 5, 40, 1, () => cfg.Deadzone, v => cfg.Deadzone = (int)v, Pct,
                  "Raise this if the cursor drifts on its own.");
        SliderRow(p, "Scroll speed", 1, 30, 1, () => cfg.Scroll, v => cfg.Scroll = (int)v, v => $"{v:0}",
                  "How fast the right stick scrolls pages.");
        Section(p, "Feel");
        SwitchRow(p, "Sticky links & buttons", "The cursor slows down over things you can click. Push the stick fully to fly past.",
                  () => cfg.Magnet, v => cfg.Magnet = v);
        SwitchRow(p, "Momentum scrolling", "Pages glide to a stop after you let go of the stick, like on a phone.",
                  () => cfg.Momentum, v => cfg.Momentum = v);
        SwitchRow(p, "Speed up on long pushes", "Holding the stick fully over gradually speeds the cursor up.",
                  () => cfg.Accel, v => cfg.Accel = v);
        SwitchRow(p, "Invert scroll direction", null, () => cfg.InvertScroll, v => cfg.InvertScroll = v);
        SwitchRow(p, "Swap sticks", "Right stick moves the cursor, left stick scrolls.",
                  () => cfg.SwapSticks, v => { cfg.SwapSticks = v; RefreshTips(); });
        return sv;
    }

    // ---- Buttons
    StackPanel? rowsPanel;

    FrameworkElement BuildButtons()
    {
        var sv = Scroll(out var p);
        p.Children.Add(EditProfileBar());
        mapHint = Note(p, "", new Thickness(0, 0, 0, 10));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        listenBtn = Btn("Press a button to change it", ToggleListen, primary: true);
        bar.Children.Add(listenBtn);
        bar.Children.Add(Btn("Reset to defaults", ResetButtons));
        p.Children.Add(bar);
        rowsPanel = new StackPanel();
        p.Children.Add(rowsPanel);
        radialPanel = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        p.Children.Add(radialPanel);
        BuildRadial();
        return sv;
    }

    void BuildRows(string profile, IReadOnlyList<string> ids)
    {
        rowsProfile = profile;
        rowIds = [.. ids];
        rows.Clear();
        rowsPanel!.Children.Clear();
        var prof = cfg.FindAppProfile(editProfile);
        if (prof is null)
            editProfile = null;
        mapHint!.Text = prof is null
            ? "Your normal layout. Tip: press \"Press a button\", then press any button on your controller to jump to it."
            : $"Only used while one of this profile's apps is in front ({(prof.Apps.Count == 0 ? "none added yet" : string.Join(", ", prof.Apps.Take(4)) + (prof.Apps.Count > 4 ? "…" : ""))}). \"Same as Default\" keeps your normal action.";
        var baseMap = cfg.Mapping(profile);
        var defaults = Actions.DefaultMappings.GetValueOrDefault(profile);
        foreach (var id in ids)
        {
            string name = Actions.ButtonLabel(profile, id, style);
            var label = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var combo = Combo(name);
            string? over = prof?.Buttons.GetValueOrDefault(profile)?.GetValueOrDefault(id);
            if (prof is not null)
                combo.Items.Add(new ComboBoxItem { Content = $"\u21BA  Same as Default ({Actions.ShortAction(baseMap.GetValueOrDefault(id, "none"))})", Tag = null });
            foreach (var (act, text) in Actions.All)
                combo.Items.Add(new ComboBoxItem { Content = text, Tag = act });
            if (prof is null)
                combo.SelectedIndex = Array.FindIndex(Actions.All, a => a.Id == baseMap.GetValueOrDefault(id, "none"));
            else
            {
                combo.SelectedIndex = over is null ? 0 : Array.FindIndex(Actions.All, a => a.Id == over) + 1;
                if (over is not null)
                    label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            }
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not ComboBoxItem item)
                    return;
                var act = item.Tag as string;
                if (prof is not null)
                {
                    ChangeProfile(prof.Id, x =>
                    {
                        if (!x.Buttons.TryGetValue(profile, out var m))
                            x.Buttons[profile] = m = [];
                        if (act is null)
                            m.Remove(id);
                        else
                            m[id] = act;
                    });
                    if (act is null)
                        label.ClearValue(TextBlock.ForegroundProperty);
                    else
                        label.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                }
                else if (act is not null)
                {
                    var copy = cfg.Profiles.ToDictionary(kv => kv.Key, kv => new Dictionary<string, string>(kv.Value));
                    if (!copy.ContainsKey(profile))
                        copy[profile] = [];
                    if (defaults?.GetValueOrDefault(id) == act)
                        copy[profile].Remove(id);
                    else
                        copy[profile][id] = act;
                    cfg.Profiles = copy;
                    cfg.Touch();
                    app.SaveSoon();
                }
                RefreshTips();
            };
            var row = MapRow(label, combo);
            rowsPanel.Children.Add(row);
            rows[id] = (row, combo);
        }
        GroupTiles(rowsPanel);
    }

    void ResetButtons()
    {
        if (cfg.FindAppProfile(editProfile) is { } prof)
        {
            Undoable($"\"{prof.Name}\" uses the Default buttons again", () =>
            {
                ChangeProfile(prof.Id, x => x.Buttons[rowsProfile] = []);
                RebuildRows();
                RefreshTips();
            });
            return;
        }
        Undoable("Buttons reset to the defaults", () =>
        {
        var copy = cfg.Profiles.ToDictionary(kv => kv.Key, kv => new Dictionary<string, string>(kv.Value));
        copy[rowsProfile] = [];
        cfg.Profiles = copy;
        cfg.Touch();
        app.SaveSoon();
        RebuildRows();
        RefreshTips();
        });
    }

    void ToggleListen()
    {
        if (listening)
        {
            EndListen();
            return;
        }
        if (!app.Status.Connected)
        {
            app.Notify("Connect a controller first", Tone.Off, important: true);
            return;
        }
        listening = true;
        listenBtn!.Content = "Press any controller button…  (click to cancel)";
        app.Engine.Send(new ListenCommand(true));
        listenTimeout.Start();
    }

    void EndListen()
    {
        listenTimeout.Stop();
        if (!listening)
            return;
        listening = false;
        listenBtn!.Content = "Press a button to change it";
        app.Engine.Send(new ListenCommand(false));
    }

    void OnCaptured(string id)
    {
        if (!listening)
            return;
        listening = false;
        listenTimeout.Stop();
        listenBtn!.Content = "Press a button to change it";
        FocusRow(id, open: true);
    }

    void FocusRow(string id, bool open)
    {
        if (!rows.TryGetValue(id, out var r))
            return;
        r.Row.BringIntoView();
        Dispatcher.BeginInvoke(() =>
        {
            r.Combo.Focus();
            if (open)
                r.Combo.IsDropDownOpen = true;
        }, DispatcherPriority.Background);
    }

    // ---- Controller
    StackPanel? controllerInfo;
    TextBlock? rumbleNote;

    FrameworkElement BuildController()
    {
        var sv = Scroll(out var p);
        Section(p, "Connected controller");
        controllerInfo = new StackPanel();
        p.Children.Add(controllerInfo);

        BuildDrift(p);

        Section(p, "Live overlay");
        var overlaySwitch = SwitchRow(p, "Show controller overlay",
            "A see-through picture of your controller floats on top of everything and lights up as you press buttons, squeeze triggers and move the sticks - handy for streams or for learning the buttons. Clicks pass straight through it.",
            () => cfg.Overlay, app.SetOverlay);
        app.OverlayChanged += () => overlaySwitch.IsChecked = cfg.Overlay;
        Segmented(p, "Position", PadOverlay.Corners, () => cfg.OverlayCorner, v => { cfg.OverlayCorner = v; app.RefreshOverlay(); });
        Segmented(p, "Size", PadOverlay.Sizes.Select(x => (x.Label, x.Value)).ToArray(), () => cfg.OverlaySize, v => { cfg.OverlaySize = v; app.RefreshOverlay(); });
        SliderRow(p, "Opacity", 30, 100, 5, () => cfg.OverlayOpacity, v => cfg.OverlayOpacity = (int)v, v => $"{v:0}%",
                  "How solid the overlay looks.");
        SwitchRow(p, "Show what each press does", "A label under the picture names the button and its action, like \"A  ·  Left click\".",
                  () => cfg.OverlayNames, v => cfg.OverlayNames = v);
        SwitchRow(p, "Fade out when idle", "The overlay disappears after a few seconds without input and comes back the moment you touch the controller.",
                  () => cfg.OverlayAutohide, v => cfg.OverlayAutohide = v);

        Section(p, "Vibration");
        rumbleNote = Note(p, "");
        SwitchRow(p, "Vibration", "Short buzzes confirm what you do.", () => cfg.Rumble, v => cfg.Rumble = v);
        SliderRow(p, "Strength", 10, 100, 5, () => cfg.RumbleStrength, v => cfg.RumbleStrength = (int)v, v => $"{v:0}%",
                  "How strong every vibration is.");
        SwitchRow(p, "Clicks", "A tap when you click.", () => cfg.RumbleClicks, v => cfg.RumbleClicks = v);
        SwitchRow(p, "Menus and keyboard", "Ticks while moving through the quick menu and the keyboard.", () => cfg.RumbleNav, v => cfg.RumbleNav = v);
        SwitchRow(p, "Screen edges and links", "A bump at the edge of the screen and a tick over links.", () => cfg.RumbleEdges, v => cfg.RumbleEdges = v);
        SwitchRow(p, "Status changes", "Patterns for pause, resume, connect and profile switches.", () => cfg.RumbleModes, v => cfg.RumbleModes = v);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(Btn("Test vibration", () => app.Engine.Send(new BuzzCommand("test"))));
        p.Children.Add(bar);
        return sv;
    }

    void RefreshControllerPage()
    {
        if (controllerInfo is null)
            return;
        var st = app.Status;
        controllerInfo.Children.Clear();
        if (st.Connected)
        {
            string link = st.Link switch { "bluetooth" => "Bluetooth", "wireless" => "wireless", "usb" => "USB cable", _ => "unknown" };
            string batt = st.Battery switch { null => "not reported by this controller", "wired" => "plugged in", var b => b };
            string layout = !st.Recognized ? "not set up yet" : st.Custom ? "set up by you" : st.Style switch
            {
                "playstation" => "recognised (PlayStation buttons)",
                "nintendo" => "recognised (Nintendo buttons)",
                _ => "recognised",
            };
            Note(controllerInfo, $"{st.Kind}\nConnection: {link}\nBattery: {batt}\nButtons: {layout}");
            if (!st.Recognized && st.Guid is not null)
            {
                var card = Card(controllerInfo, "AccentBg");
                card.Children.Add(new TextBlock { Text = "New controller - let's set it up", Style = (Style)FindResource("H"), Margin = new Thickness(0, 0, 0, 4) });
                card.Children.Add(new TextBlock
                {
                    Text = "We don't know this model's layout yet, so its buttons may be mixed up. Press each button once when asked - it takes about a minute and is remembered for this controller.",
                    Style = (Style)FindResource("Small"), Margin = new Thickness(0, 0, 0, 10),
                });
                card.Children.Add(Row(Btn("Set up buttons", OpenSetup, primary: true)));
            }
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 6) };
            if (st.Recognized && st.Guid is not null)
            {
                var again = Btn("Set up buttons again", OpenSetup);
                again.ToolTip = "If a button does something different from what's printed on it";
                bar.Children.Add(again);
            }
            if (st.Custom)
                bar.Children.Add(Btn("Undo my setup", ResetSetup));
            bar.Children.Add(Btn("Copy controller details", () => RequestDetails(report: false)));
            controllerInfo.Children.Add(bar);
            rumbleNote!.Text = st.Rumble ? "" : "This controller can't vibrate, or Windows doesn't let apps make it vibrate.";
            rumbleNote.Visibility = st.Rumble ? Visibility.Collapsed : Visibility.Visible;
        }
        else
        {
            rumbleNote!.Visibility = Visibility.Collapsed;
            var hp = Card(controllerInfo, "Panel2");
            hp.Children.Add(new TextBlock { Text = "Controller not detected?", Style = (Style)FindResource("H"), Margin = new Thickness(0, 0, 0, 6) });
            var tips = new List<string>
            {
                "Plug it in with a data USB cable (some cables only charge), or pair it in Windows Settings > Bluetooth & devices.",
                "Make sure it's switched on: many controllers turn off by themselves after a few minutes.",
                "Some controllers have a mode switch (X / D, or Xbox / PC / Switch). Try the X, Xbox or PC mode.",
                "Check that Windows sees it in Windows game controllers (button below).",
            };
            if (System.Diagnostics.Process.GetProcessesByName("steam").Length > 0)
                tips.Insert(0, "Steam is running: its controller support can hide controllers from other apps. Quit Steam for a moment and try again.");
            else
                tips.Add("Close DS4Windows, reWASD or other controller tools for a moment - some hide the controller from other apps.");
            foreach (var tip in tips)
                hp.Children.Add(new TextBlock { Text = "•  " + tip, Style = (Style)FindResource("Small"), Margin = new Thickness(0, 2, 0, 2) });
            var bar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var b in new[]
                     {
                         Btn("Bluetooth settings", () => OpenUrl("ms-settings:bluetooth")),
                         Btn("Windows game controllers", () => OpenUrl("joy.cpl")),
                     })
            {
                b.Margin = new Thickness(0, 0, 8, 6);
                bar.Children.Add(b);
            }
            hp.Children.Add(bar);
            hp.Children.Add(new TextBlock
            {
                Text = "Still nothing? Send us the details of what your PC sees, and we'll add support for your controller.",
                Style = (Style)FindResource("Small"), Margin = new Thickness(0, 8, 0, 8),
            });
            hp.Children.Add(Row(Btn("Report this controller", () => RequestDetails(report: true)), Btn("Copy details", () => RequestDetails(report: false))));
        }
    }

    StackPanel Card(Panel parent, string background)
    {
        if (background == "Panel2")
            background = "Tile";
        var border = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(18, 15, 18, 15), Margin = new Thickness(0, 0, 0, 8) };
        border.SetResourceReference(Border.BackgroundProperty, background);
        var inner = new StackPanel();
        border.Child = inner;
        parent.Children.Add(border);
        return inner;
    }

    static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items)
            row.Children.Add(i);
        return row;
    }

    SetupWindow? setupWindow;

    void OpenSetup()
    {
        if (setupWindow is { IsVisible: true })
        {
            setupWindow.Activate();
            return;
        }
        if (app.Status is not { Connected: true, Guid: not null } st)
        {
            app.Notify("Connect a controller first", Tone.Off, important: true);
            return;
        }
        EndListen();
        setupWindow = new SetupWindow(app, st) { Owner = this };
        setupWindow.Show();
    }

    void ResetSetup()
    {
        if (app.Status.Guid is not { } guid)
            return;
        Undoable("Your button setup was removed", () =>
        {
            cfg.CustomMappings = cfg.CustomMappings.Where(kv => kv.Key != guid).ToDictionary();
            cfg.Touch();
            app.SaveSoon();
            app.Engine.Send(new ReloadPadsCommand());
        });
    }

    bool? detailsReport;

    void RequestDetails(bool report)
    {
        detailsReport = report;
        app.Engine.Send(new DetailsCommand());
    }

    void OnDetails(string devices)
    {
        if (detailsReport is not { } report)
            return;
        detailsReport = null;
        var st = app.Status;
        string text = $"Padvane {App.DisplayVersion}, Windows {Environment.OSVersion.Version}, {(Environment.Is64BitProcess ? "64" : "32")}-bit\n" +
                      (st.Connected ? $"Connected: {st.Kind} ({(st.Recognized ? "recognised" : "not recognised")}, {st.Style})\n" : "Connected: none\n") +
                      devices;
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { }
        if (report)
        {
            string title = Uri.EscapeDataString(st.Connected ? $"Controller support: {st.Kind}" : "Controller not detected");
            string body = Uri.EscapeDataString("Which controller is it (brand and model)?\n\nWhat happens?\n\n```\n" + text + "\n```\n");
            OpenUrl($"{App.IssuesUrl}/new?title={title}&body={body}");
            app.Notify("Details copied too, in case the page doesn't fill them in", Tone.Info, important: true);
        }
        else
            app.Notify("Controller details copied - paste them into your message", Tone.Info, important: true);
    }

    // ---- Appearance
    FrameworkElement BuildAppearance()
    {
        var sv = Scroll(out var p);
        Segmented(p, "Theme", [("Dark", "dark"), ("Light", "light")], () => cfg.Theme, v => { cfg.Theme = v; Theme.Apply(cfg); });
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (name, dark, light) in Theme.Accents)
        {
            var dot = new Ellipse { Width = 28, Height = 28, Fill = new SolidColorBrush(Theme.Parse(Theme.Dark ? dark : light)), StrokeThickness = 3, Cursor = Cursors.Hand, Margin = new Thickness(10, 0, 0, 0), ToolTip = char.ToUpper(name[0]) + name[1..] };
            Theme.Changed += () => dot.Fill = new SolidColorBrush(Theme.Parse(Theme.Dark ? dark : light));
            void Mark() => dot.Stroke = cfg.Accent == name ? Theme.B("Text") : Brushes.Transparent;
            Mark();
            Theme.Changed += Mark;
            dot.MouseLeftButtonUp += (_, _) =>
            {
                cfg.Accent = name;
                Theme.Apply(cfg);
                app.OnAccentChanged();
                app.SaveSoon();
            };
            swatches.Children.Add(dot);
        }
        var accentRow = new DockPanel();
        DockPanel.SetDock(swatches, Dock.Right);
        accentRow.Children.Add(swatches);
        accentRow.Children.Add(new TextBlock { Text = "Accent colour", Style = (Style)FindResource("H"), VerticalAlignment = VerticalAlignment.Center });
        var accentTile = Tile(accentRow, new Thickness(18, 12, 14, 12));
        Index("Accent colour", "The colour of switches, sliders and highlights", accentTile);
        p.Children.Add(accentTile);
        Segmented(p, "Text size", Theme.Sizes.Select(s => (s.Label, s.Scale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))).ToArray(),
                  () => cfg.UiScale.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                  v => { cfg.UiScale = double.Parse(v, System.Globalization.CultureInfo.InvariantCulture); ApplyScale(); });
        return sv;
    }

    // ---- Options
    FrameworkElement BuildOptions()
    {
        var sv = Scroll(out var p);
        Section(p, "Feedback");
        SwitchRow(p, "On-screen notifications", "A small pop-up when you pause, resume, switch profile or plug the controller in.",
                  () => cfg.Notifications, v => cfg.Notifications = v);
        SwitchRow(p, "Highlight the cursor on resume", "A ring briefly closes in on the cursor so you can find it right away.",
                  () => cfg.LocateOnResume, v => cfg.LocateOnResume = v);
        SwitchRow(p, "Crosshair in precision mode", "Thin lines show exactly where the cursor is while the precision button is held.",
                  () => cfg.Crosshair, v => cfg.Crosshair = v);
        Section(p, "Gaming");
        SwitchRow(p, "Auto-pause in fullscreen games",
                  "Mouse mode turns off while a fullscreen app is focused and comes back when you leave it. Press your pause button to override it for that window.",
                  () => cfg.AutoPauseFullscreen, v => cfg.AutoPauseFullscreen = v);
        SwitchRow(p, "Warn when Steam is running",
                  "Steam can control the mouse with your controller too, which makes the cursor jump and clicks happen twice. A note explains how to turn that off.",
                  () => cfg.SteamWarning, v => { cfg.SteamWarning = v; if (!v) HideNotice(only: "steam"); });
        Section(p, "Startup");
        startupSwitch = SwitchRow(p, "Start with Windows", "Launch automatically (in the tray) when you sign in.",
                  () => cfg.AdminMode ? cfg.StartWithWindows : Startup.Enabled, SetStartWithWindows);
        SwitchRow(p, "Start hidden in the tray", "Don't open this window when the app starts.",
                  () => cfg.StartMinimized, v => cfg.StartMinimized = v);
        AdminSection(p);
        UpdatesSection(p);
        Section(p, "Help");
        Note(p, "Something not working? Copy the diagnostics and paste them into your report - they list your setup and the app's recent log (no personal files).");
        var bar = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var b in new[] { Btn("Report a problem", () => OpenUrl(App.IssuesUrl + "/new")), Btn("Copy diagnostics", CopyDiagnostics), Btn("Open log folder", () => App.OpenFolder(Paths.DataDir)) })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            bar.Children.Add(b);
        }
        p.Children.Add(bar);
        Section(p, "Support Padvane");
        Note(p, "Padvane is free, with no ads and no tracking, and it stays that way. If it makes your couch time easier, you can buy the developer a coffee. Thank you!");
        var tip = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var b in new[] { Btn("Ko-fi", () => OpenUrl(App.KofiUrl)), Btn("Buy Me a Coffee", () => OpenUrl(App.CoffeeUrl)), Btn("PayPal", () => OpenUrl(App.PayPalUrl)) })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            tip.Children.Add(b);
        }
        p.Children.Add(tip);
        Section(p, "Backup");
        Note(p, "Save every setting and profile to one file - to keep it safe or move it to another PC.");
        var bk = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        bk.Children.Add(Btn("Back up settings…", BackupSettings));
        bk.Children.Add(Btn("Restore from file…", ImportFile));
        p.Children.Add(bk);
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        bottom.Children.Add(Btn("Take the tour", StartTour, primary: true));
        bottom.Children.Add(Btn("Reset all settings", ResetAll));
        p.Children.Add(bottom);
        p.Children.Add(new TextBlock { Text = $"Padvane {App.DisplayVersion}", Style = (Style)FindResource("Small"), Margin = new Thickness(0, 16, 0, 0) });
        return sv;
    }

    static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    void ResetAll()
    {
        // profiles and button setups are the person's own work: a reset keeps them
        Undoable("All settings reset - profiles kept", () =>
            ApplySettings(SettingsStore.Merge(null), ["tray_hint_shown", "onboarded", "geometry", "app_profiles", "kb_v1", "start_with_windows",
                                                      "admin_mode", "last_update_check", "skip_version", "custom_mappings"]));
    }
}
