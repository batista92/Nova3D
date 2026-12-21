using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Particles;

/// <summary>
/// Per-spawn multipliers for one <see cref="ParticleEmitter.Burst(Vector3, int, Vector3, Vector3, ParticleScale)"/>
/// or <see cref="ParticleEmitter.Emit(ref ParticleStream, Vector3, Vector3, float, float, ParticleScale)"/> call,
/// so one emitter serves an effect at many sizes and brightnesses (a 1 m hit
/// flash and a 16 m blast, a dimmer reduced-flashing variant). The scale is
/// stored in each spawned particle; it does not change particles already alive.
/// </summary>
/// <remarks>
/// <para><c>default(ParticleScale)</c> and <see cref="One"/> are the identity: a call
/// with them spawns bit-identical particles to a call without a scale. A scale
/// consumes no random numbers, so seeded emitters stay deterministic.</para>
/// <para><see cref="Size"/> multiplies the sprite size (with the description's
/// size curve and <c>SizeScale</c>). <see cref="Extent"/> multiplies the
/// emission-shape offset and the sampled speed, so the burst covers proportionally
/// more space in the same time; inherited source velocity, gravity and drag are
/// per emitter and unchanged. <see cref="Lifetime"/> multiplies the sampled
/// lifetime (curves still span the whole life). <see cref="Color"/> multiplies
/// the straight RGBA of the colour-over-life gradient; the product is clamped to
/// [0, 1]. For additive effects, scaling alpha or RGB dims them; for
/// premultiplied effects alpha scales coverage.</para>
/// </remarks>
public readonly struct ParticleScale : IEquatable<ParticleScale>
{
    /// <summary>Largest accepted <see cref="Size"/>, <see cref="Extent"/> and <see cref="Lifetime"/>.</summary>
    public const float MaxScale = 1000f;

    /// <summary>Largest accepted <see cref="Color"/> channel.</summary>
    public const float MaxColor = 16f;

    // false for default(ParticleScale): every multiplier then reads as 1.
    private readonly bool _set;
    private readonly float _size;
    private readonly float _extent;
    private readonly float _lifetime;
    private readonly Vector4 _color;

    /// <summary>Creates a scale; every argument defaults to 1 (no change).</summary>
    /// <param name="size">Sprite size multiplier, in [0, <see cref="MaxScale"/>].</param>
    /// <param name="extent">Emission offset and speed multiplier, in [0, <see cref="MaxScale"/>].</param>
    /// <param name="lifetime">Lifetime multiplier, in (0, <see cref="MaxScale"/>].</param>
    /// <param name="color">Straight RGBA multiplier, each channel in [0, <see cref="MaxColor"/>]; null = white.</param>
    public ParticleScale(float size = 1f, float extent = 1f, float lifetime = 1f, Vector4? color = null)
    {
        _size = Check(size, 0f, nameof(size));
        _extent = Check(extent, 0f, nameof(extent));
        _lifetime = Check(lifetime, 0f, nameof(lifetime));
        if (_lifetime == 0f) throw new ArgumentOutOfRangeException(nameof(lifetime), lifetime, "Lifetime must be positive.");
        var value = color ?? Vector4.One;
        CheckColor(value.X, nameof(color));
        CheckColor(value.Y, nameof(color));
        CheckColor(value.Z, nameof(color));
        CheckColor(value.W, nameof(color));
        _color = value;
        _set = true;
    }

    /// <summary>The identity scale (same as <c>default</c>).</summary>
    public static ParticleScale One => default;

    /// <summary>A scale that only multiplies the colour (for example alpha 0.55 for reduced flashing).</summary>
    public static ParticleScale Tint(Vector4 color) => new(color: color);

    public float Size => _set ? _size : 1f;
    public float Extent => _set ? _extent : 1f;
    public float Lifetime => _set ? _lifetime : 1f;
    public Vector4 Color => _set ? _color : Vector4.One;

    /// <summary>True when every multiplier is 1.</summary>
    public bool IsIdentity => !_set || (_size == 1f && _extent == 1f && _lifetime == 1f && _color == Vector4.One);

    public bool Equals(ParticleScale other) =>
        Size == other.Size && Extent == other.Extent && Lifetime == other.Lifetime && Color == other.Color;

    public override bool Equals(object? obj) => obj is ParticleScale other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Size, Extent, Lifetime, Color);
    public static bool operator ==(ParticleScale left, ParticleScale right) => left.Equals(right);
    public static bool operator !=(ParticleScale left, ParticleScale right) => !left.Equals(right);

    public override string ToString() => $"size {Size}, extent {Extent}, lifetime {Lifetime}, color {Color}";

    private static float Check(float value, float min, string name)
    {
        if (!float.IsFinite(value) || value < min || value > MaxScale)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be in [{min}, {MaxScale}].");
        return value;
    }

    private static void CheckColor(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f || value > MaxColor)
            throw new ArgumentOutOfRangeException(name, value, $"Every {name} channel must be in [0, {MaxColor}].");
    }
}
