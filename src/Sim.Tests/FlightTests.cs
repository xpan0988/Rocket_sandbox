namespace Sim.Tests;

public class FlightTests
{
    private static readonly Scenario Demo = Scenario.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "demo.json")));

    [Fact]
    public void PadHoldsUntilVerticalThrustExceedsWeight()
    {
        var flight = new Flight(Demo);
        Assert.Equal([FlightEvent.Ignition], flight.Advance(1, new(.4, 0)));
        Assert.Equal(Phase.Pad, flight.State.Phase);
        Assert.Equal(1992, flight.State.Fuel, 8);
        Assert.Equal([FlightEvent.Liftoff], flight.Advance(1, new(.501, 0)));
        Assert.InRange(flight.State.Position.Length - Demo.Earth.Radius, .001, .1);
    }

    [Fact]
    public void BurnEndsMidStepAndImpactIsTerminal()
    {
        var flight = new Flight(Demo with { Vehicle = Demo.Vehicle with { Fuel = 1.1 } });
        Assert.Equal([FlightEvent.Ignition, FlightEvent.Liftoff, FlightEvent.FuelDepleted,
            FlightEvent.Shutdown], flight.Advance(.1, new(1, 0)));
        Assert.Equal(0, flight.State.Fuel);
        Assert.Equal(0, flight.State.Thrust);
        Assert.Equal([FlightEvent.Impact], flight.Advance(2, new(1, 0)));
        var end = flight.State;
        Assert.Equal(Demo.Earth.Radius, end.Position.Length, 6);
        Assert.Empty(flight.Advance(1, new(1, 0)));
        Assert.Equal(end, flight.State);
    }

    [Fact]
    public void AirSlowsAscentAndVanishesAtBoundary()
    {
        var earth = Demo.Earth;
        var normal = new Flight(Demo);
        var vacuum = new Flight(Demo with { Earth = earth with { Density = 0 } });
        foreach (var f in new[] { normal, vacuum }) f.Advance(20, new(1, 0));
        Assert.True(normal.State.Velocity.Length < vacuum.State.Velocity.Length);
        Assert.True(normal.State.DynamicPressure > 0);
        var air = earth.Atmosphere(new(earth.Radius + earth.AtmosphereHeight, 0), 0);
        Assert.Equal(0, air.Density);
        Assert.Equal(0, air.Pressure);
        Assert.Equal(default, air.Wind);
    }

    [Fact]
    public void PredictionStopsAtSurfaceAndNeverConsumesFuel()
    {
        var flight = new Flight(Demo);
        flight.Advance(3, new(1, 0));
        var first = flight.Predict(60, 60);
        flight.Advance(2, new(1, 0));
        var state = flight.State;
        var next = flight.Predict(60, 60);
        Assert.Equal(state, flight.State);
        Assert.True(next.Max(p => p.Length) > first.Max(p => p.Length));
        Assert.True(next.Count < 61);
        Assert.Equal(Demo.Earth.Radius, next[^1].Length, 6);
        flight.Advance(1, default);
        Assert.Equal(next[1], flight.State.Position);
    }

    [Fact]
    public void ExactBurnDurationLeavesNoResidualThrust()
    {
        var flight = new Flight(Demo);
        var events = flight.Advance(Demo.Vehicle.Fuel / Demo.Vehicle.BurnRate, new(1, 0));
        Assert.Contains(FlightEvent.FuelDepleted, events);
        Assert.Equal(0, flight.State.Thrust);
    }

    [Fact]
    public void InvalidCommandsAreAtomic()
    {
        var flight = new Flight(Demo);
        var initial = flight.State;
        Assert.Throws<InvalidOperationException>(() => flight.Advance(1, default, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => flight.Advance(1, new(double.NaN, 0)));
        Assert.Equal(initial, flight.State);
    }

    [Fact]
    public void CircularAndEscapeApsides()
    {
        var earth = Demo.Earth;
        double radius = earth.Radius * 2;
        double speed = Math.Sqrt(earth.Mu / radius);
        var circle = Orbit.Measure(earth, new(radius, 0), new(0, -speed));
        Assert.Equal(earth.Radius, circle.Periapsis, 6);
        Assert.Equal(earth.Radius, circle.Apoapsis!.Value, 6);
        Assert.Equal(Math.Tau * radius / speed, circle.Period!.Value, 6);
        var escape = Orbit.Measure(earth, new(radius, 0), new(0, 2 * speed));
        Assert.Null(escape.Apoapsis);
        Assert.Null(escape.Period);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void LaunchCoastBurnAndWarp(int direction)
    {
        var flight = new Flight(Demo);
        flight.Advance(40, new(1, 0));
        while (flight.State.Velocity.X > 110 && flight.State.Time < 200)
            flight.Advance(.1, default);
        double? before = flight.State.Orbit.Apoapsis;
        flight.Advance(28, new(1, direction * Math.PI / 2));
        Assert.NotEqual(before, flight.State.Orbit.Apoapsis);
        flight.Advance(.1, default);
        var start = flight.State;
        Assert.True(start.CanWarp, start.ToString());
        double period = start.Orbit.Period!.Value;
        var path = flight.Predict(period * 2, 128);
        Assert.InRange((path[0] - path[^1]).Length, 0, .001);
        flight.Advance(period / 4, default, 4001);
        Assert.InRange((path[32] - flight.State.Position).Length, 0, .001);
        Assert.Equal(direction, Math.Sign(flight.State.Position.Y));
        flight.Advance(period * .75, default);
        Assert.InRange((start.Position - flight.State.Position).Length, 0, .001);
        Assert.InRange((start.Velocity - flight.State.Velocity).Length, 0, .00001);
    }
}
