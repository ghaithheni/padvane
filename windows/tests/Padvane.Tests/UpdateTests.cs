using System.Text.Json.Nodes;
using Padvane.Core;

namespace Padvane.Tests;

public class UpdateTests
{
    [Fact]
    public void ParsesVersions()
    {
        Assert.Equal((0, 10, 2, false, "beta"), Updates.Parse("v0.10.2-beta"));
        Assert.Equal((1, 0, 0, true, ""), Updates.Parse("1.0"));
        Assert.Null(Updates.Parse("latest"));
        Assert.Null(Updates.Parse("v99999999999.0"));   // too big: not a version, and no crash
        Assert.False(Updates.IsNewer("v1.99999999999", "0.1.0"));
    }

    [Fact]
    public void OrdersVersionsLikeThePythonVersion()
    {
        string[] order = ["0.9.0-beta", "0.9.1-beta", "0.10.0-beta", "0.10.0", "1.0.0-rc1", "1.0.0"];
        for (int i = 0; i + 1 < order.Length; i++)
        {
            Assert.True(Updates.IsNewer(order[i + 1], order[i]), $"{order[i + 1]} > {order[i]}");
            Assert.False(Updates.IsNewer(order[i], order[i + 1]));
        }
        Assert.False(Updates.IsNewer("0.10.0-beta", "0.10.0-beta"));
        Assert.False(Updates.IsNewer("nonsense", "0.1.0"));
    }

    [Fact]
    public void PicksTheNewestRealRelease()
    {
        var releases = JsonNode.Parse("""
            [{"tag_name": "v0.11.0-beta", "draft": true},
             {"tag_name": "v0.10.1-beta", "html_url": "https://github.com/ghaithheni/padvane/releases/tag/v0.10.1-beta", "body": "notes"},
             {"tag_name": "v0.9.0-beta"}, {"tag_name": "nightly"}, "junk"]
            """);
        var latest = Updates.PickLatest(releases);
        Assert.Equal(new ReleaseInfo("0.10.1-beta", "https://github.com/ghaithheni/padvane/releases/tag/v0.10.1-beta", "notes"), latest);
        Assert.Null(Updates.PickLatest(JsonNode.Parse("[]")));
        Assert.Null(Updates.PickLatest(JsonNode.Parse("{}")));
    }

    [Fact]
    public void OnlyOpensThisProjectsReleasePages()
    {
        var releases = JsonNode.Parse("""[{"tag_name": "v2.0.0", "html_url": "https://example.com/download.exe"}]""");
        Assert.Equal($"https://github.com/{Updates.Repo}/releases", Updates.PickLatest(releases)!.Url);
    }
}

public class DiagnosticsTests
{
    [Fact]
    public void ReportListsTheSetupWithoutPersonalFiles()
    {
        var st = new EngineStatus(true, "Xbox 360 Controller", "xinput", [], true, false, null, true, "usb", "wired");
        var cfg = new Settings { Speed = 25 };
        cfg.AppProfiles = [new AppProfile { Id = "a", Name = "Secret project", Apps = ["private.exe"] }];
        string text = Diagnostics.Report("1.2.3", st, cfg, new Dictionary<string, string> { ["Admin rights"] = "no" }, ["line one"]);
        Assert.Contains("Padvane 1.2.3", text);
        Assert.Contains("Controller: Xbox 360 Controller [xinput, xbox], connection: usb", text);
        Assert.Contains("speed=25", text);
        Assert.Contains("Admin rights: no", text);
        Assert.Contains("line one", text);
        Assert.DoesNotContain("Secret project", text);
        Assert.DoesNotContain("private.exe", text);
    }
}
