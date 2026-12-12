using Sim;
using System.Text.Json;
namespace RocketSandbox;

sealed partial class Game
{
    bool editing;
    int discardEnd;
    readonly Blueprint original = Blueprint.Parse(Read("stack.json"));
    Blueprint? backup;
    bool dragging;
    static readonly RectangleF TankTile = new(75, 512, 295, 60);
    static string DesignPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "RocketSandbox", "design.json");
    Blueprint LoadDesign()
    {
        try
        {
            if (File.Exists(DesignPath))
            {
                var parts = JsonSerializer.Deserialize<Part[]>(File.ReadAllText(DesignPath));
                if (parts is { Length: > 0 and <= 18 } && parts.All(p => original.Parts.Contains(p)))
                {
                    var loaded = new Blueprint(parts);
                    if (loaded.StageCount == 2) return loaded;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        return original;
    }
    void SaveDesign()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(DesignPath)!);
            File.WriteAllText(DesignPath + ".tmp", JsonSerializer.Serialize(player.Parts));
            File.Move(DesignPath + ".tmp", DesignPath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("本次改装仅在当前游戏中保留。" + e.Message);
        }
    }
    float EditorScale => Math.Min(1.65f, 476 / HullLength(stack.Parts.Count));
    float JointY() => 339 + EditorScale * (stack.Parts.TakeWhile(p => p.Kind != PartKind.Separator).Sum(PartSize) - HullLength(stack.Parts.Count) / 2);
    bool OverHull() => Math.Abs(mouse.X - 640) < 76 && Math.Abs(mouse.Y - 339) < EditorScale * HullLength(stack.Parts.Count) / 2 + 10;
    float PartSize(Part p) => p.Kind switch
    {
        PartKind.Pod => 46,
        PartKind.Tank => 34,
        PartKind.Engine => 27,
        PartKind.Fins => 18,
        _ => 6
    };
    float HullLength(int n) => stack.Parts.Take(n).Sum(PartSize);

    void DrawParts(int from, int to, float y)
    {
        for (int i = from; i < to; i++)
        {
            Part part = stack.Parts[i];
            float h = PartSize(part);
            if (part.Kind == PartKind.Pod)
            {
                Poly(0xf4f8ff, new(0, y), new(-17, y + 35), new(-17, y + h), new(17, y + h), new(17, y + 35));
                Poly(0x98aec7, new(0, y), new(17, y + 35), new(17, y + h), new(8, y + h), new(8, y + 35));
                Poly(0xe95730, new(0, y), new(-6, y + 13), new(6, y + 13));
                Box(0x15263c, -9, y + 25, 18, 8, 255, 3);
                Box(0x66d9f9, -7, y + 26, 10, 3);
            }
            else if (part.Kind == PartKind.Engine)
            {
                Box(0x1a2b40, -17, y, 34, 7);
                Box(0x94a6b8, -13, y + 2, 26, 3);
                Poly(0x172235, new(-8, y + 7), new(8, y + 7), new(14, y + h), new(-14, y + h));
                Poly(0x56677e, new(-7, y + 8), new(-2, y + 8), new(-4, y + h), new(-11, y + h));
                Box(0xa2b1bd, -14, y + h - 2, 28, 2);
            }
            else if (part.Kind == PartKind.Separator) Box(Orange, -19, y, 38, h);
            else
            {
                if (part.Kind == PartKind.Fins)
                    foreach (int d in new[] { -1, 1 })
                        Poly(0xec5529, new(15 * d, y - 24), new(32 * d, y + 8), new(33 * d, y + 28), new(15 * d, y + 18));
                Box(0xecf2f8, -17, y, 34, h);
                Box(0xb5c6d7, 7, y, 10, h);
                Box(0x758ca8, 14, y, 3, h);
                Box(White, -13, y, 5, h);
                Box(0x344865, -17, y, 34, 2);
                if (i == 1 || stack.Parts[i - 1].Kind == PartKind.Separator)
                {
                    Box(0xef6132, -17, y + 3, 34, 7);
                    Label("01", 0, y + 21, 13, Navy, true, true, true);
                }
                else
                {
                    Box(0x6a819b, -12, y + 4, 2, h - 6);
                    Box(0x253c57, -5, y + 5, 9, 4);
                }
            }
            y += h;
        }
    }

    void Edit(Keys k)
    {
        if (!editing) { editing = true; backup = stack; stack = player; return; }
        dragging = false;
        if (k == Keys.Escape) { stack = backup!; editing = false; return; }
        if (k == Keys.Enter || k == Keys.E) { player = stack; SaveDesign(); ResetFlight(); return; }
        if (k == Keys.R) { stack = original; return; }
        var parts = stack.Parts.ToList();
        Part Get(PartKind kind) => original.Parts.First(p => p.Kind == kind);
        int split = parts.FindIndex(p => p.Kind == PartKind.Separator);
        int start = k is Keys.D3 or Keys.D4 ? split + 1 : 1;
        int count = parts.Skip(start).TakeWhile(p => p.Kind == PartKind.Tank).Count();
        if (k is Keys.D1 or Keys.D3 && count < 6) parts.Insert(start, Get(PartKind.Tank));
        if (k is Keys.D2 or Keys.D4 && count > 1) parts.RemoveAt(start);
        if (k == Keys.F)
        {
            if (parts.Any(p => p.Kind == PartKind.Fins)) parts.RemoveAll(p => p.Kind == PartKind.Fins);
            else parts.Insert(parts.Count - 1, Get(PartKind.Fins));
        }
        if (k == Keys.B)
            parts[^1] = parts[^1] == original.Parts[^1] ? Get(PartKind.Engine) : original.Parts[^1];
        stack = new(parts);
    }

    void Workshop()
    {
        Gradient(0, -1, 1280, 722, C(0x0b213b), C(0x173a54), C(Navy));
        for (int x = 0; x < 1280; x += 32) Line(White, x, 0, x, 720, 1, 14);
        for (int row = 0; row < 720; row += 32) Line(White, 0, row, 1280, row, 1, 14);
        Label("装配间", 75, 155, 31, White, true);
        Label("双级构型   /   01", 75, 198, 16, Cyan);
        var parts = stack.Parts;
        int upper = parts.TakeWhile(p => p.Kind != PartKind.Separator).Count(p => p.Kind == PartKind.Tank);
        int lower = parts.Count(p => p.Kind == PartKind.Tank) - upper;
        Label($"上级燃料箱      {upper}", 75, 260, 19);
        Label($"下级燃料箱      {lower}", 75, 330, 19);
        Label("尾翼", 75, 400, 19);
        Label("下级发动机", 75, 470, 19);
        Box(0x204560, 75, 512, 295, 60, 255, 9);
        DrawTankIcon(104, 542);
        Label("拖至对应级添加燃料箱", 134, 542, 16);
        Label("右键箭体减少油箱   ·   每级 1 至 6 个", 75, 592, 14, 0x9ac2d8);
        if (dragging)
        {
            float joint = JointY();
            Box(Cyan, 564, 99, 152, joint - 99, mouse.Y < joint ? 55 : 18, 10);
            Box(Cyan, 564, joint, 152, 579 - joint, mouse.Y >= joint ? 55 : 18, 10);
        }
        var save = g.Save();
        g.TranslateTransform(640, 339);
        float length = HullLength(parts.Count);
        float zoom = EditorScale;
        g.ScaleTransform(zoom, zoom);
        DrawParts(0, parts.Count, -length / 2);
        g.Restore(save);
        float y = 339 - length * zoom / 2;
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            float mid = y + PartSize(p) * zoom / 2;
            if (i == 0 || p.Kind == PartKind.Separator || i == parts.Count - 1)
            {
                Line(Cyan, 680, mid, 751, mid);
                Label(i == 0 ? "指令舱" : i == parts.Count - 1 ? "发动机" : "分离器", 760, mid, 15, Cyan);
            }
            y += PartSize(p) * zoom;
        }
        double mass = parts.Sum(p => p.Mass + p.Fuel);
        double twr = parts[^1].Thrust / (mass * world.Earth.SurfaceGravity);
        Label("发射参数", 961, 167, 23, White, true);
        Label($"总质量     {mass:N0} kg", 961, 237, 18);
        Label($"起飞推重比   {twr:F2}", 961, 289, 18, twr <= 1 ? Orange : Cyan);
        Label($"总燃料     {parts.Sum(p => p.Fuel):N0} kg", 961, 341, 18);
        Label($"零件数     {parts.Count}", 961, 393, 18);
        Label("改装后请手动驾驶", 961, 488, 16, Orange);
        Label("演示使用默认构型", 961, 521, 16, 0x9ac2d8);
        if (dragging) DrawTankIcon(mouse.X, mouse.Y);
    }
    void DrawTankIcon(float x, float y)
    {
        Box(White, x - 13, y - 16, 26, 32, 255, 2);
        Box(0x9bb5cc, x + 6, y - 16, 7, 32);
        Box(0xed6332, x - 13, y - 12, 26, 5);
    }
}
