namespace Sim;

public sealed record Forecast(IReadOnlyList<Vec> Points, bool Impact, bool Truncated);
public sealed partial class Simulation
{
    public Forecast Predict(int limit = 6000, int samples = 256)
    {
        if (limit < 1 || samples < 2 || samples > 100000) throw new ArgumentOutOfRangeException();
        if (Active is not { } b) return new([], false, false);
        List<Vec> points = [b.R];
        if (b.Grounded) return new(points.AsReadOnly(), true, false);
        bool burningSolid = b.Parts.Any(p => p.Solid && p.Enabled && p.Fuel > 0);
        var orbit = Orbit.Measure(Earth, b.R, b.V);
        if (!burningSolid && b.R.Length - Earth.Radius >= Earth.AtmosphereHeight)
        {
            double h = b.R.Cross(b.V), e = orbit.Eccentricity;
            if (orbit.Period is { } period && orbit.Periapsis > Earth.AtmosphereHeight)
            {
                for (int i = 1; i <= samples; i++) points.Add(orbit.Coast(b.R, b.V, period * i / samples).Position);
                return new(points.AsReadOnly(), false, false);
            }
            if (Math.Abs(h) > 1e-6 && orbit.PeriapsisPosition.Length > 0)
            {
                var axis = orbit.PeriapsisPosition / orbit.PeriapsisPosition.Length;
                double theta = Math.Atan2(axis.Cross(b.R) * Math.Sign(h), axis.Dot(b.R));
                double end = e >= 1 ? Math.Acos(-1 / e) - 1e-5 : theta + Math.Tau;
                for (int i = 1; i <= samples; i++)
                {
                    double a = theta + (end - theta) * i / samples;
                    double r = h * h / Earth.Mu / (1 + e * Math.Cos(a));
                    if (r <= 0 || !double.IsFinite(r)) break;
                    points.Add(axis.Rotate(Math.Sign(h) * a) * r);
                    if (r <= Earth.Radius) return new(points.AsReadOnly(), true, false);
                }
                return new(points.AsReadOnly(), false, false);
            }
        }
        // Freeze attitude and aggregate the current silhouette once. This forecast
        // never advances the live thermal, recovery or staging state.
        var copy = new Craft(0, b.Parts.Select(p => p.Copy()).ToList()) { R = b.R, V = b.V, Angle = b.Angle };
        copy.Measure();
        copy.Expose(b.V - Earth.Surface(b.R));
        double area = copy.Parts.Sum(p => p.Exposure * p.D.Area * p.D.Cd);
        double canopy = copy.Parts.Sum(p => p.ChuteArea);
        var solids = copy.Parts.Where(p => p.Solid && p.Enabled && p.Fuel > 0).ToArray();
        Vec up = b.R / b.R.Length;
        double foot = 0;
        foreach (var p in copy.Parts)
            for (int k = 0; k < 4; k++) foot = Math.Max(foot, -up.Dot(Corner(copy, p, k)));

        int stride = Math.Max(1, (int)Math.Ceiling((double)limit / samples));
        int elapsed = 0;
        long next = stride;
        while (elapsed < limit)
        {
            Vec r = copy.R, v = copy.V;
            var air = Earth.Atmosphere(r, Time + elapsed * Step);
            Vec relative = v - Earth.Surface(r) - air.Wind;
            double speed = relative.Length;
            double mach = speed / Earth.Sound;
            double drag = area * (1 + .65 * Math.Exp(-32 * (mach - 1.05) * (mach - 1.05))) + canopy;
            double rate = .5 * air.Density * speed * drag / copy.Mass;
            int ticks = Math.Min(10, limit - elapsed);
            if (rate * ticks * Step > .15 || Clearance(r, Time + elapsed * Step) - foot < speed * .25 + 1) ticks = 1;
            double dt = ticks * Step;
            Vec a = Earth.Gravity(r) - relative * (rate / (1 + rate * dt));
            foreach (var motor in solids)
            {
                double used = Math.Min(motor.Fuel, dt * motor.D.Flow);
                double pressure = Earth.Pressure > 0 ? air.Pressure / Earth.Pressure : 0;
                double thrust = motor.D.Vacuum + (motor.D.Sea - motor.D.Vacuum) * pressure;
                a += new Vec(1, 0).Rotate(b.Angle + motor.N.Angle) * (thrust * used / (motor.D.Flow * dt * copy.Mass));
                motor.Fuel -= used; copy.Mass -= used;
            }
            copy.R += v * dt + a * (.5 * dt * dt);
            copy.V += a * dt;
            elapsed += ticks;
            bool hit = Clearance(copy.R, Time + elapsed * Step) <= foot;
            if (hit || elapsed >= next || elapsed == limit) points.Add(copy.R);
            while (next <= elapsed) next += stride;
            if (hit) return new(points.AsReadOnly(), true, false);
        }
        return new(points.AsReadOnly(), false, true);
    }
}
