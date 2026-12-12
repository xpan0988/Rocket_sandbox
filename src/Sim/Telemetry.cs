namespace Sim;

public enum Canopy { Packed, Reefed, Open, Failed }
public sealed record EngineState(int Id, double Throttle, double Thrust, bool Ignited, double Gimbal);
public sealed record PartState(int Id, string Type, Vec Position, double Angle, double Fuel, bool Exists)
{
    public double Temperature { get; init; }
    public double Exposure { get; init; }
    public double Heating { get; init; }
    public Canopy Canopy { get; init; }
    public double Compression { get; init; }
    public int FairingHalf { get; init; }
    public IReadOnlyDictionary<Resource, double> Resources { get; init; } = new Dictionary<Resource, double> { { Resource.Liquid, Fuel } };
    [Obsolete("Use Resources")]
    public double Fuel { get => Resources.GetValueOrDefault(Resource.Liquid) + Resources.GetValueOrDefault(Resource.Solid); init => Resources = new Dictionary<Resource, double> { { Resource.Liquid, value } }; }
    public bool HasFuel => Resources.GetValueOrDefault(Resource.Liquid) > 0 || Resources.GetValueOrDefault(Resource.Solid) > 0;
    public bool Destroyed => !Exists;
}
public sealed record VesselState(int Id, Precision Precision, Vec Position, Vec Velocity, Vec Acceleration,
    double Angle, double AngularVelocity, double Mass, Vec Center, double Inertia, bool Landed,
    double Height, double Vertical, double Horizontal, Air Air, double DynamicPressure, double Mach, double Heating,
    Orbit Orbit, double Throttle, double Pitch, bool Sas, int NextStage, IReadOnlyList<PartState> Parts, IReadOnlyList<EngineState> Engines)
{
    public bool Splashed { get; init; }
    public SurfaceSample Surface { get; init; }
}
public sealed record WorldState(double Time, int Warp, int Focus, Vec Sun, Planet Earth, bool CanWarp,
    IReadOnlyList<VesselState> Vessels, IReadOnlyList<PartState> Destroyed);
public sealed record Frame(WorldState State, double Interpolation, IReadOnlyList<Signal> Events);

public sealed partial class Simulation
{
    double accumulator;
    public Frame Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > 60) throw new ArgumentOutOfRangeException(nameof(seconds));
        List<Signal> result = [];
        accumulator += seconds;
        int ticks = (int)Math.Floor((accumulator + 1e-12) / Step);
        accumulator -= ticks * Step;
        for (int i = 0; i < ticks; i++) result.AddRange(Tick());
        return new(State, Math.Max(0, accumulator / Step), result.AsReadOnly());
    }
    public WorldState State => new(Time, Warp, Focus, new(1, 0), Earth, CanWarp,
        Array.AsReadOnly(fleet.Select(SnapshotOf).ToArray()), Array.AsReadOnly(destroyed.ToArray()));
    PartState PartOf(Craft b, Piece p, bool exists = true)
    {
        var amounts = new Dictionary<Resource, double>(p.D.Resources);
        if (p.D.Amount > 0) amounts[p.D.Propellant] = p.Fuel;
        return new(p.N.Id, p.D.Id, b.R + b.Arm(p), b.Angle + p.N.Angle, p.Fuel, exists)
        {
            Canopy = p.Canopy,
            Compression = p.Compression,
            Temperature = p.Temperature,
            Exposure = p.Exposure,
            Heating = p.Heating,
            FairingHalf = p.Half,
            Resources = new System.Collections.ObjectModel.ReadOnlyDictionary<Resource, double>(amounts)
        };
    }
    VesselState SnapshotOf(Craft b)
    {
        var air = Earth.Atmosphere(b.R, Time);
        Vec v = b.V - Earth.Surface(b.R), up = b.R / b.R.Length;
        double speed = (v - air.Wind).Length, q = .5 * air.Density * speed * speed;
        return new(b.Id, Mode(b.Id), b.R, b.V, b.A, b.Angle, b.Spin, b.Mass, b.Center, b.Inertia, b.Grounded,
            Clearance(b.R, Time), v.Dot(up), v.Dot(up.Tangent), air, q, air.Density > 0 ? speed / Earth.Sound : 0, q * speed,
            Orbit.Measure(Earth, b.R, b.V), b.Throttle, b.Pitch, b.Sas, b.Stage,
            Array.AsReadOnly(b.Parts.Select(p => PartOf(b, p)).ToArray()),
            Array.AsReadOnly(b.Parts.Where(p => p.D.IsMotor).Select(p =>
                new EngineState(p.N.Id, p.Thrust > 0 ? p.Setting(b.Throttle) : 0, p.Thrust, p.Thrust > 0, p.Gimbal)).ToArray()))
        {
            Splashed = b.Splashed,
            Surface = SurfaceAt(Math.Atan2(b.R.Y, b.R.X) - Earth.Rotation * Time)
        };
    }
    partial void Observe(Craft b)
    {
        var air = Earth.Atmosphere(b.R, Time);
        double speed = (b.V - Earth.Surface(b.R) - air.Wind).Length;
        double q = .5 * air.Density * speed * speed, mach = speed / Earth.Sound;
        if (b.InAir && air.Density > 0 && (mach >= 1) != (b.LastMach >= 1))
            Emit(mach >= 1 ? EventKind.Supersonic : EventKind.Subsonic, b);
        b.LastMach = mach;
        if (b.InAir != (air.Density > 0))
        {
            b.InAir = air.Density > 0;
            Emit(b.InAir ? EventKind.EnterAir : EventKind.ExitAir, b);
        }
        if (b.Peak >= 0 && q > b.Peak) b.Peak = q;
        else if (b.Peak > 0 && q < b.Peak * .999)
        {
            Emit(EventKind.MaxQ, b, 0, b.Peak);
            b.Peak = -b.Peak;
        }
        if (q == 0) b.Peak = 0;
        foreach (var p in b.Parts)
        {
            if (!p.D.IsMotor) continue;
            bool lit = p.Thrust > 0;
            if (lit && !p.Lit) Emit(EventKind.Ignition, b, p.N.Id);
            if (lit && (p.Solid ? p.Fuel <= 0 : !b.Parts.Any(t => !t.Solid && t.N.Circuit == p.N.Circuit && t.Fuel > 0)))
            {
                Emit(EventKind.FuelDepleted, b, p.N.Id);
                Emit(EventKind.Shutdown, b, p.N.Id);
                p.Gimbal = p.Thrust = 0;
                lit = false;
            }
            else if (!lit && p.Lit) Emit(EventKind.Shutdown, b, p.N.Id);
            p.Lit = lit;
        }
    }
}
