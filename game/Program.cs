using Sim;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace RocketSandbox;

sealed partial class Game : Form
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var game = new Game();
        if (args.Contains("--preview")) game.Preview();
        else Application.Run(game);
    }

    static string Read(string file) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file));
    readonly Scenario world = Scenario.Parse(Read("demo.json"));
    Blueprint stack = null!;
    Blueprint player = null!;
    float cameraZoom = 1, mapZoom = 1;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly HashSet<Keys> held = [];
    Flight flight = null!;
    double throttle, target, previous, separation, impact;
    bool auto, paused, map;
    int warp = 1;
    PointF mouse = new(-1, -1);
    float ScaleFactor => Math.Min(ClientSize.Width / 1280f, ClientSize.Height / 720f);

    Game()
    {
        Text = "轨迹  /  ROCKET SANDBOX     ·     2D";
        BackColor = Color.FromArgb(5, 13, 27);
        DoubleBuffered = ResizeRedraw = true;
        ClientSize = new(1280, 720);
        MinimumSize = new(820, 510);
        StartPosition = FormStartPosition.CenterScreen;
        player = LoadDesign();
        ResetFlight();
        timer.Tick += (_, _) =>
        {
            double now = clock.Elapsed.TotalSeconds;
            double dt = Math.Min(.1, now - previous);
            previous = now;
            if (!paused && !editing) UpdateFlight(dt);
            Invalidate();
        };
        Shown += (_, _) => timer.Start();
        Deactivate += (_, _) => held.Clear();
        FormClosed += (_, _) => timer.Dispose();
    }

    void ResetFlight(bool demo = false)
    {
        lastPrediction = -1;
        stack = demo ? original : player;
        cameraZoom = mapZoom = 1;
        editing = false;
        flight = new(world, stack);
        paused = map = false;
        auto = demo;
        warp = 1;
        target = 0;
        throttle = demo ? 1 : 0;
        separation = impact = -100;
    }

    void Separate()
    {
        int oldCount = flight.State.PartCount;
        if (flight.Separate().Count == 0) return;
        discardEnd = oldCount;
        separation = flight.State.Time;
        throttle = 0;
    }

    void Command(Keys key)
    {
        if (key == Keys.E || editing) { Edit(key); return; }
        switch (key)
        {
            case Keys.R: ResetFlight(); break;
            case Keys.D: ResetFlight(true); break;
            case Keys.M: map = !map; break;
            case Keys.P: paused = !paused; break;
            case Keys.H: auto = false; target = Math.PI / 2; break;
            case Keys.T:
                if (flight.State.CanWarp && throttle == 0) warp = warp == 1 ? 10 : warp == 10 ? 100 : 1;
                break;
            case Keys.Space:
            case Keys.S:
            case Keys.Left:
            case Keys.Right:
            case Keys.Up:
            case Keys.Down:
                auto = false;
                warp = 1;
                if (key == Keys.S) Separate();
                if (key == Keys.Space)
                {
                    if (flight.State.Phase == Phase.Impact) ResetFlight();
                    else throttle = throttle > 0 ? 0 : 1;
                }
                break;
        }
    }

    protected override bool IsInputKey(Keys k) => true;
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (held.Add(e.KeyCode)) Command(e.KeyCode);
    }
    protected override void OnKeyUp(KeyEventArgs e) => held.Remove(e.KeyCode);
    protected override void OnMouseMove(MouseEventArgs e)
    {
        float k = ScaleFactor;
        mouse = new((e.X - ClientSize.Width / 2f) / k + 640, (e.Y - ClientSize.Height / 2f) / k + 360);
        Cursor = dragging ? Cursors.SizeAll : Buttons().Any(b => b.Box.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        OnMouseMove(e);
        if (editing && TankTile.Contains(mouse)) { dragging = true; Capture = true; return; }
        if (editing && e.Button == MouseButtons.Right && OverHull())
        {
            Edit(mouse.Y < JointY() ? Keys.D2 : Keys.D4);
            return;
        }
        foreach (var b in Buttons())
            if (b.Box.Contains(mouse)) { Command(b.Key); break; }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        Capture = false;
        OnMouseMove(e);
        if (editing && OverHull()) Edit(mouse.Y < JointY() ? Keys.D1 : Keys.D3);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (editing) return;
        float factor = MathF.Pow(1.12f, e.Delta / 120f);
        if (map) mapZoom = Math.Clamp(mapZoom * factor, .35f, 3);
        else cameraZoom = Math.Clamp(cameraZoom * factor, .4f, 1.1f);
    }

    void UpdateFlight(double dt)
    {
        var s = flight.State;
        if (dt <= 0 || s.Phase == Phase.Impact || (s.Phase == Phase.Pad && throttle == 0 && !held.Contains(Keys.Up))) return;
        if (auto) dt *= s.Time < 5 ? 1 : 5;
        while (dt > 1e-9)
        {
            s = flight.State;
            double step = dt;
            if (auto)
            {
                // Split frames at the same command boundaries as the headless trial.
                if (s.Time < 40) step = Math.Min(dt, 40 - s.Time);
                else if (s.Time < 100)
                {
                    if (s.StagesRemaining > 1) Separate();
                    target = Math.PI / 2;
                    throttle = 0;
                    step = Math.Min(dt, 100 - s.Time);
                }
                else if (s.Time < 128)
                {
                    throttle = 1;
                    step = Math.Min(dt, 128 - s.Time);
                }
                else { throttle = 0; auto = false; map = true; }
            }
            else
            {
                int Axis(Keys a, Keys b) => (held.Contains(a) ? 1 : 0) - (held.Contains(b) ? 1 : 0);
                target = Math.IEEERemainder(target + Axis(Keys.Right, Keys.Left) * dt, Math.Tau);
                throttle = Math.Clamp(throttle + Axis(Keys.Up, Keys.Down) * dt * .6, 0, 1);
            }
            if (!s.CanWarp || throttle > 0) warp = 1;
            var events = flight.Advance(step, new(throttle, target), warp);
            if (events.Contains(FlightEvent.FuelDepleted)) throttle = 0;
            if (events.Contains(FlightEvent.Impact)) { impact = clock.Elapsed.TotalSeconds; throttle = 0; auto = false; break; }
            dt -= step;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        float k = ScaleFactor;
        if (k <= 0) return;
        e.Graphics.TranslateTransform((ClientSize.Width - 1280 * k) / 2, (ClientSize.Height - 720 * k) / 2);
        e.Graphics.ScaleTransform(k, k);
        Render(e.Graphics);
    }

    void Preview()
    {
        void Save(string name)
        {
            using var bmp = new Bitmap(1280, 720);
            using var graphics = Graphics.FromImage(bmp);
            Render(graphics);
            bmp.Save(Path.GetFullPath(name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        player = original; ResetFlight();
        Save("pad"); Edit(Keys.E); Save("editor");
        Edit(Keys.D3); Edit(Keys.F); Edit(Keys.B); Edit(Keys.Escape);
        Command(Keys.Space);
        for (int i = 0; i < 30; i++) UpdateFlight(.1);
        Command(Keys.Space);
        for (int i = 0; i < 150; i++) UpdateFlight(.1);
        if (flight.State.Phase != Phase.Impact) throw new InvalidOperationException("Impact test failed");
        Command(Keys.R);
        if (flight.State.Phase != Phase.Pad) throw new InvalidOperationException("Reset test failed");
        ResetFlight(true);
        for (int i = 0; i < 32; i++) UpdateFlight(.1);
        Save("launch");
        for (int i = 0; i < 300; i++)
        {
            UpdateFlight(.1);
            if (i == 97) Save("coast");
        }
        Save("orbit");
        if (!flight.State.CanWarp || !map) Environment.ExitCode = 1;
    }
}
