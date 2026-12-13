using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// Unified environment state (docs/visual.md §2, §5): sun direction, time of day, weather and camera
/// altitude. Computed once per frame from the interpolated kernel state and pushed to the global shader
/// parameters declared in project.godot, so every shader and every CPU-drawn layer reads the same values.
/// </summary>
public sealed class Env
{
    public Weather W = Weather.Default;
    /// <summary>Sun direction (world, unit): WorldState.Sun, set by the kernel from the preset's launch hour.</summary>
    public Vec Sun = new(1, 0);
    public double CamAlt, FocusAlt;
    /// <summary>Angle from screen-up to the camera's local up, toward screen right (0 when the view follows the vessel).</summary>
    public double Delta;
    /// <summary>Planet-fixed longitude offset: pixel longitude = screen angle from up + LonOffset.</summary>
    public double LonOffset;
    /// <summary>Sun angle from screen-up toward screen right.</summary>
    public double SunAngle;
    /// <summary>Cosine of the sun's zenith angle at the focus and at the camera.</summary>
    public double MuFocus, MuCamera;
    public Vector2 SunScreen;
    public Color SunColor, Ambient;
    /// <summary>Direct sunlight let through the clouds at the focus (0..1).</summary>
    public double CloudShade = 1;
    public double Flash, Night;
    public double CloudBase, CloudTop, Scale = 1;
    public double LocalHour;
    /// <summary>0 when the near terrain profile carries the ground, 1 when the planet disc shows the globe.</summary>
    public double Globe;
    /// <summary>Tonemap exposure, adapting slowly to the scene's light (dawn and dusk are brightened).</summary>
    public double Exposure = 1;

    readonly Random rng = new(5);
    double nextBolt = 2;
    public Vec BoltAt;
    public double BoltAge = 99;

    /// <summary>Ambient at night (linear): what the eye still sees under a moonless or overcast sky.</summary>
    public static readonly Color NightFloor = new(0.052f, 0.064f, 0.1f);
    public const double MaxExposure = 4.5;
    /// <summary>Adaptation key: the scene luminance the eye aims for. Only dim scenes (exposure above 1) depend on it.</summary>
    const double Key = 0.36;

    public const double TexturePeriod = 40000; // metres of along-track cloud noise per texture repeat

    /// <summary>Rayleigh and aerosol extinction per sea-level vertical column, used for sunlight colour.</summary>
    static readonly double[] BetaR = { 0.040, 0.072, 0.155 };

    public void Update(Flight f, double realDelta)
    {
        var e = f.Earth;
        var v = f.View;
        Sun = f.Curr.Sun;
        Scale = e.ScaleHeight / 8500.0;
        CloudBase = W.Base * Scale;
        CloudTop = CloudBase + W.Thickness * Scale;

        double rot = e.Rotation * f.RenderTime;
        double camAngle = Math.Atan2(v.Camera.Y, v.Camera.X);
        CamAlt = v.Camera.Length - e.Radius;
        Delta = Math.IEEERemainder(camAngle - v.Up, Math.Tau);
        LonOffset = Math.IEEERemainder(v.Up - rot, Math.Tau);

        var eUp = Gfx.Dir(v.Up);
        var eRight = eUp.Tangent;
        double upc = Sun.Dot(eUp), right = Sun.Dot(eRight);
        SunAngle = Math.Atan2(right, upc);
        SunScreen = new Vector2((float)right, (float)-upc);

        var focus = f.FocusPose?.Pos ?? v.Camera;
        FocusAlt = focus.Length - e.Radius;
        var fUp = focus / Math.Max(1, focus.Length);
        MuFocus = fUp.Dot(Sun);
        var cUp = v.Camera / Math.Max(1, v.Camera.Length);
        MuCamera = cUp.Dot(Sun);
        // Local solar time at the focus: noon when the sun is overhead, 6 h when it rises in the east.
        LocalHour = (12 - Math.Atan2(fUp.Tangent.Dot(Sun), MuFocus) * 12 / Math.PI + 24) % 24;

        var trans = Transmittance(e, FocusAlt, MuFocus);
        CloudShade = CloudTransmission(FocusAlt, MuFocus);
        float k = (float)(W.LightScale * CloudShade);
        SunColor = new Color((float)trans[0] * W.LightTint.R * k, (float)trans[1] * W.LightTint.G * k, (float)trans[2] * W.LightTint.B * k);

        // Ambient: sky light, dimmer with thinner air, greyer under cloud; a faint blue floor at night.
        double day = Gfx.Smooth(-0.15, 0.22, MuFocus);
        double twilight = Gfx.Smooth(-0.2, 0.05, MuFocus) * (1 - day);
        double rho = Math.Exp(-Math.Max(0, FocusAlt) / e.ScaleHeight);
        var sky = new Color(0.26f, 0.32f, 0.42f) * (float)(day * (0.12 + 0.88 * rho));
        sky += new Color(0.06f, 0.05f, 0.09f) * (float)(twilight * rho);
        double under = FocusAlt < CloudTop ? W.Cover : W.Cover * 0.3 * Gfx.Smooth(CloudTop * 3, CloudTop, FocusAlt);
        var grey = new Color(0.24f, 0.25f, 0.27f) * (float)(day * (0.55 + 0.45 * (1 - W.Cover)));
        Ambient = Gfx.Mix(sky, grey, under * 0.8);
        Ambient = new Color(Ambient.R * W.LightTint.R, Ambient.G * W.LightTint.G, Ambient.B * W.LightTint.B) * (float)W.LightScale;
        // Eye adaptation: aim the average lit surface at mid grey, within limits, ~1.5 s time constant. Measured on
        // the natural light only, so the night floor below is not cancelled by the adaptation it is meant to feed.
        double lum = 0.2126 * (SunColor.R * 0.35 + Ambient.R * 2.5) + 0.7152 * (SunColor.G * 0.35 + Ambient.G * 2.5) + 0.0722 * (SunColor.B * 0.35 + Ambient.B * 2.5);
        // Night floor (visual.md §2.4): starlight and airglow, plus light from below a cloud deck, a dim blue that
        // keeps the vessel, pad, terrain outline and water readable. Not scaled down by the weather's light scale.
        double dark = 1 - Gfx.Smooth(-0.1, 0.25, MuFocus);
        Ambient += NightFloor * (float)(0.35 + 0.65 * dark);
        Night = 1 - Gfx.Smooth(-0.15, 0.1, MuCamera);
        // Exposure floor (visual.md §2.4): at night the eye opens up to MaxExposure, so the night-floor ambient lands
        // at a readable dark blue instead of black.
        double target = Math.Clamp(Key / Math.Max(lum, 1e-3), 1, MaxExposure);
        Exposure += (target - Exposure) * Math.Min(1, realDelta / 1.5);
        if (f.Curr.Time < 0.5 || Exposure <= 0) Exposure = target;
        UpdateLightning(f, realDelta);
        Ambient += new Color(0.55f, 0.6f, 0.8f) * (float)(Flash * 1.5);

        // Globe shading takes over once the kernel's terrain relief shrinks below a few pixels (visual.md §4).
        Globe = Math.Max(f.Cam.MapFactor, 1 - Gfx.Smooth(1.5, 6, Math.Max(e.Terrain, 60) * v.Scale));
        Push(f, rot);
    }

    void UpdateLightning(Flight f, double dt)
    {
        Flash = Math.Max(0, Flash - dt * 5);
        BoltAge += dt;
        if (W.Lightning <= 0) return;
        nextBolt -= dt;
        if (nextBolt > 0) return;
        nextBolt = -Math.Log(1 - rng.NextDouble()) / (0.5 * W.Lightning) + 0.15;
        Flash = 0.7 + 0.6 * rng.NextDouble();
        BoltAge = 0;
        var cam = f.View.Camera;
        var up = cam / cam.Length;
        BoltAt = up * (f.Earth.Radius + CloudBase) + up.Tangent * ((rng.NextDouble() - 0.5) * 2 * Math.Max(600, f.Screen.X / f.View.Scale));
    }

    /// <summary>Column of air (in sea-level vertical columns) along a ray from altitude h with cos zenith mu.</summary>
    public static double Column(Planet e, double h, double mu)
    {
        double H = e.ScaleHeight, R = e.Radius;
        double Rho(double a) => a >= e.AtmosphereHeight ? 0 : Math.Exp(-Math.Max(0, a) / H);
        double Ch(double a, double m)
        {
            double x = Math.Max((R + a) / H, 700); // optical path uses Earth-like curvature so sunsets redden
            return 1 / (Math.Max(0, m) + 1 / Math.Sqrt(Math.PI * x / 2));
        }
        if (mu >= 0) return Rho(h) * Ch(h, mu);
        double ht = (R + Math.Max(0, h)) * Math.Sqrt(1 - mu * mu) - R;
        if (ht < 0) return double.PositiveInfinity;
        return Math.Max(0, 2 * Rho(ht) * Ch(ht, 0) - Rho(h) * Ch(h, -mu));
    }

    public double[] Transmittance(Planet e, double h, double mu)
    {
        double col = Column(e, h, mu);
        double aero = 0.02 + 0.1 * W.Haze + 0.15 * W.Fog;
        var t = new double[3];
        for (int i = 0; i < 3; i++) t[i] = double.IsInfinity(col) ? 0 : Math.Exp(-(BetaR[i] + aero) * col);
        // Soft planet shadow edge so the terminator is not a hard switch.
        double ht = (e.Radius + Math.Max(0, h)) * Math.Sqrt(Math.Max(0, 1 - mu * mu)) - e.Radius;
        double lit = mu >= 0 ? 1 : Gfx.Smooth(-e.ScaleHeight * 0.3, e.ScaleHeight * 0.6, ht);
        double norm = 1.0 / 0.92; // noon at sea level ≈ white
        for (int i = 0; i < 3; i++) t[i] *= lit * norm * (i == 2 ? 1.18 : i == 1 ? 1.06 : 1);
        return t;
    }

    /// <summary>Direct-sun transmission through the cloud deck for a point at altitude h.</summary>
    public double CloudTransmission(double h, double mu)
    {
        if (W.Cover <= 0 || h >= CloudTop) return 1;
        double path = (CloudTop - Math.Max(h, CloudBase)) / Math.Max(0.1, mu);
        double sigma = 1 / (350 * Scale);
        double t = Math.Exp(-sigma * path * Math.Pow(W.Cover, 1.3));
        return 1 - W.Cover * (1 - t);
    }

    void Push(Flight f, double rot)
    {
        var e = f.Earth;
        var v = f.View;
        double camWorld = Math.Atan2(v.Camera.Y, v.Camera.X);
        double s = (Math.IEEERemainder(camWorld - rot, Math.Tau) + Math.PI) * e.Radius;
        s %= TexturePeriod;
        var disc = v.ToScreen(new Vec(0, 0));
        double discR = e.Radius * v.Scale;
        Set("env_view", new Vector4(v.Center.X, v.Center.Y, (float)v.Scale, (float)Math.IEEERemainder(v.Up, Math.Tau)));
        Set("env_cam", new Vector4((float)CamAlt, (float)Delta, (float)LonOffset, (float)s));
        Set("env_planet", new Vector4((float)e.Radius, (float)e.ScaleHeight, (float)e.AtmosphereHeight, (float)e.Terrain));
        Set("env_disc", new Vector4(disc.X, disc.Y, (float)discR, (float)Globe));
        Set("env_sun", new Vector4((float)SunAngle, (float)MuFocus, SunScreen.X, SunScreen.Y));
        Set("env_sun_color", new Vector4(SunColor.R, SunColor.G, SunColor.B, (float)CloudShade));
        Set("env_ambient", new Vector4(Ambient.R, Ambient.G, Ambient.B, (float)Night));
        Set("env_cloud", new Vector4((float)W.Cover, (float)CloudBase, (float)(CloudTop - CloudBase), (float)W.Fog));
        Set("env_weather", new Vector4((float)W.Haze, (float)W.Rain, (float)Flash, (float)W.Wind));
        Set("env_time", new Vector4((float)(f.RenderTime % 100000), (float)(Time.GetTicksMsec() / 1000.0 % 100000), (float)e.Seed, (float)Scale));
        Set("env_tint", new Vector4(W.LightTint.R, W.LightTint.G, W.LightTint.B, (float)W.LightScale));
    }

    static void Set(string name, Vector4 value) => RenderingServer.GlobalShaderParameterSet(name, value);

    public static readonly string[] Globals =
        { "env_view", "env_cam", "env_planet", "env_disc", "env_sun", "env_sun_color", "env_ambient", "env_cloud", "env_weather", "env_time", "env_tint" };
}
