using Microsoft.Xna.Framework.Graphics;
using Nova3D.Rendering.Transparency;

namespace Nova3D.Rendering.Particles;

/// <summary>
/// Texture, blend mode and atlas layout shared by every particle drawn in one
/// <see cref="ParticleRenderer"/> batch (one draw call). Borrows its texture.
/// </summary>
public sealed class ParticleMaterial
{
    public ParticleMaterial(TransparentBlendMode blendMode, Texture2D? texture = null,
        int atlasColumns = 1, int atlasRows = 1, bool texturePremultiplied = false)
    {
        if (!Enum.IsDefined(blendMode)) throw new ArgumentOutOfRangeException(nameof(blendMode));
        if (atlasColumns is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(atlasColumns), "Use 1 to 16 columns.");
        if (atlasRows is < 1 or > 16) throw new ArgumentOutOfRangeException(nameof(atlasRows), "Use 1 to 16 rows.");
        BlendMode = blendMode;
        Texture = texture;
        AtlasColumns = atlasColumns;
        AtlasRows = atlasRows;
        TexturePremultiplied = texturePremultiplied;
    }

    /// <summary>Additive batches are drawn unsorted; premultiplied-alpha batches are sorted back to front.</summary>
    public TransparentBlendMode BlendMode { get; }

    /// <summary>Particle texture; null uses <see cref="ParticleRenderer.DefaultTexture"/> (a soft round sprite).</summary>
    public Texture2D? Texture { get; }

    /// <summary>Atlas grid; frame <c>f</c> is column <c>f % AtlasColumns</c>, row <c>f / AtlasColumns</c>.</summary>
    public int AtlasColumns { get; }
    public int AtlasRows { get; }

    /// <summary>
    /// True when the texture's color is already multiplied by its alpha (MonoGame
    /// Content pipeline default). False for straight-alpha images such as
    /// <c>Texture2D.FromStream</c> output.
    /// </summary>
    public bool TexturePremultiplied { get; }
}
