using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Particles;

/// <summary>Where new particles appear relative to the emission position.</summary>
public enum ParticleEmissionShape
{
    /// <summary>At the emission position.</summary>
    Point,

    /// <summary>Uniformly inside a sphere of radius <see cref="ParticleEffectDescription.ShapeSize"/>.X.</summary>
    Sphere,

    /// <summary>Uniformly inside a world-aligned box of half extents <see cref="ParticleEffectDescription.ShapeSize"/>.</summary>
    Box
}

/// <summary>How a particle quad is oriented.</summary>
public enum ParticleRenderShape
{
    /// <summary>Camera-facing quad of side <c>size</c>, rotated by the particle rotation.</summary>
    Billboard,

    /// <summary>
    /// Quad stretched along the velocity: width <c>size</c>, length
    /// <c>max(size, speed * StreakSeconds)</c>, head at the particle position.
    /// Sparks, tracers and rain.
    /// </summary>
    Streak
}

/// <summary>How the texture-atlas frame of a particle is chosen.</summary>
public enum ParticleFrameMode
{
    /// <summary>One random frame per particle, fixed for its life.</summary>
    Random,

    /// <summary>Frames play once over the particle life (frame 0 at spawn).</summary>
    OverLife
}

/// <summary>
/// Data-driven description of one particle effect: spawn distribution, forces,
/// size and color over life and render shape. Use an object initializer as the
/// code builder or <see cref="ParticleEffectJson"/> for a JSON file.
/// <see cref="ParticleEmitter"/> validates and copies the description at
/// construction; later changes do not affect existing emitters.
/// </summary>
/// <remarks>Units: world units, seconds and degrees.</remarks>
public sealed class ParticleEffectDescription
{
    public string Name { get; set; } = "particles";

    /// <summary>Seconds each particle lives; sampled per particle. Must be positive.</summary>
    public ParticleRange Lifetime { get; set; } = 1f;

    /// <summary>Particles per second for <see cref="ParticleEmitter.Emit(ref ParticleStream, Vector3, float, float)"/>.</summary>
    public float EmissionRate { get; set; }

    /// <summary>Particle count used by <see cref="ParticleEmitter.Burst(Vector3)"/>.</summary>
    public int BurstCount { get; set; }

    public ParticleEmissionShape EmissionShape { get; set; } = ParticleEmissionShape.Point;

    /// <summary>Sphere radius in X, or box half extents.</summary>
    public Vector3 ShapeSize { get; set; }

    /// <summary>Default world-space emission axis; a call may override it.</summary>
    public Vector3 Direction { get; set; } = Vector3.Up;

    /// <summary>Cone half-angle around the direction, 0 to 180 degrees (180 = every direction).</summary>
    public float SpreadDegrees { get; set; }

    /// <summary>Initial speed along the sampled direction.</summary>
    public ParticleRange Speed { get; set; } = 0f;

    /// <summary>Fraction of the source velocity added at spawn (0 = none, 1 = all).</summary>
    public float InheritVelocity { get; set; }

    /// <summary>Constant acceleration, for example (0, -9.8, 0).</summary>
    public Vector3 Gravity { get; set; }

    /// <summary>Exponential velocity damping per second (0 = none): <c>v *= exp(-Drag * dt)</c>.</summary>
    public float Drag { get; set; }

    /// <summary>Initial billboard rotation in degrees.</summary>
    public ParticleRange RotationDegrees { get; set; } = 0f;

    /// <summary>Billboard rotation speed in degrees per second.</summary>
    public ParticleRange RotationSpeedDegrees { get; set; } = 0f;

    /// <summary>Quad size (world units) over normalized life.</summary>
    public ParticleCurve Size { get; set; } = ParticleCurve.Constant(1f);

    /// <summary>Per-particle multiplier of <see cref="Size"/>, sampled at spawn.</summary>
    public ParticleRange SizeScale { get; set; } = 1f;

    /// <summary>Straight-alpha color over normalized life.</summary>
    public ParticleGradient Color { get; set; } = ParticleGradient.Constant(Microsoft.Xna.Framework.Color.White);

    public ParticleRenderShape RenderShape { get; set; } = ParticleRenderShape.Billboard;

    /// <summary>Streak length per unit of speed, in seconds (length = speed * StreakSeconds).</summary>
    public float StreakSeconds { get; set; } = 0.05f;

    /// <summary>Frames used from the material's atlas, 1 to 256.</summary>
    public int FrameCount { get; set; } = 1;

    public ParticleFrameMode FrameMode { get; set; } = ParticleFrameMode.Random;

    /// <summary>Throws <see cref="ArgumentException"/> naming the first invalid property.</summary>
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name)) Fail(nameof(Name), "must not be empty");
        if (!Lifetime.IsFinite || Lifetime.Min <= 0f || Lifetime.Max < Lifetime.Min)
            Fail(nameof(Lifetime), "must be positive with Min <= Max");
        if (!float.IsFinite(EmissionRate) || EmissionRate < 0f) Fail(nameof(EmissionRate), "must be >= 0");
        if (BurstCount < 0) Fail(nameof(BurstCount), "must be >= 0");
        if (!Enum.IsDefined(EmissionShape)) Fail(nameof(EmissionShape), "is not defined");
        if (!IsFinite(ShapeSize) || ShapeSize.X < 0f || ShapeSize.Y < 0f || ShapeSize.Z < 0f)
            Fail(nameof(ShapeSize), "must be finite and >= 0");
        if (!IsFinite(Direction) || Direction.LengthSquared() < 1e-12f) Fail(nameof(Direction), "must be a finite non-zero vector");
        if (!float.IsFinite(SpreadDegrees) || SpreadDegrees < 0f || SpreadDegrees > 180f)
            Fail(nameof(SpreadDegrees), "must be in [0, 180]");
        if (!Speed.IsFinite || Speed.Max < Speed.Min) Fail(nameof(Speed), "must be finite with Min <= Max");
        if (!float.IsFinite(InheritVelocity)) Fail(nameof(InheritVelocity), "must be finite");
        if (!IsFinite(Gravity)) Fail(nameof(Gravity), "must be finite");
        if (!float.IsFinite(Drag) || Drag < 0f) Fail(nameof(Drag), "must be >= 0");
        if (!RotationDegrees.IsFinite || RotationDegrees.Max < RotationDegrees.Min)
            Fail(nameof(RotationDegrees), "must be finite with Min <= Max");
        if (!RotationSpeedDegrees.IsFinite || RotationSpeedDegrees.Max < RotationSpeedDegrees.Min)
            Fail(nameof(RotationSpeedDegrees), "must be finite with Min <= Max");
        if (Size is null) Fail(nameof(Size), "is required");
        foreach (var key in Size!.Keys)
            if (key.Value < 0f) Fail(nameof(Size), "values must be >= 0");
        if (!SizeScale.IsFinite || SizeScale.Min < 0f || SizeScale.Max < SizeScale.Min)
            Fail(nameof(SizeScale), "must be >= 0 with Min <= Max");
        if (Color is null) Fail(nameof(Color), "is required");
        if (!Enum.IsDefined(RenderShape)) Fail(nameof(RenderShape), "is not defined");
        if (!float.IsFinite(StreakSeconds) || StreakSeconds < 0f) Fail(nameof(StreakSeconds), "must be >= 0");
        if (FrameCount is < 1 or > 256) Fail(nameof(FrameCount), "must be in [1, 256]");
        if (!Enum.IsDefined(FrameMode)) Fail(nameof(FrameMode), "is not defined");
    }

    internal ParticleEffectDescription Clone() => (ParticleEffectDescription)MemberwiseClone();

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);

    private void Fail(string property, string message) =>
        throw new ArgumentException($"Particle effect '{Name}': {property} {message}.", property);
}
