using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;
using RenderingLibrary.Graphics;

namespace GumMenusSample.Styles;

/// <summary>
/// "Turbo Orbit" — a loud arcade racer. Centered composition, one chunky display face, saturated
/// magenta/yellow on deep violet, diagonal speed stripes and a gently pulsing title.
/// </summary>
internal sealed class ArcadeStyle : MenuStyle
{
    private static readonly Color Violet = new(26, 10, 48);
    private static readonly Color Magenta = new(196, 18, 110);
    private static readonly Color Yellow = new(255, 214, 10);
    private static readonly Color Cyan = new(0, 214, 230);
    private static readonly Color White = new(255, 250, 240);

    private readonly GumUiTheme _theme = new()
    {
        SurfaceColor = Magenta,
        ForegroundColor = White,
        AccentColor = Yellow,
        BodyFont = new GumFontStyle(26, family: "Bungee"),
        TitleFont = new GumFontStyle(104, family: "Bungee"),
        ButtonFont = new GumFontStyle(34, family: "Bungee")
    };

    private Label? _title;
    private Label? _titleShadow;

    public override string Name => "Arcade";
    public override Color Backdrop => Violet;

    public override MenuScreen CreateMainMenu(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        _theme.ValidateAccessibility(a11y);
        Panel root = MenuParts.FullScreenRoot();
        AddSpeedStripes(root);

        StackPanel column = MenuParts.Fixed(new StackPanel { Width = 1400f, Spacing = 22f }, height: false);
        column.Anchor(Anchor.Center);
        root.AddChild(column);

        // Title with an offset colored "shadow" drawn first. Labels size to their text and are
        // centered by anchor; offsets are assigned after Anchor because Anchor resets X/Y.
        Panel titleBlock = MenuParts.Fixed(new Panel { Width = 1400f, Height = 150f });
        _titleShadow = MenuParts.Text(_theme, a11y, "TURBO ORBIT", title: true, color: Cyan);
        _titleShadow.Anchor(Anchor.Center);
        _titleShadow.X = 6f;
        _titleShadow.Y = 8f;
        titleBlock.AddChild(_titleShadow);
        _title = MenuParts.Text(_theme, a11y, "TURBO ORBIT", title: true, color: Yellow);
        _title.Anchor(Anchor.Center);
        titleBlock.AddChild(_title);
        column.AddChild(titleBlock);

        Label tagline = MenuParts.Text(_theme, a11y, "3 LAPS  ·  0 BRAKES", color: Cyan,
            alignment: HorizontalAlignment.Center);
        tagline.Dock(Dock.FillHorizontally);
        column.AddChild(tagline);
        column.AddChild(new Panel { Height = 24f, Width = 10f });

        Button race = Centered(column, MenuParts.Button(_theme, a11y, "RACE!", context.Play, 520f, 92f));
        Button garage = Centered(column, MenuParts.Button(_theme, a11y, "OPTIONS", context.OpenOptions, 520f, 72f));
        Button quit = Centered(column, MenuParts.Button(_theme, a11y, "QUIT", context.Quit, 520f, 72f));

        Label hint = MenuParts.Text(_theme, a11y, "ENTER / A  SELECT     ESC / B  BACK",
            font: new GumFontStyle(20, family: "Bungee"), color: White,
            alignment: HorizontalAlignment.Center);
        hint.Anchor(Anchor.Bottom);
        hint.Y = -40f; // offsets are set after Anchor: Anchor resets X/Y.
        root.AddChild(hint);

        return new MenuScreen(
            new GumUiScreen(root, "Arcade main menu") { InitialFocus = race },
            race, new FrameworkElement[] { race, garage, quit });
    }

    public override MenuScreen CreateOptions(MenuContext context)
    {
        GumUiAccessibilitySettings a11y = context.Host.Accessibility;
        Panel root = MenuParts.FullScreenRoot();
        AddSpeedStripes(root);
        _title = _titleShadow = null;

        Panel card = MenuParts.Fixed(new Panel { Width = 1040f, Height = 600f });
        card.Anchor(Anchor.Center);
        root.AddChild(card);
        RectangleRuntime cardBack = MenuParts.Rect(new Color(40, 16, 72), 1040f, 600f);
        card.AddChild(cardBack);
        RectangleRuntime stripe = MenuParts.Rect(Yellow, 1040f, 10f);
        card.AddChild(stripe);

        StackPanel column = MenuParts.Fixed(new StackPanel { X = 64f, Y = 48f, Width = 912f, Spacing = 26f }, height: false);
        card.AddChild(column);
        column.AddChild(MenuParts.Text(_theme, a11y, "OPTIONS",
            font: new GumFontStyle(64, family: "Bungee"), color: Yellow));

        (StackPanel musicRow, Slider music) = MenuParts.VolumeRow(_theme, a11y, "MUSIC",
            context.Settings.MusicVolume, v => context.Settings.MusicVolume = v, 220f, 480f);
        column.AddChild(musicRow);
        (StackPanel sfxRow, Slider sfx) = MenuParts.VolumeRow(_theme, a11y, "ENGINE FX",
            context.Settings.EffectsVolume, v => context.Settings.EffectsVolume = v, 220f, 480f);
        column.AddChild(sfxRow);
        CheckBox motion = MenuParts.Toggle(_theme, a11y, "REDUCE MOTION",
            context.Settings.ReducedMotion, v => context.Settings.ReducedMotion = v, 520f);
        column.AddChild(motion);
        Button back = MenuParts.Button(_theme, a11y, "BACK", context.Back, 320f, 72f);
        column.AddChild(back);

        return new MenuScreen(
            new GumUiScreen(root, "Arcade options") { InitialFocus = music },
            back, new FrameworkElement[] { music, sfx, motion, back });
    }

    public override void Update(float totalSeconds, bool reducedMotion)
    {
        if (_title is null || _titleShadow is null) return;
        // Pulse the shadow offset only; text stays readable and still when motion is reduced.
        float pulse = reducedMotion ? 0f : MathF.Sin(totalSeconds * 3.2f) * 3f;
        _titleShadow.X = 6f + pulse;
        _titleShadow.Y = 8f + pulse;
    }

    private static Button Centered(StackPanel column, Button button)
    {
        button.Anchor(Anchor.Top);
        column.AddChild(button);
        return button;
    }

    private static void AddSpeedStripes(Panel root)
    {
        // Created once per screen; large rotated bars give the arcade energy without textures.
        (Color color, float x, float y, float w)[] stripes =
        {
            (new Color(196, 18, 110, 70), -300f, 120f, 1400f),
            (new Color(0, 214, 230, 45), 900f, 760f, 1500f),
            (new Color(255, 214, 10, 35), -200f, 900f, 900f)
        };
        foreach ((Color color, float x, float y, float w) in stripes)
        {
            RectangleRuntime bar = MenuParts.Rect(color, w, 64f);
            bar.X = x;
            bar.Y = y;
            bar.Rotation = 14f;
            root.AddChild(bar);
        }
    }
}
