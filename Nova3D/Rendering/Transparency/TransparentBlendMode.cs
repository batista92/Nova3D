using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Transparency;

/// <summary>
/// Blend modes of the transparent/effects pass. Both expect premultiplied
/// shader output: <c>float4(rgb * alpha, alpha)</c>.
/// </summary>
public enum TransparentBlendMode
{
    /// <summary>
    /// <c>destination + source.rgb</c> (One, One). Order independent: never needs
    /// sorting. Fire, muzzle flashes, sparks, tracers, lightning.
    /// </summary>
    Additive,

    /// <summary>
    /// <c>source.rgb + destination * (1 - source.a)</c> (One, InverseSourceAlpha).
    /// Order dependent: draw back to front. Smoke, dust, debris.
    /// </summary>
    PremultipliedAlpha
}

/// <summary>Creates the blend states shared by the transparent pass, particles and overlays.</summary>
internal static class TransparentBlendStates
{
    /// <summary>
    /// One/One on color; destination alpha is kept. MonoGame's
    /// <see cref="BlendState.Additive"/> multiplies by source alpha, which would
    /// apply alpha twice to premultiplied output.
    /// </summary>
    public static BlendState CreateAdditive() => new()
    {
        Name = "Nova3D.TransparentAdditive",
        ColorSourceBlend = Blend.One,
        ColorDestinationBlend = Blend.One,
        ColorBlendFunction = BlendFunction.Add,
        AlphaSourceBlend = Blend.Zero,
        AlphaDestinationBlend = Blend.One,
        AlphaBlendFunction = BlendFunction.Add
    };

    public static BlendState Select(TransparentBlendMode mode, BlendState additive) => mode switch
    {
        TransparentBlendMode.Additive => additive,
        TransparentBlendMode.PremultipliedAlpha => BlendState.AlphaBlend,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown transparent blend mode.")
    };
}
