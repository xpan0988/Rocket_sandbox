using System.Text.Json;
namespace Sim.Tests;

public class StabilityTests
{
    static (Blueprint Design, Planet World) Example(string name)
    {
        using var doc = JsonDocument.Parse(Fixture.Read($"flights/{name}.json"));
        var design = Blueprint.Parse(doc.RootElement.GetProperty("Blueprint").GetRawText(), Fixture.Catalog());
        var world = JsonSerializer.Deserialize<Planet>(Fixture.Read(doc.RootElement.GetProperty("World").GetString() + ".json"))!;
        return (design, world);
    }

    // Worst angle between the body axis and the airflow over the first <paramref name="seconds"/> of a full-throttle,
    // SAS-off climb, after a short pitch kick at 5 s.
    static double WorstAttack(Blueprint design, Planet world, double seconds)
    {
        var sim = new Simulation(world, design);
        sim.Submit(new(ActionKind.Stage)); sim.Submit(new(ActionKind.Throttle, 1));
        double worst = 0;
        for (int i = 0; i < seconds / Simulation.Step; i++)
        {
            if (i == 250) sim.Submit(new(ActionKind.Pitch, 1));
            if (i == 251) sim.Submit(new(ActionKind.Pitch, 0));
            sim.Tick();
            var v = sim.State.Vessels.Single(x => x.Id == sim.State.Focus);
            var air = v.Velocity - world.Surface(v.Position);
            if (v.Air.Density <= 0 || air.Length < 30) continue;
            worst = Math.Max(worst, Math.Abs(Math.IEEERemainder(v.Angle - Math.Atan2(air.Y, air.X), Math.Tau)));
        }
        return worst;
    }

    [Theory]
    [InlineData("scaled")]
    [InlineData("real")]
    public void ExamplesClimbStablyWithoutSas(string name)
    {
        var (design, world) = Example(name);
        var stats = design.Stats(world.SurfaceGravity);
        Assert.True(stats.Pressure.X < stats.Center.X - 1, $"pressure {stats.Pressure.X} centre {stats.Center.X}");
        Assert.InRange(WorstAttack(design, world, 60) * 180 / Math.PI, 0, 3);
    }

    [Fact]
    public void PressureEstimateMatchesFinlessInstability()
    {
        // Without the fins the pod's drag sits ahead of the centre of mass; Stats reports that, and the climb diverges.
        var (_, world) = Example("scaled");
        var doc = System.Text.Json.Nodes.JsonNode.Parse(Fixture.Read("flights/scaled.json"))!["Blueprint"]!;
        var nodes = doc["Nodes"]!.AsArray();
        foreach (var fin in nodes.Where(n => n!["Type"]!.GetValue<string>() == "fin").ToArray()) nodes.Remove(fin);
        var bare = Blueprint.Parse(doc.ToJsonString(), Fixture.Catalog());
        var stats = bare.Stats(world.SurfaceGravity);
        Assert.True(stats.Pressure.X > stats.Center.X);
        Assert.True(WorstAttack(bare, world, 30) * 180 / Math.PI > 30);
    }
}
