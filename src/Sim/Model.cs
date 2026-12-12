using System.Text.Json.Serialization;

namespace Sim;

[JsonConverter(typeof(JsonStringEnumConverter<PartKind>))]
public enum PartKind { Pod, Tank, Engine, Separator, Fins, Nose, Probe, Fairing, Mount, Solid, Adapter, Interstage, SideNose, Chute, Leg, Shield, Rcs, Dock, Solar }

public readonly record struct Vec(double X, double Y)
{
    public double Cross(Vec b) => X * b.Y - Y * b.X;
    public Vec Rotate(double angle) => this * Math.Cos(angle) + Tangent * Math.Sin(angle);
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
    double ScaleHeight, double Density, double Pressure, double Temperature, double Rotation = .00025, int Seed = 7, double Terrain = 0, double Sound = 340)
{
    public double Mu => SurfaceGravity * Radius * Radius;

    public Vec Surface(Vec r) => r.Tangent * Rotation;
    public Vec Gravity(Vec r) => r * (-Mu / (r.Dot(r) * r.Length));
    public Air Atmosphere(Vec position, double time)
    {
        double height = Math.Max(0, position.Length - Radius);
        double factor = height >= AtmosphereHeight ? 0 : Math.Exp(-height / ScaleHeight);
        return new(Density * factor, Pressure * factor, Temperature, default);
    }
}
