using System.Text.Json.Nodes;
using Padvane.Core;

namespace Padvane.Tests;

public class ProfileFileTests
{
    [Fact]
    public void ReadsAProfileMadeByThePythonVersion()
    {
        var file = JsonNode.Parse("""{"app": "Controller Mouse", "format": 1, "version": "0.10.0-beta", "type": "profile", "data": {"name": "Browser", "apps": ["Chrome.exe"], "buttons": {"xinput": {"LT": "prev_tab", "RT": "explode"}, "generic": {}}}}""");
        var p = Assert.IsType<ImportedProfile>(ProfileFiles.Parse(file)).Profile;
        Assert.Equal("Browser", p.Name);
        Assert.Equal(["chrome.exe"], p.Apps);
        Assert.Equal(new Dictionary<string, string> { ["LT"] = "prev_tab" }, p.Buttons["xinput"]);
        Assert.Equal(8, p.Id.Length);
    }

    [Fact]
    public void ProfilesRoundTrip()
    {
        var p = new AppProfile { Id = "abc", Name = "Games", Apps = ["steam.exe"], Buttons = Settings.EmptyButtons() };
        p.Buttons["xinput"]["A"] = "enter";
        var back = Assert.IsType<ImportedProfile>(ProfileFiles.Parse(JsonNode.Parse(ProfileFiles.Profile(p, "1.0").ToJsonString()))).Profile;
        Assert.Equal("Games", back.Name);
        Assert.NotEqual("abc", back.Id);   // an imported profile always gets its own id
        Assert.Equal("enter", back.Buttons["xinput"]["A"]);
    }

    [Fact]
    public void DefaultLayoutKeepsAValidQuickMenuOnly()
    {
        var s = new Settings();
        s.RadialItems = ["mute", "copy", "paste", "undo", "enter", "escape", "tab", "space"];
        var d = Assert.IsType<ImportedDefault>(ProfileFiles.Parse(JsonNode.Parse(ProfileFiles.Default(s, "1.0").ToJsonString())));
        Assert.Equal(s.RadialItems, d.RadialItems);

        var bad = JsonNode.Parse("""{"app": "Padvane", "type": "default", "data": {"buttons": {}, "radial_items": ["mute"]}}""");
        Assert.Null(Assert.IsType<ImportedDefault>(ProfileFiles.Parse(bad)).RadialItems);
    }

    [Fact]
    public void BackupsLeaveOutThisPcsOwnSettings()
    {
        var s = new Settings { Speed = 33, Geometry = "1x1+0+0", Onboarded = true };
        var json = ProfileFiles.Backup(s, "1.0");
        Assert.False(((JsonObject)json["data"]!).ContainsKey("geometry"));
        var back = Assert.IsType<ImportedBackup>(ProfileFiles.Parse(JsonNode.Parse(json.ToJsonString()))).Settings;
        Assert.Equal(33, back.Speed);
        Assert.False(back.Onboarded);
    }

    [Theory]
    [InlineData("""{"app": "Something else", "type": "profile", "data": {}}""")]
    [InlineData("""{"app": "Padvane", "type": "profile", "data": {"name": ""}}""")]
    [InlineData("""{"app": "Padvane", "type": "weird", "data": {}}""")]
    [InlineData("""[1, 2]""")]
    public void RefusesFilesItCantUse(string json) =>
        Assert.Throws<FormatException>(() => ProfileFiles.Parse(JsonNode.Parse(json)));

    [Fact]
    public void NamesAndFileNames()
    {
        Assert.Equal("Browser 3", ProfileFiles.UniqueName("Browser", ["browser", "Browser 2"]));
        Assert.Equal("My games.cmprofile", ProfileFiles.FileName("My: games?"));
        Assert.Equal("profile.cmprofile", ProfileFiles.FileName("???"));
    }
}
