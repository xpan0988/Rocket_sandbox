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
        Examples.Add(("示例：侧挂助推三级", BoosterExample().ToJson()));
        foreach (var (file, name) in new[] { ("flights/scaled.json", "示例：两级（缩小比例试飞）"), ("flights/real.json", "示例：两级（真实比例试飞）") })
        {
            try
            {
                using var doc = JsonDocument.Parse(Read(file));
                Examples.Add((name, doc.RootElement.GetProperty("Blueprint").GetRawText()));
            }
            catch (Exception e) { GD.PushWarning($"示例 {file} 读取失败：{e.Message}"); }
        }
    }

    /// <summary>Core stage with two radial boosters; staging is customised so core and boosters light together.</summary>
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
            int t = b.Add("tank", s, left ? "left" : "right", left ? "right" : "left");
            boosters.Add(b.Add("sea", t, "bottom"));
            b.Add("nose", t, "top", "bottom");
            b.Add("fin", t, left ? "leftB" : "rightB", left ? "right" : "left");
        }
        var first = new List<int>(boosters) { sea };
        b.CustomStages = new List<int[]> { first.ToArray(), sides, new[] { joint, vac } };
        return b;
    }

    public static string PartName(string id) => id switch
    {
        "pod" => "指令舱",
        "tank" => "燃料箱",
        "long" => "长燃料箱",
        "sea" => "主发动机",
        "vac" => "真空发动机",
        "joint" => "级间分离器",
        "side" => "侧挂分离器",
        "fin" => "翼片",
        "nose" => "鼻锥",
        _ => id
    };

    public static string KindName(PartKind k) => k switch
    {
        PartKind.Pod => "指令舱",
        PartKind.Tank => "燃料箱",
        PartKind.Engine => "发动机",
        PartKind.Separator => "分离器",
        PartKind.Fins => "翼片",
        PartKind.Nose => "鼻锥",
        _ => k.ToString()
    };
}
