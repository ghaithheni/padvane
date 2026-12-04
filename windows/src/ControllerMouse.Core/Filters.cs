namespace ControllerMouse.Core;

/// <summary>
/// A button change only counts once it's seen on two reads in a row (about 8 ms).
/// Filters single-read glitches and switch bounce, which showed up as stray clicks.
/// </summary>
public sealed class Debouncer
{
    ulong? cand;
    int candN;
    public ulong Stable { get; private set; }
    /// <summary>Called with the buttons that flickered for one read only.</summary>
    public Action<ulong>? Glitch;

    public ulong Feed(ulong raw)
    {
        if (raw == cand)
            candN++;
        else
        {
            if (candN == 1 && cand is { } c && c != Stable)
                Glitch?.Invoke(c ^ Stable);
            cand = raw;
            candN = 1;
        }
        if (raw != Stable && candN >= 2)
            Stable = raw;
        return Stable;
    }

    public void Reset() { Stable = 0; cand = null; candN = 0; }
}

/// <summary>
/// Ignores a stick's click button when it goes down while that stick is pushed to the edge:
/// on many pads a hard push presses the stick button by accident. Ignored until released.
/// </summary>
public sealed class StickGuard
{
    ulong guarded;
    public Action<int>? Ignored;

    public ulong Apply(ulong ids, ulong prev, (int Left, int Right) sticks, double lx, double ly, double rx, double ry)
    {
        Check(sticks.Left, lx, ly, ids, prev);
        Check(sticks.Right, rx, ry, ids, prev);
        return ids & ~guarded;
    }

    void Check(int b, double x, double y, ulong ids, ulong prev)
    {
        if (b < 0)
            return;
        ulong bit = 1UL << b;
        if ((ids & bit) != 0 && (prev & bit) == 0 && (guarded & bit) == 0 && Math.Sqrt(x * x + y * y) > 0.9)
        {
            guarded |= bit;
            Ignored?.Invoke(b);
        }
        else if ((ids & bit) == 0)
            guarded &= ~bit;
    }

    public void Reset() => guarded = 0;
}

/// <summary>Trigger press with hysteresis: down above 60, up below 30, so a resting trigger near the line can't flicker.</summary>
public sealed class TriggerSwitch
{
    bool on;
    public bool Update(byte value) => on = value > (on ? 30 : 60);
}

public static class StickMath
{
    /// <summary>Normalize a stick (-1..1) with a radial deadzone and a response curve.</summary>
    public static (double X, double Y) Normalize(double x, double y, double deadzone, double curve)
    {
        double mag = Math.Sqrt(x * x + y * y);
        if (mag < deadzone || mag == 0)
            return (0, 0);
        double scaled = Math.Pow(Math.Min((mag - deadzone) / (1 - deadzone), 1.0), curve);
        return (x / mag * scaled, y / mag * scaled);
    }

    /// <summary>Quick-menu slot (0 = top, clockwise) for a stick direction, or -1 near the centre.</summary>
    public static int RadialSlot(double x, double y)
    {
        if (Math.Sqrt(x * x + y * y) < 0.5)
            return -1;
        double angle = (Math.Atan2(x, y) * 180 / Math.PI % 360 + 360) % 360;
        return (int)((angle + 22.5) / 45) % 8;
    }
}
