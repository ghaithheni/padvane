using ControllerMouse.Core;

namespace ControllerMouse.Tests;

public class EngineTests
{
    static readonly ulong A = FakePad.Mask("A"), B = FakePad.Mask("B"), Start = FakePad.Mask("Start"),
                          Y = FakePad.Mask("Y"), Up = FakePad.Mask("Up"), LS = FakePad.Mask("LS"),
                          RS = FakePad.Mask("RS"), X = FakePad.Mask("X");

    [Fact]
    public void ConnectingPostsStatusAndVibrates()
    {
        var events = new List<EngineEvent>();
        var pad = new FakePad();
        var e = new Engine(SettingsStore.Merge(null), new FakeDesktop(), new FakePads(pad));
        e.Posted += events.Add;
        e.Step(10);
        var status = events.OfType<StatusEvent>().Last().Status;
        Assert.True(status.Connected);
        Assert.Equal("usb", status.Link);
        Assert.Contains(events, ev => ev is ToastEvent { Text: "Controller connected" });
        Assert.NotEmpty(pad.Motors);
    }

    [Fact]
    public void PressAndReleaseA_ClicksOnce()
    {
        var r = new Rig();
        r.Hold(A, 5);
        r.Hold(0, 5);
        Assert.Equal(["Left down", "Left up"], r.Desk.Clicks);
    }

    [Fact]
    public void OneReadGlitchDoesNotClick()
    {
        var r = new Rig();
        r.Frame(A);
        r.Hold(0, 5);
        Assert.Empty(r.Desk.Clicks);
    }

    [Fact]
    public void ShortDropoutKeepsTheDrag()
    {
        var r = new Rig();
        r.Hold(A, 3);
        r.Pad.Fail = true;
        r.Hold(A, 30);          // 0.25 s of failed reads
        r.Pad.Fail = false;
        r.Hold(A, 3);
        r.Hold(0, 3);
        Assert.Equal(["Left down", "Left up"], r.Desk.Clicks);
    }

    [Fact]
    public void LongDropoutDisconnectsAndLetsGo()
    {
        var r = new Rig();
        r.Hold(A, 3);
        r.Pad.Fail = true;
        r.Hold(A, 80);          // 0.67 s
        Assert.Equal(["Left down", "Left up"], r.Desk.Clicks);
        Assert.False(r.Events.OfType<StatusEvent>().Last().Status.Connected);
    }

    [Fact]
    public void StartPausesAndResumes()
    {
        var r = new Rig();
        r.Hold(Start, 3);
        r.Hold(0, 3);
        r.Hold(A, 3);
        r.Hold(0, 3);
        Assert.Empty(r.Desk.Clicks);   // paused: A does nothing
        r.Hold(Start, 3);
        r.Hold(0, 3);
        r.Hold(A, 3);
        Assert.Equal(["Left down"], r.Desk.Clicks);
        Assert.Contains(r.Events, ev => ev is ToastEvent { Text: "Mouse paused" });
    }

    [Fact]
    public void StickMovesTheCursor()
    {
        var r = new Rig();
        for (int i = 0; i < 20; i++)
            r.Frame(0, lx: 1.0);
        Assert.True(r.Desk.Cursor.X > 600);
        Assert.Equal(500, r.Desk.Cursor.Y);
        r.Desk.Log.Clear();
        r.Frame(0);
        Assert.Empty(r.Desk.Log);      // stops at once when the stick is let go
    }

    [Fact]
    public void PrecisionSlowsTheCursor()
    {
        static int Travel(bool precision)
        {
            var r = new Rig();
            ulong lb = precision ? FakePad.Mask("LB") : 0;
            for (int i = 0; i < 30; i++)
                r.Frame(lb, lx: 1.0);
            return r.Desk.Cursor.X - 500;
        }
        Assert.True(Travel(true) < Travel(false) / 2);
    }

    [Fact]
    public void RightStickScrolls()
    {
        var r = new Rig();
        for (int i = 0; i < 20; i++)
            r.Frame(0, ry: 1.0);
        Assert.Contains(r.Desk.Log, l => l.StartsWith("wheel ") && int.Parse(l[6..]) > 0);
    }

    [Fact]
    public void DpadRepeatsWhileHeld()
    {
        var r = new Rig();
        r.Hold(Up, 2);
        Assert.Single(r.Desk.Log, "tap 26");
        r.Hold(Up, 60);   // half a second: repeats start after 0.4 s
        Assert.True(r.Desk.Log.Count(l => l == "tap 26") > 1);
    }

    [Fact]
    public void AccidentalStickPressIsIgnored()
    {
        var r = new Rig();
        for (int i = 0; i < 5; i++)
            r.Frame(LS, lx: 1.0);
        r.Hold(0, 3);
        Assert.DoesNotContain(r.Desk.Clicks, c => c.StartsWith("Middle"));
        r.Hold(LS, 3);
        Assert.Contains("Middle down", r.Desk.Clicks);
    }

    [Fact]
    public void ListenReportsTheButtonInsteadOfActing()
    {
        var r = new Rig();
        r.Engine.Send(new ListenCommand(true));
        r.Hold(B, 3);
        Assert.Equal("B", r.Events.OfType<CapturedEvent>().Single().Button);
        Assert.Empty(r.Desk.Clicks);
    }

    [Fact]
    public void QuickMenuPicksTheSlotOnRelease()
    {
        var r = new Rig();
        r.Hold(RS, 3);
        for (int i = 0; i < 3; i++)
            r.Frame(RS, lx: 0, ly: 1.0);   // point up: slot 0 = controller keyboard by default
        r.Cfg.RadialItems = ["copy", .. r.Cfg.RadialItems.Skip(1)];
        r.Hold(0, 30);
        Assert.Contains(r.Events, ev => ev is RadialEvent { Action: "open" });
        Assert.Contains(r.Events, ev => ev is RadialEvent { Action: "sel", Selected: 0 });
        Assert.Contains("tap 11+43", r.Desk.Log);   // Ctrl+C
    }

    [Fact]
    public void NoQuickMenuOrKeyboardWithoutAWindow()
    {
        var r = new Rig(EngineFeatures.None);
        r.Hold(RS, 3);
        r.Hold(0, 3);
        r.Hold(X, 3);
        r.Hold(0, 3);
        r.Hold(A, 3);
        Assert.DoesNotContain(r.Events, ev => ev is RadialEvent or KeyboardEvent);
        Assert.Equal(["Left down"], r.Desk.Clicks);   // A still clicks: the keyboard didn't steal it
    }

    [Fact]
    public void KeyboardModeTurnsButtonsIntoTyping()
    {
        var r = new Rig();
        r.Hold(X, 3);
        r.Hold(0, 3);
        r.Hold(A, 3);
        r.Hold(0, 3);
        r.Hold(B, 3);
        r.Hold(0, 3);
        var kb = r.Events.OfType<KeyboardEvent>().Select(k => k.Action).ToList();
        Assert.Equal(["open", "press_down", "press_up", "backspace"], kb);
        Assert.Empty(r.Desk.Clicks);
    }

    [Fact]
    public void AppProfileSwitchesTheLayout()
    {
        var r = new Rig();
        r.Cfg.AppProfiles = [new AppProfile { Id = "v", Name = "Video", Apps = ["vlc.exe"],
                                              Buttons = new() { ["xinput"] = new() { ["Y"] = "play_pause" }, ["generic"] = [] } }];
        r.Cfg.Touch();
        r.Desk.Fg = new ForegroundInfo(2, 99, "vlc.exe", false);
        r.Hold(0, 70);   // foreground is checked twice a second
        r.Hold(Y, 3);
        Assert.Contains("tap B3", r.Desk.Log);
        Assert.Contains(r.Events, ev => ev is ToastEvent { Text: "Profile: Video" });
    }

    [Fact]
    public void AdminWindowIsReportedOnce()
    {
        var r = new Rig();
        r.Desk.Elevated = true;
        r.Desk.Fg = new ForegroundInfo(3, 77, "taskmgr.exe", false);
        r.Hold(0, 200);
        Assert.Equal("taskmgr.exe", r.Events.OfType<AdminHintEvent>().Single().Exe);
    }

    [Fact]
    public void FullscreenAutoPause()
    {
        var r = new Rig();
        r.Cfg.AutoPauseFullscreen = true;
        r.Desk.Fg = new ForegroundInfo(5, 55, "game.exe", true);
        r.Hold(0, 70);
        Assert.True(r.Events.OfType<StatusEvent>().Last().Status.AutoPaused);
        r.Desk.Fg = new ForegroundInfo(6, 56, "notepad.exe", false);
        r.Hold(0, 70);
        Assert.False(r.Events.OfType<StatusEvent>().Last().Status.AutoPaused);
    }

    [Fact]
    public void VibrationFollowsTheSettings()
    {
        var r = new Rig();
        r.Hold(0, 200);   // let the connect pattern finish
        r.Pad.Motors.Clear();
        r.Cfg.RumbleStrength = 50;
        r.Hold(A, 3);
        Assert.Equal((0.125, 0.35), r.Pad.Motors.First());
        r.Hold(0, 30);
        r.Pad.Motors.Clear();
        r.Cfg.RumbleClicks = false;
        r.Hold(A, 3);
        Assert.Empty(r.Pad.Motors);
        r.Engine.Send(new BuzzCommand("test"));   // the test button ignores the switches
        r.Hold(A, 1);
        Assert.NotEmpty(r.Pad.Motors);
    }
}
