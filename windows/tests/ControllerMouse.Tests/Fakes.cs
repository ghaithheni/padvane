using ControllerMouse.Core;

namespace ControllerMouse.Tests;

sealed class FakePad : IPad
{
    public static readonly string[] Ids =
        ["A", "B", "X", "Y", "LB", "RB", "LT", "RT", "Back", "Start", "LS", "RS", "Up", "Down", "Left", "Right"];

    public PadState State;
    public bool Fail;
    public readonly List<(double, double)> Motors = [];

    public string Profile => "xinput";
    public string Kind => "Test pad";
    public IReadOnlyList<string> ButtonIds => Ids;
    public bool CanRumble => true;
    public bool HasTriggers => true;
    public (int Left, int Right) StickButtons => (10, 11);

    public bool TryRead(out PadState state)
    {
        state = State;
        return !Fail;
    }

    public string? Battery() => "wired";
    public void SetMotors(double heavy, double light) => Motors.Add((Math.Round(heavy, 3), Math.Round(light, 3)));

    public static ulong Mask(params string[] names) =>
        names.Aggregate(0UL, (m, n) => m | 1UL << Array.IndexOf(Ids, n));
}

sealed class FakePads(FakePad? pad) : IPadProvider
{
    public IPad? Find() => pad;
    public string? Link() => "usb";
}

sealed class FakeDesktop : IDesktop
{
    public readonly List<string> Log = [];
    public (int X, int Y) Cursor = (500, 500);
    public ForegroundInfo Fg = new(1, 4242, "notepad.exe", false);
    public bool? Elevated = false;

    public void MoveMouse(int dx, int dy) { Log.Add($"move {dx},{dy}"); Cursor = (Cursor.X + dx, Cursor.Y + dy); }
    public void MouseButton(MouseButton button, bool down) => Log.Add($"{button} {(down ? "down" : "up")}");
    public void Wheel(int delta, bool horizontal) => Log.Add($"{(horizontal ? "hwheel" : "wheel")} {delta}");
    public void Tap(IReadOnlyList<ushort> keys) => Log.Add("tap " + string.Join("+", keys.Select(k => k.ToString("X2"))));
    public (int X, int Y) CursorPos() => Cursor;
    public (int Left, int Top, int Right, int Bottom) VirtualScreen() => (0, 0, 1919, 1079);
    public bool CursorOverLink() => false;
    public ForegroundInfo Foreground() => Fg;
    public bool SelfElevated => false;
    public bool? IsProcessElevated(int pid) => Elevated;
    public bool ToggleOnScreenKeyboard() { Log.Add("osk"); return true; }

    public IEnumerable<string> Clicks => Log.Where(l => l.EndsWith(" down") || l.EndsWith(" up"));
}

/// <summary>An engine with a connected fake controller, driven frame by frame.</summary>
sealed class Rig
{
    public readonly Settings Cfg = SettingsStore.Merge(null);
    public readonly FakePad Pad = new();
    public readonly FakeDesktop Desk = new();
    public readonly Engine Engine;
    public readonly List<EngineEvent> Events = [];
    public double Now = 100;

    public Rig(EngineFeatures features = EngineFeatures.All)
    {
        Engine = new Engine(Cfg, Desk, new FakePads(Pad)) { Features = features };
        Engine.Posted += Events.Add;
        Frame();   // connects
        Desk.Log.Clear();
        Events.Clear();
    }

    public void Frame(ulong buttons = 0, double lx = 0, double ly = 0, double rx = 0, double ry = 0, double dt = 1 / 120.0)
    {
        Pad.State = new PadState(buttons, lx, ly, rx, ry);
        Engine.Step(Now);
        Now += dt;
    }

    /// <summary>Holds the buttons for n frames.</summary>
    public void Hold(ulong buttons, int frames)
    {
        for (int i = 0; i < frames; i++)
            Frame(buttons);
    }
}
