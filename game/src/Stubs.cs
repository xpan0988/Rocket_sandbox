using Godot;
using Sim;

namespace RocketSandbox;

// Temporary stand-ins so the flight loop builds before the presentation layers land.
// Each later commit replaces one of these with the real class.

//#SOUND
public partial class SoundBank : Node
{
    public enum Kind { Ignite, Stage, Explode }
    public void Play(Kind kind, double volume) { }
    public void UpdateEngine(Flight f, double delta) { }
}
//#END
