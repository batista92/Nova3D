using Microsoft.Xna.Framework;

namespace Nova3D.UI.Gum;

public enum GumUiScalingMode
{
    /// <summary>Canvas grows with the window; UI keeps its pixel size and does not scale.</summary>
    Expand,
    /// <summary>Zoom follows window height; canvas width follows the window aspect ratio.</summary>
    ZoomHeight,
    /// <summary>Zoom follows window width; canvas height follows the window aspect ratio.</summary>
    ZoomWidth,
    /// <summary>
    /// Uniform zoom that keeps the whole <see cref="GumUiHostOptions.ReferenceResolution"/>
    /// visible at every window size and aspect ratio. Recommended for menus and HUDs.
    /// </summary>
    Fit
}

public enum GumUiInputMode
{
    Overlay,
    Exclusive
}

public sealed class GumUiHostOptions
{
    /// <summary>Reference resolution used by <see cref="GumUiScalingMode.Fit"/> when none is set.</summary>
    public static readonly Point DefaultReferenceResolution = new(1920, 1080);

    public GumUiScalingMode ScalingMode { get; init; } = GumUiScalingMode.Expand;

    /// <summary>
    /// Design resolution, in canvas units, that the UI is authored for. Required behavior for
    /// <see cref="GumUiScalingMode.Fit"/> (defaults to 1920x1080). For ZoomHeight/ZoomWidth, set it
    /// to make the scale independent of the window size at startup; when it is null those modes keep
    /// Gum's legacy behavior of using the first window size as the reference.
    /// Ignored by <see cref="GumUiScalingMode.Expand"/>.
    /// </summary>
    public Point? ReferenceResolution { get; init; }

    public float DefaultZoom { get; init; } = 1f;
    public GumUiInputMode InputMode { get; init; } = GumUiInputMode.Overlay;
    public bool EnableKeyboard { get; init; } = true;
    public bool EnableGamePads { get; init; } = true;

    /// <summary>
    /// Registers KernSmith as Gum's in-memory font generator so <see cref="GumFontStyle"/> sizes,
    /// families and weights render. Without a generator Gum silently falls back to its default
    /// 18px font. Disable only when the game ships pre-generated Gum .fnt files.
    /// </summary>
    public bool EnableRuntimeFonts { get; init; } = true;

    /// <summary>
    /// Rasterizes text at the effective screen size when the canvas is zoomed, so scaled UI text
    /// stays sharp instead of being magnified. Ignored when <see cref="EnableRuntimeFonts"/> is
    /// false, because Gum can only regenerate fonts in memory. Disable for deliberate pixel-art text.
    /// </summary>
    public bool CrispScaledText { get; init; } = true;

    public GumUiAccessibilitySettings Accessibility { get; init; } = new();

    internal Point? EffectiveReferenceResolution => ScalingMode switch
    {
        GumUiScalingMode.Fit => ReferenceResolution ?? DefaultReferenceResolution,
        GumUiScalingMode.ZoomHeight or GumUiScalingMode.ZoomWidth => ReferenceResolution,
        _ => null
    };

    internal void Validate()
    {
        if (!Enum.IsDefined(ScalingMode))
            throw new ArgumentOutOfRangeException(nameof(ScalingMode));
        if (!float.IsFinite(DefaultZoom) || DefaultZoom <= 0f)
            throw new ArgumentOutOfRangeException(nameof(DefaultZoom));
        if (ReferenceResolution is { } reference && (reference.X <= 0 || reference.Y <= 0))
            throw new ArgumentOutOfRangeException(nameof(ReferenceResolution),
                "Reference resolution width and height must be positive.");
        ArgumentNullException.ThrowIfNull(Accessibility);
        Accessibility.Validate();
    }
}
