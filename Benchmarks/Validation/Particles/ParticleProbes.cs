using Microsoft.Xna.Framework;

namespace Nova3D.Benchmarks.Validation.Particles;

internal readonly record struct OverlayProbeResult(bool Passed, string Message);

/// <summary>Pixel comparisons used by the particles-effects capture assertions.</summary>
internal static class ParticleProbes
{
    /// <summary>Pixels whose largest RGB channel difference exceeds <paramref name="threshold"/>.</summary>
    public static int CountChanged(Color[] a, Color[] b, int threshold)
    {
        if (a.Length != b.Length) throw new ArgumentException("Images differ in size.");
        var changed = 0;
        for (var index = 0; index < a.Length; index++)
        {
            var difference = Math.Max(Math.Abs(a[index].R - b[index].R),
                Math.Max(Math.Abs(a[index].G - b[index].G), Math.Abs(a[index].B - b[index].B)));
            if (difference > threshold) changed++;
        }
        return changed;
    }

    /// <summary>
    /// Checks that <paramref name="withOverlay"/> equals the premultiplied blend of
    /// the overlay color at alpha <paramref name="alpha"/> over <paramref name="withoutOverlay"/>:
    /// <c>color * alpha + destination * (1 - alpha)</c>, within 3/255 on 99.5% of pixels.
    /// A missing cap (alpha 0.6) misses by tens of levels.
    /// </summary>
    public static OverlayProbeResult EvaluateOverlay(Color[] withOverlay, Color[] withoutOverlay, Color color, float alpha)
    {
        var within = 0;
        double meanError = 0;
        for (var index = 0; index < withOverlay.Length; index++)
        {
            var destination = withoutOverlay[index];
            var actual = withOverlay[index];
            var error = Math.Max(Channel(actual.R, color.R, destination.R, alpha),
                Math.Max(Channel(actual.G, color.G, destination.G, alpha), Channel(actual.B, color.B, destination.B, alpha)));
            meanError += error;
            if (error <= 3f) within++;
        }
        var fraction = within / (double)withOverlay.Length;
        meanError /= withOverlay.Length;
        return new OverlayProbeResult(fraction >= 0.995,
            $"{fraction:P2} of pixels within 3/255 of the capped blend, mean error {meanError:F2}");

        static float Channel(byte actual, byte overlay, byte destination, float alpha) =>
            MathF.Abs(actual - (overlay * alpha + destination * (1f - alpha)));
    }
}
