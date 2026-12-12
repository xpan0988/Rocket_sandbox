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
