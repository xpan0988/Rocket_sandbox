using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sim;

public sealed record Port(Vec Point, double Angle, bool Radial)
{
    public double Size { get; init; } = 2;
    public bool Matches(Port other) => Radial == other.Radial && Size == other.Size;
}
[JsonConverter(typeof(JsonStringEnumConverter<Shape>))]
public enum Shape { Cylinder, Cone, Dome, Nozzle, Truss }
public sealed record Geometry(Shape Shape, double Top, double Bottom, double Length, double Exit = 0);
public enum Resource { Liquid, Solid, Electricity }

public sealed record Definition(string Id, PartKind Kind, double Dry, double Width, double Height,
    double Cd, double Area, double Tolerance, IReadOnlyDictionary<string, Port> Ports,
    double Capacity = 0, double Sea = 0, double Vacuum = 0, double Flow = 0, double Gimbal = 0,
    double Wheel = 0, double Lift = 0, double Impulse = 0)
{
    public Geometry Geometry { get; init; } = new(Shape.Cylinder, Width, Width, Height);
    public double WaterTolerance { get; init; } = 9;
    public double Stroke { get; init; }
    public double HeatFactor { get; init; } = 1;
    public double MaxTemperature { get; init; } = 880;
    public double CanopyArea { get; init; }
    public double OpenLimit { get; init; }
    public double Inflation { get; init; }
    public IReadOnlyDictionary<Resource, double> Resources { get; init; } =
        new Dictionary<Resource, double>();
    public bool IsMotor => Kind is PartKind.Engine or PartKind.Solid;
    public bool IsRoot => Kind is PartKind.Pod or PartKind.Probe;
    public bool Stageable => IsMotor || Kind is PartKind.Separator or PartKind.Chute or PartKind.Fairing;
    public Resource Propellant => Kind == PartKind.Solid ? Resource.Solid : Resource.Liquid;
    private double legacyCapacity = Capacity;
    public double Amount => Resources.GetValueOrDefault(Propellant, legacyCapacity);
    [Obsolete("Use Resources or Amount")]
    public double Capacity { get => Amount; init => legacyCapacity = value; }
    private sealed record FileData(int Version, Definition[] Parts);
    public static IReadOnlyDictionary<string, Definition> Catalog(string json)
    {
        if (json.TrimStart().StartsWith("[", StringComparison.Ordinal))
            throw new JsonException("旧版零件目录不兼容，请使用 Version 2 目录。旧蓝图可直接传给 Blueprint.Parse。");
        var file = JsonSerializer.Deserialize<FileData>(json);
        if (file?.Version != 2 || file.Parts is not { Length: > 0 }) throw new JsonException("Expected parts catalog Version 2");
        var items = file.Parts;
        foreach (var p in items)
        {
            if (p == null || p.Resources == null || string.IsNullOrWhiteSpace(p.Id)) throw new JsonException("Missing part or resource data");
            double[] values = [p.Dry, p.Width, p.Height, p.Cd, p.Area, p.Tolerance, p.Amount, p.Sea, p.Vacuum, p.Flow, p.Gimbal, p.Wheel, p.Lift, p.Impulse];
            if (values.Any(v => v < 0 || !double.IsFinite(v)) || p.Dry * p.Width * p.Height <= 0 ||
               !Enum.IsDefined(p.Kind) || p.Ports is null || p.Ports.Count == 0 ||
               (p.IsMotor && (p.Flow <= 0 || p.Vacuum <= 0)) ||
               (p.Kind is PartKind.Tank or PartKind.Solid && p.Amount <= 0) ||
               p.Geometry is not { } geo || geo.Length != p.Height || !Enum.IsDefined(geo.Shape) ||
               geo.Top < 0 || geo.Bottom < 0 || Math.Max(geo.Top, geo.Bottom) > p.Width ||
               (p.IsMotor && (geo.Exit <= 0 || geo.Exit > p.Width)) ||
               p.Ports.Values.Any(port => port == null || port.Size <= 0 || !double.IsFinite(port.Size)) || p.Resources.Any(r => r.Value < 0 || !Enum.IsDefined(r.Key) || (r.Key == Resource.Solid && p.Kind != PartKind.Solid) || (r.Key == Resource.Liquid && p.Kind != PartKind.Tank)) ||
               p.MaxTemperature <= 0 || p.HeatFactor < 0 || p.WaterTolerance <= 0 ||
               (p.Kind == PartKind.Chute && (p.CanopyArea <= 0 || p.OpenLimit <= 0 || p.Inflation <= 0)) ||
               (p.Kind == PartKind.Leg && p.Stroke <= 0)) throw new JsonException(p.Id);
        }
        return items.ToDictionary(p => p.Id, p => p with
        {
            Resources = new System.Collections.ObjectModel.ReadOnlyDictionary<Resource, double>(new Dictionary<Resource, double>(p.Resources)),
            Ports = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Port>(new Dictionary<string, Port>(p.Ports))
        });
    }
}
public sealed record Mount(int Id, string Type, int Parent = 0, string Socket = "", string Plug = "");
public sealed record Node(Mount Mount, Definition Part, Vec Position, double Angle, int Circuit, int Depth)
{
    public int Id => Mount.Id;
    public int Parent => Mount.Parent;
}
public sealed record DeltaV(double Sea, double Vacuum);
public sealed record Statistics(double Mass, double Twr, Vec Center, Vec Pressure, IReadOnlyList<DeltaV> Stages);

public sealed class Blueprint(IReadOnlyDictionary<string, Definition> catalog)
{
    readonly Dictionary<int, Node> nodes = [];
    int next = 1;
    public IReadOnlyCollection<Node> Nodes => nodes.Values;
    public Node this[int id] => nodes[id];
    public List<int[]>? CustomStages { get; set; }
    public int Add(string type, int parent = 0, string socket = "", string plug = "top")
    {
        var mount = new Mount(next, type, parent, socket, parent == 0 ? "" : plug);
        Insert(mount);
        return mount.Id;
    }
    void Insert(Mount m)
    {
        if (m.Id <= 0 || m.Id == int.MaxValue) throw new ArgumentException("Invalid id");
        var part = catalog[m.Type];
        var n = new Node(m, part, default, 0, m.Id, 0);
        if (m.Parent != 0)
        {
            var p = nodes[m.Parent];
            var a = p.Part.Ports[m.Socket];
            var b = part.Ports[m.Plug];
            if (!a.Matches(b)) throw new ArgumentException($"连接类型或尺寸不匹配 {m.Parent}.{m.Socket} ({a.Size}) / {m.Type}.{m.Plug} ({b.Size})");
            if (nodes.Values.Any(v => v.Parent == p.Id && v.Mount.Socket == m.Socket) ||
               (p.Parent != 0 && p.Mount.Plug == m.Socket)) throw new ArgumentException("连接点已占用");
            double angle = Math.IEEERemainder(p.Angle + a.Angle + Math.PI - b.Angle, Math.Tau);
            bool cut = part.Kind == PartKind.Separator;
            n = new(m, part, p.Position + a.Point.Rotate(p.Angle) - b.Point.Rotate(angle), angle,
                part.Kind == PartKind.Solid ? -m.Id : cut ? m.Id : p.Part.Kind == PartKind.Solid ? m.Id : p.Circuit, p.Depth + (cut && !b.Radial ? 1 : 0));
        }
        nodes.Add(m.Id, n);
        next = Math.Max(next, m.Id + 1);
    }
    public int[] Symmetry(int parent, string type, int count)
    {
        string[] sockets = count switch { 2 => ["left", "right"], 4 => ["leftA", "rightA", "leftB", "rightB"], _ => throw new ArgumentOutOfRangeException(nameof(count)) };
        int start = next;
        try { return sockets.Select(s => Add(type, parent, s, s.StartsWith("left", StringComparison.Ordinal) ? "right" : "left")).ToArray(); }
        catch { for (int i = start; i < next; i++) nodes.Remove(i); next = start; throw; }
    }
    internal IEnumerable<Node> Ordered() => nodes.Values.OrderBy(n => n.Id);
    internal HashSet<int> Branch(int root)
    {
        HashSet<int> result = [root];
        Queue<int> pending = new();
        pending.Enqueue(root);
        while (pending.TryDequeue(out int id))
            foreach (var n in nodes.Values)
                if (n.Parent == id && result.Add(n.Id)) pending.Enqueue(n.Id);
        return result;
    }
    public void Remove(int id)
    {
        var ids = Branch(id);
        foreach (int key in ids) nodes.Remove(key);
        if (CustomStages != null) CustomStages = CustomStages.Select(s => s.Where(x => !ids.Contains(x)).ToArray()).Where(s => s.Length > 0).ToList();
    }
    public void Move(int id, int parent, string socket, string plug)
    {
        var mount = nodes[id].Mount with { Parent = parent, Socket = socket, Plug = plug };
        var copy = new Blueprint(catalog);
        copy.Load(nodes.Values.Select(n => n.Id == id ? mount : n.Mount));
        nodes.Clear();
        foreach (var n in copy.nodes) nodes.Add(n.Key, n.Value);
    }
    void Load(IEnumerable<Mount> mounts)
    {
        var pending = mounts.ToList();
        while (pending.Count > 0)
            if (pending.RemoveAll(m =>
            {
                if (m.Parent != 0 && !nodes.ContainsKey(m.Parent)) return false;
                Insert(m); return true;
            }) == 0) throw new JsonException("Missing parent or cycle");
    }
    public int[][] Stages() => CustomStages?.Select(s => s.ToArray()).ToArray() ??
        Ordered().Where(n => n.Part.Stageable)
        .GroupBy(n => n.Part.Kind switch
        {
            PartKind.Separator when n.Parent != 0 && n.Part.Ports[n.Mount.Plug].Radial => 4 * n.Depth + 2,
            PartKind.Separator => 4 * (n.Depth - 1) + 3,
            PartKind.Fairing => 1,
            PartKind.Chute => 0,
            _ => 4 * n.Depth + 3
        })
        .OrderByDescending(g => g.Key).Select(g => g.Select(n => n.Id).ToArray()).ToArray();

    static bool Overlap(Node a, Node b)
    {
        var d = b.Position - a.Position;
        if (Math.Abs(d.X) + Math.Abs(d.Y) > a.Part.Width + a.Part.Height + b.Part.Width + b.Part.Height) return false;
        Vec u = new Vec(1, 0).Rotate(a.Angle), v = new Vec(1, 0).Rotate(b.Angle);
        bool Intersects(Vec axis) => 2 * Math.Abs(d.Dot(axis)) + 1e-7 <
            Math.Abs(axis.Dot(u)) * a.Part.Height + Math.Abs(axis.Cross(u)) * a.Part.Width +
            Math.Abs(axis.Dot(v)) * b.Part.Height + Math.Abs(axis.Cross(v)) * b.Part.Width;
        return Intersects(u) && Intersects(u.Tangent) && Intersects(v) && Intersects(v.Tangent);
    }
    public List<string> Validate()
    {
        List<string> errors = [];
        var all = Ordered().ToArray();
        if (all.Count(n => n.Parent == 0) != 1 || all.Count(n => n.Part.IsRoot) != 1 ||
            !all.Any(n => n.Parent == 0 && n.Part.IsRoot)) errors.Add("必须有且只有一个根指令舱或探测器");
        var fuel = all.Where(n => n.Part.Kind == PartKind.Tank && n.Part.Amount > 0).Select(n => n.Circuit).ToHashSet();
        for (int i = 0; i < all.Length; i++)
        {
            var n = all[i];
            if (n.Part.Kind == PartKind.Fairing && all.Any(child => child.Parent == n.Id)) errors.Add($"整流罩 {n.Id} 必须位于末端");
            if (n.Part.Kind == PartKind.Engine && !fuel.Contains(n.Circuit)) errors.Add($"发动机 {n.Id} 没有燃料来源");
            for (int j = 0; j < i; j++) if (Overlap(n, all[j])) errors.Add($"零件重叠 {n.Id}/{all[j].Id}");
        }
        HashSet<int> seen = [], removed = [];
        foreach (var stage in Stages())
        {
            foreach (int id in stage)
                if (nodes.TryGetValue(id, out var n) && n.Part.Kind == PartKind.Separator) removed.UnionWith(Branch(id));
            foreach (int id in stage)
                if (!seen.Add(id) || !nodes.TryGetValue(id, out var n) || !n.Part.Stageable ||
                  (n.Part.Kind != PartKind.Separator && removed.Contains(id))) errors.Add($"无效分级 {id}");
        }
        return errors;
    }

    public Statistics Stats(double gravity)
    {
        double mass = 0, area = 0, twr = 0;
        Vec center = default, pressure = default;
        var all = Ordered().ToArray();
        foreach (var n in all)
        {
            double m = n.Part.Dry + n.Part.Amount, a = n.Part.Cd * n.Part.Area + n.Part.Lift;
            mass += m; center += n.Position * m; area += a; pressure += n.Position * a;
        }
        if (!double.IsFinite(gravity) || gravity <= 0) throw new ArgumentOutOfRangeException(nameof(gravity));
        var live = all.ToList();
        var fuel = all.GroupBy(n => n.Circuit).ToDictionary(g => g.Key, g => g.Sum(n => n.Part.Amount));
        List<DeltaV> dv = [];
        foreach (var group in Stages())
        {
            foreach (var id in group.Where(id => nodes[id].Part.Kind == PartKind.Separator))
            {
                var cut = Branch(id);
                live.RemoveAll(n => cut.Contains(n.Id));
            }
            double initial = live.Sum(n => n.Part.Dry) + live.Select(n => n.Circuit).Distinct().Sum(c => fuel[c]);
            var engines = live.Where(n => n.Part.IsMotor && group.Contains(n.Id) && fuel[n.Circuit] > 0).ToArray();
            if (dv.Count == 0 && initial > 0) twr = engines.Sum(n => n.Part.Sea * Math.Cos(n.Angle)) / (initial * gravity);
            // Integrate ideal delta-v piecewise as parallel circuits run dry at different times.
            var ends = engines.GroupBy(n => n.Circuit).Select(g => new
            {
                Circuit = g.Key,
                End = fuel[g.Key] / g.Sum(n => n.Part.Flow),
                Sea = g.Sum(n => n.Part.Sea),
                Vac = g.Sum(n => n.Part.Vacuum),
                Flow = g.Sum(n => n.Part.Flow)
            }).OrderBy(item => item.End).ToArray();
            double sea = ends.Sum(g => g.Sea), vac = ends.Sum(g => g.Vac), flow = ends.Sum(g => g.Flow);
            double elapsed = 0, dSea = 0, dVac = 0;
            foreach (var groupEnd in ends)
            {
                double final = initial - (groupEnd.End - elapsed) * flow;
                double k = Math.Log(initial / final) / flow;
                dSea += sea * k; dVac += vac * k;
                elapsed = groupEnd.End; initial = final;
                fuel[groupEnd.Circuit] = 0;
                sea -= groupEnd.Sea; vac -= groupEnd.Vac; flow -= groupEnd.Flow;
            }
            dv.Add(new(dSea, dVac));
        }
        return new(mass, twr, mass > 0 ? center / mass : default, area > 0 ? pressure / area : default, dv);
    }
    record FileData(int Version, Mount[] Nodes, List<int[]>? Stages);
    public string ToJson() => JsonSerializer.Serialize(new FileData(2, Ordered().Select(n => n.Mount).ToArray(), CustomStages));
    public static Blueprint Parse(string json, IReadOnlyDictionary<string, Definition> catalog)
    {
        var b = new Blueprint(catalog);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("Version", out _) && doc.RootElement.TryGetProperty("Stack", out var stack))
        {
            int parent = 0;
            foreach (var item in stack.EnumerateArray())
            {
                if (item.GetString() == "fins") { b.Symmetry(parent, "fin", 2); continue; }
                parent = b.Add(item.GetString() switch { "upper" => "vac", "booster" => "sea", "coupler" => "joint", "fins" => "fin", var k => k! }, parent, "bottom");
            }
            return b;
        }
        var file = JsonSerializer.Deserialize<FileData>(json);
        if (file?.Version is not (1 or 2) || file.Nodes == null) throw new JsonException("Unsupported blueprint version");
        b.Load(file.Nodes); b.CustomStages = file.Stages;
        return b;
    }
}
