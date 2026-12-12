using Godot;

namespace RocketSandbox;

/// <summary>Keyboard shortcuts. Every action also has an on-screen button.</summary>
public static class Controls
{
    public static readonly (string Action, string Label, Key[] Keys)[] Map =
    {
        ("pitch_left", "向左俯仰（逆时针）", new[] { Key.A, Key.Left }),
        ("pitch_right", "向右俯仰（顺时针）", new[] { Key.D, Key.Right }),
        ("throttle_up", "油门增加", new[] { Key.W, Key.Shift }),
        ("throttle_down", "油门减少", new[] { Key.S, Key.Ctrl }),
        ("throttle_full", "满油门", new[] { Key.Z }),
        ("throttle_cut", "关闭发动机", new[] { Key.X }),
        ("stage", "分级 / 点火", new[] { Key.Space }),
        ("sas", "SAS 开关", new[] { Key.T }),
        ("deploy", "展开降落伞", new[] { Key.P }),
        ("jettison", "抛整流罩", new[] { Key.J }),
        ("warp_up", "时间加速 +", new[] { Key.Period }),
        ("warp_down", "时间加速 −", new[] { Key.Comma }),
        ("map", "地图视图（连续缩放）", new[] { Key.M }),
        ("zoom_in", "放大", new[] { Key.Equal, Key.KpAdd }),
        ("zoom_out", "缩小", new[] { Key.Minus, Key.KpSubtract }),
        ("focus_next", "切换焦点载具", new[] { Key.V }),
        ("speed_mode", "地面 / 轨道速度", new[] { Key.G }),
        ("relaunch", "重新发射", new[] { Key.R }),
        ("workshop", "回装配间", new[] { Key.Escape }),
        ("help", "操作说明", new[] { Key.H, Key.F1 }),
        ("screenshot", "截图（保存到 user://screenshots）", new[] { Key.F12 }),
        ("debug", "性能信息", new[] { Key.F3 }),
    };

    public static void Register()
    {
        foreach (var (action, _, keys) in Map)
        {
            if (InputMap.HasAction(action)) InputMap.EraseAction(action);
            InputMap.AddAction(action);
            foreach (var k in keys) InputMap.ActionAddEvent(action, new InputEventKey { PhysicalKeycode = k });
        }
    }

    public static string Keys(string action)
    {
        foreach (var (a, _, keys) in Map)
            if (a == action)
                return string.Join(" / ", System.Array.ConvertAll(keys, k => OS.GetKeycodeString(k)));
        return "";
    }
}
