using System;
using System.Collections.Generic;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Sky, stars, parallax haze, atmosphere rim, LOD terrain, day/night, launch pad and clouds.</summary>
public partial class WorldLayer : Node2D
{
    readonly Flight f;
    public readonly CloudFront Front;
    readonly Vector2[] stars;
    readonly float[] starSize;
    readonly double padHalf, towerHeight;

    static readonly Color DaySky = new(0.36f, 0.6f, 0.92f), DayHorizon = new(0.7f, 0.84f, 0.97f);
    static readonly Color NightSky = new(0.02f, 0.03f, 0.07f), NightHorizon = new(0.06f, 0.08f, 0.15f);
    static readonly Color Space = new(0.006f, 0.008f, 0.02f);
    static readonly Color Grass = new(0.32f, 0.52f, 0.28f), Soil = new(0.42f, 0.32f, 0.22f), Rock = new(0.3f, 0.28f, 0.27f), Deep = new(0.18f, 0.16f, 0.17f);

    public WorldLayer(Flight f)
    {
        this.f = f;
        Front = new CloudFront(this);
        var rng = new Random(9);
        stars = new Vector2[500]; starSize = new float[500];
        for (int i = 0; i < stars.Length; i++)
        {
            stars[i] = new Vector2((float)(rng.NextDouble() * 2 - 1), (float)(rng.NextDouble() * 2 - 1));
            starSize[i] = (float)(0.6 + Math.Pow(rng.NextDouble(), 6) * 2.2);
        }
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

    public double Daylight(Vec dir) => Gfx.Smooth(-0.14, 0.18, dir.X / Math.Max(1e-9, dir.Length)); // Sun is the fixed +X direction

    public (Color Top, Color Horizon, double Bright) SkyColors()
    {
        var v = f.View;
        double h = v.Camera.Length - f.Earth.Radius;
        double atmo = f.Earth.AtmosphereHeight;
        double thin = Gfx.Smooth(0, atmo * 0.7, h);
        var focus = f.FocusPose?.Pos ?? v.Camera;
        double light = Daylight(focus);
        double sunset = Math.Max(0, 1 - Math.Abs(focus.X / focus.Length) / 0.22) * (1 - thin);
        var top = Gfx.Mix(Gfx.Mix(NightSky, DaySky, light), Space, thin);
        var horizon = Gfx.Mix(Gfx.Mix(NightHorizon, DayHorizon, light), Space, Math.Pow(thin, 0.7));
        horizon = Gfx.Mix(horizon, new Color(0.98f, 0.55f, 0.3f), sunset * 0.6);
        // Overcast weather greys the lower sky a little.
        double cloud = Math.Max(0, f.Weather - 0.6) * 1.2 * (1 - thin);
        horizon = Gfx.Mix(horizon, new Color(0.62f, 0.66f, 0.7f) * (float)(0.4 + 0.6 * light), cloud * 0.5);
        double m = f.Cam.MapFactor;
        top = Gfx.Mix(top, Space, m); horizon = Gfx.Mix(horizon, Space, m);
        return (top, horizon, (1 - thin) * light * (1 - m));
    }

    public override void _Draw()
    {
        var v = f.View;
        var size = f.Screen;
        var (top, horizon, bright) = SkyColors();
        DrawPolygon(new[] { Vector2.Zero, new Vector2(size.X, 0), size, new Vector2(0, size.Y) }, new[] { top, top, horizon, horizon });
        DrawStars(v, size, bright);
        DrawHaze(v, size, bright);
        if (f.Cam.MapFactor > 0.001) DrawAtmosphere(v);
        DrawPlanet(v, size);
        DrawPad(v);
        DrawClouds(this, v, size, back: true);
    }

    void DrawStars(View v, Vector2 size, double bright)
    {
        float alpha = (float)Math.Clamp(1 - bright * 1.6, 0, 1);
        if (alpha <= 0.01) return;
        float r = size.Length() * 0.6f;
        float rot = (float)(-v.Up);
        var c = size / 2;
        for (int i = 0; i < stars.Length; i++)
        {
            var p = c + stars[i].Rotated(rot) * r;
            if (p.X < -2 || p.Y < -2 || p.X > size.X + 2 || p.Y > size.Y + 2) continue;
            float tw = 0.75f + 0.25f * Mathf.Sin((float)(f.RenderTime * 0.0 + i * 1.7));
            DrawRect(new Rect2(p, new Vector2(starSize[i], starSize[i])), new Color(1, 1, 1, alpha * tw * 0.85f));
        }
    }

    /// <summary>Two distant cloud bands with weak parallax: they slide by a small fraction of the
    /// camera's ground-track and altitude change, giving a sense of speed near the ground.</summary>
    void DrawHaze(View v, Vector2 size, double bright)
    {
        double h = v.Camera.Length - f.Earth.Radius;
        double fade = (1 - Gfx.Smooth(2000, 22000, h)) * (1 - f.Cam.MapFactor);
        if (fade <= 0.01) return;
        double lon = Math.Atan2(v.Camera.Y, v.Camera.X) - f.Earth.Rotation * f.RenderTime;
        double track = lon * f.Earth.Radius;
        var tex = Gfx.Soft;
        double[] factor = { 0.012, 0.03 };
        for (int layer = 0; layer < 2; layer++)
        {
            float spacing = 260 + layer * 140;
            double shift = track * factor[layer] * 0.06 * 40;
            float baseY = (float)(size.Y * (0.72 - layer * 0.12) + h * factor[layer] * 0.08);
            float light = (float)(0.55 + 0.45 * bright);
            var col = new Color(light, light, light * 1.02f, (float)(0.22 * fade * (0.6 + f.Weather * 0.6)));
            int count = (int)(size.X / spacing) + 3;
            double start = Math.Floor(shift / spacing);
            for (int i = -1; i < count; i++)
            {
                double k = start + i;
                uint hsh = Hash((int)k, layer + 40);
                float x = (float)(k * spacing - shift) + (hsh % 97) - 40;
                float w = 260 + (hsh % 220) + layer * 120, hh = 40 + (hsh / 7 % 50);
                float y = baseY + (hsh / 13 % 30) - 15;
                DrawTextureRect(tex, new Rect2(x - w / 2, y - hh / 2, w, hh), false, col);
            }
        }
    }

    void DrawAtmosphere(View v)
    {
        double R = f.Earth.Radius, H = f.Earth.AtmosphereHeight;
        int n = 160;
        var outer = new Vector2[n + 1]; var inner = new Vector2[n + 1];
        var oc = new Color[n + 1]; var ic = new Color[n + 1];
        float a = (float)(0.45 * f.Cam.MapFactor);
        for (int i = 0; i <= n; i++)
        {
            double th = Math.Tau * i / n;
            var d = Gfx.Dir(th);
            outer[i] = v.ToScreen(d * (R + H)); inner[i] = v.ToScreen(d * R);
            double light = Daylight(d);
            ic[i] = new Color(0.35f, 0.6f, 1f, a * (float)(0.25 + 0.75 * light));
            oc[i] = new Color(0.35f, 0.6f, 1f, 0);
        }
        Gfx.Strip(this, outer, inner, oc, ic);
    }

    /// <summary>Terrain from Simulation.TerrainHeight with level of detail: only the visible arc is sampled,
    /// at about one vertex per 5 px, so slopes are visible up close and the planet is a circle from afar.</summary>
    void DrawPlanet(View v, Vector2 size)
    {
        double R = f.Earth.Radius, r = v.Camera.Length;
        double D = size.Length() * 0.5 / v.Scale + 50; // metres from camera to screen corner (+margin)
        double cosA = (R * R + r * r - D * D) / (2 * R * r);
        if (cosA > 1) return; // surface not on screen
        double alpha = cosA < -1 ? Math.PI : Math.Acos(cosA);
        double centre = Math.Atan2(v.Camera.Y, v.Camera.X);
        double rot = f.Earth.Rotation * f.RenderTime;
        bool full = alpha >= Math.PI - 1e-9;
        double arcPx = 2 * alpha * R * v.Scale;
        int n = (int)Math.Clamp(arcPx / 5, 48, 1800);
        double a0 = full ? 0 : centre - alpha, a1 = full ? Math.Tau : centre + alpha;
        var surf = new Vector2[n + 1];
        var dirs = new Vec[n + 1];
        var heights = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double th = a0 + (a1 - a0) * i / n;
            var d = Gfx.Dir(th);
            double hgt = f.Sim.TerrainHeight(th - rot);
            dirs[i] = d; heights[i] = hgt;
            surf[i] = v.ToScreen(d * (R + hgt));
        }
        // Layer bands (grass → soil → rock → deep) in metres below the surface, visible when zoomed in.
        double[] depth = { 0, 3, 40, 400, Math.Max(2000, D * 2.5) };
        Color[] colors = { Grass, Soil, Rock, Deep };
        double minBand = 1.5 / v.Scale;
        var colA = new Color[n + 1]; var colB = new Color[n + 1];
        Vector2[] upper = surf;
        for (int band = 0; band < 4; band++)
        {
            double d1 = depth[band + 1];
            if (band < 3 && d1 - depth[band] < minBand && band > 0) continue;
            bool last = band == 3 || full;
            if (full) d1 = R; // whole planet: one disc
            var lower = new Vector2[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double rr = Math.Max(0, R + heights[i] - d1);
                lower[i] = v.ToScreen(dirs[i] * rr);
                double light = Daylight(dirs[i]);
                var baseCol = full ? Gfx.Mix(Grass, Soil, 0.35) : colors[band];
                var day = baseCol; var night = baseCol * 0.16f; night.A = 1;
                colA[i] = Gfx.Mix(night, day, light);
                colB[i] = colA[i];
            }
            Gfx.Strip(this, upper, lower, colA, colB);
            upper = lower;
            if (last) break;
        }
    }

    void DrawPad(View v)
    {
        double R = f.Earth.Radius;
        double th = f.Earth.Rotation * f.RenderTime; // launch site longitude 0, planet-fixed
        var up = Gfx.Dir(th); var side = up.Tangent;
        var basePt = up * R;
        if ((basePt - v.Camera).Length * v.Scale > f.Screen.Length() * 3 || v.Scale < 0.05) return;
        double light = Daylight(up);
        Color Lit(Color c) { var k = (float)(0.2 + 0.8 * light); return new Color(c.R * k, c.G * k, c.B * k, c.A); }
        Vector2 P(double along, double height) => v.ToScreen(basePt + side * along + up * height);
        double w = Math.Max(14, padHalf * 4 + 8);
        Gfx.Fan(this, new[] { P(-w, 0.01), P(w, 0.01), P(w - 2, -3), P(-w + 2, -3) }, Lit(new Color(0.55f, 0.55f, 0.56f)));
        Gfx.Fan(this, new[] { P(-padHalf * 0.8, 0.02), P(padHalf * 0.8, 0.02), P(padHalf * 0.8, -2.6), P(-padHalf * 0.8, -2.6) }, Lit(new Color(0.16f, 0.16f, 0.18f)));
        // Service tower to the left of the rocket.
        double x0 = -(padHalf + 3.5), x1 = x0 - 2.2;
        var steel = Lit(new Color(0.75f, 0.3f, 0.2f));
        float lw = (float)Math.Clamp(v.Scale * 0.18, 1, 4);
        DrawLine(P(x0, 0), P(x0, towerHeight), steel, lw, true);
        DrawLine(P(x1, 0), P(x1, towerHeight), steel, lw, true);
        for (double y = 0; y < towerHeight - 1; y += 2.2)
        {
            DrawLine(P(x0, y), P(x1, y + 2.2), steel, lw * 0.6f, true);
            DrawLine(P(x1, y), P(x0, y + 2.2), steel, lw * 0.6f, true);
        }
        DrawLine(P(x1, towerHeight), P(x0, towerHeight), steel, lw, true);
        // Swing arm (retracts once the vehicle lifts off).
        double arm = f.Launched ? 0.4 : 1;
        DrawLine(P(x0, towerHeight * 0.7), P(x0 + (3.4 + padHalf * 0) * arm, towerHeight * 0.7), steel, lw, true);
        Gfx.Fan(this, Gfx.Circle(P(x1 + 1.1, towerHeight + 0.8), (float)Math.Max(2, v.Scale * 0.35), 10), (light < 0.4 ? new Color(1, 0.2f, 0.15f) : Lit(new Color(0.9f, 0.9f, 0.9f))));
    }

    // ------------- clouds -------------
    static uint Hash(int a, int b)
    {
        unchecked
        {
            uint h = (uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u;
            h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
            return h;
        }
    }

    public static readonly double[] CloudAltitude = { 1600, 3800, 7500 };

    /// <summary>Planet-fixed clouds in three layers, drifting slowly. Coverage changes with Flight.Weather
    /// and with longitude (visual only, the simulation has no wind).</summary>
    public void DrawClouds(CanvasItem target, View v, Vector2 size, bool back)
    {
        double R = f.Earth.Radius;
        double camH = v.Camera.Length - R;
        double D = size.Length() * 0.5 / v.Scale;
        double rot = f.Earth.Rotation * f.RenderTime;
        double centre = Math.Atan2(v.Camera.Y, v.Camera.X);
        var tex = Gfx.Soft;
        double light = Daylight(f.FocusPose?.Pos ?? v.Camera);
        for (int layer = 0; layer < 3; layer++)
        {
            // Layers 0 and 2 render behind vessels, layer 1 in front, for depth.
            if ((layer == 1) == back) continue;
            double alt = CloudAltitude[layer];
            double rr = R + alt;
            if (Math.Abs(rr - v.Camera.Length) > D + 4000) continue;
            double cell = 2600 + layer * 900;
            double puffPx = 600 * v.Scale;
            if (puffPx < 2) continue;
            double drift = f.RenderTime * (4 + layer * 3) / rr;
            double half = Math.Min(Math.PI, (D + 4000) / rr);
            double lonC = centre - rot - drift;
            int k0 = (int)Math.Floor((lonC - half) * rr / cell), k1 = (int)Math.Ceiling((lonC + half) * rr / cell);
            if (k1 - k0 > 400) continue;
            double coverage = 0.25 + 0.55 * f.Weather;
            for (int k = k0; k <= k1; k++)
            {
                uint h = Hash(k, layer * 131 + f.Earth.Seed);
                double local = 0.5 + 0.5 * Math.Sin(k * cell / rr * 9 + layer);
                if ((h % 1000) / 1000.0 > coverage * (0.6 + 0.6 * local)) continue;
                double lon = k * cell / rr + rot + drift + (h % 500) / 500.0 * cell * 0.5 / rr;
                var d = Gfx.Dir(lon);
                var cpos = d * (rr + ((h >> 9) % 600) - 300.0);
                var tang = d.Tangent;
                int puffs = 4 + (int)((h >> 3) % 5);
                double width = 900 + (h >> 11) % 1600;
                float grey = (float)(0.55 + 0.45 * light);
                float dark = (float)(1 - Math.Max(0, f.Weather - 0.55) * 0.9);
                var col = new Color(grey * dark, grey * dark, grey * dark * 1.02f, back ? 0.78f : 0.62f);
                for (int i = 0; i < puffs; i++)
                {
                    uint hp = Hash((int)h, i);
                    double along = (i / (double)(puffs - 1) - 0.5) * width;
                    double upOff = ((hp % 200) / 200.0 - 0.3) * 260;
                    double rad = 300 + (hp >> 8) % 380;
                    var c = v.ToScreen(cpos + tang * along + d * upOff);
                    float s = (float)(rad * v.Scale * 2);
                    if (c.X + s < 0 || c.Y + s < 0 || c.X - s > size.X || c.Y - s > size.Y) continue;
                    target.DrawTextureRect(tex, new Rect2(c.X - s / 2, c.Y - s / 2, s, s), false, col);
                }
            }
        }
    }
}

/// <summary>Cloud layer drawn in front of vessels, plus rain streaks in overcast weather.</summary>
public partial class CloudFront : Node2D
{
    readonly WorldLayer w;
    public CloudFront(WorldLayer w) { this.w = w; }
    public override void _Draw()
    {
        var f = (Flight)w.GetParent();
        w.DrawClouds(this, f.View, f.Screen, back: false);
        double h = f.View.Camera.Length - f.Earth.Radius;
        double rain = Gfx.Smooth(0.78, 0.95, f.Weather) * (1 - Gfx.Smooth(1200, 2200, h)) * (1 - f.Cam.MapFactor);
        if (rain < 0.02) return;
        var size = f.Screen;
        var rng = new Random((int)(f.RenderTime * 30));
        var c = new Color(0.75f, 0.8f, 0.9f, (float)(0.35 * rain));
        var down = new Vector2(0.18f, 1).Normalized() * 26;
        for (int i = 0; i < (int)(160 * rain); i++)
        {
            var p = new Vector2((float)rng.NextDouble() * size.X, (float)rng.NextDouble() * size.Y);
            DrawLine(p, p + down, c, 1.2f);
        }
    }
}
