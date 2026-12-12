using System;
using System.Linq;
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
        CustomMinimumSize = new Vector2(230, 66);
        Material = PartArt.Material(true);
        LightMask = PartArt.LightBit;
        MouseFilter = MouseFilterEnum.Stop;
        MouseEntered += () => { hover = true; QueueRedraw(); };
        MouseExited += () => { hover = false; QueueRedraw(); };
        TooltipText = Describe(def);
    }

    public static string Describe(Definition d)
    {
        var s = $"{GameData.PartName(d.Id)}（{GameData.KindName(d.Kind)}）\n干重 {d.Dry:0} kg · {d.Width:0.##}×{d.Height:0.##} m";
        foreach (var (res, amount) in d.Resources)
            if (amount > 0) s += $"\n{ResourceName(res)} {amount:0} kg";
        if (d.Kind == PartKind.Solid) s += "\n点燃后无法关机或节流，烧完为止";
        if (d.IsMotor) s += $"\n推力 海平面 {d.Sea / 1000:0} kN / 真空 {d.Vacuum / 1000:0} kN\n流量 {d.Flow:0} kg/s · 摆角 {d.Gimbal * 180 / Math.PI:0.#}°";
        if (d.Wheel > 0) s += $"\n反作用轮 {d.Wheel / 1000:0} kN·m";
        if (d.Lift > 0) s += $"\n升力面积 {d.Lift:0.#} m²";
        if (d.Impulse > 0) s += $"\n分离冲量 {d.Impulse:0} N·s";
        if (d.CanopyArea > 0) s += $"\n伞面 {d.CanopyArea:0} m² · 全开动压上限 {Fmt.Pressure(d.OpenLimit)}";
        if (d.Stroke > 0) s += $"\n缓冲行程 {d.Stroke:0.##} m";
        if (d.HeatFactor < 1) s += $"\n耐温 {d.MaxTemperature:0} K · 受热系数 {d.HeatFactor:0.##}";
        var axial = d.Ports.Where(p => !p.Value.Radial).Select(p => $"{p.Key} {p.Value.Size:0.#} m");
        if (axial.Any()) s += "\n连接 " + string.Join(" · ", axial);
        if (d.IsRoot) s += "\n可作为根零件";
        else if (d.Stageable) s += "\n可分级";
        return s;
    }

    public static string ResourceName(Resource r) => r switch
    {
        Resource.Liquid => "液体推进剂",
        Resource.Solid => "固体推进剂",
        Resource.Electricity => "电量",
        _ => r.ToString()
    };

    string Summary()
    {
        var d = Def;
        return d.Kind switch
        {
            PartKind.Engine => $"{d.Sea / 1000:0}/{d.Vacuum / 1000:0} kN · {d.Dry:0} kg",
            PartKind.Solid => $"固体 {d.Amount / 1000:0.#} t · {d.Sea / 1000:0} kN",
            PartKind.Tank => $"液体 {d.Amount / 1000:0.#} t · 干重 {d.Dry:0} kg",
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
        double scale = 50 / Math.Max(Def.Height, Def.Width);
        scale = Math.Min(scale, 26);
        var c = new Vector2(40, Size.Y / 2);
        var look = PartLook.Default;
        look.Fuel = Def.Amount > 0 ? 1 : -1;
        if (Def.Kind == PartKind.Chute) look.Canopy = Canopy.Packed;
        PartArt.Draw(this, Def, PartArt.Frame(c, new Vector2(0, (float)-scale), new Vector2((float)scale, 0)), scale, look);
        Gfx.Text(this, new Vector2(82, 27), GameData.PartName(Def.Id), 18, UiKit.Text);
        Gfx.Text(this, new Vector2(82, 50), Summary(), 13, UiKit.Dim);
    }
}
