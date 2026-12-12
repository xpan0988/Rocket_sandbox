namespace Sim;

// Osculating two-body orbit. Apsides are heights above the surface.
public sealed record Orbit(double Periapsis, double? Apoapsis, double Eccentricity,
    double? Period, Vec PeriapsisPosition, Vec? ApoapsisPosition)
{
    public double? ToPeriapsis { get; init; }
    public double? ToApoapsis { get; init; }
    public static Orbit Measure(Planet body, Vec r, Vec v)
    {
        double radius = r.Length;
        double h = r.Tangent.Dot(v);
        Vec eccentric = v.Tangent * (-h / body.Mu) - r / radius;
        double e = eccentric.Length;
        Vec axis = e < 1e-12 ? r / radius : eccentric / e;
        double near = h * h / body.Mu / (1 + e);
        double inverseA = 2 / radius - v.Dot(v) / body.Mu;
        if (inverseA <= 0)
        {
            double? until = null;
            if (r.Dot(v) <= 0 && inverseA < 0 && e > 1)
            {
                double length = -1 / inverseA;
                double anomalyH = Math.Asinh(r.Dot(v) / (e * Math.Sqrt(body.Mu * length)));
                until = (anomalyH - e * Math.Sinh(anomalyH)) * Math.Sqrt(length * length * length / body.Mu);
            }
            return new(near - body.Radius, null, e, null, axis * near, null) { ToPeriapsis = until };
        }

        double a = 1 / inverseA;
        double far = 2 * a - near;
        double period = Math.Tau * Math.Sqrt(a * a * a / body.Mu);
        double anomaly = e < 1e-12 ? 0 : Math.Atan2(r.Dot(v) / Math.Sqrt(body.Mu * a), 1 - radius / a);
        double elapsed = (anomaly - e * Math.Sin(anomaly)) * period / Math.Tau;
        return new(near - body.Radius, far - body.Radius, e, period, axis * near, axis * -far)
        {
            ToPeriapsis = (period - elapsed) % period,
            ToApoapsis = (1.5 * period - elapsed) % period
        };
    }

    // Solve Kepler's equation on a bounded interval, including retrograde orbits.
    internal (Vec Position, Vec Velocity) Coast(Vec r, Vec v, double seconds)
    {
        double period = Period!.Value;
        double n = Math.Tau / period;
        double a = (PeriapsisPosition.Length + ApoapsisPosition!.Value.Length) / 2;
        Vec x = PeriapsisPosition / PeriapsisPosition.Length;
        Vec y = x.Tangent * Math.Sign(r.Tangent.Dot(v));
        double e = Eccentricity;
        double b = a * Math.Sqrt(1 - e * e);
        double start = Math.Atan2(r.Dot(y) / b, r.Dot(x) / a + e);
        double mean = Math.IEEERemainder(start - e * Math.Sin(start) + n * (seconds % period), Math.Tau);
        double lo = -Math.PI, hi = Math.PI;
        for (int i = 0; i < 55; i++)
        {
            double mid = (lo + hi) / 2;
            if (mid - e * Math.Sin(mid) < mean) lo = mid;
            else hi = mid;
        }
        var (sin, cos) = Math.SinCos((lo + hi) / 2);
        return (x * (a * (cos - e)) + y * (b * sin),
            (y * (b * cos) - x * (a * sin)) * (n / (1 - e * cos)));
    }
}
