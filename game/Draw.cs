using Sim;
using System.Drawing.Drawing2D;

namespace RocketSandbox;

sealed partial class Game
{
    Graphics g = null!;
    const int White = 0xf3fbff, Cyan = 0x69f6dd, Navy = 0x081728, Orange = 0xffac60;
    static Color C(int c, int a = 255) => Color.FromArgb(a, c >> 16 & 255, c >> 8 & 255, c & 255);
    void Box(int c, float x, float y, float w, float h, int a = 255, float radius = 0)
    {
        if (w <= 0 || h <= 0) return;
        using var b = new SolidBrush(C(c, a));
        if (radius == 0) g.FillRectangle(b, x, y, w, h);
        else g.FillRoundedRectangle(b, new RectangleF(x, y, w, h), new SizeF(radius, radius));
    }
    void Dot(int c, float x, float y, float r, int a = 255)
    {
        using var b = new SolidBrush(C(c, a));
        g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
    }
    void Ring(int c, float x, float y, float r, int a = 255, float w = 1)
    {
        using var p = new Pen(C(c, a), w);
        g.DrawEllipse(p, x - r, y - r, r * 2, r * 2);
    }
    void Line(int c, float x, float y, float u, float v, float w = 1, int a = 255)
    {
        using var p = new Pen(C(c, a), w);
        g.DrawLine(p, x, y, u, v);
    }
    void Poly(int c, params PointF[] pts)
    {
        using var b = new SolidBrush(C(c));
        g.FillPolygon(b, pts);
    }
    void Label(string text, float x, float y, float size, int c = White, bool bold = false, bool mono = false, bool center = false)
    {
        using var font = new Font(mono ? "Consolas" : "Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var b = new SolidBrush(C(c));
        using var format = new StringFormat { Alignment = center ? StringAlignment.Center : StringAlignment.Near, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, b, x, y, format);
    }
    void Gradient(float x, float y, float w, float h, params Color[] colors)
    {
        using var b = new LinearGradientBrush(new RectangleF(x - 1, y - 1, w + 2, h + 2), colors[0], colors[^1], 90f);
        b.InterpolationColors = new ColorBlend { Colors = colors, Positions = Enumerable.Range(0, colors.Length).Select(i => i / (float)(colors.Length - 1)).ToArray() };
        g.FillRectangle(b, x, y, w, h);
    }
    void Render(Graphics graphics)
    {
        g = graphics;
        g.SetClip(new Rectangle(0, 0, 1280, 720));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var s = flight.State;
        if (editing) Workshop();
        else if (map) OrbitView(s);
        else Landscape(s);
        Hud(s);
    }

    void Stars(int alpha)
    {
        var rng = new Random(738);
        for (int i = 0; i < 440; i++)
            Dot(White, rng.Next(1280), rng.Next(720), .35f + rng.NextSingle() * 1.1f, (int)(alpha * rng.NextSingle()));
    }
    void Landscape(Snapshot s)
    {
        float h = (float)Math.Max(0, s.Position.Length - world.Earth.Radius);
        float t = (float)s.Time;
        float lift = Math.Min(103, h * 7);
        float scroll = lift + 85 * MathF.Log(1 + Math.Max(0, h - 15) / 20);
        float ground = 558 + h * 9 - lift;
        float sky = Math.Min(1, h / 10000);
        Gradient(0, -1, 1280, 722, C(0x112849), C(0x38648a), C(0x9fa6b8), C(0xffb48a), C(0xffda9e));
        Box(0x050e20, 0, 0, 1280, 720, (int)(sky * 255));
        Stars((int)(70 + sky * 180));
        var rng = new Random(972);
        float sun = 401 + scroll * .22f;
        for (int i = 20; i > 0; i--) Dot(0xffbc79, 957, sun, 49 + i * 9, 5);
        Dot(0xffedbf, 957, sun, 49);
        if (sky < 1)
        {
            for (int i = 0; i < 52; i++)
            {
                float x = (rng.Next(1550) + t * 1.7f) % 1550 - 190, y = rng.Next(160, 488) + scroll * .66f;
                for (int j = 0; j < 6; j++) Box(0xffddca, x + rng.Next(80), y + rng.Next(10), rng.Next(20, 145), rng.Next(2, 6), (int)((1 - sky) * 25), 2);
            }
            int[] colors = [0x957989, 0x645f7e, 0x344568, 0x182e4c];
            for (int layer = 0; layer < 4; layer++)
            {
                var pts = new List<PointF> { new(0, 730) };
                float noise = 0;
                for (int x = 0; x <= 1300; x += 10)
                {
                    noise = noise * .85f + rng.Next(-6, 7);
                    float y = 420 + layer * 41 + noise + MathF.Sin(x * .012f + layer * 4) * 21 + MathF.Sin(x * .033f + layer) * 9 + scroll * (.6f + layer * .13f);
                    pts.Add(new(x, y));
                }
                pts.Add(new(1300, 730));
                Poly(colors[layer], pts.ToArray());
            }
        }
        if (h > 1200)
        {
            int a = (int)(Math.Clamp((h - 1200) / 6000, 0, 1) * 255);
            float y = 2580 - Math.Min(120, h * .003f);
            for (int i = 10; i > 0; i--) Dot(0x4baeff, 640, y, 1980 + i * 5, a / 14);
            Dot(0xa0ecff, 640, y, 1981, a);
            Dot(0x266d9e, 640, y, 1976, a);
            Dot(0x0e365e, 640, y, 1955, a);
            for (int i = 0; i < 90; i++)
            {
                float x = (rng.Next(1450) - t * 15 % 1450 + 1450) % 1450 - 80;
                Box(White, x, y - 1948 + rng.Next(100) + (x - 640) * (x - 640) / 3900, rng.Next(35, 130), 3, a / 6);
            }
        }
        if (ground < 1000) Pad(ground, t);
        float zoom = Math.Min(1, 413 / HullLength(stack.Parts.Count)) * cameraZoom;
        float cy = 309 + (249 - zoom * HullLength(stack.Parts.Count) / 2) * Math.Max(0, 1 - lift / 103);
        if (s.Phase == Phase.Impact)
        {
            float age = (float)(clock.Elapsed.TotalSeconds - impact);
            for (int i = 0; i < 100; i++)
            {
                float f = Math.Min(1, age);
                Dot(i % 2 == 0 ? Orange : 0x553949, 640 + rng.Next(-140, 140) * f, 551 - rng.Next(170) * f + 100 * f * f, rng.Next(3, 25), (int)(220 - 160 * f));
            }
            return;
        }
        float baseY = cy + HullLength(s.PartCount) / 2;
        if (s.Thrust > 0 && h < 45)
            for (int i = 0; i < 90; i++)
            {
                float f = (float)((s.Time * 1.6 + i * .073) % 1);
                Dot(0xffe6c8, 640 + (i % 2 == 0 ? 1 : -1) * f * rng.Next(110, 310), ground - 15 - rng.Next(85) * f, 10 + 44 * f, (int)(135 * (1 - f)));
            }
        var saved = g.Save();
        g.TranslateTransform(640, cy);
        g.ScaleTransform(zoom, zoom);
        g.RotateTransform((float)(s.Angle * 180 / Math.PI));
        float gap = (float)(s.Time - separation);
        if (gap < 6)
        {
            var old = g.Save();
            g.TranslateTransform(-gap * 14, baseY - cy + gap * gap * 28);
            g.RotateTransform(gap * 7);
            DrawParts(s.PartCount, discardEnd, 0);
            g.Restore(old);
        }
        if (s.Thrust > 0)
        {
            float y = baseY - cy;
            float len = (float)(s.Control.Throttle * (91 + 10 * Math.Sin(t * 50)));
            for (int i = 8; i > 0; i--) Dot(0xff9429, 0, y + 22, i * 7, 12);
            Poly(0xff7433, new(-13, y), new(13, y), new(6, y + len * .67f), new(0, y + len), new(-8, y + len * .62f));
            Poly(0xffeb8a, new(-11, y), new(11, y), new(0, y + len * .8f));
            Poly(White, new(-8, y), new(8, y), new(0, y + len * .48f));
        }
        DrawParts(0, s.PartCount, cy - baseY);
        g.Restore(saved);
    }

    void Pad(float y, float t)
    {
        var saved = g.Save();
        g.TranslateTransform(0, y);
        Box(0x10233b, 0, 16, 1280, 220);
        var rng = new Random(70);
        for (int i = 0; i < 44; i++)
        {
            int x = rng.Next(1280), height = rng.Next(8, 36);
            Box(0x203550, x, -height + 16, 55, height);
            for (int j = 0; j < 4; j++) Box(0xffce8b, x + 4 + j * 10, 21 - height, 5, 2, 160);
        }
        foreach (int x in new[] { 315, 804, 1124 })
        {
            Line(Navy, x, 20, x, -104, 3);
            Line(Navy, x - 13, -102, x + 13, -102, 7);
            for (int j = -1; j <= 1; j++) { Dot(0xffecbc, x + j * 9, -102, 3); Dot(0xffde9c, x + j * 9, -102, 12, 26); }
        }
        Box(0x263650, 496, -278, 52, 280);
        for (int i = 0; i < 8; i++)
        {
            int v = -276 + i * 35;
            Box(0x697085, 503, v, 36, 30);
            Line(0x17263d, 503, v, 539, v + 30, 4);
            Line(0x17263d, 539, v, 503, v + 30, 4);
            Box(0x11213a, 487, v, 70, 6);
            Box(Orange, 551, v, 4, 3);
        }
        Line(0x243650, 508, -279, 508, -321, 3);
        Dot(0xff6147, 508, -321, 4);
        Dot(0xff6147, 508, -321, 10, (int)(45 + 30 * Math.Sin(t * 5)));
        foreach (int v in new[] { -237, -142, -57 })
        {
            float end = 615 - Math.Min(55, t * 50);
            Line(0x23324a, 544, v + 22, end, v, 6);
            Box(0x162941, 540, v - 4, end - 535, 10);
            Box(Orange, end, v - 4, 5, 10);
        }
        Box(Navy, 424, 0, 368, 38);
        Box(0x546076, 424, 0, 368, 5);
        for (int i = 0; i < 16; i++) Line(Orange, 553 + i * 12, 14, 560 + i * 12, 7, 5);
        Box(0x09172b, 0, 34, 1280, 175);
        g.Restore(saved);
    }
}
