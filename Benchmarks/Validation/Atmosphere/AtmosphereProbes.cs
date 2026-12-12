using Microsoft.Xna.Framework;

namespace Nova3D.Benchmarks.Validation.Atmosphere;

/// <summary>Pixel statistics used by the atmosphere capture probes (0-255 channels).</summary>
internal static class AtmosphereProbes
{
    /// <summary>Mean RGB of the (2r+1)^2 window around <paramref name="point"/>.</summary>
    public static Vector3 Mean(Color[] pixels, int width, int height, Vector2 point, int radius = 1)
    {
        var sum = Vector3.Zero;
        var count = 0;
        var cx = (int)MathF.Round(point.X);
        var cy = (int)MathF.Round(point.Y);
        for (var y = cy - radius; y <= cy + radius; y++)
        for (var x = cx - radius; x <= cx + radius; x++)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) continue;
            var color = pixels[y * width + x];
            sum += new Vector3(color.R, color.G, color.B);
            count++;
        }
        return count == 0 ? Vector3.Zero : sum / count;
    }

    public static float MaxChannelDelta(Vector3 a, Vector3 b) =>
        MathF.Max(MathF.Abs(a.X - b.X), MathF.Max(MathF.Abs(a.Y - b.Y), MathF.Abs(a.Z - b.Z)));

    public static float Luma(Vector3 rgb) => 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;

    /// <summary>Pixels whose largest channel difference exceeds <paramref name="threshold"/>, and the largest difference.</summary>
    public static (int Changed, int Maximum, double Mean) Compare(Color[] a, Color[] b, int threshold)
    {
        var changed = 0;
        var maximum = 0;
        long total = 0;
        for (var index = 0; index < a.Length; index++)
        {
            var delta = Math.Max(Math.Abs(a[index].R - b[index].R),
                Math.Max(Math.Abs(a[index].G - b[index].G), Math.Abs(a[index].B - b[index].B)));
            total += delta;
            if (delta > maximum) maximum = delta;
            if (delta > threshold) changed++;
        }
        return (changed, maximum, total / (double)a.Length);
    }

    /// <summary>Largest |R-G| or |G-B| over the frame (0 for a fully grey image).</summary>
    public static int MaxChroma(Color[] pixels)
    {
        var maximum = 0;
        foreach (var color in pixels)
            maximum = Math.Max(maximum, Math.Max(Math.Abs(color.R - color.G), Math.Abs(color.G - color.B)));
        return maximum;
    }
}
