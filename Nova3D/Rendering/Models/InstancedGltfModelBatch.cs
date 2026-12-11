using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering.Instancing;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Materials;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Rendering.Models;

/// <summary>
/// Draws many static placements of one <see cref="GltfModel"/> with hardware
/// instancing: one PBR draw per glTF primitive for the lit pass and one
/// shadow-depth draw per primitive for each cascade, instead of one draw per
/// placement and primitive. Placements are culled per XZ chunk, then per
/// instance, against the camera or the cascade's light frustum.
/// </summary>
/// <remarks>
/// Static meshes only: skinned primitives are rejected and node animation is not
/// evaluated (the glTF rest pose is drawn). Placements are copied at
/// construction; rebuild the batch to move, add or remove one. The batch borrows
/// the model and effects and owns only its instance buffer and rasterizer state.
/// </remarks>
public sealed class InstancedGltfModelBatch : IDisposable
{
    /// <summary>Technique in <c>PBR.fx</c> used for the lit pass.</summary>
    public const string LitTechniqueName = "PBRInstanced";

    /// <summary>Technique in <c>InstancedShadow.fx</c> used for cascade depth.</summary>
    public const string ShadowTechniqueName = "InstancedModelShadow";

    private readonly GltfModel _model;
    private readonly PbrMaterial[] _materials;
    private readonly PbrMaterial _defaultMaterial;
    private readonly InstanceTransform[] _instances;
    private readonly InstanceTransform[] _visible;
    private readonly int[] _visiblePositions;
    private readonly StaticInstanceChunks _chunks;
    private readonly DynamicVertexBuffer _instanceBuffer;
    private readonly VertexBufferBinding[] _bindings = new VertexBufferBinding[2];
    private readonly BoundingFrustum _frustum = new(Matrix.Identity);
    private readonly RasterizerState _singleSided;
    private readonly long _trianglesPerInstance;
    private bool _disposed;

    public InstancedGltfModelBatch(GraphicsDevice device, GltfModel model, IReadOnlyList<Matrix> transforms,
        Effect pbrEffect, NovaDirectionalLight light, ImageBasedLighting environment, float chunkSize = 64f)
        : this(device, model, transforms, () => pbrEffect, light, environment, chunkSize)
    {
        ArgumentNullException.ThrowIfNull(pbrEffect);
    }

    public InstancedGltfModelBatch(GraphicsDevice device, GltfModel model, IReadOnlyList<Matrix> transforms,
        Func<Effect> effectProvider, NovaDirectionalLight light, ImageBasedLighting environment,
        float chunkSize = 64f)
    {
        ArgumentNullException.ThrowIfNull(device);
        _model = model ?? throw new ArgumentNullException(nameof(model));
        ArgumentNullException.ThrowIfNull(transforms);
        ArgumentNullException.ThrowIfNull(effectProvider);
        ArgumentNullException.ThrowIfNull(light);
        ArgumentNullException.ThrowIfNull(environment);
        if (transforms.Count == 0) throw new ArgumentException("At least one transform is required.", nameof(transforms));
        if (!float.IsFinite(chunkSize) || chunkSize <= 0f) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        if (model.Instances.Count == 0) throw new ArgumentException("The model has no mesh instances.", nameof(model));
        for (var index = 0; index < model.Instances.Count; index++)
        {
            if (model.Primitives[model.Instances[index].PrimitiveIndex].IsSkinned)
                throw new ArgumentException(
                    "InstancedGltfModelBatch draws static meshes only; draw skinned models with GltfModelRenderer and a GltfSkeletonPose.",
                    nameof(model));
            _trianglesPerInstance += model.Primitives[model.Instances[index].PrimitiveIndex].Mesh.PrimitiveCount;
        }
        RequireTechnique(effectProvider(), LitTechniqueName, "PBR.fx");

        var localSphere = BoundingSphere.CreateFromBoundingBox(model.Bounds);
        var spheres = new BoundingSphere[transforms.Count];
        for (var index = 0; index < transforms.Count; index++)
        {
            var transform = transforms[index];
            ValidateTransform(transform, index);
            spheres[index] = localSphere.Transform(transform);
        }

        _chunks = new StaticInstanceChunks(spheres, chunkSize);
        _instances = new InstanceTransform[transforms.Count];
        for (var position = 0; position < _instances.Length; position++)
            _instances[position] = new InstanceTransform(transforms[_chunks.Order[position]]);
        _visible = new InstanceTransform[transforms.Count];
        _visiblePositions = new int[transforms.Count];

        _defaultMaterial = new PbrMaterial("glTF default instanced", effectProvider, light, environment,
            LitTechniqueName);
        _materials = new PbrMaterial[model.Materials.Count];
        for (var index = 0; index < _materials.Length; index++)
        {
            var material = model.Materials[index];
            _materials[index] = new PbrMaterial(
                string.IsNullOrWhiteSpace(material.Name) ? $"glTF material {index}" : material.Name,
                effectProvider, light, environment, LitTechniqueName)
            {
                Albedo = new Vector3(material.BaseColorFactor.X, material.BaseColorFactor.Y,
                    material.BaseColorFactor.Z),
                Metallic = material.MetallicFactor,
                Roughness = material.RoughnessFactor,
                BaseColorTexture = GetTexture(material.BaseColorTexture),
                NormalTexture = GetTexture(material.NormalTexture),
                NormalScale = material.NormalScale,
                MetallicRoughnessTexture = GetTexture(material.MetallicRoughnessTexture),
                OcclusionTexture = GetTexture(material.OcclusionTexture),
                OcclusionStrength = material.OcclusionStrength
            };
        }

        _instanceBuffer = new DynamicVertexBuffer(device, InstanceTransform.VertexDeclaration,
            transforms.Count, BufferUsage.WriteOnly);
        _singleSided = new RasterizerState { CullMode = CullMode.CullClockwiseFace };
    }

    public GltfModel Model => _model;
    public int InstanceCount => _instances.Length;
    public int ChunkCount => _chunks.ChunkCount;
    public float ChunkSize => _chunks.ChunkSize;

    /// <summary>World bounds of every placement.</summary>
    public BoundingBox Bounds => _chunks.Bounds;

    /// <summary>When false, <see cref="DrawShadows"/> draws nothing.</summary>
    public bool CastsShadows { get; set; } = true;

    /// <summary>Instances submitted by the last <see cref="Draw"/>.</summary>
    public int VisibleInstances { get; private set; }

    /// <summary>Instances submitted by the last <see cref="DrawShadows"/>.</summary>
    public int ShadowCasterInstances { get; private set; }

    public int DrawCallsLastFrame { get; private set; }
    public long TrianglesLastFrame { get; private set; }

    /// <summary>Draws visible placements with their glTF PBR materials (technique <c>PBRInstanced</c>).</summary>
    public void Draw(RenderContext context)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        var camera = context.Camera ?? throw new InvalidOperationException(
            "RenderContext.BeginFrame must be called before drawing.");
        DrawCallsLastFrame = 0;
        TrianglesLastFrame = 0;
        _frustum.Matrix = camera.ViewProjection;
        var count = CullAndUpload();
        VisibleInstances = count;
        if (count == 0) return;

        var device = context.GraphicsDevice;
        device.BlendState = BlendState.Opaque;
        device.DepthStencilState = DepthStencilState.Default;
        // Every material shares the provider's effect; leave its technique as found.
        var sharedEffect = _defaultMaterial.Effect;
        var previousTechnique = sharedEffect.CurrentTechnique;
        for (var index = 0; index < _model.Instances.Count; index++)
        {
            var instance = _model.Instances[index];
            var primitive = _model.Primitives[instance.PrimitiveIndex];
            device.RasterizerState = IsDoubleSided(primitive.MaterialIndex)
                ? RasterizerState.CullNone : _singleSided;
            var material = GetMaterial(primitive.MaterialIndex);
            material.Apply(context);
            material.ApplySurface(instance.World);
            var effect = material.Effect;
            var triangles = (long)primitive.Mesh.PrimitiveCount * count;
            foreach (var pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                DrawInstanced(device, primitive.Mesh, count);
                context.Statistics.RecordDraw(triangles, count);
                DrawCallsLastFrame++;
                TrianglesLastFrame += triangles;
            }
        }
        sharedEffect.CurrentTechnique = previousTechnique;
    }

    /// <summary>
    /// Writes cascade depth for the placements inside <paramref name="lightViewProjection"/>.
    /// Call between <c>CascadedShadowMap.BeginCascade</c> and <c>End</c> with the
    /// <c>InstancedShadow.fx</c> effect; the batch selects <c>InstancedModelShadow</c>
    /// and restores the effect's technique.
    /// </summary>
    public void DrawShadows(RenderContext context, Effect instancedShadowEffect, Matrix lightViewProjection)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(instancedShadowEffect);
        ShadowCasterInstances = 0;
        if (!CastsShadows) return;
        var technique = RequireTechnique(instancedShadowEffect, ShadowTechniqueName, "InstancedShadow.fx");
        _frustum.Matrix = lightViewProjection;
        var count = CullAndUpload();
        ShadowCasterInstances = count;
        if (count == 0) return;

        var device = context.GraphicsDevice;
        device.DepthStencilState = DepthStencilState.Default;
        var previousTechnique = instancedShadowEffect.CurrentTechnique;
        instancedShadowEffect.CurrentTechnique = technique;
        instancedShadowEffect.Parameters["LightViewProjection"]?.SetValue(lightViewProjection);
        var world = instancedShadowEffect.Parameters["World"] ?? throw new InvalidOperationException(
            "The instanced shadow effect does not declare the World parameter used by InstancedModelShadow.");
        for (var index = 0; index < _model.Instances.Count; index++)
        {
            var instance = _model.Instances[index];
            var primitive = _model.Primitives[instance.PrimitiveIndex];
            device.RasterizerState = IsDoubleSided(primitive.MaterialIndex)
                ? RasterizerState.CullNone : _singleSided;
            world.SetValue(instance.World);
            var triangles = (long)primitive.Mesh.PrimitiveCount * count;
            foreach (var pass in technique.Passes)
            {
                pass.Apply();
                DrawInstanced(device, primitive.Mesh, count);
                context.Statistics.RecordDraw(triangles, count, shadow: true);
            }
        }
        instancedShadowEffect.CurrentTechnique = previousTechnique;
    }

    private int CullAndUpload()
    {
        var count = _chunks.Cull(_frustum, _visiblePositions);
        if (count == 0) return 0;
        for (var index = 0; index < count; index++)
            _visible[index] = _instances[_visiblePositions[index]];
        _instanceBuffer.SetData(_visible, 0, count, SetDataOptions.Discard);
        return count;
    }

    private void DrawInstanced(GraphicsDevice device, Mesh mesh, int count)
    {
        _bindings[0] = new VertexBufferBinding(mesh.VertexBuffer);
        _bindings[1] = new VertexBufferBinding(_instanceBuffer, 0, 1);
        device.SetVertexBuffers(_bindings);
        device.Indices = mesh.IndexBuffer;
        device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, mesh.PrimitiveCount, count);
    }

    private bool IsDoubleSided(int? index) =>
        index is >= 0 && index < _model.Materials.Count && _model.Materials[index.Value].DoubleSided;

    private PbrMaterial GetMaterial(int? index) =>
        index is >= 0 && index < _materials.Length ? _materials[index.Value] : _defaultMaterial;

    private Texture2D? GetTexture(int? index) =>
        index is >= 0 && index < _model.Textures.Count ? _model.Textures[index.Value] : null;

    private static EffectTechnique RequireTechnique(Effect effect, string name, string shader)
    {
        ArgumentNullException.ThrowIfNull(effect);
        return effect.Techniques[name] ?? throw new InvalidOperationException(
            $"The effect has no '{name}' technique. Rebuild it from the {shader} shipped with this Nova3D version.");
    }

    private static void ValidateTransform(Matrix transform, int index)
    {
        if (!float.IsFinite(transform.M11) || !float.IsFinite(transform.M12) || !float.IsFinite(transform.M13) ||
            !float.IsFinite(transform.M21) || !float.IsFinite(transform.M22) || !float.IsFinite(transform.M23) ||
            !float.IsFinite(transform.M31) || !float.IsFinite(transform.M32) || !float.IsFinite(transform.M33) ||
            !float.IsFinite(transform.M41) || !float.IsFinite(transform.M42) || !float.IsFinite(transform.M43))
            throw new ArgumentException($"Transform {index} is not finite.", "transforms");
        if (transform.M14 != 0f || transform.M24 != 0f || transform.M34 != 0f || transform.M44 != 1f)
            throw new ArgumentException($"Transform {index} is not affine.", "transforms");
        var determinant =
            transform.M11 * (transform.M22 * transform.M33 - transform.M23 * transform.M32) -
            transform.M12 * (transform.M21 * transform.M33 - transform.M23 * transform.M31) +
            transform.M13 * (transform.M21 * transform.M32 - transform.M22 * transform.M31);
        // A mirrored placement would flip winding (wrong culling) and normals.
        if (!(determinant > 0f))
            throw new ArgumentException(
                $"Transform {index} is mirrored or degenerate (determinant {determinant}); instanced placements need positive scale.",
                "transforms");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _instanceBuffer.Dispose();
        _singleSided.Dispose();
        _disposed = true;
    }
}
