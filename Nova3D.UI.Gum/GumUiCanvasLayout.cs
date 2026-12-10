using Microsoft.Xna.Framework;

namespace Nova3D.UI.Gum;

/// <summary>
/// The Gum canvas size and camera zoom selected for one window size. Canvas units are the
/// coordinates used by game UI code; <see cref="Zoom"/> converts them to back-buffer pixels.
/// </summary>
public readonly record struct GumUiCanvasLayout(float CanvasWidth, float CanvasHeight, float Zoom)
{
    /// <summary>
    /// Computes the canvas for a window. Pure and allocation-free so the policy can be tested
    /// without a GraphicsDevice.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><see cref="GumUiScalingMode.Fit"/>: uniform zoom = min(window / reference) so the
    /// whole reference rectangle is always visible; the canvas grows on the extra axis.</item>
    /// <item><see cref="GumUiScalingMode.ZoomHeight"/>: zoom = window height / reference height;
    /// the canvas width follows the window aspect ratio and may be narrower than the reference.</item>
    /// <item><see cref="GumUiScalingMode.ZoomWidth"/>: zoom = window width / reference width.</item>
    /// <item><see cref="GumUiScalingMode.Expand"/>: no automatic scaling; the canvas grows with
    /// the window and <paramref name="defaultZoom"/> is the only multiplier.</item>
    /// </list>
    /// Every computed zoom is multiplied by <paramref name="defaultZoom"/>.
    /// </remarks>
    public static GumUiCanvasLayout Compute(
        GumUiScalingMode mode,
        int windowWidth,
        int windowHeight,
        Point referenceResolution,
        float defaultZoom = 1f)
    {
        if (windowWidth <= 0) throw new ArgumentOutOfRangeException(nameof(windowWidth));
        if (windowHeight <= 0) throw new ArgumentOutOfRangeException(nameof(windowHeight));
        if (referenceResolution.X <= 0 || referenceResolution.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(referenceResolution));
        if (!float.IsFinite(defaultZoom) || defaultZoom <= 0f)
            throw new ArgumentOutOfRangeException(nameof(defaultZoom));

        float widthRatio = windowWidth / (float)referenceResolution.X;
        float heightRatio = windowHeight / (float)referenceResolution.Y;
        float fitZoom = mode switch
        {
            GumUiScalingMode.Fit => MathF.Min(widthRatio, heightRatio),
            GumUiScalingMode.ZoomHeight => heightRatio,
            GumUiScalingMode.ZoomWidth => widthRatio,
            GumUiScalingMode.Expand => 1f,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        float zoom = fitZoom * defaultZoom;
        return new GumUiCanvasLayout(windowWidth / zoom, windowHeight / zoom, zoom);
    }
}
