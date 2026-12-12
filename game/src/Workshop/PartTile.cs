using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Palette entry: press and drag onto the canvas to place.</summary>
public partial class PartTile : Control
{
    readonly Workshop ws;
    public readonly Definition Def;
    bool hover;

    public PartTile(Workshop ws, Definition def)
    {
        this.ws = ws;
        Def = def;
        CustomMinimumSize = new Vector2(230, 78);
        MouseFilter = MouseFilterEnum.Stop;
        MouseEntered += () => { hover = true; QueueRedraw(); };
        MouseExited += () => { hover = false; QueueRedraw(); };
        TooltipText = Describe(def);
    }

    public static string Describe(Definition d)
    {
        var s = $"{GameData.PartName(d.Id)}（{GameData.KindName(d.Kind)}）\n干重 {d.Dry:0} kg · {d.Width:0.##}×{d.Height:0.##} m";
        if (d.Capacity > 0) s += $"\n燃料 {d.Capacity:0} kg";
        if (d.Kind == PartKind.Engine) s += $"\n推力 海平面 {d.Sea / 1000:0} kN / 真空 {d.Vacuum / 1000:0} kN\n流量 {d.Flow:0} kg/s · 摆角 {d.Gimbal * 180 / Math.PI:0.#}°";
        if (d.Wheel > 0) s += $"\n反作用轮 {d.Wheel / 1000:0} kN·m";
        if (d.Lift > 0) s += $"\n升力面积 {d.Lift:0.#} m²";
        if (d.Impulse > 0) s += $"\n分离冲量 {d.Impulse:0} N·s";
        return s;
    }

    string Summary()
    {
        var d = Def;
        return d.Kind switch
        {
            PartKind.Engine => $"{d.Sea / 1000:0}/{d.Vacuum / 1000:0} kN · {d.Dry:0} kg",
            PartKind.Tank => $"燃料 {d.Capacity / 1000:0.#} t · 干重 {d.Dry:0} kg",
            _ => $"{d.Dry:0} kg"
        };
    }

    public override void _GuiInput(InputEvent e)
    {
        if (e is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true })
        {
            ws.BeginNew(Def.Id);
            AcceptEvent();
        }
    }

    public override void _Draw()
    {
        var box = new Rect2(Vector2.Zero, Size);
        var bg = hover ? new Color(0.2f, 0.25f, 0.32f, 0.95f) : new Color(0.13f, 0.16f, 0.21f, 0.92f);
        DrawStyleBox(new StyleBoxFlat { BgColor = bg, CornerRadiusBottomLeft = 10, CornerRadiusBottomRight = 10, CornerRadiusTopLeft = 10, CornerRadiusTopRight = 10 }, box);
        // Icon fitted in a 64x64 cell.
        double scale = 56 / Math.Max(Def.Height, Def.Width);
        scale = Math.Min(scale, 26);
        var c = new Vector2(40, Size.Y / 2);
        PartArt.Draw(this, Def, (x, y) => c + new Vector2((float)(y * scale), (float)(-x * scale)), scale, Def.Capacity > 0 ? 1 : -1, Colors.White);
        Gfx.Text(this, new Vector2(82, 32), GameData.PartName(Def.Id), 19, UiKit.Text);
        Gfx.Text(this, new Vector2(82, 58), Summary(), 14, UiKit.Dim);
    }
}
