using System.Globalization;
using Microsoft.Xna.Framework;

namespace Nova3D.Benchmarks.Validation.Pbr;

/// <summary>Screen pixels of one floor point inside a cast shadow and one on lit floor.</summary>
internal readonly record struct ShadowProbePoints(Vector2 Shadowed, Vector2 Lit);

internal readonly record struct ShadowProbeResult(
    bool Passed, float ShadowedLuma, float LitLuma, float Ratio, string Message);

/// <summary>
/// Asserts that a captured frame really contains a cast shadow: the mean luma of
/// a window on shadowed floor must be clearly below the mean luma of a window on
/// nearby lit floor. A shadow-depth convention mismatch between writer and
/// receiver shaders leaves both windows equally lit and fails this check.
/// </summary>
internal static class ShadowPresenceProbe
{
    public const int WindowRadius = 4;
    // Measured on DesktopGL/GTX 1660 SUPER: 0.765 (difference 24.9) with matching
    // depth conventions, 0.987 (difference 1.4) with the old DesktopGL writer-only remap.
    // IBL ambient keeps shadowed floor well above black.
    public const float MaximumShadowedToLitRatio = 0.88f;
    public const float MinimumLumaDifference = 12f;

    public static ShadowProbeResult Evaluate(Color[] pixels, int width, int height, ShadowProbePoints points)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if (pixels.Length != width * height)
            throw new ArgumentException("Pixel count does not match the image size.", nameof(pixels));

        float shadowed = MeanLuma(pixels, width, height, points.Shadowed);
        float lit = MeanLuma(pixels, width, height, points.Lit);
        float ratio = lit > 0f ? shadowed / lit : 1f;
        bool passed = ratio <= MaximumShadowedToLitRatio && lit - shadowed >= MinimumLumaDifference;
        string message = string.Format(CultureInfo.InvariantCulture,
            "SHADOW PROBE {0} | shadowed luma {1:F1} at ({2:F0},{3:F0}) | lit luma {4:F1} at ({5:F0},{6:F0}) | " +
            "ratio {7:F3} (max {8:F2}) | difference {9:F1} (min {10:F0})",
            passed ? "PASS" : "FAIL", shadowed, points.Shadowed.X, points.Shadowed.Y,
            lit, points.Lit.X, points.Lit.Y, ratio, MaximumShadowedToLitRatio,
            lit - shadowed, MinimumLumaDifference);
        return new ShadowProbeResult(passed, shadowed, lit, ratio, message);
    }

    private static float MeanLuma(Color[] pixels, int width, int height, Vector2 center)
    {
        int centerX = (int)MathF.Round(center.X);
        int centerY = (int)MathF.Round(center.Y);
        if (centerX - WindowRadius < 0 || centerX + WindowRadius >= width ||
            centerY - WindowRadius < 0 || centerY + WindowRadius >= height)
            throw new InvalidOperationException(
                $"Shadow probe window at ({centerX},{centerY}) is outside the {width}x{height} capture.");

        float sum = 0f;
        int count = 0;
        for (int y = centerY - WindowRadius; y <= centerY + WindowRadius; y++)
        for (int x = centerX - WindowRadius; x <= centerX + WindowRadius; x++)
        {
            Color color = pixels[y * width + x];
            sum += 0.2126f * color.R + 0.7152f * color.G + 0.0722f * color.B;
            count++;
        }
        return sum / count;
    }
}
