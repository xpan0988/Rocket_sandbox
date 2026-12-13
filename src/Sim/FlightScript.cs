using System.Text.Json;
using System.Text.Json.Serialization;
namespace Sim;

[JsonConverter(typeof(JsonStringEnumConverter<Trigger>))]
public enum Trigger { Time, Height, AngleAbove, AngleBelow, DescendingSpeed, Periapsis, Apoapsis }

public sealed record Instruction(Trigger When, double Threshold, Command[] Commands)
{
    internal bool Ready(Simulation sim)
    {
        if (sim.Motion is not { } s) return false;
        return When switch
        {
            Trigger.Time => sim.Time + 1e-8 >= Threshold,
            Trigger.Height => sim.Clearance(s.Position, sim.Time) >= Threshold,
            Trigger.AngleAbove => s.Angle >= Threshold,
            Trigger.AngleBelow => s.Angle <= Threshold,
            Trigger.DescendingSpeed => s.Position.Dot(s.Velocity) / s.Position.Length <= Threshold,
            Trigger.Periapsis => Orbit.Measure(sim.Earth, s.Position, s.Velocity).Periapsis >= Threshold,
            Trigger.Apoapsis => Orbit.Measure(sim.Earth, s.Position, s.Velocity).Apoapsis >= Threshold,
            _ => throw new JsonException("Unknown condition")
        };
    }
}

public sealed class FlightScript
{
    record Plan(int Version, string World, JsonElement Blueprint, Instruction[] Steps, double LaunchHour = 12);
    public Simulation Sim { get; }
    readonly Instruction[] steps;
    public int Index { get; private set; }
    public bool Complete => Index == steps.Length;
    public FlightScript(string json, Func<string, string> read)
    {
        var plan = JsonSerializer.Deserialize<Plan>(json);
        if (plan?.Version != 1 || plan.World is not ("scaled" or "real") || plan.Steps is not { Length: > 0 })
            throw new JsonException("Unsupported plan");
        var earth = JsonSerializer.Deserialize<Planet>(read(plan.World + ".json"))!;
        var catalog = Definition.Catalog(read("parts/catalog.json"));
        Sim = new(earth, Blueprint.Parse(plan.Blueprint.GetRawText(), catalog), null, plan.LaunchHour);
        steps = plan.Steps;
    }
    public IReadOnlyList<Signal> Tick()
    {
        if (!Complete && steps[Index].Ready(Sim))
            foreach (var command in steps[Index++].Commands) Sim.Submit(command);
        return Sim.Tick();
    }
}
