using ControllerMouse.Core;

namespace ControllerMouse.Tests;

public class ButtonSetupTests
{
    // a DirectInput-style pad: 12 buttons, sticks on axes 0/1 and 2/3, analog triggers on 4/5 resting at -32768, one hat
    static RawState Rest() => new(new bool[12], [0, 0, 0, 0, -32768, -32768], [0]);

    static RawState With(Action<RawState> change)
    {
        var r = Rest();
        change(r);
        return r;
    }

    static string? Press(ButtonSetup s, RawState pressed)
    {
        string? got = null;
        for (int i = 0; i < 10 && got is null; i++)
            got = s.Feed(pressed);
        s.Feed(Rest());   // let go
        return got;
    }

    [Fact]
    public void RecordsButtonsHatsAndAxes()
    {
        var s = new ButtonSetup();
        s.Feed(Rest());
        Assert.Equal("b1", Press(s, With(r => r.Buttons[1] = true)));           // A
        Assert.Equal("b2", Press(s, With(r => r.Buttons[2] = true)));           // B
        Assert.Equal("b0", Press(s, With(r => r.Buttons[0] = true)));           // X
        Assert.Equal("b3", Press(s, With(r => r.Buttons[3] = true)));           // Y
        Assert.Equal("h0.1", Press(s, With(r => r.Hats[0] = 1)));               // up
        Assert.Equal("h0.4", Press(s, With(r => r.Hats[0] = 4)));               // down
        Assert.Equal("-a0", Press(s, With(r => r.Axes[0] = -32000)));           // left: a d-pad on an axis
        s.Skip();                                                                // right
        Assert.Equal("b4", Press(s, With(r => r.Buttons[4] = true)));           // LB
        Assert.Equal("b5", Press(s, With(r => r.Buttons[5] = true)));           // RB
        // a trigger that is both a button and an axis: the axis wins
        Assert.Equal("a4", Press(s, With(r => { r.Buttons[6] = true; r.Axes[4] = 32767; })));
        Assert.Equal("RT", s.Current.Id);
    }

    [Fact]
    public void ADigitalTriggerIsTakenAfterAMoment()
    {
        var s = new ButtonSetup();
        s.Feed(Rest());
        while (s.Current.Id != "LT")
            s.Skip();
        var pressed = With(r => r.Buttons[6] = true);
        Assert.Null(s.Feed(pressed));
        Assert.Equal("b6", Press(s, pressed));
    }

    [Fact]
    public void SticksAskForRightAndDown()
    {
        var s = new ButtonSetup();
        s.Feed(Rest());
        while (s.Current.Id != "LX")
            s.Skip();
        Assert.Equal("a0", Press(s, With(r => r.Axes[0] = 32000)));
        Assert.Equal("a1~", Press(s, With(r => r.Axes[1] = -32000)));    // this pad's Y axis points up
        // the triggers rest at one end and are never taken for a stick
        Assert.Null(Press(s, With(r => r.Axes[4] = 32767)));
        // nor is an axis that already serves the other direction
        Assert.Null(Press(s, With(r => r.Axes[0] = 32000)));
        Assert.Equal("a2", Press(s, With(r => r.Axes[2] = 32000)));
    }

    [Fact]
    public void WaitsForReleaseAndIgnoresInputsAlreadyUsed()
    {
        var s = new ButtonSetup();
        s.Feed(Rest());
        var a = With(r => r.Buttons[0] = true);
        Assert.Equal("b0", s.Feed(a));
        Assert.Null(s.Feed(With(r => { r.Buttons[0] = true; r.Buttons[1] = true; })));   // still holding the first
        s.Feed(Rest());
        Assert.Null(Press(s, a));            // the same button can't be B too
        Assert.Equal("B", s.Current.Id);
        s.Back();
        Assert.Equal("A", s.Current.Id);
        Assert.Equal("b0", Press(s, a));     // going back frees it
    }

    [Fact]
    public void BuildsAnSdlMapping()
    {
        var s = new ButtonSetup();
        s.Feed(Rest());
        Press(s, With(r => r.Buttons[1] = true));
        Press(s, With(r => r.Buttons[2] = true));
        Assert.Equal("0300aabb,My, Pad,a:b1,b:b2,platform:Windows,".Replace("My, Pad", "My Pad"),
                     s.Mapping("0300aabb", "My, Pad\n"));
        Assert.Equal(2, s.Bound);
    }
}
