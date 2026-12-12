using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sim;

[JsonConverter(typeof(JsonStringEnumConverter<PartKind>))]
public enum PartKind { Pod, Tank, Engine, Separator, Fins }

public sealed record Part(PartKind Kind, double Mass, double Length, double Drag,
    double Fuel = 0, double Thrust = 0, double Flow = 0, double Torque = 0, double Damping = 0);

public readonly record struct MassProperties(double Mass, double CenterFromNose, double Inertia);

public sealed class Blueprint
{
    private sealed record FileData(Dictionary<string, Part> Parts, string[] Stack);
    internal sealed record Stage(Vehicle Vehicle, int Start, int End, double Damping);
    private readonly List<Stage> stages = [];
    public IReadOnlyList<Part> Parts { get; }
    public int StageCount => stages.Count;
    internal Stage Active(int index) => stages[index];

    public static Blueprint Parse(string json)
    {
        var data = JsonSerializer.Deserialize<FileData>(json,
            new JsonSerializerOptions { RespectRequiredConstructorParameters = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
        if (data?.Parts == null || data.Stack == null) throw new JsonException("Missing parts or stack");
        return new(data.Stack.Select(id => id != null && data.Parts.TryGetValue(id, out var p)
            ? p : throw new JsonException($"Unknown part: {id}")));
    }

    // A single axial stack, from nose to tail. Separators leave with the lower stage.
    public Blueprint(IEnumerable<Part> parts)
    {
        Parts = Array.AsReadOnly(parts.ToArray());
        if (Parts.Count == 0 || Parts[0]?.Kind != PartKind.Pod)
            throw new ArgumentException("A command pod must lead the stack.");
        double dry = 0, reserve = 0, fuel = 0, drag = 0, damping = 0;
        int start = 0;
        for (int i = 0; i < Parts.Count; i++)
        {
            var p = Parts[i];
            ArgumentNullException.ThrowIfNull(p);
            double[] values = [p.Mass, p.Length, p.Drag, p.Fuel, p.Thrust, p.Flow, p.Torque, p.Damping];
            if (values.Any(x => !double.IsFinite(x) || x < 0) || p.Mass == 0 || p.Length == 0 ||
                !Enum.IsDefined(p.Kind) || (p.Kind == PartKind.Pod) != (i == 0) ||
                (p.Kind == PartKind.Separator) != (i > 0 && Parts[i - 1].Kind == PartKind.Engine) ||
                (p.Kind == PartKind.Tank) != (p.Fuel > 0) ||
                (p.Kind == PartKind.Engine) != (p.Thrust > 0) ||
                (p.Kind == PartKind.Engine) != (p.Flow > 0))
                throw new ArgumentException($"Invalid part or connection at {i}");
            dry += p.Mass;
            drag += p.Drag;
            damping += p.Damping;
            fuel += p.Fuel;
            if (p.Kind != PartKind.Engine) continue;
            if (fuel == 0) throw new ArgumentException("Each stage needs a tank.");
            // Inactive stages retain their propellant as payload.
            stages.Add(new(new(dry + reserve, fuel, p.Thrust, p.Flow, drag), start, i, damping));
            reserve += fuel;
            fuel = 0;
            start = i + 1;
        }
        if (start != Parts.Count) throw new ArgumentException("Stack must end with an engine.");
    }

    internal MassProperties Measure(int index, double remaining)
    {
        var stage = Active(index);
        double mass = 0, moment = 0, second = 0, offset = 0;
        for (int i = 0; i <= stage.End; i++)
        {
            var p = Parts[i];
            double m = p.Mass + p.Fuel * (i < stage.Start ? 1 : remaining / stage.Vehicle.Fuel);
            double center = offset + p.Length / 2;
            mass += m;
            moment += m * center;
            second += m * (center * center + p.Length * p.Length / 12);
            offset += p.Length;
        }
        return new(mass, moment / mass, second - moment * moment / mass);
    }
}
