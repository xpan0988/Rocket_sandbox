using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Code-drawn part graphics shared by the workshop and flight. Shapes are in part-local
/// metres: X from -Height/2 (tail) to +Height/2 (head), Y from -Width/2 to +Width/2.</summary>
public static class PartArt
{
    public static readonly Color Outline = new(0.07f, 0.09f, 0.12f, 0.9f);
    public static readonly Color Hull = new(0.9f, 0.92f, 0.94f);
    public static readonly Color HullShade = new(0.72f, 0.76f, 0.8f);
    public static readonly Color Dark = new(0.22f, 0.25f, 0.3f);
    public static readonly Color Metal = new(0.42f, 0.45f, 0.5f);
    public static readonly Color Copper = new(0.72f, 0.44f, 0.26f);
    public static readonly Color Accent = new(0.85f, 0.33f, 0.17f);
    public static readonly Color Glass = new(0.3f, 0.62f, 0.85f);
    public static readonly Color Hazard = new(0.95f, 0.75f, 0.15f);

    public static Color KindColor(PartKind k) => k switch
    {
        PartKind.Pod => new Color(0.55f, 0.75f, 0.95f),
        PartKind.Tank => new Color(0.85f, 0.88f, 0.92f),
        PartKind.Engine => new Color(1f, 0.6f, 0.25f),
        PartKind.Separator => Hazard,
        PartKind.Fins => Accent,
        PartKind.Nose => new Color(0.9f, 0.9f, 0.95f),
        _ => Colors.White
    };

    /// <param name="p">Maps part-local (x, y) metres to screen pixels.</param>
    /// <param name="pxPerM">Approximate pixels per metre, for outline width and detail culling.</param>
    /// <param name="fuel">Remaining fuel fraction for tanks (0..1), or -1 to hide.</param>
    public static void Draw(CanvasItem ci, Definition d, Func<double, double, Vector2> p, double pxPerM, double fuel, Color tint)
    {
        double h = d.Height / 2, w = d.Width / 2;
        float line = (float)Math.Clamp(pxPerM * 0.06, 0.6, 2.2);
        bool detail = pxPerM * d.Width > 10;
        Color T(Color c) => new(c.R * tint.R, c.G * tint.G, c.B * tint.B, c.A * tint.A);
        Vector2[] Poly(params double[] xy)
        {
            var r = new Vector2[xy.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = p(xy[2 * i], xy[2 * i + 1]);
            return r;
        }
        void Fill(Vector2[] pts, Color c) => Gfx.Fan(ci, pts, T(c));
        void Edge(Vector2[] pts)
        {
            if (pxPerM * d.Width < 3) return;
            var closed = new Vector2[pts.Length + 1];
            Array.Copy(pts, closed, pts.Length);
            closed[^1] = pts[0];
            ci.DrawPolyline(closed, T(Outline), line, true);
        }

        switch (d.Kind)
        {
            case PartKind.Pod:
            {
                var body = Poly(-h, -w, -h, w, h * .35, w * .62, h, w * .28, h, -w * .28, h * .35, -w * .62);
                Fill(body, Hull);
                if (detail)
                {
                    Fill(Poly(-h, -w, -h, w, -h * .7, w * .96, -h * .7, -w * .96), HullShade);
                    Fill(Poly(h * .05, -w * .3, h * .05, w * .05, h * .45, w * .02, h * .45, -w * .25), Glass);
                    Fill(Poly(h * .55, w * .25, h * .55, w * .5, h * .25, w * .65, h * .25, w * .4), Dark);
                }
                Edge(body);
                break;
            }
            case PartKind.Tank:
            {
                var body = Poly(-h, -w, -h, w, h, w, h, -w);
                Fill(body, Hull);
                if (detail)
                {
                    double band = Math.Min(0.22, d.Height * .08);
                    Fill(Poly(h - band, -w, h - band, w, h, w, h, -w), Dark);
                    Fill(Poly(-h, -w, -h, w, -h + band, w, -h + band, -w), Dark);
                    Fill(Poly(-h, w * .55, -h, w, h, w, h, w * .55), HullShade);
                    if (fuel >= 0)
                    {
                        double top = -h + band + (2 * h - 2 * band) * Math.Clamp(fuel, 0, 1);
                        Fill(Poly(-h + band, -w * .82, -h + band, -w * .62, h - band, -w * .62, h - band, -w * .82), new Color(.15f, .18f, .22f));
                        if (fuel > 0) Fill(Poly(-h + band, -w * .82, -h + band, -w * .62, top, -w * .62, top, -w * .82), new Color(.35f, .8f, .45f));
                    }
                }
                Edge(body);
                break;
            }
            case PartKind.Engine:
            {
                bool vac = d.Vacuum > d.Sea * 1.25;
                double split = vac ? h * .25 : h * .1;
                var mount = Poly(split, -w * .8, split, w * .8, h, w * .7, h, -w * .7);
                Fill(mount, Dark);
                double throat = w * (vac ? .28 : .36), exit = w * (vac ? .98 : .82);
                var bell = Poly(-h, -exit, -h, exit, split, throat, split, -throat);
                Fill(bell, vac ? Copper : Metal);
                if (detail)
                {
                    Fill(Poly(-h, exit * .2, -h, exit, split, throat, split, throat * .3), new Color(1, 1, 1, .12f));
                    Fill(Poly(h * .8, -w * .4, h * .8, w * .4, h * .55, w * .4, h * .55, -w * .4), Metal);
                }
                Edge(mount); Edge(bell);
                break;
            }
            case PartKind.Separator:
            {
                var body = Poly(-h, -w, -h, w, h, w, h, -w);
                Fill(body, Dark);
                if (detail && d.Width > d.Height)
                {
                    int n = 6;
                    for (int i = 0; i < n; i += 2)
                    {
                        double y0 = -w + 2 * w * i / n, y1 = -w + 2 * w * (i + 1) / n;
                        Fill(Poly(-h * .6, y0, -h * .6, y1, h * .6, y1 + w * .1, h * .6, y0 + w * .1), Hazard);
                    }
                }
                else if (detail) Fill(Poly(-h * .7, -w * .5, -h * .7, w * .5, h * .7, w * .5, h * .7, -w * .5), Hazard);
                Edge(body);
                break;
            }
            case PartKind.Fins:
            {
                var body = Poly(-h, -w, -h, w, h * .2, w * .7, h, w * .15, h, -w * .15, h * .2, -w * .7);
                Fill(body, Accent);
                Edge(body);
                break;
            }
            case PartKind.Nose:
            {
                var pts = new double[2 * 12];
                for (int i = 0; i <= 5; i++)
                {
                    double t = i / 5.0, x = -h + 2 * h * t, r = w * Math.Sqrt(Math.Max(0, 1 - t * t * .96));
                    pts[2 * i] = x; pts[2 * i + 1] = r;
                    pts[2 * (11 - i)] = x; pts[2 * (11 - i) + 1] = -r;
                }
                var body = Poly(pts);
                Fill(body, Hull);
                if (detail) Fill(Poly(-h, -w, -h, w, -h + .15, w * .99, -h + .15, -w * .99), Accent);
                Edge(body);
                break;
            }
            default:
            {
                var body = Poly(-h, -w, -h, w, h, w, h, -w);
                Fill(body, Hull);
                Edge(body);
                break;
            }
        }
    }
}
