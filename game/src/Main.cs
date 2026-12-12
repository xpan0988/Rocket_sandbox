using System;
using Godot;
using Sim;

namespace RocketSandbox;

/// <summary>Application root: loads data and switches between the workshop and flight.</summary>
public partial class Main : Node
{
    public static Main Instance { get; private set; } = null!;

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
        var info = UiKit.Label($"已载入 {GameData.Catalog.Count} 种零件、{GameData.Worlds.Count} 个星球尺度", 22, UiKit.Text);
        info.Position = new Vector2(40, 40);
        info.Theme = theme;
        AddChild(info);
        GD.Print($"Rocket Sandbox {ProjectSettings.GetSetting("application/config/version")} · Godot {Engine.GetVersionInfo()["string"]} · data {GameData.Source}");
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
