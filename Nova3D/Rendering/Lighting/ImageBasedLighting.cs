using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Lighting;

/// <summary>Split-sum IBL textures consumed by PBR materials.</summary>
/// <remarks>
/// <para>Constructed from existing textures, it borrows them (their creator keeps
/// ownership and <see cref="Dispose"/> does nothing). Created by
/// <see cref="CreateGradient"/> or <see cref="CreateUniform"/>, it owns the
/// textures it baked and <see cref="Dispose"/> releases them.</para>
/// <para><see cref="Intensity"/> and <see cref="Tint"/> scale the ambient
/// (diffuse and specular IBL) term at draw time through the <c>EnvironmentScaleDelta</c>
/// shader parameter (<see cref="Scale"/> - 1, so unbound means 1): no texture is rebuilt or uploaded and changing them
/// allocates nothing, so they can follow storm or lightning state every frame.</para>
/// </remarks>
public sealed class ImageBasedLighting : IDisposable
{
    private float _intensity = 1f;
    private Vector3 _tint = Vector3.One;
    private bool _disposed;

    public ImageBasedLighting(TextureCube environmentMap, TextureCube irradianceMap,
        TextureCube prefilteredMap, Texture2D brdfLut, int prefilteredMipCount)
        : this(environmentMap, irradianceMap, prefilteredMap, brdfLut, prefilteredMipCount, ownsTextures: false)
    {
    }

    private ImageBasedLighting(TextureCube environmentMap, TextureCube irradianceMap,
        TextureCube prefilteredMap, Texture2D brdfLut, int prefilteredMipCount, bool ownsTextures)
    {
        EnvironmentMap = environmentMap ?? throw new ArgumentNullException(nameof(environmentMap));
        IrradianceMap = irradianceMap ?? throw new ArgumentNullException(nameof(irradianceMap));
        PrefilteredMap = prefilteredMap ?? throw new ArgumentNullException(nameof(prefilteredMap));
        BrdfLut = brdfLut ?? throw new ArgumentNullException(nameof(brdfLut));
        if (prefilteredMipCount <= 0) throw new ArgumentOutOfRangeException(nameof(prefilteredMipCount));
        PrefilteredMipCount = prefilteredMipCount;
        OwnsTextures = ownsTextures;
    }

    public TextureCube EnvironmentMap { get; }
    public TextureCube IrradianceMap { get; }
    public TextureCube PrefilteredMap { get; }
    public Texture2D BrdfLut { get; }
    public int PrefilteredMipCount { get; }

    /// <summary>True when this object created its textures and disposes them.</summary>
    public bool OwnsTextures { get; }

    /// <summary>Scalar multiplier of the ambient term; finite and &gt;= 0. Default 1.</summary>
    public float Intensity
    {
        get => _intensity;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Intensity must be finite and >= 0.");
            _intensity = value;
        }
    }

    /// <summary>Per-channel linear multiplier of the ambient term; finite and &gt;= 0. Default (1, 1, 1).</summary>
    public Vector3 Tint
    {
        get => _tint;
        set
        {
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) ||
                value.X < 0f || value.Y < 0f || value.Z < 0f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Tint channels must be finite and >= 0.");
            _tint = value;
        }
    }

    /// <summary><see cref="Tint"/> times <see cref="Intensity"/>: the ambient multiplier (sent as <c>EnvironmentScaleDelta</c> = Scale - 1).</summary>
    public Vector3 Scale => _tint * _intensity;

    /// <summary>
    /// Bakes a sky-gradient environment: every texture PBR needs (environment,
    /// irradiance, GGX-prefiltered cubes and the BRDF LUT), on the graphics thread.
    /// Colours are linear HDR radiance (finite, &gt;= 0). For a direction with
    /// vertical component <c>y</c>, the sky is <c>lerp(horizon, zenith, sqrt(y))</c>
    /// above the horizon and <c>lerp(horizon, ground, sqrt(-y))</c> below it.
    /// </summary>
    /// <param name="environmentSize">Side of the environment and prefiltered cubes (4-256, power of two).</param>
    /// <returns>An IBL that owns its textures; dispose it.</returns>
    public static ImageBasedLighting CreateGradient(GraphicsDevice device, Vector3 zenith, Vector3 horizon,
        Vector3 ground, int environmentSize = 32)
    {
        ArgumentNullException.ThrowIfNull(device);
        var sky = new SkyGradient(zenith, horizon, ground);
        if (environmentSize is < 4 or > 256 || (environmentSize & (environmentSize - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(environmentSize), environmentSize, "Use a power of two from 4 to 256.");

        TextureCube? environment = null, irradiance = null, prefiltered = null;
        Texture2D? brdf = null;
        try
        {
            environment = new TextureCube(device, environmentSize, false, SurfaceFormat.Vector4);
            foreach (var face in IblBaker.Faces)
                environment.SetData(face, IblBaker.BakeEnvironmentFace(sky, environmentSize, face));

            irradiance = new TextureCube(device, IblBaker.IrradianceSize, false, SurfaceFormat.Vector4);
            foreach (var face in IblBaker.Faces)
                irradiance.SetData(face, IblBaker.BakeIrradianceFace(sky, IblBaker.IrradianceSize, face));

            prefiltered = new TextureCube(device, environmentSize, true, SurfaceFormat.Vector4);
            var mipCount = prefiltered.LevelCount;
            for (var level = 0; level < mipCount; level++)
            {
                var size = Math.Max(1, environmentSize >> level);
                var roughness = mipCount == 1 ? 0f : level / (float)(mipCount - 1);
                foreach (var face in IblBaker.Faces)
                {
                    var pixels = IblBaker.BakePrefilteredFace(sky, size, face, roughness);
                    prefiltered.SetData(face, level, null, pixels, 0, pixels.Length);
                }
            }

            brdf = new Texture2D(device, IblBaker.BrdfLutSize, IblBaker.BrdfLutSize, false, SurfaceFormat.Vector2);
            brdf.SetData(IblBaker.BakeBrdfLut(IblBaker.BrdfLutSize));
            return new ImageBasedLighting(environment, irradiance, prefiltered, brdf, mipCount, ownsTextures: true);
        }
        catch
        {
            environment?.Dispose();
            irradiance?.Dispose();
            prefiltered?.Dispose();
            brdf?.Dispose();
            throw;
        }
    }

    /// <summary>A constant-colour environment (flat ambient fill); see <see cref="CreateGradient"/>.</summary>
    public static ImageBasedLighting CreateUniform(GraphicsDevice device, Vector3 color, int environmentSize = 8) =>
        CreateGradient(device, color, color, color, environmentSize);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!OwnsTextures) return;
        EnvironmentMap.Dispose();
        IrradianceMap.Dispose();
        PrefilteredMap.Dispose();
        BrdfLut.Dispose();
    }
}
