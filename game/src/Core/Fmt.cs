using System;

namespace RocketSandbox;

public static class Fmt
{
    public static string Dist(double m)
    {
        double a = Math.Abs(m);
        if (a < 10000) return $"{m:0} m";
        if (a < 1e6) return $"{m / 1000:0.0} km";
        return $"{m / 1000:#,0} km";
    }

    public static string Speed(double v) => Math.Abs(v) < 100 ? $"{v:0.0} m/s" : $"{v:0} m/s";

    public static string Time(double? s)
    {
        if (s is not { } t || !double.IsFinite(t)) return "—";
        if (t < 0) return "-" + Time(-t);
        if (t < 60) return $"{t:0}s";
        if (t < 3600) return $"{(int)(t / 60)}m {(int)(t % 60):00}s";
        if (t < 86400) return $"{(int)(t / 3600)}h {(int)(t % 3600 / 60):00}m";
        return $"{(int)(t / 86400)}d {(int)(t % 86400 / 3600):00}h";
    }

    public static string Clock(double s) => $"T+{(int)(s / 3600):0}:{(int)(s % 3600 / 60):00}:{(int)(s % 60):00}";
    public static string Mass(double kg) => kg < 10000 ? $"{kg:0} kg" : $"{kg / 1000:0.0} t";
    public static string Pressure(double pa) => pa < 1000 ? $"{pa:0} Pa" : $"{pa / 1000:0.0} kPa";
    public static string Percent(double f) => $"{f * 100:0}%";
}
