using System;
using System.Collections.Generic;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Camera transform from simulation (double, metres, geocentric) to screen pixels.
/// Screen up is the world direction <see cref="Up"/>; screen right is Up rotated by +90°,
/// so the vehicle's local X points up and local Y points right, as in docs/architecture.md.
/// Only camera-relative values ever become float.
/// </summary>
public readonly struct View
{
    public readonly Vec Camera;
    public readonly double Scale;       // pixels per metre
    public readonly double Up;          // world angle shown as screen up
    public readonly Vector2 Center;     // screen pixel of the camera position
    readonly double cu, su;

    public View(Vec camera, double scale, double up, Vector2 center)
    {
        Camera = camera; Scale = scale; Up = up; Center = center;
        cu = Math.Cos(up); su = Math.Sin(up);
    }

    public Vector2 ToScreen(Vec world) => Offset(world.X - Camera.X, world.Y - Camera.Y);

    /// <summary>Project a camera-relative world offset.</summary>
    public Vector2 Offset(double dx, double dy)
    {
        double upc = dx * cu + dy * su;          // along Up
        double right = -dx * su + dy * cu;       // along Up.Tangent
        return new Vector2((float)(Center.X + right * Scale), (float)(Center.Y - upc * Scale));
    }

    public Vector2 Offset(Vec d) => Offset(d.X, d.Y);

    /// <summary>Screen rotation (radians, Godot convention: clockwise positive) of a world direction angle.</summary>
    public float ScreenAngle(double worldAngle) => (float)(worldAngle - Up - Math.PI / 2);

    public Vec ToWorld(Vector2 screen)
    {
        double right = (screen.X - Center.X) / Scale, upc = -(screen.Y - Center.Y) / Scale;
        return new Vec(Camera.X + upc * cu - right * su, Camera.Y + upc * su + right * cu);
    }
}

public static class Gfx
{
    public static Font Font { get; set; } = ThemeDB.FallbackFont;

    static readonly List<int> idx = new();

    /// <summary>Convex polygon without runtime triangulation (never fails on degenerate input).</summary>
    public static void Fan(CanvasItem ci, Vector2[] pts, Color color)
    {
        if (pts.Length < 3) return;
        var cols = new Color[pts.Length];
        Array.Fill(cols, color);
        Fan(ci, pts, cols);
    }

    public static void Fan(CanvasItem ci, Vector2[] pts, Color[] colors)
    {
        if (pts.Length < 3) return;
        idx.Clear();
        for (int i = 1; i + 1 < pts.Length; i++) { idx.Add(0); idx.Add(i); idx.Add(i + 1); }
        RenderingServer.CanvasItemAddTriangleArray(ci.GetCanvasItem(), idx.ToArray(), pts, colors);
    }

    /// <summary>Quad strip between two polylines of equal length (outer[i], inner[i]).</summary>
    public static void Strip(CanvasItem ci, Vector2[] outer, Vector2[] inner, Color[] outerCol, Color[] innerCol)
    {
        int n = Math.Min(outer.Length, inner.Length);
        if (n < 2) return;
        var pts = new Vector2[n * 2];
        var cols = new Color[n * 2];
        idx.Clear();
        for (int i = 0; i < n; i++)
        {
            pts[2 * i] = outer[i]; pts[2 * i + 1] = inner[i];
            cols[2 * i] = outerCol[i]; cols[2 * i + 1] = innerCol[i];
            if (i + 1 < n)
            {
                int a = 2 * i;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + 2);
                idx.Add(a + 1); idx.Add(a + 3); idx.Add(a + 2);
            }
        }
        RenderingServer.CanvasItemAddTriangleArray(ci.GetCanvasItem(), idx.ToArray(), pts, cols);
    }

    /// <summary>Quad strip with per-vertex UVs, for shader-drawn strips (terrain, water, plumes).</summary>
    public static void StripUV(CanvasItem ci, Vector2[] outer, Vector2[] inner, Vector2[] outerUv, Vector2[] innerUv, Color? color = null)
    {
        int n = Math.Min(outer.Length, inner.Length);
        if (n < 2) return;
        var pts = new Vector2[n * 2];
        var uvs = new Vector2[n * 2];
        var cols = new Color[n * 2];
        Array.Fill(cols, color ?? Colors.White);
        idx.Clear();
        for (int i = 0; i < n; i++)
        {
            pts[2 * i] = outer[i]; pts[2 * i + 1] = inner[i];
            uvs[2 * i] = outerUv[i]; uvs[2 * i + 1] = innerUv[i];
            if (i + 1 < n)
            {
                int a = 2 * i;
                idx.Add(a); idx.Add(a + 1); idx.Add(a + 2);
                idx.Add(a + 1); idx.Add(a + 3); idx.Add(a + 2);
            }
        }
        RenderingServer.CanvasItemAddTriangleArray(ci.GetCanvasItem(), idx.ToArray(), pts, cols, uvs);
    }

    /// <summary>Convex polygon with UVs.</summary>
    public static void FanUV(CanvasItem ci, Vector2[] pts, Vector2[] uvs, Color[] colors)
    {
        if (pts.Length < 3) return;
        idx.Clear();
        for (int i = 1; i + 1 < pts.Length; i++) { idx.Add(0); idx.Add(i); idx.Add(i + 1); }
        RenderingServer.CanvasItemAddTriangleArray(ci.GetCanvasItem(), idx.ToArray(), pts, colors, uvs);
    }

    public static Vector2[] Circle(Vector2 c, float r, int n = 24)
    {
        var p = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Tau * i / n;
            p[i] = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
        }
        return p;
    }

    public static void Disc(CanvasItem ci, Vector2 c, float r, Color col, int n = 24) => Fan(ci, Circle(c, r, n), col);

    public static void Text(CanvasItem ci, Vector2 pos, string text, int size, Color col, HorizontalAlignment align = HorizontalAlignment.Left, float width = -1)
    {
        if (align != HorizontalAlignment.Left && width < 0) { width = 400; pos.X -= align == HorizontalAlignment.Center ? 200 : 400; }
        ci.DrawString(Font, pos, text, align, width, size, col);
    }

    public static void OutlinedText(CanvasItem ci, Vector2 pos, string text, int size, Color col, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        float width = -1;
        if (align != HorizontalAlignment.Left) { width = 400; pos.X -= align == HorizontalAlignment.Center ? 200 : 400; }
        ci.DrawStringOutline(Font, pos, text, align, width, size, 4, new Color(0, 0, 0, col.A * .7f));
        ci.DrawString(Font, pos, text, align, width, size, col);
    }

    /// <summary>Soft radial sprite used for particles and clouds.</summary>
    static Texture2D? soft;
    public static Texture2D Soft
    {
        get
        {
            if (soft != null) return soft;
            const int n = 64;
            var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + .5f) / n * 2 - 1, dy = (y + .5f) / n * 2 - 1;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp(1 - d, 0, 1);
                    a = a * a * (3 - 2 * a);
                    img.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            soft = ImageTexture.CreateFromImage(img);
            return soft;
        }
    }

    public static double Smooth(double e0, double e1, double x)
    {
        double t = Math.Clamp((x - e0) / (e1 - e0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    public static double WrapAngle(double a) => Math.IEEERemainder(a, Math.Tau);
    public static double LerpAngle(double a, double b, double t) => a + WrapAngle(b - a) * t;
    public static Vec Lerp(Vec a, Vec b, double t) => a + (b - a) * t;
    public static Vec Dir(double angle) => new(Math.Cos(angle), Math.Sin(angle));
    public static Color Mix(Color a, Color b, double t) => a.Lerp(b, (float)Math.Clamp(t, 0, 1));
}
