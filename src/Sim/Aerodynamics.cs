namespace Sim;

internal sealed partial class Craft
{
    readonly record struct Span(double Low, double High);
    readonly record struct Face(Piece Piece, double Depth, Span Shadow);
    Face[] faces = [];
    Span[] covered = [];

    // Project each tapered envelope onto the wind-normal axis. Insert upstream
    // intervals into a sorted, disjoint union so overlapping wakes count once.
    internal void Expose(Vec wind)
    {
        if (faces.Length < Parts.Count) { faces = new Face[Parts.Count]; covered = new Span[Parts.Count]; }
        Vec forward = wind.Length > 1e-8 ? (wind / wind.Length).Rotate(-Angle) : new(1, 0);
        for (int i = 0; i < Parts.Count; i++)
        {
            var p = Parts[i];
            var axis = new Vec(1, 0).Rotate(p.N.Angle);
            var shape = p.D.Geometry;
            double center = forward.Cross(p.N.Position);
            double offset = forward.Cross(axis) * shape.Length * .5;
            double factor = Math.Abs(forward.Dot(axis)) * .5;
            double top = shape.Top * factor, bottom = Math.Max(shape.Bottom, shape.Exit) * factor;
            double low = Math.Min(center + offset - top, center - offset - bottom);
            double high = Math.Max(center + offset + top, center - offset + bottom);
            faces[i] = new(p, forward.Dot(p.N.Position), new(low, high));
        }
        faces.AsSpan(0, Parts.Count).Sort((a, b) =>
        {
            int order = b.Depth.CompareTo(a.Depth);
            return order != 0 ? order : a.Piece.N.Id.CompareTo(b.Piece.N.Id);
        });
        int count = 0;
        for (int i = 0; i < Parts.Count; i++)
        {
            var face = faces[i];
            var (lo, hi) = face.Shadow;
            double open = hi - lo, left = lo, right = hi;
            int start = 0;
            while (start < count && covered[start].High < lo) start++;
            int end = start;
            while (end < count && covered[end].Low <= hi)
            {
                var range = covered[end++];
                open -= Math.Min(hi, range.High) - Math.Max(lo, range.Low);
                left = Math.Min(left, range.Low);
                right = Math.Max(right, range.High);
            }
            Array.Copy(covered, end, covered, start + 1, count - end);
            covered[start] = new(left, right);
            count += 1 - (end - start);
            face.Piece.Exposure = hi > lo ? Math.Clamp(open / (hi - lo), 0, 1) : 0;
        }
    }
}

public sealed partial class Simulation
{
    void UpdateCanopies(Craft b, double dt)
    {
        foreach (var p in b.Parts)
        {
            if (!p.Enabled || p.D.Kind != PartKind.Chute || p.Canopy == Canopy.Failed) continue;
            var air = Earth.Atmosphere(b.R, Time);
            if (air.Density <= 0) continue;
            var velocity = b.V - Earth.Surface(b.R) - air.Wind;
            double q = .5 * air.Density * velocity.Dot(velocity);
            if (q > p.D.OpenLimit)
            {
                p.Canopy = Canopy.Failed;
                Emit(EventKind.ChuteFailed, b, p.N.Id, q);
            }
            else if (p.Canopy == Canopy.Packed)
            {
                p.Canopy = Canopy.Reefed;
                Emit(EventKind.Reefed, b, p.N.Id);
            }
            else if (p.Canopy == Canopy.Reefed && (p.OpenTime += dt) >= p.D.Inflation)
            {
                p.Canopy = Canopy.Open;
                Emit(EventKind.Opened, b, p.N.Id);
            }
        }
    }

    void Destroy(Craft b, List<Piece> lost)
    {
        foreach (var p in lost)
        {
            destroyed.Add(PartOf(b, p, false));
            b.Parts.Remove(p);
            Emit(EventKind.Destroyed, b, p.N.Id);
        }
        Rebuild(b, []);
    }

    bool Thermal(Craft b, double dt)
    {
        List<Piece>? lost = null;
        foreach (var p in b.Parts)
        {
            p.Temperature = 288 + (p.Temperature - 288) * Math.Exp(-dt * .01) + p.Heating * p.D.HeatFactor * dt / 4000000;
            if (p.Temperature <= p.D.MaxTemperature) continue;
            Emit(EventKind.Overheated, b, p.N.Id, p.Temperature);
            (lost ??= []).Add(p);
        }
        if (lost == null) return false;
        Destroy(b, lost);
        return true;
    }
}
