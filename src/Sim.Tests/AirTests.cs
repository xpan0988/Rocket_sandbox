namespace Sim.Tests;

public class AirTests
{
    static Blueprint Pod()
    {
        var b = new Blueprint(Fixture.Catalog()); b.Add("pod"); return b;
    }
    [Theory]
    [InlineData("nose")]
    [InlineData("shell")]
    public void UpstreamCover(string cover)
    {
        var e = DynamicsTests.World;
        Initial start = new(new(501000, 0), new(200, 125.25));
        var bare = new Simulation(e, Pod(), start);
        var b = Pod(); b.Add(cover, 1, "top", "bottom");
        var shrouded = new Simulation(e, b, start);
        double Drag(Simulation s)
        {
            s.Tick();
            var ship = s.State.Vessels[0];
            return (ship.Acceleration - e.Gravity(start.Position)).Length * ship.Mass;
        }
        Assert.True(Drag(bare) > Drag(shrouded));
        var p = shrouded.State.Vessels[0].Parts[0];
        Assert.Equal(0, p.Exposure, 9);
        Assert.Equal(0, p.Heating, 8);
    }
    [Fact]
    public void PartialShadow()
    {
        var b = Pod();
        b.Add("neck-l", 1, "bottom");
        var sim = new Simulation(DynamicsTests.World with { Rotation = 0 }, b, new(new(501000, 0), new(300, 0)));
        var parts = sim.Advance(.02).State.Vessels.Single().Parts;
        Assert.Equal(.5, parts[1].Exposure, 8);
        Assert.Equal(parts[0].Heating / 2, parts[1].Heating, 6);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void ShieldCoversConicalPod(double degrees)
    {
        // The pod tapers from the shield's 2 m to a 1 m top, so a base-first capsule stays in the shield's shadow at moderate angles of attack.
        var pod = Fixture.Catalog()["pod"];
        Assert.Equal(Shape.Cone, pod.Geometry.Shape);
        Assert.True(pod.Geometry.Top < pod.Geometry.Bottom);
        var b = Pod(); b.Add("tile", 1, "bottom");
        var world = DynamicsTests.World with { Rotation = 0 };
        var sim = new Simulation(world, b, new(new(510000, 0), new Vec(-6000, 0).Rotate(degrees * Math.PI / 180)));
        var parts = sim.Advance(.02).State.Vessels.Single().Parts;
        Assert.Equal(0, parts[0].Exposure, 9);
        Assert.Equal(0, parts[0].Heating, 8);
        Assert.Equal(1, parts[1].Exposure, 9);
    }
    [Fact]
    public void Reentry()
    {
        var world = DynamicsTests.World with { Rotation = 0 };
        var start = new Initial(new(510000, 0), new(-6000, 0));
        var bare = new Simulation(world, Pod(), start);
        var b = Pod(); b.Add("tile", 1, "bottom");
        var shielded = new Simulation(world, b, start);
        Assert.Contains(bare.Advance(2.5).Events, e => e.Kind == EventKind.Overheated);
        var result = shielded.Advance(2.5);
        Assert.Empty(result.State.Destroyed);
        var parts = result.State.Vessels.Single().Parts;
        Assert.True(parts[0].Temperature < parts[1].Temperature);
    }
}
