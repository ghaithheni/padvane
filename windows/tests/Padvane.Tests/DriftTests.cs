using Padvane.Core;

namespace Padvane.Tests;

public class DriftTests
{
    static DriftResult Check(Func<int, (double, double, double, double)> reading, int n = 90)
    {
        var d = new DriftCheck();
        for (int i = 0; i < n; i++)
        {
            var (lx, ly, rx, ry) = reading(i);
            d.Add(lx, ly, rx, ry);
        }
        return d.Finish();
    }

    [Fact]
    public void CentredSticksGetTheSmallestDeadzone()
    {
        var r = Check(_ => (0.01, -0.005, 0, 0.008));
        Assert.Equal(6, r.Suggested);   // ceil(1.1 + 4)
        Assert.False(r.Touched);
        Assert.False(r.Worn);
    }

    [Fact]
    public void DriftIsCoveredWithAMargin()
    {
        var r = Check(i => (0.12 + (i % 3) * 0.01, 0.05, 0, 0));   // left stick rests about 15 % out
        Assert.InRange(r.Left.Drift, 0.14, 0.16);
        Assert.Equal(19, r.Suggested);   // ceil(14.9 + 4)
        Assert.True(r.Left.X > 0.1);
    }

    [Fact]
    public void OneGlitchyReadingDoesNotDecide()
    {
        var r = Check(i => i == 40 ? (0.5, 0, 0, 0) : (0.02, 0, 0, 0));
        Assert.Equal(6, r.Suggested);   // the 0.5 reading is ignored
    }

    [Fact]
    public void NoticesAThumbOnTheStick()
    {
        var r = Check(i => i < 30 ? (0.9, 0, 0, 0) : (0, 0, 0, 0));
        Assert.True(r.Touched);
        Assert.False(r.Worn);
    }

    [Fact]
    public void BigDriftMeansAWornStick()
    {
        var r = Check(_ => (0, 0, 0.42, 0.2));
        Assert.Equal(DriftCheck.MaxDeadzone, r.Suggested);
        Assert.True(r.Worn);
    }
}
