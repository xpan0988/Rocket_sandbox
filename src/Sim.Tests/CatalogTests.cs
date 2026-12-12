using System.Text.Json;
namespace Sim.Tests;

public class CatalogTests
{
    [Fact]
    public void FamiliesAndAdapters()
    {
        var catalog = Fixture.Catalog();
        foreach (double size in new[] { 1d, 2, 4 })
        {
            var family = catalog.Values.Where(p => p.Geometry.Bottom == size).ToArray();
            Assert.True(family.Where(p => p.Kind == PartKind.Tank).Select(p => p.Height).Distinct().Count() >= 2);
            Assert.Contains(family, p => p.Kind == PartKind.Nose);
            Assert.Contains(family, p => p.Kind == PartKind.Separator);
        }
        Assert.True(catalog["vac"].Geometry.Exit > 2 * catalog["sea"].Geometry.Exit);
        var b = new Blueprint(catalog);
        int root = b.Add("probe");
        Assert.Throws<ArgumentException>(() => b.Add("long", root, "bottom"));
        int neck = b.Add("neck-s", root, "bottom");
        int large = b.Add("neck-l", neck, "bottom");
        int tank = b.Add("tank-l", large, "bottom");
        int mount = b.Add("cluster", tank, "bottom");
        b.Add("sea", mount, "bayL"); b.Add("sea", mount, "bayR");
        Assert.Empty(b.Validate());
        var s = DynamicsTests.Launch(b);
        s.Tick();
        Assert.Equal(2, s.State.Vessels.Single().Engines.Count(e => e.Ignited));
    }
    [Fact]
    public void EveryConnectionAndShapeIsUsable()
    {
        var catalog = Fixture.Catalog();
        foreach (var p in catalog.Values)
        {
            Assert.Equal(p.Height, p.Geometry.Length);
            Assert.All(p.Ports.Values, port => Assert.True(port.Size > 0));
        }
        Assert.Throws<JsonException>(() => Definition.Catalog("[]"));
        foreach (var suffix in new[] { "-s", "", "-l" })
        {
            var b = new Blueprint(catalog);
            int root = b.Add(suffix == "-s" ? "probe" : "pod");
            if (suffix == "-l") root = b.Add("neck-l", root, "bottom");
            int tank = b.Add("tank" + suffix, root, "bottom");
            int joint = b.Add("joint" + suffix, tank, "bottom");
            int lower = b.Add("long" + suffix, joint, "bottom");
            b.Add("nose" + suffix, lower, "bottom", "bottom");
            Assert.Empty(b.Validate());
        }
    }
    [Fact]
    public void LegacyAndUnknownVersions()
    {
        var json = Fixture.Simple().ToJson().Replace("\"Version\":2", "\"Version\":1");
        var migrated = Blueprint.Parse(json, Fixture.Catalog());
        Assert.Contains("\"Version\":2", migrated.ToJson());
        Assert.Throws<JsonException>(() => Definition.Catalog("{\"Version\":99}"));
    }
}
