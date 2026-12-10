using Gum.DataTypes;
using Gum.Forms.Controls;
using Gum.GueDeriving;
using Gum.Wireframe;
using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;
using RenderingLibrary.Graphics;

namespace GumMenusSample;

/// <summary>Game-owned settings edited by every menu style. A real game persists them.</summary>
internal sealed class MenuSettings
{
    public int MusicVolume { get; set; } = 70;
    public int EffectsVolume { get; set; } = 85;
    public bool ReducedMotion { get; set; }
}

/// <summary>What a style needs from the game; the style never owns flow or settings.</summary>
internal sealed record MenuContext(
    GumUiHost Host,
    MenuSettings Settings,
    Action OpenOptions,
    Action Back,
    Action Play,
    Action Quit);

/// <summary>A built screen plus the controls the smoke check inspects.</summary>
internal sealed record MenuScreen(
    GumUiScreen Screen,
    FrameworkElement Primary,
    IReadOnlyList<FrameworkElement> Interactive);

/// <summary>
/// One visual identity. Each style owns its composition, palette and fonts; the sample shows that
/// the same Gum controls and settings can look like three unrelated games.
/// </summary>
internal abstract class MenuStyle
{
    public abstract string Name { get; }
    public abstract Color Backdrop { get; }
    public abstract MenuScreen CreateMainMenu(MenuContext context);
    public abstract MenuScreen CreateOptions(MenuContext context);

    /// <summary>Presentation-only animation. Must stop non-essential motion when reduced.</summary>
    public virtual void Update(float totalSeconds, bool reducedMotion) { }
}

/// <summary>Small composition helpers over direct Gum controls and runtimes; not wrappers.</summary>
internal static class MenuParts
{
    public static Panel FullScreenRoot()
    {
        var root = new Panel();
        root.Dock(Dock.Fill);
        return root;
    }

    public static RectangleRuntime Rect(Color color, float width, float height)
    {
        // RectangleRuntime defaults to an unfilled 1px white outline.
        var rect = new RectangleRuntime
        {
            IsFilled = true, FillColor = color, StrokeWidth = 0f, StrokeColor = color,
            Width = width, Height = height
        };
        return rect;
    }

    /// <summary>
    /// Gum Panel, StackPanel and Label default to RelativeToChildren, where Width/Height are
    /// padding around the content. Call this when the numbers are meant as the actual size.
    /// </summary>
    public static T Fixed<T>(T element, bool width = true, bool height = true) where T : FrameworkElement
    {
        if (width) element.WidthUnits = DimensionUnitType.Absolute;
        if (height) element.HeightUnits = DimensionUnitType.Absolute;
        return element;
    }

    public static Label Text(
        GumUiTheme theme, GumUiAccessibilitySettings accessibility, string text,
        bool title = false, GumFontStyle? font = null, Color? color = null,
        HorizontalAlignment alignment = HorizontalAlignment.Left)
    {
        var label = new Label { Text = text };
        theme.Apply(label, title, accessibility);
        var visual = (TextRuntime)label.Visual;
        font?.Apply(visual, accessibility.TextScale);
        if (color is { } c) visual.Color = c;
        visual.HorizontalAlignment = alignment;
        return label;
    }

    public static Button Button(
        GumUiTheme theme, GumUiAccessibilitySettings accessibility, string text, Action action,
        float width, float height)
    {
        // Gum V3 buttons size Height relative to their text by default (Height = padding).
        // Menus with a fixed rhythm set absolute units explicitly.
        var button = new Button
        {
            Text = text,
            WidthUnits = DimensionUnitType.Absolute, Width = width,
            HeightUnits = DimensionUnitType.Absolute, Height = height
        };
        theme.Apply(button, accessibility);
        button.Click += (_, _) => action();
        return button;
    }

    /// <summary>
    /// A continuous 0–100 setting: name, slider and a live numeric readout. Keyboard/gamepad
    /// left/right move in 5% steps; the mouse can drag directly.
    /// </summary>
    public static (StackPanel Row, Slider Slider) VolumeRow(
        GumUiTheme theme, GumUiAccessibilitySettings accessibility, string name,
        int initial, Action<int> changed, float labelWidth, float sliderWidth, string format = "{0}%")
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24f };
        if (!string.IsNullOrEmpty(name))
        {
            Label nameLabel = Fixed(Text(theme, accessibility, name), height: false);
            nameLabel.Width = labelWidth;
            row.AddChild(nameLabel);
        }

        var slider = new Slider
        {
            Minimum = 0, Maximum = 100, Value = initial, Width = sliderWidth,
            TicksFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 20
        };
        theme.Apply(slider, accessibility);
        row.AddChild(slider);

        Label value = Fixed(Text(theme, accessibility, string.Format(format, initial)), height: false);
        value.Width = 110f; // fixed so the row does not shift as digits change
        row.AddChild(value);

        // Updates only on change; no per-frame string formatting.
        slider.ValueChanged += (_, _) =>
        {
            int rounded = (int)Math.Round(slider.Value);
            value.Text = string.Format(format, rounded);
            changed(rounded);
        };
        return (row, slider);
    }

    public static CheckBox Toggle(
        GumUiTheme theme, GumUiAccessibilitySettings accessibility, string text, bool initial,
        Action<bool> changed, float width)
    {
        var toggle = new CheckBox
        {
            Text = text, IsChecked = initial,
            WidthUnits = DimensionUnitType.Absolute, Width = width,
            HeightUnits = DimensionUnitType.Absolute, Height = 48f
        };
        theme.Apply(toggle, accessibility);
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }
}
