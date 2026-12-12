using System;
using Godot;

namespace RocketSandbox;

/// <summary>Renderer self-check (autotest "lab"): HDR ramp, glow, tonemap and normal-mapped lighting of
/// polygons drawn under four rotations. Used to compare renderers; not part of normal play.</summary>
public partial class RenderLab : Node2D
{
    ShaderMaterial local = null!, canvas = null!;

    const string Shader = @"
shader_type canvas_item;
uniform bool rotate_normal = false;
varying vec2 axis;
void vertex() { axis = normalize((MODEL_MATRIX * vec4(1.0, 0.0, 0.0, 0.0)).xy); }
void fragment() {
    float nx = UV.y * 2.0 - 1.0;
    vec3 n = vec3(0.0, nx, sqrt(max(0.0, 1.0 - nx * nx)));
    if (rotate_normal) { vec2 side = vec2(-axis.y, axis.x); n.xy = side * nx; }
    NORMAL = n;
    COLOR = vec4(0.9, 0.92, 0.95, 1.0);
}";

    public override void _Ready()
    {
        var sh = new Shader { Code = Shader };
        local = new ShaderMaterial { Shader = sh };
        canvas = new ShaderMaterial { Shader = sh };
        canvas.SetShaderParameter("rotate_normal", true);
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Canvas,
            GlowEnabled = true,
            GlowHdrThreshold = 1.0f,
            GlowIntensity = 0.9f,
            GlowBloom = 0.05f,
            GlowBlendMode = Godot.Environment.GlowBlendModeEnum.Additive,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
        };
        env.SetGlowLevel(0, 1); env.SetGlowLevel(2, 1); env.SetGlowLevel(4, 1);
        AddChild(new WorldEnvironment { Environment = env });
        var sun = new DirectionalLight2D { Color = new Color(1, 0.95f, 0.85f), Energy = 1.2f, Height = 0.35f, Rotation = -Mathf.Pi / 2 };
        AddChild(sun); // rotation -90°: light travels toward -X (comes from the right)
        AddChild(new CanvasModulate { Color = new Color(0.25f, 0.27f, 0.32f) });
        for (int i = 0; i < 4; i++)
            AddChild(new LabPart { Material = local, Position = new Vector2(250 + i * 300, 520), Rotation = i * Mathf.Pi / 2 });
        AddChild(new LabBatch { Material = local });
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(0, 0, 1600, 900), new Color(0.05f, 0.06f, 0.08f));
        float[] k = { 0.25f, 0.5f, 1, 2, 4, 8, 16 };
        for (int i = 0; i < k.Length; i++)
        {
            DrawRect(new Rect2(80 + i * 210, 80, 160, 90), new Color(1f, 0.55f, 0.2f) * k[i]);
            DrawRect(new Rect2(80 + i * 210, 220, 160, 90), new Color(0.4f, 0.6f, 1f) * k[i]);
        }
    }
}

public partial class LabBatch : Node2D
{
    public override void _Draw()
    {
        for (int i = 0; i < 4; i++)
        {
            DrawSetTransform(new Vector2(250 + i * 300, 760), i * Mathf.Pi / 2 + 0.3f, Vector2.One);
            LabPart.Bar(this);
        }
    }
}

public partial class LabPart : Node2D
{
    public override void _Draw() => Bar(this);
    public static void Bar(CanvasItem ci)
    {
        var DrawPolygon = (Action<Vector2[], Color[], Vector2[]>)((a, b, c) => ci.DrawPolygon(a, b, c));
        var DrawLine = (Action<Vector2, Vector2, Color, float>)((a, b, c, w) => ci.DrawLine(a, b, c, w));
        // Local x is the long axis; UV.y runs across the width (0 → 1), like a cylinder seen side-on.
        var pts = new[] { new Vector2(-100, -40), new Vector2(100, -40), new Vector2(100, 40), new Vector2(-100, 40) };
        var uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
        DrawPolygon(pts, new[] { Colors.White, Colors.White, Colors.White, Colors.White }, uv);
        DrawLine(new Vector2(60, 0), new Vector2(100, 0), Colors.Red, 4); // marks local +x
    }
}
