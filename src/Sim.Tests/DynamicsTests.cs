using System.Text.Json;
namespace Sim.Tests;

public class DynamicsTests
{
    internal static Planet World => JsonSerializer.Deserialize<Planet>(Fixture.Read("scaled.json"))!;
    internal static Simulation Launch(Blueprint b, double throttle = 1, Initial? initial = null)
    {
        var sim = new Simulation(World, b, initial);
        sim.Submit(new(ActionKind.Stage)); sim.Submit(new(ActionKind.Throttle, throttle)); return sim;
    }
    [Fact]
    public void PadAndRotation()
    {
        var b = Fixture.Simple(); double ratio = b.Stats(World.SurfaceGravity).Twr;
        var sim = Launch(b, .9 / ratio);
        Assert.Equal(World.Rotation * sim.Motion!.Value.Position.X, sim.Motion.Value.Velocity.Y);
        Assert.DoesNotContain(sim.Tick(), e => e.Kind == EventKind.Liftoff);
        sim.Submit(new(ActionKind.Throttle, 1.001 / ratio));
        Assert.Contains(sim.Tick(), e => e.Kind == EventKind.Liftoff);
        Assert.InRange(sim.Motion.Value.Velocity.Dot(sim.Motion.Value.Position) / sim.Motion.Value.Position.Length, 0, .01);
    }
    [Fact]
    public void OffsetThrust()
    {
        var b = Fixture.Simple(); b.Add("tank", 2, "right", "left");
        var sim = Launch(b);
        sim.Tick();
        Assert.True(sim.Motion!.Value.Spin > .01);
    }
    [Fact]
    public void PressureChangesAcceleration()
    {
        double Gain(double h)
        {
            var sim = Launch(Fixture.Simple(), 1, new(new(World.Radius + h, 0), default));
            sim.Tick(); return sim.Motion!.Value.Velocity.X;
        }
        Assert.True(Gain(50000) > Gain(10));
    }
    [Fact]
    public void PassiveStability()
    {
        double Peak(bool fins)
        {
            var b = Fixture.Simple();
            if (fins) b.Symmetry(3, "fin", 2);
            var stats = b.Stats(10);
            Assert.Equal(fins, stats.Pressure.X < stats.Center.X);
            var sim = new Simulation(World, b, new(new(World.Radius + 1000, 0), new(240, 125), .08));
            double peak = 0;
            for (int i = 0; i < 250; i++) { sim.Tick(); peak = Math.Max(peak, Math.Abs(sim.Motion!.Value.Angle)); }
            return peak;
        }
        Assert.True(Peak(false) > 2);
        Assert.True(Peak(true) < .2);
    }
}
