namespace Sim.Tests;

public class StackTests
{
    private static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
    private static readonly Scenario Demo = Scenario.Parse(Read("demo.json"));
    private static readonly LegacyBlueprint Stack = LegacyBlueprint.Parse(Read("stack.json"));

    [Fact]
    public void ActiveTanksDrainAndCenterMovesForward()
    {
        var flight = new Flight(Demo, Stack);
        var initial = flight.State;
        Assert.Equal(3000, initial.MassProperties.Mass);
        Assert.Equal(800, initial.Fuel);
        Assert.Empty(flight.Separate());
        flight.Advance(20, new(1, 0));
        var state = flight.State;
        Assert.Equal(2600, state.MassProperties.Mass, 7);
        Assert.True(state.MassProperties.CenterFromNose < initial.MassProperties.CenterFromNose);
        Assert.True(state.MassProperties.Inertia < initial.MassProperties.Inertia);
    }

    [Fact]
    public void EarlySeparationDropsResidualFuelWithoutVelocityJump()
    {
        var flight = new Flight(Demo, Stack);
        flight.Advance(5, new(1, 0.4));
        var before = flight.State;
        Assert.Equal([FlightEvent.Shutdown, FlightEvent.Separation], flight.Separate());
        var after = flight.State;
        Assert.Equal(before.Velocity, after.Velocity);
        Assert.Equal(before.Position, after.Position);
        Assert.Equal(before.Angle, after.Angle);
        Assert.Equal(before.AngularVelocity, after.AngularVelocity);
        Assert.Equal(5, after.PartCount);
        Assert.Equal(1760, after.MassProperties.Mass);
        Assert.Equal(1200, after.Fuel);
        Assert.Equal(0, after.Thrust);
        Assert.Empty(flight.Separate());
    }

    [Fact]
    public void SteeringHasInertiaAndPredictionIsIsolated()
    {
        var flight = new Flight(Demo, Stack);
        flight.Advance(2, new(1, 0));
        flight.Advance(.2, new(1, 1));
        var s = flight.State;
        Assert.InRange(s.Angle, .0001, .1);
        Assert.True(s.AngularVelocity > 0);
        flight.Predict(20, 10);
        Assert.Equal(s, flight.State);
        flight.Advance(10, new(1, 1));
        Assert.True(flight.State.Velocity.Y > 0);
    }

    [Fact]
    public void TwoStageTrialReachesOrbit()
    {
        var flight = new Flight(Demo, Stack);
        Assert.Contains(FlightEvent.FuelDepleted, flight.Advance(40, new(1, 0)));
        Assert.Equal([FlightEvent.Separation], flight.Separate());
        flight.Advance(60, new(0, Math.PI / 2));
        Assert.Equal(Math.PI / 2, flight.State.Angle, 6);
        Assert.Contains(FlightEvent.Ignition, flight.Advance(28, new(1, Math.PI / 2)));
        flight.Advance(.1, new(0, Math.PI / 2));
        var state = flight.State;
        Assert.True(state.CanWarp);
        flight.Advance(1, new(0, Math.PI / 2), 100);
        Assert.Equal(state.Orbit.Periapsis, flight.State.Orbit.Periapsis, 5);
    }

    [Fact]
    public void RejectsMissingSeparatorPodTankOrEngine()
    {
        foreach (var kind in new[] { PartKind.Separator, PartKind.Pod, PartKind.Tank, PartKind.Engine })
            Assert.Throws<ArgumentException>(() => new LegacyBlueprint(Stack.Parts.Where(p => p.Kind != kind)));
    }
}
