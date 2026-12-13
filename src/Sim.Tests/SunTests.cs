using System.Text.Json;
namespace Sim.Tests;

public class SunTests
{
    static double Elevation(Simulation sim)
    {
        var p = sim.State.Vessels.Single().Position;
        var up = p / p.Length;
        return Math.Asin(Math.Clamp(up.Dot(sim.State.Sun), -1, 1));
    }

    [Fact]
    public void DefaultIsNoon()
    {
        var sim = new Simulation(DynamicsTests.World, Fixture.Simple());
        Assert.Equal(12, sim.LaunchHour);
        Assert.Equal(new Vec(1, 0), sim.State.Sun);
        Assert.Equal(12, sim.LocalHour(sim.State.Vessels.Single().Position), 9);
        Assert.Equal(Math.PI / 2, Elevation(sim), 9);
    }

    [Theory]
    [InlineData(0, -90)]
    [InlineData(6, 0)]
    [InlineData(6.6, 9)]
    [InlineData(9, 45)]
    [InlineData(12, 90)]
    [InlineData(16.5, 22.5)]
    [InlineData(18, 0)]
    [InlineData(22.5, -67.5)]
    public void LaunchHourSetsSiteElevation(double hour, double degrees)
    {
        var sim = new Simulation(DynamicsTests.World, Fixture.Simple(), null, hour);
        Assert.Equal(degrees * Math.PI / 180, Elevation(sim), 9);
        Assert.Equal(hour, sim.LocalHour(sim.State.Vessels.Single().Position), 9);
    }

    [Theory]
    [InlineData(6.6)]
    [InlineData(22.5)]
    public void SiteTimeAdvancesWithRotation(double hour)
    {
        // A landed craft turns with the planet, so after a quarter rotation the site is six hours later.
        var world = DynamicsTests.World;
        var sim = new Simulation(world, Fixture.Simple(), null, hour);
        var sun = sim.State.Sun;
        int ticks = (int)Math.Round(Math.PI / 2 / world.Rotation / Simulation.Step);
        for (int i = 0; i < ticks; i++) sim.Tick();
        var craft = sim.State.Vessels.Single();
        Assert.True(craft.Landed);
        Assert.Equal(sun, sim.State.Sun);
        double expected = (hour + 24 * world.Rotation * sim.Time / Math.Tau) % 24;
        Assert.Equal(expected, sim.LocalHour(craft.Position), 6);
        Assert.InRange(Math.Abs(expected - (hour + 6) % 24), 0, .01);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(24)]
    [InlineData(double.NaN)]
    public void RejectsInvalidHour(double hour) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new Simulation(DynamicsTests.World, Fixture.Simple(), null, hour));

    [Fact]
    public void SunDoesNotChangePhysics()
    {
        // The default stays bit-identical to an explicit noon, and the sun is not an input to any force.
        static (Simulation Sim, Signal[] Events) Fly(double? hour)
        {
            var sim = hour is { } h ? new Simulation(DynamicsTests.World, Fixture.Simple(), null, h) : new Simulation(DynamicsTests.World, Fixture.Simple());
            sim.Submit(new(ActionKind.Stage)); sim.Submit(new(ActionKind.Throttle, 1));
            var events = new List<Signal>();
            for (int i = 0; i < 1500; i++) events.AddRange(sim.Tick());
            return (sim, events.ToArray());
        }
        var noon = Fly(null);
        foreach (double? hour in new double?[] { 12, 3.25 })
        {
            var other = Fly(hour);
            Assert.Equal(noon.Events, other.Events);
            Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(noon.Sim.State.Vessels), JsonSerializer.SerializeToUtf8Bytes(other.Sim.State.Vessels));
        }
    }

    [Fact]
    public void ScriptCarriesLaunchHour()
    {
        string json = Fixture.Read("flights/scaled.json");
        Assert.Equal(12, new FlightScript(json, Fixture.Read).Sim.LaunchHour);
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        node["LaunchHour"] = 22.5;
        var script = new FlightScript(node.ToJsonString(), Fixture.Read);
        Assert.Equal(22.5, script.Sim.LaunchHour);
        Assert.Equal(Simulation.SunFor(22.5), script.Sim.State.Sun);
    }
}
