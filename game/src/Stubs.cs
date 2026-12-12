using Godot;
using Sim;

namespace RocketSandbox;

// Temporary stand-ins so the flight loop builds before the presentation layers land.
// Each later commit replaces one of these with the real class.

//#WORLD
public partial class CloudFront : Node2D { }
public partial class WorldLayer : Node2D
{
    public readonly CloudFront Front = new();
    public WorldLayer(Flight f) { }
}
//#END

//#MAP
public partial class MapLayer : Node2D
{
    public MapLayer(Flight f) { }
}
//#END

//#FX
public sealed partial class Fx
{
    public Fx(Flight f) { }
    public void AddBackTo(Node parent) { }
    public void AddFrontTo(Node parent) { }
    public void Step(double simDt, double realDt) { }
    public void Ignition(Pose pose, PartPose engine) { }
    public void Explode(PartState part, Vec vel) { }
    public int Live => 0;
}
//#END

//#SOUND
public partial class SoundBank : Node
{
    public enum Kind { Ignite, Stage, Explode }
    public void Play(Kind kind, double volume) { }
    public void UpdateEngine(Flight f, double delta) { }
}
//#END
