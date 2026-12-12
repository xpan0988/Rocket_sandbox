namespace Sim;

public readonly record struct SurfaceSample(double Elevation, double Depth, Vec Normal)
{
    public bool Water => Depth > 0;
}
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
    public SurfaceSample SurfaceAt(double longitude)
    {
        double h = TerrainHeight(longitude);
        double slope = h <= 0 ? 0 : (TerrainHeight(longitude + 1e-6) - TerrainHeight(longitude - 1e-6)) / (2e-6 * (Earth.Radius + h));
        return new(Math.Max(0, h), Math.Max(0, -h), new Vec(1, 0).Rotate(longitude - Math.Atan(slope)));
    }
    public double Clearance(Vec position, double time) => position.Length - Earth.Radius -
        Math.Max(0, TerrainHeight(Math.Atan2(position.Y, position.X) - Earth.Rotation * time));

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
        var groups = b.Parts.GroupBy(Root).OrderByDescending(g => g.Any(p => p.D.IsRoot)).ToArray();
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

    readonly record struct Touch(Vec Arm, Vec Normal, double Penetration, Piece Piece);
    readonly List<Touch> contacts = [];

    static Vec Corner(Craft b, Piece p, int i)
    {
        var axis = new Vec(1, 0).Rotate(b.Angle + p.N.Angle);
        return b.Arm(p) + axis * ((i % 2 - .5) * p.D.Height) + axis.Tangent * ((i / 2 - .5) * p.D.Width);
    }
    static double InverseMass(Craft b, Vec arm, Vec dir)
    {
        double lever = arm.Cross(dir);
        return 1 / b.Mass + lever * lever / b.Inertia;
    }
    static void Impulse(Craft b, Vec arm, Vec impulse)
    {
        b.V += impulse / b.Mass;
        b.Spin += arm.Cross(impulse) / b.Inertia;
    }
    Vec Relative(Craft b, Vec arm) => b.V + arm.Tangent * b.Spin - Earth.Surface(b.R + arm);

    partial void Contact(Craft b)
    {
        if (b.R.Length - Earth.Radius > Earth.Terrain + b.Extent) { b.Rest = 0; return; }
        contacts.Clear();
        List<Piece>? lost = null;
        bool wet = false;
        double correction = 0;
        foreach (var p in b.Parts)
        {
            p.Compression = 0;
            bool broken = false;
            for (int i = 0; i < 4; i++)
            {
                var arm = Corner(b, p, i);
                var pos = b.R + arm;
                double gap = Clearance(pos, Time);
                if (gap > 0) continue;
                if (p.D.Kind == PartKind.Leg && (i % 2 == 1 || (i >= 2) != (p.N.Position.Y > 0))) continue;
                var s = SurfaceAt(Math.Atan2(pos.Y, pos.X) - Earth.Rotation * Time);
                wet |= s.Water;
                var normal = s.Normal.Rotate(Earth.Rotation * Time);
                double speed = Math.Max(0, -Relative(b, arm).Dot(normal));
                if (speed > (s.Water ? p.D.WaterTolerance : p.D.Tolerance)) broken = true;
                double travel = s.Water ? 0 : p.D.Stroke;
                p.Compression = Math.Max(p.Compression, Math.Min(-gap, travel));
                correction = Math.Max(correction, -gap - travel);
                contacts.Add(new(arm, normal, -gap, p));
            }
            if (broken) (lost ??= []).Add(p);
        }
        if (lost != null) { Destroy(b, lost); return; }
        if (contacts.Count == 0) { b.Rest = 0; return; }
        Vec up = b.R / b.R.Length;
        b.R += up * correction;
        if (wet)
        {
            // Buoyancy and angular drag are approximated by settling at sea level.
            b.V = Earth.Surface(b.R); b.Spin = Earth.Rotation;
            b.Grounded = b.Splashed = true;
            Emit(EventKind.Splashdown, b);
            return;
        }
        // Compliant feet absorb energy before reaching their hard travel stops.
        foreach (var c in contacts)
        {
            double stroke = c.Piece.D.Stroke;
            if (stroke <= 0 || c.Penetration >= stroke) continue;
            double vn = Relative(b, c.Arm).Dot(c.Normal);
            double rate = c.Piece.D.Tolerance / stroke;
            double dv = Math.Max(0, rate * (rate * c.Penetration - 1.5 * vn) * Step);
            double impulse = dv / InverseMass(b, c.Arm, c.Normal);
            Impulse(b, c.Arm, c.Normal * impulse);
            Friction(b, c, impulse);
        }
        // Sequential non-penetration impulses converge for multiple simultaneous supports.
        var normalSum = new double[contacts.Count];
        var frictionSum = new double[contacts.Count];
        for (int pass = 0; pass < 32; pass++)
            for (int k = 0; k < contacts.Count; k++)
            {
                var c = contacts[k];
                if (c.Penetration < c.Piece.D.Stroke) continue;
                double vn = Relative(b, c.Arm).Dot(c.Normal);
                double total = Math.Max(0, normalSum[k] - vn / InverseMass(b, c.Arm, c.Normal));
                Impulse(b, c.Arm, c.Normal * (total - normalSum[k]));
                normalSum[k] = total;
                Vec tangent = c.Normal.Tangent;
                double vt = Relative(b, c.Arm).Dot(tangent);
                double friction = Math.Clamp(frictionSum[k] - vt / InverseMass(b, c.Arm, tangent), -.72 * total, .72 * total);
                Impulse(b, c.Arm, tangent * (friction - frictionSum[k]));
                frictionSum[k] = friction;
            }

        bool supported = contacts.Any(c => up.Cross(c.Arm) <= 0) && contacts.Any(c => up.Cross(c.Arm) >= 0);
        // At static compression the split kick leaves half a gravity step in the post-contact velocity.
        Vec residual = b.V - Earth.Surface(b.R);
        if (contacts.Any(c => c.Piece.D.Stroke > 0)) residual += b.A * (Step * .5);
        bool slow = residual.Length < .08 && Math.Abs(b.Spin - Earth.Rotation) < .03;
        b.Rest = supported && slow ? b.Rest + Step : 0;
        if (b.Rest < .24) return;
        b.Grounded = true;
        b.V = Earth.Surface(b.R); b.Spin = Earth.Rotation;
        Emit(EventKind.Landing, b);
    }
    void Friction(Craft b, Touch c, double normalImpulse)
    {
        var tangent = c.Normal.Tangent;
        double limit = .72 * normalImpulse;
        double j = -Relative(b, c.Arm).Dot(tangent) / InverseMass(b, c.Arm, tangent);
        Impulse(b, c.Arm, tangent * Math.Clamp(j, -limit, limit));
    }
}
