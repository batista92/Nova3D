using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;

namespace GumMenusSample.Styles;

/// <summary>
/// "Orbital Relay" — a tense sci-fi operations game. Corner-anchored console over a faint grid,
/// monospace type, bracketed commands, cyan readouts with an amber focus color.
/// </summary>
internal sealed class TerminalStyle : MenuStyle
{
    private static readonly Color Void = new(6, 10, 14);
    private static readonly Color Console = new(10, 20, 26);
    private static readonly Color Cyan = new(120, 236, 255);
    private static readonly Color DimCyan = new(74, 150, 168);
    private static readonly Color Amber = new(255, 176, 0);
    private static readonly Color Ice = new(214, 248, 255);

    private readonly GumUiTheme _theme = new()
    {
        SurfaceColor = new Color(16, 38, 46),
        ForegroundColor = Ice,
        AccentColor = Amber,
        LabelColor = Cyan,
        BodyFont = new GumFontStyle(22, family: "Space Mono"),
        TitleFont = new GumFontStyle(44, family: "Space Mono", isBold: true),
        ButtonFont = new GumFontStyle(24, family: "Space Mono", isBold: true)
    };

    private Label? _clock;
    private Label? _cursor;
    private int _lastClockSecond = -1;

    public override string Name => "Terminal";
    public override Color Backdrop => Void;

    public override MenuScreen CreateMainMenu(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        _theme.ValidateAccessibility(a11y);
        _theme.ValidateLabelContrast(Console, a11y);
        Panel root = MenuParts.FullScreenRoot();
        AddGrid(root);
        AddClock(root, a11y);
        StackPanel column = AddConsole(root, 720f, 420f);

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.AddChild(MenuParts.Text(_theme, a11y, "// ORBITAL RELAY", title: true));
        _cursor = MenuParts.Text(_theme, a11y, "_", title: true, color: Amber);
        header.AddChild(_cursor);
        column.AddChild(header);
        column.AddChild(MenuParts.Text(_theme, a11y, "LINK STABLE · SECTOR 7G · 3 CREW",
            color: DimCyan));
        column.AddChild(new Panel { Height = 12f, Width = 10f });

        Button launch = MenuParts.Button(_theme, a11y, "[ LAUNCH SHIFT ]", context.Play, 560f, 60f);
        column.AddChild(launch);
        Button systems = MenuParts.Button(_theme, a11y, "[ SYSTEMS ]", context.OpenOptions, 560f, 60f);
        column.AddChild(systems);
        Button disconnect = MenuParts.Button(_theme, a11y, "[ DISCONNECT ]", context.Quit, 560f, 60f);
        column.AddChild(disconnect);

        return new MenuScreen(
            new GumUiScreen(root, "Terminal main menu") { InitialFocus = launch },
            launch, new FrameworkElement[] { launch, systems, disconnect });
    }

    public override MenuScreen CreateOptions(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        Panel root = MenuParts.FullScreenRoot();
        AddGrid(root);
        AddClock(root, a11y);
        _cursor = null;
        StackPanel column = AddConsole(root, 900f, 430f);

        column.AddChild(MenuParts.Text(_theme, a11y, "// SYSTEMS", title: true));
        (StackPanel musicRow, Slider music) = MenuParts.VolumeRow(_theme, a11y, "COMMS.MUSIC",
            context.Settings.MusicVolume, v => context.Settings.MusicVolume = v, 230f, 380f,
            "{0:000}%");
        column.AddChild(musicRow);
        (StackPanel sfxRow, Slider sfx) = MenuParts.VolumeRow(_theme, a11y, "HULL.SFX",
            context.Settings.EffectsVolume, v => context.Settings.EffectsVolume = v, 230f, 380f,
            "{0:000}%");
        column.AddChild(sfxRow);
        CheckBox motion = MenuParts.Toggle(_theme, a11y, "STABILIZE DISPLAY (REDUCE MOTION)",
            context.Settings.ReducedMotion, v => context.Settings.ReducedMotion = v, 760f);
        column.AddChild(motion);
        Button back = MenuParts.Button(_theme, a11y, "[ RETURN ]", context.Back, 320f, 60f);
        column.AddChild(back);

        return new MenuScreen(
            new GumUiScreen(root, "Terminal systems") { InitialFocus = music },
            back, new FrameworkElement[] { music, sfx, motion, back });
    }

    public override void Update(float totalSeconds, bool reducedMotion)
    {
        if (_cursor is not null)
            _cursor.IsVisible = reducedMotion || (int)(totalSeconds * 2f) % 2 == 0;

        int second = (int)totalSeconds;
        if (_clock is not null && second != _lastClockSecond)
        {
            // Text changes once per second, not every frame.
            _lastClockSecond = second;
            _clock.Text = $"T+{second / 3600:00}:{second / 60 % 60:00}:{second % 60:00}";
        }
    }

    private StackPanel AddConsole(Panel root, float width, float height)
    {
        Panel console = MenuParts.Fixed(new Panel { Width = width, Height = height });
        console.Anchor(Anchor.BottomLeft);
        console.X = 96f;   // offsets after Anchor: Anchor resets X/Y
        console.Y = -96f;
        root.AddChild(console);
        RectangleRuntime back = MenuParts.Rect(Console, 0f, 0f);
        back.Dock(Dock.Fill);
        console.AddChild(back);
        RectangleRuntime bar = MenuParts.Rect(Cyan, 6f, 0f);
        bar.Dock(Dock.Left);
        console.AddChild(bar);

        StackPanel column = MenuParts.Fixed(
            new StackPanel { X = 48f, Y = 40f, Width = width - 96f, Spacing = 16f }, height: false);
        console.AddChild(column);
        return column;
    }

    private void AddClock(Panel root, GumUiAccessibilitySettings a11y)
    {
        _lastClockSecond = -1;
        _clock = MenuParts.Text(_theme, a11y, "T+00:00:00",
            font: new GumFontStyle(28, family: "Space Mono", isBold: true), color: Amber);
        _clock.Anchor(Anchor.TopRight);
        _clock.X = -96f;
        _clock.Y = 72f;
        root.AddChild(_clock);
    }

    private static void AddGrid(Panel root)
    {
        // A static grid built once per screen.
        var grid = new Color(20, 44, 52);
        for (int i = 0; i <= 24; i++)
        {
            RectangleRuntime v = MenuParts.Rect(grid, 1f, 0f);
            v.Dock(Dock.FillVertically);
            v.X = i * 120f;
            root.AddChild(v);
        }
        for (int i = 0; i <= 12; i++)
        {
            RectangleRuntime h = MenuParts.Rect(grid, 0f, 1f);
            h.Dock(Dock.FillHorizontally);
            h.Y = i * 120f;
            root.AddChild(h);
        }
    }
}
