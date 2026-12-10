#if (ui)
using Gum.DataTypes;
using Gum.Forms.Controls;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;

namespace Nova3DGame.Game;

/// <summary>
/// Lifecycle starter only: one screen, one focusable action, correct sizing and anchoring.
/// It deliberately has no visual identity. Replace it with the menus described in
/// GAME_DESIGN.md (palette, fonts, composition) before calling the UI finished; see
/// Docs/Recipes/game-presentation.md and the GumMenus sample for three contrasting styles.
/// </summary>
internal sealed class UiOverlay : IDisposable
{
    private readonly GumUiScreenStack _screens;

    public UiOverlay(GumUiHost host, Action exit)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(exit);

        // Neutral starter tokens. A finished game defines its own palette and registered fonts.
        var theme = new GumUiTheme();
        theme.ValidateAccessibility(host.Accessibility);

        var root = new Panel();
        root.Dock(Dock.Fill);

        // Coordinates are 1920x1080 canvas units (GumUiScalingMode.Fit), not window pixels.
        // Gum Panel/StackPanel/Label sizes are relative to their children by default, and a
        // Button's Height is padding around its text: set Absolute units for fixed sizes.
        var starter = new StackPanel { Spacing = 12f };
        starter.Anchor(Anchor.TopLeft);
        starter.X = 32f; // set offsets after Anchor/Dock: they reset X/Y
        starter.Y = 32f;
        root.AddChild(starter);

        var note = new Label { Text = "UI starter: replace using GAME_DESIGN.md" };
        theme.Apply(note, accessibility: host.Accessibility);
        starter.AddChild(note);

        var exitButton = new Button
        {
            Text = "Exit",
            WidthUnits = DimensionUnitType.Absolute, Width = 200f,
            HeightUnits = DimensionUnitType.Absolute, Height = 56f
        };
        theme.Apply(exitButton, host.Accessibility);
        exitButton.Click += (_, _) => exit();
        starter.AddChild(exitButton);

        _screens = new GumUiScreenStack(host);
        _screens.Push(new GumUiScreen(root, "Starter overlay")
        {
            InitialFocus = exitButton,
            InputMode = GumUiInputMode.Overlay
        });
    }

    public void Update(GameTime gameTime) => _screens.Update(gameTime);
    public void Dispose() => _screens.Dispose();
}
#endif
