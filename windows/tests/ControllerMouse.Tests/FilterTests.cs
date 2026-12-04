using ControllerMouse.Core;

namespace ControllerMouse.Tests;

public class DebouncerTests
{
    static string Feed(Debouncer d, params ulong[] frames) =>
        string.Join(" ", frames.Select(f => d.Feed(f)));

    [Fact]
    public void SingleReadGlitchIsIgnored()
    {
        var d = new Debouncer();
        ulong glitch = 0;
        d.Glitch = g => glitch = g;
        Assert.Equal("0 0 0 0", Feed(d, 0, 1, 0, 0));
        Assert.Equal(1UL, glitch);
    }

    [Fact]
    public void RealPressAndReleasePassAfterTwoReads() =>
        Assert.Equal("0 1 1 1 0", Feed(new Debouncer(), 1, 1, 1, 0, 0));

    [Fact]
    public void ReleaseBounceDoesNotDoubleClick() =>
        Assert.Equal("0 1 1 1 1 0", Feed(new Debouncer(), 1, 1, 0, 1, 0, 0));
}

public class StickGuardTests
{
    const ulong LS = 1UL << 10;

    [Fact]
    public void PressWhilePushedToEdgeIsIgnoredUntilReleased()
    {
        var g = new StickGuard();
        Assert.Equal(0UL, g.Apply(LS, 0, (10, 11), 1.0, 0, 0, 0));
        Assert.Equal(0UL, g.Apply(LS, LS, (10, 11), 0.1, 0, 0, 0));   // still held
        g.Apply(0, LS, (10, 11), 0, 0, 0, 0);                            // released
        Assert.Equal(LS, g.Apply(LS, 0, (10, 11), 0.1, 0, 0, 0));
    }

    [Fact]
    public void OtherButtonsAreUntouched()
    {
        ulong a = 1, rs = 1UL << 11;
        Assert.Equal(a | rs, new StickGuard().Apply(a | rs, 0, (10, 11), 1.0, 0, 0.2, 0));
    }

    [Fact]
    public void PadsWithoutStickButtonsAreFine() =>
        Assert.Equal(LS, new StickGuard().Apply(LS, 0, (-1, -1), 1.0, 0, 0, 0));
}

public class TriggerTests
{
    [Fact]
    public void Hysteresis()
    {
        var t = new TriggerSwitch();
        Assert.False(t.Update(50));
        Assert.True(t.Update(70));
        Assert.True(t.Update(40));    // stays down above 30
        Assert.False(t.Update(20));
        Assert.False(t.Update(50));   // needs 60 again
    }
}

public class StickMathTests
{
    [Fact]
    public void Deadzone() => Assert.Equal((0.0, 0.0), StickMath.Normalize(0.1, 0.05, 0.18, 2.0));

    [Fact]
    public void FullTiltIsOne()
    {
        var (x, y) = StickMath.Normalize(1.0, 0.0, 0.18, 2.0);
        Assert.Equal(1.0, x, 6);
        Assert.Equal(0.0, y);
    }

    [Fact]
    public void CurveMakesSmallTiltsGentler() =>
        Assert.True(StickMath.Normalize(0.5, 0, 0.1, 2.0).X < StickMath.Normalize(0.5, 0, 0.1, 1.0).X);

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 2)]
    [InlineData(0, -1, 4)]
    [InlineData(-1, 0, 6)]
    [InlineData(-0.7, 0.7, 7)]
    [InlineData(0.1, 0.1, -1)]
    public void RadialSlots(double x, double y, int slot) => Assert.Equal(slot, StickMath.RadialSlot(x, y));
}

public class RumbleTests
{
    [Fact]
    public void TickDoesNotCutAStatusPattern()
    {
        var r = new RumblePlayer();
        r.Play("connect", 1, 0);
        Assert.False(r.Play("tick", 1, 0));
        Assert.Equal(5, r.Pending);
    }

    [Fact]
    public void PatternEndsWithMotorsOff()
    {
        var r = new RumblePlayer();
        r.Play("tick", 1, 0);
        Assert.True(r.Frame(0));
        Assert.Equal((0.0, 0.45), r.Motors);
        Assert.True(r.Frame(1));
        Assert.Equal((0.0, 0.0), r.Motors);
        Assert.False(r.Frame(2));   // nothing new to send
    }

    [Fact]
    public void UnknownPatternIsIgnored() => Assert.False(new RumblePlayer().Play("nope", 1, 0));
}
