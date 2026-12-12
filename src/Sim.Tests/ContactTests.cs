namespace Sim.Tests;

public class ContactTests
{
    [Fact]
    public void SoftTouchAndRelaunch()
    {
        var b = Fixture.Simple(); var e = DynamicsTests.World;
        double x = e.Radius + 5.51 + b.Stats(10).Center.X;
        var sim = new Simulation(e, b, new(new(x, 0), new(-1, e.Rotation * x)));
        Assert.DoesNotContain(sim.Tick(), s => s.Kind == EventKind.Landing);
        var frame = sim.Advance(2); Assert.True(frame.State.Vessels[0].Landed, frame.State.Vessels[0].ToString()); Assert.Contains(frame.Events, s => s.Kind == EventKind.Landing);
        sim.Submit(new(ActionKind.Stage)); sim.Submit(new(ActionKind.Throttle, 1));
        Assert.Contains(sim.Tick(), s => s.Kind == EventKind.Liftoff);
    }
    [Fact]
    public void BrokenCenterSplits()
    {
        var b = Fixture.Simple();
        b.Add("fin", 2, "leftB", "right"); b.Add("fin", 2, "leftA", "right");
        var e = DynamicsTests.World;
        var sim = new Simulation(e, b, new(new(e.Radius + 1.15, 0), new(-10, 125), Math.PI / 2));
        var events = sim.Tick();
        Assert.Contains(events, s => s.Kind == EventKind.Destroyed && s.PartId == 2);
        Assert.Contains(events, s => s.Kind == EventKind.Split);
        Assert.True(sim.Count >= 2);
        sim.Tick(); Assert.Equal(.04, sim.Time);
    }
    [Fact]
    public void TerrainIsPeriodicAndSeeded()
    {
        var s = new Simulation(DynamicsTests.World, Fixture.Simple());
        Assert.Equal(0, s.TerrainHeight(.001));
        Assert.Equal(s.TerrainHeight(.2), s.TerrainHeight(.2 + Math.Tau), 8);
        Assert.NotEqual(s.TerrainHeight(.2), new Simulation(s.Earth with { Seed = 123 }, Fixture.Simple()).TerrainHeight(.2));
    }
}
