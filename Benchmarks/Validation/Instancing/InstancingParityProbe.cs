using System.Globalization;
using Microsoft.Xna.Framework;

namespace Nova3D.Benchmarks.Validation.Instancing;

internal readonly record struct InstancingParityResult(
    bool Passed, double MeanDifference, double ChangedFraction, int MaximumDifference, string Message);

/// <summary>
/// Compares the instanced frame with the same frame drawn by one
/// GltfModelRenderer per placement. Both paths use the same PBR pixel shader,
/// so only float rounding in the composed transforms may differ: a wrong node or
/// instance matrix, normal transform, material, cull mode or cascade shows up as
/// many changed pixels.
/// </summary>
internal static class InstancingParityProbe
{
    /// <summary>A pixel counts as changed above this per-channel difference (0-255).</summary>
    public const int ChangedThreshold = 24;
    public const double MaximumChangedFraction = 0.002;
    public const double MaximumMeanDifference = 0.25;

    public static InstancingParityResult Evaluate(Color[] instanced, Color[] reference)
    {
        ArgumentNullException.ThrowIfNull(instanced);
        ArgumentNullException.ThrowIfNull(reference);
        if (instanced.Length != reference.Length || instanced.Length == 0)
            throw new ArgumentException("Both images must have the same, non-zero pixel count.");

        long sum = 0;
        var changed = 0;
        var maximum = 0;
        for (var index = 0; index < instanced.Length; index++)
        {
            var a = instanced[index];
            var b = reference[index];
            var difference = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
            sum += difference;
            maximum = Math.Max(maximum, difference);
            if (difference > ChangedThreshold) changed++;
        }
        var mean = sum / (double)instanced.Length;
        var fraction = changed / (double)instanced.Length;
        var passed = fraction <= MaximumChangedFraction && mean <= MaximumMeanDifference;
        var message = string.Format(CultureInfo.InvariantCulture,
            "INSTANCING PARITY {0} | mean difference {1:F4} (max {2:F2}) | changed pixels {3} = {4:P3} (max {5:P1}, threshold {6}) | maximum {7}",
            passed ? "PASS" : "FAIL", mean, MaximumMeanDifference, changed, fraction, MaximumChangedFraction,
            ChangedThreshold, maximum);
        return new InstancingParityResult(passed, mean, fraction, maximum, message);
    }
}
