using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Flight scene. Owns one Simulation and drives it only through Submit/Advance/State/Predict.
/// Each frame: Advance(real delta) → interpolate prev/current states → camera → effects → draw.
/// </summary>
public partial class Flight : Node
{
    public readonly Blueprint Design;
    public readonly string WorldId;
    public readonly Planet Earth;
    /// <summary>The kernel. Rebuilt only on the pad, before the first stage, when the weather (launch hour) changes.</summary>
    public Simulation Sim { get; private set; }
    readonly Initial? start;
    public readonly int[][] Stages;
    readonly Dictionary<int, int> circuitOf = new();

    public WorldState Prev { get; private set; }
    public WorldState Curr { get; private set; }
    public double RenderTime { get; private set; }
    public double SimDelta { get; private set; }
    public readonly Dictionary<int, Pose> Poses = new();
    public Pose? FocusPose { get; private set; }
    public VesselState? FocusState => FocusPose?.S;

    public readonly CameraRig Cam = new();
    public View View { get; private set; }
    public Vector2 Screen { get; private set; }
    public Forecast? Path { get; private set; }
    public double PathTime;

    // Player intent (what we last submitted)
    public double Throttle { get; private set; } = 1;
    double pitchSent;
    bool keyLeft, keyRight, holdLeft, holdRight;
    public bool OrbitalSpeed;
    public bool Launched { get; private set; }

    // Visual environment (docs/visual.md): one state read by every layer and shader.
    public readonly Env Env = new();
    /// <summary>Light from lit engines falling on the pad and nearby ground (sum of plume lights).</summary>
    public Color PadGlow;
    public DirectionalLight2D SunLight = null!;
    public WorldEnvironment Post = null!;
    /// <summary>HDR viewport holding every world layer (docs/architecture.md "渲染器"); the HUD stays outside it.</summary>
    public SubViewport WorldView = null!;
    TextureRect worldImage = null!;

    // Prediction budget
    double predictTimer;
    bool predictDirty = true;
    public double PredictMs, PredictMsMax, AdvanceMs;
    public int PredictCalls;
    readonly Stopwatch watch = new();

    public WorldLayer World = null!;
    public CraftLayer Crafts = null!;
    public VapourLayer Vapour = null!;
    public Fx Fx = null!;
    public MapLayer Map = null!;
    public Hud Hud = null!;
    public SoundBank Sound = null!;

    public event Action<Signal>? OnSignal;
    static readonly int[] WarpLevels = { 1, 2, 3, 4, 10, 50, 100, 500, 1000 };

    public Flight(Blueprint design, string world, Planet earth, Initial? start = null)
    {
        Design = design;
        WorldId = world;
        Earth = earth;
        this.start = start;
        // The weather preset sets the launch hour; the kernel derives WorldState.Sun from it (docs/visual.md §2).
        Sim = new Simulation(earth, design, start, Main.CurrentWeather.LaunchHour);
        Stages = design.Stages();
        foreach (var n in design.Nodes) circuitOf[n.Id] = n.Circuit;
        Curr = Prev = Sim.State;
        RenderTime = Curr.Time;
        Name = "Flight";
        Env.W = Main.CurrentWeather;
    }

    public override void _Ready()
    {
        // The world renders into its own HDR viewport that owns the environment (bloom, AgX, eye adaptation).
        // A WorldEnvironment tonemaps the whole viewport it lives in, so with the world in the root viewport the
        // HUD was scaled by the night exposure too. Map overlay and HUD now draw on top, outside the tonemap.
        WorldView = new SubViewport
        {
            Name = "WorldView", OwnWorld3D = true, UseHdr2D = true, Disable3D = true, TransparentBg = false,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, HandleInputLocally = false, GuiDisableInput = true,
        };
        AddChild(WorldView);
        worldImage = new TextureRect
        {
            Name = "WorldImage", Texture = WorldView.GetTexture(), MouseFilter = Control.MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
        };
        AddChild(worldImage);
        FitWorldView();

        Post = new WorldEnvironment { Environment = PostEnvironment(), Name = "Post" };
        WorldView.AddChild(Post);
        SunLight = new DirectionalLight2D { Name = "Sun", Height = 0.25f, Energy = 1, BlendMode = Light2D.BlendModeEnum.Add, RangeItemCullMask = PartArt.LightBit };
        WorldView.AddChild(SunLight);
        World = new WorldLayer(this);
        Fx = new Fx(this);
        Crafts = new CraftLayer(this);
        Map = new MapLayer(this);
        Crafts.Name = "Crafts"; Crafts.Plumes.Name = "Plumes"; Crafts.Glow.Name = "Glow";
        WorldView.AddChild(World);
        Fx.AddBackTo(WorldView);
        WorldView.AddChild(Crafts.Plumes);
        WorldView.AddChild(Crafts);
        Vapour = new VapourLayer(this) { Name = "Vapour" };
        WorldView.AddChild(Vapour);
        Fx.AddFrontTo(WorldView);
        WorldView.AddChild(Crafts.Glow);
        WorldView.AddChild(World.Front);
        AddChild(Map);
        Hud = new Hud(this);
        AddChild(Hud);
        Sound = new SoundBank();
        AddChild(Sound);

        Submit(new Command(ActionKind.Throttle, Throttle));
        BuildPoses(0);
        Screen = GetViewport().GetVisibleRect().Size;
        Cam.Reset(this);
        Hud.Toast("满油门已就绪 · 按 空格 或「分级」点火", UiKit.Info, 6);
    }

    // ---------------- commands ----------------
    public void Submit(Command c)
    {
        try { Sim.Submit(c); }
        catch (ArgumentOutOfRangeException) { GD.PushWarning($"command out of range: {c}"); }
        if (c.Kind is ActionKind.Throttle or ActionKind.Stage or ActionKind.Focus or ActionKind.Deploy or ActionKind.Jettison) predictDirty = true;
    }

    public void SetThrottle(double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (Math.Abs(t - Throttle) < 1e-4) return;
        Throttle = t;
        Submit(new Command(ActionKind.Throttle, t));
    }

    public void Stage()
    {
        lastStageRequest = Curr.Time;
        Submit(new Command(ActionKind.Stage));
    }
    double lastStageRequest = -1;
    /// <summary>True once the player has staged: the launch hour is fixed from here on.</summary>
    public bool Staged => lastStageRequest >= 0;

    /// <summary>Deploy every packed parachute on the focused vessel (kernel: part 0 = all chutes).</summary>
    public void Deploy()
    {
        var s = FocusState;
        if (s == null) return;
        if (!s.Parts.Any(p => p.Exists && GameData.Catalog[p.Type].Kind == PartKind.Chute && p.Canopy == Canopy.Packed))
        { Hud.Toast("没有可展开的降落伞", UiKit.Dim); return; }
        lastDeployRequest = Curr.Time;
        Submit(new Command(ActionKind.Deploy, 0));
    }
    double lastDeployRequest = -1;

    /// <summary>Jettison the first complete fairing (kernel: part 0).</summary>
    public void Jettison()
    {
        var s = FocusState;
        if (s == null) return;
        if (!s.Parts.Any(p => p.Exists && GameData.Catalog[p.Type].Kind == PartKind.Fairing && p.FairingHalf == 0))
        { Hud.Toast("没有可抛的整流罩", UiKit.Dim); return; }
        lastJettisonRequest = Curr.Time;
        Submit(new Command(ActionKind.Jettison, 0));
    }
    double lastJettisonRequest = -1;

    public void ToggleSas()
    {
        bool on = FocusState?.Sas ?? false;
        Submit(new Command(ActionKind.Sas, on ? 0 : 1));
    }

    public void HoldPitch(int dir, bool down)
    {
        if (dir < 0) holdLeft = down; else holdRight = down;
    }

    /// <summary>Direct analogue pitch for touch/automation (-1..1). Positive turns clockwise on screen.</summary>
    public double? PitchOverride;

    void UpdatePitch()
    {
        double p = PitchOverride ?? ((keyRight || holdRight ? 1 : 0) - (keyLeft || holdLeft ? 1 : 0));
        if (Math.Abs(p) < 0.01) p = 0; // the kernel refuses rails warp while Pitch != 0, so never leave a residue
        if (Math.Abs(p - pitchSent) < 1e-3 && (p == 0) == (pitchSent == 0)) return;
        pitchSent = p;
        Submit(new Command(ActionKind.Pitch, Math.Clamp(p, -1, 1)));
    }

    bool PitchInputHeld => keyLeft || keyRight || holdLeft || holdRight || PitchOverride is { } o && Math.Abs(o) >= 0.01;

    public int WarpIndex => Math.Max(0, Array.IndexOf(WarpLevels, Curr.Warp));
    public int WarpValue => Curr.Warp;

    public string? WarpBlockReason()
    {
        var s = FocusState;
        // CanWarp does not include the pitch input, but Warp > 4 is rejected while Pitch != 0 (see kernel feedback).
        if (s != null && s.Pitch != 0 && PitchInputHeld) return "正在俯仰（松开方向键）";
        if (Curr.CanWarp) return null;
        if (s == null) return "没有受控载具";
        if (s.Landed) return "载具在地面上";
        bool lit = s.Engines.Any(e => e.Thrust > 0);
        if (s.Throttle > 0 && lit) return "发动机仍在工作，先关闭油门（X）";
        if (s.Pitch != 0) return "正在俯仰";
        if (s.Orbit.Apoapsis == null) return "处于逃逸轨道";
        if (s.Orbit.Periapsis <= Earth.AtmosphereHeight) return $"近地点 {Fmt.Dist(s.Orbit.Periapsis)} 低于大气层顶 {Fmt.Dist(Earth.AtmosphereHeight)}";
        if (s.Throttle > 0) return "油门未关闭";
        return "轨道不满足上轨条件";
    }

    public void ChangeWarp(int step) => SetWarp(WarpLevels[Math.Clamp(WarpIndex + step, 0, WarpLevels.Length - 1)]);

    public void SetWarp(int level)
    {
        if (level == Curr.Warp || level == warpRequest && Curr.Warp == level) return;
        if (level > 4 && WarpBlockReason() is { } why)
        {
            Hud.Toast($"无法上轨加速：{why}。物理加速 1–4× 随时可用", UiKit.Warn);
            return;
        }
        warpRequest = level;
        if (level > 4 && FocusState is { Pitch: not 0 })
        {
            // A stale non-zero pitch (no key held) would make the kernel reject the warp.
            pitchSent = 0;
            Submit(new Command(ActionKind.Pitch, 0));
        }
        Submit(new Command(ActionKind.Warp, level));
    }
    int warpRequest = 1;

    public void FocusNext()
    {
        var ids = Curr.Vessels.Select(v => v.Id).OrderBy(i => i).ToList();
        if (ids.Count < 2) { Hud.Toast("没有其他载具", UiKit.Dim); return; }
        int k = ids.IndexOf(Curr.Focus);
        int next = ids[(k + 1) % ids.Count];
        focusRequest = next;
        Submit(new Command(ActionKind.Focus, next));
    }
    int focusRequest;

    // ---------------- main loop ----------------
    /// <summary>Same pixel size as the root viewport, same canvas units (so FRAGCOORD and screen px agree).</summary>
    void FitWorldView()
    {
        var logical = GetViewport().GetVisibleRect().Size;
        var pixels = GetViewport().GetTexture().GetSize();
        if (pixels.X < 1 || pixels.Y < 1) pixels = logical;
        var size = new Vector2I(Math.Max(1, Mathf.RoundToInt(pixels.X)), Math.Max(1, Mathf.RoundToInt(pixels.Y)));
        if (WorldView.Size != size) WorldView.Size = size;
        var over = new Vector2I(Mathf.RoundToInt(logical.X), Mathf.RoundToInt(logical.Y));
        bool scaled = over != size;
        WorldView.Size2DOverrideStretch = scaled;
        WorldView.Size2DOverride = scaled ? over : Vector2I.Zero;
        worldImage.Position = Vector2.Zero;
        worldImage.Size = logical;
    }

    public override void _Process(double delta)
    {
        Screen = GetViewport().GetVisibleRect().Size;
        FitWorldView();
        ReadKeys();
        UpdatePitch();

        double dt = Math.Clamp(delta, 0, 0.1);
        watch.Restart();
        var frame = Sim.Advance(dt);
        AdvanceMs = watch.Elapsed.TotalMilliseconds;
        if (frame.State.Time != Curr.Time || frame.Events.Count > 0)
        {
            Prev = Curr;
            Curr = frame.State;
        }
        double tickSpan = Simulation.Step * Math.Max(1, Curr.Warp);
        double render = Curr.Time - tickSpan * (1 - Math.Clamp(frame.Interpolation, 0, 1));
        double span = Curr.Time - Prev.Time;
        double t = span > 1e-9 ? Math.Clamp((render - Prev.Time) / span, 0, 1) : 1;
        double before = RenderTime;
        RenderTime = Prev.Time + span * t;
        SimDelta = Math.Clamp(RenderTime - before, 0, 0.5);
        BuildPoses(t);

        foreach (var e in frame.Events) HandleSignal(e);
        AfterEvents();

        Cam.Update(this, delta);
        View = Cam.View(this);
        SchedulePredict(delta);
        Env.Update(this, delta);
        UpdateLights();

        Fx.Step(SimDelta, delta);
        Sound.UpdateEngine(this, delta);
        World.Refresh();
        Crafts.QueueRedraw(); Vapour.QueueRedraw(); Crafts.Plumes.QueueRedraw(); Crafts.Glow.QueueRedraw();
        Map.QueueRedraw();
        Hud.Refresh(delta);
    }

    void ReadKeys()
    {
        if (Hud.TextFocus) return;
        keyLeft = Input.IsActionPressed("pitch_left");
        keyRight = Input.IsActionPressed("pitch_right");
        double rate = 0.7 * GetProcessDeltaTime();
        if (Input.IsActionPressed("throttle_up")) SetThrottle(Throttle + rate);
        if (Input.IsActionPressed("throttle_down")) SetThrottle(Throttle - rate);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseButton { Pressed: true } mb)
        {
            if (mb.ButtonIndex == MouseButton.WheelUp) Cam.ZoomBy(1.18);
            else if (mb.ButtonIndex == MouseButton.WheelDown) Cam.ZoomBy(1 / 1.18);
        }
        if (e is InputEventMagnifyGesture g) Cam.ZoomBy(g.Factor);
        if (e is not InputEventKey { Pressed: true, Echo: false }) return;
        if (e.IsActionPressed("throttle_full")) SetThrottle(1);
        else if (e.IsActionPressed("throttle_cut")) SetThrottle(0);
        else if (e.IsActionPressed("stage")) Stage();
        else if (e.IsActionPressed("sas")) ToggleSas();
        else if (e.IsActionPressed("deploy")) Deploy();
        else if (e.IsActionPressed("jettison")) Jettison();
        else if (e.IsActionPressed("warp_up")) ChangeWarp(1);
        else if (e.IsActionPressed("warp_down")) ChangeWarp(-1);
        else if (e.IsActionPressed("map")) Cam.ToggleMap(this);
        else if (e.IsActionPressed("zoom_in")) Cam.ZoomBy(1.4);
        else if (e.IsActionPressed("zoom_out")) Cam.ZoomBy(1 / 1.4);
        else if (e.IsActionPressed("focus_next")) FocusNext();
        else if (e.IsActionPressed("speed_mode")) OrbitalSpeed = !OrbitalSpeed;
        else if (e.IsActionPressed("relaunch")) Main.Instance.CallDeferred(nameof(Main.Relaunch));
        else if (e.IsActionPressed("workshop")) Main.Instance.CallDeferred(nameof(Main.ToWorkshop));
        else if (e.IsActionPressed("help")) Hud.ToggleHelp();
        else if (e.IsActionPressed("debug")) Hud.ToggleDebug();
        else return;
        GetViewport().SetInputAsHandled();
    }

    // ---------------- presentation environment ----------------
    /// <summary>2D HDR post: canvas background, bloom above 1.0 and AgX tonemapping (visual.md §2).
    /// Canvas layers above 1 (HUD) are left untouched.</summary>
    static Godot.Environment PostEnvironment()
    {
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Canvas,
            BackgroundCanvasMaxLayer = 1,
            GlowEnabled = true,
            GlowHdrThreshold = 1.0f,
            GlowHdrScale = 2.0f,
            GlowIntensity = 0.55f,
            GlowStrength = 1.0f,
            GlowBloom = 0.0f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Softlight,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = 1.0f,
        };
        for (int i = 0; i < 7; i++) env.SetGlowLevel(i, i is 1 or 3 or 5 ? 1 : 0);
        return env;
    }

    /// <summary>Change the weather (pad only, visual): the environment adapts immediately.</summary>
    public void SetWeather(Weather w)
    {
        Env.W = w;
        if (!Staged && w.LaunchHour != Sim.LaunchHour)
        {
            // Nothing has happened yet: restart the kernel at the new launch hour so the sun matches WorldState.Sun.
            Sim = new Simulation(Earth, Design, start, w.LaunchHour);
            Curr = Prev = Sim.State;
            RenderTime = Curr.Time;
            Submit(new Command(ActionKind.Throttle, Throttle));
            BuildPoses(0);
        }
        Env.Exposure = 0; // re-seed eye adaptation
        World.Refresh();
    }

    void UpdateLights()
    {
        // The sun is a DirectionalLight2D whose direction is the shared sun direction on screen.
        var sd = Env.SunScreen;
        SunLight.Rotation = Mathf.Atan2(-sd.Y, -sd.X) + Mathf.Pi / 2; // verified with the close-up shot: lit side faces the sun
        var c = Env.SunColor;
        float energy = Math.Max(c.R, Math.Max(c.G, c.B));
        SunLight.Color = energy > 1e-4f ? new Color(c.R / energy, c.G / energy, c.B / energy) : Colors.Black;
        SunLight.Energy = energy;
        SunLight.Enabled = energy > 1e-3f;
        PadGlow = Crafts.PadGlowAt(this);
        Post.Environment.TonemapExposure = (float)Env.Exposure;
    }

    // ---------------- interpolation ----------------
    void BuildPoses(double t)
    {
        Poses.Clear();
        var before = new Dictionary<int, VesselState>();
        foreach (var v in Prev.Vessels) before[v.Id] = v;
        foreach (var v in Curr.Vessels)
        {
            before.TryGetValue(v.Id, out var p);
            var pose = new Pose
            {
                Id = v.Id, S = v,
                Pos = p != null ? Gfx.Lerp(p.Position, v.Position, t) : v.Position,
                Vel = p != null ? Gfx.Lerp(p.Velocity, v.Velocity, t) : v.Velocity,
                Angle = p != null ? Gfx.LerpAngle(p.Angle, v.Angle, t) : v.Angle,
            };
            Dictionary<int, PartState>? old = null;
            if (p != null) { old = new(); foreach (var q in p.Parts) old[q.Id] = q; }
            double extent = 0;
            foreach (var part in v.Parts)
            {
                if (!part.Exists) continue;
                var def = GameData.Catalog[part.Type];
                Vec pos = part.Position; double ang = part.Angle;
                if (old != null && old.TryGetValue(part.Id, out var q))
                {
                    pos = Gfx.Lerp(q.Position, part.Position, t);
                    ang = Gfx.LerpAngle(q.Angle, part.Angle, t);
                }
                var pp = new PartPose(part, def, pos, ang);
                pose.Parts.Add(pp);
                pose.ById[part.Id] = pp;
                extent = Math.Max(extent, (pos - pose.Pos).Length + Math.Max(def.Height, def.Width) / 2);
            }
            pose.Length = Math.Max(2, extent * 2);
            Poses[v.Id] = pose;
        }
        FocusPose = Poses.TryGetValue(Curr.Focus, out var f) ? f : null;
    }

    public double Gravity(Vec r) => Earth.Mu / r.Dot(r);

    /// <summary>Catalog id of a part, including parts that have since been lost.</summary>
    public string TypeOf(int partId) => partId > 0 && Design.Nodes.Any(n => n.Id == partId) ? Design[partId].Part.Id : "";

    /// <summary>Fuel fraction available to each stage's engines, from part fuel and blueprint circuits.</summary>
    public List<(int Stage, double Fraction, bool Engines)> StageFuel()
    {
        var result = new List<(int, double, bool)>();
        var s = FocusState;
        if (s == null) return result;
        var present = s.Parts.Where(p => p.Exists).ToList();
        var ids = present.Select(p => p.Id).ToHashSet();
        int from = Math.Max(0, s.NextStage - 1);
        for (int i = from; i < Stages.Length; i++)
        {
            var engines = Stages[i].Where(id => ids.Contains(id) && Design[id].Part.IsMotor).ToList();
            if (engines.Count == 0) { if (Stages[i].Any(ids.Contains)) result.Add((i, -1, false)); continue; }
            var circuits = engines.Select(id => circuitOf[id]).ToHashSet();
            double fuel = 0, cap = 0;
            foreach (var p in present)
                if (circuitOf.TryGetValue(p.Id, out int c) && circuits.Contains(c))
                {
                    var def = GameData.Catalog[p.Type];
                    if (def.Amount <= 0) continue;
                    fuel += p.Resources.GetValueOrDefault(def.Propellant); cap += def.Amount;
                }
            result.Add((i, cap > 0 ? fuel / cap : 0, true));
        }
        return result;
    }

    // ---------------- prediction budget ----------------
    void SchedulePredict(double delta)
    {
        predictTimer -= delta;
        var s = FocusState;
        if (s == null) { Path = null; return; }
        if (Cam.MapFactor < 0.02 && !ForcePredict) return;
        bool inAir = s.Air.Density > 0;
        bool powered = s.Engines.Any(e => e.Thrust > 0);
        // Kernel 0.4 guidance: 5 Hz with limit 1500 in the atmosphere; 1 Hz while coasting in vacuum.
        // A powered vacuum arc changes every frame, so it keeps 5 Hz as well.
        double interval = inAir || powered ? 0.2 : 1.0;
        PredictLimit = inAir ? AtmosphereLimit : VacuumLimit;
        // Throttle, chute, separation or focus changes refresh at once (Submit and HandleSignal set the flag).
        if (predictDirty && interval - predictTimer >= 0.1) predictTimer = 0;
        if (predictTimer > 0) return;
        predictTimer = interval;
        predictDirty = false;
        watch.Restart();
        Path = Sim.Predict(PredictLimit);
        PredictMs = watch.Elapsed.TotalMilliseconds;
        PredictMsMax = Math.Max(PredictMsMax * 0.995, PredictMs);
        PathTime = Curr.Time;
        PredictCalls++;
    }
    public bool ForcePredict;
    /// <summary>Step budget passed to Predict.</summary>
    public int PredictLimit = AtmosphereLimit;
    public const int AtmosphereLimit = 1500, VacuumLimit = 6000;

    // ---------------- events ----------------
    void HandleSignal(Signal e)
    {
        OnSignal?.Invoke(e);
        bool focus = e.CraftId == Curr.Focus;
        Pose? pose = Poses.TryGetValue(e.CraftId, out var p) ? p : null;
        switch (e.Kind)
        {
            case EventKind.Ignition:
                if (pose != null && pose.ById.TryGetValue(e.PartId, out var eng)) Fx.Ignition(pose, eng);
                Cam.Kick(0.45);
                Sound.Play(SoundBank.Kind.Ignite, 0.8);
                if (focus && Curr.Time - lastIgnitionToast > 1) { Hud.Toast("点火", UiKit.Accent); lastIgnitionToast = Curr.Time; }
                break;
            case EventKind.Liftoff:
                if (focus && !Launched) { Launched = true; Hud.Toast("起飞！", UiKit.Good, 3); Cam.Kick(0.35); }
                else if (focus) Hud.Toast("离地", UiKit.Good);
                break;
            case EventKind.Stage:
                if (focus)
                {
                    int n = FocusState?.NextStage ?? 0;
                    if (n <= 1) Hud.ClearToasts();
                    Hud.Toast(n <= 1 ? "第 1 级激活" : $"第 {n} 级激活 · 分级", UiKit.Accent);
                    Cam.Kick(0.4);
                    Sound.Play(SoundBank.Kind.Stage, 1);
                }
                break;
            case EventKind.Split:
                predictDirty = true;
                if (e.PartId < 0) break; // fairing halves report negative ids; FairingReleased already announced them
                Hud.Toast($"分离：新载具 #{(int)e.Value}", UiKit.Info);
                Sound.Play(SoundBank.Kind.Stage, 0.6);
                break;
            case EventKind.FairingReleased:
                predictDirty = true;
                if (focus || pose != null) { Hud.Toast("整流罩分离", UiKit.Info); Sound.Play(SoundBank.Kind.Stage, 0.5); }
                break;
            case EventKind.Reefed:
                predictDirty = true;
                if (focus) Hud.Toast("降落伞收口展开", UiKit.Info);
                break;
            case EventKind.Opened:
                predictDirty = true;
                if (focus) { Hud.Toast("降落伞全开", UiKit.Good); Cam.Kick(0.3); }
                break;
            case EventKind.ChuteFailed:
                predictDirty = true;
                if (focus) Hud.Toast($"降落伞撕裂（动压 {Fmt.Pressure(e.Value)}）", UiKit.Bad, 3.5);
                break;
            case EventKind.Overheated:
                if (focus || pose != null)
                {
                    string name = pose != null && pose.ById.TryGetValue(e.PartId, out var hot) ? GameData.PartName(hot.Part.Type) : "零件";
                    Hud.Toast($"{name} 过热（{e.Value:0} K）", UiKit.Bad);
                }
                break;
            case EventKind.Splashdown:
                if (focus && Launched) { Hud.Toast("溅落", UiKit.Good, 3); Hud.ShowOutcome("已溅落", "载具落在水面上。"); }
                break;
            case EventKind.MaxQ:
                if (focus) Hud.Toast($"最大动压 {Fmt.Pressure(e.Value)}", UiKit.Warn, 3);
                break;
            case EventKind.Supersonic:
                if (focus) { Hud.Toast("突破音速", UiKit.Info); Cam.Kick(0.25); }
                break;
            case EventKind.Subsonic:
                if (focus) Hud.Toast("降至亚音速", UiKit.Dim);
                break;
            case EventKind.ExitAir:
                if (focus) Hud.Toast("离开大气层", UiKit.Info);
                break;
            case EventKind.EnterAir:
                if (focus) Hud.Toast("进入大气层", UiKit.Warn);
                break;
            case EventKind.FuelDepleted:
                if (focus && Curr.Time - lastFuelToast > 1) { Hud.Toast("燃料耗尽 · 可以分级", UiKit.Warn); lastFuelToast = Curr.Time; }
                break;
            case EventKind.Destroyed:
            {
                var part = Curr.Destroyed.LastOrDefault(d => d.Id == e.PartId);
                if (part != null)
                {
                    var vel = pose?.Vel ?? Earth.Surface(part.Position);
                    Fx.Explode(part, vel);
                    double dist = (part.Position - View.Camera).Length * View.Scale;
                    double near = Math.Clamp(1 - dist / 2500, 0.15, 1);
                    Cam.Kick(0.9 * near);
                    Sound.Play(SoundBank.Kind.Explode, near);
                    if (part.Type == "pod" && (focus || pose == null)) crashed = true;
                }
                if (focus || pose == null) destroyedThisFrame++;
                break;
            }
            case EventKind.Landing:
                if (focus && Launched && FocusState is not { Splashed: true }) { Hud.Toast("着陆", UiKit.Good, 3); Hud.ShowOutcome("已着陆", "载具着陆后保持当前姿态（模拟内核已知行为）。"); }
                break;
            case EventKind.Focus:
                Hud.Toast($"焦点：载具 #{e.CraftId}", UiKit.Info);
                Cam.FocusChanged(this);
                predictDirty = true;
                break;
            case EventKind.Rejected:
                if (warpRequest > 4 && Curr.Warp == 1) { Hud.Toast("时间加速已取消：" + (WarpBlockReason() ?? "条件不满足"), UiKit.Warn); warpRequest = 1; }
                else if (focusRequest != 0) { Hud.Toast("无法切换到该载具", UiKit.Warn); focusRequest = 0; }
                else if (Curr.Time - lastStageRequest < 0.5) Hud.Toast("没有更多分级", UiKit.Dim);
                else Hud.Toast("操作被拒绝", UiKit.Dim);
                break;
        }
    }
    double lastIgnitionToast = -10, lastFuelToast = -10;
    bool crashed;
    int destroyedThisFrame;

    public void AfterEvents()
    {
        if (destroyedThisFrame > 0)
        {
            Hud.Toast(destroyedThisFrame == 1 ? "零件损毁" : $"{destroyedThisFrame} 个零件损毁", UiKit.Bad);
            destroyedThisFrame = 0;
        }
        if (crashed)
        {
            crashed = false;
            Hud.ShowOutcome("坠毁", "指令舱已损毁。可以重新发射，或回装配间修改。");
        }
        else if (Curr.Focus == 0 || FocusPose == null) Hud.ShowOutcome("没有剩余载具", "");
    }
}
