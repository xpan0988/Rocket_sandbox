namespace Sim;

public enum Phase { Pad, Flying, Impact }
public enum FlightEvent { Ignition, Liftoff, Shutdown, FuelDepleted, Impact, Separation }
public readonly record struct Control(double Throttle, double Angle);
public readonly record struct Snapshot(double Time, Phase Phase, Vec Position, Vec Velocity,
    Vec Acceleration, double Fuel, Control Control, double Thrust, Air Air, double DynamicPressure,
    Orbit Orbit, bool CanWarp, double Angle, double AngularVelocity, int StagesRemaining,
    int PartCount, MassProperties MassProperties);

public sealed class Flight
{
    private readonly Planet body;
    private Vehicle craft;
    private readonly LegacyBlueprint? blueprint;
    private int stage;
    private double angle, spin;
    private readonly double maxStep;
    private Vec position, velocity;
    private double fuel, time;
    private Phase phase;
    private Control control;
    private double Thrust => craft.Thrust * control.Throttle;
    private Vec Direction => new(Math.Cos(angle), Math.Sin(angle));

    public Flight(Scenario scenario)
    {
        scenario.Validate();
        body = scenario.Earth;
        craft = scenario.Vehicle;
        maxStep = scenario.MaxStep;
        position = new(body.Radius, 0);
        fuel = craft.Fuel;
    }

    public Flight(Scenario scenario, LegacyBlueprint blueprint)
        : this(scenario with { Vehicle = blueprint.Active(blueprint.StageCount - 1).Vehicle })
    {
        this.blueprint = blueprint;
        stage = blueprint.StageCount - 1;
    }

    public IReadOnlyList<FlightEvent> Separate()
    {
        if (phase != Phase.Flying || stage == 0) return [];
        bool burning = Thrust > 0;
        control = control with { Throttle = 0 };
        craft = blueprint!.Active(--stage).Vehicle;
        fuel = craft.Fuel;
        return burning ? [FlightEvent.Shutdown, FlightEvent.Separation] : [FlightEvent.Separation];
    }

    // Critically damped attitude hold. Integrate the linear response exactly so
    // long vacuum coasts do not require one attitude update per physics tick.
    private void Rotate(double dt, double pressure)
    {
        if (blueprint == null) return;
        var inertia = blueprint.Measure(stage, fuel).Inertia;
        double rate = Math.Sqrt(blueprint.Parts[0].Torque / inertia);
        double error = Math.IEEERemainder(angle - control.Angle, Math.Tau);
        double slope = spin + rate * error;
        double decay = Math.Exp(-rate * dt);
        angle = Math.IEEERemainder(control.Angle + (error + slope * dt) * decay, Math.Tau);
        spin = (spin - rate * slope * dt) * decay *
            Math.Exp(-pressure * blueprint.Active(stage).Damping * dt / inertia);
    }

    public Snapshot State
    {
        get
        {
            var orbit = Orbit.Measure(body, position, velocity);
            var air = body.Atmosphere(position, time);
            Vec relative = velocity - air.Wind;
            return new(time, phase, position, velocity,
                phase == Phase.Flying ? Acceleration(position, velocity, fuel) : default,
                fuel, control, Thrust, air, 0.5 * air.Density * relative.Dot(relative),
                orbit, CanCoast(orbit), angle, spin, stage + 1,
                blueprint?.Active(stage).End + 1 ?? 1,
                blueprint?.Measure(stage, fuel) ?? new(craft.DryMass + fuel, 0, 0));
        }
    }

    private bool CanCoast(Orbit orbit) => phase == Phase.Flying && Thrust == 0 &&
        orbit.Period.HasValue && orbit.Periapsis > body.AtmosphereHeight;

    // Preview an immediate cutoff. The copy shares only immutable configuration.
    public IReadOnlyList<Vec> Predict(double horizon, int segments)
    {
        if (!double.IsFinite(horizon) || horizon <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizon));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(segments);
        List<Vec> points = [position];
        if (phase != Phase.Flying) return points;

        var orbit = Orbit.Measure(body, position, velocity);
        if (CanCoast(orbit))
        {
            horizon = Math.Min(horizon, orbit.Period!.Value);
            for (int i = 1; i <= segments; i++)
                points.Add(orbit.Coast(position, velocity, horizon * i / segments).Position);
        }
        else
        {
            var preview = (Flight)MemberwiseClone();
            for (int i = 0; i < segments && preview.phase == Phase.Flying; i++)
            {
                preview.Advance(horizon / segments, default);
                points.Add(preview.position);
            }
        }
        return points;
    }

    // Hold the command for the entire interval. Warp is only safe on a closed vacuum orbit.
    public IReadOnlyList<FlightEvent> Advance(double seconds, Control input, double warp = 1)
    {
        if (!double.IsFinite(seconds) || seconds <= 0 || !double.IsFinite(warp) || warp < 1 ||
            !double.IsFinite(time + seconds * warp))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!double.IsFinite(input.Angle) || !double.IsFinite(input.Throttle) ||
            input.Throttle is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(input));
        if (warp > 1 && (!State.CanWarp || input.Throttle > 0))
            throw new InvalidOperationException("Warp requires an unpowered orbit above the atmosphere.");
        if (phase == Phase.Impact) return [];

        List<FlightEvent> events = [];
        bool wasBurning = Thrust > 0;
        control = fuel > 0 && craft.Thrust > 0 ? input : input with { Throttle = 0 };
        if (blueprint == null) angle = input.Angle;
        if (wasBurning != (Thrust > 0))
            events.Add(wasBurning ? FlightEvent.Shutdown : FlightEvent.Ignition);

        var orbit = Orbit.Measure(body, position, velocity);
        if (CanCoast(orbit))
        {
            Rotate(seconds * warp, 0);
            (position, velocity) = orbit.Coast(position, velocity, seconds * warp);
            time += seconds * warp;
            return events;
        }

        while (seconds > 0 && phase != Phase.Impact)
        {
            double flow = craft.BurnRate * control.Throttle;
            double untilEmpty = flow > 0 ? fuel / flow : double.PositiveInfinity;
            double dt = Math.Min(seconds, Math.Min(maxStep, untilEmpty));
            if (phase == Phase.Pad && Thrust * Direction.X > (craft.DryMass + fuel) * body.SurfaceGravity)
            {
                phase = Phase.Flying;
                events.Add(FlightEvent.Liftoff);
            }
            if (phase == Phase.Flying)
            {
                if (blueprint != null)
                {
                    var air = body.Atmosphere(position, time);
                    Rotate(dt, .5 * air.Density * velocity.Dot(velocity));
                }
                // Explicit midpoint with mass sampled halfway through the burn.
                Vec midV = velocity + Acceleration(position, velocity, fuel) * (dt / 2);
                Vec midR = position + velocity * (dt / 2);
                velocity += Acceleration(midR, midV, fuel - flow * dt / 2) * dt;
                position += midV * dt;
            }
            time += dt;
            seconds -= dt;
            fuel = Math.Max(0, fuel - flow * dt);
            // Repeated subtraction can leave roundoff at the exact end of a burn.
            if (flow > 0 && (dt == untilEmpty || fuel <= craft.Fuel * 1e-12))
            {
                fuel = 0;
                control = control with { Throttle = 0 };
                events.Add(FlightEvent.FuelDepleted);
                events.Add(FlightEvent.Shutdown);
            }
            if (phase == Phase.Flying && position.Length <= body.Radius)
            {
                phase = Phase.Impact;
                spin = 0;
                position *= body.Radius / position.Length;
                velocity = default;
                control = default;
                events.Add(FlightEvent.Impact);
            }
        }
        return events;
    }

    private Vec Acceleration(Vec r, Vec v, double remaining)
    {
        var air = body.Atmosphere(r, time);
        Vec relative = v - air.Wind;
        Vec drag = relative * (-0.5 * air.Density * craft.DragArea * relative.Length);
        return r * (-body.Mu / (r.Dot(r) * r.Length)) +
            (Direction * Thrust + drag) / (craft.DryMass + remaining);
    }
}
