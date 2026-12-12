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

    public void Reset(Flight f)
    {
        double len = f.FocusPose?.Length ?? 20;
        closeZoom = TargetZoom = ZoomLog = Math.Clamp(Math.Log(f.Screen.Y * 0.42 / Math.Max(8, len)), MinZoom(f), MaxZoom);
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
        else TargetZoom = closeZoom > Math.Log(f.Screen.Y * 3 / f.Earth.Radius) ? closeZoom : Math.Log(f.Screen.Y * 0.42 / Math.Max(8, f.FocusPose?.Length ?? 20));
    }

    public void Kick(double amount) => trauma = Math.Min(1.2, trauma + amount);

    public void FocusChanged(Flight f)
    {
        if (f.FocusPose is { } p) { transition = Pos - Target(f, p.Pos); transitionT = 1; }
    }

    Vec Target(Flight f, Vec vessel) => vessel * (1 - MapFactor);

    public void Update(Flight f, double dt)
    {
        TargetZoom = Math.Clamp(TargetZoom, MinZoom(f), MaxZoom);
        ZoomLog += (TargetZoom - ZoomLog) * (1 - Math.Exp(-dt * 7));
        double planetPx = f.Earth.Radius * Scale / (f.Screen.Y / 2);
        MapFactor = 1 - Gfx.Smooth(Math.Log(1.6), Math.Log(30), Math.Log(Math.Max(1e-9, planetPx)));

        var p = f.FocusPose;
        Vec vessel = p?.Pos ?? Pos;
        transitionT = Math.Max(0, transitionT - dt * 1.8);
        double ease = transitionT * transitionT * (3 - 2 * transitionT);
        Pos = Target(f, vessel) + transition * ease;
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
        var centre = f.Screen / 2 + new Vector2(0, f.Screen.Y * 0.04f) * (float)(1 - MapFactor);
        return new View(Pos, Scale, Up, centre + lag + ShakeOffset);
    }
}
