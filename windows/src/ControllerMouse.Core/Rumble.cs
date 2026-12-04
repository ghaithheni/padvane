namespace ControllerMouse.Core;

/// <summary>Vibration patterns: steps of (heavy motor, light motor, seconds), strengths 0..1.</summary>
public static class RumblePatterns
{
    public static readonly IReadOnlyDictionary<string, (double Heavy, double Light, double Seconds)[]> All = Build();

    static Dictionary<string, (double, double, double)[]> Build()
    {
        var p = new Dictionary<string, (double, double, double)[]>
        {
            ["tick"] = [(0.0, 0.45, 0.035)],
            ["click"] = [(0.25, 0.70, 0.045)],
            ["menu"] = [(0.35, 0.55, 0.055)],
            ["bump"] = [(0.75, 0.25, 0.070)],
            ["on"] = [(0.45, 0.45, 0.070), (0, 0, 0.070), (0.90, 0.90, 0.100)],
            ["off"] = [(0.85, 0.60, 0.100), (0.45, 0.30, 0.100), (0.18, 0.10, 0.090)],
            ["connect"] = [(0.40, 0.40, 0.060), (0, 0, 0.060), (0.60, 0.60, 0.060), (0, 0, 0.060), (0.95, 0.95, 0.140)],
            ["profile"] = [(0.20, 0.60, 0.050), (0, 0, 0.070), (0.20, 0.60, 0.050)],
        };
        p["test"] = [.. p["click"], (0, 0, 0.35), .. p["on"], (0, 0, 0.35), .. p["bump"]];
        return p;
    }
}

/// <summary>Plays one pattern at a time; <see cref="Frame"/> says when the motors need a new value.</summary>
public sealed class RumblePlayer
{
    readonly List<(double End, double Heavy, double Light)> steps = [];
    public (double Heavy, double Light) Motors { get; private set; }
    public int Pending => steps.Count;

    /// <summary>Starts a pattern. A one-step tick never cuts a longer status pattern short.</summary>
    public bool Play(string name, double strength, double now)
    {
        if (!RumblePatterns.All.TryGetValue(name, out var pattern))
            return false;
        if (steps.Count > 1 && pattern.Length == 1)
            return false;
        steps.Clear();
        double t = now;
        foreach (var (heavy, light, secs) in pattern)
        {
            t += secs;
            steps.Add((t, heavy * strength, light * strength));
        }
        return true;
    }

    /// <summary>Advances to <paramref name="now"/>. Returns true when the motors must change to <see cref="Motors"/>.</summary>
    public bool Frame(double now)
    {
        while (steps.Count > 0 && now >= steps[0].End)
            steps.RemoveAt(0);
        var want = steps.Count > 0 ? (steps[0].Heavy, steps[0].Light) : (0.0, 0.0);
        if (want == Motors)
            return false;
        Motors = want;
        return true;
    }

    public void Clear() => steps.Clear();

    /// <summary>Makes the next <see cref="Frame"/> send a value even if it equals the last one (new controller).</summary>
    public void ForceNext() => Motors = (-1, -1);
}
