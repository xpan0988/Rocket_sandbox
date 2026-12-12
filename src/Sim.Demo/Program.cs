using Sim;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
bool check = args.Contains("--check");
Console.WriteLine($"ROCKET SANDBOX   /   V1   ·   {RuntimeInformation.ProcessArchitecture}");
try
{
    string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    var world = Scenario.Parse(Read("demo.json"));
    var stack = LegacyBlueprint.Parse(Read("stack.json"));
    var flight = new Flight(world, stack);
    void Show(IReadOnlyList<FlightEvent> events)
    {
        var s = flight.State;
        Console.WriteLine($"T+{s.Time,7:F1}s  剩余 {s.StagesRemaining} 级  质量 {s.MassProperties.Mass:F0} kg  " +
            $"本级燃料 {s.Fuel:F1} kg  朝向 {s.Angle * 180 / Math.PI:F1}°  {string.Join(" ", events)}");
        Console.WriteLine($"高度 {s.Position.Length - world.Earth.Radius:F0} m  速度 {s.Velocity.Length:F1} m/s  " +
            $"近地点 {s.Orbit.Periapsis:F0} m  远地点 {s.Orbit.Apoapsis?.ToString("F0") ?? "开放轨道"} m  " +
            (s.CanWarp ? "稳定轨道" : s.Phase.ToString()));
    }
    void Trial()
    {
        flight = new(world, stack);
        Show(flight.Advance(40, new(1, 0)));
        Show(flight.Separate());
        Show(flight.Advance(60, new(0, Math.PI / 2)));
        Show(flight.Advance(28, new(1, Math.PI / 2)));
        Show(flight.Advance(.1, new(0, Math.PI / 2)));
        if (flight.State.CanWarp)
            Show(flight.Advance(1, new(0, Math.PI / 2), 100));
    }
    if (check)
    {
        Trial();
        return flight.State.CanWarp && flight.State.StagesRemaining == 1 ? 0 : 1;
    }
    Console.WriteLine("输入 秒数 油门百分比 目标角度 [倍率]，例如 5 100 0。0° 向上，90° 向右，以发射时为准。");
    Console.WriteLine("S 分级   R 重置   D 从头演示两级入轨   Q 退出   仅稳定轨道关机时可加速");
    Show([]);
    while (true)
    {
        Console.Write("> ");
        var line = Console.ReadLine()?.Trim().ToUpperInvariant();
        if (line is null or "Q") break;
        if (line == "D") { Trial(); continue; }
        if (line == "R") { flight = new(world, stack); Show([]); continue; }
        if (line == "S") { Show(flight.Separate()); continue; }
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length is not (3 or 4) || !fields.All(f => double.TryParse(f, out _)))
        {
            Console.WriteLine("示例输入  5 100 0");
            continue;
        }
        var values = fields.Select(double.Parse).ToArray();
        try
        {
            if (values[0] > 3600) throw new ArgumentOutOfRangeException();
            Show(flight.Advance(values[0], new(values[1] / 100, values[2] * Math.PI / 180),
                values.Length == 4 ? values[3] : 1));
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            Console.WriteLine("检查输入范围。单次最多 3600 秒，油门 0–100，非稳定滑行只能用 1 倍速。");
        }
    }
    return 0;
}
catch (Exception e) when (e is IOException or ArgumentException or System.Text.Json.JsonException)
{
    Console.Error.WriteLine($"无法读取试飞配置  {e.Message}");
    if (!check && !Console.IsInputRedirected) Console.ReadLine();
    return 1;
}
