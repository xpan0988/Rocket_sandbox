namespace Sim.Tests;

public class FleetTests
{
    static Simulation Orbiting(bool two)
    {
        var b = Fixture.Simple();
        if (two) { b.Add("joint", 3, "bottom"); b.Add("tank", 4, "bottom"); b.Add("sea", 5, "bottom"); }
        var e = DynamicsTests.World; double r = e.Radius + 120000;
        return new(e, b, new(new(r, 0), new(0, Math.Sqrt(e.Mu / r))));
    }
    [Fact]
    public void SplitAndSwitch()
    {
        var sim = Orbiting(true);
        sim.Submit(new(ActionKind.Stage)); sim.Tick();
        sim.Submit(new(ActionKind.Stage));
        Assert.Contains(sim.Tick(), e => e.Kind == EventKind.Split);
        Assert.Equal(2, sim.Count);
        Assert.Equal(Precision.Rails, sim.Mode(2));
        var a = sim.Locate(2)!.Value;
        var b = sim.Locate(1)!.Value;
        Assert.InRange((a.Position - b.Position).Length, 1, 12);
        Assert.InRange((a.Velocity - b.Velocity).Length, 0, .05);
        sim.Submit(new(ActionKind.Focus, 2));
        sim.Tick();
        Assert.Equal(2, sim.Focus);
        var c = sim.Motion!.Value;
        Assert.True((c.Position - a.Position - a.Velocity * Simulation.Step).Length < .01);
        Assert.True((c.Velocity - a.Velocity).Length < .2);
        Assert.Equal(Precision.Rails, sim.Mode(1));
    }
    [Fact]
    public void CoastEnergy()
    {
        var sim = Orbiting(false);
        double Energy() { var s = sim.Motion!.Value; return s.Velocity.Dot(s.Velocity) * .5 - sim.Earth.Mu / s.Position.Length; }
        double initial = Energy(), r = sim.Motion!.Value.Position.Length;
        sim.Tick(); sim.Submit(new(ActionKind.Warp, 1000));
        for (int i = 0; i < 10000; i++) sim.Tick();
        Assert.Equal(Precision.Rails, sim.Mode(1));
        sim.Submit(new(ActionKind.Warp, 1)); sim.Tick();
        Assert.Equal(Precision.Foreground, sim.Mode(1));
        Assert.InRange(Math.Abs(initial - Energy()), 0, .001);
        Assert.InRange(Math.Abs(sim.Motion!.Value.Position.Length - r), 0, .001);
    }
}
