using System.Diagnostics;
using Xunit.Abstractions;
namespace Sim.Tests;

public class PredictionBench(ITestOutputHelper log)
{
    [Fact]
    public void CompareAgainstUnpoweredFlight()
    {
        var e = DynamicsTests.World with { Rotation = 0 };
        var sim = new Simulation(e, Fixture.Simple(), new(new(e.Radius + 5000, 0), new(180, 0)));
        var path = sim.Predict(500, 50);
        Assert.True(path.Truncated);
        sim.Advance(10);
        double error = (path.Points[^1] - sim.Motion!.Value.Position).Length;
        log.WriteLine($"Forecast position error at 10s: {error:F3} m");
        Assert.InRange(error, 0, 10);
    }
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public void Atmospheric(int count)
    {
        var b = new Blueprint(Fixture.Catalog());
        int id = b.Add("pod");
        for (int i = 1; i < count; i++) id = b.Add("tank", id, "bottom");
        var sim = new Simulation(DynamicsTests.World, b, new(new(510000, 0), new(130, 325)));
        var initial = sim.Motion;
        var first = sim.Predict(1500);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 12; i++) sim.Predict(1500);
        sw.Stop();
        log.WriteLine($"Benchmark {count} parts: {sw.Elapsed.TotalMilliseconds / 12:F3} ms / 1500 steps");
        Assert.True(first.Truncated);
        Assert.Equal(initial, sim.Motion);
    }
}
