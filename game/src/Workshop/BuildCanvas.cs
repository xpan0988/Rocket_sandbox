using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Draws the blueprint (local X up, Y right) and handles pan, zoom, select and drag start on parts.</summary>
public partial class BuildCanvas : Control
{
    readonly Workshop ws;
    public Vec Focus = new(0, 0);
    public double PxPerM = 26;
    bool panning;
    Vector2 pressAt;
    int pressPart;
    bool pressed;

    public BuildCanvas(Workshop ws)
    {
        this.ws = ws;
        ClipContents = true;
        Material = PartArt.Material(true);
        LightMask = PartArt.LightBit;
        MouseFilter = MouseFilterEnum.Stop;
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        SizeFlagsVertical = SizeFlags.ExpandFill;
    }

    public View View => new(Focus, PxPerM, 0, Size / 2);

    public void Fit()
    {
        var nodes = ws.Ed.Bp.Nodes;
        if (nodes.Count == 0) { Focus = new(0, 0); PxPerM = 26; return; }
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;
        foreach (var n in nodes)
        {
            double r = Math.Max(n.Part.Height, n.Part.Width) / 2;
            minX = Math.Min(minX, n.Position.X - r); maxX = Math.Max(maxX, n.Position.X + r);
            minY = Math.Min(minY, n.Position.Y - r); maxY = Math.Max(maxY, n.Position.Y + r);
        }
        Focus = new((minX + maxX) / 2, (minY + maxY) / 2);
        double sx = Size.X / Math.Max(4, maxY - minY + 4), sy = Size.Y / Math.Max(4, maxX - minX + 4);
        PxPerM = Math.Clamp(Math.Min(sx, sy), 4, 60);
        QueueRedraw();
    }

    public void Zoom(double factor, Vector2? about = null)
    {
        var at = about ?? Size / 2;
        var before = View.ToWorld(at);
        PxPerM = Math.Clamp(PxPerM * factor, 3, 90);
        var after = View.ToWorld(at);
        Focus += before - after;
        QueueRedraw();
    }

    public int HitPart(Vector2 local)
    {
        var w = View.ToWorld(local);
        foreach (var n in ws.Ed.Bp.Nodes.OrderByDescending(n => n.Id))
        {
            var d = (w - n.Position).Rotate(-n.Angle);
            if (Math.Abs(d.X) <= n.Part.Height / 2 + .05 && Math.Abs(d.Y) <= n.Part.Width / 2 + .05) return n.Id;
        }
        return 0;
    }

    public override void _GuiInput(InputEvent e)
    {
        switch (e)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelUp, Pressed: true } w:
                Zoom(1.15, w.Position); AcceptEvent(); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.WheelDown, Pressed: true } w:
                Zoom(1 / 1.15, w.Position); AcceptEvent(); break;
            case InputEventMagnifyGesture g:
                Zoom(g.Factor, g.Position); AcceptEvent(); break;
            case InputEventPanGesture p:
                Focus += new Vec(p.Delta.Y, -p.Delta.X) * (8 / PxPerM); QueueRedraw(); AcceptEvent(); break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right or MouseButton.Middle } b:
                if (b.Pressed)
                {
                    pressed = true;
                    pressAt = b.Position;
                    pressPart = b.ButtonIndex == MouseButton.Left ? HitPart(b.Position) : 0;
                    panning = pressPart == 0;
                }
                else if (pressed)
                {
                    pressed = false;
                    if (!ws.Dragging && b.Position.DistanceTo(pressAt) < 10)
                        ws.Select(pressPart);
                    panning = false;
                }
                AcceptEvent();
                break;
            case InputEventMouseMotion m when pressed:
                if (panning)
                {
                    Focus += new Vec(m.Relative.Y, -m.Relative.X) * (1 / PxPerM);
                    QueueRedraw();
                }
                else if (pressPart != 0 && !ws.Dragging && m.Position.DistanceTo(pressAt) > 10)
                {
                    pressed = false;
                    ws.BeginMove(pressPart);
                }
                AcceptEvent();
                break;
        }
    }

    public override void _Draw()
    {
        var v = View;
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(0.05f, 0.07f, 0.1f));
        // Grid in metres.
        double step = PxPerM > 14 ? 1 : PxPerM > 5 ? 5 : 10;
        var tl = v.ToWorld(Vector2.Zero); var br = v.ToWorld(Size);
        var gridMinor = new Color(1, 1, 1, 0.035f); var gridMajor = new Color(1, 1, 1, 0.08f);
        for (double y = Math.Floor(tl.Y / step) * step; y <= br.Y; y += step)
        {
            float sx = v.Offset(0, y - v.Camera.Y).X;
            DrawLine(new Vector2(sx, 0), new Vector2(sx, Size.Y), Math.Abs(y % (step * 5)) < 1e-6 ? gridMajor : gridMinor);
        }
        for (double x = Math.Floor(br.X / step) * step; x <= tl.X; x += step)
        {
            float sy = v.Offset(x - v.Camera.X, 0).Y;
            DrawLine(new Vector2(0, sy), new Vector2(Size.X, sy), Math.Abs(x % (step * 5)) < 1e-6 ? gridMajor : gridMinor);
        }

        var bp = ws.Ed.Bp;
        var bad = ws.ProblemParts;
        var moving = ws.MovingBranch;
        var stageOf = new Dictionary<int, int>();
        var stages = ws.Ed.CurrentStages();
        for (int i = 0; i < stages.Count; i++) foreach (int id in stages[i]) stageOf[id] = i + 1;

        foreach (var n in bp.Nodes.OrderBy(n => n.Id))
        {
            var tint = Colors.White;
            if (moving != null && moving.Contains(n.Id)) tint = new Color(1, 1, 1, 0.25f);
            else if (bad.Contains(n.Id)) tint = new Color(1, 0.55f, 0.5f);
            DrawPart(v, n.Part, n.Position, n.Angle, tint, n.Part.Amount > 0 ? 1 : -1);
        }
        // Selection and stage highlight outlines.
        foreach (var n in bp.Nodes)
        {
            bool sel = n.Id == ws.Selected, hi = n.Id == ws.Highlight || ws.HighlightSet.Contains(n.Id);
            if (sel || hi) Outline(v, n, sel ? UiKit.Accent : UiKit.Info, sel ? 3 : 2.5f);
            if (ws.Selected != 0 && n.Id != ws.Selected && ws.Ed.GroupOf(ws.Selected) is { } g && g.ContainsKey(n.Id)) Outline(v, n, new Color(UiKit.Accent, .5f), 2);
        }
        // Stage badges on engines and separators.
        foreach (var n in bp.Nodes)
        {
            if (!n.Part.Stageable) continue;
            var c = v.ToScreen(n.Position);
            bool staged = stageOf.TryGetValue(n.Id, out int s);
            float r = 11;
            DrawCircle(c, r, staged ? StageBadge(n.Part) : UiKit.Bad);
            Gfx.Text(this, c + new Vector2(-r, 6), staged ? s.ToString() : "!", 15, Colors.White, HorizontalAlignment.Center, 2 * r);
        }

        // Centre of mass and centre of pressure markers.
        if (ws.Stats is { } st && bp.Nodes.Count > 0)
        {
            var com = v.ToScreen(st.Center);
            DrawCircle(com, 12, Colors.Black);
            DrawCircle(com, 10, UiKit.Warn);
            DrawPolygon(new[] { com, com + new Vector2(10, 0), com + new Vector2(7.07f, 7.07f), com + new Vector2(0, 10) }, new[] { Colors.Black });
            DrawPolygon(new[] { com, com + new Vector2(-10, 0), com + new Vector2(-7.07f, -7.07f), com + new Vector2(0, -10) }, new[] { Colors.Black });
            Gfx.OutlinedText(this, com + new Vector2(16, 6), "重心", 15, UiKit.Warn);
            var cop = v.ToScreen(st.Pressure);
            DrawCircle(cop, 10, new Color(0.1f, 0.3f, 0.6f));
            DrawArc(cop, 10, 0, Mathf.Tau, 24, UiKit.Info, 3);
            Gfx.OutlinedText(this, cop + new Vector2(16, 22), "压心", 15, UiKit.Info);
        }

        // Drag feedback: available connection points, snapped ghost(s), free ghost.
        if (ws.Dragging)
        {
            foreach (var opt in ws.Options)
                foreach (var m in opt.Mounts)
                {
                    var parent = bp[m.Parent];
                    var p = v.ToScreen(parent.Position + parent.Part.Ports[m.Socket].Point.Rotate(parent.Angle));
                    DrawCircle(p, 9, new Color(0.3f, 0.9f, 0.6f, 0.35f));
                    DrawArc(p, 9, 0, Mathf.Tau, 20, new Color(0.4f, 1, 0.7f, 0.9f), 2);
                }
            var def = GameData.Catalog[ws.DragType];
            if (ws.Snapped is { } snap)
            {
                foreach (var m in snap.Mounts)
                {
                    DrawPart(v, def, m.Position, m.Angle, new Color(0.7f, 1, 0.8f, 0.8f), -1);
                    var parent = bp[m.Parent];
                    var p = v.ToScreen(parent.Position + parent.Part.Ports[m.Socket].Point.Rotate(parent.Angle));
                    DrawCircle(p, 12, new Color(0.4f, 1, 0.6f));
                }
            }
            else if (GetGlobalRect().HasPoint(ws.Pointer))
            {
                var local = ws.Pointer - GlobalPosition;
                DrawPart(v, def, v.ToWorld(local), 0, new Color(1, 1, 1, 0.45f), -1);
            }
        }

        if (bp.Nodes.Count == 0)
            Gfx.Text(this, new Vector2(0, Size.Y / 2), "从左侧把「指令舱」拖到这里开始", 24, UiKit.Dim, HorizontalAlignment.Center, Size.X);
    }

    void Outline(View v, SimNode n, Color c, float width)
    {
        double h = n.Part.Height / 2 + .08, w = n.Part.Width / 2 + .08;
        var pts = new[] { new Vec(-h, -w), new Vec(-h, w), new Vec(h, w), new Vec(h, -w), new Vec(-h, -w) }
            .Select(p => v.ToScreen(n.Position + p.Rotate(n.Angle))).ToArray();
        DrawPolyline(pts, c, width, true);
    }

    public void DrawPart(View v, Definition d, Vec pos, double angle, Color tint, double fuel)
    {
        double c = Math.Cos(angle), s = Math.Sin(angle);
        var origin = v.ToScreen(pos);
        var xf = PartArt.Frame(origin, v.Offset(c, s) - v.Center, v.Offset(-s, c) - v.Center);
        var look = PartLook.Default;
        look.Fuel = fuel;
        look.Tint = tint;
        look.Outer = Math.Sign(pos.Y) < 0 ? -1 : 1;
        PartArt.Draw(this, d, xf, v.Scale, look);
    }

    public static Color StageBadge(Definition d) => d.Kind switch
    {
        PartKind.Engine => new Color(0.85f, 0.42f, 0.12f),
        PartKind.Solid => new Color(0.8f, 0.22f, 0.12f),
        PartKind.Chute => new Color(0.2f, 0.55f, 0.85f),
        PartKind.Fairing => new Color(0.45f, 0.5f, 0.6f),
        _ => new Color(0.55f, 0.48f, 0.1f)
    };
}
