using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;

namespace GumMenusSample.Styles;

/// <summary>
/// "Northern Passes" — a calm exploration/strategy game. Full-height parchment panel on the left
/// so the world stays visible on the right, classical serif type, leather buttons, rust accents.
/// </summary>
internal sealed class FrontierStyle : MenuStyle
{
    private static readonly Color Dusk = new(34, 46, 48);
    private static readonly Color Parchment = new(236, 225, 199);
    private static readonly Color Ink = new(46, 34, 24);
    private static readonly Color Leather = new(82, 56, 36);
    private static readonly Color Rust = new(196, 98, 45);
    private static readonly Color Sand = new(250, 240, 220);

    private readonly GumUiTheme _theme = new()
    {
        SurfaceColor = Leather,
        ForegroundColor = Sand,
        AccentColor = Rust,
        LabelColor = Ink,
        BodyFont = new GumFontStyle(28, family: "Crimson Text"),
        TitleFont = new GumFontStyle(76, family: "Marcellus"),
        ButtonFont = new GumFontStyle(30, family: "Marcellus")
    };

    private RectangleRuntime? _routeMarker;

    public override string Name => "Frontier";
    public override Color Backdrop => Dusk;

    public override MenuScreen CreateMainMenu(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        _theme.ValidateAccessibility(a11y);
        _theme.ValidateLabelContrast(Parchment, a11y);
        Panel root = MenuParts.FullScreenRoot();
        AddWorldHint(root);
        StackPanel column = AddParchment(root);

        column.AddChild(MenuParts.Text(_theme, a11y, "Northern", title: true));
        column.AddChild(MenuParts.Text(_theme, a11y, "Passes", title: true));
        column.AddChild(MenuParts.Text(_theme, a11y, "Chart the ridge before the first snow.",
            font: new GumFontStyle(26, family: "Crimson Text", isItalic: true)));
        column.AddChild(Rule(440f));

        Button resume = MenuParts.Button(_theme, a11y, "Continue Expedition", context.Play, 440f, 64f);
        column.AddChild(resume);
        column.AddChild(MenuParts.Text(_theme, a11y, "Day 14 · Ridge Camp · 2h 41m",
            font: new GumFontStyle(22, family: "Crimson Text"), color: new Color(110, 84, 60)));
        Button journal = MenuParts.Button(_theme, a11y, "Settings", context.OpenOptions, 440f, 56f);
        column.AddChild(journal);
        Button leave = MenuParts.Button(_theme, a11y, "Leave", context.Quit, 440f, 56f);
        column.AddChild(leave);

        return new MenuScreen(
            new GumUiScreen(root, "Frontier main menu") { InitialFocus = resume },
            resume, new FrameworkElement[] { resume, journal, leave });
    }

    public override MenuScreen CreateOptions(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        Panel root = MenuParts.FullScreenRoot();
        AddWorldHint(root);
        StackPanel column = AddParchment(root);

        column.AddChild(MenuParts.Text(_theme, a11y, "Settings",
            font: new GumFontStyle(60, family: "Marcellus")));
        column.AddChild(Rule(440f));
        column.AddChild(MenuParts.Text(_theme, a11y, "Music"));
        (StackPanel musicRow, Slider music) = MenuParts.VolumeRow(_theme, a11y, "",
            context.Settings.MusicVolume, v => context.Settings.MusicVolume = v, 0f, 360f);
        column.AddChild(musicRow);
        column.AddChild(MenuParts.Text(_theme, a11y, "Wind & footsteps"));
        (StackPanel sfxRow, Slider sfx) = MenuParts.VolumeRow(_theme, a11y, "",
            context.Settings.EffectsVolume, v => context.Settings.EffectsVolume = v, 0f, 360f);
        column.AddChild(sfxRow);
        CheckBox motion = MenuParts.Toggle(_theme, a11y, "Still camera & map",
            context.Settings.ReducedMotion, v => context.Settings.ReducedMotion = v, 440f);
        column.AddChild(motion);
        Button back = MenuParts.Button(_theme, a11y, "Return", context.Back, 440f, 56f);
        column.AddChild(back);

        return new MenuScreen(
            new GumUiScreen(root, "Frontier settings") { InitialFocus = music },
            back, new FrameworkElement[] { music, sfx, motion, back });
    }

    public override void Update(float totalSeconds, bool reducedMotion)
    {
        if (_routeMarker is null) return;
        // A marker drifting along the route; parked when motion is reduced.
        float t = reducedMotion ? 0.35f : (MathF.Sin(totalSeconds * 0.4f) + 1f) * 0.5f;
        _routeMarker.X = MathHelper.Lerp(-520f, -180f, t);
        _routeMarker.Y = MathHelper.Lerp(-120f, -360f, t);
    }

    private StackPanel AddParchment(Panel root)
    {
        var panel = new Panel();
        panel.Dock(Dock.Left);
        MenuParts.Fixed(panel, height: false).Width = 600f; // after Dock, which sets units
        root.AddChild(panel);
        RectangleRuntime paper = MenuParts.Rect(Parchment, 0f, 0f);
        paper.Dock(Dock.Fill);
        panel.AddChild(paper);
        RectangleRuntime edge = MenuParts.Rect(Rust, 6f, 0f);
        edge.Dock(Dock.Right);
        panel.AddChild(edge);

        StackPanel column = MenuParts.Fixed(new StackPanel { Width = 460f, Spacing = 14f }, height: false);
        column.Anchor(Anchor.Left);
        column.X = 80f;
        panel.AddChild(column);
        return column;
    }

    private void AddWorldHint(Panel root)
    {
        // Stands in for the 3D world a real game draws behind the menu: ridge lines and a route.
        (float x, float y, float w, Color c)[] ridges =
        {
            (-700f, -260f, 900f, new Color(58, 74, 74)),
            (-900f, -160f, 1100f, new Color(70, 88, 84)),
            (-600f, -60f, 800f, new Color(84, 102, 94))
        };
        foreach ((float x, float y, float w, Color c) in ridges)
        {
            RectangleRuntime ridge = MenuParts.Rect(c, w, 18f);
            ridge.Anchor(Anchor.BottomRight);
            ridge.X = x + w;
            ridge.Y = y;
            ridge.Rotation = -6f;
            root.AddChild(ridge);
        }
        _routeMarker = MenuParts.Rect(Rust, 22f, 22f);
        _routeMarker.Anchor(Anchor.BottomRight);
        _routeMarker.Rotation = 45f;
        root.AddChild(_routeMarker);
    }

    private static RectangleRuntime Rule(float width) =>
        MenuParts.Rect(new Color(150, 120, 88), width, 2f);
}
