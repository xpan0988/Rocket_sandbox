namespace Sim.Tests;

public class PayloadTests
{
    [Fact]
    public void SolidBurnsAfterSeparation()
    {
        var b = Fixture.Simple();
        var sides = b.Symmetry(2, "side", 2);
        foreach (int id in sides)
        {
            bool left = b[id].Position.Y < 0;
            int booster = b.Add("ember", id, left ? "left" : "right", left ? "right" : "left");
            b.Add("cap", booster, "top", "bottom");
        }
        Assert.Equal(3, b.Stages()[0].Length);
        Assert.Equal(sides, b.Stages()[1]);
        var sim = DynamicsTests.Launch(b, .25, new(new(610000, 0), default));
        sim.Tick();
        var ship = sim.State.Vessels.Single();
        Assert.Equal(2, ship.Engines.Count(e => e.Throttle == 1));
        Assert.Equal(.25, ship.Engines.Single(e => e.Id == 3).Throttle);
        sim.Submit(new(ActionKind.Throttle, 0)); sim.Submit(new(ActionKind.Stage));
        sim.Tick();
        var fragments = sim.State.Vessels.Where(v => v.Id != sim.Focus).ToArray();
        Assert.Equal(2, fragments.Length);
        foreach (var v in fragments)
        {
            Assert.Equal(1, v.Engines.Single().Throttle);
            Assert.Equal(800 - 32 * .04, v.Parts.Single(p => p.Type == "ember").Resources[Resource.Solid], 6);
        }
        var f = sim.Advance(25);
        Assert.Equal(2, f.Events.Count(e => e.Kind == EventKind.FuelDepleted));
        Assert.All(f.State.Vessels.SelectMany(v => v.Engines), e => Assert.False(e.Ignited));
    }

    [Fact]
    public void FairingSplitsIntoEqualHalves()
    {
        var b = Fixture.Simple();
        int shell = b.Add("shell", 1, "top", "bottom");
        var sim = new Simulation(DynamicsTests.World, b, new(new(600000, 0), default));
        double mass = sim.State.Vessels.Single().Mass;
        sim.Submit(new(ActionKind.Jettison, shell));
        Assert.Contains(sim.Tick(), e => e.Kind == EventKind.FairingReleased);
        var vessels = sim.State.Vessels;
        Assert.Equal(3, vessels.Count);
        Assert.Equal(mass, vessels.Sum(v => v.Mass), 8);
        Assert.Equal(new[] { -1, 1 }, vessels.Skip(1).Select(v => v.Parts.Single().FairingHalf));
        Assert.True(vessels[1].Velocity.Y < 0 && vessels[2].Velocity.Y > 0);
    }
    [Fact]
    public void MountUsesIndividualArms()
    {
        var b = Fixture.Simple(); b.Remove(3);
        int mount = b.Add("twin", 2, "bottom");
        int left = b.Add("vernier", mount, "bayL");
        b.Add("vernier", mount, "bayR");
        var initial = new Initial(new(600000, 0), default);
        var symmetric = DynamicsTests.Launch(b, 1, initial);
        symmetric.Tick();
        Assert.Equal(0, symmetric.Motion!.Value.Spin, 10);
        b.CustomStages = [[left]];
        var offset = DynamicsTests.Launch(b, 1, initial);
        offset.Tick();
        Assert.True(offset.Motion!.Value.Spin > 0);
    }
}
