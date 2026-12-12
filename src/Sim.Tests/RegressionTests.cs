using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit.Abstractions;

namespace Sim.Tests;

public class RegressionTests(ITestOutputHelper output)
{
    static (Simulation Simulation, List<Signal> Events) Fly(string name, bool west = false)
    {
        string json = Fixture.Read($"flights/{name}.json");
        if (west)
        {
            var doc = JsonNode.Parse(json)!;
            foreach (var item in doc["Steps"]!.AsArray())
            {
                if (item!["When"]!.GetValue<string>() == "AngleAbove")
                {
                    item["When"] = "AngleBelow"; item["Threshold"] = -item["Threshold"]!.GetValue<double>();
                }
                foreach (var cmd in item["Commands"]!.AsArray())
                    if (cmd!["Kind"]!.GetValue<string>() == "Pitch") cmd["Value"] = -cmd["Value"]!.GetValue<double>();
            }
            json = doc.ToJsonString();
        }
        var plan = new FlightScript(json, Fixture.Read);
        List<Signal> signals = [];
        for (int i = 0; i < 60000 && !plan.Complete; i++) signals.AddRange(plan.Tick());
        Assert.True(plan.Complete && plan.Sim.CanWarp);
        var state = plan.Sim.State;
        Assert.True(state.Vessels.Single(v => v.Id == state.Focus).Orbit.Periapsis > state.Earth.AtmosphereHeight);
        return (plan.Sim, signals);
    }
    [Theory]
    [InlineData("scaled")]
    [InlineData("real")]
    public void ScriptOrbit(string name)
    {
        var (sim, events) = Fly(name);
        foreach (var kind in new[] { EventKind.MaxQ, EventKind.Supersonic, EventKind.ExitAir, EventKind.Split, EventKind.Ignition, EventKind.Shutdown })
            Assert.Contains(events, e => e.Kind == kind);
        var path = sim.Predict();
        Assert.True((path.Points[0] - path.Points[^1]).Length < .001);
        output.WriteLine($"{name}: {sim.Time:F2}s, PE={sim.State.Vessels[0].Orbit.Periapsis:F1} m");
    }
    [Fact]
    public void Repeatable()
    {
        var first = Fly("scaled"); var second = Fly("scaled");
        Assert.Equal(first.Events, second.Events);
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(first.Simulation.State), JsonSerializer.SerializeToUtf8Bytes(second.Simulation.State));
        Assert.Equal(BitConverter.DoubleToInt64Bits(first.Simulation.Motion!.Value.Angle), BitConverter.DoubleToInt64Bits(second.Simulation.Motion!.Value.Angle));
    }
    [Fact]
    public void RotationSavesDeltaV()
    {
        double Cost(bool west)
        {
            var state = Fly("scaled", west).Simulation.State.Vessels[0];
            return 180000d / 40 * Math.Log(1870 / state.Mass);
        }
        double east = Cost(false), west = Cost(true);
        output.WriteLine($"Upper stage east {east:F1}, west {west:F1} m/s");
        Assert.True(east < west);
    }
    [Fact]
    public void HundredParts()
    {
        var b = new Blueprint(Fixture.Catalog());
        int id = b.Add("pod");
        for (int i = 0; i < 98; i++) id = b.Add("tank", id, "bottom");
        int engine = b.Add("sea", id, "bottom");
        void Edit()
        {
            b.Remove(engine); engine = b.Add("sea", id, "bottom");
            _ = b.Stats(9.8);
        }
        var sim = DynamicsTests.Launch(b, 1, new(new(510000, 0), new(100, 125)));
        for (int i = 0; i < 200; i++) { Edit(); sim.Tick(); }
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 2000; i++) Edit();
        double edit = watch.Elapsed.TotalMilliseconds / 2000;
        watch.Restart();
        for (int i = 0; i < 2000; i++) sim.Tick();
        double tick = watch.Elapsed.TotalMilliseconds / 2000;
        output.WriteLine($"100 parts: edit+stats {edit:F4} ms, physics tick {tick:F4} ms, mean over 2000 iterations");
        Assert.Equal(100, sim.State.Vessels.Single().Parts.Count);
        Assert.True(edit < 1);
        Assert.True(tick < Simulation.Step * 1000);
    }
}
