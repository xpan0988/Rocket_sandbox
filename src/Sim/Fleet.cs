namespace Sim;

public enum Precision { Foreground, Ballistic, Rails }
public sealed partial class Simulation
{
    int nextFragment = -1;
    void Jettison(Craft b, int id)
    {
        var shell = b.Parts.Find(p => p.D.Kind == PartKind.Fairing && p.Half == 0 && (id == 0 || p.N.Id == id));
        if (shell == null || b.Parts.Count == 1) { Emit(EventKind.Rejected, b, id); return; }
        var d = shell.D;
        var normal = new Vec(0, 1).Rotate(shell.N.Angle);
        var half = d with
        {
            Width = d.Width / 2,
            Dry = d.Dry / 2,
            Area = d.Area / 2,
            Geometry = d.Geometry with { Top = d.Geometry.Top / 2, Bottom = d.Geometry.Bottom / 2 }
        };
        b.Parts.Remove(shell);
        foreach (int side in new[] { -1, 1 })
        {
            var n = shell.N with
            {
                Mount = new Mount(nextFragment--, d.Id),
                Part = half,
                Position = shell.N.Position + normal * (side * d.Width / 4)
            };
            b.Parts.Add(new Piece(n) { Half = side, Temperature = shell.Temperature });
        }
        foreach (var child in Rebuild(b, []).Skip(1))
        {
            var piece = child.Parts[0];
            child.V += normal.Rotate(b.Angle) * (piece.Half * d.Impulse / child.Mass);
        }
        Emit(EventKind.FairingReleased, b, shell.N.Id);
    }

    partial void Detach(Craft b, int[] stage)
    {
        var joints = b.Parts.Where(p => p.D.Kind == PartKind.Separator && stage.Contains(p.N.Id) && b.Parts.Any(q => q.N.Id == p.N.Parent)).ToArray();
        if (joints.Length == 0) return;
        var groups = Rebuild(b, joints.Select(p => p.N.Id).ToHashSet());
        foreach (var joint in joints)
        {
            var lower = groups.Single(g => g.Parts.Contains(joint));
            var upper = groups.Single(g => g.Parts.Any(p => p.N.Id == joint.N.Parent));
            var plug = joint.D.Ports[joint.N.Mount.Plug];
            var kick = new Vec(-joint.D.Impulse, 0).Rotate(b.Angle + joint.N.Angle + plug.Angle);
            Vec interfacePoint = lower.R + lower.Arm(joint) + plug.Point.Rotate(lower.Angle + joint.N.Angle);
            Impulse(lower, interfacePoint - lower.R, kick);
            Impulse(upper, interfacePoint - upper.R, kick * (-1));
            foreach (var p in lower.Parts) p.Thrust = p.Gimbal = 0;
        }
    }
    partial void Select(int id)
    {
        var next = fleet.Find(b => b.Id == id);
        if (next == null) { events.Add(new(Time, EventKind.Rejected, id)); return; }
        if (next.Id == Focus) return;
        if (Active is { } old)
        {
            old.Throttle = old.Pitch = 0; old.Sas = false;
        }
        Focus = id; Warp = 1;
        Emit(EventKind.Focus, next);
    }
    bool SafeOrbit(Craft b) => !b.Grounded && !b.Powered &&
        Orbit.Measure(Earth, b.R, b.V) is { Period: not null } o &&
        o.Periapsis > Math.Max(Earth.AtmosphereHeight, Earth.Terrain + b.Extent);
    public bool CanWarp => Active is { } b && SafeOrbit(b);
    bool Rails(Craft b)
    {
        if (b.Id == Focus) return Warp > 4 && SafeOrbit(b);
        if (b.Grounded || b.Powered || b.R.Length - Earth.Radius <= Earth.AtmosphereHeight) return false;
        var orbit = Orbit.Measure(Earth, b.R, b.V);
        // A returning ellipse may coast until the atmosphere. Radial paths have no ellipse basis.
        return orbit.Period.HasValue && orbit.Eccentricity < 1 && orbit.PeriapsisPosition.Length > 0;
    }
    public Initial? Locate(int id) => fleet.Find(b => b.Id == id) is { } b ? new(b.R, b.V, b.Angle, b.Spin) : null;
    public Precision Mode(int id)
    {
        var b = fleet.Single(b => b.Id == id);
        return Rails(b) ? Precision.Rails : b.Id == Focus ? Precision.Foreground : Precision.Ballistic;
    }

    void AdvanceFleet()
    {
        if (Warp > 4 && (!CanWarp || Active!.Pitch != 0))
        {
            Warp = 1;
            events.Add(new(Time, EventKind.Rejected, Focus));
        }
        // A ballistic fragment must still see every contact tick during player warp.
        int stride = Warp > 4 && fleet.All(SafeOrbit) ? Warp : 1;
        for (int i = 0; i < Warp; i += stride)
        {
            double dt = Step * stride;
            Time += dt;
            for (int j = fleet.Count - 1; j >= 0; j--)
            {
                var b = fleet[j];
                bool grounded = b.Grounded;
                if (Rails(b))
                {
                    var orbit = Orbit.Measure(Earth, b.R, b.V);
                    (b.R, b.V) = orbit.Coast(b.R, b.V, dt);
                    b.A = Earth.Gravity(b.R);
                    b.Angle = Math.IEEERemainder(b.Angle + b.Spin * dt, Math.Tau);
                    foreach (var p in b.Parts) p.Heating = p.Thrust = p.Gimbal = 0;
                }
                else
                {
                    UpdateCanopies(b, dt);
                    b.Integrate(Earth, Time - dt, dt, b.Id != Focus);
                }
                if (grounded && !b.Grounded) Emit(EventKind.Liftoff, b);
                Observe(b);
                if (Thermal(b, dt)) continue;
                if (!b.Grounded) Contact(b);
            }
        }
    }
}
