using System.Runtime.InteropServices;

namespace Padvane.Core;

/// <summary>The "Copy diagnostics" report: plain text to paste into a bug report. Nothing personal beyond what's listed.</summary>
public static class Diagnostics
{
    static readonly string[] Keys =
    [
        "speed", "precision", "boost", "curve", "deadzone", "scroll", "accel", "invert_scroll", "swap_sticks", "magnet",
        "momentum", "rumble", "rumble_strength", "auto_pause_fullscreen", "overlay", "theme", "ui_scale", "admin_mode",
    ];

    public static string WindowsVersion()
    {
        var v = Environment.OSVersion.Version;
        return $"{(v.Build >= 22000 ? "Windows 11" : $"Windows {v.Major}")} (build {v.Build})";
    }

    public static string Report(string appVersion, EngineStatus st, Settings cfg, IReadOnlyDictionary<string, string>? extra = null, IReadOnlyList<string>? log = null)
    {
        var rows = new List<string>
        {
            $"Padvane {appVersion}",
            $"System: {WindowsVersion()}, {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}",
        };
        foreach (var (k, v) in extra ?? new Dictionary<string, string>())
            rows.Add($"{k}: {v}");
        if (st.Connected)
        {
            rows.Add($"Controller: {st.Kind} [{st.Profile}, {st.Style}{(st.Recognized ? "" : ", not recognised")}{(st.Custom ? ", set up by the user" : "")}], " +
                     $"connection: {st.Link ?? "unknown"}, battery: {st.Battery ?? "not reported"}, vibration: {(st.Rumble ? "yes" : "no")}");
            rows.Add($"Mouse mode: {(st.Enabled && !st.AutoPaused ? "on" : "paused")}");
        }
        else
            rows.Add("Controller: not connected");
        if (!Log.Counters.IsEmpty)
            rows.Add("Input filter: " + string.Join(", ", Log.Counters.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}")));
        var values = System.Text.Json.JsonSerializer.SerializeToNode(cfg, SettingsStore.Json)!.AsObject();
        rows.Add("Settings: " + string.Join(", ", Keys.Where(values.ContainsKey).Select(k => $"{k}={values[k]?.ToJsonString()}")));
        rows.Add($"Per-app profiles: {cfg.AppProfiles.Count}, button setups: {cfg.CustomMappings.Count}");
        rows.Add("");
        rows.Add("Recent log:");
        var lines = log ?? Log.Recent();
        rows.AddRange(lines.Count > 0 ? lines : ["(empty)"]);
        return string.Join("\n", rows);
    }
}
