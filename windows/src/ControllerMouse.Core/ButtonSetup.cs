namespace ControllerMouse.Core;

/// <summary>
/// "Press each button" setup for a controller SDL doesn't know (or knows wrongly): watches the raw inputs,
/// records which one the user moves for each step and turns the result into an SDL gamepad mapping.
/// </summary>
public sealed class ButtonSetup
{
    /// <summary>One thing to press: our button id, the SDL mapping key, and whether it is a stick direction.</summary>
    public sealed record Step(string Id, string Key, bool Stick = false);

    public static readonly Step[] Steps =
    [
        new("A", "a"), new("B", "b"), new("X", "x"), new("Y", "y"),
        new("Up", "dpup"), new("Down", "dpdown"), new("Left", "dpleft"), new("Right", "dpright"),
        new("LB", "leftshoulder"), new("RB", "rightshoulder"), new("LT", "lefttrigger"), new("RT", "righttrigger"),
        new("Back", "back"), new("Start", "start"), new("Guide", "guide"),
        new("LS", "leftstick"), new("RS", "rightstick"),
        new("LX", "leftx", true), new("LY", "lefty", true), new("RX", "rightx", true), new("RY", "righty", true),
    ];

    const int Moved = 20000, Still = 12000;   // axis travel that counts as pushed / as let go
    const int TriggerButtonFeeds = 8;          // a trigger's button must be held this long before we take it over its axis

    readonly string?[] bound = new string?[Steps.Length];
    RawState? rest;
    bool waitRelease;
    int heldFeeds;
    string? heldButton;

    public int Index { get; private set; }
    public bool Done => Index >= Steps.Length;
    public Step Current => Steps[Math.Min(Index, Steps.Length - 1)];
    public int Bound => bound.Count(b => b is not null);
    public string? BindingOf(string id) => bound[Array.FindIndex(Steps, s => s.Id == id)];
    /// <summary>True until everything is let go after the last capture.</summary>
    public bool WaitingForRelease => waitRelease;

    /// <summary>Feeds one raw read; returns the binding when it completes the current step.</summary>
    public string? Feed(RawState raw)
    {
        if (rest is null || rest.Buttons.Length != raw.Buttons.Length || rest.Axes.Length != raw.Axes.Length || rest.Hats.Length != raw.Hats.Length)
        {
            rest = raw;   // the first read is the controller at rest
            return null;
        }
        if (Done)
            return null;
        if (waitRelease)
        {
            if (Idle(raw))
                waitRelease = false;
            return null;
        }
        var step = Steps[Index];
        string? found = step.Stick ? StickAxis(raw, step.Id) : ButtonInput(raw, step.Key is "lefttrigger" or "righttrigger");
        if (found is null || bound.Contains(found))
            return null;
        bound[Index] = found;
        Index++;
        waitRelease = true;
        heldButton = null;
        return found;
    }

    public void Skip()
    {
        if (Done)
            return;
        bound[Index] = null;
        Index++;
        heldButton = null;
    }

    public void Back()
    {
        if (Index == 0)
            return;
        Index--;
        bound[Index] = null;
        waitRelease = false;
        heldButton = null;
    }

    bool Idle(RawState raw)
    {
        for (int i = 0; i < raw.Buttons.Length; i++)
            if (raw.Buttons[i] && !rest!.Buttons[i])
                return false;
        for (int i = 0; i < raw.Hats.Length; i++)
            if (raw.Hats[i] != rest!.Hats[i])
                return false;
        for (int i = 0; i < raw.Axes.Length; i++)
            if (Math.Abs(raw.Axes[i] - rest!.Axes[i]) > Still)
                return false;
        return true;
    }

    string? ButtonInput(RawState raw, bool trigger)
    {
        string? button = null;
        for (int i = 0; i < raw.Buttons.Length && button is null; i++)
            if (raw.Buttons[i] && !rest!.Buttons[i])
                button = $"b{i}";
        string? hat = null;
        for (int h = 0; h < raw.Hats.Length && hat is null; h++)
            foreach (int bit in new[] { 1, 2, 4, 8 })
                if ((raw.Hats[h] & bit) != 0 && (rest!.Hats[h] & bit) == 0)
                {
                    hat = $"h{h}.{bit}";
                    break;
                }
        string? axis = AnyAxis(raw);
        if (!trigger)
            return button ?? hat ?? axis;
        // many triggers report a button and an axis: the axis gives the gradual squeeze, so wait a moment for it
        if (axis is not null)
            return axis;
        if (button is null || button != heldButton)
        {
            heldButton = button;
            heldFeeds = 0;
            return hat;
        }
        return ++heldFeeds >= TriggerButtonFeeds ? button : null;
    }

    string? AnyAxis(RawState raw)
    {
        int best = -1, dev = Moved;
        for (int i = 0; i < raw.Axes.Length; i++)
        {
            int d = Math.Abs(raw.Axes[i] - rest!.Axes[i]);
            if (d > dev)
                (best, dev) = (i, d);
        }
        if (best < 0)
            return null;
        int r = rest!.Axes[best], v = raw.Axes[best];
        if (Math.Abs(r) < Still)
            return (v > r ? "+a" : "-a") + best;   // half of a centred axis
        return r < 0 ? $"a{best}" : $"a{best}~";   // an axis that rests at one end (most analog triggers)
    }

    string? StickAxis(RawState raw, string id)
    {
        int best = -1, dev = Moved;
        for (int i = 0; i < raw.Axes.Length; i++)
        {
            if (Math.Abs((int)rest!.Axes[i]) >= Still)
                continue;   // triggers rest at one end, sticks in the middle
            int d = Math.Abs(raw.Axes[i] - rest.Axes[i]);
            if (d > dev)
                (best, dev) = (i, d);
        }
        if (best < 0)
            return null;
        // one stick axis can't serve two directions
        for (int s = 0; s < Steps.Length; s++)
            if (Steps[s].Stick && Steps[s].Id != id && bound[s]?.TrimEnd('~') == $"a{best}")
                return null;
        // the steps ask for right and down, which are SDL's positive directions
        return raw.Axes[best] > rest!.Axes[best] ? $"a{best}" : $"a{best}~";
    }

    /// <summary>The SDL mapping line for this controller.</summary>
    public string Mapping(string guid, string name)
    {
        var clean = new string(name.Where(c => c is not (',' or '\r' or '\n')).ToArray()).Trim();
        var parts = Steps.Select((s, i) => bound[i] is { } b ? $"{s.Key}:{b}" : null).Where(p => p is not null);
        return $"{guid},{(clean.Length > 0 ? clean : "Game controller")},{string.Join(",", parts)},platform:Windows,";
    }
}
