using System.Text.Json;
using System.Text.Json.Nodes;

namespace Padvane.Core;

/// <summary>What an imported file turned out to hold.</summary>
public abstract record ImportedFile;
public sealed record ImportedProfile(AppProfile Profile) : ImportedFile;
public sealed record ImportedDefault(Dictionary<string, Dictionary<string, string>> Buttons, List<string>? RadialItems) : ImportedFile;
public sealed record ImportedBackup(Settings Settings) : ImportedFile;

/// <summary>
/// Shared profile files and backups (.cmprofile). The same format as the Python version, so files
/// made by either one open in the other.
/// </summary>
public static class ProfileFiles
{
    public const string Extension = ".cmprofile";
    const int Format = 1;
    static readonly string[] AppNames = ["Padvane", "Controller Mouse"];

    /// <summary>Settings a backup leaves out: they belong to this PC, not to the person's setup.</summary>
    public static readonly string[] BackupSkip = ["geometry", "tray_hint_shown", "onboarded", "last_update_check", "skip_version"];

    /// <summary>Restoring a backup keeps these as they are on this PC.</summary>
    public static readonly string[] RestoreKeep = ["geometry", "tray_hint_shown", "onboarded", "admin_mode", "start_with_windows", "last_update_check", "skip_version"];

    static JsonObject Wrap(string type, JsonNode data, string version) => new()
    {
        ["app"] = "Padvane", ["format"] = Format, ["version"] = version, ["type"] = type, ["data"] = data,
    };

    static JsonNode? Node<T>(T value) => JsonSerializer.SerializeToNode(value, SettingsStore.Json);

    public static JsonObject Profile(AppProfile p, string version) =>
        Wrap("profile", new JsonObject { ["name"] = p.Name, ["apps"] = Node(p.Apps), ["buttons"] = Node(p.Buttons) }, version);

    public static JsonObject Default(Settings s, string version) =>
        Wrap("default", new JsonObject { ["buttons"] = Node(s.Profiles), ["radial_items"] = Node(s.RadialItems) }, version);

    public static JsonObject Backup(Settings s, string version)
    {
        var data = (JsonObject)Node(s)!;
        foreach (var k in BackupSkip)
            data.Remove(k);
        return Wrap("backup", data, version);
    }

    /// <summary>Checks and cleans a loaded file. Throws <see cref="FormatException"/> with a reason a person can read.</summary>
    public static ImportedFile Parse(JsonNode? file)
    {
        if (file is not JsonObject o || !(o["app"] is JsonValue a && a.TryGetValue(out string? app) && AppNames.Contains(app))
            || o["data"] is not JsonObject body)
            throw new FormatException("it isn't a Padvane file");
        string? type = o["type"] is JsonValue t && t.TryGetValue(out string? ty) ? ty : null;
        switch (type)
        {
            case "profile":
            {
                var copy = (JsonObject)body.DeepClone();
                copy["id"] = null;
                var cleaned = SettingsStore.CleanAppProfiles(new JsonArray(copy));
                return cleaned.Count == 1 ? new ImportedProfile(cleaned[0]) : throw new FormatException("the profile is empty or damaged");
            }
            case "default":
            {
                List<string>? items = null;
                if (body["radial_items"] is JsonArray arr && arr.Count == 8)
                {
                    var list = arr.Select(n => n is JsonValue v && v.TryGetValue(out string? s) ? s : null).ToList();
                    if (list.All(Actions.IsKnown))
                        items = list!;
                }
                return new ImportedDefault(SettingsStore.CleanButtons(body["buttons"]), items);
            }
            case "backup":
                return new ImportedBackup(SettingsStore.Merge(body));
            default:
                throw new FormatException("this kind of file needs a newer version of Padvane");
        }
    }

    /// <summary>"Browser", "Browser 2", "Browser 3"… whichever isn't taken.</summary>
    public static string UniqueName(string name, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string outp = name;
        for (int n = 2; set.Contains(outp); n++)
            outp = $"{name} {n}";
        return outp;
    }

    /// <summary>A safe file name for an export.</summary>
    public static string FileName(string name)
    {
        var safe = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_').ToArray()).Trim();
        return (safe.Length > 0 ? safe : "profile") + Extension;
    }
}
