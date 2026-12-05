using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Padvane.Core;

public sealed class AppProfile
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Apps { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> Buttons { get; set; } = Settings.EmptyButtons();
}

/// <summary>
/// Every setting, with the same names as config.json. The engine reads these live while the window
/// changes them: plain values can change any time; lists and dictionaries are replaced (never edited
/// in place) and followed by <see cref="Touch"/>.
/// </summary>
public sealed class Settings
{
    public int Speed { get; set; } = 18;
    public int Precision { get; set; } = 30;
    public int Boost { get; set; } = 220;
    public double Curve { get; set; } = 2.0;
    public int Deadzone { get; set; } = 18;
    public int Scroll { get; set; } = 6;
    public bool Accel { get; set; } = true;
    public bool InvertScroll { get; set; }
    public bool SwapSticks { get; set; }
    public bool Notifications { get; set; } = true;
    public bool Rumble { get; set; } = true;
    public bool AutoPauseFullscreen { get; set; }
    public bool StartMinimized { get; set; }
    public bool TrayHintShown { get; set; }
    public bool LocateOnResume { get; set; } = true;
    public bool Onboarded { get; set; }
    public string? Geometry { get; set; }
    [JsonPropertyName("kb_v1")] public bool KbV1 { get; set; }
    public List<string> RadialItems { get; set; } = [.. Actions.DefaultRadial];
    public string Theme { get; set; } = "dark";
    public string Accent { get; set; } = "cobalt";
    public double UiScale { get; set; } = 1.0;
    public bool Momentum { get; set; } = true;
    public bool Magnet { get; set; } = true;
    public bool Crosshair { get; set; } = true;
    public int RumbleStrength { get; set; } = 70;
    public bool RumbleClicks { get; set; } = true;
    public bool RumbleNav { get; set; } = true;
    public bool RumbleEdges { get; set; } = true;
    public bool RumbleModes { get; set; } = true;
    public bool Overlay { get; set; }
    public string OverlayCorner { get; set; } = "br";
    public string OverlaySize { get; set; } = "m";
    public int OverlayOpacity { get; set; } = 90;
    public bool OverlayNames { get; set; } = true;
    public bool OverlayAutohide { get; set; }
    public bool StartWithWindows { get; set; }
    public bool AdminMode { get; set; }
    public bool SteamWarning { get; set; } = true;
    public bool AutoUpdateCheck { get; set; } = true;
    public double LastUpdateCheck { get; set; }
    public string SkipVersion { get; set; } = "";
    public List<AppProfile> AppProfiles { get; set; } = [];
    public Dictionary<string, Dictionary<string, string>> Profiles { get; set; } = EmptyButtons();
    /// <summary>Button setups made in the app: controller model id -> SDL mapping.</summary>
    public Dictionary<string, string> CustomMappings { get; set; } = [];

    /// <summary>Bumped whenever buttons, profiles or the quick menu change (the engine rebuilds its layout).</summary>
    [JsonIgnore] public int Version { get; private set; }
    public void Touch() => Version++;

    public static Dictionary<string, Dictionary<string, string>> EmptyButtons() =>
        new() { ["generic"] = [], ["xinput"] = [] };

    public bool RumbleCategory(RumbleCategory cat) => cat switch
    {
        Core.RumbleCategory.Clicks => RumbleClicks,
        Core.RumbleCategory.Nav => RumbleNav,
        Core.RumbleCategory.Edges => RumbleEdges,
        Core.RumbleCategory.Modes => RumbleModes,
        _ => true,
    };

    public AppProfile? FindAppProfile(string? id) =>
        id is null ? null : AppProfiles.FirstOrDefault(p => p.Id == id);

    /// <summary>Button layout for a controller type, plus the overrides of an app profile.</summary>
    public Dictionary<string, string> Mapping(string profile, string? appProfile = null)
    {
        var m = Actions.DefaultMappings.TryGetValue(profile, out var d) ? new Dictionary<string, string>(d) : [];
        if (Profiles.TryGetValue(profile, out var mine))
            foreach (var (b, a) in mine) m[b] = a;
        if (FindAppProfile(appProfile) is { } p && p.Buttons.TryGetValue(profile, out var over))
            foreach (var (b, a) in over) m[b] = a;
        return m;
    }
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };

    static readonly PropertyInfo[] Props = typeof(Settings)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.CanWrite && p.GetSetMethod() is not null && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
        .ToArray();

    public static string JsonName(PropertyInfo p) =>
        p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? JsonNamingPolicy.SnakeCaseLower.ConvertName(p.Name);

    public static IEnumerable<string> Keys => Props.Select(JsonName);

    /// <summary>Defaults + saved values: unknown keys are ignored, values of the wrong type are repaired.</summary>
    public static Settings Merge(JsonNode? data)
    {
        var s = new Settings();
        if (data is JsonObject obj)
        {
            foreach (var p in Props)
            {
                var key = JsonName(p);
                if (!obj.TryGetPropertyValue(key, out var v))
                    continue;
                if (key == "profiles") { s.Profiles = CleanButtons(v); continue; }
                if (key == "app_profiles") { s.AppProfiles = CleanAppProfiles(v); continue; }
                try
                {
                    var value = v?.Deserialize(p.PropertyType, Json);
                    if (value is not null || Nullable(p))
                        p.SetValue(s, value);
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { }
            }
        }
        s.CustomMappings = s.CustomMappings
            .Where(kv => kv.Key.Length == 32 && kv.Value.StartsWith(kv.Key + ",", StringComparison.Ordinal) && kv.Value.Length < 4000)
            .ToDictionary();
        if (s.RadialItems is not { Count: 8 } || s.RadialItems.Any(i => !Actions.IsKnown(i)))
            s.RadialItems = [.. Actions.DefaultRadial];
        if (!s.KbV1)   // one-time upgrade: the controller keyboard replaces Windows' on-screen keyboard
        {
            s.RadialItems = s.RadialItems.Select(i => i == "osk" ? "keyboard" : i).ToList();
            s.KbV1 = true;
        }
        return s;
    }

    static bool Nullable(PropertyInfo p) =>
        new NullabilityInfoContext().Create(p).WriteState == NullabilityState.Nullable;

    /// <summary>Keep only known controller types and known actions from a button layout.</summary>
    public static Dictionary<string, Dictionary<string, string>> CleanButtons(JsonNode? node)
    {
        var outp = Settings.EmptyButtons();
        if (node is not JsonObject obj)
            return outp;
        foreach (var (pad, m) in obj)
        {
            if (!outp.ContainsKey(pad) || m is not JsonObject map)
                continue;
            foreach (var (b, a) in map)
                if (a is JsonValue av && av.TryGetValue(out string? act) && Actions.IsKnown(act))
                    outp[pad][b] = act!;
        }
        return outp;
    }

    public static List<AppProfile> CleanAppProfiles(JsonNode? node)
    {
        var outp = new List<AppProfile>();
        var ids = new HashSet<string>();
        if (node is not JsonArray arr)
            return outp;
        foreach (var item in arr)
        {
            if (item is not JsonObject p)
                continue;
            var name = Str(p["name"])?.Trim();
            if (string.IsNullOrEmpty(name))
                continue;
            var id = Str(p["id"]);
            if (string.IsNullOrEmpty(id) || ids.Contains(id))
                id = NewId();
            ids.Add(id);
            var apps = (p["apps"] as JsonArray ?? [])
                .Select(Str).Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a!.ToLowerInvariant()).ToList();
            outp.Add(new AppProfile
            {
                Id = id, Name = name.Length > 60 ? name[..60] : name, Apps = apps, Buttons = CleanButtons(p["buttons"]),
            });
        }
        return outp;
    }

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    // ---- files ----
    /// <summary>The last <see cref="Load"/> found the settings file damaged and started from the defaults.</summary>
    public static bool Damaged { get; private set; }

    public static Settings Load(string path, IEnumerable<string>? importFrom = null)
    {
        foreach (var candidate in new[] { path }.Concat(importFrom ?? []))
        {
            try
            {
                var s = Merge(JsonNode.Parse(File.ReadAllText(candidate)));
                if (candidate != path)
                {
                    Log.Info($"imported settings from {candidate}");
                    Save(s, path);
                }
                return s;
            }
            catch (JsonException e) when (candidate == path)
            {
                // damaged file: keep a copy instead of silently overwriting the person's setup with defaults
                string keep = $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss}";
                try { File.Copy(path, keep, overwrite: true); }
                catch (Exception c) when (c is IOException or UnauthorizedAccessException) { keep = "(couldn't keep a copy)"; }
                Log.Info($"settings file was damaged ({e.Message}); starting fresh, the old file is kept as {keep}");
                Damaged = true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return Merge(null);
    }

    /// <summary>An independent copy (nothing shared), for undo.</summary>
    public static Settings Clone(Settings s) => Merge(JsonNode.Parse(JsonSerializer.Serialize(s, Json)));

    public static void Save(Settings s, string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Json));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Info($"couldn't save settings: {e.Message}");
        }
    }
}
