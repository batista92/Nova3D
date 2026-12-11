using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Particles;

/// <summary>Inclusive random range sampled once per particle at spawn.</summary>
public readonly record struct ParticleRange(float Min, float Max)
{
    public static implicit operator ParticleRange(float value) => new(value, value);

    internal float Sample(ref ParticleRandom random) => Min + (Max - Min) * random.NextFloat();

    internal bool IsFinite => float.IsFinite(Min) && float.IsFinite(Max);
}

/// <summary>
/// Piecewise-linear value over normalized particle life (0 = spawn, 1 = death).
/// Up to <see cref="MaxKeys"/> keys with ascending times in [0, 1]; values before
/// the first or after the last key are held. Immutable.
/// </summary>
public sealed class ParticleCurve
{
    public const int MaxKeys = 8;
    private readonly (float Time, float Value)[] _keys;

    public ParticleCurve(params (float Time, float Value)[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ValidateTimes(keys.Length, index => keys[index].Time, nameof(keys));
        foreach (var key in keys)
            if (!float.IsFinite(key.Value)) throw new ArgumentException("Curve values must be finite.", nameof(keys));
        _keys = (ValueTuple<float, float>[])keys.Clone();
    }

    public static ParticleCurve Constant(float value) => new((0f, value));
    public static ParticleCurve Linear(float start, float end) => new((0f, start), (1f, end));

    public IReadOnlyList<(float Time, float Value)> Keys => _keys;

    public float Evaluate(float time)
    {
        if (time <= _keys[0].Time) return _keys[0].Value;
        for (var index = 1; index < _keys.Length; index++)
        {
            if (time > _keys[index].Time) continue;
            var previous = _keys[index - 1];
            var span = _keys[index].Time - previous.Time;
            return span <= 0f ? _keys[index].Value
                : MathHelper.Lerp(previous.Value, _keys[index].Value, (time - previous.Time) / span);
        }
        return _keys[^1].Value;
    }

    internal static void ValidateTimes(int count, Func<int, float> time, string parameter)
    {
        if (count is < 1 or > MaxKeys)
            throw new ArgumentException($"A particle curve needs 1 to {MaxKeys} keys.", parameter);
        for (var index = 0; index < count; index++)
        {
            var value = time(index);
            if (!float.IsFinite(value) || value < 0f || value > 1f)
                throw new ArgumentException("Key times must be in [0, 1].", parameter);
            if (index > 0 && value < time(index - 1))
                throw new ArgumentException("Key times must be ascending.", parameter);
        }
    }
}

/// <summary>
/// Piecewise-linear color over normalized particle life. Colors are straight
/// (not premultiplied) alpha in the same display space as the forward shaders;
/// the particle shader premultiplies. Up to <see cref="ParticleCurve.MaxKeys"/> keys. Immutable.
/// </summary>
public sealed class ParticleGradient
{
    private readonly (float Time, Vector4 Color)[] _keys;

    public ParticleGradient(params (float Time, Color Color)[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ParticleCurve.ValidateTimes(keys.Length, index => keys[index].Time, nameof(keys));
        _keys = new (float, Vector4)[keys.Length];
        for (var index = 0; index < keys.Length; index++)
            _keys[index] = (keys[index].Time, keys[index].Color.ToVector4());
    }

    public static ParticleGradient Constant(Color color) => new((0f, color));
    public static ParticleGradient Linear(Color start, Color end) => new((0f, start), (1f, end));

    public int KeyCount => _keys.Length;

    public Vector4 Evaluate(float time)
    {
        if (time <= _keys[0].Time) return _keys[0].Color;
        for (var index = 1; index < _keys.Length; index++)
        {
            if (time > _keys[index].Time) continue;
            var previous = _keys[index - 1];
            var span = _keys[index].Time - previous.Time;
            return span <= 0f ? _keys[index].Color
                : Vector4.Lerp(previous.Color, _keys[index].Color, (time - previous.Time) / span);
        }
        return _keys[^1].Color;
    }
}

/// <summary>Deterministic xorshift32 generator; identical sequences on every platform.</summary>
internal struct ParticleRandom
{
    private uint _state;

    public ParticleRandom(uint seed)
    {
        // Mix the seed so nearby seeds diverge immediately; never zero.
        var state = seed * 0x9E3779B9u ^ 0x85EBCA6Bu;
        _state = state == 0u ? 0x6D2B79F5u : state;
    }

    public uint NextUInt()
    {
        var x = _state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _state = x;
        return x;
    }

    /// <summary>Uniform in [0, 1).</summary>
    public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);
}
