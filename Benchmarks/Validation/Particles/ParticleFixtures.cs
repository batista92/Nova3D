using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Rendering.Particles;

namespace Nova3D.Benchmarks.Validation.Particles;

/// <summary>
/// Effect descriptions shared by the particles-effects capture and the particle
/// benchmark: the shapes Tracer Coast needs (explosion fire, smoke, sparks,
/// smoke trail, exhaust, rain). Validation data only; games author their own.
/// </summary>
internal static class ParticleFixtures
{
    public static ParticleEffectDescription Fire() => new()
    {
        Name = "explosion-fire",
        Lifetime = new ParticleRange(0.5f, 1f),
        BurstCount = 70,
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(0.4f),
        SpreadDegrees = 180f,
        Speed = new ParticleRange(1.5f, 4.5f),
        Gravity = new Vector3(0f, 1.2f, 0f),
        Drag = 2.2f,
        RotationDegrees = new ParticleRange(0f, 360f),
        RotationSpeedDegrees = new ParticleRange(-120f, 120f),
        Size = new ParticleCurve((0f, 0.5f), (0.2f, 1.6f), (1f, 2.4f)),
        SizeScale = new ParticleRange(0.7f, 1.3f),
        Color = new ParticleGradient((0f, new Color(255, 242, 192, 255)), (0.3f, new Color(255, 154, 64, 224)),
            (0.7f, new Color(176, 48, 16, 128)), (1f, new Color(64, 16, 0, 0)))
    };

    public static ParticleEffectDescription Smoke() => new()
    {
        Name = "explosion-smoke",
        Lifetime = new ParticleRange(1.6f, 2.6f),
        BurstCount = 24,
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(0.6f),
        SpreadDegrees = 60f,
        Speed = new ParticleRange(0.6f, 1.6f),
        Gravity = new Vector3(0f, 0.6f, 0f),
        Drag = 1.2f,
        RotationDegrees = new ParticleRange(0f, 360f),
        RotationSpeedDegrees = new ParticleRange(-40f, 40f),
        Size = ParticleCurve.Linear(0.8f, 3.2f),
        SizeScale = new ParticleRange(0.8f, 1.2f),
        Color = new ParticleGradient((0f, new Color(90, 86, 82, 0)), (0.12f, new Color(90, 86, 82, 210)),
            (0.6f, new Color(70, 66, 62, 170)), (1f, new Color(60, 58, 56, 0))),
        FrameCount = 4
    };

    public static ParticleEffectDescription Sparks() => new()
    {
        Name = "sparks",
        Lifetime = new ParticleRange(0.4f, 0.9f),
        BurstCount = 40,
        SpreadDegrees = 75f,
        Speed = new ParticleRange(6f, 12f),
        Gravity = new Vector3(0f, -9.8f, 0f),
        Drag = 0.4f,
        Size = ParticleCurve.Constant(0.06f),
        Color = ParticleGradient.Linear(new Color(255, 232, 160, 255), new Color(255, 96, 32, 0)),
        RenderShape = ParticleRenderShape.Streak,
        StreakSeconds = 0.035f
    };

    public static ParticleEffectDescription TrailSmoke() => new()
    {
        Name = "trail-smoke",
        Lifetime = new ParticleRange(1.2f, 1.8f),
        EmissionRate = 90f,
        SpreadDegrees = 30f,
        Speed = new ParticleRange(0.2f, 0.6f),
        InheritVelocity = 0.1f,
        Drag = 1.5f,
        RotationDegrees = new ParticleRange(0f, 360f),
        Size = ParticleCurve.Linear(0.35f, 1.6f),
        Color = ParticleGradient.Linear(new Color(180, 176, 170, 180), new Color(128, 128, 128, 0)),
        FrameCount = 4
    };

    public static ParticleEffectDescription Exhaust() => new()
    {
        Name = "exhaust",
        Lifetime = new ParticleRange(0.12f, 0.22f),
        EmissionRate = 160f,
        Size = ParticleCurve.Linear(0.45f, 0.1f),
        Color = ParticleGradient.Linear(new Color(255, 208, 128, 255), new Color(255, 80, 0, 0))
    };

    public static ParticleEffectDescription Rain() => new()
    {
        Name = "rain",
        Lifetime = 0.45f,
        EmissionRate = 2400f,
        EmissionShape = ParticleEmissionShape.Box,
        ShapeSize = new Vector3(12f, 3f, 12f),
        Direction = new Vector3(0.25f, -1f, 0f),
        SpreadDegrees = 3f,
        Speed = new ParticleRange(20f, 24f),
        Size = ParticleCurve.Constant(0.035f),
        Color = ParticleGradient.Constant(new Color(190, 205, 230, 90)),
        RenderShape = ParticleRenderShape.Streak,
        StreakSeconds = 0.03f
    };

    /// <summary>Bright, slow burst used behind an opaque wall by the depth-test probe.</summary>
    public static ParticleEffectDescription Occluded() => new()
    {
        Name = "occluded",
        Lifetime = new ParticleRange(1f, 1.5f),
        BurstCount = 30,
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(0.3f),
        SpreadDegrees = 180f,
        Speed = new ParticleRange(0f, 0.4f),
        Drag = 1f,
        Size = ParticleCurve.Constant(0.8f),
        Color = ParticleGradient.Linear(Color.White, new Color(255, 255, 255, 0))
    };

    /// <summary>
    /// 2x2 atlas of soft smoke puffs (straight alpha, white), deterministic.
    /// Exercises the material texture and atlas path.
    /// </summary>
    public static Texture2D CreateSmokeAtlas(GraphicsDevice device)
    {
        const int cell = 64;
        const int size = cell * 2;
        var pixels = new Color[size * size];
        var lobes = new[]
        {
            new[] { new Vector3(0f, 0f, 0.55f), new Vector3(0.3f, 0.2f, 0.35f), new Vector3(-0.3f, 0.15f, 0.3f) },
            new[] { new Vector3(0f, 0.1f, 0.5f), new Vector3(-0.25f, -0.25f, 0.35f), new Vector3(0.3f, -0.2f, 0.3f) },
            new[] { new Vector3(0.1f, 0f, 0.5f), new Vector3(-0.3f, 0.25f, 0.3f), new Vector3(-0.2f, -0.3f, 0.3f) },
            new[] { new Vector3(-0.05f, 0.05f, 0.6f), new Vector3(0.3f, 0.3f, 0.25f), new Vector3(0.25f, -0.3f, 0.3f) }
        };
        for (var frame = 0; frame < 4; frame++)
        {
            var originX = frame % 2 * cell;
            var originY = frame / 2 * cell;
            for (var y = 0; y < cell; y++)
            for (var x = 0; x < cell; x++)
            {
                var u = (x + 0.5f) / cell * 2f - 1f;
                var v = (y + 0.5f) / cell * 2f - 1f;
                var coverage = 0f;
                foreach (var lobe in lobes[frame])
                {
                    var distance = MathF.Sqrt((u - lobe.X) * (u - lobe.X) + (v - lobe.Y) * (v - lobe.Y)) / lobe.Z;
                    var falloff = MathF.Max(0f, 1f - distance);
                    coverage = MathF.Max(coverage, falloff * falloff * (3f - 2f * falloff));
                }
                // Keep the cell border transparent so neighbouring frames never bleed.
                var edge = MathF.Max(MathF.Abs(u), MathF.Abs(v));
                if (edge > 0.94f) coverage = 0f;
                pixels[(originY + y) * size + originX + x] = new Color(255, 255, 255, (int)MathF.Round(coverage * 255f));
            }
        }
        var texture = new Texture2D(device, size, size, false, SurfaceFormat.Color);
        texture.SetData(pixels);
        return texture;
    }
}
