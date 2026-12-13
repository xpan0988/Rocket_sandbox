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

/// <summary>The transonic condensation collar (shaders/vapour.gdshader), drawn over the hull: a shell of fog that
/// starts at the vehicle's widest station and opens aft along the airflow, strongest just below Mach 1.</summary>
public partial class VapourLayer : Node2D
{
    readonly Flight f;
    public VapourLayer(Flight f)
    {
        this.f = f;
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/vapour.gdshader") };
        mat.SetShaderParameter("noise", ProcTex.Noise);
        Material = mat;
    }

    public override void _Process(double delta) => QueueRedraw();

    public override void _Draw()
    {
        foreach (var pose in f.Poses.Values)
            if (pose.Id == f.Curr.Focus && pose.Length * f.View.Scale >= 4) Condensation(f.View, pose);
    }

    /// <summary>0..1: needs dense, humid air and a narrow window around high subsonic Mach.</summary>
    public static double Strength(Flight f, VesselState s)
    {
        double dens = f.Earth.Density > 0 ? s.Air.Density / f.Earth.Density : 0;
        double window = 1 - Math.Abs(s.Mach - 0.97) / 0.11;
        if (window <= 0) return 0;
        return Gfx.Smooth(0, 1, window) * Gfx.Smooth(0.08, 0.5, dens) * (0.6 + 0.4 * f.Env.W.Cover + 0.3 * f.Env.W.Fog);
    }

    /// <summary>Largest distance of the hull from the vehicle axis (m).</summary>
    public static double Radius(Pose pose)
    {
        var axis = Gfx.Dir(pose.Angle);
        double radius = 0;
        foreach (var p in pose.Parts) radius = Math.Max(radius, Math.Abs((p.Pos - pose.Pos).Dot(axis.Tangent)) + p.Def.Width / 2);
        return Math.Max(radius, 0.6);
    }

    void Condensation(View v, Pose pose)
    {
        var s = pose.S;
        double a = Math.Min(1, Strength(f, s));
        if (a <= 0.01) return;
        var flow = pose.Vel - f.Earth.Surface(pose.Pos);
        if (flow.Length < 1) return;
        var back = flow * (-1 / flow.Length);
        var side = back.Tangent;
        var axis = Gfx.Dir(pose.Angle);
        // Shock station: the forward end of the widest parts (within 85 % of the largest radius).
        double radius = Radius(pose), station = double.NegativeInfinity;
        foreach (var p in pose.Parts)
        {
            double lateral = Math.Abs((p.Pos - pose.Pos).Dot(axis.Tangent)) + p.Def.Width / 2;
            if (lateral < radius * 0.85) continue;
            station = Math.Max(station, (p.Pos - pose.Pos).Dot(axis) + p.Def.Height / 2);
        }
        if (double.IsNegativeInfinity(station)) station = 0;
        var origin = pose.Pos + axis * station;
        double R0 = radius * 1.05;
        const int N = 14;
        const double X0 = -0.3, X1 = 4.5;
        var outer = new Vector2[N + 1]; var inner = new Vector2[N + 1];
        var uo = new Vector2[N + 1]; var ui = new Vector2[N + 1];
        for (int i = 0; i <= N; i++)
        {
            double x = X0 + (X1 - X0) * i / N;
            double w = (1.05 + 0.85 * Math.Pow(Math.Max(x + 0.2, 0), 0.75)) * 1.15 + 0.2;
            outer[i] = v.ToScreen(origin + back * (x * R0) - side * (w * R0));
            inner[i] = v.ToScreen(origin + back * (x * R0) + side * (w * R0));
            uo[i] = new Vector2((float)x, (float)-w);
            ui[i] = new Vector2((float)x, (float)w);
        }
        float seed = (float)((pose.Id * 0.37) % 1.0);
        Gfx.StripUV(this, outer, inner, uo, ui, new Color(seed, 0, 0, (float)a));
    }
}

/// <summary>Exhaust plumes: one shader strip per firing engine (shaders/plume.gdshader), plus a point light per plume
/// that lights the hull, the pad and the smoke. Length follows thrust; the plume widens as ambient pressure drops.</summary>
public partial class PlumeLayer : Node2D
{
    public const int MaxLights = 12;
    readonly Flight f;
    readonly PointLight2D[] lights = new PointLight2D[MaxLights];
    /// <summary>This frame's plumes as smoke lights: screen px (x, y), radius px, intensity.</summary>
    public readonly System.Collections.Generic.List<Vector4> Sources = new();
    readonly System.Collections.Generic.List<(double Power, Vector2 At, float Radius, float Height, Color Color)> candidates = new();

    public PlumeLayer(Flight f)
    {
        this.f = f;
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/plume.gdshader") };
        mat.SetShaderParameter("noise", ProcTex.Noise);
        Material = mat;
        var tex = new GradientTexture2D
        {
            Width = 256, Height = 256, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(0.5f, 0f),
            Gradient = new Gradient { Colors = new[] { Colors.White, new Color(1, 1, 1, 0.35f), new Color(1, 1, 1, 0) }, Offsets = new[] { 0f, 0.35f, 1f } },
        };
        for (int i = 0; i < MaxLights; i++)
        {
            lights[i] = new PointLight2D { Texture = tex, Enabled = false, RangeItemCullMask = PartArt.LightBit, BlendMode = Light2D.BlendModeEnum.Add };
            AddChild(lights[i]);
        }
    }

    /// <summary>Visible flame length (m): grows with throttle (power = √(thrust / max)) and in thin air.</summary>
    public static double FlameLength(Definition d, double power, double thin)
    {
        double exit = d.Geometry.Exit > 0 ? d.Geometry.Exit / 2 : d.Width * 0.4;
        return Math.Max(d.Width, exit * 2) * (2.2 + 5.5 * power) * (1 + 0.7 * thin) * (d.Kind == PartKind.Solid ? 1.25 : 1);
    }

    public override void _Draw()
    {
        var v = f.View;
        candidates.Clear();
        Sources.Clear();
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
                bool solid = d.Kind == PartKind.Solid;
                var axis = part.Axis;
                var exhaust = axis.Rotate(e.Gimbal) * -1;
                var side = exhaust.Tangent;
                double exit = d.Geometry.Exit > 0 ? d.Geometry.Exit / 2 : d.Width * 0.4;
                double thin = 1 - Math.Clamp(ratio, 0, 1);
                double length = FlameLength(d, power, thin);
                double L = Math.Min(63.5, length / exit);
                var origin = part.Pos - axis * (d.Geometry.Length / 2);
                // The flame stops at the first surface below it (deflector, pad deck or ground): only the strip is
                // cut, the shader keeps the full-length profile so the visible part does not change shape.
                double cut = L;
                var upHere = origin / origin.Length;
                double down = -exhaust.Dot(upHere);
                if (down > 0.05)
                {
                    double surface = f.World.Pad.SurfaceBelow(origin) ?? (pose.Pos.Length - f.Earth.Radius - pose.S.Height);
                    double drop = origin.Length - f.Earth.Radius - surface;
                    cut = Math.Clamp(drop / down / exit, 0, L);
                }
                // Strip around the envelope (same profile as the shader, plus margin).
                const int N = 10;
                var outer = new Vector2[N + 1]; var inner = new Vector2[N + 1];
                var uo = new Vector2[N + 1]; var ui = new Vector2[N + 1];
                for (int i = 0; i <= N; i++)
                {
                    double t = (double)i / N * cut / L, a = t * L;
                    double w = (1 + thin * (0.8 + 4.5 * thin) * Math.Pow(t, 0.55) + 0.35 * t) * 1.25 + 0.3;
                    outer[i] = v.ToScreen(origin + exhaust * (a * exit) - side * (w * exit));
                    inner[i] = v.ToScreen(origin + exhaust * (a * exit) + side * (w * exit));
                    uo[i] = new Vector2((float)a, (float)-w);
                    ui[i] = new Vector2((float)a, (float)w);
                }
                float seed = (float)((e.Id * 0.6180339887) % 1.0);
                var data = new Color((float)power, (float)Math.Clamp(ratio, 0, 1), (solid ? 1 : 0) + 0.49f * seed, (float)(L / 64));
                if (cut > 0.05) Gfx.StripUV(this, outer, inner, uo, ui, data);

                // Light: placed a little downstream; vacuum flames are faint and light little.
                double energy = power * (solid ? 2.2 : 1.4) * (solid ? 1 : 0.3 + 0.7 * (1 - thin));
                var at = v.ToScreen(origin + exhaust * (length * 0.18));
                float radius = (float)Math.Max(length * v.Scale * 1.3, 30);
                double vac = Gfx.Smooth(0.75, 0.99, thin);
                energy *= 0.93 + 0.07 * Math.Sin(Time.GetTicksMsec() * 0.047 + e.Id * 2.3); // flicker with the flame
                var col = solid ? new Color(1f, 0.78f, 0.5f) : Gfx.Mix(new Color(1f, 0.55f, 0.22f), new Color(0.6f, 0.55f, 1f), vac);
                candidates.Add((energy, at, radius, (float)Math.Max(exit * v.Scale * 3, 6), col));
            }
        }
        candidates.Sort((a, b) => b.Power.CompareTo(a.Power));
        for (int i = 0; i < MaxLights; i++)
        {
            var l = lights[i];
            if (i >= candidates.Count) { l.Enabled = false; continue; }
            var c = candidates[i];
            l.Enabled = true;
            l.Position = c.At;
            l.TextureScale = c.Radius / 128f;
            l.Energy = (float)c.Power;
            l.Color = c.Color;
            l.Height = c.Height;
            if (Sources.Count < 8) Sources.Add(new Vector4(c.At.X, c.At.Y, c.Radius * 0.5f, (float)c.Power));
        }
    }
}

/// <summary>Re-entry heating, part by part from PartState: plasma hugs each part's windward face in proportion to
/// its Exposure and local Heating (a shadowed part stays dark), the bow-shock sheath wraps the exposed front,
/// and hot hull metal glows by Temperature. Additive and HDR, so it blooms.</summary>
public partial class GlowLayer : Node2D
{
    readonly Flight f;
    public GlowLayer(Flight f)
    {
        this.f = f;
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/glow.gdshader") };
    }

    /// <summary>Vessel-level plasma (unshadowed): used for the sound and the particle trail.</summary>
    public static double PlasmaIntensity(VesselState s) => Gfx.Smooth(5e6, 8e7, s.Heating) * Gfx.Smooth(4.0, 6.0, s.Mach);

    /// <summary>Per-part plasma: local, shadow-aware heating times the windward exposure.</summary>
    public static double PartPlasma(VesselState s, PartState p) => Gfx.Smooth(5e6, 8e7, p.Heating) * Math.Clamp(p.Exposure, 0, 1) * Gfx.Smooth(4.0, 6.0, s.Mach);

    /// <summary>Approximate blackbody colour (HDR) of hot metal.</summary>
    public static Color Incandescence(double kelvin)
    {
        double k = Gfx.Smooth(850, 2600, kelvin);
        if (k <= 0) return new Color(0, 0, 0, 0);
        var c = Gfx.Mix(new Color(0.9f, 0.12f, 0.02f), new Color(1f, 0.55f, 0.18f), Gfx.Smooth(1100, 1900, kelvin));
        c = Gfx.Mix(c, new Color(1f, 0.85f, 0.6f), Gfx.Smooth(1900, 2800, kelvin));
        return c * (float)(k * k * 0.75);
    }

    public override void _Draw()
    {
        var v = f.View;
        double flickT = f.RenderTime;
        foreach (var pose in f.Poses.Values)
        {
            if (pose.Length * v.Scale < 3) continue;
            var air = pose.Vel - f.Earth.Surface(pose.Pos);
            if (air.Length < 1) continue;
            var front = air * (1 / air.Length);
            var side = front.Tangent;
            double vesselI = 0;
            foreach (var p in pose.Parts)
            {
                double I = PartPlasma(pose.S, p.Part);
                var hot = Incandescence(p.Part.Temperature);
                double r = Math.Max(p.Def.Width, p.Def.Height) / 2;
                if (hot.A > 0 && p.Part.Exposure > 0.02)
                {
                    // Glowing skin on the windward half of the part.
                    var c = v.ToScreen(p.Pos + front * (r * 0.3));
                    Gfx.Fan(this, Gfx.Circle(c, (float)(r * 0.85 * v.Scale), 18), hot with { A = (float)(0.45 * Math.Clamp(p.Part.Exposure * 1.5, 0, 1)) });
                }
                if (I <= 0.01) continue;
                vesselI = Math.Max(vesselI, I);
                double flick = 1 + 0.08 * Math.Sin(flickT * 53 + p.Part.Id) + 0.05 * Math.Sin(flickT * 91 + 2 * p.Part.Id);
                // Glowing gas pressed against the windward face: a soft elliptical blob centred on the face,
                // sized from the part's box as projected on the flow (a leg end-on gets a small one), brightest at
                // the stagnation point and fading to nothing at its rim.
                var axis = new Vec(Math.Cos(p.Angle), Math.Sin(p.Angle));
                double ext = Math.Abs(axis.Dot(front)) * p.Def.Height / 2 + Math.Abs(axis.Dot(side)) * p.Def.Width / 2;
                double span = Math.Abs(axis.Dot(side)) * p.Def.Height / 2 + Math.Abs(axis.Dot(front)) * p.Def.Width / 2;
                double depth = Math.Max(0.25, Math.Min(span, ext)) * (0.6 + 0.5 * I) * flick;
                var centre = p.Pos + front * ext;
                const int N = 20;
                var pts = new Vector2[N + 1]; var cols = new Color[N + 1];
                pts[0] = v.ToScreen(centre + front * (depth * 0.15));
                // Additive: the fade is carried in RGB at alpha 1. Per-vertex alpha fades on these blobs rendered
                // as dark wedges in front of the shield (seen on Metal); RGB fades add the same light.
                cols[0] = (new Color(1f, 0.6f, 0.34f) * (float)(0.85 * I)) with { A = 1 };
                for (int i = 0; i < N; i++)
                {
                    double ang = Math.Tau * i / (N - 1);
                    double c = Math.Cos(ang), sn = Math.Sin(ang);
                    // Pushed ahead of the face, swept back along the sides.
                    double fwd = c > 0 ? depth * c : depth * 0.6 * c;
                    pts[i + 1] = v.ToScreen(centre + front * fwd + side * ((span + depth * 0.5) * sn));
                    cols[i + 1] = new Color(0, 0, 0, 1);
                }
                Gfx.Fan(this, pts, cols);
            }
            // The sheath belongs to the whole vessel: at least the vessel-level intensity, so a shield whose own
            // exposure is partial still sits in a bright shock layer.
            vesselI = Math.Max(vesselI, PlasmaIntensity(pose.S));
            if (vesselI <= 0.01) continue;
            // Bow-shock sheath and the ionised wake, scaled by the most exposed part.
            double ahead = double.MinValue, behind = double.MaxValue, half = 0.5;
            foreach (var p in pose.Parts)
            {
                // Each part's box as projected on the flow, so a long leg seen end-on does not push the shock out.
                var dd = p.Pos - pose.Pos;
                var axis = new Vec(Math.Cos(p.Angle), Math.Sin(p.Angle));
                double ext = Math.Abs(axis.Dot(front)) * p.Def.Height / 2 + Math.Abs(axis.Dot(side)) * p.Def.Width / 2;
                double span = Math.Abs(axis.Dot(side)) * p.Def.Height / 2 + Math.Abs(axis.Dot(front)) * p.Def.Width / 2;
                double along = dd.Dot(front), across = Math.Abs(dd.Dot(side));
                ahead = Math.Max(ahead, along + ext);
                behind = Math.Min(behind, along - ext);
                half = Math.Max(half, across + span);
            }
            double length = Math.Max(ahead - behind, half * 2);
            double flk = 1 + 0.06 * Math.Sin(flickT * 47 + pose.Id) + 0.04 * Math.Sin(flickT * 83 + 2 * pose.Id);
            const int M = 25;
            for (int layer = 0; layer < 2; layer++)
            {
                double gap = (layer == 0 ? 0.25 : 0.65) * half * flk, width = (layer == 0 ? 0.45 : 1.3) * half * flk;
                double tail = length * (layer == 0 ? 1.1 : 2.4) * (0.7 + 0.3 * vesselI);
                var hot = layer == 0 ? new Color(0.9f, 0.52f, 0.28f, (float)(0.7 * vesselI)) : new Color(0.55f, 0.17f, 0.12f, (float)(0.45 * vesselI));
                var inner = new Vector2[M]; var outer = new Vector2[M]; var under = new Vector2[M];
                var ci = new Color[M]; var co = new Color[M];
                for (int i = 0; i < M; i++)
                {
                    double t = -1 + 2.0 * i / (M - 1);
                    double back = tail * t * t, spread = (half + gap) * t * (1 + 0.6 * Math.Abs(t));
                    var at = pose.Pos + front * (ahead + gap - back) + side * spread;
                    var normal = front * (1 - Math.Abs(t)) + side * (Math.Sign(t) * Math.Abs(t) * 1.4);
                    double nl = Math.Max(1e-6, normal.Length);
                    inner[i] = v.ToScreen(at);
                    outer[i] = v.ToScreen(at + normal * (width / nl));
                    under[i] = v.ToScreen(at - normal * (width * 0.7 / nl));
                    float fade = (float)Math.Pow(1 - Math.Abs(t), 1.3);
                    ci[i] = hot with { A = hot.A * fade };
                    co[i] = hot with { A = 0 };
                }
                // Brightest along the shock line, fading both outward and inward.
                Gfx.Strip(this, outer, inner, co, ci);
                Gfx.Strip(this, inner, under, ci, co);
                if (layer == 0)
                {
                    // The shock layer between the body and the shock is glowing gas, not sky: fill it, brightest at
                    // the stagnation point just ahead of the leading face and dimmer back along the flanks.
                    var fill = new Vector2[M + 1]; var fc = new Color[M + 1];
                    fill[0] = v.ToScreen(pose.Pos + front * (ahead * 0.1));
                    fc[0] = hot with { A = hot.A * 0.35f };
                    for (int i = 0; i < M; i++) { fill[i + 1] = inner[i]; fc[i + 1] = ci[i] with { A = ci[i].A * 0.8f }; }
                    Gfx.Fan(this, fill, fc);
                }
            }
        }
    }
}
