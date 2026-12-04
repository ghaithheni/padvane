using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Padvane.Core;

public sealed record ReleaseInfo(string Version, string Url, string Notes);

public sealed class UpdateException(string message) : Exception(message);

/// <summary>
/// Looks for a newer release on GitHub. It only tells: installing comes with the installer, which can
/// replace the app safely.
/// </summary>
public static partial class Updates
{
    public const string Repo = "ghaithheni/padvane";
    const string Api = $"https://api.github.com/repos/{Repo}/releases?per_page=20";

    [GeneratedRegex(@"^\s*v?(\d+)\.(\d+)(?:\.(\d+))?(?:[-.]?([0-9A-Za-z.]+))?\s*$")]
    private static partial Regex VersionPattern();

    /// <summary>"v0.10.2-beta" -> (0, 10, 2, false, "beta"). A final release sorts above pre-releases of the same number.</summary>
    public static (int Major, int Minor, int Patch, bool Final, string Pre)? Parse(string? v)
    {
        var m = VersionPattern().Match(v ?? "");
        if (!m.Success)
            return null;
        string pre = m.Groups[4].Value.ToLowerInvariant();
        static bool Num(Group g, out int n) => int.TryParse(g.Value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n);
        int patch = 0;
        if (!Num(m.Groups[1], out int major) || !Num(m.Groups[2], out int minor) || (m.Groups[3].Success && !Num(m.Groups[3], out patch)))
            return null;   // a number too big to be a real version
        return (major, minor, patch, pre.Length == 0, pre);
    }

    public static bool IsNewer(string candidate, string current)
    {
        if (Parse(candidate) is not { } a || Parse(current) is not { } b)
            return false;
        int c = a.Major.CompareTo(b.Major);
        if (c == 0) c = a.Minor.CompareTo(b.Minor);
        if (c == 0) c = a.Patch.CompareTo(b.Patch);
        if (c == 0) c = a.Final.CompareTo(b.Final);
        if (c == 0) c = string.CompareOrdinal(a.Pre, b.Pre);
        return c > 0;
    }

    /// <summary>The newest release that isn't a draft (pre-releases count: this is a beta), from the GitHub list.</summary>
    public static ReleaseInfo? PickLatest(JsonNode? releases)
    {
        ReleaseInfo? best = null;
        if (releases is not JsonArray arr)
            return null;
        foreach (var r in arr.OfType<JsonObject>())
        {
            if (r["draft"] is JsonValue d && d.TryGetValue(out bool draft) && draft)
                continue;
            string? tag = Str(r["tag_name"]);
            if (Parse(tag) is null || (best is not null && !IsNewer(tag!, best.Version)))
                continue;
            string notes = Str(r["body"]) ?? "";
            // only ever open this project's own release pages
            string page = Str(r["html_url"]) is { } u && u.StartsWith($"https://github.com/{Repo}/releases/", StringComparison.OrdinalIgnoreCase)
                ? u : $"https://github.com/{Repo}/releases";
            best = new ReleaseInfo(tag!.TrimStart('v'), page, notes.Length > 2000 ? notes[..2000] : notes);
        }
        return best;
    }

    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    /// <summary>The newest release, or null if there's none. Throws <see cref="UpdateException"/> with a reason a person can read.</summary>
    public static async Task<ReleaseInfo?> CheckAsync(string currentVersion, CancellationToken cancel = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Padvane-updater", currentVersion));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var resp = await http.GetAsync(Api, cancel).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateException("no public releases found");
            if (resp.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException("GitHub is limiting update checks, try again later");
            if (!resp.IsSuccessStatusCode)
                throw new UpdateException($"GitHub answered {(int)resp.StatusCode}");
            var body = await resp.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            return PickLatest(JsonNode.Parse(body));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
        {
            throw new UpdateException("couldn't reach GitHub - are you online?");
        }
        catch (JsonException)
        {
            throw new UpdateException("unexpected answer from GitHub");
        }
    }
}
