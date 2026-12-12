using System.Text.Json;
namespace Sim.Tests;

internal static class Fixture
{
    internal static string Read(string path) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, path));
    internal static IReadOnlyDictionary<string, Definition> Catalog() => Definition.Catalog(Read("parts/catalog.json"));
    internal static Blueprint Simple()
    {
        var b = new Blueprint(Catalog());
        b.Add("pod"); b.Add("tank", 1, "bottom"); b.Add("sea", 2, "bottom"); return b;
    }
}
public class DesignTests
{
    [Fact]
    public void ParallelCircuitsHaveIndependentBurnTimes()
    {
        var b = Fixture.Simple();
        int joint = b.Add("side", 2, "right", "left");
        int tank = b.Add("long", joint, "right", "left");
        int engine = b.Add("vac", tank, "bottom");
        b.CustomStages = [[3, engine], [joint]];
        Assert.Empty(b.Validate());
        var stats = b.Stats(10);
        double middle = stats.Mass - 15 * 140;
        double expected = 475000d / 140 * Math.Log(stats.Mass / middle) + 125000d / 40 * Math.Log(middle / (middle - 4400));
        Assert.Equal(expected, stats.Stages[0].Sea, 7);
        Assert.Equal(0, stats.Stages[1].Vacuum);
    }
    [Fact]
    public void Tree()
    {
        var b = Fixture.Simple();
        var twins = b.Symmetry(2, "fin", 2);
        Assert.Empty(b.Validate());
        var s = b.Stats(10);
        Assert.Equal(1944, s.Mass);
        Assert.Equal(350000 / 19440d, s.Twr, 9);
        Assert.True(s.Center.X < 0 && s.Pressure.X < 0 && Math.Abs(s.Center.Y) < 1e-10);
        Assert.True(s.Stages.Single().Vacuum > s.Stages.Single().Sea);
        b.Remove(twins[0]); b.Move(twins[1], 2, "left", "right");
        Assert.True(b[twins[1]].Position.Y < 0);
        b.Remove(twins[1]); Assert.Equal(4, b.Symmetry(2, "side", 4).Length);
        Assert.Empty(b.Validate());
        b.Remove(2); Assert.Single(b.Nodes);
    }
    [Fact]
    public void Errors()
    {
        var b = new Blueprint(Fixture.Catalog()); Assert.NotEmpty(b.Validate());
        b.Add("pod"); b.Add("sea", 1, "bottom");
        Assert.Contains(b.Validate(), e => e.Contains("燃料"));
        b.Add("tank", 1, "right", "left"); b.Add("long", 2, "right", "left");
        Assert.Contains(b.Validate(), e => e.Contains("重叠"));
    }
    [Fact]
    public void RoundTrip()
    {
        var b = Fixture.Simple(); b.CustomStages = [[3]];
        string json = b.ToJson();
        Assert.Equal(json, Blueprint.Parse(json, Fixture.Catalog()).ToJson());
        Assert.Throws<JsonException>(() => Blueprint.Parse(json.Replace("Version\":1", "Version\":9"), Fixture.Catalog()));
        Assert.Equal(2, Blueprint.Parse(Fixture.Read("stack.json"), Fixture.Catalog()).Stages().Length);
    }
}
