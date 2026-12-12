using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Rendering.Transparency;

namespace Nova3D.Rendering.Particles;

/// <summary>
/// Draws particle emitters in the transparent/effects pass with hardware
/// instancing: one draw call per batch (one <see cref="ParticleMaterial"/>),
/// whatever the number of emitters and particles in it. Billboards and
/// velocity streaks mix in one batch. Premultiplied-alpha batches are sorted
/// back to front; additive batches are not (order independent).
/// </summary>
/// <remarks>
/// <para>Depth: particles test against the scene depth (<see cref="DepthStencilState.DepthRead"/>)
/// and never write it. Draw after opaque geometry and water, before post-processing.
/// There are no soft particles: Nova3D has no readable scene depth texture.</para>
/// <para>The renderer owns its quad, index and instance buffers, its additive
/// blend state and <see cref="DefaultTexture"/>; it borrows the effect, the
/// material textures and the emitters. Steady-state drawing allocates nothing.
/// Requires the HiDef profile (hardware instancing).</para>
/// </remarks>
public sealed class ParticleRenderer : IDisposable
{
    /// <summary>Technique in <c>Particles.fx</c>.</summary>
    public const string TechniqueName = "Particles";

    private readonly GraphicsDevice _device;
    private readonly Func<Effect> _effectProvider;
    private readonly ParticleBatchBuilder _builder;
    private readonly VertexBuffer _corners;
    private readonly IndexBuffer _indices;
    private readonly DynamicVertexBuffer _instanceBuffer;
    private readonly VertexBufferBinding[] _bindings = new VertexBufferBinding[2];
    private readonly BlendState _additive;
    private readonly Texture2D _defaultTexture;
    private RenderContext? _context;
    private ParticleMaterial? _material;
    private Effect? _boundEffect;
    private EffectTechnique? _technique;
    private EffectParameter? _viewProjection;
    private EffectParameter? _cameraPosition;
    private EffectParameter? _cameraRight;
    private EffectParameter? _cameraUp;
    private EffectParameter? _atlasGrid;
    private EffectParameter? _texturePremultiplied;
    private EffectParameter? _fogAdditive;
    private EffectParameter? _texture;
    private bool _disposed;

    public ParticleRenderer(GraphicsDevice device, Effect particleEffect, int capacity = 16384)
        : this(device, () => particleEffect, capacity)
    {
        ArgumentNullException.ThrowIfNull(particleEffect);
    }

    /// <param name="capacity">Maximum particles in one batch (sum of the emitters added between Begin and End).</param>
    public ParticleRenderer(GraphicsDevice device, Func<Effect> effectProvider, int capacity = 16384)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _effectProvider = effectProvider ?? throw new ArgumentNullException(nameof(effectProvider));
        if (capacity is <= 0 or > 1 << 20) throw new ArgumentOutOfRangeException(nameof(capacity), "Use 1 to 1,048,576 particles.");
        BindEffect(effectProvider());
        _builder = new ParticleBatchBuilder(capacity);

        var corners = new VertexDeclaration(new VertexElement(0, VertexElementFormat.Vector2, VertexElementUsage.Position, 0));
        _corners = new VertexBuffer(device, corners, 4, BufferUsage.WriteOnly);
        _corners.SetData(new[] { new Vector2(-1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f), new Vector2(1f, -1f) });
        _indices = new IndexBuffer(device, IndexElementSize.SixteenBits, 6, BufferUsage.WriteOnly);
        _indices.SetData(new short[] { 0, 1, 2, 0, 2, 3 });
        _instanceBuffer = new DynamicVertexBuffer(device, ParticleInstance.Declaration, capacity, BufferUsage.WriteOnly);
        _additive = TransparentBlendStates.CreateAdditive();
        _defaultTexture = CreateSoftDisc(device, 64);
    }

    public int Capacity => _builder.Capacity;

    /// <summary>Soft round white sprite (straight alpha, mipmapped) used when a material has no texture.</summary>
    public Texture2D DefaultTexture => _defaultTexture;

    /// <summary>Particles submitted by the last <see cref="End"/>.</summary>
    public int ParticlesLastBatch { get; private set; }

    /// <summary>Particles skipped by the last batch because <see cref="Capacity"/> was reached.</summary>
    public int TruncatedLastBatch { get; private set; }

    public bool IsBatchActive => _context is not null;

    /// <summary>Starts a batch drawn with <paramref name="material"/>.</summary>
    public void Begin(RenderContext context, ParticleMaterial material)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(material);
        if (_context is not null) throw new InvalidOperationException("A particle batch is already active; call End first.");
        if (context.Camera is null) throw new InvalidOperationException("RenderContext.BeginFrame must be called before drawing.");
        _context = context;
        _material = material;
        _builder.Clear();
    }

    /// <summary>Adds the live particles of <paramref name="emitter"/> to the active batch.</summary>
    public void Add(ParticleEmitter emitter)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_context is null) throw new InvalidOperationException("Begin must be called before Add.");
        _builder.Add(emitter);
    }

    /// <summary>Sorts (alpha only), uploads and draws the batch with one instanced draw call.</summary>
    public void End()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var context = _context ?? throw new InvalidOperationException("Begin must be called before End.");
        var material = _material!;
        _context = null;
        _material = null;
        ParticlesLastBatch = _builder.Count;
        TruncatedLastBatch = _builder.Truncated;
        var count = _builder.Count;
        if (count == 0) return;

        var camera = context.Camera!;
        var view = camera.View;
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        var forward = -new Vector3(view.M13, view.M23, view.M33);
        if (material.BlendMode == TransparentBlendMode.PremultipliedAlpha)
            _builder.SortBackToFront(camera.Position, forward);
        _instanceBuffer.SetData(_builder.Instances, 0, count, SetDataOptions.Discard);

        BindEffect(_effectProvider());
        var effect = _boundEffect!;
        var device = _device;
        var previousBlend = device.BlendState;
        var previousDepth = device.DepthStencilState;
        var previousRasterizer = device.RasterizerState;
        var previousTechnique = effect.CurrentTechnique;
        device.BlendState = TransparentBlendStates.Select(material.BlendMode, _additive);
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;

        effect.CurrentTechnique = _technique;
        _viewProjection!.SetValue(view * camera.Projection);
        _cameraPosition?.SetValue(camera.Position);
        _cameraRight!.SetValue(right);
        _cameraUp!.SetValue(up);
        _atlasGrid?.SetValue(new Vector2(material.AtlasColumns, material.AtlasRows));
        _texturePremultiplied?.SetValue(material.Texture is not null && material.TexturePremultiplied ? 1f : 0f);
        _texture!.SetValue(material.Texture ?? _defaultTexture);
        // Scene fog: additive batches fade out, premultiplied batches take the fog colour.
        context.Fog.Apply(effect);
        _fogAdditive?.SetValue(material.BlendMode == TransparentBlendMode.Additive ? 1f : 0f);
        device.SamplerStates[0] = SamplerState.LinearClamp;

        _bindings[0] = new VertexBufferBinding(_corners);
        _bindings[1] = new VertexBufferBinding(_instanceBuffer, 0, 1);
        device.SetVertexBuffers(_bindings);
        device.Indices = _indices;
        foreach (var pass in _technique!.Passes)
        {
            pass.Apply();
            device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, 2, count);
            context.Statistics.RecordDraw(2L * count, count);
        }

        effect.CurrentTechnique = previousTechnique;
        device.BlendState = previousBlend;
        device.DepthStencilState = previousDepth;
        device.RasterizerState = previousRasterizer;
    }

    /// <summary>Draws one emitter as its own batch.</summary>
    public void Draw(RenderContext context, ParticleMaterial material, ParticleEmitter emitter)
    {
        Begin(context, material);
        Add(emitter);
        End();
    }

    private void BindEffect(Effect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (ReferenceEquals(effect, _boundEffect)) return;
        var technique = effect.Techniques[TechniqueName] ?? throw new InvalidOperationException(
            $"The effect has no '{TechniqueName}' technique. Build it from the Particles.fx shipped with this Nova3D version.");
        var parameters = effect.Parameters;
        _viewProjection = Require(parameters, "ViewProjection");
        _cameraRight = Require(parameters, "CameraRight");
        _cameraUp = Require(parameters, "CameraUp");
        _texture = Require(parameters, "ParticleTexture");
        // The compiler may strip parameters a technique does not read.
        _cameraPosition = parameters["CameraPosition"];
        _atlasGrid = parameters["AtlasGrid"];
        _texturePremultiplied = parameters["TexturePremultiplied"];
        _fogAdditive = parameters["FogAdditive"];
        _technique = technique;
        _boundEffect = effect;

        static EffectParameter Require(EffectParameterCollection parameters, string name) =>
            parameters[name] ?? throw new InvalidOperationException(
                $"The particle effect does not declare '{name}'. Build it from the Particles.fx shipped with this Nova3D version.");
    }

    private static Texture2D CreateSoftDisc(GraphicsDevice device, int size)
    {
        var texture = new Texture2D(device, size, size, true, SurfaceFormat.Color);
        // Level 0: smooth falloff to zero at the edge; straight alpha, white color.
        var alpha = new float[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var dx = (x + 0.5f) / size * 2f - 1f;
            var dy = (y + 0.5f) / size * 2f - 1f;
            var falloff = 1f - MathF.Min(1f, MathF.Sqrt(dx * dx + dy * dy));
            alpha[y * size + x] = falloff * falloff * (3f - 2f * falloff);
        }
        var levelSize = size;
        for (var level = 0; level < texture.LevelCount; level++)
        {
            if (level > 0)
            {
                // Box-filter the previous level so distant sprites keep their average coverage.
                var next = Math.Max(1, levelSize / 2);
                var reduced = new float[next * next];
                for (var y = 0; y < next; y++)
                for (var x = 0; x < next; x++)
                    reduced[y * next + x] = 0.25f * (alpha[2 * y * levelSize + 2 * x] + alpha[2 * y * levelSize + 2 * x + 1] +
                        alpha[(2 * y + 1) * levelSize + 2 * x] + alpha[(2 * y + 1) * levelSize + 2 * x + 1]);
                alpha = reduced;
                levelSize = next;
            }
            var pixels = new Color[levelSize * levelSize];
            for (var index = 0; index < pixels.Length; index++)
                pixels[index] = new Color(255, 255, 255, (int)MathF.Round(alpha[index] * 255f));
            texture.SetData(level, null, pixels, 0, pixels.Length);
        }
        return texture;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _instanceBuffer.Dispose();
        _corners.Dispose();
        _indices.Dispose();
        _additive.Dispose();
        _defaultTexture.Dispose();
        _disposed = true;
    }
}
