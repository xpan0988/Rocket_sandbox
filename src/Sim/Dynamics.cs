namespace Sim;

internal sealed class Piece(Node n)
{
    internal readonly Node N = n;
    internal Definition D => N.Part;
    internal double Fuel = n.Part.Amount, Thrust, Gimbal;
    internal bool Enabled, Lit;
    internal double Exposure = 1, Temperature = 288, Heating;
    internal Canopy Canopy;
    internal double OpenTime;
    internal double ChuteArea => D.CanopyArea * (Canopy == Canopy.Open ? 1 : Canopy == Canopy.Reefed ? .25 : 0);
    internal double Compression;
    internal int Half;
    internal bool Solid => D.Kind == PartKind.Solid;
    internal double Setting(double throttle) => Enabled ? (Solid ? 1 : throttle) : 0;
    internal double Mass => D.Dry + Fuel;
    internal Piece Copy() => (Piece)MemberwiseClone();
}

internal sealed partial class Craft(int id, List<Piece> parts)
{
    internal int Id = id;
    internal List<Piece> Parts = parts;
    internal Vec R, V, A, Center;
    internal double Mass, Inertia, Angle, Spin, Throttle, Pitch, Hold;
    internal bool Sas, Grounded, Splashed;
    internal double Rest;
    internal int Stage;
    internal double Peak = 0, LastMach = 0;
    internal bool InAir;
    internal readonly Dictionary<int, double> Supply = [], Demand = [];
    internal void Measure()
    {
        Mass = 0; Center = default; Inertia = 0;
        foreach (var p in Parts)
        {
            var r = p.N.Position;
            Mass += p.Mass; Center += r * p.Mass;
            Inertia += p.Mass * (r.Dot(r) + (p.D.Height * p.D.Height + p.D.Width * p.D.Width) / 12);
        }
        Center /= Mass;
        Inertia -= Mass * Center.Dot(Center);
    }
    internal Vec Arm(Piece p) => (p.N.Position - Center).Rotate(Angle);
    internal double Extent => Parts.Max(p => (p.N.Position - Center).Length + p.D.Height + p.D.Width);
    internal bool Powered => Parts.Any(p => p.Setting(Throttle) > 0 && (p.Solid ? p.Fuel > 0 : Parts.Any(t => !t.Solid && t.N.Circuit == p.N.Circuit && t.Fuel > 0)));

    // Tanks in a circuit drain proportionally. Competing engines share the last partial tick.
    internal void Burn(double dt, double pressure)
    {
        Supply.Clear(); Demand.Clear();
        foreach (var p in Parts)
        {
            if (p.Solid) continue;
            int c = p.N.Circuit;
            if (p.Fuel > 0) Supply[c] = Supply.GetValueOrDefault(c) + p.Fuel;
            if (p.Enabled && p.D.IsMotor) Demand[c] = Demand.GetValueOrDefault(c) + p.D.Flow * dt * Throttle;
        }
        foreach (var p in Parts)
        {
            int c = p.N.Circuit;
            double available = p.Solid ? p.Fuel : Supply.GetValueOrDefault(c), wanted = p.Solid ? p.Setting(Throttle) * dt * p.D.Flow : Demand.GetValueOrDefault(c);
            if (p.Fuel > 0)
            {
                p.Fuel *= Math.Max(0, 1 - wanted / available);
                if (p.Fuel <= p.D.Amount * 1e-12) p.Fuel = 0;
            }
            double fraction = p.D.IsMotor && wanted > 0 ? p.Setting(Throttle) * Math.Min(1, available / wanted) : 0;
            p.Thrust = fraction * (p.D.Vacuum + (p.D.Sea - p.D.Vacuum) * pressure);
        }
    }

    internal void Integrate(Planet earth, double time, double dt, bool background = false)
    {
        var air = earth.Atmosphere(R, time);
        Burn(dt, earth.Pressure > 0 ? air.Pressure / earth.Pressure : 0);
        Measure();
        double wheel = 0, authority = 0;
        foreach (var p in Parts)
        {
            wheel += p.D.Wheel;
            var axis = new Vec(1, 0).Rotate(p.N.Angle);
            authority += Math.Abs((p.N.Position - Center).Dot(axis)) * p.Thrust * Math.Sin(p.D.Gimbal);
        }
        double input = Pitch;
        if (Sas && Pitch == 0 && authority + wheel > 0)
        {
            double error = Math.IEEERemainder(Hold - Angle, Math.Tau);
            input = Math.Clamp(Inertia * (9 * error - 6 * Spin) / (authority + wheel), -1, 1);
        }
        bool ballistic = background && !Powered;
        double torque = input * wheel;
        if (air.Density > 0) Expose(V - earth.Surface(R) - air.Wind);
        Vec force = default;
        foreach (var p in Parts)
        {
            var arm = Arm(p);
            var axis = new Vec(1, 0).Rotate(Angle + p.N.Angle);
            p.Gimbal = p.Thrust > 0 ? input * p.D.Gimbal * Math.Sign(arm.Dot(axis)) : 0;
            var f = axis.Rotate(p.Gimbal) * p.Thrust;
            p.Heating = 0;
            if (air.Density > 0)
            {
                Vec velocity = V - earth.Surface(R) - air.Wind;
                if (!ballistic) velocity += arm.Tangent * (Spin - earth.Rotation);
                double speed = velocity.Length;
                double mach = speed / earth.Sound;
                p.Heating = .5 * air.Density * speed * speed * speed * p.Exposure;
                double drag = p.Exposure * p.D.Area * p.D.Cd * (1 + .65 * Math.Exp(-32 * (mach - 1.05) * (mach - 1.05)));
                f -= velocity * (.5 * air.Density * speed * (drag + p.ChuteArea));
                if (!ballistic && p.D.Lift > 0)
                    f -= axis.Tangent * (.5 * air.Density * speed * p.D.Lift * velocity.Dot(axis.Tangent));
            }
            force += f;
            torque += arm.Cross(f);
        }
        Vec gravity = earth.Gravity(R);
        A = gravity + force / Mass;
        if (Grounded && A.Dot(R) <= -earth.Rotation * earth.Rotation * R.Dot(R))
        {
            R = R.Rotate(earth.Rotation * dt); V = earth.Surface(R);
            Angle += earth.Rotation * dt; Spin = earth.Rotation; Hold = Angle;
            A = R * (-earth.Rotation * earth.Rotation);
            return;
        }
        if (Grounded) { Rest = 0; Splashed = false; foreach (var p in Parts) p.Compression = 0; }
        Grounded = false;
        // Kick-drift-kick for gravity. Evaluate nonconservative loads once per tick.
        R += V * dt + A * (.5 * dt * dt);
        V += (A + (earth.Gravity(R) - gravity) * .5) * dt;
        double delta = ballistic ? 0 : torque / Inertia * dt;
        Angle = Math.IEEERemainder(Angle + (Spin + .5 * delta) * dt, Math.Tau);
        Spin += delta;
        if (Pitch != 0) Hold = Angle;
    }
}
