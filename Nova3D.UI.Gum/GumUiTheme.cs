using Gum.Forms.Controls;
using Gum.Forms.DefaultVisuals.V3;
using Microsoft.Xna.Framework;

namespace Nova3D.UI.Gum;

/// <summary>
/// Reusable V3 visual tokens applied to ordinary Gum Forms controls. The defaults are a neutral
/// technical starter; a game must choose its own palette and fonts (see GAME_DESIGN.md).
/// </summary>
public sealed class GumUiTheme
{
    public static GumUiTheme Default { get; } = new();

    /// <summary>Background of buttons, check boxes and slider tracks.</summary>
    public Color SurfaceColor { get; init; } = new(35, 43, 55);
    /// <summary>Text and check-mark color on <see cref="SurfaceColor"/>.</summary>
    public Color ForegroundColor { get; init; } = new(236, 241, 247);
    /// <summary>Focus indicator and slider thumb color.</summary>
    public Color AccentColor { get; init; } = new(72, 168, 255);
    /// <summary>
    /// Label text color. Null uses <see cref="ForegroundColor"/>; set it when labels sit on a
    /// different background than controls, such as dark text on a light panel.
    /// </summary>
    public Color? LabelColor { get; init; }
    public GumFontStyle BodyFont { get; init; } = new(18);
    public GumFontStyle TitleFont { get; init; } = new(26, isBold: true);
    /// <summary>Button and check-box text. Null uses <see cref="BodyFont"/>.</summary>
    public GumFontStyle? ButtonFont { get; init; }

    public void Apply(Button button, GumUiAccessibilitySettings? accessibility = null)
    {
        ArgumentNullException.ThrowIfNull(button);
        if (button.Visual is not ButtonVisual visual)
            throw UnsupportedVisual(button, nameof(ButtonVisual));
        visual.BackgroundColor = SurfaceColor;
        visual.ForegroundColor = ForegroundColor;
        visual.FocusedIndicatorColor = AccentColor;
        (ButtonFont ?? BodyFont).Apply(visual.TextInstance, accessibility?.TextScale ?? 1f);
        accessibility?.ApplyHitTarget(button);
    }

    public void Apply(Label label, bool title = false, GumUiAccessibilitySettings? accessibility = null)
    {
        ArgumentNullException.ThrowIfNull(label);
        if (label.Visual is not LabelVisual visual)
            throw UnsupportedVisual(label, nameof(LabelVisual));
        visual.Color = LabelColor ?? ForegroundColor;
        (title ? TitleFont : BodyFont).Apply(visual, accessibility?.TextScale ?? 1f);
    }

    public void Apply(Slider slider, GumUiAccessibilitySettings? accessibility = null)
    {
        ArgumentNullException.ThrowIfNull(slider);
        if (slider.Visual is not SliderVisual visual)
            throw UnsupportedVisual(slider, nameof(SliderVisual));
        visual.TrackBackgroundColor = SurfaceColor;
        visual.FocusedIndicatorColor = AccentColor;
        if (visual.ThumbInstance is ButtonVisual thumb)
        {
            thumb.BackgroundColor = AccentColor;
            thumb.FocusedIndicatorColor = AccentColor;
        }
        accessibility?.ApplyHitTarget(slider);
    }

    public void Apply(CheckBox checkBox, GumUiAccessibilitySettings? accessibility = null)
    {
        ArgumentNullException.ThrowIfNull(checkBox);
        if (checkBox.Visual is not CheckBoxVisual visual)
            throw UnsupportedVisual(checkBox, nameof(CheckBoxVisual));
        visual.BackgroundColor = SurfaceColor;
        visual.ForegroundColor = LabelColor ?? ForegroundColor;
        visual.CheckColor = AccentColor;
        visual.FocusedIndicatorColor = AccentColor;
        (ButtonFont ?? BodyFont).Apply(visual.TextInstance, accessibility?.TextScale ?? 1f);
        accessibility?.ApplyHitTarget(checkBox);
    }

    public void ValidateAccessibility(GumUiAccessibilitySettings accessibility)
    {
        ArgumentNullException.ThrowIfNull(accessibility);
        accessibility.Validate();
        if (!accessibility.HasSufficientContrast(ForegroundColor, SurfaceColor))
            throw new InvalidOperationException(
                $"Theme foreground/surface contrast is {GumUiAccessibilitySettings.GetContrastRatio(ForegroundColor, SurfaceColor):F2}:1; " +
                $"required is {accessibility.MinimumContrastRatio:F2}:1.");
    }

    /// <summary>
    /// Validates label text against the background it is drawn on (for example a panel color),
    /// which the theme cannot know by itself.
    /// </summary>
    public void ValidateLabelContrast(Color background, GumUiAccessibilitySettings accessibility)
    {
        ArgumentNullException.ThrowIfNull(accessibility);
        Color label = LabelColor ?? ForegroundColor;
        if (!accessibility.HasSufficientContrast(label, background))
            throw new InvalidOperationException(
                $"Theme label/background contrast is {GumUiAccessibilitySettings.GetContrastRatio(label, background):F2}:1; " +
                $"required is {accessibility.MinimumContrastRatio:F2}:1.");
    }

    private static InvalidOperationException UnsupportedVisual(FrameworkElement control, string expected) =>
        new($"{control.GetType().Name} does not use the expected Gum V3 {expected}. " +
            "Apply a custom theme directly to custom visuals.");
}
