using System;
using Godot;

namespace RocketSandbox;

/// <summary>Shared touch-friendly theme and widget helpers. All controls have large hit targets.</summary>
public static class UiKit
{
    public static readonly Color Panel = new(0.06f, 0.08f, 0.11f, 0.86f);
    public static readonly Color PanelLine = new(1, 1, 1, 0.08f);
    public static readonly Color Text = new(0.92f, 0.94f, 0.97f);
    public static readonly Color Dim = new(0.62f, 0.67f, 0.74f);
    public static readonly Color Accent = new(1f, 0.62f, 0.25f);
    public static readonly Color Good = new(0.45f, 0.86f, 0.52f);
    public static readonly Color Warn = new(1f, 0.82f, 0.3f);
    public static readonly Color Bad = new(1f, 0.4f, 0.36f);
    public static readonly Color Info = new(0.45f, 0.75f, 1f);
    public const int ButtonHeight = 52;

    static Theme? theme;
    public static Theme Theme => theme ??= Build();

    public static Font CreateFont()
    {
        var f = new SystemFont
        {
            FontNames = new[] { "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC", "Hiragino Sans GB", "Noto Sans CJK SC", "Source Han Sans SC", "Sans-Serif" },
            Antialiasing = TextServer.FontAntialiasing.Gray,
            SubpixelPositioning = TextServer.SubpixelPositioning.Auto,
        };
        return f;
    }

    static StyleBoxFlat Box(Color bg, Color border, int radius = 10, int borderWidth = 1, int pad = 10)
    {
        var s = new StyleBoxFlat
        {
            BgColor = bg,
            BorderColor = border,
            CornerDetail = 6,
        };
        s.SetCornerRadiusAll(radius);
        s.SetBorderWidthAll(borderWidth);
        s.ContentMarginLeft = s.ContentMarginRight = pad + 4;
        s.ContentMarginTop = s.ContentMarginBottom = pad;
        return s;
    }

    static Theme Build()
    {
        var t = new Theme();
        var font = CreateFont();
        Gfx.Font = font;
        t.DefaultFont = font;
        t.DefaultFontSize = 18;

        var normal = Box(new Color(0.16f, 0.2f, 0.26f, 0.95f), new Color(1, 1, 1, 0.1f));
        var hover = Box(new Color(0.22f, 0.27f, 0.35f, 0.98f), new Color(1, 1, 1, 0.22f));
        var pressed = Box(new Color(0.85f, 0.45f, 0.15f, 1f), new Color(1, 0.75f, 0.45f, 0.8f));
        var disabled = Box(new Color(0.12f, 0.14f, 0.17f, 0.7f), new Color(1, 1, 1, 0.04f));
        var focus = Box(new Color(0, 0, 0, 0), new Color(1, 0.7f, 0.35f, 0.7f), 10, 2);
        foreach (var type in new[] { "Button", "OptionButton", "MenuButton" })
        {
            t.SetStylebox("normal", type, normal);
            t.SetStylebox("hover", type, hover);
            t.SetStylebox("pressed", type, pressed);
            t.SetStylebox("hover_pressed", type, pressed);
            t.SetStylebox("disabled", type, disabled);
            t.SetStylebox("focus", type, focus);
            t.SetColor("font_color", type, Text);
            t.SetColor("font_hover_color", type, Colors.White);
            t.SetColor("font_pressed_color", type, Colors.White);
            t.SetColor("font_hover_pressed_color", type, Colors.White);
            t.SetColor("font_disabled_color", type, new Color(1, 1, 1, 0.3f));
        }
        t.SetStylebox("panel", "PanelContainer", Box(Panel, PanelLine, 12, 1, 12));
        t.SetStylebox("panel", "Panel", Box(Panel, PanelLine, 12, 1, 12));
        t.SetStylebox("panel", "PopupPanel", Box(new Color(0.07f, 0.09f, 0.12f, 0.98f), new Color(1, 1, 1, 0.15f), 12, 1, 14));
        t.SetColor("font_color", "Label", Text);
        var edit = Box(new Color(0.03f, 0.04f, 0.06f, 0.9f), new Color(1, 1, 1, 0.15f), 8);
        t.SetStylebox("normal", "LineEdit", edit);
        t.SetStylebox("focus", "LineEdit", Box(new Color(0.03f, 0.04f, 0.06f, 0.9f), Accent, 8, 2));
        t.SetStylebox("panel", "ItemList", edit);
        t.SetStylebox("panel", "ScrollContainer", new StyleBoxEmpty());
        t.SetConstant("separation", "VBoxContainer", 8);
        t.SetConstant("separation", "HBoxContainer", 8);
        t.SetConstant("v_separation", "ItemList", 10);
        var grab = Box(Accent, Accent, 8, 0, 0);
        grab.ContentMarginLeft = grab.ContentMarginRight = grab.ContentMarginTop = grab.ContentMarginBottom = 0;
        var slider = Box(new Color(0.03f, 0.04f, 0.06f, 0.9f), new Color(1, 1, 1, 0.15f), 8, 1, 0);
        slider.ContentMarginLeft = slider.ContentMarginRight = 14;
        slider.ContentMarginTop = slider.ContentMarginBottom = 14;
        t.SetStylebox("slider", "VSlider", slider);
        t.SetStylebox("grabber_area", "VSlider", grab);
        t.SetStylebox("grabber_area_highlight", "VSlider", grab);
        t.SetIcon("grabber", "VSlider", GrabberIcon());
        t.SetIcon("grabber_highlight", "VSlider", GrabberIcon());
        t.SetConstant("scrollbar_h_separation", "ScrollContainer", 6);
        var bar = Box(new Color(1, 1, 1, 0.25f), new Color(0, 0, 0, 0), 6, 0, 0);
        bar.ContentMarginLeft = bar.ContentMarginRight = 7;
        t.SetStylebox("grabber", "VScrollBar", bar);
        t.SetStylebox("grabber_highlight", "VScrollBar", Box(new Color(1, 1, 1, 0.4f), new Color(0, 0, 0, 0), 6, 0, 0));
        t.SetStylebox("scroll", "VScrollBar", Box(new Color(0, 0, 0, 0.2f), new Color(0, 0, 0, 0), 6, 0, 0));
        return t;
    }

    static Texture2D GrabberIcon()
    {
        var img = Image.CreateEmpty(56, 28, false, Image.Format.Rgba8);
        for (int y = 0; y < 28; y++)
            for (int x = 0; x < 56; x++)
            {
                bool edge = x < 2 || y < 2 || x > 53 || y > 25;
                img.SetPixel(x, y, edge ? new Color(0.1f, 0.1f, 0.1f) : (y is 13 or 14 ? new Color(0.2f, 0.2f, 0.2f) : Colors.White));
            }
        return ImageTexture.CreateFromImage(img);
    }

    public static Button Button(string text, Action? onPressed = null, int minWidth = 0, int fontSize = 18)
    {
        var b = new Button { Text = text, CustomMinimumSize = new Vector2(minWidth, ButtonHeight), FocusMode = Control.FocusModeEnum.None };
        b.AddThemeFontSizeOverride("font_size", fontSize);
        if (onPressed != null) b.Pressed += onPressed;
        return b;
    }

    /// <summary>Button that reports press and release, for hold-to-act controls (pitch).</summary>
    public static Button HoldButton(string text, Action<bool> onHold, int minWidth = 80)
    {
        var b = Button(text, null, minWidth, 22);
        b.ButtonDown += () => onHold(true);
        b.ButtonUp += () => onHold(false);
        return b;
    }

    public static Label Label(string text, int size = 18, Color? color = null)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", size);
        if (color is { } c) l.AddThemeColorOverride("font_color", c);
        return l;
    }

    /// <summary>A compact translucent strip for transient messages.</summary>
    public static StyleBoxFlat ToastBox(Color accent)
    {
        var s = Box(new Color(0.04f, 0.05f, 0.07f, 0.72f), new Color(accent.R, accent.G, accent.B, 0.0f), 8, 0, 5);
        s.BorderWidthLeft = 3;
        s.BorderColor = accent;
        s.ContentMarginLeft = 12;
        return s;
    }

    public static PanelContainer PanelBox(Control child)
    {
        var p = new PanelContainer();
        p.AddChild(child);
        return p;
    }

    public static void Accentuate(Button b, Color color)
    {
        var s = Box(color, color.Lightened(0.3f), 10, 1);
        b.AddThemeStyleboxOverride("normal", s);
        b.AddThemeStyleboxOverride("hover", Box(color.Lightened(0.15f), color.Lightened(0.4f), 10, 1));
        b.AddThemeColorOverride("font_color", Colors.White);
    }
}
