using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Draws every vessel part by part from PartState position and angle (no attitude correction),
/// plus the transonic condensation collar. Plumes and plasma are separate additive layers.</summary>
public partial class CraftLayer : Node2D
{
    readonly Flight f;
    public readonly PlumeLayer Plumes;
    public readonly GlowLayer Glow;

    public CraftLayer(Flight f)
    {
        this.f = f;
        Plumes = new PlumeLayer(f);
        Glow = new GlowLayer(f);
        Material = PartArt.Material(false);
        LightMask = PartArt.LightBit;
    }

    // Presentation-only memory per part: when a canopy changed state (inflation animation) and peak heat (char).
    readonly System.Collections.Generic.Dictionary<int, (Canopy State, double Since)> canopies = new();
    readonly System.Collections.Generic.Dictionary<int, double> burn = new();

    public override void _Draw()
    {
        var v = f.View;
        foreach (var pose in f.Poses.Values)
        {
            double px = pose.Length * v.Scale;
            if (px < 4) continue; // map icon instead (MapLayer)
            if (!OnScreen(v, pose.Pos, pose.Length)) continue;
            foreach (var p in pose.Parts) DrawPart(v, pose, p);
        }
    }

    /// <summary>Plume light falling on the pad: the sum of lit engines, fading with their height above it.</summary>
    public Color PadGlowAt(Flight f)
    {
        var glow = new Color(0, 0, 0);
        foreach (var pose in f.Poses.Values)
        {
            double h = pose.S.Height;
            if (h > 400) continue;
            foreach (var e in pose.S.Engines)
            {
                if (e.Thrust <= 0 || !pose.ById.TryGetValue(e.Id, out var part)) continue;
                double power = Math.Clamp(e.Thrust / Math.Max(1, Math.Max(part.Def.Sea, part.Def.Vacuum)), 0, 1.2);
                bool solid = part.Def.Kind == PartKind.Solid;
                float k = (float)(power * (solid ? 0.9 : 0.55) / (1 + h * h / 900));
                glow += (solid ? new Color(1f, 0.8f, 0.55f) : new Color(1f, 0.55f, 0.28f)) * k;
            }
        }
        return glow;
    }

    bool OnScreen(View v, Vec pos, double length)
    {
        var c = v.ToScreen(pos);
        float r = (float)(length * v.Scale) + 50;
        return c.X > -r && c.Y > -r && c.X < f.Screen.X + r && c.Y < f.Screen.Y + r;
    }

    void DrawPart(View v, Pose pose, PartPose p)
    {
        double c = Math.Cos(p.Angle), s = Math.Sin(p.Angle);
        var d = p.Def;
        var axis = new Vec(c, s);
        var tangent = new Vec(-s, c);
        // Camera-relative in double, then to float.
        var origin = v.Offset(p.Pos.X - v.Camera.X, p.Pos.Y - v.Camera.Y);
        var xf = PartArt.Frame(origin, v.Offset(c, s) - v.Center, v.Offset(-s, c) - v.Center);
        var look = PartLook.Default;
        look.Fuel = GameData.FuelFraction(d, p.Part);
        look.Half = p.Part.FairingHalf;
        look.Compression = p.Part.Compression;
        double side = (p.Pos - pose.Pos).Dot(tangent);
        look.Outer = side < -0.05 ? -1 : 1;
        if (d.Kind == PartKind.Chute)
        {
            var state = p.Part.Canopy;
            if (!canopies.TryGetValue(p.Part.Id, out var cs) || cs.State != state) canopies[p.Part.Id] = cs = (state, f.RenderTime);
            look.Canopy = state;
            look.Inflation = Math.Clamp((f.RenderTime - cs.Since) / 1.6, 0, 1);
            var air = pose.Vel - f.Earth.Surface(p.Pos);
            if (air.Length > 1)
            {
                var trail = air * (-1 / air.Length);
                look.Trail = new Vector2((float)trail.Dot(axis), (float)trail.Dot(tangent));
            }
        }
        if (d.Kind == PartKind.Shield || d.HeatFactor < 0.5)
        {
            burn.TryGetValue(p.Part.Id, out double b);
            b = Math.Max(b, Gfx.Smooth(700, 2400, p.Part.Temperature));
            burn[p.Part.Id] = b;
            look.Burn = b;
        }
        PartArt.Draw(this, d, xf, v.Scale, look);
    }
}

/// <summary>Unlit vapour effects drawn over the hull: the transonic condensation collar.</summary>
public partial class VapourLayer : Node2D
{
    readonly Flight f;
    public VapourLayer(Flight f) { this.f = f; }

    public override void _Draw()
    {
        foreach (var pose in f.Poses.Values)
            if (pose.Id == f.Curr.Focus && pose.Length * f.View.Scale >= 4) Condensation(f.View, pose);
    }

    /// <summary>Prandtl–Glauert style vapour collar near Mach 1 in dense air.</summary>
    void Condensation(View v, Pose pose)
    {
        var s = pose.S;
        double dens = f.Earth.Density > 0 ? s.Air.Density / f.Earth.Density : 0;
        double a = (1 - Math.Abs(s.Mach - 1.0) / 0.13) * Gfx.Smooth(0.08, 0.5, dens) * (0.6 + 0.4 * f.Env.W.Cover);
        if (a <= 0) return;
        var air = pose.Vel - f.Earth.Surface(pose.Pos);
        if (air.Length < 1) return;
        var back = air * (-1 / air.Length);
        var axis = Gfx.Dir(pose.Angle);
        double half = pose.Length / 2;
        // Collar centred a little behind the nose, opening backwards along the airflow.
        var apex = pose.Pos + axis * (half * 0.25);
        double radius = 0;
        foreach (var p in pose.Parts) radius = Math.Max(radius, Math.Abs((p.Pos - pose.Pos).Dot(axis.Tangent)) + p.Def.Width / 2);
        radius = Math.Max(radius, 1.2) * 1.9;
        var side = back.Tangent;
        for (int layer = 0; layer < 3; layer++)
        {
            double k = 1 + layer * 0.35;
            var pts = new Vector2[]
            {
                v.ToScreen(apex + side * (radius * 0.25 * k)),
                v.ToScreen(apex - side * (radius * 0.25 * k)),
                v.ToScreen(apex + back * (radius * 1.1 * k) - side * (radius * k)),
                v.ToScreen(apex + back * (radius * 1.5 * k)),
                v.ToScreen(apex + back * (radius * 1.1 * k) + side * (radius * k)),
            };
            Gfx.Fan(this, new[] { pts[0], pts[4], pts[3], pts[2], pts[1] }, new Color(1, 1, 1, (float)(a * 0.22 / k)));
        }
    }
}

/// <summary>Exhaust plumes (alpha-blended gradient). Length follows thrust; the plume widens as ambient pressure drops.</summary>
public partial class PlumeLayer : Node2D
{
    readonly Flight f;
    public PlumeLayer(Flight f)
    {
        this.f = f;
    }

    public override void _Draw()
    {
        var v = f.View;
        double flicker = 1 + 0.06 * Math.Sin(f.RenderTime * 47) + 0.04 * Math.Sin(f.RenderTime * 83 + 1);
        foreach (var pose in f.Poses.Values)
        {
            if (pose.Length * v.Scale < 4) continue;
            double ratio = f.Earth.Pressure > 0 ? pose.S.Air.Pressure / f.Earth.Pressure : 0;
            foreach (var e in pose.S.Engines)
            {
                if (e.Thrust <= 0 || !pose.ById.TryGetValue(e.Id, out var part)) continue;
                var d = part.Def;
                double max = Math.Max(d.Sea, d.Vacuum);
                double power = Math.Sqrt(Math.Clamp(e.Thrust / max, 0, 1.2));
                var axis = part.Axis;
                var thrustDir = axis.Rotate(e.Gimbal);
                var exhaust = thrustDir * -1;
                var side = exhaust.Tangent;
                bool vac = d.Vacuum > d.Sea * 1.25;
                double exit = d.Width / 2 * (vac ? 0.98 : 0.82);
                var origin = part.Pos - axis * (d.Height / 2);
                double spread = 1 + 2.8 * Math.Pow(1 - ratio, 1.6);           // under-expanded in thin air
                double length = d.Width * (2.2 + 5.5 * power) * (1 + 0.7 * (1 - ratio)) * flicker;
                Vector2 P(double along, double across) => v.ToScreen(origin + exhaust * along + side * across);
                float thin = (float)(1 - ratio);
                float alpha = (float)Math.Clamp(power, 0.2, 1);
                // Outer flame: orange at the nozzle fading to transparent red; bluer and wider in vacuum.
                var hot = new Color(1f, 0.62f + 0.2f * thin, 0.22f + 0.55f * thin, 0.92f * alpha);
                var mid = new Color(1f, 0.42f + 0.25f * thin, 0.12f + 0.6f * thin, 0.55f * alpha);
                var tip = new Color(0.95f, 0.25f + 0.3f * thin, 0.1f + 0.6f * thin, 0f);
                var outer = new[] { P(0, 0), P(0, -exit), P(length * 0.45, -exit * spread * 1.35), P(length, -exit * spread * 0.5), P(length * 1.08, 0), P(length, exit * spread * 0.5), P(length * 0.45, exit * spread * 1.35), P(0, exit) };
                Gfx.Fan(this, outer, new[] { hot, hot, mid, tip, tip, tip, mid, hot });
                // Core: white-yellow, short.
                var core = new Color(1f, 0.97f, 0.85f, 0.95f * alpha);
                var coreEnd = new Color(1f, 0.85f, 0.5f, 0f);
                var corePts = new[] { P(0, 0), P(0, -exit * 0.85), P(length * 0.22, -exit * 0.55 * spread), P(length * 0.45, 0), P(length * 0.22, exit * 0.55 * spread), P(0, exit * 0.85) };
                Gfx.Fan(this, corePts, new[] { core, core, new Color(core, 0.6f * alpha), coreEnd, new Color(core, 0.6f * alpha), core });
                // Shock diamonds in dense air
                if (ratio > 0.35 && power > 0.3)
                    for (int i = 1; i <= 4; i++)
                    {
                        double at = length * (0.12 + 0.13 * i);
                        double r = exit * (0.45 - 0.06 * i);
                        Gfx.Fan(this, new[] { P(at - r * 1.4, 0), P(at, r), P(at + r * 1.4, 0), P(at, -r) }, new Color(1, 0.95f, 0.8f, (float)(0.55 * ratio)));
                    }
                // Nozzle glow
                Gfx.Fan(this, Gfx.Circle(P(0, 0), (float)(exit * 1.6 * v.Scale), 16), new Color(1, 0.6f, 0.3f, 0.25f * (float)power));
            }
        }
    }
}

/// <summary>Additive re-entry plasma, driven by VesselState.Heating and Mach.</summary>
public partial class GlowLayer : Node2D
{
    readonly Flight f;
    public GlowLayer(Flight f)
    {
        this.f = f;
        Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
    }

    public static double PlasmaIntensity(VesselState s) => Gfx.Smooth(5e6, 8e7, s.Heating) * Gfx.Smooth(4.0, 6.0, s.Mach);

    public override void _Draw()
    {
        var v = f.View;
        foreach (var pose in f.Poses.Values)
        {
            double I = PlasmaIntensity(pose.S);
            if (I <= 0.01 || pose.Length * v.Scale < 3) continue;
            var air = pose.Vel - f.Earth.Surface(pose.Pos);
            if (air.Length < 1) continue;
            var front = air * (1 / air.Length);
            var side = front.Tangent;
            // Extent of the vessel along the airflow and across it.
            double ahead = double.MinValue, behind = double.MaxValue, half = 0.5;
            foreach (var p in pose.Parts)
            {
                var d = p.Pos - pose.Pos;
                double r = Math.Max(p.Def.Width, p.Def.Height) / 2;
                double along = d.X * front.X + d.Y * front.Y, across = Math.Abs(d.X * side.X + d.Y * side.Y);
                ahead = Math.Max(ahead, along + r * 0.6);
                behind = Math.Min(behind, along - r * 0.6);
                half = Math.Max(half, across + Math.Min(p.Def.Width, p.Def.Height) / 2);
            }
            double length = Math.Max(ahead - behind, half * 2);
            double flick = 1 + 0.06 * Math.Sin(f.RenderTime * 47 + pose.Id) + 0.04 * Math.Sin(f.RenderTime * 83 + 2 * pose.Id);
            const int N = 25;
            // Bow-shock sheath: a parabola wrapped around the leading end, trailing back past the tail and fading out.
            for (int layer = 0; layer < 2; layer++)
            {
                double gap = (layer == 0 ? 0.35 : 0.9) * half * flick, width = (layer == 0 ? 0.6 : 1.8) * half * flick;
                double tail = length * (layer == 0 ? 0.9 : 1.6) * (0.7 + 0.3 * I);
                var hot = layer == 0 ? new Color(1f, 0.82f, 0.55f, (float)(0.8 * I)) : new Color(1f, 0.42f, 0.15f, (float)(0.6 * I));
                var inner = new Vector2[N]; var outer = new Vector2[N];
                var ci = new Color[N]; var co = new Color[N];
                for (int i = 0; i < N; i++)
                {
                    double t = -1 + 2.0 * i / (N - 1);
                    double back = tail * t * t, spread = (half + gap) * t * (1 + 0.6 * Math.Abs(t));
                    var at = pose.Pos + front * (ahead + gap - back) + side * spread;
                    var normal = front * (1 - Math.Abs(t)) * 1.0 + side * (Math.Sign(t) * Math.Abs(t) * 1.4);
                    double nl = Math.Max(1e-6, normal.Length);
                    inner[i] = v.ToScreen(at);
                    outer[i] = v.ToScreen(at + normal * (width / nl));
                    float fade = (float)Math.Pow(1 - Math.Abs(t), 1.3);
                    ci[i] = hot with { A = hot.A * fade };
                    co[i] = hot with { A = 0 };
                }
                Gfx.Strip(this, outer, inner, co, ci);
                // Inner fill between the sheath and the hull, softer.
                var fill = new Color[N];
                var hull = new Vector2[N];
                for (int i = 0; i < N; i++)
                {
                    double t = -1 + 2.0 * i / (N - 1);
                    hull[i] = v.ToScreen(pose.Pos + front * (ahead - tail * 0.5 * t * t) + side * (half * t));
                    fill[i] = ci[i] with { A = ci[i].A * 0.5f };
                }
                if (layer == 0) Gfx.Strip(this, inner, hull, ci, fill);
            }
        }
    }
}
