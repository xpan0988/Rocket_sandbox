using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Staging editor. Stage 1 fires first. Tap a chip then tap "移到这里", or drag a chip onto a stage.
/// Any change writes Blueprint.CustomStages.</summary>
public partial class StagePanel : VBoxContainer
{
    readonly Workshop ws;
    int chosen;

    public StagePanel(Workshop ws) { this.ws = ws; AddThemeConstantOverride("separation", 8); }

    List<List<int>> Working() => ws.Ed.CurrentStages().Select(s => s.ToList()).ToList();

    void Commit(List<List<int>> stages)
    {
        chosen = 0;
        ws.Ed.SetStages(stages);
        ws.Changed();
    }

    public void MoveTo(int id, int stage)
    {
        var s = Working();
        foreach (var list in s) list.Remove(id);
        if (stage >= s.Count) s.Add(new List<int>());
        s[stage].Add(id);
        Commit(s);
    }

    public void Rebuild()
    {
        foreach (var c in GetChildren()) { RemoveChild(c); c.QueueFree(); }
        var stages = Working();
        var bp = ws.Ed.Bp;
        var head = new HBoxContainer();
        head.AddChild(UiKit.Label(bp.CustomStages == null ? "分级（默认）" : "分级（自定义）", 20));
        head.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
        var reset = UiKit.Button("恢复默认", () => { ws.Ed.ResetStages(); ws.Changed(); }, 0, 15);
        reset.Disabled = bp.CustomStages == null;
        reset.CustomMinimumSize = new Vector2(0, 44);
        head.AddChild(reset);
        AddChild(head);
        AddChild(Wrap(UiKit.Label("第 1 级最先触发。同一级里先分离，再点燃发动机。点选部件后点「移到这里」，或直接拖动。", 13, UiKit.Dim)));

        for (int i = 0; i < stages.Count; i++) AddChild(Card(stages, i));
        AddChild(Card(stages, stages.Count));
        var pool = ws.Ed.Unstaged();
        if (pool.Count > 0)
        {
            var box = new VBoxContainer();
            box.AddChild(UiKit.Label($"未分级（不会被激活）：{pool.Count}", 15, UiKit.Bad));
            var flow = new HFlowContainer();
            foreach (int id in pool) flow.AddChild(Chip(id, -1));
            box.AddChild(flow);
            AddChild(UiKit.PanelBox(box));
        }
    }

    static Label Wrap(Label l) { l.AutowrapMode = TextServer.AutowrapMode.WordSmart; l.CustomMinimumSize = new Vector2(Workshop.RightWidth - 40, 0); return l; }

    Control Card(List<List<int>> stages, int index)
    {
        bool extra = index == stages.Count;
        var card = new StageCard(this, index);
        var body = new VBoxContainer();
        var row = new HBoxContainer();
        var title = UiKit.Label(extra ? "＋ 新的一级" : $"第 {index + 1} 级", 17, extra ? UiKit.Dim : UiKit.Text);
        title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        row.AddChild(title);
        HFlowContainer? tools = null;
        if (!extra)
        {
            string dv = ws.Stats is { } st && index < st.Stages.Count ? $"真空 Δv {st.Stages[index].Vacuum:0} m/s" : "";
            row.AddChild(UiKit.Label(dv, 14, UiKit.Dim));
            tools = new HFlowContainer();
            tools.AddChild(Small("▲ 提前", index > 0, () => { var s = Working(); (s[index - 1], s[index]) = (s[index], s[index - 1]); Commit(s); }, "与上一级交换顺序"));
            tools.AddChild(Small("▼ 推后", index + 1 < stages.Count, () => { var s = Working(); (s[index + 1], s[index]) = (s[index], s[index + 1]); Commit(s); }, "与下一级交换顺序"));
            tools.AddChild(Small("合并下一级", index + 1 < stages.Count, () => { var s = Working(); s[index].AddRange(s[index + 1]); s.RemoveAt(index + 1); Commit(s); }, "与下一级合并为同时触发"));
        }
        body.AddChild(row);
        if (tools != null) body.AddChild(tools);
        if (!extra)
        {
            var flow = new HFlowContainer();
            foreach (int id in stages[index]) flow.AddChild(Chip(id, index));
            body.AddChild(flow);
        }
        bool canMove = chosen != 0 && (extra || !stages[index].Contains(chosen));
        if (canMove)
        {
            var b = UiKit.Button("移到这里", () => MoveTo(chosen, index), 0, 15);
            UiKit.Accentuate(b, new Color(0.25f, 0.45f, 0.3f));
            body.AddChild(b);
        }
        card.AddChild(body);
        return card;
    }

    Button Small(string text, bool enabled, Action act, string tip)
    {
        var b = UiKit.Button(text, act, 0, 14);
        b.CustomMinimumSize = new Vector2(0, 44);
        b.Disabled = !enabled;
        b.TooltipText = tip;
        return b;
    }

    Control Chip(int id, int stage)
    {
        var n = ws.Ed.Bp[id];
        var chip = new StageChip(id);
        chip.Text = $"{GameData.PartName(n.Part.Id)} #{id}";
        chip.CustomMinimumSize = new Vector2(0, 44);
        chip.AddThemeFontSizeOverride("font_size", 15);
        if (id == chosen) UiKit.Accentuate(chip, new Color(0.75f, 0.4f, 0.12f));
        chip.Pressed += () => { chosen = chosen == id ? 0 : id; ws.Highlight = id; Rebuild(); ws.Redraw(); };
        chip.MouseEntered += () => { ws.Highlight = id; ws.Redraw(); };
        chip.MouseExited += () => { ws.Highlight = 0; ws.Redraw(); };
        return chip;
    }
}

public partial class StageChip : Button
{
    public readonly int PartId;
    public StageChip(int id) { PartId = id; FocusMode = FocusModeEnum.None; }
    public override Variant _GetDragData(Vector2 atPosition)
    {
        var preview = new Label { Text = Text };
        preview.AddThemeFontSizeOverride("font_size", 16);
        SetDragPreview(preview);
        return PartId;
    }
}

public partial class StageCard : PanelContainer
{
    readonly StagePanel panel;
    readonly int index;
    public StageCard(StagePanel panel, int index) { this.panel = panel; this.index = index; MouseFilter = MouseFilterEnum.Pass; }
    public override bool _CanDropData(Vector2 atPosition, Variant data) => data.VariantType == Variant.Type.Int;
    public override void _DropData(Vector2 atPosition, Variant data) => panel.CallDeferred(nameof(StagePanel.MoveTo), data.AsInt32(), index);
}
