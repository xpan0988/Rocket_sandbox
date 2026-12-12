using Godot;
using Sim;

namespace RocketSandbox;

// Temporary stand-ins so the flight loop builds before the presentation layers land.
// Each later commit replaces one of these with the real class.

//#HUD
public partial class Hud : CanvasLayer
{
    public Hud(Flight f) { }
    public bool TextFocus => false;
    public void ToggleHelp() { }
    public void ToggleDebug() { }
    public void ShowOutcome(string title, string text) => GD.Print(title + " " + text);
    public void ClearToasts() { }
    public void Toast(string text, Color color, double seconds = 2.5) => GD.Print(text);
    public void Refresh(double delta) { }
}
//#END

//#CRAFT
public partial class PlumeLayer : Node2D { }
public partial class GlowLayer : Node2D
{
    public static double PlasmaIntensity(VesselState s) => 0;
}
public partial class CraftLayer : Node2D
{
    public readonly PlumeLayer Plumes = new();
    public readonly GlowLayer Glow = new();
    public CraftLayer(Flight f) { }
}
//#END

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
