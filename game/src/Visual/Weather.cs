using System;
using Godot;

namespace RocketSandbox;

/// <summary>Visual-only weather (docs/visual.md §5). Every layer reads the same values through Env.
/// Heights are given for an Earth-like scale height of 8.5 km and scaled by the planet's ScaleHeight.</summary>
public sealed record Weather(
    string Id, string Name, double LaunchHour,
    double Cover, double Base, double Thickness, double Fog, double Haze,
    Color LightTint, double LightScale, double Rain, double Lightning, double Wind)
{
    public static readonly Weather[] Presets =
    {
        new("dawn", "晴朗黎明", 6.6, 0.15, 1800, 600, 0.15, 0.25, new Color(1.0f, 0.93f, 0.86f), 0.9, 0, 0, 2),
        new("noon", "正午", 12.0, 0.25, 1500, 900, 0.0, 0.15, new Color(1, 1, 1), 1.0, 0, 0, 4),
        new("overcast", "阴天", 10.5, 0.92, 900, 2600, 0.2, 0.35, new Color(0.92f, 0.96f, 1.0f), 0.75, 0.05, 0, 6),
        new("storm", "雷暴夜", 22.5, 1.0, 700, 5200, 0.3, 0.4, new Color(0.85f, 0.9f, 1.0f), 0.5, 0.9, 0.8, 14),
        new("fog", "雾晨", 7.0, 0.35, 400, 500, 0.85, 0.6, new Color(1.0f, 0.96f, 0.92f), 0.85, 0, 0, 1),
        new("clearing", "雨后初晴", 16.5, 0.45, 1400, 1600, 0.1, 0.05, new Color(1.0f, 0.97f, 0.92f), 1.05, 0, 0, 5),
    };

    public static Weather Default => Presets[1];

    public static Weather ById(string id) => Array.Find(Presets, w => w.Id == id) ?? Default;

    /// <summary>One of the presets with small perturbations; the seed is logged so shots are reproducible.</summary>
    public static Weather Random(int seed)
    {
        var rng = new Random(seed);
        var w = Presets[rng.Next(Presets.Length)];
        return w with
        {
            Id = w.Id + "-r" + seed,
            Name = w.Name + "（随机）",
            Cover = Math.Clamp(w.Cover + (rng.NextDouble() - 0.5) * 0.2, 0, 1),
            Wind = w.Wind + (rng.NextDouble() - 0.5) * 6,
        };
    }

    /// <summary>Weather picker shared by the workshop and the pad: every preset, then 随机 (a new random
    /// variation at each launch). <paramref name="changed"/> runs after Main's choice is updated.</summary>
    public static Godot.OptionButton Picker(Action? changed = null)
    {
        var pick = new Godot.OptionButton { CustomMinimumSize = new Godot.Vector2(140, UiKit.ButtonHeight), FocusMode = Godot.Control.FocusModeEnum.None, TooltipText = "天气与发射时刻（只影响画面）" };
        pick.AddThemeFontSizeOverride("font_size", 16);
        foreach (var w in Presets) pick.AddItem(w.Name);
        pick.AddItem("随机天气");
        pick.Select(Main.RandomWeather ? Presets.Length : Math.Max(0, Array.FindIndex(Presets, w => Main.CurrentWeather.Id.StartsWith(w.Id, StringComparison.Ordinal))));
        pick.ItemSelected += i =>
        {
            Main.RandomWeather = i >= Presets.Length;
            Main.CurrentWeather = Main.RandomWeather ? Random(System.Environment.TickCount) : Presets[i];
            changed?.Invoke();
        };
        return pick;
    }
}
