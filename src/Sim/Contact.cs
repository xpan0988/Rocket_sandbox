namespace Sim;

public sealed partial class Simulation
{
    int nextCraft = 2;
    readonly List<PartState> destroyed = [];
    public int Count => fleet.Count;
    public double TerrainHeight(double longitude)
    {
        double x = Math.IEEERemainder(longitude, Math.Tau);
        double blend = Math.Clamp((Math.Abs(x) - .002) * 100, 0, 1);
        return Earth.Terrain * blend * blend * (3 - 2 * blend) *
            (.65 * Math.Sin(43 * x + Earth.Seed) + .25 * Math.Sin(167 * x - Earth.Seed) + .1 * Math.Sin(503 * x));
    }
    public double Clearance(Vec position, double time) => position.Length - Earth.Radius -
        TerrainHeight(Math.Atan2(position.Y, position.X) - Earth.Rotation * time);

    // Disconnected components inherit the velocity field at their own new centers.
    List<Craft> Rebuild(Craft b, HashSet<int> cuts)
    {
        if (b.Parts.Count == 0)
        {
            fleet.Remove(b);
            if (Focus == b.Id) Focus = fleet.FirstOrDefault()?.Id ?? 0;
            return [];
        }
        var byId = b.Parts.ToDictionary(p => p.N.Id);
        int Root(Piece p)
        {
            while (!cuts.Contains(p.N.Id) && byId.TryGetValue(p.N.Parent, out var parent)) p = parent;
            return p.N.Id;
        }
        var groups = b.Parts.GroupBy(Root).OrderByDescending(g => g.Any(p => p.D.Kind == PartKind.Pod)).ToArray();
        var center = b.Center; var r = b.R; var v = b.V;
        List<Craft> result = [];
        foreach (var group in groups)
        {
            var body = result.Count == 0 ? b : new Craft(nextCraft++, group.ToList())
            { Angle = b.Angle, Spin = b.Spin, InAir = b.InAir, Stage = b.Stage, LastMach = b.LastMach, Peak = b.Peak };
            body.Parts = group.ToList();
            body.Measure();
            var offset = (body.Center - center).Rotate(b.Angle);
            body.R = r + offset; body.V = v + offset.Tangent * b.Spin;
            if (body != b)
            {
                fleet.Add(body);
                Emit(EventKind.Split, b, group.Key, body.Id);
            }
            result.Add(body);
        }
        return result;
    }

    double Gap(Craft b, Piece p, double time, out double speed)
    {
        var u = new Vec(1, 0).Rotate(b.Angle + p.N.Angle);
        var arm = b.Arm(p);
        speed = -1;
        double deepest = double.PositiveInfinity;
        for (int i = 0; i < 4; i++)
        {
            var point = arm + u * ((i % 2 - .5) * p.D.Height) + u.Tangent * ((i / 2 - .5) * p.D.Width);
            var r = b.R + point;
            double gap = Clearance(r, time);
            deepest = Math.Min(deepest, gap);
            if (gap <= 0) speed = Math.Max(speed, (b.V + point.Tangent * b.Spin - Earth.Surface(r)).Length);
        }
        return deepest;
    }
    partial void Contact(Craft b)
    {
        if (b.R.Length - Earth.Radius > Earth.Terrain + b.Extent) return;
        double deepest = double.PositiveInfinity;
        List<Piece> hits = [];
        foreach (var p in b.Parts)
        {
            deepest = Math.Min(deepest, Gap(b, p, Time, out double speed));
            if (speed > p.D.Tolerance) hits.Add(p);
        }
        if (deepest > 0) return;
        if (b.Id != Focus) hits = b.Parts.ToList();
        if (hits.Count > 0)
        {
            foreach (var p in hits)
            {
                destroyed.Add(PartOf(b, p, false)); b.Parts.Remove(p);
                Emit(EventKind.Destroyed, b, p.N.Id);
            }
            Rebuild(b, []);
            return;
        }
        b.R -= b.R * (deepest / b.R.Length);
        b.V = Earth.Surface(b.R); b.Spin = Earth.Rotation;
        b.Grounded = true;
        Emit(EventKind.Landing, b);
    }
}
