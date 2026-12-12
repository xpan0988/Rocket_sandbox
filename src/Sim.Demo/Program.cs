using Sim;
using System.Globalization;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Read(string path) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, path));
var name = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "scaled";
var plan = new FlightScript(Read($"flights/{name}.json"), Read);
var sim = plan.Sim;
for (int i = 0; i < 120000 && !plan.Complete && sim.Count > 0; i++)
{
    int previous = plan.Index;
    var events = plan.Tick();
    if (plan.Index != previous || events.Count > 0 || i % 5000 == 0)
    {
        var state = sim.State;
        var s = state.Vessels.FirstOrDefault(v => v.Id == state.Focus);
        if (s == null) break;
        Console.WriteLine($"{state.Time:F2}s #{plan.Index} h={s.Height:F0} v={s.Vertical:F0}/{s.Horizontal:F0} angle={s.Angle:F4} AP={s.Orbit.Apoapsis:F0} PE={s.Orbit.Periapsis:F0} {string.Join(' ', events.Select(e => e.Kind))}");
    }
}
Console.WriteLine(plan.Complete && sim.CanWarp ? "ORBIT" : "INCOMPLETE");
return plan.Complete && sim.CanWarp ? 0 : 1;
