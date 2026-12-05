namespace Padvane.Core;

/// <summary>How far one stick sits from the centre when nobody touches it.</summary>
public sealed record StickRest(double Drift, double X, double Y);

/// <summary>What a drift check found, and the deadzone it suggests.</summary>
public sealed record DriftResult(StickRest Left, StickRest Right, int Suggested, bool Touched)
{
    public double Worst => Math.Max(Left.Drift, Right.Drift);

    /// <summary>Drift this big is a worn stick: a deadzone that hides it would make the stick feel dead.</summary>
    public bool Worn => Suggested >= DriftCheck.MaxDeadzone && !Touched;
}

/// <summary>
/// Measures stick drift: collect readings for a few seconds while the sticks are left alone, then
/// <see cref="Finish"/> says how far each one rests from the centre and which deadzone covers it.
/// </summary>
public sealed class DriftCheck
{
    public const int MinDeadzone = 5, MaxDeadzone = 40;
    const double Margin = 0.04;        // on top of the measured drift, for a stick that wanders a little more later
    const double TouchedAt = 0.55;     // a reading this far out means a thumb was on the stick

    readonly List<(double LX, double LY, double RX, double RY)> samples = [];

    public int Count => samples.Count;

    public void Add(double lx, double ly, double rx, double ry) => samples.Add((lx, ly, rx, ry));

    public DriftResult Finish()
    {
        var left = Rest(samples.Select(s => (s.LX, s.LY)).ToList());
        var right = Rest(samples.Select(s => (s.RX, s.RY)).ToList());
        bool touched = samples.Any(s => Mag(s.LX, s.LY) > TouchedAt || Mag(s.RX, s.RY) > TouchedAt);
        double worst = Math.Max(left.Drift, right.Drift);
        int suggested = (int)Math.Ceiling((worst + Margin) * 100 - 1e-9);
        return new DriftResult(left, right, Math.Clamp(suggested, MinDeadzone, MaxDeadzone), touched);
    }

    static double Mag(double x, double y) => Math.Sqrt(x * x + y * y);

    /// <summary>The resting offset: the 95th percentile of distances, so one glitchy reading can't decide it.</summary>
    static StickRest Rest(List<(double X, double Y)> points)
    {
        if (points.Count == 0)
            return new StickRest(0, 0, 0);
        var mags = points.Select(p => Mag(p.X, p.Y)).Order().ToList();
        double drift = mags[Math.Min(mags.Count - 1, (int)(mags.Count * 0.95))];
        return new StickRest(drift, points.Average(p => p.X), points.Average(p => p.Y));
    }
}
