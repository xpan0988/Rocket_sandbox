using System;
using System.Collections.Generic;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Per-part state that changes how a part is drawn.</summary>
public struct PartLook
{
    public double Fuel;          // own propellant fraction, -1 for none
    public Canopy Canopy;
    public double Inflation;     // 0..1 canopy growth since the last state change (animation only)
    public double Compression;   // leg compression, metres
    public int Half;             // fairing half: 0 whole, -1 / +1
    public int Outer;            // +1 / -1: which local side faces away from the vessel (legs, fins)
    public Vector2 Trail;        // local direction the canopy trails toward (away from the airflow)
    public double Burn;          // ablation, 0..1 (heat shield scorching)
    public Color Tint;
    public static PartLook Default => new() { Fuel = -1, Outer = 1, Trail = new Vector2(1, 0), Tint = Colors.White };
}

/// <summary>
/// Code-drawn parts from catalog Geometry (docs/visual.md §4): Shape, Top, Bottom, Length and Exit define the
/// profile; the part kind only adds surface detail. Coordinates are part-local metres: x from -Length/2 (tail)
/// to +Length/2 (head), y across. Drawing goes through DrawSetTransformMatrix, so the hull shader receives
/// local normals and Godot's 2D lights shade them correctly at any rotation.
/// UV.x = position across the body (-1..1, a cylinder coordinate), UV.y = along metres + 500 + 1000 × material.
/// </summary>
public static class PartArt
{
    public enum Mat { Paint = 0, Metal = 1, Copper = 2, Ablative = 3, Fabric = 4, Glass = 5, Hazard = 6, Frost = 7, Dark = 8, Tube = 9, Rubber = 10 }

    public static readonly Color White = new(0.86f, 0.88f, 0.9f);
    public static readonly Color Orange = new(0.78f, 0.3f, 0.14f);
    public static readonly Color Black = new(0.13f, 0.14f, 0.16f);
    public static readonly Color Steel = new(0.55f, 0.57f, 0.6f);
    public static readonly Color Copper = new(0.72f, 0.42f, 0.25f);
    public static readonly Color Char = new(0.16f, 0.12f, 0.1f);
    public static readonly Color Silk = new(0.92f, 0.45f, 0.2f);
    public static readonly Color SilkB = new(0.93f, 0.92f, 0.88f);
    public static readonly Color Hazard = new(0.95f, 0.75f, 0.15f);

    /// <summary>Workshop badge colour by kind.</summary>
    public static Color KindColor(PartKind k) => k switch
    {
        PartKind.Pod or PartKind.Probe => new Color(0.55f, 0.75f, 0.95f),
        PartKind.Engine or PartKind.Solid => new Color(1f, 0.6f, 0.25f),
        PartKind.Separator => Hazard,
        PartKind.Fins => Orange,
        _ => Colors.White
    };

    static ShaderMaterial? flightMat, studioMat;
    /// <summary>Hull material: flight (environment ambient) or studio (fixed ambient for the workshop).</summary>
    public static ShaderMaterial Material(bool studio)
    {
        ref var m = ref studio ? ref studioMat : ref flightMat;
        if (m != null) return m;
        m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/hull.gdshader") };
        if (studio) m.SetShaderParameter("studio_ambient", new Color(0.42f, 0.46f, 0.54f, 1));
        return m;
    }

    /// <summary>Light mask bit shared by hull canvases and the lights that shade them.</summary>
    public const int LightBit = 2;

    /// <summary>The workshop's key light: upper left, slightly warm.</summary>
    public static DirectionalLight2D StudioLight() => new()
    {
        Name = "StudioLight", Color = new Color(1f, 0.96f, 0.9f), Energy = 0.95f, Height = 0.45f,
        RangeItemCullMask = LightBit, Rotation = Mathf.DegToRad(-35), BlendMode = Light2D.BlendModeEnum.Add
    };

    /// <summary>Part-local metres to canvas: local +X (head) along <paramref name="axisPx"/>, local +Y along its +90° turn.</summary>
    public static Transform2D Frame(Vector2 origin, Vector2 axisPx, Vector2 sidePx) => new(axisPx, sidePx, origin);

    static CanvasItem ci = null!;
    static Color tint;
    static double ppm;

    /// <summary>Draw one part. <paramref name="xf"/> maps part-local metres to the canvas.</summary>
    public static void Draw(CanvasItem target, Definition d, Transform2D xf, double pxPerM, in PartLook look)
    {
        ci = target; tint = look.Tint; ppm = pxPerM;
        target.DrawSetTransformMatrix(xf);
        var g = d.Geometry;
        double L = g.Length, rb = g.Bottom / 2, rt = g.Top / 2;
        // A released fairing half carries halved Top/Bottom; draw the original outline's half instead.
        if (look.Half != 0) { rb *= 2; rt *= 2; }
        bool tiny = pxPerM * Math.Max(d.Width, d.Height) < 6;
        double halfShift = look.Half * Math.Max(rb, rt) / 2;
        switch (g.Shape)
        {
            case Shape.Nozzle: Nozzle(d, L, rb, rt, g.Exit / 2, tiny); break;
            case Shape.Truss: Truss(d, L, rb, rt, look, tiny); break;
            case Shape.Cone: Cone(d, L, rb, rt, look, tiny, halfShift); break;
            case Shape.Dome: Dome(d, L, rb, rt, look, tiny, halfShift); break;
            default: Cylinder(d, L, rb, rt, look, tiny); break;
        }
        if (d.Kind == PartKind.Chute) Canopy(d, L, rt, look);
        target.DrawSetTransformMatrix(Transform2D.Identity);
    }

    // ------------------------------------------------------------ primitives
    static Color C(Color c) => new(c.R * tint.R, c.G * tint.G, c.B * tint.B, tint.A);

    /// <summary>Body of revolution: a strip between (x, -r) and (x, +r).</summary>
    static void Body(IReadOnlyList<double> xs, IReadOnlyList<double> rs, Color col, Mat mat, double shift = 0, int half = 0)
    {
        int n = xs.Count;
        var left = new Vector2[n]; var right = new Vector2[n];
        var ul = new Vector2[n]; var ur = new Vector2[n];
        float code = 500 + 1000 * (int)mat;
        for (int i = 0; i < n; i++)
        {
            double r = rs[i];
            double y0 = half > 0 ? 0 : -r, y1 = half < 0 ? 0 : r;
            float u0 = half > 0 ? 0 : -1, u1 = half < 0 ? 0 : 1;
            left[i] = new Vector2((float)xs[i], (float)(y0 - shift));
            right[i] = new Vector2((float)xs[i], (float)(y1 - shift));
            ul[i] = new Vector2(u0, (float)xs[i] + code);
            ur[i] = new Vector2(u1, (float)xs[i] + code);
        }
        Gfx.StripUV(ci, left, right, ul, ur, C(col));
    }

    static void Band(double x0, double x1, double r0, double r1, Color col, Mat mat, double shift = 0, int half = 0)
        => Body(new[] { x0, x1 }, new[] { r0, r1 }, col, mat, shift, half);

    /// <summary>A round tube between two local points (truss members, leg struts).</summary>
    static void Tube(Vector2 a, Vector2 b, double radius, Color col, Mat mat = Mat.Tube)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-4f) return;
        var side = new Vector2(-d.Y, d.X) / len * (float)radius;
        float code = 500 + 1000 * (int)mat;
        // UV.x across the tube; along = 0 so tubes do not get panel seams.
        Gfx.StripUV(ci, new[] { a - side, b - side }, new[] { a + side, b + side },
            new[] { new Vector2(-1, code), new Vector2(-1, code) }, new[] { new Vector2(1, code), new Vector2(1, code) }, C(col));
    }

    static void Flat(Vector2[] pts, Color col, Mat mat, float u = 0)
    {
        var uv = new Vector2[pts.Length];
        float code = 500 + 1000 * (int)mat;
        for (int i = 0; i < pts.Length; i++) uv[i] = new Vector2(u, pts[i].X + code);
        var cols = new Color[pts.Length];
        Array.Fill(cols, C(col));
        Gfx.FanUV(ci, pts, uv, cols);
    }

    static double[] Range(double a, double b, int n)
    {
        var r = new double[n];
        for (int i = 0; i < n; i++) r[i] = a + (b - a) * i / (n - 1);
        return r;
    }

    // ------------------------------------------------------------ shapes
    static void Cylinder(Definition d, double L, double rb, double rt, in PartLook look, bool tiny)
    {
        double h = L / 2;
        switch (d.Kind)
        {
            case PartKind.Fins: Fin(d, L, Math.Max(rb, rt) * 2, look); return;
            case PartKind.Solid: Solid(d, L, rb, d.Geometry.Exit / 2, tiny); return;
        }
        var col = d.Kind switch
        {
            PartKind.Separator => Black,
            PartKind.Probe => new Color(0.32f, 0.33f, 0.36f),
            PartKind.Chute => new Color(0.82f, 0.8f, 0.74f),
            _ => White
        };
        Band(-h, h, rb, rt, col, Mat.Paint);
        if (tiny) return;
        switch (d.Kind)
        {
            case PartKind.Tank:
            {
                // LOX frost below the propellant level; ring frames; darker bulkhead bands at both ends.
                if (look.Fuel > 0.01)
                {
                    double top = -h + 0.12 + (L - 0.24) * Math.Clamp(look.Fuel, 0, 1);
                    Band(-h + 0.12, top, rb * 1.002, rb * 1.002, new Color(0.93f, 0.95f, 0.98f), Mat.Frost);
                }
                double band = Math.Min(0.14, L * 0.05);
                Band(h - band, h, rt * 1.01, rt * 1.01, Black, Mat.Paint);
                Band(-h, -h + band, rb * 1.01, rb * 1.01, Black, Mat.Paint);
                int rings = (int)Math.Max(1, Math.Round(L / 1.6));
                for (int i = 1; i < rings; i++)
                {
                    double x = -h + L * i / rings;
                    Band(x - 0.025, x + 0.025, rb * 1.008, rb * 1.008, new Color(0.7f, 0.72f, 0.75f), Mat.Metal);
                }
                // A painted roll stripe makes rotation readable.
                if (L > 2.5) Band(h - band - 0.5, h - band - 0.32, rt * 1.003, rt * 1.003, Orange, Mat.Paint);
                break;
            }
            case PartKind.Separator:
            {
                Band(-h * 0.55, h * 0.55, rb * 1.004, rt * 1.004, Hazard, Mat.Hazard);
                Band(-h, -h * 0.8, rb * 1.01, rb * 1.01, Steel, Mat.Metal);
                Band(h * 0.8, h, rt * 1.01, rt * 1.01, Steel, Mat.Metal);
                break;
            }
            case PartKind.Probe:
            {
                // Avionics ring with a dish and status light.
                Band(-h * 0.3, h * 0.3, rb * 1.01, rb * 1.01, new Color(0.62f, 0.55f, 0.3f), Mat.Metal);
                Flat(new[] { new Vector2((float)h, -0.08f), new Vector2((float)(h + 0.25), -0.26f), new Vector2((float)(h + 0.25), 0.1f), new Vector2((float)h, 0.08f) }, Steel, Mat.Metal);
                break;
            }
            case PartKind.Chute:
                Band(h - 0.06, h, rt * 0.96, rt * 0.7, Silk, Mat.Fabric);
                Band(-h, -h + 0.05, rb * 1.01, rb * 1.01, Steel, Mat.Metal);
                break;
        }
    }

    static void Solid(Definition d, double L, double r, double exit, bool tiny)
    {
        double h = L / 2;
        double nozzle = Math.Min(0.5, L * 0.12);
        Band(-h + nozzle * 0.6, h, r, r, White, Mat.Paint);
        if (!tiny)
        {
            // Segmented casing: joints every ~1 m, an aft skirt and a black roll pattern.
            int seg = (int)Math.Max(2, Math.Round(L / 1.1));
            for (int i = 1; i < seg; i++)
            {
                double x = -h + nozzle + (L - nozzle) * i / seg;
                Band(x - 0.04, x + 0.04, r * 1.015, r * 1.015, new Color(0.62f, 0.64f, 0.66f), Mat.Metal);
            }
            Band(h - 0.5, h - 0.15, r * 1.002, r * 1.002, Black, Mat.Paint);
            Band(-h + nozzle * 0.6, -h + nozzle * 1.6, r * 1.03, r, Black, Mat.Paint);
        }
        // Short fixed nozzle at the tail.
        var xs = Range(-h, -h + nozzle, 5);
        var rs = new double[5];
        for (int i = 0; i < 5; i++) { double t = i / 4.0; rs[i] = exit + (exit * 0.45 - exit) * Math.Pow(t, 0.7); }
        Body(xs, rs, new Color(0.25f, 0.24f, 0.24f), Mat.Metal);
    }

    static void Fin(Definition d, double L, double span, in PartLook look)
    {
        // Planform inside the Geometry box: root chord on the inner side, swept leading edge, short tip chord.
        double h = L / 2;
        float s = (float)(span / 2) * look.Outer;
        var pts = new[]
        {
            new Vector2((float)-h, -s), new Vector2((float)h, -s),
            new Vector2((float)(h - L * 0.62), s), new Vector2((float)-h, s),
        };
        Flat(pts, Orange, Mat.Paint, 0);
        // Leading-edge strip, a shade lighter.
        Flat(new[] { new Vector2((float)h, -s), new Vector2((float)(h - 0.08), -s), new Vector2((float)(h - L * 0.62 - 0.06), s), new Vector2((float)(h - L * 0.62), s) },
            new Color(0.9f, 0.45f, 0.25f), Mat.Paint, 0);
    }

    static void Cone(Definition d, double L, double rb, double rt, in PartLook look, bool tiny, double shift)
    {
        double h = L / 2;
        int n = rt <= 0 ? 12 : 4;
        var xs = Range(-h, h, n);
        var rs = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / (n - 1);
            // Pointed cones are drawn as tangent ogives; frustums (adapters) stay straight.
            rs[i] = rt <= 0 ? rb * Math.Pow(Math.Max(0, 1 - t * t), 0.62) : rb + (rt - rb) * t;
        }
        var col = d.Kind == PartKind.Adapter ? new Color(0.78f, 0.8f, 0.82f) : White;
        Body(xs, rs, col, Mat.Paint, shift, look.Half);
        if (tiny) return;
        if (d.Kind is PartKind.Nose or PartKind.SideNose)
        {
            // Base ring and a darker tip (thermal protection).
            Band(-h, -h + Math.Min(0.12, L * 0.08), rb * 1.01, rb * 1.01, Orange, Mat.Paint, shift, look.Half);
            int k = n - 4;
            Body(new[] { xs[k], xs[k + 1], xs[k + 2], xs[k + 3] }, new[] { rs[k], rs[k + 1], rs[k + 2], rs[k + 3] }, Black, Mat.Paint, shift, look.Half);
        }
        else if (d.Kind == PartKind.Adapter)
        {
            Band(-h, -h + 0.07, rb * 1.01, rb * 1.01, Steel, Mat.Metal);
            Band(h - 0.07, h, rt * 1.01, rt * 1.01, Steel, Mat.Metal);
        }
    }

    static void Dome(Definition d, double L, double rb, double rt, in PartLook look, bool tiny, double shift)
    {
        double h = L / 2;
        if (d.Kind == PartKind.Shield)
        {
            // Shallow ablative dish: the dome bows out of the tail end.
            int m = 9;
            var pts = new List<Vector2> { new((float)h, (float)-rt), new((float)h, (float)rt) };
            for (int i = 0; i <= m; i++)
            {
                double t = (double)i / m * 2 - 1;
                pts.Add(new Vector2((float)(-h - L * 0.5 * (1 - t * t)), (float)(rb * -t)));
            }
            var uv = new Vector2[pts.Count];
            float code = 500 + 1000 * (int)Mat.Ablative;
            for (int i = 0; i < pts.Count; i++) uv[i] = new Vector2((float)(pts[i].Y / rb), pts[i].X + code);
            var cols = new Color[pts.Count];
            Array.Fill(cols, C(Gfx.Mix(new Color(0.42f, 0.32f, 0.22f), Char, look.Burn)));
            Gfx.FanUV(ci, pts.ToArray(), uv, cols);
            return;
        }
        int n = 12;
        var xs = Range(-h, h, n);
        var rs = new double[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / (n - 1);
            rs[i] = rt <= 0
                ? rb * Math.Pow(Math.Max(0, 1 - Math.Pow(t, 2.2)), 0.5)      // fairing: blunt ogive dome
                : rb + (rt - rb) * t + Math.Sin(Math.PI * t) * rb * 0.1;     // equal-diameter dome: a domed barrel
        }
        bool pod = d.Kind == PartKind.Pod;
        var col = d.Kind == PartKind.Fairing ? White : pod ? new Color(0.84f, 0.85f, 0.86f) : White;
        Body(xs, rs, col, Mat.Paint, shift, look.Half);
        if (tiny) return;
        if (pod)
        {
            // Back-shell bands, a window and the hatch.
            Band(-h, -h + 0.12, rb * 1.01, rb * 1.01, Black, Mat.Paint);
            Band(h - 0.1, h, rt * 1.01, rt * 1.01, Black, Mat.Paint);
            Flat(Gfx.Circle(new Vector2((float)(h * 0.25), (float)(-rb * 0.35)), (float)(rb * 0.2), 14), new Color(0.06f, 0.1f, 0.16f), Mat.Glass, -0.35f);
            Flat(new[] { new Vector2((float)(-h * 0.45), (float)(rb * 0.18)), new Vector2((float)(h * 0.15), (float)(rb * 0.18)), new Vector2((float)(h * 0.15), (float)(rb * 0.62)), new Vector2((float)(-h * 0.45), (float)(rb * 0.62)) },
                new Color(0.7f, 0.72f, 0.74f), Mat.Paint, 0.4f);
        }
        else if (d.Kind == PartKind.Fairing)
        {
            Band(-h, -h + 0.1, rb * 1.01, rb * 1.01, Black, Mat.Paint, shift, look.Half);
            // Split line down the middle while the fairing is whole.
            if (look.Half == 0) Flat(new[] { new Vector2((float)-h, -0.015f), new Vector2((float)(h * 0.95), -0.015f), new Vector2((float)(h * 0.95), 0.015f), new Vector2((float)-h, 0.015f) }, Black, Mat.Dark);
        }
    }

    static void Nozzle(Definition d, double L, double rb, double rt, double exit, bool tiny)
    {
        double h = L / 2;
        // Bell length grows with expansion ratio: vacuum engines get long, wide bells.
        double bellFrac = Math.Clamp(0.45 + 0.35 * exit / Math.Max(rb, 0.01), 0.5, 0.82);
        double xThroat = -h + L * bellFrac;
        double throat = Math.Max(exit * 0.22, rb * 0.16);
        // Thrust frame and turbopump block above the throat.
        var frameCol = new Color(0.3f, 0.31f, 0.34f);
        Band(xThroat + (h - xThroat) * 0.35, h, rt * 0.55, rt * 0.82, frameCol, Mat.Metal);
        if (!tiny)
        {
            Band(xThroat, xThroat + (h - xThroat) * 0.4, throat * 1.3, rt * 0.5, Steel, Mat.Metal);
            Tube(new Vector2((float)(h * 0.9), (float)(rt * 0.55)), new Vector2((float)xThroat, (float)(throat * 1.4)), rt * 0.05, Steel);
            Tube(new Vector2((float)(h * 0.9), (float)(-rt * 0.55)), new Vector2((float)xThroat, (float)(-throat * 1.4)), rt * 0.05, Steel);
            Flat(Gfx.Circle(new Vector2((float)(xThroat + (h - xThroat) * 0.5), (float)(rt * 0.45)), (float)(rt * 0.14), 10), new Color(0.4f, 0.41f, 0.44f), Mat.Metal, 0.5f);
        }
        // Bell contour: parabola from the throat to the exit.
        int n = 9;
        var xs = Range(xThroat, -h, n);
        var rs = new double[n];
        for (int i = 0; i < n; i++) { double t = (double)i / (n - 1); rs[i] = throat + (exit - throat) * (1 - Math.Pow(1 - t, 2.1)); }
        bool vac = exit > rb * 0.6;
        Body(xs, rs, vac ? Copper : new Color(0.36f, 0.36f, 0.38f), vac ? Mat.Copper : Mat.Metal);
        if (!tiny)
        {
            // Regenerative cooling bands near the throat, and the hot, dark inner lip.
            Band(xThroat - L * 0.03, xThroat - L * 0.08, rs[0] * 1.02, rs[1] * 1.02, new Color(0.25f, 0.24f, 0.24f), Mat.Metal);
            Band(-h + 0.03, -h, exit * 1.01, exit * 1.01, new Color(0.18f, 0.17f, 0.17f), Mat.Dark);
        }
    }

    static void Truss(Definition d, double L, double rb, double rt, in PartLook look, bool tiny)
    {
        double h = L / 2;
        float tube = (float)Math.Max(0.03, Math.Min(rb, rt) * 0.05);
        switch (d.Kind)
        {
            case PartKind.Leg: Leg(d, L, Math.Max(rb, rt), look); return;
            case PartKind.Mount:
            {
                // Thrust plate on top, struts down to each bay, a mounting ring per bay (from the catalog's ports).
                Band(h - 0.12, h, rt, rt, new Color(0.32f, 0.33f, 0.36f), Mat.Metal);
                foreach (var (name, port) in d.Ports)
                {
                    if (!name.StartsWith("bay", StringComparison.Ordinal)) continue;
                    var at = new Vector2((float)port.Point.X, (float)port.Point.Y);
                    float ring = (float)(port.Size / 2 * 0.92);
                    Tube(new Vector2((float)(h - 0.1), (float)(rt * 0.9) * Math.Sign(at.Y)), at + new Vector2(0.06f, ring * Math.Sign(at.Y)), tube, Steel);
                    Tube(new Vector2((float)(h - 0.1), 0), at + new Vector2(0.06f, -ring * Math.Sign(at.Y)), tube, Steel);
                    Flat(new[] { at + new Vector2(0, -ring), at + new Vector2(0.1f, -ring), at + new Vector2(0.1f, ring), at + new Vector2(0, ring) }, new Color(0.38f, 0.39f, 0.42f), Mat.Metal);
                }
                return;
            }
            default:
            {
                // Open interstage: rings at both ends, longerons and X bracing.
                Band(h - 0.08, h, rt, rt, new Color(0.35f, 0.36f, 0.39f), Mat.Metal);
                Band(-h, -h + 0.08, rb, rb, new Color(0.35f, 0.36f, 0.39f), Mat.Metal);
                if (tiny) return;
                int bays = Math.Max(2, (int)Math.Round(rb * 2 / 0.9));
                for (int i = 0; i <= bays; i++)
                {
                    float y = (float)(-rb + 2 * rb * i / bays);
                    Tube(new Vector2((float)-h, y), new Vector2((float)h, y), tube * 0.8f, Steel);
                    if (i < bays)
                    {
                        float y2 = (float)(-rb + 2 * rb * (i + 1) / bays);
                        Tube(new Vector2((float)-h, y), new Vector2((float)h, y2), tube * 0.6f, Steel);
                        Tube(new Vector2((float)-h, y2), new Vector2((float)h, y), tube * 0.6f, Steel);
                    }
                }
                return;
            }
        }
    }

    static void Leg(Definition d, double L, double r, in PartLook look)
    {
        // Shock strut from the attach point to the foot; the piston shortens by Compression (metres, ≤ Stroke).
        double h = L / 2;
        float o = look.Outer;
        float c = (float)Math.Clamp(look.Compression, 0, Math.Max(d.Stroke, 0.01));
        var top = new Vector2((float)(h * 0.75), (float)(-r * 0.6) * o);
        var foot = new Vector2((float)(-h + 0.15 + c), (float)(r * 0.55) * o);
        var mid = top.Lerp(foot, 0.55f);
        // Sized to read as a leg at flight zoom, not as a hairline: cylinder ~0.2 m, piston ~0.12 m.
        Tube(top, mid, r * 0.3, new Color(0.3f, 0.31f, 0.33f), Mat.Metal);
        Tube(mid, foot, r * 0.18, new Color(0.8f, 0.82f, 0.84f), Mat.Metal);
        // Side brace back to the body.
        Tube(new Vector2((float)(-h * 0.1), (float)(-r) * o), mid, r * 0.13, Steel);
        // Hinge and foot pad.
        Flat(Gfx.Circle(top, (float)(r * 0.18), 10), Black, Mat.Metal);
        var pad = new[] { foot + new Vector2(0.02f, -0.3f * (float)r), foot + new Vector2(0.02f, 0.3f * (float)r), foot + new Vector2(-0.14f, 0.38f * (float)r), foot + new Vector2(-0.14f, -0.38f * (float)r) };
        Flat(pad, new Color(0.2f, 0.21f, 0.23f), Mat.Rubber);
    }

    /// <summary>Canopy beyond the chute pack (Reefed, Open, Failed), trailing away from the airflow.</summary>
    static void Canopy(Definition d, double L, double r, in PartLook look)
    {
        if (look.Canopy == Sim.Canopy.Packed) return;
        double full = Math.Sqrt(4 * Math.Max(d.CanopyArea, 1) / Math.PI);
        double grow = Math.Clamp(look.Inflation, 0.05, 1);
        var dir = look.Trail.LengthSquared() > 0.01f ? look.Trail.Normalized() : new Vector2(1, 0);
        var side = new Vector2(-dir.Y, dir.X);
        var anchor = new Vector2((float)(L / 2), 0);
        if (look.Canopy == Sim.Canopy.Failed)
        {
            // Torn streamers fluttering behind.
            for (int i = -1; i <= 1; i++)
            {
                var a = anchor + side * (float)(r * 0.3 * i);
                var b = anchor + dir * (float)(full * 0.6) + side * (float)(full * 0.08 * i + 0.3 * Math.Sin(Time.GetTicksMsec() / 90.0 + i));
                Tube(a, b, 0.06 + 0.04 * (i + 1), i == 0 ? Silk : SilkB, Mat.Fabric);
            }
            return;
        }
        bool reefed = look.Canopy == Sim.Canopy.Reefed;
        double dia = full * (reefed ? 0.32 : 1.0) * (reefed ? 1 : 0.35 + 0.65 * grow);
        double riser = full * (reefed ? 1.15 : 0.95);
        double depth = dia * (reefed ? 0.75 : 0.42);
        var skirt = anchor + dir * (float)riser;
        // Suspension lines from the pack to the skirt.
        int lines = 6;
        for (int i = 0; i <= lines; i++)
        {
            double t = (double)i / lines * 2 - 1;
            Tube(anchor, skirt + side * (float)(dia / 2 * t * 0.96), 0.015 * Math.Max(1, 0.8 / ppm), new Color(0.85f, 0.85f, 0.82f), Mat.Fabric);
        }
        // Canopy: a dome built as a body of revolution along the trail direction, in alternating gores.
        int n = 9, gores = 8;
        for (int gI = 0; gI < gores; gI++)
        {
            double t0 = (double)gI / gores * 2 - 1, t1 = (double)(gI + 1) / gores * 2 - 1;
            var pts = new List<Vector2>();
            for (int i = 0; i < n; i++)
            {
                double s = (double)i / (n - 1);
                double radius = dia / 2 * Math.Sqrt(Math.Max(0, 1 - s * s));
                pts.Add(skirt + dir * (float)(depth * s) + side * (float)(radius * t0));
            }
            for (int i = n - 1; i >= 0; i--)
            {
                double s = (double)i / (n - 1);
                double radius = dia / 2 * Math.Sqrt(Math.Max(0, 1 - s * s));
                pts.Add(skirt + dir * (float)(depth * s) + side * (float)(radius * t1));
            }
            var uv = new Vector2[pts.Count];
            float code = 500 + 1000 * (int)Mat.Fabric;
            for (int i = 0; i < pts.Count; i++)
            {
                var rel = pts[i] - skirt;
                uv[i] = new Vector2((float)Math.Clamp(rel.Dot(side) / (dia / 2), -1, 1), rel.Dot(dir) + code);
            }
            var cols = new Color[pts.Count];
            Array.Fill(cols, C(gI % 2 == 0 ? Silk : SilkB));
            // Each gore is convex enough for a fan from its apex region.
            Gfx.FanUV(ci, pts.ToArray(), uv, cols);
        }
    }
}
