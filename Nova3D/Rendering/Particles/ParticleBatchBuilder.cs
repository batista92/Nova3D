using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Particles;

/// <summary>Per-particle instance vertex read by <c>Particles.fx</c> (stream 1).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct ParticleInstance : IVertexType
{
    public Vector3 Position;
    public Vector3 Velocity;
    /// <summary>x = size, y = rotation (radians), z = streak seconds (0 = billboard), w = atlas frame.</summary>
    public Vector4 Shape;
    public Color Color;

    public static readonly VertexDeclaration Declaration = new(
        new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 1),
        new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 2),
        new VertexElement(24, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3),
        new VertexElement(40, VertexElementFormat.Color, VertexElementUsage.Color, 0));

    VertexDeclaration IVertexType.VertexDeclaration => Declaration;
}

/// <summary>
/// CPU half of <see cref="ParticleRenderer"/>: gathers emitter particles into
/// instance vertices (size and color over life from lookup tables) and sorts
/// them back to front with an allocation-free 16-bit radix sort. Fixed capacity;
/// particles beyond it are skipped deterministically (emitters in add order,
/// particles in pool order).
/// </summary>
internal sealed class ParticleBatchBuilder
{
    private const int SortBits = 16;
    private ParticleInstance[] _instances;
    private ParticleInstance[] _scratch;
    private readonly float[] _depths;
    private readonly uint[] _keys;
    private readonly uint[] _keysScratch;
    private readonly int[] _order;
    private readonly int[] _orderScratch;
    private readonly int[] _histogram = new int[256];

    public ParticleBatchBuilder(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _instances = new ParticleInstance[capacity];
        _scratch = new ParticleInstance[capacity];
        _depths = new float[capacity];
        _keys = new uint[capacity];
        _keysScratch = new uint[capacity];
        _order = new int[capacity];
        _orderScratch = new int[capacity];
    }

    public int Capacity => _instances.Length;
    public int Count { get; private set; }

    /// <summary>Particles skipped since <see cref="Clear"/> because the batch was full.</summary>
    public int Truncated { get; private set; }

    public ParticleInstance[] Instances => _instances;

    public void Clear()
    {
        Count = 0;
        Truncated = 0;
    }

    public int Add(ParticleEmitter emitter)
    {
        ArgumentNullException.ThrowIfNull(emitter);
        var particles = emitter.Particles;
        var available = Math.Min(particles.Length, _instances.Length - Count);
        Truncated += particles.Length - available;
        var sizes = emitter.SizeLookup;
        var colors = emitter.ColorLookup;
        var streak = emitter.StreakSeconds;
        var animate = emitter.FrameMode == ParticleFrameMode.OverLife && emitter.FrameCount > 1;
        var frames = emitter.FrameCount;
        const float lookupScale = ParticleEmitter.LookupSize - 1;
        for (var index = 0; index < available; index++)
        {
            ref readonly var particle = ref particles[index];
            var life = Math.Clamp(particle.Age * particle.InverseLifetime, 0f, 1f);
            var lookup = (int)(life * lookupScale + 0.5f);
            ref var instance = ref _instances[Count++];
            instance.Position = particle.Position;
            instance.Velocity = particle.Velocity;
            var frame = animate ? Math.Min((int)(life * frames), frames - 1) : particle.Frame;
            instance.Shape = new Vector4(sizes[lookup] * particle.SizeScale, particle.Rotation, streak, frame);
            instance.Color = particle.Tinted ? Tint(colors[lookup], particle.ColorScale) : colors[lookup];
        }
        return available;
    }

    /// <summary>Straight RGBA lookup colour times the spawn's colour scale, rounded and clamped to [0, 255].</summary>
    internal static Color Tint(Color color, Vector4 scale) =>
        new(Channel(color.R, scale.X), Channel(color.G, scale.Y), Channel(color.B, scale.Z), Channel(color.A, scale.W));

    private static int Channel(byte value, float scale) => (int)MathF.Min(255f, value * scale + 0.5f);

    /// <summary>
    /// Sorts the gathered instances by decreasing view depth along
    /// <paramref name="forward"/> (farthest first). Depth is quantized to 16 bits
    /// over the batch's depth range; ties keep gather order (the sort is stable).
    /// </summary>
    public void SortBackToFront(Vector3 cameraPosition, Vector3 forward)
    {
        var count = Count;
        if (count < 2) return;
        var minimum = float.MaxValue;
        var maximum = float.MinValue;
        for (var index = 0; index < count; index++)
        {
            var depth = Vector3.Dot(_instances[index].Position - cameraPosition, forward);
            _depths[index] = depth;
            if (depth < minimum) minimum = depth;
            if (depth > maximum) maximum = depth;
        }
        var range = maximum - minimum;
        var scale = range > 0f && float.IsFinite(range) ? ((1 << SortBits) - 1) / range : 0f;
        for (var index = 0; index < count; index++)
        {
            // Ascending key = farthest first.
            _keys[index] = (uint)((maximum - _depths[index]) * scale);
            _order[index] = index;
        }

        RadixPass(_keys, _order, _keysScratch, _orderScratch, count, 0);
        RadixPass(_keysScratch, _orderScratch, _keys, _order, count, 8);

        for (var index = 0; index < count; index++) _scratch[index] = _instances[_order[index]];
        (_instances, _scratch) = (_scratch, _instances);
    }

    private void RadixPass(uint[] keys, int[] order, uint[] keysOut, int[] orderOut, int count, int shift)
    {
        var histogram = _histogram;
        Array.Clear(histogram);
        for (var index = 0; index < count; index++) histogram[(keys[index] >> shift) & 0xFF]++;
        var sum = 0;
        for (var bucket = 0; bucket < 256; bucket++)
        {
            var value = histogram[bucket];
            histogram[bucket] = sum;
            sum += value;
        }
        for (var index = 0; index < count; index++)
        {
            var destination = histogram[(keys[index] >> shift) & 0xFF]++;
            keysOut[destination] = keys[index];
            orderOut[destination] = order[index];
        }
    }
}
