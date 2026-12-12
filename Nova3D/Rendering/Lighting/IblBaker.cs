using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Lighting;

/// <summary>Zenith/horizon/ground sky used by <see cref="ImageBasedLighting.CreateGradient"/>.</summary>
internal readonly struct SkyGradient
{
    public SkyGradient(Vector3 zenith, Vector3 horizon, Vector3 ground)
    {
        Zenith = Validate(zenith, nameof(zenith));
        Horizon = Validate(horizon, nameof(horizon));
        Ground = Validate(ground, nameof(ground));
    }

    public Vector3 Zenith { get; }
    public Vector3 Horizon { get; }
    public Vector3 Ground { get; }

    /// <summary>Radiance for a unit direction.</summary>
    public Vector3 Sample(Vector3 direction)
    {
        var y = Math.Clamp(direction.Y, -1f, 1f);
        return y >= 0f
            ? Vector3.Lerp(Horizon, Zenith, MathF.Sqrt(y))
            : Vector3.Lerp(Horizon, Ground, MathF.Sqrt(-y));
    }

    private static Vector3 Validate(Vector3 color, string name)
    {
        if (!float.IsFinite(color.X) || !float.IsFinite(color.Y) || !float.IsFinite(color.Z) ||
            color.X < 0f || color.Y < 0f || color.Z < 0f)
            throw new ArgumentOutOfRangeException(name, color, "Sky colours must be finite linear radiance >= 0.");
        return color;
    }
}

/// <summary>
/// CPU split-sum baking for analytic environments (deterministic Hammersley
/// sampling): cosine-weighted irradiance, GGX-prefiltered radiance per mip and
/// the scale/bias BRDF LUT. Same conventions as <c>PBR.fx</c>: irradiance is
/// normalised by PI (the shader multiplies it by albedo) and the LUT is indexed
/// by (N.V, roughness).
/// </summary>
internal static class IblBaker
{
    public const int IrradianceSize = 8;
    public const int BrdfLutSize = 64;
    private const int IrradianceSamples = 256;
    private const int PrefilterSamples = 128;
    private const int BrdfSamples = 128;

    public static readonly CubeMapFace[] Faces =
    {
        CubeMapFace.PositiveX, CubeMapFace.NegativeX, CubeMapFace.PositiveY,
        CubeMapFace.NegativeY, CubeMapFace.PositiveZ, CubeMapFace.NegativeZ
    };

    public static Vector4[] BakeEnvironmentFace(SkyGradient sky, int size, CubeMapFace face) =>
        BakeFace(size, face, direction => sky.Sample(direction));

    public static Vector4[] BakeIrradianceFace(SkyGradient sky, int size, CubeMapFace face) =>
        BakeFace(size, face, normal => Irradiance(sky, normal));

    public static Vector4[] BakePrefilteredFace(SkyGradient sky, int size, CubeMapFace face, float roughness) =>
        BakeFace(size, face, direction => Prefilter(sky, direction, roughness));

    public static Vector3 Irradiance(SkyGradient sky, Vector3 normal)
    {
        BuildBasis(normal, out var tangent, out var bitangent);
        var sum = Vector3.Zero;
        for (uint i = 0; i < IrradianceSamples; i++)
        {
            var xi = Hammersley(i, IrradianceSamples);
            var phi = MathF.Tau * xi.X;
            var cosTheta = MathF.Sqrt(1f - xi.Y);
            var sinTheta = MathF.Sqrt(xi.Y);
            var sample = tangent * (MathF.Cos(phi) * sinTheta) + bitangent * (MathF.Sin(phi) * sinTheta) + normal * cosTheta;
            sum += sky.Sample(Vector3.Normalize(sample));
        }
        // Cosine-weighted samples: the mean is irradiance / PI, ready for albedo * I.
        return sum / IrradianceSamples;
    }

    public static Vector3 Prefilter(SkyGradient sky, Vector3 reflection, float roughness)
    {
        if (roughness < 0.01f) return sky.Sample(reflection);
        BuildBasis(reflection, out var tangent, out var bitangent);
        var result = Vector3.Zero;
        var totalWeight = 0f;
        for (uint i = 0; i < PrefilterSamples; i++)
        {
            var local = ImportanceSampleGgx(Hammersley(i, PrefilterSamples), roughness);
            var halfway = Vector3.Normalize(tangent * local.X + bitangent * local.Y + reflection * local.Z);
            var light = Vector3.Normalize(2f * Vector3.Dot(reflection, halfway) * halfway - reflection);
            var nDotL = Vector3.Dot(reflection, light);
            if (nDotL <= 0f) continue;
            result += sky.Sample(light) * nDotL;
            totalWeight += nDotL;
        }
        return result / MathF.Max(totalWeight, 0.0001f);
    }

    public static Vector2[] BakeBrdfLut(int size)
    {
        var pixels = new Vector2[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            pixels[y * size + x] = IntegrateBrdf((x + 0.5f) / size, (y + 0.5f) / size);
        return pixels;
    }

    public static Vector2 IntegrateBrdf(float nDotV, float roughness)
    {
        var view = new Vector3(MathF.Sqrt(MathF.Max(0f, 1f - nDotV * nDotV)), 0f, nDotV);
        var a = 0f;
        var b = 0f;
        for (uint i = 0; i < BrdfSamples; i++)
        {
            var halfway = ImportanceSampleGgx(Hammersley(i, BrdfSamples), roughness);
            var light = Vector3.Normalize(2f * Vector3.Dot(view, halfway) * halfway - view);
            var nDotL = MathF.Max(light.Z, 0f);
            var nDotH = MathF.Max(halfway.Z, 0f);
            var vDotH = MathF.Max(Vector3.Dot(view, halfway), 0f);
            if (nDotL <= 0f) continue;
            var k = roughness * roughness / 2f;
            var geometry = nDotV / (nDotV * (1f - k) + k) * (nDotL / (nDotL * (1f - k) + k));
            var visibility = geometry * vDotH / MathF.Max(nDotH * nDotV, 0.0001f);
            var fresnel = MathF.Pow(1f - vDotH, 5f);
            a += (1f - fresnel) * visibility;
            b += fresnel * visibility;
        }
        return new Vector2(a / BrdfSamples, b / BrdfSamples);
    }

    /// <summary>Unit direction through texel (u, v) in [-1, 1] of a cube face (MonoGame/D3D face orientation).</summary>
    public static Vector3 CubeDirection(CubeMapFace face, float u, float v) => Vector3.Normalize(face switch
    {
        CubeMapFace.PositiveX => new Vector3(1, -v, -u),
        CubeMapFace.NegativeX => new Vector3(-1, -v, u),
        CubeMapFace.PositiveY => new Vector3(u, 1, v),
        CubeMapFace.NegativeY => new Vector3(u, -1, -v),
        CubeMapFace.PositiveZ => new Vector3(u, -v, 1),
        _ => new Vector3(-u, -v, -1)
    });

    private static Vector4[] BakeFace(int size, CubeMapFace face, Func<Vector3, Vector3> sample)
    {
        var pixels = new Vector4[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var u = 2f * (x + 0.5f) / size - 1f;
            var v = 2f * (y + 0.5f) / size - 1f;
            pixels[y * size + x] = new Vector4(sample(CubeDirection(face, u, v)), 1f);
        }
        return pixels;
    }

    private static Vector3 ImportanceSampleGgx(Vector2 xi, float roughness)
    {
        var a = roughness * roughness;
        var phi = MathF.Tau * xi.X;
        var cosTheta = MathF.Sqrt((1f - xi.Y) / (1f + (a * a - 1f) * xi.Y));
        var sinTheta = MathF.Sqrt(MathF.Max(0f, 1f - cosTheta * cosTheta));
        return new Vector3(MathF.Cos(phi) * sinTheta, MathF.Sin(phi) * sinTheta, cosTheta);
    }

    private static Vector2 Hammersley(uint i, uint count) => new(i / (float)count, RadicalInverse(i));

    private static float RadicalInverse(uint bits)
    {
        bits = (bits << 16) | (bits >> 16);
        bits = ((bits & 0x55555555u) << 1) | ((bits & 0xAAAAAAAAu) >> 1);
        bits = ((bits & 0x33333333u) << 2) | ((bits & 0xCCCCCCCCu) >> 2);
        bits = ((bits & 0x0F0F0F0Fu) << 4) | ((bits & 0xF0F0F0F0u) >> 4);
        bits = ((bits & 0x00FF00FFu) << 8) | ((bits & 0xFF00FF00u) >> 8);
        return bits * 2.3283064365386963e-10f;
    }

    private static void BuildBasis(Vector3 normal, out Vector3 tangent, out Vector3 bitangent)
    {
        var up = MathF.Abs(normal.Y) < 0.999f ? Vector3.Up : Vector3.Right;
        tangent = Vector3.Normalize(Vector3.Cross(up, normal));
        bitangent = Vector3.Cross(normal, tangent);
    }
}
