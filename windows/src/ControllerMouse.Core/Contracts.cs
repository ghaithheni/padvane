namespace ControllerMouse.Core;

public enum MouseButton { Left, Right, Middle }
public enum Tone { On, Off, Paused, Info }
public enum RumbleCategory { None, Clicks, Nav, Edges, Modes }

/// <summary>One controller read: pressed buttons as bits (index into <see cref="IPad.ButtonIds"/>), sticks -1..1, triggers 0..1.</summary>
public readonly record struct PadState(ulong Buttons, double LX, double LY, double RX, double RY, double LT = 0, double RT = 0);

public interface IPad
{
    string Profile { get; }   // "xinput" or "generic": picks the button layout
    string Kind { get; }
    IReadOnlyList<string> ButtonIds { get; }
    bool CanRumble { get; }
    bool HasTriggers { get; }
    /// <summary>Indexes of the left and right stick buttons, or -1.</summary>
    (int Left, int Right) StickButtons { get; }
    bool TryRead(out PadState state);
    /// <summary>"wired", "empty", "low", "medium", "full", or null when the controller doesn't say.</summary>
    string? Battery();
    void SetMotors(double heavy, double light);

    /// <summary>Which names the buttons carry: "xbox", "playstation", "nintendo" or "generic".</summary>
    string Style => "xbox";
    /// <summary>False for a controller we don't know the layout of: the app offers to set it up.</summary>
    bool Recognized => true;
    /// <summary>The controller model's id, used to save a button setup for it.</summary>
    string? Guid => null;
    /// <summary>Raw buttons, axes and hats, for the button setup.</summary>
    RawState? ReadRaw() => null;
}

/// <summary>A controller's raw inputs, before any layout is applied (axes -32768..32767, hats as SDL bits).</summary>
public sealed record RawState(bool[] Buttons, short[] Axes, byte[] Hats);

public interface IPadProvider
{
    IPad? Find();
    /// <summary>"usb", "bluetooth", "wireless" or null.</summary>
    string? Link();
    /// <summary>Button setups made in the app (model id -> SDL mapping), applied from the next <see cref="Find"/>.</summary>
    void UseMappings(IReadOnlyDictionary<string, string> mappings) { }
    /// <summary>Every controller Windows and SDL can see, for a bug report.</summary>
    string Describe() => "";
}

public readonly record struct ForegroundInfo(nint Hwnd, int Pid, string Exe, bool Fullscreen);

/// <summary>Everything the engine does to (or asks of) the desktop.</summary>
public interface IDesktop
{
    void MoveMouse(int dx, int dy);
    void MouseButton(MouseButton button, bool down);
    void Wheel(int delta, bool horizontal);
    void Tap(IReadOnlyList<ushort> keys);
    (int X, int Y) CursorPos();
    (int Left, int Top, int Right, int Bottom) VirtualScreen();
    bool CursorOverLink();
    ForegroundInfo Foreground();
    bool SelfElevated { get; }
    bool? IsProcessElevated(int pid);
    bool ToggleOnScreenKeyboard();
}

// ---- engine -> window ----
public abstract record EngineEvent;
public sealed record StatusEvent(EngineStatus Status) : EngineEvent;
public sealed record ToastEvent(string Text, Tone Tone, bool Important = false) : EngineEvent;
public sealed record LocateEvent : EngineEvent;
public sealed record PrecisionEvent(bool On) : EngineEvent;
/// <summary>Controller keyboard: open, close, move (Dx, Dy), press_down, press_up, press_repeat, backspace, space, enter, shift, symbols, caret_left, caret_right.</summary>
public sealed record KeyboardEvent(string Action, int Dx = 0, int Dy = 0) : EngineEvent;
public sealed record CapturedEvent(string Button) : EngineEvent;
/// <summary>Quick menu: open (X, Y, Items), sel (Selected), close.</summary>
public sealed record RadialEvent(string Action, int X = 0, int Y = 0, IReadOnlyList<string>? Items = null, int Selected = -1) : EngineEvent;
public sealed record AdminHintEvent(string Exe) : EngineEvent;
public sealed record DetailsEvent(string Text) : EngineEvent;

public sealed record EngineStatus(
    bool Connected, string Kind, string? Profile, IReadOnlyList<string> Buttons, bool Enabled, bool AutoPaused,
    string? AppProfile, bool Rumble, string? Link, string? Battery,
    string Style = "xbox", bool Recognized = true, string? Guid = null, bool Custom = false);

// ---- window -> engine ----
public abstract record EngineCommand;
/// <summary>Play a vibration pattern; without a category it ignores the vibration switches (test button).</summary>
public sealed record BuzzCommand(string Pattern, RumbleCategory Category = RumbleCategory.None) : EngineCommand;
public sealed record ListenCommand(bool On) : EngineCommand;
public sealed record ToggleCommand : EngineCommand;
public sealed record KeyboardCloseCommand : EngineCommand;
public sealed record KeyboardToggleCommand : EngineCommand;
/// <summary>Button setup: the engine stops acting on the controller and publishes <see cref="Engine.Raw"/>.</summary>
public sealed record SetupCommand(bool On) : EngineCommand;
/// <summary>Button setups changed: reconnect the controller with them.</summary>
public sealed record ReloadPadsCommand : EngineCommand;
/// <summary>Collect controller details for a bug report (answered with a <see cref="DetailsEvent"/>).</summary>
public sealed record DetailsCommand : EngineCommand;

/// <summary>What the host can show. A host without a window (the preview) turns the keyboard and quick menu off.</summary>
[Flags]
public enum EngineFeatures { None = 0, Keyboard = 1, QuickMenu = 2, All = Keyboard | QuickMenu }

/// <summary>Live controller state for the window's controller picture.</summary>
public sealed record LiveState(ulong Buttons, IReadOnlyList<string> Ids, double LX, double LY, double RX, double RY,
                               double LT, double RT, bool HasTriggers)
{
    public static readonly LiveState Empty = new(0, [], 0, 0, 0, 0, 0, 0, false);
    public bool Pressed(string id)
    {
        for (int i = 0; i < Ids.Count; i++)
            if (Ids[i] == id)
                return (Buttons & (1UL << i)) != 0;
        return false;
    }
}
