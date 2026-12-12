using Sim;

namespace RocketSandbox;

sealed partial class Game
{
    record ButtonInfo(RectangleF Box, string Text, Keys Key, bool Main = false);
    ButtonInfo[] Buttons()
    {
        var s = flight.State;
        if (editing) return [
            new(new(257,237,52,46),"−",Keys.D2),new(new(318,237,52,46),"+",Keys.D1),
            new(new(257,307,52,46),"−",Keys.D4),new(new(318,307,52,46),"+",Keys.D3),
            new(new(257,377,113,46),stack.Parts.Any(p=>p.Kind==PartKind.Fins)?"已安装":"未安装",Keys.F),
            new(new(257,447,113,46),$"{stack.Parts[^1].Thrust/1000:F0} kN",Keys.B),
            new(new(48,632,166,52),"取消   Esc",Keys.Escape),
            new(new(901,632,145,52),"恢复默认   R",Keys.R),
            new(new(1060,632,171,52),"前往发射台   ↵",Keys.Enter,true)];
        return [
            new(new(46,632,145,52),"装配间   E",Keys.E),
            new(new(203,632,154,52),auto?"重新演示   D":"入轨演示   D",Keys.D),
            new(new(369,632,119,52),"重置   R",Keys.R),
            new(new(793,632,125,52),map?"飞行   M":"地图   M",Keys.M),
            new(new(930,632,116,52),"分级   S",Keys.S),
            new(new(1058,632,176,52),s.Phase==Phase.Impact?"重试   Space":throttle>0?"关机   Space":"点火   Space",Keys.Space,true),
            new(new(1017,28,99,40),$"{warp}×   T",Keys.T),
            new(new(1128,28,106,40),paused?"继续   P":"暂停   P",Keys.P)];
    }

    void Hud(Snapshot s)
    {
        Gradient(0, -1, 1280, 121, C(Navy, 193), C(Navy, 0));
        Poly(Cyan, new(47, 62), new(63, 30), new(79, 62), new(63, 51));
        Label("轨  迹", 91, 45, 23, White, true);
        Label("ROCKET SANDBOX", 92, 68, 11, Cyan, true, true);
        Gradient(0, 544, 1280, 177, C(Navy, 0), C(Navy, 249), C(Navy));
        if (!editing)
        {
            string status = paused ? "已暂停" : s.Phase == Phase.Impact ? "撞地" : s.CanWarp ? "稳定轨道" : auto ? "演示飞行" : s.Phase == Phase.Pad ? "发射就绪" : "手动飞行";
            Box(Navy, 507, 26, 266, 46, 178, 23);
            Dot(s.Phase == Phase.Impact ? Orange : Cyan, 533, 49, 4);
            Label(status, 545, 48, 16, White, true);
            Label($"T+{(int)s.Time / 60:00}:{s.Time % 60:00.0}", 649, 49, 17, Cyan, true, true);
            float h = (float)Math.Max(0, s.Position.Length - world.Earth.Radius);
            Box(Navy, 46, 117, 222, 186, 182, 13);
            Label("高度  /  ALT", 66, 143, 14, 0xa6cce1);
            Label(h >= 1000 ? $"{h / 1000:F2} km" : $"{h:F1} m", 65, 179, 30, White, true, true);
            Line(White, 66, 209, 248, 209, 1, 50);
            Label("速度  /  VEL", 66, 232, 14, 0xa6cce1);
            Label($"{s.Velocity.Length:F1} m/s", 65, 268, 26, White, true, true);
            Box(Navy, 1012, 117, 222, 186, 182, 13);
            Label($"剩余 {s.StagesRemaining} 级", 1032, 145, 17, White, true);
            Label($"{s.Fuel:F0} kg", 1132, 145, 16, Cyan, true, true);
            double capacity = stack.Parts.Take(s.PartCount).Reverse().TakeWhile(p => p.Kind != PartKind.Separator).Sum(p => p.Fuel);
            Box(White, 1032, 169, 182, 7, 44, 3);
            Box(Cyan, 1032, 169, (float)(182 * s.Fuel / capacity), 7, 255, 3);
            Label($"油门   {throttle:P0}", 1032, 206, 16);
            Box(White, 1032, 226, 182, 6, 44, 3);
            Box(Orange, 1032, 226, (float)(182 * throttle), 6, 255, 3);
            Label($"朝向  {s.Angle * 180 / Math.PI:F0}°   →   {target * 180 / Math.PI:F0}°", 1032, 268, 16);
            Label("← → 转向   ↑ ↓ 油门   H 水平", 640, 658, 15, 0xc0d6e4, false, false, true);
            if (map)
            {
                Box(Navy, 46, 320, 222, 110, 215, 12);
                Label(s.Orbit.Apoapsis == null ? "开放轨道" : $"远地点   {s.Orbit.Apoapsis / 1000:F2} km", 65, 350, 16, Orange);
                Label($"近地点   {s.Orbit.Periapsis / 1000:F2} km", 65, 396, 16, Cyan);
            }
            if (paused || s.Phase == Phase.Impact || (s.Fuel == 0 && s.StagesRemaining > 1 && !auto))
            {
                Box(Navy, 450, 454, 380, 54, 230, 12);
                Label(paused ? "已暂停   ·   P 继续" : s.Phase == Phase.Impact ? "撞地   ·   R 重试或 E 改装" : "本级燃料耗尽   ·   S 分级", 640, 481, 18, White, true, false, true);
            }
        }
        foreach (var b in Buttons())
        {
            var r = b.Box;
            bool hover = r.Contains(mouse);
            Box(b.Main ? Cyan : hover ? 0x395974 : 0x1d344b, r.X, r.Y, r.Width, r.Height, 255, 9);
            Label(b.Text, r.X + r.Width / 2, r.Y + r.Height / 2, r.Width < 60 ? 24 : 16, b.Main ? Navy : White, true, false, true);
        }
    }

    IReadOnlyList<Vec> track = [];
    double lastPrediction = -1;
    void OrbitView(Snapshot s)
    {
        Gradient(0, -1, 1280, 722, C(0x071225), C(0x0b2540), C(0x080f20));
        Stars(215);
        const float x = 640, y = 347;
        double radius = world.Earth.Radius;
        float scale = mapZoom * (float)(248 / Math.Max(s.Position.Length, Math.Clamp(radius + (s.Orbit.Apoapsis ?? 0), 1.25 * radius, 5 * radius)));
        float r = (float)(radius * scale);
        PointF Project(Vec p) => new(x + (float)(p.Y * scale), y - (float)(p.X * scale));
        for (int i = 1; i <= 6; i++) Ring(White, x, y, 65 * i, 22);
        for (int i = 0; i < 12; i++) Line(White, x, y, x + 390 * MathF.Cos(i * MathF.PI / 6), y + 390 * MathF.Sin(i * MathF.PI / 6), 1, 12);
        for (int i = 14; i >= 1; i--) Dot(0x359eff, x, y, r + i * 2, 10);
        Ring(0x88dfff, x, y, r + (float)(world.Earth.AtmosphereHeight * scale), 110);
        Dot(0x4aaddb, x, y, r);
        Dot(0x165783, x, y + 2, Math.Max(.1f, r - 3));
        Dot(0x092a4f, x - r * .1f, y + r * .11f, r * .84f);
        Label("地   球", x, y - 9, 22, White, true, false, true);
        Label("E A R T H", x, y + 19, 13, Cyan, false, true, true);
        if (Math.Abs(lastPrediction - s.Time) > .18 || lastPrediction < 0)
        {
            track = flight.Predict(s.CanWarp ? s.Orbit.Period!.Value : 1000, 256);
            lastPrediction = s.Time;
        }
        if (track.Count > 1)
        {
            using var pen = new Pen(C(Cyan), 2);
            g.DrawLines(pen, track.Select(Project).ToArray());
        }
        void Marker(Vec pos, string label, int c)
        {
            var p = Project(pos);
            Dot(c, p.X, p.Y, 4);
            Label(label, p.X + 8, p.Y, 14, c, true, true);
        }
        if (s.Orbit.ApoapsisPosition is Vec far && s.Orbit.Apoapsis > 0) Marker(far, "AP", Orange);
        if (s.Orbit.Periapsis > 0) Marker(s.Orbit.PeriapsisPosition, "PE", Cyan);
        var ship = Project(s.Position);
        Dot(White, ship.X, ship.Y, 6);
        Ring(White, ship.X, ship.Y, 11);
    }
}
