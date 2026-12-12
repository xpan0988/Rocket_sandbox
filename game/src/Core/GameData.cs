using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;
using Sim;
using FileAccess = Godot.FileAccess;

namespace RocketSandbox;

/// <summary>
/// Loads the simulation data files. In the editor the repository's data/ folder is read directly;
/// exported builds read the copy packed under res://data (see RocketSandbox.csproj, SyncSimData).
/// </summary>
public static class GameData
{
    public static IReadOnlyDictionary<string, Definition> Catalog { get; private set; } = new Dictionary<string, Definition>();
    public static readonly Dictionary<string, Planet> Worlds = new();
    public static readonly List<(string Name, string Json)> Examples = new();
    public static string Source { get; private set; } = "";

    public static readonly string[] WorldIds = { "scaled", "real" };
    public static string WorldName(string id) => id == "real" ? "真实比例地球" : "缩小比例地球";

    static string RepoData => Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "data"));

    public static string Read(string relative)
    {
        // Editor and `godot --path game` runs: always prefer the live repository files.
        if (OS.HasFeature("editor"))
        {
            string repo = Path.Combine(RepoData, relative);
            if (File.Exists(repo)) { Source = RepoData; return File.ReadAllText(repo); }
        }
        string packed = "res://data/" + relative;
        if (FileAccess.FileExists(packed)) { Source = "res://data"; return FileAccess.GetFileAsString(packed); }
        throw new FileNotFoundException($"找不到数据文件 {relative}（已查找 {RepoData} 与 res://data）");
    }

    public static void Load()
    {
        Catalog = Definition.Catalog(Read("parts/catalog.json"));
        foreach (var id in WorldIds)
            Worlds[id] = JsonSerializer.Deserialize<Planet>(Read(id + ".json")) ?? throw new JsonException(id);

        Examples.Clear();
        Examples.Add(("示例：固体侧挂助推三级", BoosterExample().ToJson()));
        foreach (var (file, name) in new[] { ("flights/scaled.json", "示例：两级（缩小比例试飞）"), ("flights/real.json", "示例：两级（真实比例试飞）") })
        {
            try
            {
                using var doc = JsonDocument.Parse(Read(file));
                Examples.Add((name, doc.RootElement.GetProperty("Blueprint").GetRawText()));
            }
            catch (Exception e) { GD.PushWarning($"示例 {file} 读取失败：{e.Message}"); }
        }
        Examples.Add(("示例：伞降回收舱", RecoveryExample().ToJson()));
    }

    /// <summary>Built-in example: liquid core, two solid side boosters with nose caps, vacuum upper stage.</summary>
    public static Blueprint BoosterExample()
    {
        var b = new Blueprint(Catalog);
        int pod = b.Add("pod");
        int tank = b.Add("tank", pod, "bottom");
        int tank2 = b.Add("tank", tank, "bottom");
        int vac = b.Add("vac", tank2, "bottom");
        int joint = b.Add("joint", vac, "bottom");
        int core = b.Add("long", joint, "bottom");
        int sea = b.Add("sea", core, "bottom");
        int[] sides = b.Symmetry(core, "side", 2);
        var boosters = new List<int>();
        foreach (int s in sides)
        {
            bool left = b[s].Mount.Socket.StartsWith("left", StringComparison.Ordinal);
            int t = b.Add("ember", s, left ? "left" : "right", left ? "right" : "left");
            boosters.Add(t);
            b.Add("cap", t, "top", "bottom");
            b.Add("fin", t, left ? "left" : "right", left ? "right" : "left");
        }
        var first = new List<int>(boosters) { sea };
        b.CustomStages = new List<int[]> { first.ToArray(), sides, new[] { joint, vac } };
        return b;
    }

    /// <summary>Recovery example: a liquid stage under a capsule with chute, heat shield and landing legs.
    /// The capsule separates before the chute opens, so it comes down light enough for the legs.
    /// <paramref name="capsuleOnly"/> gives just the capsule (used by the screenshot scenes).</summary>
    public static Blueprint RecoveryExample(bool capsuleOnly = false)
    {
        var b = new Blueprint(Catalog);
        int pod = b.Add("pod");
        int chute = b.Add("silk", pod, "top", "bottom");
        int tile = b.Add("tile", pod, "bottom");
        b.Symmetry(pod, "strut", 2);
        if (capsuleOnly)
        {
            b.CustomStages = new List<int[]> { new[] { chute } };
            return b;
        }
        int joint = b.Add("joint", tile, "bottom");
        int tank = b.Add("tank", joint, "bottom");
        int sea = b.Add("sea", tank, "bottom");
        b.CustomStages = new List<int[]> { new[] { sea }, new[] { joint }, new[] { chute } };
        return b;
    }

    public static string PartName(string id) => id switch
    {
        "pod" => "指令舱",
        "probe" => "探测器核心",
        "tank" => "燃料箱",
        "long" => "长燃料箱",
        "tank-s" => "小燃料箱",
        "long-s" => "小长燃料箱",
        "tank-l" => "大燃料箱",
        "long-l" => "大长燃料箱",
        "sea" => "主发动机",
        "vac" => "真空发动机",
        "vernier" => "小型游标发动机",
        "ember" => "固体助推器",
        "cluster" => "四米双发推力结构",
        "twin" => "两米双发推力结构",
        "joint" => "级间分离器",
        "joint-s" => "小分离器",
        "joint-l" => "大分离器",
        "side" => "侧挂分离器",
        "neck-s" => "1–2 m 转接段",
        "neck-l" => "2–4 m 转接段",
        "skirt" => "级间段",
        "fin" => "翼片",
        "nose" => "鼻锥",
        "nose-s" => "小鼻锥",
        "nose-l" => "大鼻锥",
        "cap" => "助推器头锥",
        "shell" => "整流罩",
        "silk" => "降落伞",
        "strut" => "着陆腿",
        "tile" => "防热底",
        _ => id
    };

    public static string KindName(PartKind k) => k switch
    {
        PartKind.Pod => "指令舱",
        PartKind.Probe => "探测器",
        PartKind.Tank => "燃料箱",
        PartKind.Engine => "液体发动机",
        PartKind.Solid => "固体助推器",
        PartKind.Mount => "推力结构",
        PartKind.Separator => "分离器",
        PartKind.Adapter => "转接段",
        PartKind.Interstage => "级间段",
        PartKind.Fins => "翼片",
        PartKind.Nose => "鼻锥",
        PartKind.SideNose => "助推器头锥",
        PartKind.Fairing => "整流罩",
        PartKind.Chute => "降落伞",
        PartKind.Leg => "着陆腿",
        PartKind.Shield => "防热罩",
        _ => k.ToString()
    };

    /// <summary>Workshop palette groups, in display order.</summary>
    public static readonly string[] Categories = { "指令与载荷", "燃料箱", "发动机", "推力结构", "固体助推器", "分离", "结构", "气动", "回收与着陆" };

    public static string Category(Definition d) => d.Kind switch
    {
        PartKind.Pod or PartKind.Probe or PartKind.Dock or PartKind.Solar => "指令与载荷",
        PartKind.Tank => "燃料箱",
        PartKind.Engine or PartKind.Rcs => "发动机",
        PartKind.Mount => "推力结构",
        PartKind.Solid => "固体助推器",
        PartKind.Separator => "分离",
        PartKind.Nose or PartKind.SideNose or PartKind.Fins or PartKind.Fairing => "气动",
        PartKind.Chute or PartKind.Leg or PartKind.Shield => "回收与着陆",
        _ => "结构"
    };

    /// <summary>Liquid and solid propellant held by a part state.</summary>
    public static double Liquid(PartState p) => p.Resources.GetValueOrDefault(Resource.Liquid);
    public static double Solid(PartState p) => p.Resources.GetValueOrDefault(Resource.Solid);
    public static double Propellant(PartState p) => Liquid(p) + Solid(p);
    /// <summary>Remaining fraction of the part's own propellant, or -1 for parts without one.</summary>
    public static double FuelFraction(Definition d, PartState p) => d.Amount > 0 ? p.Resources.GetValueOrDefault(d.Propellant) / d.Amount : -1;
}
