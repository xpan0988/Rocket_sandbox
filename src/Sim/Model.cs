using System.Text.Json;

namespace Sim;

public readonly record struct Vec(double X, double Y)
{
    public double Cross(Vec b) => X*b.Y-Y*b.X;
    public Vec Rotate(double angle) => this*Math.Cos(angle)+Tangent*Math.Sin(angle);
    [System.Text.Json.Serialization.JsonIgnore]
    public double Length => Math.Sqrt(Dot(this));
    public double Dot(Vec b) => X * b.X + Y * b.Y;
    [System.Text.Json.Serialization.JsonIgnore]
    public Vec Tangent => new(-Y, X);
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec a, double k) => new(a.X * k, a.Y * k);
    public static Vec operator /(Vec a, double k) => a * (1 / k);
    public override string ToString() => $"({X}, {Y})";
}

public readonly record struct Air(double Density, double Pressure, double Temperature, Vec Wind);

public sealed record Planet(double Radius, double SurfaceGravity, double AtmosphereHeight,
    double ScaleHeight, double Density, double Pressure, double Temperature,double Rotation=0,int Seed=7,double Terrain=0,double Sound=340)
{
    public double Mu => SurfaceGravity * Radius * Radius;

    public Vec Surface(Vec r)=>r.Tangent*Rotation;
    public Vec Gravity(Vec r)=>r*(-Mu/(r.Dot(r)*r.Length));
    public Air Atmosphere(Vec position, double time)
    {
        double height = Math.Max(0, position.Length - Radius);
        double factor = height >= AtmosphereHeight ? 0 : Math.Exp(-height / ScaleHeight);
        return new(Density * factor, Pressure * factor, Temperature, default);
    }
}

public sealed record Vehicle(double DryMass, double Fuel, double Thrust, double BurnRate, double DragArea);

public sealed record Scenario(Planet Earth, Vehicle Vehicle, double MaxStep)
{
    public static Scenario Parse(string json)
    {
        var scenario = JsonSerializer.Deserialize<Scenario>(json,
            new JsonSerializerOptions {  })
            ?? throw new JsonException("Missing scenario");
        scenario.Validate();
        return scenario;
    }

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(Earth);
        ArgumentNullException.ThrowIfNull(Vehicle);
        double[] positive = [Earth.Radius, Earth.SurfaceGravity, Earth.Mu, Earth.ScaleHeight,
            Earth.Temperature, Vehicle.DryMass, Vehicle.BurnRate, MaxStep];
        double[] nonnegative = [Earth.AtmosphereHeight, Earth.Density, Earth.Pressure,
            Vehicle.Fuel, Vehicle.Thrust, Vehicle.DragArea];
        if (positive.Any(x => !double.IsFinite(x) || x <= 0) ||
            nonnegative.Any(x => !double.IsFinite(x) || x < 0))
            throw new ArgumentException("Invalid scenario parameters");
    }
}
