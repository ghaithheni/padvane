using System.Text;
using Padvane.Core.Native;

namespace Padvane.Core.Windows;

/// <summary>
/// Controllers through SDL3: thousands of known models (Xbox, PlayStation, Switch, 8BitDo and more) with their
/// real names, vibration and battery, and any other joystick as a generic pad until it is set up.
/// Falls back to <see cref="WindowsPads"/> (XInput / WinMM) when SDL3.dll is missing.
/// All calls must come from one thread (the engine's).
/// </summary>
public sealed class SdlPads : IPadProvider
{
    readonly WindowsPads fallback = new();
    IReadOnlyDictionary<string, string> mappings = new Dictionary<string, string>();
    bool started, failed;
    SdlDevice? current;

    bool Start()
    {
        if (started || failed)
            return started;
        try
        {
            Sdl.SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");   // we never have the focus
            Sdl.SDL_SetHint("SDL_JOYSTICK_THREAD", "1");
            Sdl.SDL_SetHint("SDL_NO_SIGNAL_HANDLERS", "1");
            if (!Sdl.SDL_Init(Sdl.InitGamepad))
            {
                Log.Info("SDL couldn't start, using Windows' controller support: " + Sdl.Str(Sdl.SDL_GetError()));
                failed = true;
                return false;
            }
            Sdl.SDL_SetJoystickEventsEnabled(false);   // we poll; no event queue to fill up
            Sdl.SDL_SetGamepadEventsEnabled(false);
            foreach (var (guid, m) in mappings)
                if (Sdl.SDL_AddGamepadMapping(m) < 0)
                    Log.Info($"couldn't use the button setup for {guid}: {Sdl.Str(Sdl.SDL_GetError())}");
            started = true;
            Log.Info($"SDL {Version()} ready, {mappings.Count} button setup(s)");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Log.Info("SDL3 isn't available, using Windows' controller support: " + e.Message);
            failed = true;
        }
        return started;
    }

    static string Version()
    {
        int v = Sdl.SDL_GetVersion();
        return $"{v / 1000000}.{v / 1000 % 1000}.{v % 1000}";
    }

    /// <summary>SDL's hidden windows live on this thread: keep their messages flowing.</summary>
    internal static void Pump()
    {
        while (User32.PeekMessageW(out var msg, 0, 0, 0, 1) != 0)   // PM_REMOVE
        {
            User32.TranslateMessage(msg);
            User32.DispatchMessageW(msg);
        }
        Sdl.SDL_UpdateJoysticks();
    }

    public void UseMappings(IReadOnlyDictionary<string, string> m)
    {
        mappings = new Dictionary<string, string>(m);
        if (!started)
            return;
        // restarting SDL drops every mapping added before, so a removed setup really goes away
        current?.Dispose();
        current = null;
        Sdl.SDL_QuitSubSystem(Sdl.InitGamepad);
        started = false;
    }

    public IPad? Find()
    {
        if (!Start())
            return fallback.Find();
        Pump();
        var ids = Sdl.Joysticks();
        if (ids.Length == 0)
            return null;
        current?.Dispose();
        current = null;
        // a controller SDL knows beats one it doesn't
        foreach (var id in ids.OrderBy(i => Sdl.SDL_IsGamepad(i) ? 0 : 1))
        {
            try
            {
                current = Sdl.SDL_IsGamepad(id) ? SdlGamepad.Open(id, this) : SdlJoystick.Open(id, this);
            }
            catch (InvalidOperationException e)
            {
                Log.Info($"couldn't open {Sdl.Str(Sdl.SDL_GetJoystickNameForID(id))}: {e.Message}");
            }
            if (current is not null)
                return current;
        }
        return null;
    }

    internal void Closed(SdlDevice d)
    {
        if (current == d)
            current = null;
    }

    // SDL doesn't know the connection of XInput pads: then the HID device path tells
    public string? Link() => started ? current is null ? null : current.Link() ?? fallback.Link(current.Vendor, current.Product) : fallback.Link();

    public string Describe()
    {
        var sb = new StringBuilder();
        if (started)
        {
            sb.AppendLine($"SDL {Version()}");
            Pump();
            var ids = Sdl.Joysticks();
            sb.AppendLine($"Controllers SDL sees: {ids.Length}");
            foreach (var id in ids)
            {
                bool known = Sdl.SDL_IsGamepad(id);
                sb.AppendLine($"  - {Sdl.Str(Sdl.SDL_GetJoystickNameForID(id))}  |  {(known ? "recognised" : "not recognised")}" +
                              $"  |  VID {Sdl.SDL_GetJoystickVendorForID(id):X4} PID {Sdl.SDL_GetJoystickProductForID(id):X4}" +
                              $"  |  GUID {Sdl.Guid(id)}" + (mappings.ContainsKey(Sdl.Guid(id)) ? "  |  set up in the app" : ""));
            }
        }
        else
            sb.AppendLine(failed ? "SDL: not available" : "SDL: not started");
        sb.Append(fallback.Describe());
        return sb.ToString();
    }
}

/// <summary>One open SDL controller: what plain joysticks and known gamepads share.</summary>
public abstract class SdlDevice : IPad, IDisposable
{
    protected readonly nint joy;
    readonly SdlPads owner;
    readonly string path;
    bool closed;

    protected SdlDevice(uint id, nint joy, SdlPads owner)
    {
        this.joy = joy;
        this.owner = owner;
        Guid = Sdl.Guid(id);
        path = Sdl.Str(Sdl.SDL_GetJoystickPathForID(id)).ToLowerInvariant();
        Name = Sdl.Str(Sdl.SDL_GetJoystickNameForID(id)).Trim();
        if (Name.Length == 0)
            Name = "Game controller";
        Vendor = Sdl.SDL_GetJoystickVendorForID(id);
        Product = Sdl.SDL_GetJoystickProductForID(id);
        CanRumble = Sdl.SDL_GetBooleanProperty(Sdl.SDL_GetJoystickProperties(joy), "SDL.joystick.cap.rumble", false);
    }

    public string Name { get; protected set; }
    public ushort Vendor { get; }
    public ushort Product { get; }
    public string? Guid { get; }
    public abstract string Profile { get; }
    public abstract string Kind { get; }
    public abstract IReadOnlyList<string> ButtonIds { get; }
    public bool CanRumble { get; }
    public abstract bool HasTriggers { get; }
    public abstract (int Left, int Right) StickButtons { get; }
    public virtual string Style => "generic";
    public virtual bool Recognized => false;

    protected abstract bool Read(out PadState state);

    public bool TryRead(out PadState state)
    {
        state = default;
        if (closed)
            return false;
        SdlPads.Pump();
        return Sdl.SDL_JoystickConnected(joy) && Read(out state);
    }

    public string? Battery()
    {
        if (closed)
            return null;
        return Sdl.SDL_GetJoystickPowerInfo(joy, out int pct) switch
        {
            Sdl.PowerOnBattery when pct >= 0 => pct <= 5 ? "empty" : pct <= 30 ? "low" : pct <= 70 ? "medium" : "full",
            // a cable-only pad also says "charging", so all of these just mean plugged in
            Sdl.PowerCharging or Sdl.PowerNoBattery or Sdl.PowerCharged => "wired",
            _ => null,
        };
    }

    internal string? Link()
    {
        if (closed)
            return null;
        return Sdl.SDL_GetJoystickConnectionState(joy) switch
        {
            Sdl.ConnectionWired => "usb",
            Sdl.ConnectionWireless => path.Contains("{00001124-") || path.Contains("{00001812-") || path.Contains("bth") ? "bluetooth" : "wireless",
            _ => null,
        };
    }

    public void SetMotors(double heavy, double light)
    {
        if (!closed && CanRumble)   // a time limit, so a crash can't leave it buzzing
            Sdl.SDL_RumbleJoystick(joy, (ushort)(Math.Clamp(heavy, 0, 1) * 65535), (ushort)(Math.Clamp(light, 0, 1) * 65535), 2000);
    }

    public RawState? ReadRaw()
    {
        if (closed || !Sdl.SDL_JoystickConnected(joy))
            return null;
        var b = new bool[Math.Clamp(Sdl.SDL_GetNumJoystickButtons(joy), 0, 64)];
        for (int i = 0; i < b.Length; i++)
            b[i] = Sdl.SDL_GetJoystickButton(joy, i);
        var a = new short[Math.Clamp(Sdl.SDL_GetNumJoystickAxes(joy), 0, 16)];
        for (int i = 0; i < a.Length; i++)
            a[i] = Sdl.SDL_GetJoystickAxis(joy, i);
        var h = new byte[Math.Clamp(Sdl.SDL_GetNumJoystickHats(joy), 0, 4)];
        for (int i = 0; i < h.Length; i++)
            h[i] = Sdl.SDL_GetJoystickHat(joy, i);
        return new RawState(b, a, h);
    }

    protected abstract void Close();

    public void Dispose()
    {
        if (closed)
            return;
        closed = true;
        try { Close(); }
        catch (Exception) { }
        owner.Closed(this);
    }
}

/// <summary>A controller SDL knows: buttons by position (A = bottom), names by its real labels.</summary>
public sealed class SdlGamepad : SdlDevice
{
    // the 16 buttons every layout shares, in the XInput order, then the extras some controllers have
    static readonly (string Id, int Button)[] Base =
    [
        ("A", 0), ("B", 1), ("X", 2), ("Y", 3), ("LB", 9), ("RB", 10), ("LT", -1), ("RT", -1), ("Back", 4), ("Start", 6),
        ("LS", 7), ("RS", 8), ("Up", 11), ("Down", 12), ("Left", 13), ("Right", 14),
    ];
    static readonly (string Id, int Button)[] Extra =
        [("Guide", 5), ("Misc", 15), ("Touchpad", 20), ("P1", 16), ("P2", 18), ("P3", 17), ("P4", 19)];

    readonly nint pad;
    readonly string[] ids;
    readonly int[] buttons;
    readonly TriggerSwitch lt = new(), rt = new();

    SdlGamepad(uint id, nint pad, SdlPads owner) : base(id, Sdl.SDL_GetGamepadJoystick(pad), owner)
    {
        this.pad = pad;
        var name = Sdl.Str(Sdl.SDL_GetGamepadName(pad)).Trim();
        if (name.Length > 0)
            Name = name;
        var all = Base.Concat(Extra.Where(e => Sdl.SDL_GamepadHasButton(pad, e.Button))).ToArray();
        ids = [.. all.Select(a => a.Id)];
        buttons = [.. all.Select(a => a.Button)];
        Style = Sdl.SDL_GetGamepadButtonLabel(pad, 0) switch
        {
            Sdl.LabelCross => "playstation",
            Sdl.LabelB => "nintendo",
            _ => "xbox",
        };
    }

    internal static SdlGamepad? Open(uint id, SdlPads owner)
    {
        nint p = Sdl.SDL_OpenGamepad(id);
        if (p == 0)
            throw new InvalidOperationException(Sdl.Str(Sdl.SDL_GetError()));
        return new SdlGamepad(id, p, owner);
    }

    public override string Profile => "xinput";
    public override string Kind => Name;
    public override string Style { get; }
    public override bool Recognized => true;
    public override IReadOnlyList<string> ButtonIds => ids;
    public override bool HasTriggers => true;
    public override (int Left, int Right) StickButtons => (10, 11);

    protected override bool Read(out PadState state)
    {
        ulong bits = 0;
        for (int i = 0; i < buttons.Length; i++)
            if (buttons[i] >= 0 && Sdl.SDL_GetGamepadButton(pad, buttons[i]))
                bits |= 1UL << i;
        double ltv = Math.Max(0, (int)Sdl.SDL_GetGamepadAxis(pad, Sdl.AxisLeftTrigger)) / 32767.0;
        double rtv = Math.Max(0, (int)Sdl.SDL_GetGamepadAxis(pad, Sdl.AxisRightTrigger)) / 32767.0;
        if (lt.Update((byte)(ltv * 255))) bits |= 1UL << 6;
        if (rt.Update((byte)(rtv * 255))) bits |= 1UL << 7;
        // SDL's Y axes point down, ours point up
        state = new PadState(bits,
            Axis(Sdl.AxisLeftX), -Axis(Sdl.AxisLeftY), Axis(Sdl.AxisRightX), -Axis(Sdl.AxisRightY), ltv, rtv);
        return true;
    }

    double Axis(int a) => Math.Max(-1, Sdl.SDL_GetGamepadAxis(pad, a) / 32767.0);

    protected override void Close() => Sdl.SDL_CloseGamepad(pad);
}

/// <summary>A joystick SDL has no layout for: numbered buttons until the user sets it up.</summary>
public sealed class SdlJoystick : SdlDevice
{
    readonly int n, axes;
    readonly bool hat;
    readonly string[] ids;

    SdlJoystick(uint id, nint joy, SdlPads owner) : base(id, joy, owner)
    {
        n = Math.Clamp(Sdl.SDL_GetNumJoystickButtons(joy), 0, 32);
        axes = Sdl.SDL_GetNumJoystickAxes(joy);
        hat = Sdl.SDL_GetNumJoystickHats(joy) > 0;
        ids = [.. Enumerable.Range(1, n).Select(i => i.ToString()), "Up", "Down", "Left", "Right"];
    }

    internal static SdlJoystick? Open(uint id, SdlPads owner)
    {
        nint j = Sdl.SDL_OpenJoystick(id);
        if (j == 0)
            throw new InvalidOperationException(Sdl.Str(Sdl.SDL_GetError()));
        return new SdlJoystick(id, j, owner);
    }

    public override string Profile => "generic";
    public override string Kind => $"{Name}  ·  {n} buttons";
    public override IReadOnlyList<string> ButtonIds => ids;
    public override bool HasTriggers => false;
    public override (int Left, int Right) StickButtons => (n >= 11 ? 10 : -1, n >= 12 ? 11 : -1);

    protected override bool Read(out PadState state)
    {
        ulong b = 0;
        for (int i = 0; i < n; i++)
            if (Sdl.SDL_GetJoystickButton(joy, i))
                b |= 1UL << i;
        if (hat)
        {
            byte h = Sdl.SDL_GetJoystickHat(joy, 0);
            if ((h & 1) != 0) b |= 1UL << n;          // up
            if ((h & 4) != 0) b |= 1UL << (n + 1);    // down
            if ((h & 8) != 0) b |= 1UL << (n + 2);    // left
            if ((h & 2) != 0) b |= 1UL << (n + 3);    // right
        }
        state = new PadState(b, A(0), -A(1), A(2), -A(3));
        return true;
    }

    double A(int i) => i < axes ? Math.Max(-1, Sdl.SDL_GetJoystickAxis(joy, i) / 32767.0) : 0;

    protected override void Close() => Sdl.SDL_CloseJoystick(joy);
}
