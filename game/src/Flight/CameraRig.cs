using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>
/// One continuous camera from the vehicle to the whole planet. Zoom is logarithmic; as the planet
/// shrinks on screen the camera centre slides to the planet centre, the view rotates from local
/// vertical to a fixed inertial orientation, and map overlays fade in (MapFactor 0 → 1).
/// Follow lag responds to non-gravitational acceleration; shake responds to thrust, dynamic pressure and events.
/// </summary>
public sealed class CameraRig
{
    public double ZoomLog, TargetZoom;
    double closeZoom;
    public double MapFactor { get; private set; }
    public Vec Pos { get; private set; }
    public double Up { get; private set; }
    Vector2 lag, lagVel;
    Vec slowAccel;
    double trauma, shakeTime;
    Vec transition; double transitionT;
    public Vector2 ShakeOffset { get; private set; }
    public double ShakeAmount { get; private set; }

    public double Scale => Math.Exp(ZoomLog);

    double MinZoom(Flight f) => Math.Log(f.Screen.Y * 0.07 / f.Earth.Radius);
    const double MaxZoom = 4.4; // ~80 px/m

    /// <summary>Default close zoom: the vessel fills <see cref="Fill"/> of the screen height (more on the pad).</summary>
    static double Fill(Flight f) => f.FocusState is { Landed: true } ? 0.52 : 0.42;

    public void Reset(Flight f)
    {
        double len = f.FocusPose?.Length ?? 20;
        closeZoom = TargetZoom = ZoomLog = Math.Clamp(Math.Log(f.Screen.Y * Fill(f) / Math.Max(8, len)), MinZoom(f), MaxZoom);
        if (f.FocusPose is { } p) { Pos = p.Pos; Up = Math.Atan2(p.Pos.Y, p.Pos.X); }
    }

    public void ZoomBy(double factor) => TargetZoom += Math.Log(factor);

    public void ToggleMap(Flight f)
    {
        if (MapFactor < 0.5)
        {
            closeZoom = ZoomLog;
            double reach = f.Earth.Radius + Math.Max(f.Earth.AtmosphereHeight, f.FocusState?.Orbit.Apoapsis ?? 0);
            TargetZoom = Math.Log(f.Screen.Y * 0.42 / reach);
        }
        else TargetZoom = closeZoom > Math.Log(f.Screen.Y * 3 / f.Earth.Radius) ? closeZoom : Math.Log(f.Screen.Y * Fill(f) / Math.Max(8, f.FocusPose?.Length ?? 20));
    }

    public void Kick(double amount) => trauma = Math.Min(1.2, trauma + amount);

    public void FocusChanged(Flight f)
    {
        if (f.FocusPose is { } p) { transition = Pos - Target(f, p.Pos); transitionT = 1; }
    }

    Vec Target(Flight f, Vec vessel) => vessel * (1 - MapFactor);

    /// <summary>World offset from the vessel to the middle of vessel + open canopy, eased; and the zoom that fits both.</summary>
    Vec canopyShift;
    double canopyFit = double.PositiveInfinity;

    /// <summary>Crown of the farthest deployed canopy on the focused vessel (same geometry as PartArt.Canopy), if any.</summary>
    static Vec? CanopyCrown(Flight f, Pose p)
    {
        Vec? best = null;
        double far = 0;
        foreach (var part in p.Parts)
        {
            if (part.Def.Kind != PartKind.Chute || part.Part.Canopy is Canopy.Packed or Canopy.Failed) continue;
            double full = Math.Sqrt(4 * Math.Max(part.Def.CanopyArea, 1) / Math.PI);
            bool reefed = part.Part.Canopy == Canopy.Reefed;
            double reach = full * (reefed ? 1.15 + 0.24 : 0.95 + 0.42) + part.Def.Height / 2;
            var air = p.Vel - f.Earth.Surface(part.Pos);
            var dir = air.Length > 1 ? air * (-1 / air.Length) : part.Axis;
            var crown = part.Pos + dir * reach;
            double d = (crown - p.Pos).Length;
            if (d > far) { far = d; best = crown; }
        }
        return best;
    }

    public void Update(Flight f, double dt)
    {
        // Parachute descent: keep the canopy and the vessel on screen together (centre between them, zoom out if needed).
        var shiftTarget = default(Vec);
        canopyFit = double.PositiveInfinity;
        if (f.FocusPose is { } fp && CanopyCrown(f, fp) is { } crown)
        {
            var span = crown - fp.Pos;
            shiftTarget = span * 0.5;
            canopyFit = Math.Log(f.Screen.Y * 0.6 / (span.Length + fp.Length * 0.6 + 2));
        }
        canopyShift += (shiftTarget - canopyShift) * (1 - Math.Exp(-dt * 2.5));
        TargetZoom = Math.Min(Math.Clamp(TargetZoom, MinZoom(f), MaxZoom), Math.Max(MinZoom(f), canopyFit));
        ZoomLog += (TargetZoom - ZoomLog) * (1 - Math.Exp(-dt * 7));
        double planetPx = f.Earth.Radius * Scale / (f.Screen.Y / 2);
        MapFactor = 1 - Gfx.Smooth(Math.Log(1.6), Math.Log(30), Math.Log(Math.Max(1e-9, planetPx)));

        var p = f.FocusPose;
        Vec vessel = p?.Pos ?? Pos;
        transitionT = Math.Max(0, transitionT - dt * 1.8);
        double ease = transitionT * transitionT * (3 - 2 * transitionT);
        Pos = Target(f, vessel + canopyShift) + transition * ease;
        double local = Math.Atan2(vessel.Y, vessel.X);
        Up = Gfx.LerpAngle(local, 0, Gfx.Smooth(0.05, 0.95, MapFactor));

        // Follow lag: the craft surges ahead of the camera when non-gravitational acceleration changes,
        // then the camera catches up (high-pass) with a small persistent part.
        Vec accel = default;
        if (p != null && !p.S.Landed) accel = p.S.Acceleration - f.Earth.Gravity(p.S.Position);
        double k = 1 - Math.Exp(-dt / 2.2);
        slowAccel += (accel - slowAccel) * k;
        var dir = new View(default, 1, Up, Vector2.Zero);
        Vector2 aScreen = dir.Offset(accel - slowAccel) * 7f + dir.Offset(accel) * 1.6f;
        float limit = f.Screen.Y * 0.22f;
        if (aScreen.Length() > limit) aScreen = aScreen.Normalized() * limit;
        aScreen *= (float)(1 - MapFactor);
        float fdt = (float)Math.Min(dt, 0.05);
        lagVel += ((aScreen - lag) * 18f - lagVel * 7f) * fdt;
        lag += lagVel * fdt;

        // Shake
        double amount = 0;
        if (p != null)
        {
            var s = p.S;
            double thrust = 0; foreach (var e in s.Engines) thrust += e.Thrust;
            double air = f.Earth.Density > 0 ? s.Air.Density / f.Earth.Density : 0;
            double tAcc = thrust / Math.Max(1, s.Mass) / 9.81;
            amount += tAcc * (0.35 + 0.65 * Math.Sqrt(air)) * 1.4 * (s.Height < 150 ? 2.2 : 1);
            amount += s.DynamicPressure / 12000 * 2.6;
            if (s.Mach is > 0.85 and < 1.25) amount += 3 * Math.Sqrt(air) * (1 - Math.Abs(s.Mach - 1.05) / 0.25);
        }
        trauma = Math.Max(0, trauma - dt * 1.4);
        amount += trauma * trauma * 22;
        amount *= 1 - MapFactor;
        amount = Math.Min(amount, 30);
        ShakeAmount = amount;
        shakeTime += dt;
        double tt = shakeTime;
        ShakeOffset = new Vector2(
            (float)(amount * (0.6 * Math.Sin(tt * 61.3) + 0.4 * Math.Sin(tt * 37.1 + 1.3))),
            (float)(amount * (0.6 * Math.Sin(tt * 53.7 + 0.7) + 0.4 * Math.Sin(tt * 29.3 + 2.1))));
    }

    public View View(Flight f)
    {
        // Near the ground the horizon drops toward the bottom: the ground line sits at ~74% of the screen height,
        // instead of under the screen centre, so the pad and the rocket fill the view rather than the soil.
        float y = f.Screen.Y * 0.54f;
        if (f.FocusState is { } s && s.Height < 5000)
        {
            // Height of the camera point (vessel plus any canopy shift) above the ground.
            double h = Math.Max(0, s.Height + canopyShift.Dot(s.Position / s.Position.Length));
            y = Math.Max(y, f.Screen.Y * 0.74f - (float)(h * Scale));
        }
        var centre = new Vector2(f.Screen.X / 2, f.Screen.Y / 2 + (y - f.Screen.Y / 2) * (float)(1 - MapFactor));
        return new View(Pos, Scale, Up, centre + lag + ShakeOffset);
    }
}
