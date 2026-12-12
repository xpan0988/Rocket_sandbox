namespace Sim.Tests;

public class BoundaryTests
{
    [Fact]
    public void SideStagesDoNotCrossFeed()
    {
        var b = Fixture.Simple();
        var pair = b.Symmetry(2, "side", 2);
        List<int> engines = [];
        foreach (var joint in pair)
        {
            bool left = b[joint].Position.Y < 0;
            int tank = b.Add("tank", joint, left ? "left" : "right", left ? "right" : "left");
            engines.Add(b.Add("sea", tank, "bottom"));
        }
        Assert.Empty(b.Validate());
        Assert.Equal(engines.Prepend(3), b.Stages()[0]);
        var sim = DynamicsTests.Launch(b);
        sim.Tick();
        var before = sim.State.Vessels.Single();
        Assert.Equal(1498, before.Parts.Single(p => p.Id == 2).Resources[Resource.Liquid]);
        Assert.Equal(3, before.Engines.Count(e => e.Ignited));
        sim.Submit(new(ActionKind.Stage));
        var events = sim.Tick();
        Assert.Equal(2, events.Count(e => e.Kind == EventKind.Split));
        Assert.Equal(2, sim.State.Vessels.Count(v => v.Precision == Precision.Ballistic));
        Assert.True(sim.State.Vessels[0].Engines.Single().Ignited);
    }
    [Fact]
    public void WheelCannotExceedTorque()
    {
        var sim = new Simulation(DynamicsTests.World, Fixture.Simple(), new(new(600000, 0), default, 0, 10));
        sim.Submit(new(ActionKind.Sas, 1)); sim.Tick();
        var s = sim.State.Vessels.Single();
        Assert.Equal(10 - 40000 * Simulation.Step / s.Inertia, s.AngularVelocity, 10);
        sim.Submit(new(ActionKind.Sas, 0)); sim.Tick();
        Assert.Equal(s.AngularVelocity, sim.Motion!.Value.Spin);
    }
    [Fact]
    public void Exhaustion()
    {
        var sim = DynamicsTests.Launch(Fixture.Simple());
        var frame = sim.Advance(15);
        Assert.Single(frame.Events, e => e.Kind == EventKind.FuelDepleted);
        Assert.Single(frame.Events, e => e.Kind == EventKind.Shutdown);
        Assert.False(frame.State.Vessels[0].Engines.Single().Ignited);
        Assert.Equal(0, frame.State.Vessels[0].Parts[1].Resources[Resource.Liquid]);
    }
    [Fact]
    public void SubsonicAndCompleteDestruction()
    {
        var s = new Simulation(DynamicsTests.World, Fixture.Simple(), new(new(500500, 0), new(341, 125)));
        Assert.Contains(s.Advance(1).Events, e => e.Kind == EventKind.Subsonic);
        var falling = new Simulation(DynamicsTests.World, Fixture.Simple(), new(new(500010, 0), new(-500, 125)));
        var frame = falling.Advance(.5);
        Assert.Empty(frame.State.Vessels);
        Assert.Equal(3, frame.State.Destroyed.Count);
        Assert.All(frame.State.Destroyed, p => Assert.True(p.Destroyed));
        Assert.Equal(1, falling.Advance(.5).State.Time, 8);
    }
    [Fact]
    public void ReturningFragmentReenters()
    {
        var b = Fixture.Simple();
        int joint = b.Add("joint", 3, "bottom");
        b.Add("tank", joint, "bottom"); b.Add("sea", 5, "bottom");
        var sim = new Simulation(DynamicsTests.World, b, new(new(545100, 0), new(-500, 136)));
        sim.Submit(new(ActionKind.Stage)); sim.Submit(new(ActionKind.Stage));
        sim.Tick();
        Assert.Equal(Precision.Rails, sim.Mode(2));
        var result = sim.Advance(1);
        Assert.Contains(result.Events, e => e.Kind == EventKind.EnterAir && e.CraftId == 2);
        Assert.Equal(Precision.Ballistic, sim.Mode(2));
    }
    [Fact]
    public void RejectedWarpAndInvalidInput()
    {
        var sim = new Simulation(DynamicsTests.World, Fixture.Simple());
        Assert.Throws<ArgumentOutOfRangeException>(() => sim.Submit(new(ActionKind.Throttle, double.NaN)));
        sim.Submit(new(ActionKind.Warp, 100));
        Assert.Contains(sim.Tick(), e => e.Kind == EventKind.Rejected);
        Assert.Equal(1, sim.Warp);
    }
    [Fact]
    public void OrbitGeometry()
    {
        var e = DynamicsTests.World;
        var r = e.Radius * 2;
        double speed = Math.Sqrt(e.Mu / r);
        var orbit = Orbit.Measure(e, new(r, 0), new(0, -speed));
        Assert.Equal(e.Radius, orbit.Periapsis, 6);
        Assert.Equal(e.Radius, orbit.Apoapsis!.Value, 6);
        var open = Orbit.Measure(e, new(r, 0), new(-speed, speed * 2));
        Assert.Null(open.Apoapsis); Assert.Null(open.Period);
        Assert.True(open.ToPeriapsis > 0);
    }
    [Fact]
    public void RenderCadenceIndependent()
    {
        Initial Run(int frames)
        {
            var sim = DynamicsTests.Launch(Fixture.Simple());
            for (int i = 0; i < frames; i++) sim.Advance(1d / frames);
            return sim.Motion!.Value;
        }
        Assert.Equal(Run(30), Run(144));
    }
}
