using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Developer harness, only active with command-line user args, e.g.
///   godot --path game -- --autotest=orbit --out=C:/tmp/run
/// Scenarios drive the game through the same Flight/Workshop methods the buttons use
/// (SetThrottle, Stage, pitch, warp, map) and record screenshots, frame times and telemetry.
/// It never touches simulation internals.
/// </summary>
public partial class AutoTest : Node
{
    readonly string scenario;
    readonly string outDir;
    readonly Main main;
    readonly List<string> log = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<double> frameMs = new();
    bool sampling;

    AutoTest(Main main, string scenario, string outDir) { this.main = main; this.scenario = scenario; this.outDir = outDir; ProcessMode = ProcessModeEnum.Always; }

    public static void Begin(Main main)
    {
        var args = OS.GetCmdlineUserArgs();
        string? s = args.FirstOrDefault(a => a.StartsWith("--autotest="))?.Split('=', 2)[1];
        if (s == null) return;
        string dir = args.FirstOrDefault(a => a.StartsWith("--out="))?.Split('=', 2)[1] ?? ProjectSettings.GlobalizePath("user://autotest");
        Directory.CreateDirectory(dir);
        var t = new AutoTest(main, s, dir) { Name = "AutoTest" };
        main.AddChild(t);
    }

    public override void _Ready() => _ = Run();

    public override void _Process(double delta) { if (sampling) frameMs.Add(delta * 1000); }

    void Log(string s)
    {
        string line = $"[{clock.Elapsed.TotalSeconds,7:0.0}s] {s}";
        GD.Print(line);
        log.Add(line);
        File.WriteAllLines(Path.Combine(outDir, $"{scenario}.log"), log);
    }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task Seconds(double s) { var end = clock.Elapsed.TotalSeconds + s; while (clock.Elapsed.TotalSeconds < end) await Frames(1); }

    async Task Shot(string name)
    {
        bool was = sampling; sampling = false;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var img = GetViewport().GetTexture().GetImage();
        string path = Path.Combine(outDir, name + ".png");
        img.SavePng(path);
        Log("screenshot " + path);
        await Frames(2);
        sampling = was;
    }

    void BeginSample() { frameMs.Clear(); sampling = true; }
    string EndSample(string label)
    {
        sampling = false;
        if (frameMs.Count == 0) return label + ": no frames";
        var sorted = frameMs.OrderBy(x => x).ToList();
        double avg = frameMs.Average();
        double p99 = sorted[(int)(sorted.Count * 0.99) - (sorted.Count >= 100 ? 1 : 0)];
        string r = $"{label}: {frameMs.Count} frames, avg {1000 / avg:0.0} fps ({avg:0.00} ms), 99th pct frame {p99:0.00} ms ({1000 / p99:0} fps), worst {sorted[^1]:0.00} ms";
        Log(r);
        return r;
    }

    async Task Run()
    {
        await Frames(10);
        Log($"Godot {Engine.GetVersionInfo()["string"]}, renderer {RenderingServer.GetVideoAdapterName()} / {RenderingServer.GetVideoAdapterVendor()}, OS {OS.GetName()}, vsync {DisplayServer.WindowGetVsyncMode()}, window {DisplayServer.WindowGetSize()}");
        Log($"CPU {OS.GetProcessorName()} ×{OS.GetProcessorCount()}");
        try
        {
            switch (scenario)
            {
                case "orbit": await Orbit(); break;
                case "perf": await Perf(); break;
                case "twr": await Twr(); break;
                case "editor": await Editor(); break;
                case "smoke": await Smoke(); break;
                case "warp": await Warp(); break;
                case "reentry": await Reentry(); break;
                case "hover": await Hover(); break;
                default: Log("unknown scenario " + scenario); break;
            }
        }
        catch (Exception e) { Log("FAILED " + e); }
        Log("done");
        await Frames(2);
        GetTree().Quit();
    }

    // ---------------------------------------------------------------- helpers
    Flight F => main.CurrentFlight!;
    VesselState S => F.FocusState!;

    static double Tilt(VesselState s) => Gfx.WrapAngle(s.Angle - Math.Atan2(s.Position.Y, s.Position.X));

    /// <summary>Same commands as the on-screen controls: analogue pitch toward a target tilt from local vertical.</summary>
    void Steer(double target)
    {
        var s = S;
        double err = Gfx.WrapAngle(target - Tilt(s));
        double rate = s.AngularVelocity - F.Earth.Rotation;
        F.PitchOverride = Math.Clamp(err * 6 - rate * 4, -1, 1);
    }

    void LimitTwr(double target)
    {
        var s = S;
        double thrust = s.Engines.Sum(e => e.Thrust);
        if (thrust <= 0 || f0.Throttle <= 0) return;
        double max = thrust / f0.Throttle;
        double want = target * s.Mass * F.Gravity(s.Position) / max;
        F.SetThrottle(Math.Clamp(want, 0.05, 1));
    }
    Flight f0 => F;

    bool flameout;

    bool StageEmpty()
    {
        if (flameout && S.NextStage < F.Stages.Length) { flameout = false; return true; }
        var s = S;
        var rows = F.StageFuel();
        var active = rows.FirstOrDefault(r => r.Stage == s.NextStage - 1);
        bool anyLit = s.Engines.Any(e => e.Thrust > 0);
        return s.NextStage < F.Stages.Length && (!anyLit || (active.Engines && active.Fraction <= 0.0001));
    }

    Flight Launch(Blueprint bp, string world = "scaled")
    {
        main.Workshop.Visible = false;
        return main.Launch(bp, world);
    }

    // ---------------------------------------------------------------- scenarios
    async Task Smoke()
    {
        await Shot("smoke-workshop");
        main.Workshop.Launch();
        await Seconds(1);
        F.Stage();
        await Seconds(4);
        await Shot("smoke-flight");
    }

    async Task Editor()
    {
        main.Workshop.LoadExample(0);
        await Seconds(1);
        await Shot("workshop-booster");
        main.Workshop.LoadExample(1);
        await Seconds(0.5);
        await Shot("workshop-two-stage");
    }

    async Task Orbit()
    {
        var ws = main.Workshop;
        ws.LoadExample(0);
        await Seconds(0.5);
        await Shot("01-workshop");
        var t0 = clock.Elapsed.TotalSeconds;
        ws.Launch();
        await Frames(2);
        Log($"workshop → pad in {(clock.Elapsed.TotalSeconds - t0) * 1000:0} ms");
        var f = F;
        var events = new List<Signal>();
        f.OnSignal += e =>
        {
            if (e.Kind != EventKind.Ignition && e.Kind != EventKind.Shutdown) events.Add(e);
            if (e.Kind == EventKind.FuelDepleted && e.CraftId == f.Curr.Focus) flameout = true;
        };
        f.Hud.ToggleDebug();
        await Seconds(1.5);
        await Shot("02-pad");
        f.ToggleSas();
        f.Stage();
        double ignite = f.Curr.Time;
        BeginSample();
        await Seconds(1.2);
        await Shot("03-ignition");
        bool maxQShot = false, stageShot = false, highShot = false;
        int stagesDone = 1;
        double targetAp = 72000;
        // Ascent: vertical to 800 m, then a progressive gravity turn toward the east (positive angle),
        // throttled to TWR ≈ 1.8 low down like a careful player.
        while (true)
        {
            await Frames(1);
            var s = S;
            if (f.Launched && s.Height < 10 && f.Curr.Time - ignite > 20) { Log("ascent failed: back on ground"); break; }
            double h = s.Height;
            double tilt = h < 700 ? 0 : Math.Min(1.4, 1.4 * Math.Pow(Math.Clamp((h - 700) / 22000, 0, 1), 0.45));
            Steer(tilt);
            LimitTwr(h < 12000 ? 1.9 : 2.4);
            if (!maxQShot && events.Any(e => e.Kind == EventKind.MaxQ)) { maxQShot = true; await Shot("04-maxq"); }
            if (StageEmpty())
            {
                f.Stage(); stagesDone++;
                Log($"stage {stagesDone} at t={f.Curr.Time - ignite:0.0}s h={h:0} v={s.Velocity.Length:0}");
                if (!stageShot) { stageShot = true; await Frames(25); await Shot("05-staging"); }
            }
            if (!highShot && h > 22000) { highShot = true; await Shot("06-high"); }
            if ((s.Orbit.Apoapsis ?? 1e9) > targetAp) break;
            if (f.Curr.Time - ignite > 900) { Log("ascent timeout"); break; }
        }
        f.SetThrottle(0);
        EndSample("ascent (1× physics, effects on)");
        Log($"MECO t={f.Curr.Time - ignite:0.0}s h={S.Height:0} Ap={S.Orbit.Apoapsis:0} Pe={S.Orbit.Periapsis:0}");
        f.Cam.ToggleMap(f);
        await Seconds(2.5);
        await Shot("07-map-suborbital");
        // Coast to apoapsis at 4× physics warp, holding prograde-horizontal.
        f.SetWarp(4);
        while (S.Orbit.ToApoapsis is { } ta && ta > 18 && S.Vertical > 0)
        {
            await Frames(1);
            Steer(Math.PI / 2);
            // Top up apoapsis lost to drag once out of the atmosphere.
            if (S.Air.Density <= 0 && S.Orbit.Apoapsis < targetAp - 1500) { f.SetWarp(1); f.SetThrottle(0.3); }
            else if (f.Throttle > 0 && S.Orbit.Apoapsis >= targetAp) { f.SetThrottle(0); f.SetWarp(4); }
        }
        f.SetWarp(1);
        await Frames(5);
        // Circularise at apoapsis
        f.SetThrottle(0.5);
        BeginSample();
        bool burnShot = false;
        while (S.Orbit.Periapsis < 56000)
        {
            await Frames(1);
            var s = S;
            // Hold the horizon; pitch below it while still climbing so the burn stays near apoapsis.
            Steer(Math.PI / 2 + Math.Clamp(s.Vertical / 250, -0.35, 0.35));
            LimitTwr(1.6);
            if (StageEmpty()) { f.Stage(); stagesDone++; Log($"stage {stagesDone} during circularisation"); }
            if (!burnShot && f.Cam.MapFactor > 0.8) { burnShot = true; await Seconds(0.4); await Shot("08-map-burn"); }
            if (s.Orbit.Apoapsis is null || s.Orbit.Apoapsis > 400000 || f.Curr.Time - ignite > 2000 || (s.Engines.All(e => e.Thrust <= 0) && s.NextStage >= F.Stages.Length)) { Log("circularisation incomplete"); break; }
        }
        f.SetThrottle(0);
        f.PitchOverride = 0;
        await Frames(3);
        f.PitchOverride = null;
        EndSample("circularisation burn (map view)");
        var o = S.Orbit;
        Log($"ORBIT? Pe={o.Periapsis:0} Ap={o.Apoapsis:0} e={o.Eccentricity:0.0000} period={o.Period:0}s CanWarp={f.Curr.CanWarp}");
        await Seconds(1);
        await Shot("09-orbit");
        // Time-warp stability
        double pe0 = S.Orbit.Periapsis, ap0 = S.Orbit.Apoapsis ?? double.NaN, simStart = f.Curr.Time;
        Log($"before warp: CanWarp={f.Curr.CanWarp} throttle={S.Throttle} pitch={S.Pitch} sas={S.Sas} lit={S.Engines.Count(e => e.Thrust > 0)} reason={f.WarpBlockReason()}");
        int before = events.Count;
        f.SetWarp(1000);
        await Seconds(0.5);
        Log($"warp requested 1000×: state warp = {f.Curr.Warp}, new events: {string.Join(",", events.Skip(before).Select(e => e.Kind))}");
        BeginSample();
        await Seconds(20);
        EndSample("1000× rails warp (map view)");
        await Shot("10-warp");
        var o2 = S.Orbit;
        Log($"after {f.Curr.Time - simStart:0} sim s of warp: ΔPe={o2.Periapsis - pe0:0.000} m ΔAp={(o2.Apoapsis ?? double.NaN) - ap0:0.000} m");
        f.SetWarp(1);
        await Frames(5);
        f.Cam.ToggleMap(f);
        await Seconds(2.5);
        await Shot("11-orbit-close");
        Log("events: " + string.Join(", ", events.GroupBy(e => e.Kind).Select(g => $"{g.Key}×{g.Count()}")));
        Log($"predict calls {f.PredictCalls}, last {f.PredictMs:0.0} ms, peak {f.PredictMsMax:0.0} ms");
    }

    async Task Warp()
    {
        var earth = GameData.Worlds["scaled"];
        double r = earth.Radius + 60000, v = Math.Sqrt(earth.Mu / r);
        var bp = Blueprint.Parse(GameData.Examples[1].Json, GameData.Catalog);
        main.Workshop.Visible = false;
        var f = main.Launch(bp, "scaled", new Initial(new Vec(r, 0), new Vec(0, v), Math.PI / 2));
        var events = new List<Signal>();
        f.OnSignal += e => events.Add(e);
        f.SetThrottle(0);
        await Seconds(1);
        Log($"before: CanWarp={f.Curr.CanWarp} warp={f.Curr.Warp} throttle={S.Throttle} pitch={S.Pitch} sas={S.Sas} Pe={S.Orbit.Periapsis:0} reason={f.WarpBlockReason()}");
        f.SetWarp(1000);
        await Seconds(1);
        Log($"after: warp={f.Curr.Warp} t={f.Curr.Time:0} events={string.Join(",", events.Select(e => e.Kind))}");
        f.Cam.ToggleMap(f);
        await Seconds(3);
        await Shot("warp-1000");
        f.SetWarp(1);
        await Seconds(1);
        // Variant: booster example, first stage armed (engines enabled), SAS on, throttle 0.
        foreach (var sas in new[] { false, true })
        {
            var b2 = Blueprint.Parse(GameData.Examples[0].Json, GameData.Catalog);
            var g = main.Launch(b2, "scaled", new Initial(new Vec(r, 0), new Vec(0, v), Math.PI / 2));
            var ev = new List<Signal>();
            g.OnSignal += e => ev.Add(e);
            g.SetThrottle(0);
            await Frames(2);
            g.Stage();
            if (sas) g.ToggleSas();
            await Seconds(0.5);
            Log($"variant sas={sas}: CanWarp={g.Curr.CanWarp} throttle={S.Throttle} pitch={S.Pitch} sas={S.Sas} next={S.NextStage} lit={S.Engines.Count(e => e.Thrust > 0)}");
            g.SetWarp(1000);
            await Seconds(0.5);
            Log($"variant sas={sas}: warp={g.Curr.Warp} events={string.Join(",", ev.Select(e => e.Kind).Where(k => k != EventKind.Ignition && k != EventKind.Shutdown))}");
        }
    }

    /// <summary>Reports which control receives the mouse over each stage-panel button (input routing check).</summary>
    async Task Hover()
    {
        var ws = main.Workshop;
        ws.LoadExample(1);
        await Frames(5);
        foreach (var b in All<Button>(ws).Where(b => b.Text.Contains("推后") || b.Text.Contains("提前") || b.Text.Contains("合并") || b.Text.Contains("发射")).ToList())
        {
            var c = b.GetGlobalRect().GetCenter();
            main.GetViewport().WarpMouse(c);
            await Frames(3);
            var h = main.GetViewport().GuiGetHoveredControl();
            Log($"'{b.Text}' disabled={b.Disabled} at {c} -> hovered {(h == null ? "null" : h.GetPath() + " " + h.GetClass() + " filter=" + h.MouseFilter)}");
        }
        string Stages() => string.Join(" | ", ws.Ed.CurrentStages().Select(x => string.Join(",", x))) + (ws.Ed.Bp.CustomStages == null ? " (default)" : " (custom)");
        Log("stages before: " + Stages());
        var push = All<Button>(ws).First(b => b.Text.Contains("推后") && !b.Disabled);
        var at = push.GetGlobalRect().GetCenter();
        main.GetViewport().WarpMouse(at);
        await Frames(2);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        await Frames(2);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        await Frames(3);
        Log("stages after real click: " + Stages());
        var push2 = All<Button>(ws).First(b => b.Text.Contains("推后") && !b.Disabled);
        push2.EmitSignal(BaseButton.SignalName.Pressed);
        await Frames(3);
        Log("stages after Pressed signal: " + Stages());
        // Same thing after going through the Open dialog, as a player would.
        await Click(All<Button>(ws).First(b => b.Text == "打开"));
        await Frames(5);
        var ex = All<Button>(main).Where(b => b.Text.Contains("两级（缩小")).ToList();
        Log($"example buttons found: {ex.Count}");
        if (ex.Count > 0) await Click(ex[0]);
        await Frames(5);
        Log("after open dialog: " + Stages());
        var push3 = All<Button>(ws).First(b => b.Text.Contains("推后") && !b.Disabled);
        var c3 = push3.GetGlobalRect().GetCenter();
        main.GetViewport().WarpMouse(c3);
        await Frames(3);
        var h3 = main.GetViewport().GuiGetHoveredControl();
        Log($"hover after dialog: {(h3 == null ? "null" : h3.GetPath().ToString() + " " + h3.GetClass())}");
        await Click(push3);
        Log("after clicking 推后 post-dialog: " + Stages());
    }

    async Task Click(Control c)
    {
        var at = c.GetGlobalRect().GetCenter();
        main.GetViewport().WarpMouse(at);
        await Frames(2);
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        await Frames(3);
    }

    static IEnumerable<T> All<T>(Node n) where T : Node
    {
        foreach (var c in n.GetChildren())
        {
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    /// <summary>Upper stage dropped into the atmosphere at orbital speed, to look at heating and plasma.</summary>
    async Task Reentry()
    {
        var earth = GameData.Worlds["scaled"];
        double r = earth.Radius + 62000;
        var bp = Blueprint.Parse(GameData.Examples[1].Json, GameData.Catalog);
        main.Workshop.Visible = false;
        var f = main.Launch(bp, "scaled", new Initial(new Vec(r, 0), new Vec(-900, 2700), Math.PI / 2 + 0.3));
        f.SetThrottle(0);
        f.SetWarp(4);
        int shot = 0;
        double next = 50000;
        double t0 = Time.GetTicksMsec() / 1000.0;
        while (Time.GetTicksMsec() / 1000.0 - t0 < 150 && f.FocusState is { } s && !s.Landed)
        {
            if (s.Height < next)
            {
                Log($"h={s.Height:0} mach={s.Mach:0.0} q={s.DynamicPressure:0} heating={s.Heating:0.0e0} plasma={GlowLayer.PlasmaIntensity(s):0.00}");
                await Shot($"reentry-{++shot}");
                next -= 7000;
                if (s.Height < 30000 && s.Mach < 1.5 || next < 5000) break;
            }
            await Frames(1);
        }
    }

    public static Blueprint HundredParts(IReadOnlyDictionary<string, Definition> catalog, int groups = 12)
    {
        var b = new Blueprint(catalog);
        int parent = b.Add("pod");
        var core = new List<int>();
        for (int i = 0; i < groups * 2 + 6; i++) { parent = b.Add("tank", parent, "bottom"); core.Add(parent); }
        b.Add("sea", parent, "bottom");
        for (int g = 0; g < groups; g++)
        {
            int host = core[2 * g + 1];
            foreach (int side in b.Symmetry(host, "side", 2))
            {
                bool left = b[side].Mount.Socket.StartsWith("left", StringComparison.Ordinal);
                int t = b.Add("tank", side, left ? "left" : "right", left ? "right" : "left");
                b.Add("sea", t, "bottom");
            }
        }
        return b;
    }

    async Task Perf()
    {
        var bp = HundredParts(GameData.Catalog);
        Log($"perf design: {bp.Nodes.Count} parts, {bp.Nodes.Count(n => n.Part.Kind == PartKind.Engine)} engines, errors: {string.Join("; ", bp.Validate())}");
        var st = bp.Stats(9.8);
        Log($"mass {st.Mass:0} kg, TWR {st.Twr:0.00}");
        var f = Launch(bp);
        f.Hud.ToggleDebug();
        await Seconds(1.5);
        BeginSample();
        await Seconds(5);
        EndSample("100 parts on pad, idle");
        f.ToggleSas();
        f.Stage();
        BeginSample();
        await Seconds(3);
        await Shot("perf-liftoff");
        await Seconds(12);
        EndSample("100 parts, 25 engines firing, liftoff + 15 s (smoke, steam, plumes)");
        await Shot("perf-ascent");
        f.Cam.ToggleMap(f);
        BeginSample();
        await Seconds(6);
        EndSample("100 parts, map view with 5 Hz atmospheric prediction");
        Log($"predict calls {f.PredictCalls}, last {f.PredictMs:0.0} ms, peak {f.PredictMsMax:0.0} ms, advance {f.AdvanceMs:0.00} ms");
        f.Cam.ToggleMap(f);
        f.SetWarp(4);
        BeginSample();
        await Seconds(6);
        EndSample("100 parts, 4× physics warp");
        Log($"particles live {f.Fx.Live}");
    }

    static Blueprint Column(int longTanks, string engine)
    {
        var b = new Blueprint(GameData.Catalog);
        int p = b.Add("pod");
        for (int i = 0; i < longTanks; i++) p = b.Add("long", p, "bottom");
        b.Add(engine, p, "bottom");
        return b;
    }

    async Task Twr()
    {
        foreach (var (name, bp) in new[] { ("TWR<1", Column(4, "vac")), ("TWR≈1.1", Column(6, "sea")), ("TWR≈2.2", Column(3, "sea")) })
        {
            var st = bp.Stats(9.8);
            var f = Launch(bp);
            await Seconds(1);
            f.ToggleSas();
            f.Stage();
            double ign = f.Curr.Time, liftoff = double.NaN;
            f.OnSignal += e => { if (e.Kind == EventKind.Liftoff && double.IsNaN(liftoff)) liftoff = e.Time; };
            double h5 = double.NaN, t10 = double.NaN, t100 = double.NaN;
            double h0 = S.Height;
            while (f.Curr.Time - ign < 20)
            {
                await Frames(1);
                double dh = S.Height - h0, dt = f.Curr.Time - ign;
                if (double.IsNaN(h5) && dt >= 5) h5 = dh;
                if (double.IsNaN(t10) && dh >= 10) t10 = dt;
                if (double.IsNaN(t100) && dh >= 100) t100 = dt;
                if (dt > 3 && dt < 3.05) await Shot($"twr-{name.Replace('<', 'l').Replace('≈', 'a')}-3s");
            }
            Log($"{name}: stats TWR {st.Twr:0.00}, liftoff event {(double.IsNaN(liftoff) ? "none" : $"+{liftoff - ign:0.00}s")}, height gain at +5s {h5:0.0} m, reach 10 m at {t10:0.0}s, 100 m at {t100:0.0}s, landed now {S.Landed}");
            main.ToWorkshop();
            await Frames(3);
        }
    }
}
