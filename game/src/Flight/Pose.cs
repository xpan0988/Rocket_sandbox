using System.Collections.Generic;
using Sim;

namespace RocketSandbox;

public readonly record struct PartPose(PartState Part, Definition Def, Vec Pos, double Angle)
{
    public Vec Axis => new(System.Math.Cos(Angle), System.Math.Sin(Angle));
}

/// <summary>A vessel interpolated between the two most recent physics states for this render frame.</summary>
public sealed class Pose
{
    public required int Id;
    public required VesselState S;
    public required Vec Pos;
    public required Vec Vel;
    public required double Angle;
    public readonly List<PartPose> Parts = new();
    public readonly Dictionary<int, PartPose> ById = new();
    public double Length;   // longest extent in metres
}
