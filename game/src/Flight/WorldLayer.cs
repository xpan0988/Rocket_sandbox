using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Full-screen rectangle drawn by one shader.</summary>
public partial class ShaderRect : ColorRect
{
    public readonly ShaderMaterial Mat;
    public ShaderRect(string shader, string name)
    {
        Name = name;
        Mat = new ShaderMaterial { Shader = GD.Load<Shader>($"res://shaders/{shader}.gdshader") };
        Material = Mat;
        MouseFilter = MouseFilterEnum.Ignore;
        Color = Colors.White;
    }
    public void Fit(Vector2 size) { Position = Vector2.Zero; Size = size; }
    public void Set(string name, Variant value) => Mat.SetShaderParameter(name, value);
}

/// <summary>Procedurally generated textures shared by the world shaders.</summary>
public static class ProcTex
{
    static Texture2D? noise;
    /// <summary>Seamless fBm noise, 512², used by clouds, ground, water and ridges.</summary>
    public static Texture2D Noise
    {
        get
        {
            if (noise != null) return noise;
            var n = new FastNoiseLite
            {
                NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth,
                FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
                FractalOctaves = 5,
                Frequency = 1f / 96,
                Seed = 11,
            };
            var img = n.GetSeamlessImage(512, 512, false, false, 0.15f, true);
            img.Convert(Image.Format.L8);
            img.GenerateMipmaps();
            noise = ImageTexture.CreateFromImage(img);
            return noise;
        }
    }

    /// <summary>The kernel's surface around the whole planet: R = signed height / Terrain amplitude, read through
    /// Simulation.SurfaceAt (planet-fixed longitude 0..2π). Land and sea in every shader come from here.</summary>
    public static Texture2D Terrain(Simulation sim, Planet e, int n = 8192)
    {
        var img = Image.CreateEmpty(n, 1, false, Image.Format.Rf);
        double amp = Math.Max(1, e.Terrain);
        for (int i = 0; i < n; i++)
        {
            var s = sim.SurfaceAt(Math.Tau * i / n);
            double h = s.Water ? -s.Depth : s.Elevation;
            img.SetPixel(i, 0, new Color((float)(h / amp), 0, 0));
        }
        img.GenerateMipmaps();
        return ImageTexture.CreateFromImage(img);
    }
}

/// <summary>
/// The world behind the vessels (docs/visual.md §4): sky, planet disc, distant ridges, back cloud deck,
/// near terrain profile with water, and the launch pad. Everything reads Flight.Env.
/// </summary>
public partial class WorldLayer : Node2D
{
    readonly Flight f;
    public readonly ShaderRect Sky, Planet, CloudBack;
    readonly ShaderRect[] ridges = new ShaderRect[2];
    public readonly TerrainLayer Terrain;
    public readonly PadLayer Pad;
    public readonly FrontLayer Front;

    /// <summary>Far and near ridge: baseline sink, height px, px per ridge radian, scroll per camera radian, distance.</summary>
    static readonly (double Sink, double Height, double Width, double Scroll, double Far)[] RidgeLayers =
        { (0.08, 110, 9000, 6, 60000), (0.22, 170, 5000, 16, 22000) };

    public WorldLayer(Flight f)
    {
        this.f = f;
        Name = "World";
        Sky = new ShaderRect("sky", "Sky");
        Planet = new ShaderRect("planet", "Planet");
        CloudBack = new ShaderRect("cloud", "CloudBack");
        Terrain = new TerrainLayer(f);
        Pad = new PadLayer(f);
        Front = new FrontLayer(f);
    }

    public override void _Ready()
    {
        var terrain = ProcTex.Terrain(f.Sim, f.Earth);
        var noise = ProcTex.Noise;
        AddChild(Sky);
        Planet.Set("terrain", terrain);
        Planet.Set("clouds", noise);
        AddChild(Planet);
        for (int i = 0; i < 2; i++)
        {
            var r = new ShaderRect("ridge", "Ridge" + i);
            r.Set("terrain", terrain);
            r.Set("noise", noise);
            r.Set("sink", RidgeLayers[i].Sink);
            r.Set("height_px", RidgeLayers[i].Height);
            r.Set("width_px", RidgeLayers[i].Width);
            r.Set("far_m", RidgeLayers[i].Far);
            ridges[i] = r;
            AddChild(r);
        }
        CloudBack.Set("noise", noise);
        AddChild(CloudBack);
        AddChild(Terrain);
        AddChild(Pad);
    }

    /// <summary>Per-frame: sizes, handoff fades by camera altitude (visual.md §4) and redraws.</summary>
    public void Refresh()
    {
        var size = f.Screen;
        var env = f.Env;
        double k = env.Scale, h = env.CamAlt, H = f.Earth.ScaleHeight;
        double globe = env.Globe;
        foreach (var r in new[] { Sky, Planet, CloudBack }) r.Fit(size);
        Planet.Visible = f.Earth.Radius * f.View.Scale < 4e6;
        double camLon = Math.Atan2(f.View.Camera.Y, f.View.Camera.X) - f.Earth.Rotation * f.RenderTime;
        for (int i = 0; i < 2; i++)
        {
            var r = ridges[i];
            r.Fit(size);
            double fade = (1 - Gfx.Smooth(1500 * k * (1 + i), 6000 * k * (1 + i), h)) * (1 - globe);
            // Above a closed deck the far mountains sink into the sea of cloud.
            fade *= 1 - Gfx.Smooth(0.6, 0.9, env.W.Cover) * Gfx.Smooth(env.CloudTop - 100 * k, env.CloudTop + 300 * k, h);
            r.Visible = fade > 0.01;
            r.Set("fade", fade);
            r.Set("base_lon", (float)Math.IEEERemainder(camLon * RidgeLayers[i].Scroll + i * 2.1, Math.Tau));
        }
        double cloudFade = (1 - Gfx.Smooth(4 * H, 8 * H, h)) * (1 - globe);
        CloudBack.Visible = cloudFade > 0.01 && env.W.Cover > 0.01;
        CloudBack.Set("fade", cloudFade);
        Terrain.QueueRedraw();
        Pad.QueueRedraw();
        Front.Refresh(cloudFade);
    }
}

/// <summary>Near terrain from Simulation.SurfaceAt with level of detail: the visible arc only, about one vertex
/// per 5 px. Ground is a strip down to a fixed depth; water fills from sea level down to the seabed.</summary>
public partial class TerrainLayer : Node2D
{
    readonly Flight f;
    readonly Node2D water = new() { Name = "Water" };
    readonly ShaderMaterial groundMat, waterMat;
    public TerrainLayer(Flight f)
    {
        this.f = f;
        Name = "Terrain";
        groundMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/ground.gdshader") };
        waterMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        groundMat.SetShaderParameter("noise", ProcTex.Noise);
        waterMat.SetShaderParameter("noise", ProcTex.Noise);
        Material = groundMat;
        water.Material = waterMat;
        water.Draw += DrawWater;
    }

    public override void _Ready() => AddChild(water);

    // Samples shared by ground and water for this frame.
    Vector2[] surf = Array.Empty<Vector2>(), sea = Array.Empty<Vector2>(), lower = Array.Empty<Vector2>();
    Vector2[] uvTop = Array.Empty<Vector2>(), uvLow = Array.Empty<Vector2>(), uvSea = Array.Empty<Vector2>(), uvBed = Array.Empty<Vector2>();
    bool[] wet = Array.Empty<bool>();
    int count;

    public override void _Draw()
    {
        var v = f.View;
        double globe = f.Env.Globe;
        count = 0;
        if (globe > 0.995) { water.QueueRedraw(); return; }
        groundMat.SetShaderParameter("fade", 1 - globe);
        waterMat.SetShaderParameter("fade", 1 - globe);
        double R = f.Earth.Radius, r = v.Camera.Length;
        double D = f.Screen.Length() * 0.5 / v.Scale + 50;
        double cosA = (R * R + r * r - D * D) / (2 * R * r);
        if (cosA > 1) { water.QueueRedraw(); return; }
        double alpha = cosA < -1 ? Math.PI : Math.Acos(cosA);
        double centre = Math.Atan2(v.Camera.Y, v.Camera.X);
        double rot = f.Earth.Rotation * f.RenderTime;
        bool full = alpha >= Math.PI - 1e-9;
        double arcPx = 2 * alpha * R * v.Scale;
        int n = (int)Math.Clamp(arcPx / 5, 48, 1800);
        double a0 = full ? 0 : centre - alpha, a1 = full ? Math.Tau : centre + alpha;
        double band = full ? R * 0.98 : Math.Clamp(D * 2.5, 2000, R * 0.98);
        Ensure(n + 1);
        count = n + 1;
        double sCam = (Math.IEEERemainder(centre - rot, Math.Tau) + Math.PI) * R;
        double sWrap = sCam % Env.TexturePeriod;
        for (int i = 0; i <= n; i++)
        {
            double th = a0 + (a1 - a0) * i / n;
            var d = Gfx.Dir(th);
            var s = f.Sim.SurfaceAt(th - rot);
            double hgt = s.Water ? -s.Depth : s.Elevation;
            surf[i] = v.ToScreen(d * (R + hgt));
            lower[i] = v.ToScreen(d * (R + hgt - band));
            sea[i] = v.ToScreen(d * R);
            wet[i] = s.Water;
            // Along-track metres relative to the camera, wrapped like the shaders' noise.
            float along = (float)(sWrap + Math.IEEERemainder(th - centre, Math.Tau) * R);
            uvTop[i] = new Vector2(along, 0);
            uvLow[i] = new Vector2(along, (float)band);
            uvSea[i] = new Vector2(along, 0);
            uvBed[i] = new Vector2(along, (float)Math.Max(0, -hgt));
        }
        Gfx.StripUV(this, surf[..count], lower[..count], uvTop[..count], uvLow[..count]);
        water.QueueRedraw();
    }

    void DrawWater()
    {
        // Contiguous wet runs: a strip from sea level down to the seabed.
        int i = 0;
        while (i < count)
        {
            if (!wet[i]) { i++; continue; }
            int j = i;
            while (j + 1 < count && wet[j + 1]) j++;
            int from = Math.Max(0, i - 1), to = Math.Min(count - 1, j + 1);
            if (to > from)
                Gfx.StripUV(water, sea[from..(to + 1)], surf[from..(to + 1)], uvSea[from..(to + 1)], uvBed[from..(to + 1)]);
            i = j + 1;
        }
    }

    void Ensure(int n)
    {
        if (surf.Length >= n) return;
        surf = new Vector2[n]; sea = new Vector2[n]; lower = new Vector2[n];
        uvTop = new Vector2[n]; uvLow = new Vector2[n]; uvSea = new Vector2[n]; uvBed = new Vector2[n];
        wet = new bool[n];
    }
}

/// <summary>Launch pad, flame trench and service tower, lit by the shared sun and ambient.</summary>
public partial class PadLayer : Node2D
{
    readonly Flight f;
    readonly double padHalf, towerHeight;
    public PadLayer(Flight f)
    {
        this.f = f;
        Name = "Pad";
        double half = 1, top = 0, bottom = 0;
        foreach (var n in f.Design.Nodes)
        {
            half = Math.Max(half, Math.Abs(n.Position.Y) + n.Part.Width / 2);
            top = Math.Max(top, n.Position.X + n.Part.Height / 2);
            bottom = Math.Min(bottom, n.Position.X - n.Part.Height / 2);
        }
        padHalf = half;
        towerHeight = top - bottom + 4;
    }

    public double HalfWidth => padHalf;
    double Apron => Math.Max(14, padHalf * 4 + 8);
    double Trench => padHalf * 0.9;
    double Floor => -Math.Max(3.5, padHalf * 1.4);
    /// <summary>Height of the deflector's apex above the surface: the lowest point the exhaust reaches in the trench.</summary>
    double Apex => Floor + Math.Min(Trench * 0.9, -Floor * 0.6);

    /// <summary>Height (m, above the planet radius) of the first solid surface straight below a world point at the pad:
    /// the deflector apex over the trench, the deck beside it. Null away from the pad.</summary>
    public double? SurfaceBelow(Vec p)
    {
        double R = f.Earth.Radius;
        var up = Gfx.Dir(f.Earth.Rotation * f.RenderTime);
        double along = (p - up * R).Dot(up.Tangent);
        if (Math.Abs(along) < Trench) return Apex;
        if (Math.Abs(along) < Apron) return 0;
        return null;
    }

    public override void _Draw()
    {
        var v = f.View;
        double R = f.Earth.Radius;
        double th = f.Earth.Rotation * f.RenderTime; // launch site longitude 0, planet-fixed
        var up = Gfx.Dir(th); var side = up.Tangent;
        var basePt = up * R;
        if ((basePt - v.Camera).Length * v.Scale > f.Screen.Length() * 3 || v.Scale < 0.05) return;
        var env = f.Env;
        double mu = up.Dot(env.Sun);
        var glow = f.PadGlow;
        Color Lit(Color c, double facing = 1)
        {
            var l = env.Ambient * 1.5f + env.SunColor * (float)(Math.Max(0, mu) * facing) + glow;
            return new Color(c.R * l.R, c.G * l.G, c.B * l.B, c.A);
        }
        Vector2 P(double along, double height) => v.ToScreen(basePt + side * along + up * height);
        double w = Apron;
        // The pad is cut into the ground (visual.md §4): the deck is flush with the surface, and the cross-section
        // shows its foundation, the flame trench under the vehicle with its deflector, and the mount blocks.
        void Quad(double a0, double h0, double a1, double h1, Color c) => Gfx.Fan(this, new[] { P(a0, h0), P(a1, h0), P(a1, h1), P(a0, h1) }, c);
        var concrete = new Color(0.55f, 0.55f, 0.53f);
        double trench = Trench, floor = Floor, deck = -0.7, footing = floor - 1.0;
        // Foundation block with a slightly wider footing; the cut face is lit by the ambient only.
        Quad(-w + 1.5, deck, w - 1.5, footing, Lit(concrete * 0.42f, 0.1));
        Quad(-w + 0.8, footing + 0.5, w - 0.8, footing, Lit(concrete * 0.34f, 0.05));
        // Formwork joints on the cut face.
        float jw = (float)Math.Clamp(v.Scale * 0.05, 1, 2);
        for (double x = -w + 4; x < w - 2; x += 4)
            if (Math.Abs(x) > trench + 0.5) DrawLine(P(x, deck), P(x, footing + 0.5), Lit(concrete * 0.28f, 0.05), jw, true);
        // Deck slab: the lit top surface and its edge.
        Quad(-w, 0.02, w, deck, Lit(concrete * 0.85f, 0.6));
        Quad(-w, 0.02, w, -0.12, Lit(concrete * 1.15f));
        // Flame trench: a dark open channel with concrete walls and a wedge deflector splitting the exhaust.
        Quad(-trench, 0.03, trench, floor, Lit(new Color(0.05f, 0.05f, 0.055f), 0.1));
        Quad(-trench - 0.5, 0.03, -trench, floor, Lit(concrete * 0.75f, 0.3));
        Quad(trench, 0.03, trench + 0.5, floor, Lit(concrete * 0.75f, 0.3));
        Gfx.Fan(this, new[] { P(-trench, floor), P(trench, floor), P(0, Apex) }, Lit(new Color(0.42f, 0.4f, 0.38f), 0.5));
        // Mount blocks either side of the vehicle, and hold-down arms reaching to its base.
        foreach (int sgn in new[] { -1, 1 })
        {
            double m = sgn * (trench + 0.5);
            Quad(m, 1.1, m + sgn * 1.4, 0.02, Lit(concrete * 0.95f, 0.8));
            Quad(m + sgn * 1.4, 1.1, m, 0.85, Lit(concrete * 1.1f));
        }
        // Service tower to the left of the rocket: two legs, cross bracing, a swing arm and a beacon.
        double x0 = -(padHalf + 3.5), x1 = x0 - 2.2;
        float lw = (float)Math.Clamp(v.Scale * 0.18, 1, 4);
        double sideLit = Math.Max(0, side.Dot(env.Sun));
        var steel = Lit(new Color(0.62f, 0.24f, 0.16f), 0.6 + 0.4 * sideLit);
        var steelDark = Lit(new Color(0.4f, 0.16f, 0.12f), 0.4);
        DrawLine(P(x0, 0), P(x0, towerHeight), steel, lw, true);
        DrawLine(P(x1, 0), P(x1, towerHeight), steelDark, lw, true);
        for (double y = 0; y < towerHeight - 1; y += 2.2)
        {
            DrawLine(P(x0, y), P(x1, y + 2.2), steelDark, lw * 0.6f, true);
            DrawLine(P(x1, y), P(x0, y + 2.2), steelDark, lw * 0.6f, true);
            DrawLine(P(x0, y), P(x1, y), steel, lw * 0.5f, true);
        }
        DrawLine(P(x1, towerHeight), P(x0, towerHeight), steel, lw, true);
        double arm = f.Launched ? 0.4 : 1;
        DrawLine(P(x0, towerHeight * 0.7), P(x0 + 3.4 * arm, towerHeight * 0.7), steel, lw, true);
        // Beacon: HDR red at night so it blooms; a dull lamp by day.
        float blink = (float)(0.5 + 0.5 * Math.Sin(Time.GetTicksMsec() / 1000.0 * 3));
        var beacon = env.Night > 0.3 ? new Color(3f, 0.4f, 0.3f) * blink : Lit(new Color(0.9f, 0.9f, 0.9f));
        Gfx.Fan(this, Gfx.Circle(P(x1 + 1.1, towerHeight + 0.8), (float)Math.Max(2, v.Scale * 0.35), 10), beacon);
        // Floodlights at night.
        if (env.Night > 0.2)
            foreach (double x in new[] { -w + 1, w - 1 })
                Gfx.Fan(this, Gfx.Circle(P(x, 1.2), (float)Math.Max(1.5, v.Scale * 0.25), 8), new Color(2.4f, 2.2f, 1.8f) * (float)env.Night);
    }
}

/// <summary>Layers in front of the vessels: the front cloud deck, the weather overlay and lightning bolts.</summary>
public partial class FrontLayer : Node2D
{
    readonly Flight f;
    public readonly ShaderRect Cloud, Weather;
    public FrontLayer(Flight f)
    {
        this.f = f;
        Name = "Front";
        Cloud = new ShaderRect("cloud", "CloudFront");
        Cloud.Set("front", true);
        Cloud.Set("noise", ProcTex.Noise);
        Weather = new ShaderRect("weather", "Weather");
    }

    public override void _Ready()
    {
        AddChild(Cloud);
        AddChild(Weather);
    }

    public void Refresh(double cloudFade)
    {
        Cloud.Fit(f.Screen);
        Weather.Fit(f.Screen);
        Cloud.Visible = cloudFade > 0.01 && f.Env.W.Cover > 0.01;
        Cloud.Set("fade", cloudFade);
        var w = f.Env.W;
        Weather.Visible = (w.Rain > 0 || w.Fog > 0 || w.Lightning > 0) && f.Env.Globe < 0.99;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var env = f.Env;
        if (env.BoltAge > 0.22 || f.Env.Globe > 0.9) return;
        // Branching bolt from the cloud base to the ground, HDR so it blooms.
        var rng = new Random((int)(env.BoltAt.X * 7 + env.BoltAt.Y));
        var v = f.View;
        var up = env.BoltAt / env.BoltAt.Length;
        var side = up.Tangent;
        double len = env.CloudBase;
        var p = env.BoltAt;
        float a = (float)(1 - env.BoltAge / 0.22);
        var col = new Color(2.6f, 2.8f, 3.6f) * a;
        float width = (float)Math.Clamp(v.Scale * 6, 1.5, 5);
        for (int i = 0; i < 14; i++)
        {
            var next = p - up * (len / 14) + side * ((rng.NextDouble() - 0.5) * len * 0.12);
            DrawLine(v.ToScreen(p), v.ToScreen(next), col, width, true);
            if (rng.NextDouble() < 0.25)
            {
                var branch = next - up * (len / 20) + side * ((rng.NextDouble() - 0.5) * len * 0.2);
                DrawLine(v.ToScreen(next), v.ToScreen(branch), col * 0.6f, width * 0.6f, true);
            }
            p = next;
        }
    }
}
