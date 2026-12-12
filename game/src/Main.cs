using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Application root: loads data and switches between the workshop and flight.</summary>
public partial class Main : Node
{
    public static Main Instance { get; private set; } = null!;
    Workshop? workshop;
    Flight? flight;

    public override void _Ready()
    {
        Instance = this;
        Controls.Register();
        var theme = UiKit.Theme;
        try
        {
            GameData.Load();
        }
        catch (Exception e)
        {
            var label = UiKit.Label("数据加载失败：\n" + e.Message, 22, UiKit.Bad);
            label.Position = new Vector2(40, 40);
            label.Theme = theme;
            AddChild(label);
            GD.PushError(e.ToString());
            return;
        }
        workshop = new Workshop { Theme = theme };
        AddChild(workshop);
        GD.Print($"Rocket Sandbox {ProjectSettings.GetSetting("application/config/version")} · Godot {Engine.GetVersionInfo()["string"]} · data {GameData.Source}");
        AutoTest.Begin(this);
    }

    public Workshop Workshop => workshop!;

    /// <summary>Weather for the next flight: a preset chosen on the pad or in the workshop (visual only).</summary>
    public static Weather CurrentWeather = Weather.Default;
    /// <summary>Draw a fresh random weather at every launch.</summary>
    public static bool RandomWeather;
    public Flight? CurrentFlight => flight;

    public Flight Launch(Blueprint blueprint, string world, Initial? start = null)
    {
        flight?.QueueFree();
        if (workshop != null) { workshop.Visible = false; workshop.ProcessMode = ProcessModeEnum.Disabled; }
        // Parse a copy so later edits never alias the running flight's design data.
        var copy = Blueprint.Parse(blueprint.ToJson(), GameData.Catalog);
        if (RandomWeather) CurrentWeather = Weather.Random(System.Environment.TickCount);
        flight = new Flight(copy, world, GameData.Worlds[world], start);
        AddChild(flight);
        return flight;
    }

    public void Relaunch()
    {
        if (flight == null) return;
        Launch(flight.Design, flight.WorldId);
    }

    public void ToWorkshop()
    {
        flight?.QueueFree();
        flight = null;
        if (workshop != null) { workshop.Visible = true; workshop.ProcessMode = ProcessModeEnum.Inherit; workshop.Refresh(); }
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e.IsActionPressed("screenshot")) Screenshot("manual");
    }

    public string Screenshot(string name)
    {
        DirAccess.MakeDirRecursiveAbsolute("user://screenshots");
        string path = $"user://screenshots/{name}-{DateTime.Now:yyyyMMdd-HHmmss}.png";
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print("screenshot " + ProjectSettings.GlobalizePath(path));
        return ProjectSettings.GlobalizePath(path);
    }
}
