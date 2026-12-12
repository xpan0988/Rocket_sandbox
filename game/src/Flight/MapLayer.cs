using System;
using System.Collections.Generic;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Map-style overlays that fade in with the camera's MapFactor: predicted path, apsides,
/// impact point and vessel icons. Points come from Simulation.Predict (geocentric, inertial).</summary>
public partial class MapLayer : Node2D
{
    readonly Flight f;
    static readonly Color PathColor = new(0.35f, 0.85f, 1f);
    public MapLayer(Flight f) { this.f = f; }

    public override void _Draw()
    {
        var v = f.View;
        float m = (float)f.Cam.MapFactor;
        // Vessel icons whenever a vessel is too small to see.
        foreach (var pose in f.Poses.Values)
        {
            double px = pose.Length * v.Scale;
            if (px >= 4) continue;
            bool focus = pose.Id == f.Curr.Focus;
            var c = v.ToScreen(pose.Pos);
            float a = v.ScreenAngle(pose.Angle);
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            var side = new Vector2(-dir.Y, dir.X);
            float sz = focus ? 11 : 7;
            var col = focus ? UiKit.Accent : new Color(0.75f, 0.8f, 0.9f, 0.85f);
            Gfx.Fan(this, new[] { c + dir * sz, c - dir * sz * 0.7f + side * sz * 0.6f, c - dir * sz * 0.3f }, col);
            Gfx.Fan(this, new[] { c + dir * sz, c - dir * sz * 0.3f, c - dir * sz * 0.7f - side * sz * 0.6f }, col);
            if (!focus && m > 0.3f) Gfx.OutlinedText(this, c + new Vector2(10, -6), $"#{pose.Id}", 13, new Color(col, m));
        }
        if (m < 0.02f) return;

        // Launch site marker
        var site = v.ToScreen(Gfx.Dir(f.Earth.Rotation * f.RenderTime) * f.Earth.Radius);
        DrawCircle(site, 4, new Color(1, 1, 1, 0.6f * m));

        var s = f.FocusState;
        if (f.Path is { } path && path.Points.Count > 1 && s != null)
        {
            var pts = new List<Vector2>(path.Points.Count + 1);
            // Start the line at the interpolated vessel so it does not lag the icon between predictions.
            if (f.FocusPose is { } fp) pts.Add(v.ToScreen(fp.Pos));
            foreach (var p in path.Points) pts.Add(v.ToScreen(p));
            var col = new Color(PathColor, 0.9f * m);
            DrawPolyline(pts.ToArray(), col, 2.2f, true);
            if (path.Impact)
            {
                var hit = pts[^1];
                var red = new Color(1, 0.35f, 0.3f, m);
                DrawLine(hit + new Vector2(-8, -8), hit + new Vector2(8, 8), red, 3);
                DrawLine(hit + new Vector2(-8, 8), hit + new Vector2(8, -8), red, 3);
                Gfx.OutlinedText(this, hit + new Vector2(12, 18), "预计撞击", 15, red);
            }
            if (path.Truncated) Gfx.OutlinedText(this, pts[^1] + new Vector2(10, 0), "…", 18, col);
        }
        if (s != null && !s.Landed)
        {
            var o = s.Orbit;
            if (o.ApoapsisPosition is { } ap)
                Marker(v, ap, "远地点", o.Apoapsis ?? 0, o.ToApoapsis, new Color(0.4f, 0.75f, 1f, m));
            if (o.PeriapsisPosition.Length > 1)
                Marker(v, o.PeriapsisPosition, "近地点", o.Periapsis, o.ToPeriapsis, new Color(1f, 0.75f, 0.35f, m));
        }
        // Atmosphere edge label
        if (m > 0.6f)
        {
            var edge = v.ToScreen(Gfx.Dir(v.Up - Math.PI * 0.3) * (f.Earth.Radius + f.Earth.AtmosphereHeight));
            Gfx.OutlinedText(this, edge + new Vector2(8, -4), $"大气层顶 {Fmt.Dist(f.Earth.AtmosphereHeight)}", 13, new Color(0.55f, 0.75f, 1f, 0.7f * m));
        }
    }

    void Marker(View v, Vec pos, string label, double height, double? eta, Color col)
    {
        var p = v.ToScreen(pos);
        Gfx.Fan(this, new[] { p + new Vector2(0, -9), p + new Vector2(8, 0), p + new Vector2(0, 9), p + new Vector2(-8, 0) }, col);
        string below = height < 0 ? "（地下）" : "";
        Gfx.OutlinedText(this, p + new Vector2(12, -4), $"{label} {Fmt.Dist(height)}{below}", 15, col);
        Gfx.OutlinedText(this, p + new Vector2(12, 14), eta is { } t ? $"还有 {Fmt.Time(t)}" : "", 13, col);
    }
}
