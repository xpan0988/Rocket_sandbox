using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Flight HUD and on-screen controls. Every keyboard action has a button here.</summary>
public partial class Hud : CanvasLayer
{
    readonly Flight f;
    Control root = null!;
    readonly Dictionary<string, Label> values = new();
    VBoxContainer toasts = null!;
    VSlider throttle = null!;
    Label throttleLabel = null!, twrLabel = null!, debug = null!, hint = null!, solidLabel = null!;
    Button deployBtn = null!, jettisonBtn = null!;
    FuelBars fuel = null!;
    Button sasBtn = null!, warpLabel = null!, mapBtn = null!, speedBtn = null!, stageBtn = null!;
    PanelContainer help = null!, outcome = null!;
    Label outcomeTitle = null!, outcomeText = null!;
    double refresh;
    bool syncing;
    public bool TextFocus => false;

    public Hud(Flight f) { this.f = f; Layer = 10; }

    public override void _Ready()
    {
        root = new Control { Theme = UiKit.Theme, MouseFilter = Control.MouseFilterEnum.Ignore };
        root.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        AddChild(root);

        // Flight data (top-left)
        var data = Grid(new[] { ("alt", "高度（离地）"), ("speed", "速度"), ("vert", "垂直速度"), ("horiz", "水平速度"), ("mach", "马赫数"), ("q", "动压"), ("state", "状态") });
        speedBtn = UiKit.Button("地面速度", () => f.OrbitalSpeed = !f.OrbitalSpeed, 0, 14);
        speedBtn.CustomMinimumSize = new Vector2(0, 40);
        speedBtn.TooltipText = "切换地面 / 轨道速度（G）";
        data.Item1.AddChild(speedBtn);
        Place(data.Item2, Control.LayoutPreset.TopLeft, new Vector2(12, 12));

        // Orbit data (top-right)
        var orbit = Grid(new[] { ("ap", "远地点"), ("tap", "到远地点"), ("pe", "近地点"), ("tpe", "到近地点"), ("time", "任务时间"), ("sas", "SAS") });
        warpLabel = UiKit.Button("时间 1×", null, 0, 16);
        warpLabel.Disabled = true;
        warpLabel.CustomMinimumSize = new Vector2(0, 40);
        orbit.Item1.AddChild(warpLabel);
        Place(orbit.Item2, Control.LayoutPreset.TopRight, new Vector2(-12, 12));

        // Event messages: a fixed strip in the left column, under the flight data and above the throttle, so they
        // never cover the vessel (screen centre) or the sun (the sky dome); newest at the bottom, each fades out.
        toasts = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore, Alignment = BoxContainer.AlignmentMode.End };
        toasts.AddThemeConstantOverride("separation", 6);
        toasts.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        root.AddChild(toasts);
        dataPanel = data.Item2;

        // Throttle and fuel (bottom-left)
        var left = new VBoxContainer();
        left.AddChild(UiKit.Label("油门", 15, UiKit.Dim));
        var row = new HBoxContainer();
        throttle = new VSlider { MinValue = 0, MaxValue = 1, Step = 0.01, CustomMinimumSize = new Vector2(56, 210), FocusMode = Control.FocusModeEnum.None };
        throttle.ValueChanged += v => { if (!syncing) f.SetThrottle(v); };
        row.AddChild(throttle);
        var tcol = new VBoxContainer();
        throttleLabel = UiKit.Label("100%", 26);
        twrLabel = UiKit.Label("推重比 —", 15, UiKit.Dim);
        tcol.AddChild(throttleLabel);
        tcol.AddChild(twrLabel);
        tcol.AddChild(UiKit.Button("满", () => f.SetThrottle(1), 64, 18));
        tcol.AddChild(UiKit.Button("关", () => f.SetThrottle(0), 64, 18));
        row.AddChild(tcol);
        solidLabel = UiKit.Label("", 15, UiKit.Warn);
        solidLabel.Visible = false;
        left.AddChild(solidLabel);
        fuel = new FuelBars(f) { CustomMinimumSize = new Vector2(150, 210) };
        row.AddChild(fuel);
        left.AddChild(row);
        throttlePanel = UiKit.PanelBox(left);
        Place(throttlePanel, Control.LayoutPreset.BottomLeft, new Vector2(12, -12));

        // Controls (bottom-centre)
        var ctl = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        ctl.AddChild(UiKit.HoldButton("⟲ 左", d => f.HoldPitch(-1, d), 92));
        ctl.AddChild(UiKit.HoldButton("右 ⟳", d => f.HoldPitch(1, d), 92));
        sasBtn = UiKit.Button("SAS", f.ToggleSas, 90, 18);
        sasBtn.ToggleMode = true;
        ctl.AddChild(sasBtn);
        stageBtn = UiKit.Button("分级 ▶", f.Stage, 130, 22);
        UiKit.Accentuate(stageBtn, new Color(0.72f, 0.3f, 0.1f));
        ctl.AddChild(stageBtn);
        ctl.AddChild(UiKit.Button("加速 −", () => f.ChangeWarp(-1), 96, 16));
        ctl.AddChild(UiKit.Button("加速 +", () => f.ChangeWarp(1), 96, 16));
        deployBtn = UiKit.Button("开伞", f.Deploy, 76, 16);
        deployBtn.TooltipText = $"展开全部降落伞（{Controls.Keys("deploy")}）";
        ctl.AddChild(deployBtn);
        jettisonBtn = UiKit.Button("抛罩", f.Jettison, 76, 16);
        jettisonBtn.TooltipText = $"抛整流罩（{Controls.Keys("jettison")}）";
        ctl.AddChild(jettisonBtn);
        mapBtn = UiKit.Button("地图", () => f.Cam.ToggleMap(f), 84, 18);
        ctl.AddChild(mapBtn);
        ctl.AddChild(UiKit.Button("切换载具", f.FocusNext, 110, 16));
        var ctlPanel = UiKit.PanelBox(ctl);
        Place(ctlPanel, Control.LayoutPreset.CenterBottom, new Vector2(0, -12));

        // Zoom (right edge)
        var zoom = new VBoxContainer();
        zoom.AddChild(UiKit.Button("+", () => f.Cam.ZoomBy(1.6), 60, 26));
        zoom.AddChild(UiKit.Button("−", () => f.Cam.ZoomBy(1 / 1.6), 60, 26));
        Place(zoom, Control.LayoutPreset.CenterRight, new Vector2(-12, 0));

        // Session (bottom-right)
        var session = new VBoxContainer();
        // Weather can be changed on the pad until launch.
        weatherPick = Weather.Picker(() => f.SetWeather(Main.CurrentWeather));
        weatherPick.CustomMinimumSize = new Vector2(140, UiKit.ButtonHeight);
        session.AddChild(weatherPick);
        session.AddChild(UiKit.Button("重新发射", () => Main.Instance.CallDeferred(nameof(Main.Relaunch)), 140, 17));
        session.AddChild(UiKit.Button("回装配间", () => Main.Instance.CallDeferred(nameof(Main.ToWorkshop)), 140, 17));
        session.AddChild(UiKit.Button("操作说明", ToggleHelp, 140, 17));
        Place(session, Control.LayoutPreset.BottomRight, new Vector2(-12, -12));

        hint = UiKit.Label("", 15, UiKit.Dim);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        Place(hint, Control.LayoutPreset.CenterBottom, new Vector2(0, -96));

        BuildHelp();
        BuildOutcome();
        debug = UiKit.Label("", 14, new Color(0.7f, 1f, 0.7f));
        debug.Visible = false;
        Place(debug, Control.LayoutPreset.CenterLeft, new Vector2(12, -40));
    }

    (GridContainer, PanelContainer) Grid((string Key, string Label)[] rows)
    {
        var box = new VBoxContainer();
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 14);
        grid.AddThemeConstantOverride("v_separation", 2);
        foreach (var (key, label) in rows)
        {
            grid.AddChild(UiKit.Label(label, 15, UiKit.Dim));
            var v = UiKit.Label("—", 21);
            v.CustomMinimumSize = new Vector2(150, 0);
            v.HorizontalAlignment = HorizontalAlignment.Right;
            values[key] = v;
            grid.AddChild(v);
        }
        box.AddChild(grid);
        var panel = UiKit.PanelBox(box);
        return (grid, panel);
    }

    void Place(Control c, Control.LayoutPreset preset, Vector2 offset)
    {
        root.AddChild(c);
        c.SetAnchorsAndOffsetsPreset(preset, Control.LayoutPresetMode.Minsize);
        c.Position += offset;
        c.Resized += () => { c.SetAnchorsAndOffsetsPreset(preset, Control.LayoutPresetMode.Minsize); c.Position += offset; };
    }

    void BuildHelp()
    {
        var box = new VBoxContainer();
        var head = new HBoxContainer();
        var t = UiKit.Label("操作说明", 24);
        t.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        head.AddChild(t);
        head.AddChild(UiKit.Button("关闭", ToggleHelp, 90));
        box.AddChild(head);
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 24);
        foreach (var (action, label, _) in Controls.Map)
        {
            grid.AddChild(UiKit.Label(label, 16));
            grid.AddChild(UiKit.Label(Controls.Keys(action), 16, UiKit.Accent));
        }
        grid.AddChild(UiKit.Label("缩放", 16)); grid.AddChild(UiKit.Label("鼠标滚轮 / 触控板捏合 / 右侧 + −", 16, UiKit.Accent));
        box.AddChild(grid);
        var tips = UiKit.Label(
            "所有操作也有屏幕按钮。起步：满油门（默认）→ 分级点火 → 竖直爬升到约 1 km 后缓慢向右俯仰做重力转弯，\n" +
            "远地点到达目标后关机，滑行到远地点附近再点火抬高近地点。近地点高于大气层顶后可使用 10–1000× 上轨加速。\n" +
            "物理加速 1–4× 随时可用。俯仰键松开后 SAS 会保持当前姿态。", 14, UiKit.Dim);
        box.AddChild(tips);
        help = UiKit.PanelBox(box);
        help.Visible = false;
        Place(help, Control.LayoutPreset.Center, Vector2.Zero);
    }

    void BuildOutcome()
    {
        var box = new VBoxContainer { CustomMinimumSize = new Vector2(420, 0) };
        outcomeTitle = UiKit.Label("", 28);
        outcomeText = UiKit.Label("", 16, UiKit.Dim);
        outcomeText.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        box.AddChild(outcomeTitle);
        box.AddChild(outcomeText);
        var row = new HBoxContainer();
        var again = UiKit.Button("重新发射", () => Main.Instance.CallDeferred(nameof(Main.Relaunch)), 140, 18);
        UiKit.Accentuate(again, new Color(0.72f, 0.3f, 0.1f));
        row.AddChild(again);
        row.AddChild(UiKit.Button("回装配间", () => Main.Instance.CallDeferred(nameof(Main.ToWorkshop)), 140, 18));
        row.AddChild(UiKit.Button("继续观察", () => outcome.Visible = false, 120, 18));
        box.AddChild(row);
        outcome = UiKit.PanelBox(box);
        outcome.Visible = false;
        Place(outcome, Control.LayoutPreset.Center, new Vector2(0, -120));
    }

    public void ToggleHelp() => help.Visible = !help.Visible;
    public void ToggleDebug() => debug.Visible = !debug.Visible;

    bool outcomeShown;
    public void ShowOutcome(string title, string text)
    {
        if (outcomeShown) return;
        outcomeShown = true;
        outcomeTitle.Text = title;
        outcomeText.Text = text;
        outcome.Visible = true;
    }

    public void ClearToasts()
    {
        foreach (var c in toasts.GetChildren()) { toasts.RemoveChild(c); c.QueueFree(); }
    }

    public void Toast(string text, Color color, double seconds = 2.5)
    {
        GD.Print($"[toast t={f.Curr.Time:0.0}] {text}");
        if (toasts == null) return;
        var l = UiKit.Label(text, 18, color);
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        var box = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        box.AddThemeStyleboxOverride("panel", UiKit.ToastBox(color));
        box.AddChild(l);
        box.SetMeta("life", seconds);
        toasts.AddChild(box);
        while (toasts.GetChildCount() > 4) { var old = toasts.GetChild(0); toasts.RemoveChild(old); old.QueueFree(); }
    }

    OptionButton weatherPick = null!;
    Control dataPanel = null!, throttlePanel = null!;

    public void Refresh(double delta)
    {
        weatherPick.Visible = !f.Staged;
        // Keep the message strip between the data panel and the throttle panel at any window size.
        float top = dataPanel.Position.Y + dataPanel.Size.Y + 10;
        float bottom = throttlePanel.Position.Y - 10;
        toasts.Position = new Vector2(12, top);
        toasts.Size = new Vector2(Math.Max(dataPanel.Size.X, 320), Math.Max(60, bottom - top));
        foreach (var c in toasts.GetChildren())
            if (c is PanelContainer l)
            {
                double life = (double)l.GetMeta("life") - delta;
                l.SetMeta("life", life);
                l.Modulate = new Color(1, 1, 1, (float)Math.Clamp(life * 1.5, 0, 1));
                if (life <= 0) { toasts.RemoveChild(l); l.QueueFree(); }
            }
        refresh -= delta;
        if (refresh > 0) return;
        refresh = 1 / 15.0;

        syncing = true;
        throttle.Value = f.Throttle;
        syncing = false;
        throttleLabel.Text = Fmt.Percent(f.Throttle);
        mapBtn.Text = f.Cam.MapFactor > 0.5 ? "火箭视角" : "地图";
        speedBtn.Text = f.OrbitalSpeed ? "显示：轨道速度" : "显示：地面速度";
        int warp = f.WarpValue;
        warpLabel.Text = warp > 4 ? $"上轨加速 {warp}×" : $"物理加速 {warp}×";

        var s = f.FocusState;
        if (s == null)
        {
            foreach (var v in values.Values) v.Text = "—";
            return;
        }
        double surface = Math.Sqrt(s.Vertical * s.Vertical + s.Horizontal * s.Horizontal);
        values["alt"].Text = Fmt.Dist(s.Height);
        values["speed"].Text = Fmt.Speed(f.OrbitalSpeed ? s.Velocity.Length : surface);
        values["vert"].Text = Fmt.Speed(s.Vertical);
        values["horiz"].Text = Fmt.Speed(s.Horizontal);
        values["mach"].Text = s.Air.Density > 0 ? $"{s.Mach:0.00}" : "真空";
        values["q"].Text = Fmt.Pressure(s.DynamicPressure);
        // Splashed wins over Landed (kernel 0.4).
        values["state"].Text = s.Splashed ? "溅落（水面）" : s.Landed ? "着陆" : s.Air.Density > 0 ? "大气飞行" : "真空飞行";
        values["state"].AddThemeColorOverride("font_color", s.Splashed ? UiKit.Info : s.Landed ? UiKit.Good : UiKit.Text);
        values["ap"].Text = s.Orbit.Apoapsis is { } ap ? Fmt.Dist(ap) : "逃逸";
        values["tap"].Text = Fmt.Time(s.Orbit.ToApoapsis);
        values["pe"].Text = Fmt.Dist(s.Orbit.Periapsis);
        values["pe"].AddThemeColorOverride("font_color", s.Orbit.Periapsis > f.Earth.AtmosphereHeight ? UiKit.Good : s.Orbit.Periapsis < 0 ? UiKit.Bad : UiKit.Text);
        values["tpe"].Text = Fmt.Time(s.Orbit.ToPeriapsis);
        values["time"].Text = Fmt.Clock(f.Curr.Time);
        values["sas"].Text = s.Sas ? "开" : "关";
        values["sas"].AddThemeColorOverride("font_color", s.Sas ? UiKit.Good : UiKit.Dim);
        sasBtn.SetPressedNoSignal(s.Sas);

        int solids = s.Engines.Count(e => e.Thrust > 0 && GameData.Catalog[f.TypeOf(e.Id)].Kind == PartKind.Solid);
        solidLabel.Visible = solids > 0;
        solidLabel.Text = $"固体助推器燃烧中 ×{solids} · 无法关机";
        bool chutes = false, fairings = false;
        foreach (var p in s.Parts)
        {
            if (!p.Exists) continue;
            var k = GameData.Catalog[p.Type].Kind;
            chutes |= k == PartKind.Chute && p.Canopy == Canopy.Packed;
            fairings |= k == PartKind.Fairing && p.FairingHalf == 0;
        }
        deployBtn.Disabled = !chutes;
        jettisonBtn.Disabled = !fairings;
        double thrust = s.Engines.Sum(e => e.Thrust);
        double twr = thrust / (s.Mass * f.Gravity(s.Position));
        twrLabel.Text = $"推重比 {twr:0.00}";
        twrLabel.AddThemeColorOverride("font_color", thrust <= 0 ? UiKit.Dim : twr < 1 ? UiKit.Bad : UiKit.Good);
        int remaining = f.Stages.Length - s.NextStage;
        stageBtn.Text = s.NextStage == 0 ? "点火 ▶" : remaining > 0 ? $"分级 ▶ ({remaining})" : "分级 —";
        stageBtn.Disabled = remaining <= 0;
        fuel.QueueRedraw();

        hint.Text = !f.Launched && s.Landed
            ? (s.NextStage == 0 ? "空格 / 「点火」：激活第 1 级" : twr > 0 && twr < 1 ? $"推重比 {twr:0.00} < 1：无法离地。可以关机后回装配间修改" : "")
            : warp > 1 ? (warp > 4 ? "上轨加速中：任何操作都会退出加速" : "") : "";

        if (debug.Visible)
            debug.Text = $"FPS {Engine.GetFramesPerSecond():0}  帧 {1000 * delta:0.0} ms\n" +
                         $"Advance {f.AdvanceMs:0.00} ms  Predict {f.PredictMs:0.0} ms (峰 {f.PredictMsMax:0.0}) ×{f.PredictCalls}  步数 {f.PredictLimit}\n" +
                         $"载具 {f.Curr.Vessels.Count}  零件 {f.Curr.Vessels.Sum(v => v.Parts.Count)}  粒子 {f.Fx.Live}\n" +
                         $"精度 {s.Precision}  缩放 {f.View.Scale:0.####} px/m  地图 {f.Cam.MapFactor:0.00}\n" +
                         $"受热 {s.Heating:0.0e0}  天气 {f.Env.W.Name}  当地 {f.Env.LocalHour:0.0} 时  地球 {f.Env.Globe:0.00}";
    }
}

/// <summary>Per-stage remaining fuel bars for the focused vessel.</summary>
public partial class FuelBars : Control
{
    readonly Flight f;
    public FuelBars(Flight f) { this.f = f; MouseFilter = MouseFilterEnum.Ignore; }
    public override void _Draw()
    {
        var rows = f.StageFuel();
        var s = f.FocusState;
        Gfx.Text(this, new Vector2(4, 14), "各级燃料", 14, UiKit.Dim);
        float y = 26;
        foreach (var (stage, frac, engines) in rows.Take(6))
        {
            bool active = s != null && stage == s.NextStage - 1;
            Gfx.Text(this, new Vector2(4, y + 17), $"{stage + 1}", 16, active ? UiKit.Accent : UiKit.Text);
            var bar = new Rect2(24, y + 4, Size.X - 30, 18);
            DrawRect(bar, new Color(0, 0, 0, 0.45f));
            if (engines)
            {
                var col = frac < 0.15 ? UiKit.Bad : active ? UiKit.Accent : UiKit.Good;
                DrawRect(new Rect2(bar.Position, new Vector2(bar.Size.X * (float)Math.Clamp(frac, 0, 1), bar.Size.Y)), col);
                Gfx.Text(this, bar.Position + new Vector2(4, 15), Fmt.Percent(frac), 13, Colors.White);
            }
            else Gfx.Text(this, bar.Position + new Vector2(4, 15), "仅分离", 13, UiKit.Dim);
            y += 28;
        }
        if (rows.Count == 0) Gfx.Text(this, new Vector2(4, 44), "—", 16, UiKit.Dim);
    }
}
