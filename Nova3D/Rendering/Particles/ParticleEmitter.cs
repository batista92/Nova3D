using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Particles;

/// <summary>
/// State of one continuous emission source (a smoke trail on a missile, rain
/// around the camera). Keep one per source in game data, pass it by reference
/// to <see cref="ParticleEmitter.Emit(ref ParticleStream, Vector3, float, float, ParticleScale)"/>,
/// and <see cref="Reset"/> it when the source is despawned or teleports.
/// A value type: holding thousands costs no allocation.
/// </summary>
public struct ParticleStream
{
    internal Vector3 LastPosition;
    internal float Carry;
    internal bool Started;

    /// <summary>True after the first emission call since construction or <see cref="Reset"/>.</summary>
    public readonly bool IsStarted => Started;

    /// <summary>Forgets the previous position and fractional particle carry.</summary>
    public void Reset()
    {
        Started = false;
        Carry = 0f;
        LastPosition = default;
    }
}

/// <summary>
/// A fixed-capacity particle pool for one <see cref="ParticleEffectDescription"/>:
/// emission (bursts and continuous streams) and CPU simulation (velocity,
/// gravity, drag, lifetime, rotation). Many sources share one emitter: every
/// explosion of a kind bursts into the same pool. Draw it with a
/// <see cref="ParticleRenderer"/>.
/// </summary>
/// <remarks>
/// <para>Memory is allocated once in the constructor; <see cref="Burst(Vector3)"/>,
/// <see cref="Emit(ref ParticleStream, Vector3, float, float, ParticleScale)"/> and
/// <see cref="Update"/> never allocate.</para>
/// <para>Pool exhaustion is deterministic: a spawn into a full pool is rejected
/// and counted in <see cref="DroppedCount"/>; live particles are never replaced
/// and a rejected spawn consumes no random numbers. The same seed and call
/// sequence always produce the same particles.</para>
/// <para>Particles are simulated in world space. Call <see cref="Update"/> once
/// per simulation step, then emit; continuous emission places particles along
/// the source path of the step and pre-ages them so fast trails stay even.</para>
/// <para>CPU-only: create and use it on any one thread, but draw it on the graphics thread.</para>
/// </remarks>
public sealed class ParticleEmitter
{
    internal const int LookupSize = 64;

    private readonly Particle[] _particles;
    private readonly ParticleEffectDescription _description;
    private readonly float[] _sizeLookup = new float[LookupSize];
    private readonly Color[] _colorLookup = new Color[LookupSize];
    private readonly float _cosineSpread;
    private ParticleRandom _random;

    public ParticleEmitter(ParticleEffectDescription description, int capacity, uint seed = 1)
    {
        ArgumentNullException.ThrowIfNull(description);
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        description.Validate();
        _description = description.Clone();
        _particles = new Particle[capacity];
        _random = new ParticleRandom(seed);
        _cosineSpread = MathF.Cos(MathHelper.ToRadians(_description.SpreadDegrees));
        for (var index = 0; index < LookupSize; index++)
        {
            var time = index / (float)(LookupSize - 1);
            _sizeLookup[index] = _description.Size.Evaluate(time);
            _colorLookup[index] = new Color(Vector4.Clamp(_description.Color.Evaluate(time), Vector4.Zero, Vector4.One));
        }
        StreakSeconds = _description.RenderShape == ParticleRenderShape.Streak ? _description.StreakSeconds : 0f;
    }

    /// <summary>The validated copy used by this emitter.</summary>
    public string Name => _description.Name;
    public int Capacity => _particles.Length;
    public int ActiveCount { get; private set; }

    /// <summary>Particles spawned since construction or <see cref="ResetCounters"/>.</summary>
    public long SpawnedCount { get; private set; }

    /// <summary>Spawns rejected because the pool was full.</summary>
    public long DroppedCount { get; private set; }

    public ParticleRenderShape RenderShape => _description.RenderShape;
    public int FrameCount => _description.FrameCount;
    internal float StreakSeconds { get; }
    internal ParticleFrameMode FrameMode => _description.FrameMode;
    internal ReadOnlySpan<Particle> Particles => new(_particles, 0, ActiveCount);
    internal float[] SizeLookup => _sizeLookup;
    internal Color[] ColorLookup => _colorLookup;

    /// <summary>Spawns <see cref="ParticleEffectDescription.BurstCount"/> particles. Returns the number spawned.</summary>
    public int Burst(Vector3 position) =>
        Burst(position, _description.BurstCount, _description.Direction, Vector3.Zero);

    /// <summary>Spawns up to <paramref name="count"/> particles at once. Returns the number spawned.</summary>
    public int Burst(Vector3 position, int count) =>
        Burst(position, count, _description.Direction, Vector3.Zero);

    /// <summary>
    /// Spawns up to <paramref name="count"/> particles in the description's direction,
    /// with per-burst size, extent, lifetime and colour multipliers (see
    /// <see cref="ParticleScale"/>). Returns the number spawned.
    /// </summary>
    public int Burst(Vector3 position, int count, ParticleScale scale) =>
        Burst(position, count, _description.Direction, Vector3.Zero, scale);

    /// <summary>
    /// Spawns up to <paramref name="count"/> particles around <paramref name="direction"/>
    /// (world space, for example a gun's forward vector), adding
    /// <c>InheritVelocity * sourceVelocity</c>. <paramref name="scale"/> multiplies
    /// size, extent, lifetime and colour of these particles only (default: none).
    /// Returns the number spawned.
    /// </summary>
    public int Burst(Vector3 position, int count, Vector3 direction, Vector3 sourceVelocity = default,
        ParticleScale scale = default)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        RequireFinite(position, nameof(position));
        RequireFinite(sourceVelocity, nameof(sourceVelocity));
        var basis = CreateBasis(direction);
        var spawned = 0;
        for (var index = 0; index < count; index++)
            if (Spawn(position, basis, sourceVelocity, 0f, scale)) spawned++;
        return spawned;
    }

    /// <summary>
    /// Continuous emission from a moving source at <c>EmissionRate * rateScale</c>
    /// particles per second along the path from the stream's previous position to
    /// <paramref name="position"/>. The source velocity is derived from that path.
    /// <paramref name="scale"/> multiplies size, extent, lifetime and colour of the
    /// particles spawned by this call (default: none). Returns the number spawned.
    /// </summary>
    public int Emit(ref ParticleStream stream, Vector3 position, float deltaSeconds, float rateScale = 1f,
        ParticleScale scale = default) =>
        Emit(ref stream, position, _description.Direction, deltaSeconds, rateScale, scale);

    /// <inheritdoc cref="Emit(ref ParticleStream, Vector3, float, float, ParticleScale)"/>
    public int Emit(ref ParticleStream stream, Vector3 position, Vector3 direction, float deltaSeconds,
        float rateScale = 1f, ParticleScale scale = default)
    {
        RequireFinite(position, nameof(position));
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (!float.IsFinite(rateScale) || rateScale < 0f) throw new ArgumentOutOfRangeException(nameof(rateScale));
        if (!stream.Started)
        {
            stream.Started = true;
            stream.LastPosition = position;
            stream.Carry = 0f;
        }
        var start = stream.LastPosition;
        stream.LastPosition = position;
        var expected = _description.EmissionRate * rateScale * deltaSeconds;
        if (expected <= 0f) return 0;

        var basis = CreateBasis(direction);
        var path = position - start;
        var sourceVelocity = deltaSeconds > 0f ? path / deltaSeconds : Vector3.Zero;
        var accumulated = stream.Carry + expected;
        var count = (int)MathF.Floor(accumulated);
        var spawned = 0;
        for (var index = 1; index <= count; index++)
        {
            // Fraction of the step at which the accumulator crossed this integer.
            var fraction = Math.Clamp((index - stream.Carry) / expected, 0f, 1f);
            if (Spawn(start + path * fraction, basis, sourceVelocity, (1f - fraction) * deltaSeconds, scale)) spawned++;
        }
        stream.Carry = accumulated - count;
        return spawned;
    }

    /// <summary>Advances every particle by <paramref name="deltaSeconds"/> and frees expired ones.</summary>
    public void Update(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (deltaSeconds == 0f || ActiveCount == 0) return;
        var damping = _description.Drag > 0f ? MathF.Exp(-_description.Drag * deltaSeconds) : 1f;
        var gravityStep = _description.Gravity * deltaSeconds;
        var particles = _particles;
        var index = 0;
        while (index < ActiveCount)
        {
            ref var particle = ref particles[index];
            particle.Age += deltaSeconds;
            if (particle.Age * particle.InverseLifetime >= 1f)
            {
                // Swap-remove: order is not meaningful, sorting happens at draw time.
                particle = particles[--ActiveCount];
                continue;
            }
            particle.Velocity = (particle.Velocity + gravityStep) * damping;
            particle.Position += particle.Velocity * deltaSeconds;
            particle.Rotation += particle.RotationSpeed * deltaSeconds;
            index++;
        }
    }

    /// <summary>Removes every live particle.</summary>
    public void Clear() => ActiveCount = 0;

    /// <summary>Restarts the random sequence (deterministic replays and captures).</summary>
    public void Reseed(uint seed) => _random = new ParticleRandom(seed);

    public void ResetCounters()
    {
        SpawnedCount = 0;
        DroppedCount = 0;
    }

    private bool Spawn(Vector3 origin, in Basis basis, Vector3 sourceVelocity, float age, in ParticleScale scale)
    {
        if (ActiveCount == _particles.Length)
        {
            DroppedCount++;
            return false;
        }
        var description = _description;
        ref var particle = ref _particles[ActiveCount++];
        SpawnedCount++;

        // Each multiplier is exactly 1 for an identity scale, so unscaled spawns
        // are bit-identical to 0.5.0-rc.1; a scale consumes no random numbers.
        var extent = scale.Extent;
        var position = origin + SampleShape() * extent;
        var direction = SampleCone(basis);
        var velocity = direction * (description.Speed.Sample(ref _random) * extent) +
                       sourceVelocity * description.InheritVelocity;
        var lifetime = description.Lifetime.Sample(ref _random) * scale.Lifetime;
        particle.InverseLifetime = 1f / lifetime;
        particle.Rotation = MathHelper.ToRadians(description.RotationDegrees.Sample(ref _random));
        particle.RotationSpeed = MathHelper.ToRadians(description.RotationSpeedDegrees.Sample(ref _random));
        particle.SizeScale = description.SizeScale.Sample(ref _random) * scale.Size;
        particle.ColorScale = scale.Color;
        particle.Tinted = particle.ColorScale != Vector4.One;
        particle.Frame = description.FrameMode == ParticleFrameMode.Random && description.FrameCount > 1
            ? Math.Min((int)(_random.NextFloat() * description.FrameCount), description.FrameCount - 1)
            : 0;
        // Pre-age a particle emitted part-way through the step.
        particle.Age = Math.Min(age, lifetime * 0.999f);
        particle.Velocity = velocity;
        particle.Position = position + velocity * particle.Age;
        particle.Rotation += particle.RotationSpeed * particle.Age;
        return true;
    }

    private Vector3 SampleShape()
    {
        var description = _description;
        switch (description.EmissionShape)
        {
            case ParticleEmissionShape.Sphere:
            {
                var cosine = 1f - 2f * _random.NextFloat();
                var sine = MathF.Sqrt(MathF.Max(0f, 1f - cosine * cosine));
                var angle = MathHelper.TwoPi * _random.NextFloat();
                var radius = description.ShapeSize.X * MathF.Cbrt(_random.NextFloat());
                return new Vector3(sine * MathF.Cos(angle), cosine, sine * MathF.Sin(angle)) * radius;
            }
            case ParticleEmissionShape.Box:
                return new Vector3(
                    (_random.NextFloat() * 2f - 1f) * description.ShapeSize.X,
                    (_random.NextFloat() * 2f - 1f) * description.ShapeSize.Y,
                    (_random.NextFloat() * 2f - 1f) * description.ShapeSize.Z);
            default:
                return Vector3.Zero;
        }
    }

    private Vector3 SampleCone(in Basis basis)
    {
        if (_cosineSpread >= 1f) return basis.Axis;
        var cosine = 1f - _random.NextFloat() * (1f - _cosineSpread);
        var sine = MathF.Sqrt(MathF.Max(0f, 1f - cosine * cosine));
        var angle = MathHelper.TwoPi * _random.NextFloat();
        return basis.Axis * cosine + (basis.Tangent * MathF.Cos(angle) + basis.Bitangent * MathF.Sin(angle)) * sine;
    }

    private Basis CreateBasis(Vector3 direction)
    {
        RequireFinite(direction, nameof(direction));
        var lengthSquared = direction.LengthSquared();
        var axis = lengthSquared > 1e-12f ? direction / MathF.Sqrt(lengthSquared) : Vector3.Normalize(_description.Direction);
        var reference = MathF.Abs(axis.Y) < 0.99f ? Vector3.Up : Vector3.Right;
        var tangent = Vector3.Normalize(Vector3.Cross(axis, reference));
        return new Basis(axis, tangent, Vector3.Cross(axis, tangent));
    }

    private static void RequireFinite(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw new ArgumentException("The vector must be finite.", name);
    }

    private readonly record struct Basis(Vector3 Axis, Vector3 Tangent, Vector3 Bitangent);
}

/// <summary>Simulation state of one live particle.</summary>
internal struct Particle
{
    public Vector3 Position;
    public Vector3 Velocity;
    public float Age;
    public float InverseLifetime;
    public float Rotation;
    public float RotationSpeed;
    public float SizeScale;
    public int Frame;
    /// <summary>Straight RGBA multiplier from the spawn's <see cref="ParticleScale.Color"/>.</summary>
    public Vector4 ColorScale;
    /// <summary>False when <see cref="ColorScale"/> is white: the lookup colour is used unchanged.</summary>
    public bool Tinted;
}
