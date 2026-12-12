namespace Sim.Tests;

public class InterfaceTests
{
    [Fact]
    public void CommandsAndInterpolation()
    {
        var s = DynamicsTests.Launch(Fixture.Simple());
        Assert.Empty(s.Advance(.01).Events);
        Assert.Equal(0, s.Time);
        var frame = s.Advance(.02);
        Assert.Equal(.5, frame.Interpolation, 9);
        Assert.Contains(frame.Events, e => e.Kind == EventKind.Ignition);
        var craft = frame.State.Vessels.Single();
        Assert.True(craft.Engines.Single().Ignited);
        Assert.True(craft.Parts[1].Resources[Resource.Liquid] < 1500);
        s.Submit(new(ActionKind.Warp, 4));
        s.Tick();
        Assert.Equal(.1, s.Time, 9);
        Assert.Equal(.02, frame.State.Time);
        Assert.Throws<ArgumentOutOfRangeException>(() => s.Submit(new(ActionKind.Pitch, 2)));
    }
    [Fact]
    public void CutoffIsBoundedAndIsolated()
    {
        var s = DynamicsTests.Launch(Fixture.Simple());
        s.Advance(.1);
        var before = s.Motion;
        Assert.True(s.Predict(2).Truncated);
        Assert.True(s.Predict().Impact);
        Assert.Equal(before, s.Motion);
    }
    [Fact]
    public void ApsisTimes()
    {
        var e = DynamicsTests.World;
        var r = e.Radius * 2;
        var o = Orbit.Measure(e, new(r, 0), new(0, Math.Sqrt(e.Mu / r) * .9));
        Assert.Equal(o.Period!.Value / 2, o.ToPeriapsis!.Value, 7);
        Assert.Equal(0, o.ToApoapsis!.Value, 7);
    }
}
