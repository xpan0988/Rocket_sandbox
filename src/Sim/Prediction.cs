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
        var orbit = Orbit.Measure(Earth, b.R, b.V);
        if (b.R.Length - Earth.Radius >= Earth.AtmosphereHeight)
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
        // Cutoff preview: use a private copy and the same drag/attitude integrator.
        var copy = new Craft(0, b.Parts.Select(p => p.Copy()).ToList())
        { R = b.R, V = b.V, Angle = b.Angle, Spin = b.Spin, Sas = b.Sas, Hold = b.Hold, Pitch = b.Pitch };
        int stride = Math.Max(1, limit / samples);
        for (int i = 1; i <= limit; i++)
        {
            copy.Integrate(Earth, Time + (i - 1) * Step, Step);
            bool hit = copy.R.Length - Earth.Radius <= Earth.Terrain + copy.Extent &&
                copy.Parts.Any(p => Enumerable.Range(0,4).Any(k=>Clearance(copy.R+Corner(copy,p,k),Time+i*Step)<=0));
            if (hit || i % stride == 0 || i == limit) points.Add(copy.R);
            if (hit) return new(points.AsReadOnly(), true, false);
        }
        return new(points.AsReadOnly(), false, true);
    }
}
