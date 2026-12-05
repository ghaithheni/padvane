using System.Text.Json.Nodes;
using Padvane.Core;

namespace Padvane.Tests;

public class SettingsTests
{
    static Settings Merge(string json) => SettingsStore.Merge(JsonNode.Parse(json));

    [Fact]
    public void DefaultsWhenEmpty()
    {
        var s = Merge("{}");
        Assert.Equal(18, s.Speed);
        Assert.Equal(Actions.DefaultRadial, s.RadialItems);
    }

    [Fact]
    public void KeysMatchThePythonVersionPlusOurOwn()
    {
        string[] python =
        [
            "speed", "precision", "boost", "curve", "deadzone", "scroll", "accel", "invert_scroll", "swap_sticks",
            "notifications", "rumble", "auto_pause_fullscreen", "start_minimized", "tray_hint_shown",
            "locate_on_resume", "onboarded", "geometry", "kb_v1", "radial_items", "theme", "accent", "ui_scale",
            "momentum", "magnet", "crosshair", "rumble_strength", "rumble_clicks", "rumble_nav", "rumble_edges",
            "rumble_modes", "overlay", "overlay_corner", "overlay_size", "overlay_opacity", "overlay_names",
            "overlay_autohide", "start_with_windows", "admin_mode", "steam_warning", "auto_update_check",
            "last_update_check", "skip_version", "app_profiles", "profiles",
        ];
        string[] windowsOnly = ["custom_mappings"];
        Assert.Equal(python.Concat(windowsOnly).Order(), SettingsStore.Keys.Order());
    }

    [Fact]
    public void BadButtonSetupsAreDropped()
    {
        const string guid = "0300fa675e0400008e02000010017801";
        var maps = new System.Text.Json.Nodes.JsonObject
        {
            [guid] = $"{guid},Pad,a:b0,platform:Windows,",
            ["short"] = "x",
            [new string('0', 32)] = "other,a:b0",
        };
        var s = SettingsStore.Merge(new System.Text.Json.Nodes.JsonObject { ["custom_mappings"] = maps });
        Assert.Equal([guid], s.CustomMappings.Keys);
    }

    [Fact]
    public void WrongTypesAreIgnored()
    {
        var s = Merge("""{"speed": "fast", "rumble": "yes", "theme": 3, "boost": 2.5, "unknown_key": 1}""");
        Assert.Equal(18, s.Speed);
        Assert.True(s.Rumble);
        Assert.Equal("dark", s.Theme);
        Assert.Equal(220, s.Boost);
    }

    [Fact]
    public void ValidValuesAreKept()
    {
        var s = Merge("""{"speed": 30, "curve": 3, "geometry": "900x700+1+1", "swap_sticks": true}""");
        Assert.Equal(30, s.Speed);
        Assert.Equal(3.0, s.Curve);
        Assert.Equal("900x700+1+1", s.Geometry);
        Assert.True(s.SwapSticks);
    }

    [Fact]
    public void BrokenQuickMenuIsReset()
    {
        Assert.Equal(Actions.DefaultRadial, Merge("""{"radial_items": ["nope","nope","nope","nope","nope","nope","nope","nope"]}""").RadialItems);
        Assert.Equal(Actions.DefaultRadial, Merge("""{"radial_items": ["copy"]}""").RadialItems);
    }

    [Fact]
    public void OldOnScreenKeyboardSlotIsUpgraded()
    {
        var s = Merge("""{"kb_v1": false, "radial_items": ["osk","start_menu","task_view","show_desktop","screenshot","close_window","play_pause","mute"]}""");
        Assert.Equal("keyboard", s.RadialItems[0]);
        Assert.True(s.KbV1);
    }

    [Fact]
    public void CleanButtonsKeepsKnownActionsOnly()
    {
        var b = SettingsStore.CleanButtons(JsonNode.Parse("""{"xinput": {"A": "copy", "B": "self_destruct"}, "ps5": {"X": "copy"}}"""));
        Assert.Equal(["generic", "xinput"], b.Keys.Order());
        Assert.Equal(new Dictionary<string, string> { ["A"] = "copy" }, b["xinput"]);
        Assert.Empty(SettingsStore.CleanButtons(JsonNode.Parse("[1, 2]"))["xinput"]);
    }

    [Fact]
    public void CleanAppProfiles()
    {
        var list = SettingsStore.CleanAppProfiles(JsonNode.Parse("""
            [
              {"id": "a", "name": " Browser ", "apps": ["Chrome.EXE", "", 5], "buttons": {"xinput": {"Y": "new_tab"}}},
              {"id": "a", "name": "Second", "apps": []},
              {"name": ""},
              "junk"
            ]
            """));
        Assert.Equal(2, list.Count);
        Assert.Equal("Browser", list[0].Name);
        Assert.Equal(["chrome.exe"], list[0].Apps);
        Assert.Equal("new_tab", list[0].Buttons["xinput"]["Y"]);
        Assert.NotEqual(list[0].Id, list[1].Id);
    }

    [Fact]
    public void MappingLayers()
    {
        var s = SettingsStore.Merge(null);
        s.Profiles["xinput"]["B"] = "copy";
        s.AppProfiles = [new AppProfile { Id = "p1", Name = "Video", Apps = ["vlc.exe"],
                                          Buttons = new() { ["xinput"] = new() { ["Y"] = "play_pause" }, ["generic"] = [] } }];
        var baseMap = s.Mapping("xinput");
        Assert.Equal("left_click", baseMap["A"]);
        Assert.Equal("copy", baseMap["B"]);
        var app = s.Mapping("xinput", "p1");
        Assert.Equal("play_pause", app["Y"]);
        Assert.Equal("copy", app["B"]);
        Assert.Equal(baseMap["Y"], s.Mapping("xinput", "missing")["Y"]);
    }

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var s = SettingsStore.Merge(null);
            s.Speed = 25;
            s.AppProfiles = [new AppProfile { Id = "x", Name = "Games", Apps = ["game.exe"] }];
            SettingsStore.Save(s, path);
            var back = SettingsStore.Load(path);
            Assert.Equal(25, back.Speed);
            Assert.Equal("Games", back.AppProfiles.Single().Name);
            Assert.Contains("\"rumble_strength\"", File.ReadAllText(path));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void CloneSharesNothing()
    {
        var s = SettingsStore.Merge(null);
        s.Speed = 21;
        s.AppProfiles = [new AppProfile { Id = "x", Name = "Games", Apps = ["game.exe"] }];
        var copy = SettingsStore.Clone(s);
        s.Speed = 40;
        s.AppProfiles[0].Apps.Add("other.exe");
        s.Profiles["xinput"]["A"] = "enter";
        Assert.Equal(21, copy.Speed);
        Assert.Equal(["game.exe"], copy.AppProfiles.Single().Apps);
        Assert.NotEqual("enter", copy.Profiles["xinput"].GetValueOrDefault("A"));
    }

    [Fact]
    public void KeepsADamagedFileInsteadOfOverwritingIt()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            File.WriteAllText(path, "{\"speed\": 25, oops");
            var s = SettingsStore.Load(path);
            Assert.True(SettingsStore.Damaged);
            Assert.Equal(new Settings().Speed, s.Speed);
            var kept = Directory.GetFiles(dir.FullName, "settings.json.damaged-*").Single();
            Assert.Equal("{\"speed\": 25, oops", File.ReadAllText(kept));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ImportsTheOldConfigOnce()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var old = Path.Combine(dir.FullName, "config.json");
            var path = Path.Combine(dir.FullName, "new", "settings.json");
            File.WriteAllText(old, """{"speed": 33}""");
            Assert.Equal(33, SettingsStore.Load(path, [old]).Speed);
            Assert.True(File.Exists(path));
            File.WriteAllText(old, """{"speed": 44}""");
            Assert.Equal(33, SettingsStore.Load(path, [old]).Speed);   // the new file wins from now on
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
