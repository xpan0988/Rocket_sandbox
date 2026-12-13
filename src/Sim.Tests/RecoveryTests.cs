namespace Sim.Tests;

public class RecoveryTests
{
    static Planet World => DynamicsTests.World with { Rotation = 0 };
    static Simulation Drop(double speed, double angle = 0)
    {
        var b = Fixture.Simple();
        b.Symmetry(2, "strut", 2);
        return new Simulation(World, b, new(new(500005, 0), new(-speed, 0), angle));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanopyLanding(bool highPressure)
    {
        var b = new Blueprint(Fixture.Catalog()); b.Add("pod");
        int chute = b.Add("silk", 1, "top", "bottom");
        var sim = new Simulation(World, b, new(new(500120, 0), new(highPressure ? -250 : -30, 0)));
        sim.Submit(highPressure ? new(ActionKind.Deploy, chute) : new(ActionKind.Stage));
        var first = sim.Tick();
        var p = sim.State.Vessels.Single().Parts.Single(p => p.Id == chute);
        if (highPressure)
        {
            Assert.Equal(Canopy.Failed, p.Canopy);
            Assert.Contains(first, e => e.Kind == EventKind.ChuteFailed);
            return;
        }
        Assert.Equal(Canopy.Reefed, p.Canopy);
        Assert.Contains(sim.Advance(3).Events, e => e.Kind == EventKind.Opened);
        Assert.InRange(sim.State.Vessels[0].Vertical, -6, 0);
        var result = sim.Advance(30);
        Assert.True(result.State.Vessels.Single().Landed);
        Assert.Empty(result.State.Destroyed);
    }
    [Fact]
    public void CapsuleWithLegsValidates()
    {
        // Radial mounts sit on the bounding box, so legs on the conical pod do not overlap it or the shield.
        var b = new Blueprint(Fixture.Catalog()); int pod = b.Add("pod");
        b.Add("silk", pod, "top", "bottom");
        b.Add("tile", pod, "bottom");
        b.Symmetry(pod, "strut", 2);
        Assert.Empty(b.Validate());
    }
    [Fact]
    public void LegsCushion()
    {
        var sim = Drop(7);
        double peak = 0;
        for (int i = 0; i < 200; i++)
        {
            sim.Tick();
            peak = Math.Max(peak, sim.State.Vessels.SelectMany(s => s.Parts).Max(p => p.Compression));
        }
        var v = sim.State.Vessels.Single();
        Assert.Empty(sim.State.Destroyed);
        Assert.InRange(peak, .01, .45);
        Assert.True(v.Landed, $"height={v.Height} angle={v.Angle} spin={v.AngularVelocity} v={v.Vertical} peak={peak}");
    }
    [Fact]
    public void TiltedFalls()
    {
        var sim = Drop(1, .78);
        sim.Advance(.8);
        Assert.True(Math.Abs(sim.Motion!.Value.Angle) > .9);
        Assert.False(sim.State.Vessels[0].Landed);
    }
    [Fact]
    public void SlidingMakesFrictionAndTorque()
    {
        var b = Fixture.Simple();
        double height = 5.51 + b.Stats(10).Center.X;
        var sim = new Simulation(World, b, new(new(World.Radius + height, 0), new(-1, 3)));
        var v = sim.Advance(.02).State.Vessels.Single();
        Assert.InRange(v.Horizontal, 0, 2.99);
        Assert.True(Math.Abs(v.AngularVelocity) > .001);
        Assert.False(v.Landed);
    }
    [Fact]
    public void FeetBreak()
    {
        var sim = Drop(30);
        sim.Advance(.5);
        Assert.Contains(sim.State.Destroyed, p => p.Type == "strut");
    }
    [Theory]
    [InlineData(4, true)]
    [InlineData(42, false)]
    public void SeaContact(double speed, bool survives)
    {
        var b = new Blueprint(Fixture.Catalog()); b.Add("pod");
        var s = new Simulation(World, b);
        var lon = Enumerable.Range(1, 1000).Select(i => i * .002).First(x => s.TerrainHeight(x) < -10);
        Assert.False(s.SurfaceAt(0).Water);
        Assert.Equal(-s.TerrainHeight(lon), s.SurfaceAt(lon).Depth);
        var up = new Vec(1, 0).Rotate(lon);
        s = new(World, b, new(up * 500001.1, up * (-speed), lon));
        var result = s.Advance(.5);
        Assert.Equal(survives, result.Events.Any(e => e.Kind == EventKind.Splashdown));
        if (survives)
        {
            var v = result.State.Vessels.Single();
            Assert.True(v.Splashed && v.Surface.Water);
            Assert.InRange(v.Height, .99, 1.01);
        }
        else Assert.Single(result.State.Destroyed);
    }
}
