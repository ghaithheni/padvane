using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using ControllerMouse.Core.Windows;

namespace ControllerMouse.Core;

/// <summary>
/// Reads the controller and drives the mouse and keyboard on its own thread, 120 times a second.
/// Talks to the window only through <see cref="Posted"/> events and <see cref="Send"/> commands.
/// </summary>
public sealed class Engine
{
    public const double Tick = 1.0 / 120;
    const double DropoutGrace = 0.6;   // seconds of failed reads ridden out before calling it a disconnect

    readonly Settings cfg;
    readonly IDesktop desk;
    readonly IPadProvider pads;
    readonly ConcurrentQueue<EngineCommand> cmds = new();
    Thread? thread;
    volatile bool stopping;

    /// <summary>Raised on the engine thread: the window must hand events over to its own thread.</summary>
    public event Action<EngineEvent>? Posted;
    public EngineFeatures Features { get; init; } = EngineFeatures.All;
    public LiveState Live { get; private set; } = LiveState.Empty;
    /// <summary>Raw controller inputs while the button setup runs, otherwise null.</summary>
    public RawState? Raw { get; private set; }

    IPad? pad;
    bool enabled = true, autoPaused;
    nint autoSkip;
    readonly Dictionary<int, string> active = [];      // button -> action held
    readonly Dictionary<int, double> repeat = [];      // button -> next key repeat
    ulong prev;
    double remX, remY, scrollV, scrollH, velX, velY, svV, svH;
    double? fullSince, failSince;
    double nextScan, nextFs, nextBatt, glitchLogAt;
    double clock;   // time of the frame being run
    (int Button, int Selected)? radial;
    readonly List<(double At, string Act)> pending = [];
    string? appProfile, link, battery;
    bool kbOpen, listening, setup, edgeHit, overLink;
    readonly Dictionary<int, (double At, string Role)> kbRep = [];
    (int X, int Y)? kbDir;
    double kbNavNext;
    int kbClick = -1;
    readonly RumblePlayer rumble = new();
    readonly Debouncer debounce = new();
    readonly StickGuard guard = new();
    int fgPid = -1;
    readonly Dictionary<int, bool?> adminCache = [];
    readonly HashSet<int> adminWarned = [];
    // button layout cache
    string?[] actionOf = [];
    (int Version, string? App, IPad? Pad) layoutKey = (-1, null, null);

    public Engine(Settings cfg, IDesktop desk, IPadProvider pads)
    {
        this.cfg = cfg;
        this.desk = desk;
        this.pads = pads;
        debounce.Glitch = OnGlitch;
        guard.Ignored = b =>
        {
            Log.Count("accidental stick presses ignored");
            Log.Info($"ignored {Id(b)} press while the stick was pushed to the edge");
        };
    }

    bool Effective => enabled && !autoPaused;
    static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    string Id(int b) => pad is not null && b < pad.ButtonIds.Count ? pad.ButtonIds[b] : b.ToString();
    void Post(EngineEvent e) => Posted?.Invoke(e);
    void Toast(string text, Tone tone) => Post(new ToastEvent(text, tone));

    // ---------------- thread ----------------
    public void Start()
    {
        thread = new Thread(Run) { IsBackground = true, Name = "Controller engine", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    public void Stop(int waitMs = 1000)
    {
        stopping = true;
        thread?.Join(waitMs);
    }

    public void Send(EngineCommand c) => cmds.Enqueue(c);

    void Run()
    {
        PostStatus();
        pads.UseMappings(cfg.CustomMappings);
        using var timer = new PreciseTimer();
        while (!stopping)
        {
            double start = Now(), wait;
            try
            {
                wait = Step(start);
            }
            catch (Exception e)
            {
                // never let one bad frame kill the controller: log it, let go of everything, carry on
                Log.Error("engine error", e);
                try { ReleaseAll(); } catch (Exception) { }
                wait = 0.25;
            }
            timer.Sleep(wait - (Now() - start));
        }
        ReleaseAll();
        try { pad?.SetMotors(0, 0); } catch (Exception) { }
        (pad as IDisposable)?.Dispose();
    }

    // ---------------- vibration ----------------
    internal void Buzz(string name, RumbleCategory cat = RumbleCategory.None, bool force = false, double? now = null)
    {
        if (pad is not { CanRumble: true })
            return;
        if (!force && (!cfg.Rumble || (cat != RumbleCategory.None && !cfg.RumbleCategory(cat))))
            return;
        double t = now ?? clock;
        if (rumble.Play(name, Math.Clamp(cfg.RumbleStrength, 0, 100) / 100.0, t))
            RumbleFrame(t);
    }

    void RumbleFrame(double now)
    {
        if (rumble.Frame(now) && pad is not null)
        {
            try { pad.SetMotors(rumble.Motors.Heavy, rumble.Motors.Light); }
            catch (Exception) { }
        }
    }

    void EdgeCheck(double vx, double vy)
    {
        if (!(cfg.Rumble && cfg.RumbleEdges))
            return;
        var (x, y) = desk.CursorPos();
        var (l, t, r, b) = desk.VirtualScreen();
        bool hit = (vx < -0.3 && x <= l) || (vx > 0.3 && x >= r) || (vy < -0.3 && y <= t) || (vy > 0.3 && y >= b);
        if (hit && !edgeHit)
            Buzz("bump", RumbleCategory.Edges);
        edgeHit = hit;
    }

    void OnGlitch(ulong bits)
    {
        Log.Count("glitches filtered");
        double now = clock;
        if (now < glitchLogAt)
            return;
        glitchLogAt = now + 2.0;
        Log.Info("ignored a one-read button glitch: " + string.Join(", ", Bits(bits).Select(Id).Order()));
    }

    // ---------------- status ----------------
    void PostStatus()
    {
        var p = pad;
        Post(new StatusEvent(new EngineStatus(
            p is not null, p?.Kind ?? "", p?.Profile, p?.ButtonIds.ToArray() ?? [], enabled, autoPaused, appProfile,
            p?.CanRumble ?? false, p is null ? null : link, p is null ? null : battery,
            p?.Style ?? "xbox", p?.Recognized ?? true, p?.Guid, p?.Guid is { } g && cfg.CustomMappings.ContainsKey(g))));
    }

    void CheckBattery(bool first = false)
    {
        string? level;
        try { level = pad?.Battery(); }
        catch (Exception) { level = null; }
        if (level == "wired" && link is null)
            link = "usb";
        if (level == battery && !first)
            return;
        var was = battery;
        battery = level;
        if (!first)
            PostStatus();
        if (level is "low" or "empty" && was is not ("low" or "empty"))
            Post(new ToastEvent($"Controller battery {level} - time to charge", Tone.Paused, Important: true));
    }

    void Toggle()
    {
        if (autoPaused)
        {
            autoPaused = false;
            autoSkip = desk.Foreground().Hwnd;
            enabled = true;
        }
        else
            enabled = !enabled;
        if (!Effective)
        {
            CloseRadial(false);
            CloseKeyboard();
            ReleaseAll();
        }
        else if (cfg.LocateOnResume)
            Post(new LocateEvent());
        PostStatus();
        Toast(Effective ? "Mouse mode on" : "Mouse paused", Effective ? Tone.On : Tone.Paused);
        Buzz(Effective ? "on" : "off", RumbleCategory.Modes);
    }

    // ---------------- controller keyboard ----------------
    void ToggleKeyboard()
    {
        if (!Features.HasFlag(EngineFeatures.Keyboard))
        {
            Toast("The controller keyboard isn't available here yet", Tone.Info);
            return;
        }
        if (kbOpen)
        {
            CloseKeyboard();
            return;
        }
        CloseRadial(false);
        ReleaseAll();
        kbOpen = true;
        kbRep.Clear();
        kbDir = null;
        Post(new KeyboardEvent("open"));
        Buzz("menu", RumbleCategory.Nav);
    }

    void CloseKeyboard()
    {
        if (!kbOpen)
            return;
        kbOpen = false;
        Buzz("menu", RumbleCategory.Nav);
        if (kbClick >= 0)
        {
            desk.MouseButton(MouseButton.Left, false);
            kbClick = -1;
        }
        kbRep.Clear();
        Post(new KeyboardEvent("close"));
    }

    void KeyboardFrame(ulong ids, double lx, double ly, double rx, double ry, double now)
    {
        var roles = new Dictionary<string, string>(Actions.KeyboardRoles.GetValueOrDefault(pad!.Profile) ?? new Dictionary<string, string>());
        // only the stick that moves the mouse clicks: the other one moves between keys, and pushing it
        // hard presses its button by accident - that was a source of stray left clicks
        var (ls, rs) = pad.StickButtons;
        int navStick = cfg.SwapSticks ? rs : ls;
        if (navStick >= 0)
            roles.Remove(Id(navStick));
        string? RoleOf(int b) => roles.GetValueOrDefault(Id(b));

        foreach (int b in Bits(ids & ~prev))
        {
            var role = actionOf[b] == "keyboard" ? "close" : RoleOf(b);
            if (role == "close")
            {
                CloseKeyboard();
                return;
            }
            if (role == "click")
            {
                desk.MouseButton(MouseButton.Left, true);
                kbClick = b;
                Buzz("click", RumbleCategory.Clicks);
            }
            else if (role is not null)
            {
                // the type button reports down/up so a long press can open the accent picker
                Post(new KeyboardEvent(role == "press" ? "press_down" : role));
                Buzz(role == "press" ? "click" : "tick", RumbleCategory.Nav);
                if (Actions.KeyboardRepeat.Contains(role))
                    kbRep[b] = (now + 0.40, role);
            }
        }
        foreach (int b in Bits(prev & ~ids))
        {
            kbRep.Remove(b);
            if (b == kbClick)
            {
                desk.MouseButton(MouseButton.Left, false);
                kbClick = -1;
            }
            else if (actionOf[b] != "keyboard" && RoleOf(b) == "press")
                Post(new KeyboardEvent("press_up"));
        }
        foreach (var (b, (at, role)) in kbRep.ToArray())
        {
            if (now < at)
                continue;
            Post(new KeyboardEvent(role == "press" ? "press_repeat" : role));
            kbRep[b] = (now + (role == "backspace" ? 0.05 : 0.08), role);
        }

        // moving between keys: d-pad or left stick
        (int X, int Y)? d = null;
        foreach (var (name, vec) in new[] { ("Up", (0, -1)), ("Down", (0, 1)), ("Left", (-1, 0)), ("Right", (1, 0)) })
        {
            int i = IndexOf(name);
            if (i >= 0 && (ids & (1UL << i)) != 0)
                d = vec;
        }
        if (d is null && Math.Sqrt(lx * lx + ly * ly) > 0.55)
            d = Math.Abs(lx) > Math.Abs(ly) ? (lx > 0 ? 1 : -1, 0) : (0, ly > 0 ? -1 : 1);
        if (d != kbDir)
        {
            kbDir = d;
            if (d is { } v)
            {
                Post(new KeyboardEvent("move", v.X, v.Y));
                kbNavNext = now + 0.32;
                Buzz("tick", RumbleCategory.Nav);
            }
        }
        else if (d is { } v && now >= kbNavNext)
        {
            Post(new KeyboardEvent("move", v.X, v.Y));
            kbNavNext = now + 0.085;
            Buzz("tick", RumbleCategory.Nav);
        }

        Move(rx, ry, 0, 0, now);   // the other stick still drives the mouse
    }

    int IndexOf(string id)
    {
        var list = pad!.ButtonIds;
        for (int i = 0; i < list.Count; i++)
            if (list[i] == id)
                return i;
        return -1;
    }

    // ---------------- quick menu ----------------
    void OpenRadial(int b)
    {
        foreach (var other in active.Keys.ToArray())
            if (other != b)
                Release(other);
        radial = (b, -1);
        var (x, y) = desk.CursorPos();
        Post(new RadialEvent("open", x, y, cfg.RadialItems.ToArray()));
        Buzz("menu", RumbleCategory.Nav);
    }

    void UpdateRadial(double x, double y)
    {
        int idx = StickMath.RadialSlot(x, y);
        if (idx < 0 || radial is not { } r || idx == r.Selected)
            return;
        radial = (r.Button, idx);
        Post(new RadialEvent("sel", Selected: idx));
        Buzz("tick", RumbleCategory.Nav);
    }

    void CloseRadial(bool execute)
    {
        if (radial is not { } r)
            return;
        radial = null;
        Post(new RadialEvent("close"));
        if (execute && r.Selected >= 0 && r.Selected < cfg.RadialItems.Count)
        {
            // small delay so the menu is gone before e.g. a screenshot is taken
            pending.Add((clock + 0.12, cfg.RadialItems[r.Selected]));
            Buzz("click", RumbleCategory.Nav);
        }
    }

    // ---------------- actions ----------------
    void DoubleClick()
    {
        for (int i = 0; i < 2; i++)
        {
            desk.MouseButton(MouseButton.Left, true);
            desk.MouseButton(MouseButton.Left, false);
        }
    }

    void OnScreenKeyboard()
    {
        if (!desk.ToggleOnScreenKeyboard())
            Toast("Couldn't open the on-screen keyboard", Tone.Off);
    }

    void RunOnce(string act)
    {
        if (Actions.MouseButtonFor(act) is { } mb)
        {
            desk.MouseButton(mb, true);
            desk.MouseButton(mb, false);
        }
        else if (act == "double_click") DoubleClick();
        else if (act == "toggle") Toggle();
        else if (act == "find_cursor") Post(new LocateEvent());
        else if (act == "keyboard") ToggleKeyboard();
        else if (act == "osk") OnScreenKeyboard();
        else if (Actions.Keys.TryGetValue(act, out var k)) desk.Tap(k.Keys);
    }

    void Press(int b, string act, double now)
    {
        active[b] = act;
        if (act == "precision")
            Post(new PrecisionEvent(true));
        if (act == "radial_menu")
        {
            if (Features.HasFlag(EngineFeatures.QuickMenu))
                OpenRadial(b);
        }
        else if (act == "keyboard") ToggleKeyboard();
        else if (act == "find_cursor") Post(new LocateEvent());
        else if (Actions.MouseButtonFor(act) is { } mb)
        {
            desk.MouseButton(mb, true);
            Buzz("click", RumbleCategory.Clicks);
        }
        else if (act == "double_click")
        {
            DoubleClick();
            Buzz("click", RumbleCategory.Clicks);
        }
        else if (act == "osk") OnScreenKeyboard();
        else if (Actions.Keys.TryGetValue(act, out var k))
        {
            desk.Tap(k.Keys);
            if (k.Repeat)
                repeat[b] = now + 0.40;
        }
    }

    void Release(int b)
    {
        active.Remove(b, out var act);
        repeat.Remove(b);
        if (radial is { } r && r.Button == b)
            CloseRadial(true);
        if (act == "precision" && !active.ContainsValue("precision"))
            Post(new PrecisionEvent(false));
        if (act is not null && Actions.MouseButtonFor(act) is { } mb)
            desk.MouseButton(mb, false);
    }

    void ReleaseAll()
    {
        foreach (var b in active.Keys.ToArray())
            Release(b);
        velX = velY = svV = svH = 0;
    }

    // ---------------- per-frame checks ----------------
    void Commands()
    {
        while (cmds.TryDequeue(out var c))
        {
            switch (c)
            {
                case BuzzCommand bz:
                    Buzz(bz.Pattern, bz.Category, force: bz.Category == RumbleCategory.None);
                    break;
                case ListenCommand { On: true }:
                    CloseRadial(false);
                    CloseKeyboard();
                    ReleaseAll();
                    listening = true;
                    break;
                case ListenCommand:
                    listening = false;
                    break;
                case ToggleCommand:
                    Toggle();
                    break;
                case KeyboardCloseCommand:
                    CloseKeyboard();
                    break;
                case KeyboardToggleCommand:
                    if (kbOpen) CloseKeyboard();
                    else if (pad is not null && Effective) ToggleKeyboard();
                    break;
                case SetupCommand { On: var on }:
                    CloseRadial(false);
                    CloseKeyboard();
                    ReleaseAll();
                    listening = false;
                    setup = on;
                    if (!on)
                        Raw = null;
                    break;
                case ReloadPadsCommand:
                    if (pad is not null)
                        Disconnected(quiet: true);
                    pads.UseMappings(cfg.CustomMappings);
                    nextScan = 0;
                    break;
                case DetailsCommand:
                    string text;
                    try { text = pads.Describe(); }
                    catch (Exception e) { text = "Couldn't list the controllers: " + e.Message; }
                    Post(new DetailsEvent(text));
                    break;
            }
        }
    }

    void CheckForeground()
    {
        var fg = desk.Foreground();
        if (fg.Hwnd == 0 || fg.Pid == Environment.ProcessId)
            return;   // keep the current profile while our own window is in front
        CheckAdminWindow(fg.Pid, fg.Exe);
        if (fg.Exe.Length > 0)
        {
            string? match = cfg.AppProfiles.FirstOrDefault(p => p.Apps.Any(a => a.Equals(fg.Exe, StringComparison.OrdinalIgnoreCase)))?.Id;
            if (match != appProfile)
            {
                appProfile = match;
                PostStatus();
                var p = cfg.FindAppProfile(match);
                Toast(p is null ? "Profile: Default" : $"Profile: {p.Name}", Tone.Info);
                Buzz("profile", RumbleCategory.Modes);
            }
        }

        if (!cfg.AutoPauseFullscreen)
        {
            if (autoPaused)
            {
                autoPaused = false;
                PostStatus();
            }
            return;
        }
        if (!fg.Fullscreen)
        {
            autoSkip = 0;
            if (autoPaused)
            {
                autoPaused = false;
                PostStatus();
                Toast("Mouse mode on", Tone.On);
            }
        }
        else if (fg.Hwnd != autoSkip && !autoPaused && enabled)
        {
            autoPaused = true;
            CloseRadial(false);
            CloseKeyboard();
            ReleaseAll();
            PostStatus();
            Toast("Paused for fullscreen app", Tone.Paused);
        }
    }

    /// <summary>Windows blocks clicks and typing into windows that run as administrator unless we do too.</summary>
    void CheckAdminWindow(int pid, string exe)
    {
        if (desk.SelfElevated || pid == fgPid)
            return;
        fgPid = pid;
        if (!adminCache.TryGetValue(pid, out var elevated))
            adminCache[pid] = elevated = desk.IsProcessElevated(pid);
        if (elevated == true && adminWarned.Add(pid))
        {
            Log.Info($"window runs as administrator, controller input is blocked there: {(exe.Length > 0 ? exe : "?")}");
            Post(new AdminHintEvent(exe));
        }
    }

    void Move(double lx, double ly, double rx, double ry, double now)
    {
        double dz = cfg.Deadzone / 100.0;
        var (x, y) = StickMath.Normalize(lx, ly, dz, cfg.Curve);
        double mag = Math.Sqrt(x * x + y * y);
        bool precision = active.ContainsValue("precision"), boost = active.ContainsValue("boost");
        double speed = cfg.Speed;
        if (precision) speed *= cfg.Precision / 100.0;
        if (boost) speed *= cfg.Boost / 100.0;
        if (cfg.Accel && mag > 0.85)
        {
            fullSince ??= now;
            speed *= 1 + Math.Min((now - fullSince.Value) / 0.8, 1.0) * 0.75;
        }
        else
            fullSince = null;
        // sticky links & buttons: slow down over clickable things (unless the stick is pushed fully)
        bool over = mag > 0 ? (cfg.Magnet || (cfg.Rumble && cfg.RumbleEdges)) && desk.CursorOverLink() : overLink;
        if (over && !overLink)
            Buzz("tick", RumbleCategory.Edges);
        overLink = over;
        if (cfg.Magnet && mag > 0 && mag < 0.9 && !boost && over)
            speed *= 0.5;
        if (mag > 0)
        {
            // ease into motion so the cursor never jerks; stop instantly when the stick is let go
            velX += (x * speed - velX) * 0.45;
            velY += (-y * speed - velY) * 0.45;
            remX += velX;
            remY += velY;
            int dx = (int)remX, dy = (int)remY;
            remX -= dx;
            remY -= dy;
            if (dx != 0 || dy != 0)
                desk.MoveMouse(dx, dy);
            EdgeCheck(x, -y);
        }
        else
        {
            remX = remY = velX = velY = 0;
            edgeHit = false;
        }

        var (sx, sy) = StickMath.Normalize(rx, ry, dz, 1.6);
        double k = cfg.Scroll * 0.1 * 120 / 4;
        if (cfg.InvertScroll) k = -k;
        if (precision) k *= 0.4;
        if (sx != 0 || sy != 0)
        {
            svV += (sy * k - svV) * 0.35;
            svH += (sx * k - svH) * 0.35;
        }
        else if (cfg.Momentum)
        {
            // glide to a stop
            svV *= 0.93;
            svH *= 0.93;
            if (Math.Abs(svV) < 0.4) svV = 0;
            if (Math.Abs(svH) < 0.4) svH = 0;
        }
        else
            svV = svH = 0;
        scrollV += svV;
        scrollH += svH;
        if (Math.Abs(scrollV) >= 1)
        {
            desk.Wheel((int)scrollV, false);
            scrollV -= (int)scrollV;
        }
        if (Math.Abs(scrollH) >= 1)
        {
            desk.Wheel((int)scrollH, true);
            scrollH -= (int)scrollH;
        }
        if (svV == 0 && svH == 0)
            scrollV = scrollH = 0;
    }

    void RefreshLayout()
    {
        var key = (cfg.Version, appProfile, pad);
        if (key == layoutKey)
            return;
        layoutKey = key;
        var map = cfg.Mapping(pad!.Profile, appProfile);
        actionOf = pad.ButtonIds.Select(id => map.GetValueOrDefault(id)).ToArray();
    }

    static IEnumerable<int> Bits(ulong mask)
    {
        while (mask != 0)
        {
            int i = BitOperations.TrailingZeroCount(mask);
            yield return i;
            mask &= mask - 1;
        }
    }

    // ---------------- one frame ----------------
    /// <summary>Runs one frame and returns how long to wait before the next one.</summary>
    internal double Step(double now)
    {
        clock = now;
        Commands();

        if (pad is null)
        {
            if (now >= nextScan)
            {
                nextScan = now + 1.0;
                pad = pads.Find();
                if (pad is not null)
                    Connected(now);
            }
            return 0.05;
        }

        if (!pad.TryRead(out var s))
        {
            // wireless/USB hiccups drop a few reads: hold everything as it is for a moment instead of
            // letting go of buttons (which used to end drags and click again)
            failSince ??= now;
            if (now - failSince.Value < DropoutGrace)
                return Tick;
            Disconnected();
            return Tick;
        }
        if (failSince is { } since)
        {
            Log.Count("dropouts ridden out");
            Log.Info($"connection dropped for {(now - since) * 1000:0} ms - held buttons kept");
            failSince = null;
        }

        double lx = s.LX, ly = s.LY, rx = s.RX, ry = s.RY;
        ulong ids = guard.Apply(debounce.Feed(s.Buttons), prev, pad.StickButtons, lx, ly, rx, ry);
        if (cfg.SwapSticks)
            (lx, ly, rx, ry) = (rx, ry, lx, ly);
        Live = new LiveState(ids, pad.ButtonIds, lx, ly, rx, ry, s.LT, s.RT, pad.HasTriggers);
        RumbleFrame(now);
        RefreshLayout();

        if (setup)   // the button setup reads the raw inputs; the controller does nothing else meanwhile
        {
            Raw = pad.ReadRaw();
            prev = ids;
            return Tick;
        }

        if (listening)
        {
            ulong fresh = ids & ~prev;
            if (fresh != 0)
            {
                listening = false;
                Post(new CapturedEvent(Bits(fresh).Select(Id).OrderBy(n => n.Length).ThenBy(n => n, StringComparer.Ordinal).First()));
                Buzz("tick", force: true, now: now);
            }
            prev = ids;
            if (Effective)
                Move(lx, ly, rx, ry, now);
            return Tick;
        }

        if (now >= nextFs)
        {
            nextFs = now + 0.5;
            CheckForeground();
        }
        if (now >= nextBatt)
        {
            nextBatt = now + 20.0;
            CheckBattery();
        }

        foreach (var p in pending.Where(p => p.At <= now).ToArray())
        {
            pending.Remove(p);
            RunOnce(p.Act);
        }

        if (kbOpen)
        {
            KeyboardFrame(ids, lx, ly, rx, ry, now);
            prev = ids;
            return Tick;
        }
        foreach (int b in Bits(ids & ~prev))
        {
            var act = actionOf[b] ?? "none";
            if (radial is not null)
                CloseRadial(act == "left_click");   // while the quick menu is open: click confirms, anything else cancels
            else if (act == "toggle")
                Toggle();
            else if (Effective && act != "none")
                Press(b, act, now);
        }
        foreach (int b in Bits(prev & ~ids))
            Release(b);

        if (radial is not null)
            UpdateRadial(lx, ly);
        else if (Effective)
        {
            foreach (var (b, at) in repeat.ToArray())
            {
                if (now >= at && active.TryGetValue(b, out var act) && Actions.Keys.TryGetValue(act, out var k))
                {
                    desk.Tap(k.Keys);
                    repeat[b] = now + 0.045;
                }
            }
            Move(lx, ly, rx, ry, now);
        }

        prev = ids;
        return Tick;
    }

    void Connected(double now)
    {
        prev = 0;
        debounce.Reset();
        guard.Reset();
        failSince = null;
        link = pads.Link();
        battery = null;
        CheckBattery(first: true);
        nextBatt = now + 20.0;
        Log.Info($"controller connected: {pad!.Kind} [{pad.Profile}, {pad.Style}{(pad.Recognized ? "" : ", not recognised")}], connection {link ?? "unknown"}, " +
                 $"battery {battery ?? "-"}, vibration {(pad.CanRumble ? "yes" : "no")}");
        PostStatus();
        if (pad.Recognized)
            Toast("Controller connected", Tone.On);
        else
            Post(new ToastEvent("New controller - open the app to set up its buttons", Tone.Info, Important: true));
        rumble.ForceNext();
        Buzz("connect", RumbleCategory.Modes, now: now);
        if (Effective && cfg.LocateOnResume)
            Post(new LocateEvent());
    }

    void Disconnected(bool quiet = false)
    {
        failSince = null;
        Log.Info(quiet ? "controller reconnecting" : "controller disconnected");
        CloseRadial(false);
        CloseKeyboard();
        ReleaseAll();
        try { pad?.SetMotors(0, 0); } catch (Exception) { }
        (pad as IDisposable)?.Dispose();
        pad = null;
        rumble.Clear();
        listening = false;
        Raw = null;
        Live = LiveState.Empty;
        PostStatus();
        if (!quiet)
            Toast("Controller disconnected", Tone.Off);
    }
}
