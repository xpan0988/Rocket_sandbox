using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Assembly bay: palette, canvas, stats, staging, save/load and one-tap launch.</summary>
public partial class Workshop : Control
{
    public Editing Ed { get; private set; }
    public Statistics? Stats { get; private set; }
    public List<string> Errors { get; private set; } = new();
    public HashSet<int> ProblemParts { get; private set; } = new();
    public int Selected, Highlight;
    public HashSet<int> HighlightSet = new();

    // Drag state
    public bool Dragging { get; private set; }
    public string DragType { get; private set; } = "";
    int moveId;
    public HashSet<int>? MovingBranch { get; private set; }
    public List<Snap> Options { get; private set; } = new();
    public Snap? Snapped { get; private set; }
    public Vector2 Pointer { get; private set; }

    int symmetry = 1;
    string designName = "未命名";
    BuildCanvas canvas = null!;
    StagePanel stagePanel = null!;
    VBoxContainer statsBox = null!, errorBox = null!, paletteBox = null!;
    Label toast = null!, nameLabel = null!, selectionLabel = null!;
    HBoxContainer selectionBar = null!;
    Button launch = null!, undoBtn = null!, redoBtn = null!;
    readonly Button[] symButtons = new Button[3];
    OptionButton worldPick = null!;
    Control palettePanel = null!;
    double toastTime;

    const string Dir = "user://blueprints";

    public Workshop()
    {
        SetAnchorsPreset(LayoutPreset.FullRect);
        Ed = new Editing(new Blueprint(GameData.Catalog));
    }

    public override void _Ready()
    {
        BuildUi();
        if (!TryLoad("_last", quiet: true)) LoadExample(0);
        canvas.CallDeferred(nameof(BuildCanvas.Fit));
    }

    // ---------------- UI ----------------
    void BuildUi()
    {
        var bg = new ColorRect { Color = new Color(0.035f, 0.045f, 0.065f) };
        bg.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(bg);
        AddChild(PartArt.StudioLight());
        var margin = new MarginContainer();
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var side in new[] { "left", "right", "top", "bottom" }) margin.AddThemeConstantOverride("margin_" + side, 12);
        AddChild(margin);
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        margin.AddChild(row);

        // Palette
        var left = new VBoxContainer { CustomMinimumSize = new Vector2(256, 0) };
        left.AddChild(UiKit.Label("零件", 22));
        left.AddChild(Wrap(UiKit.Label("按住拖到火箭上，靠近绿色连接点会自动吸附。把零件拖回这里即删除。", 13, UiKit.Dim), 240));
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        paletteBox = new VBoxContainer();
        BuildPalette();
        scroll.AddChild(paletteBox);
        left.AddChild(scroll);
        palettePanel = UiKit.PanelBox(left);
        row.AddChild(palettePanel);

        // Centre
        var centre = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(centre);
        // The toolbar wraps onto a second row in narrow windows instead of forcing the right column off screen.
        var bar = new HFlowContainer();
        bar.AddThemeConstantOverride("h_separation", 6);
        bar.AddThemeConstantOverride("v_separation", 6);
        centre.AddChild(bar);
        bar.AddChild(UiKit.Button("新建", NewDesign, 62, 16));
        bar.AddChild(UiKit.Button("打开", OpenDialog, 62, 16));
        bar.AddChild(UiKit.Button("保存", SaveDialog, 62, 16));
        undoBtn = UiKit.Button("撤销", () => { Ed.Undo(); Changed(); }, 62, 16);
        redoBtn = UiKit.Button("重做", () => { Ed.Redo(); Changed(); }, 62, 16);
        bar.AddChild(undoBtn); bar.AddChild(redoBtn);
        bar.AddChild(new VSeparator());
        int[] modes = { 1, 2, 4 };
        for (int i = 0; i < 3; i++)
        {
            int m = modes[i];
            symButtons[i] = UiKit.Button(m == 1 ? "单个" : $"{m} 重对称", () => { symmetry = m; UpdateButtons(); }, 62, 16);
            symButtons[i].ToggleMode = true;
            symButtons[i].TooltipText = m == 1 ? "单个放置；放到对称组成员上会自动镜像" : m == 2 ? "放在父零件左右两侧" : "左右各两个（需要燃料箱 A/B 连接点）";
            bar.AddChild(symButtons[i]);
        }
        bar.AddChild(new VSeparator());
        worldPick = new OptionButton { CustomMinimumSize = new Vector2(150, UiKit.ButtonHeight), FocusMode = FocusModeEnum.None };
        worldPick.AddThemeFontSizeOverride("font_size", 16);
        foreach (var id in GameData.WorldIds) worldPick.AddItem(GameData.WorldName(id));
        worldPick.ItemSelected += i => { Ed.Checkpoint(); Ed.World = GameData.WorldIds[i]; Changed(); };
        bar.AddChild(worldPick);
        bar.AddChild(Weather.Picker());
        bar.AddChild(UiKit.Button("帮助", ShowHelp, 62, 16));

        var canvasPanel = new PanelContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        canvasPanel.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        canvas = new BuildCanvas(this);
        canvasPanel.AddChild(canvas);
        centre.AddChild(canvasPanel);
        var zoomBox = new VBoxContainer();
        zoomBox.SetAnchorsPreset(LayoutPreset.TopRight);
        zoomBox.Position = new Vector2(-70, 10);
        zoomBox.AddChild(UiKit.Button("+", () => canvas.Zoom(1.25), 56, 24));
        zoomBox.AddChild(UiKit.Button("−", () => canvas.Zoom(0.8), 56, 24));
        zoomBox.AddChild(UiKit.Button("⤢", canvas.Fit, 56, 22));
        canvas.AddChild(zoomBox);
        nameLabel = UiKit.Label("", 18, UiKit.Dim);
        nameLabel.Position = new Vector2(14, 10);
        canvas.AddChild(nameLabel);
        toast = UiKit.Label("", 20, UiKit.Warn);
        toast.HorizontalAlignment = HorizontalAlignment.Center;
        toast.SetAnchorsPreset(LayoutPreset.CenterTop);
        toast.Position = new Vector2(-400, 50);
        toast.Size = new Vector2(800, 40);
        toast.AddThemeConstantOverride("outline_size", 6);
        toast.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.8f));
        canvas.AddChild(toast);

        selectionBar = new HBoxContainer();
        selectionLabel = UiKit.Label("", 17);
        selectionLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        selectionBar.AddChild(selectionLabel);
        var del = UiKit.Button("删除（含分支）", () => { if (Selected != 0) RemovePart(Selected); }, 170);
        UiKit.Accentuate(del, new Color(0.55f, 0.18f, 0.16f));
        selectionBar.AddChild(del);
        selectionBar.AddChild(UiKit.Button("取消选择", () => Select(0), 120));
        centre.AddChild(selectionBar);
        errorBox = new VBoxContainer();
        centre.AddChild(errorBox);

        // Right column
        var right = new VBoxContainer { CustomMinimumSize = new Vector2(RightWidth, 0) };
        statsBox = new VBoxContainer();
        right.AddChild(statsBox);
        right.AddChild(new HSeparator());
        var stageScroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        stagePanel = new StagePanel(this) { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        stageScroll.AddChild(stagePanel);
        right.AddChild(stageScroll);
        launch = UiKit.Button("发射 ▶", Launch, 0, 26);
        launch.CustomMinimumSize = new Vector2(0, 72);
        UiKit.Accentuate(launch, new Color(0.8f, 0.36f, 0.1f));
        right.AddChild(launch);
        row.AddChild(UiKit.PanelBox(right));
    }

    /// <summary>Right column content width; everything in it (stats, staging) wraps to this.</summary>
    public const float RightWidth = 330;

    static Label Wrap(Label l, float width) { l.AutowrapMode = TextServer.AutowrapMode.WordSmart; l.CustomMinimumSize = new Vector2(width, 0); return l; }

    public void Redraw() => canvas.QueueRedraw();

    public void Refresh() { Changed(); canvas.QueueRedraw(); }

    public void Changed()
    {
        Errors = SafeValidate();
        ProblemParts = new HashSet<int>();
        foreach (var e in Errors)
            foreach (Match m in Regex.Matches(e, @"\d+")) ProblemParts.Add(int.Parse(m.Value));
        try { Stats = Ed.Bp.Nodes.Count > 0 ? Ed.Bp.Stats(GameData.Worlds[Ed.World].SurfaceGravity) : null; }
        catch { Stats = null; }
        if (Selected != 0 && !Ed.Bp.Nodes.Any(n => n.Id == Selected)) Selected = 0;
        UpdateStats();
        UpdateErrors();
        stagePanel.Rebuild();
        UpdateButtons();
        canvas.QueueRedraw();
    }

    List<string> SafeValidate()
    {
        try { return Ed.Bp.Validate(); }
        catch (Exception e) { return new List<string> { "校验失败：" + e.Message }; }
    }

    void UpdateButtons()
    {
        int[] modes = { 1, 2, 4 };
        for (int i = 0; i < 3; i++) symButtons[i].SetPressedNoSignal(modes[i] == symmetry);
        undoBtn.Disabled = !Ed.CanUndo;
        redoBtn.Disabled = !Ed.CanRedo;
        worldPick.Select(Array.IndexOf(GameData.WorldIds, Ed.World));
        launch.Disabled = Errors.Count > 0 || Ed.Bp.Nodes.Count == 0;
        launch.TooltipText = launch.Disabled ? "先修正下方的错误" : "立即前往发射台";
        nameLabel.Text = $"{designName} · {Ed.Bp.Nodes.Count} 个零件 · {GameData.WorldName(Ed.World)}";
        selectionBar.Visible = Selected != 0;
        if (Selected != 0)
        {
            var n = Ed.Bp[Selected];
            int branch = Ed.Branch(Selected).Count;
            var g = Ed.GroupOf(Selected);
            selectionLabel.Text = $"已选：{GameData.PartName(n.Part.Id)} #{n.Id}" + (branch > 1 ? $" · 分支 {branch} 个零件" : "") + (g != null ? $" · 对称组 {g.Count} 个" : "") + "　拖动可移动";
        }
    }

    void UpdateStats()
    {
        foreach (var c in statsBox.GetChildren()) { statsBox.RemoveChild(c); c.QueueFree(); }
        statsBox.AddChild(UiKit.Label("统计", 22));
        if (Stats is not { } st) { statsBox.AddChild(UiKit.Label("—", 18, UiKit.Dim)); return; }
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 18);
        void Row(string k, string v, Color? c = null) { grid.AddChild(UiKit.Label(k, 16, UiKit.Dim)); grid.AddChild(UiKit.Label(v, 18, c ?? UiKit.Text)); }
        Row("总质量", Fmt.Mass(st.Mass));
        Row("海平面推重比", $"{st.Twr:0.00}", st.Twr < 1 ? UiKit.Bad : st.Twr < 1.3 ? UiKit.Warn : UiKit.Good);
        double sumSea = 0, sumVac = 0;
        for (int i = 0; i < st.Stages.Count; i++)
        {
            Row($"第 {i + 1} 级 Δv", $"{st.Stages[i].Sea:0} / {st.Stages[i].Vacuum:0} m/s");
            sumSea += st.Stages[i].Sea; sumVac += st.Stages[i].Vacuum;
        }
        Row("合计 Δv", $"{sumSea:0} / {sumVac:0} m/s", UiKit.Info);
        statsBox.AddChild(grid);
        var note = UiKit.Label("Δv 为海平面 / 真空理想值，未计重力、阻力和转向损失。入轨约需 " + (Ed.World == "real" ? "9400" : "2900") + " m/s 以上（经验值）。", 13, UiKit.Dim);
        statsBox.AddChild(Wrap(note, RightWidth));
        if (st.Twr < 1 && st.Twr > 0) statsBox.AddChild(Wrap(UiKit.Label("推重比低于 1：火箭无法离地。", 15, UiKit.Bad), RightWidth));
        else if (st.Twr == 0) statsBox.AddChild(Wrap(UiKit.Label("第 1 级没有可点燃的发动机。", 15, UiKit.Warn), RightWidth));
    }

    void UpdateErrors()
    {
        foreach (var c in errorBox.GetChildren()) { errorBox.RemoveChild(c); c.QueueFree(); }
        foreach (var e in Errors.Take(4)) errorBox.AddChild(UiKit.Label("⚠ " + e, 16, UiKit.Bad));
        if (Errors.Count > 4) errorBox.AddChild(UiKit.Label($"…另有 {Errors.Count - 4} 条", 14, UiKit.Bad));
        int pool = Ed.Unstaged().Count;
        if (pool > 0) errorBox.AddChild(UiKit.Label($"⚠ {pool} 个发动机或分离器未分级，飞行中不会被激活（见右侧分级）", 16, UiKit.Warn));
    }

    public void Toast(string text, Color? color = null)
    {
        toast.Text = text;
        toast.AddThemeColorOverride("font_color", color ?? UiKit.Warn);
        toastTime = 3.5;
        toast.Modulate = Colors.White;
    }

    public override void _Process(double delta)
    {
        if (toastTime > 0)
        {
            toastTime -= delta;
            toast.Modulate = new Color(1, 1, 1, (float)Math.Clamp(toastTime, 0, 1));
        }
    }

    // ---------------- Selection, drag and drop ----------------
    public void Select(int id)
    {
        Selected = id;
        UpdateButtons();
        canvas.QueueRedraw();
    }

    public void BeginNew(string type)
    {
        Dragging = true; DragType = type; moveId = 0; MovingBranch = null;
        Options = Ed.Bp.Nodes.Count == 0 ? new() : Ed.Options(type, symmetry);
        Pointer = GetGlobalMousePosition();
        UpdateSnap();
    }

    public void BeginMove(int id)
    {
        var n = Ed.Bp[id];
        Dragging = true; DragType = n.Part.Id; moveId = id;
        MovingBranch = Ed.Branch(id);
        Options = Ed.Options(n.Part.Id, 1, MovingBranch);
        Selected = id;
        Pointer = GetGlobalMousePosition();
        UpdateSnap();
    }

    void UpdateSnap()
    {
        Snapped = null;
        var rect = canvas.GetGlobalRect();
        if (rect.HasPoint(Pointer))
        {
            var v = canvas.View;
            var local = Pointer - canvas.GlobalPosition;
            double best = Math.Max(56, GameData.Catalog[DragType].Height * v.Scale * 0.6);
            foreach (var opt in Options)
                foreach (var m in opt.Mounts)
                {
                    double d = v.ToScreen(m.Position).DistanceTo(local);
                    if (d < best) { best = d; Snapped = opt; }
                }
        }
        canvas.QueueRedraw();
    }

    public override void _Input(InputEvent e)
    {
        if (!Dragging) { if (Visible) Shortcuts(e); return; }
        switch (e)
        {
            case InputEventMouseMotion:
                Pointer = GetGlobalMousePosition();
                UpdateSnap();
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false }:
                Pointer = GetGlobalMousePosition();
                UpdateSnap();
                Drop();
                GetViewport().SetInputAsHandled();
                break;
        }
    }

    void Shortcuts(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false } k) return;
        if (GetViewport().GuiGetFocusOwner() is LineEdit) return;
        if (k.Keycode is Key.Delete or Key.Backspace && Selected != 0) RemovePart(Selected);
        else if (k.CtrlPressed && k.Keycode == Key.Z) { Ed.Undo(); Changed(); }
        else if (k.CtrlPressed && k.Keycode == Key.Y) { Ed.Redo(); Changed(); }
        else if (k.Keycode == Key.Enter && !launch.Disabled) Launch();
    }

    void Drop()
    {
        Dragging = false;
        var overPalette = palettePanel.GetGlobalRect().HasPoint(Pointer);
        var overCanvas = canvas.GetGlobalRect().HasPoint(Pointer);
        string error = "";
        if (moveId != 0)
        {
            if (overPalette) RemovePart(moveId);
            else if (Snapped is { } s)
            {
                error = Ed.Move(moveId, s.Primary);
                if (error == "") Changed();
            }
            else if (overCanvas) error = "这里没有可用的连接点，零件已放回原处";
        }
        else if (overCanvas)
        {
            if (Ed.Bp.Nodes.Count == 0)
            {
                error = Ed.PlaceRoot(DragType);
                if (error == "") { Changed(); canvas.Fit(); }
            }
            else if (Snapped is { } s)
            {
                error = Ed.Place(s);
                if (error == "")
                {
                    Changed();
                    if (Errors.FirstOrDefault(x => x.StartsWith("零件重叠")) is { } overlap) Toast("已放置，但" + overlap + "（发射前需要修正）", UiKit.Bad);
                    else if (s.Mounts.Count > 1) Toast($"已对称放置 {s.Mounts.Count} 个", UiKit.Good);
                }
            }
            else error = Options.Count == 0 ? NoSnapReason() : "靠近绿色连接点再松开";
        }
        if (error != "") Toast("无法放置：" + error, UiKit.Bad);
        MovingBranch = null; Snapped = null; Options = new(); moveId = 0;
        canvas.QueueRedraw();
    }

    /// <summary>Palette grouped by category; each header folds its group.</summary>
    void BuildPalette()
    {
        foreach (var cat in GameData.Categories)
        {
            var parts = GameData.Catalog.Values.Where(d => GameData.Category(d) == cat)
                .OrderBy(d => d.Width).ThenBy(d => d.Height).ToList();
            if (parts.Count == 0) continue;
            var group = new VBoxContainer();
            group.AddThemeConstantOverride("separation", 4);
            foreach (var d in parts) group.AddChild(new PartTile(this, d));
            Button head = null!;
            head = UiKit.Button($"▾ {cat}  ({parts.Count})", () =>
            {
                group.Visible = !group.Visible;
                head.Text = $"{(group.Visible ? "▾" : "▸")} {cat}  ({parts.Count})";
            }, 0, 15);
            head.Alignment = HorizontalAlignment.Left;
            head.CustomMinimumSize = new Vector2(0, 34);
            paletteBox.AddChild(head);
            paletteBox.AddChild(group);
        }
    }

    string NoSnapReason()
    {
        string name = GameData.PartName(DragType);
        if (symmetry > 1) return $"{name} 在当前构型上没有可用的连接点（{symmetry} 重对称需要父零件两侧空闲、尺寸相同的径向连接点）";
        if (Ed.SizeMismatches(DragType) > 0)
        {
            var sizes = string.Join(" / ", GameData.Catalog[DragType].Ports.Values.Where(p => !p.Radial).Select(p => $"{p.Size:0.#} m").Distinct());
            return $"{name}（{sizes}）与空闲连接点尺寸不匹配，需要先装转接段（1–2 m / 2–4 m 转接段）";
        }
        return $"{name} 在当前构型上没有可用的连接点";
    }

    void RemovePart(int id)
    {
        var g = Ed.GroupOf(id);
        int n = Ed.Remove(id);
        if (Selected != 0 && !Ed.Bp.Nodes.Any(x => x.Id == Selected)) Selected = 0;
        Toast($"已删除 {n} 个零件" + (g != null ? "（含对称组）" : ""), UiKit.Dim);
        Changed();
    }

    // ---------------- Library ----------------
    void NewDesign()
    {
        Ed.Replace(new Blueprint(GameData.Catalog));
        designName = "未命名";
        Selected = 0;
        Changed();
        canvas.Fit();
    }

    public void LoadExample(int i)
    {
        var (name, json) = GameData.Examples[Math.Clamp(i, 0, GameData.Examples.Count - 1)];
        Ed.Replace(Blueprint.Parse(json, GameData.Catalog));
        if (i == 0) // the built-in booster example: rebuild symmetry groups for its radial branches
        {
            var sides = Ed.Bp.Nodes.Where(n => n.Part.Id == "side").Select(n => n.Id).ToList();
            if (sides.Count == 2) Ed.LoadGroups(SymmetryFor(sides));
        }
        if (name.Contains("真实")) Ed.World = "real";
        designName = name;
        Selected = 0;
        Changed();
        canvas.Fit();
    }

    /// <summary>Groups mirrored branches below two symmetric roots (used for the built-in example only).</summary>
    string SymmetryFor(List<int> roots)
    {
        var groups = new List<Dictionary<int, bool>>();
        var a = Ed.Branch(roots[0]).OrderBy(x => x).ToList();
        var b = Ed.Branch(roots[1]).OrderBy(x => x).ToList();
        bool leftA = Ed.Bp[roots[0]].Mount.Socket.StartsWith("left", StringComparison.Ordinal);
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
            groups.Add(new Dictionary<int, bool> { [a[i]] = leftA, [b[i]] = !leftA });
        Ed.Groups = groups;
        return Ed.GroupsJson();
    }

    static string Safe(string name)
    {
        var s = Regex.Replace(name.Trim(), @"[\\/:*?""<>|]", "_");
        return string.IsNullOrEmpty(s) ? "未命名" : s;
    }

    public void Save(string name, bool quiet = false)
    {
        DirAccess.MakeDirRecursiveAbsolute(Dir);
        string safe = Safe(name);
        using (var f = Godot.FileAccess.Open($"{Dir}/{safe}.json", Godot.FileAccess.ModeFlags.Write)) f?.StoreString(Ed.Bp.ToJson());
        using (var f = Godot.FileAccess.Open($"{Dir}/{safe}.editor.json", Godot.FileAccess.ModeFlags.Write)) f?.StoreString(System.Text.Json.JsonSerializer.Serialize(new[] { Ed.GroupsJson(), Ed.World }));
        if (!quiet) { designName = safe; Toast($"已保存「{safe}」", UiKit.Good); UpdateButtons(); }
    }

    bool TryLoad(string name, bool quiet = false)
    {
        string path = $"{Dir}/{name}.json";
        if (!Godot.FileAccess.FileExists(path)) return false;
        try
        {
            var bp = Blueprint.Parse(Godot.FileAccess.GetFileAsString(path), GameData.Catalog);
            string? groups = null, world = null;
            string side = $"{Dir}/{name}.editor.json";
            if (Godot.FileAccess.FileExists(side))
            {
                var extra = System.Text.Json.JsonSerializer.Deserialize<string[]>(Godot.FileAccess.GetFileAsString(side));
                groups = extra?[0]; world = extra?.Length > 1 ? extra[1] : null;
            }
            Ed.Replace(bp, groups);
            if (world != null && GameData.Worlds.ContainsKey(world)) Ed.World = world;
            designName = name == "_last" ? "上次发射的设计" : name;
            Selected = 0;
            Changed();
            canvas.Fit();
            if (!quiet) Toast($"已打开「{designName}」", UiKit.Good);
            return true;
        }
        catch (Exception e)
        {
            Toast($"无法打开「{name}」：{e.Message}", UiKit.Bad);
            return false;
        }
    }

    List<string> SavedNames()
    {
        var list = new List<string>();
        using var dir = DirAccess.Open(Dir);
        if (dir == null) return list;
        foreach (var f in dir.GetFiles())
            if (f.EndsWith(".json") && !f.EndsWith(".editor.json") && f != "_last.json") list.Add(f[..^5]);
        list.Sort(StringComparer.CurrentCulture);
        return list;
    }

    PopupPanel Popup(string title, out VBoxContainer body)
    {
        var popup = new PopupPanel { Theme = UiKit.Theme };
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(560, 0) };
        var head = new HBoxContainer();
        var t = UiKit.Label(title, 24);
        t.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        head.AddChild(t);
        head.AddChild(UiKit.Button("关闭", () => popup.Hide(), 90));
        box.AddChild(head);
        body = new VBoxContainer();
        box.AddChild(body);
        popup.AddChild(box);
        AddChild(popup);
        popup.PopupHide += () => popup.QueueFree();
        return popup;
    }

    void OpenDialog()
    {
        var popup = Popup("打开蓝图", out var body);
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(540, 440), HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(list);
        body.AddChild(scroll);
        list.AddChild(UiKit.Label("示例", 16, UiKit.Dim));
        for (int i = 0; i < GameData.Examples.Count; i++)
        {
            int k = i;
            var b = UiKit.Button(GameData.Examples[i].Name, () => { popup.Hide(); LoadExample(k); });
            b.Alignment = HorizontalAlignment.Left;
            list.AddChild(b);
        }
        list.AddChild(UiKit.Label("我的蓝图（" + ProjectSettings.GlobalizePath(Dir) + "）", 16, UiKit.Dim));
        var names = SavedNames();
        if (names.Count == 0) list.AddChild(UiKit.Label("还没有保存的蓝图", 16, UiKit.Dim));
        foreach (var name in names)
        {
            var row = new HBoxContainer();
            var b = UiKit.Button(name, () => { popup.Hide(); TryLoad(name); });
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            b.Alignment = HorizontalAlignment.Left;
            row.AddChild(b);
            Button? del = null;
            del = UiKit.Button("删除", () =>
            {
                if (del!.Text != "确认删除") { del.Text = "确认删除"; return; }
                DirAccess.RemoveAbsolute($"{Dir}/{name}.json");
                DirAccess.RemoveAbsolute($"{Dir}/{name}.editor.json");
                row.QueueFree();
            }, 110);
            row.AddChild(del);
            list.AddChild(row);
        }
        popup.PopupCentered();
    }

    void SaveDialog()
    {
        var popup = Popup("保存蓝图", out var body);
        var edit = new LineEdit { Text = designName.StartsWith("示例") || designName == "上次发射的设计" ? "我的火箭" : designName, CustomMinimumSize = new Vector2(0, 52) };
        edit.AddThemeFontSizeOverride("font_size", 20);
        body.AddChild(edit);
        bool exists = false;
        var save = UiKit.Button("保存", null, 0, 20);
        save.Pressed += () =>
        {
            string n = Safe(edit.Text);
            if (SavedNames().Contains(n) && !exists) { exists = true; save.Text = $"「{n}」已存在，再点一次覆盖"; return; }
            Save(n);
            popup.Hide();
        };
        edit.TextChanged += _ => { exists = false; save.Text = "保存"; };
        UiKit.Accentuate(save, new Color(0.25f, 0.45f, 0.3f));
        body.AddChild(save);
        popup.PopupCentered();
        edit.GrabFocus();
        edit.SelectAll();
    }

    void ShowHelp()
    {
        var popup = Popup("装配间说明", out var body);
        var text = UiKit.Label(
            "• 从左侧按住零件拖到火箭上；靠近绿色连接点会吸附，松开即安装。\n" +
            "• 「2 重 / 4 重」对称：放在父零件的左右（或 A/B 两组）连接点上，并记住对称组；之后挂在组内任一成员上的零件会自动镜像。\n" +
            "• 拖动已安装的零件可以连同下面的分支一起移动；拖回左侧零件栏即删除。也可以点选后按「删除（含分支）」或 Delete 键。\n" +
            "• 黄色标记为重心，蓝色为压心。压心在重心下方时更稳定。\n" +
            "• 右侧分级：第 1 级最先触发。默认分级会让侧挂助推器单独先点火，可以用「合并↓」让芯级和助推器同时点火。\n" +
            "• 撤销 Ctrl+Z，重做 Ctrl+Y，回车直接发射。\n" +
            "• 蓝图保存在 " + ProjectSettings.GlobalizePath(Dir) + "，格式与模拟内核的 Blueprint.ToJson 相同。", 17);
        text.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        text.CustomMinimumSize = new Vector2(640, 0);
        body.AddChild(text);
        popup.PopupCentered();
    }

    public void Launch()
    {
        Changed();
        if (Errors.Count > 0) { Toast("无法发射：" + Errors[0], UiKit.Bad); return; }
        Save("_last", quiet: true);
        Main.Instance.Launch(Ed.Bp, Ed.World);
    }
}
