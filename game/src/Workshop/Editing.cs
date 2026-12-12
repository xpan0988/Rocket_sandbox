using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Sim;

namespace RocketSandbox;

/// <summary>A place where a dragged part can attach: one or more (parent, socket, plug) mounts.</summary>
public sealed record Placement(int Parent, string Socket, string Plug, Vec Position, double Angle);
public sealed record Snap(string Type, IReadOnlyList<Placement> Mounts, int Symmetry, bool Mirror)
{
    public Placement Primary => Mounts[0];
}

/// <summary>Editor-side model around a Blueprint: placement geometry, symmetry groups and undo.
/// All structural changes go through the Blueprint API; this class never edits nodes directly.</summary>
public sealed class Editing
{
    public Blueprint Bp { get; private set; }
    public string World = "scaled";
    /// <summary>Symmetry groups created by mirrored placement; value = members with their side (left = true).</summary>
    public List<Dictionary<int, bool>> Groups = new();
    readonly Stack<string> undo = new();
    readonly Stack<string> redo = new();

    public Editing(Blueprint bp) { Bp = bp; }

    public static IReadOnlyDictionary<string, Definition> Catalog => GameData.Catalog;

    // ---------- persistence ----------
    record SymFile(List<Dictionary<int, bool>> Groups);
    public string GroupsJson() => JsonSerializer.Serialize(new SymFile(Groups));
    public void LoadGroups(string? json)
    {
        Groups = new();
        if (string.IsNullOrEmpty(json)) return;
        try { Groups = JsonSerializer.Deserialize<SymFile>(json)?.Groups ?? new(); } catch { Groups = new(); }
        Prune();
    }

    string Snapshot() => JsonSerializer.Serialize(new[] { Bp.ToJson(), GroupsJson(), World });
    void Restore(string snap)
    {
        var parts = JsonSerializer.Deserialize<string[]>(snap)!;
        Bp = Blueprint.Parse(parts[0], Catalog);
        LoadGroups(parts[1]);
        World = parts[2];
    }

    public void Checkpoint() { undo.Push(Snapshot()); redo.Clear(); if (undo.Count > 200) TrimUndo(); }
    void TrimUndo() { var keep = undo.Take(150).Reverse().ToArray(); undo.Clear(); foreach (var s in keep) undo.Push(s); }
    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;
    public void Undo() { if (undo.Count == 0) return; redo.Push(Snapshot()); Restore(undo.Pop()); }
    public void Redo() { if (redo.Count == 0) return; undo.Push(Snapshot()); Restore(redo.Pop()); }

    public void Replace(Blueprint bp, string? groups = null)
    {
        Checkpoint();
        Bp = bp;
        LoadGroups(groups);
    }

    // ---------- geometry ----------
    public static string Swap(string s) =>
        s.StartsWith("left", StringComparison.Ordinal) ? "right" + s[4..] :
        s.StartsWith("right", StringComparison.Ordinal) ? "left" + s[5..] : s;

    public bool Occupied(SimNode n, string socket) =>
        Bp.Nodes.Any(c => c.Parent == n.Id && c.Mount.Socket == socket) || (n.Parent != 0 && n.Mount.Plug == socket);

    /// <summary>The part's port that plugs into <paramref name="socket"/>, or null if none matches its family (Port.Matches).</summary>
    public static string? PlugFor(Definition part, Port socket, string socketName)
    {
        string? preferred = socket.Radial
            ? (socketName.StartsWith("left", StringComparison.Ordinal) ? "right" : socketName.StartsWith("right", StringComparison.Ordinal) ? "left" : null)
            : socketName == "top" ? "bottom" : "top"; // bottom, bayL and bayR all take the part's top
        if (preferred != null && part.Ports.TryGetValue(preferred, out var p) && socket.Matches(p)) return preferred;
        return part.Ports.Where(kv => socket.Matches(kv.Value)).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>Free sockets of the right kind (axial/radial) whose size family differs from every port of the part.</summary>
    public int SizeMismatches(string type)
    {
        var part = Catalog[type];
        int n = 0;
        foreach (var node in Bp.Nodes)
            foreach (var (socket, port) in node.Part.Ports)
                if (!Occupied(node, socket) && part.Ports.Values.Any(q => q.Radial == port.Radial) && PlugFor(part, port, socket) == null) n++;
        return n;
    }

    public static (Vec Position, double Angle) Pose(SimNode parent, string socket, Definition part, string plug)
    {
        var a = parent.Part.Ports[socket];
        var b = part.Ports[plug];
        double angle = Math.IEEERemainder(parent.Angle + a.Angle + Math.PI - b.Angle, Math.Tau);
        return (parent.Position + a.Point.Rotate(parent.Angle) - b.Point.Rotate(angle), angle);
    }

    public HashSet<int> Branch(int root)
    {
        var result = new HashSet<int> { root };
        bool grew = true;
        while (grew)
        {
            grew = false;
            foreach (var n in Bp.Nodes)
                if (n.Parent != 0 && result.Contains(n.Parent) && result.Add(n.Id)) grew = true;
        }
        return result;
    }

    public Dictionary<int, bool>? GroupOf(int id) => Groups.FirstOrDefault(g => g.ContainsKey(id));

    /// <summary>All attachment options for a part type, given the symmetry mode, excluding a moving subtree.</summary>
    public List<Snap> Options(string type, int symmetry, HashSet<int>? exclude = null)
    {
        var part = Catalog[type];
        var list = new List<Snap>();
        foreach (var n in Bp.Nodes)
        {
            if (exclude != null && exclude.Contains(n.Id)) continue;
            if (symmetry > 1 && exclude == null)
            {
                string[] sockets = symmetry == 2 ? new[] { "left", "right" } : new[] { "leftA", "rightA", "leftB", "rightB" };
                if (!sockets.All(s => n.Part.Ports.TryGetValue(s, out var port) && port.Radial && !Occupied(n, s))) continue;
                if (!part.Ports.TryGetValue("left", out var pl) || !part.Ports.TryGetValue("right", out var pr)) continue;
                if (!sockets.All(s => n.Part.Ports[s].Matches(s.StartsWith("left", StringComparison.Ordinal) ? pr : pl))) continue;
                var mounts = sockets.Select(s =>
                {
                    string plug = s.StartsWith("left", StringComparison.Ordinal) ? "right" : "left";
                    var (pos, ang) = Pose(n, s, part, plug);
                    return new Placement(n.Id, s, plug, pos, ang);
                }).ToList();
                list.Add(new Snap(type, mounts, symmetry, false));
                continue;
            }
            foreach (var (socket, port) in n.Part.Ports)
            {
                if (Occupied(n, socket)) continue;
                var plug = PlugFor(part, port, socket);
                if (plug == null) continue;
                var (pos, ang) = Pose(n, socket, part, plug);
                var mounts = new List<Placement> { new(n.Id, socket, plug, pos, ang) };
                bool mirror = false;
                if (exclude == null && GroupOf(n.Id) is { } group && group.Count > 1)
                {
                    bool side = group[n.Id];
                    var extra = new List<Placement>();
                    foreach (var (other, otherSide) in group)
                    {
                        if (other == n.Id || !Bp.Nodes.Any(x => x.Id == other)) continue;
                        var on = Bp[other];
                        string s2 = otherSide == side ? socket : Swap(socket), p2 = otherSide == side ? plug : Swap(plug);
                        if (!on.Part.Ports.TryGetValue(s2, out var sp) || !part.Ports.TryGetValue(p2, out var pp2) || !sp.Matches(pp2) || Occupied(on, s2)) { extra = null!; break; }
                        var (pp, aa) = Pose(on, s2, part, p2);
                        extra.Add(new Placement(other, s2, p2, pp, aa));
                    }
                    if (extra != null) { mounts.AddRange(extra); mirror = true; }
                }
                list.Add(new Snap(type, mounts, 1, mirror));
            }
        }
        return list;
    }

    // ---------- mutations (all through Blueprint; exceptions carry the rejection reason) ----------
    public string Place(Snap snap)
    {
        Checkpoint();
        try
        {
            if (Bp.Nodes.Count == 0)
            {
                Bp.Add(snap.Type);
                return "";
            }
            if (snap.Symmetry > 1)
            {
                int[] ids = Bp.Symmetry(snap.Primary.Parent, snap.Type, snap.Symmetry);
                var g = new Dictionary<int, bool>();
                foreach (int id in ids) g[id] = Bp[id].Mount.Socket.StartsWith("left", StringComparison.Ordinal);
                Groups.Add(g);
                return "";
            }
            var created = new Dictionary<int, bool>();
            var parentGroup = GroupOf(snap.Primary.Parent);
            foreach (var m in snap.Mounts)
            {
                int id = Bp.Add(snap.Type, m.Parent, m.Socket, m.Plug);
                created[id] = parentGroup != null && parentGroup.TryGetValue(m.Parent, out bool s) && s;
            }
            if (created.Count > 1) Groups.Add(created);
            return "";
        }
        catch (Exception e)
        {
            Undo(); redo.Clear();
            return Reason(e);
        }
    }

    public string PlaceRoot(string type)
    {
        if (!Catalog[type].IsRoot) return "第一个零件必须是指令舱或探测器核心";
        Checkpoint();
        try { Bp.Add(type); return ""; }
        catch (Exception e) { Undo(); redo.Clear(); return Reason(e); }
    }

    public string Move(int id, Placement to)
    {
        Checkpoint();
        try
        {
            Bp.Move(id, to.Parent, to.Socket, to.Plug);
            foreach (var g in Groups) g.Remove(id);
            Prune();
            return "";
        }
        catch (Exception e)
        {
            Undo(); redo.Clear();
            return Reason(e);
        }
    }

    /// <summary>Removes a part and its branch; symmetric siblings go with it. Returns the number of parts removed.</summary>
    public int Remove(int id, bool withSiblings = true)
    {
        Checkpoint();
        var roots = new List<int> { id };
        if (withSiblings && GroupOf(id) is { } g) roots = g.Keys.ToList();
        int count = 0;
        foreach (int r in roots)
        {
            if (!Bp.Nodes.Any(n => n.Id == r)) continue;
            count += Branch(r).Count;
            Bp.Remove(r);
        }
        Prune();
        return count;
    }

    void Prune()
    {
        var alive = Bp.Nodes.Select(n => n.Id).ToHashSet();
        foreach (var g in Groups)
            foreach (var k in g.Keys.ToList())
                if (!alive.Contains(k)) g.Remove(k);
        Groups.RemoveAll(g => g.Count < 2);
    }

    public static string Reason(Exception e) => e switch
    {
        KeyNotFoundException => "连接点不存在或零件类型未知",
        ArgumentOutOfRangeException => "该零件不支持这种对称放置",
        ArgumentException a when !string.IsNullOrEmpty(a.Message) => a.Message.Split(" (Parameter")[0],
        JsonException => "环路或缺少父零件：" + e.Message,
        _ => e.Message
    };

    // ---------- staging ----------
    public List<int[]> CurrentStages() => Bp.Stages().Select(s => s.ToArray()).ToList();
    public List<int> Unstaged()
    {
        var staged = Bp.Stages().SelectMany(s => s).ToHashSet();
        return Bp.Nodes.Where(n => n.Part.Stageable && !staged.Contains(n.Id)).Select(n => n.Id).OrderBy(i => i).ToList();
    }

    public void SetStages(List<List<int>> stages)
    {
        Checkpoint();
        Bp.CustomStages = stages.Where(s => s.Count > 0).Select(s => s.ToArray()).ToList();
    }

    public void ResetStages() { Checkpoint(); Bp.CustomStages = null; }
}
