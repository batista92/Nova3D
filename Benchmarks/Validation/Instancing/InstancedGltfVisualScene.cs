using System.Globalization;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Production.Scenes;
using Nova3D.Production.Scenes.Assets;
using Nova3D.Production.Scenes.BuiltIns;
using Nova3D.Rendering;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Models;
using Nova3D.Rendering.Shadows;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Benchmarks.Validation.Instancing;

/// <summary>
/// Visual coverage for static glTF instancing with four-cascade shadows. A
/// scene document places 25 two-node huts (non-uniform node and placement scale,
/// a double-sided roof) on a glTF ground; <see cref="SceneModelBatchSet"/> turns
/// them into one <see cref="InstancedGltfModelBatch"/>. The capture also checks a
/// cast shadow on the ground, parity with the per-placement
/// <see cref="GltfModelRenderer"/> path and zero steady-state allocation.
/// </summary>
internal sealed class InstancedGltfVisualScene : IDisposable
{
    public const string HutAsset = "Models/hut.glb";
    public const string GroundAsset = "Models/ground.glb";
    private const int AllocationSampleStart = 30;

    private readonly InstancingFixtureDirectory _fixtures = new();
    private readonly GraphicsDevice _device;
    private readonly Effect _pbrEffect;
    private readonly Effect _shadowEffect;
    private readonly Effect _instancedShadowEffect;
    private readonly IblEnvironment _environment;
    private readonly RenderContext _context;
    private readonly CascadedShadowMap _shadows;
    private readonly SceneAssetCache<GltfModel> _cache;
    private readonly SceneInstance _scene;
    private readonly SceneModelComponent _ground;
    private readonly SceneModelComponent[] _huts;
    private readonly SceneModelBatchSet _batches;
    private readonly NovaDirectionalLight _light = new(
        Vector3.Normalize(new Vector3(-0.85f, -0.7f, -0.45f)), new Vector3(1f, 0.96f, 0.9f), 3.2f);
    private readonly Camera3D _camera = new()
    {
        Position = new Vector3(0f, 24f, 30f),
        Direction = Vector3.Normalize(new Vector3(0f, -24f, -30f)),
        NearPlane = 1f,
        FarPlane = 120f
    };
    private int _frame;

    public InstancedGltfVisualScene(GraphicsDevice device, Effect pbrEffect, Effect shadowEffect,
        Effect instancedShadowEffect)
    {
        _device = device;
        _pbrEffect = pbrEffect;
        _shadowEffect = shadowEffect;
        _instancedShadowEffect = instancedShadowEffect;
        WriteFixtures(_fixtures);
        _environment = new IblEnvironment(device);
        var ibl = new ImageBasedLighting(_environment.EnvironmentMap, _environment.IrradianceMap,
            _environment.PrefilteredMap, _environment.BrdfLut, _environment.PrefilterMipCount);
        _context = new RenderContext(device);
        _shadows = new CascadedShadowMap(device, 2048);

        var importer = new GltfImporter(device);
        _cache = new SceneAssetCache<GltfModel>((path, _) => importer.Load(path), model => model.Dispose());
        var resolver = new SceneAssetResolver(_fixtures.Root);
        var registry = new SceneComponentRegistry();
        registry.RegisterNova3DBuiltIns(SceneModelComponentDescriptor.CreateCached(resolver, _cache,
            model => new GltfModelRenderer(model, pbrEffect, _light, ibl)));
        var plan = SceneLoader.Prepare(BuildDocument(), registry, "instanced-gltf-csm.scene.json");
        _scene = new SceneInstantiator().Instantiate(plan);

        var models = _scene.GetComponents<SceneModelComponent>().ToArray();
        _ground = models.Single(model => model.Asset == GroundAsset);
        _huts = models.Where(model => model.Asset == HutAsset).ToArray();
        _batches = SceneModelBatchSet.Create(_huts,
            (model, transforms) => new InstancedGltfModelBatch(device, model, transforms, pbrEffect, _light, ibl,
                chunkSize: 12f));
    }

    public long MaxCascadeAllocation { get; private set; }
    public long MaxBatchAllocation { get; private set; }
    public int AllocationSamples { get; private set; }
    public int InstancedDraws { get; private set; }
    public int InstancedShadowDraws { get; private set; }

    public void Update() => _camera.SetViewport(_device.Viewport);

    /// <summary>Instanced path: this is the captured frame.</summary>
    public void Draw()
    {
        _frame++;
        _context.BeginFrame(_camera);
        var before = GC.GetAllocatedBytesForCurrentThread();
        _shadows.Update(_camera, _light);
        var afterUpdate = GC.GetAllocatedBytesForCurrentThread();
        long batchBytes = 0;
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
        {
            _shadows.BeginCascade(cascade);
            var start = GC.GetAllocatedBytesForCurrentThread();
            _batches.DrawShadows(_context, _instancedShadowEffect, _shadows.GetLightViewProjection(cascade));
            batchBytes += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        _shadows.End();

        _device.Clear(new Color(22, 28, 40));
        var beforeApply = GC.GetAllocatedBytesForCurrentThread();
        _shadows.Apply(_pbrEffect);
        var afterApply = GC.GetAllocatedBytesForCurrentThread();
        _ground.Draw(_context);
        var beforeLit = GC.GetAllocatedBytesForCurrentThread();
        _batches.Draw(_context);
        batchBytes += GC.GetAllocatedBytesForCurrentThread() - beforeLit;

        InstancedDraws = _context.Statistics.DrawCalls - _context.Statistics.ShadowDrawCalls - 1;
        InstancedShadowDraws = _context.Statistics.ShadowDrawCalls;
        if (_frame >= AllocationSampleStart)
        {
            MaxCascadeAllocation = Math.Max(MaxCascadeAllocation, afterUpdate - before + afterApply - beforeApply);
            MaxBatchAllocation = Math.Max(MaxBatchAllocation, batchBytes);
            AllocationSamples++;
        }
    }

    /// <summary>
    /// Renders the same frame through one <see cref="GltfModelRenderer"/> per
    /// placement (the pre-instancing path) into <paramref name="target"/>.
    /// Returns its lit and shadow draw counts.
    /// </summary>
    public (int Draws, int ShadowDraws) DrawReference(RenderTarget2D target)
    {
        _context.BeginFrame(_camera);
        _shadows.Update(_camera, _light);
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
        {
            _shadows.BeginCascade(cascade);
            var lightViewProjection = _shadows.GetLightViewProjection(cascade);
            foreach (var hut in _huts) hut.DrawShadows(_context, _shadowEffect, lightViewProjection);
        }
        _shadows.End();
        _device.SetRenderTarget(target);
        _device.Clear(new Color(22, 28, 40));
        _shadows.Apply(_pbrEffect);
        _ground.Draw(_context);
        foreach (var hut in _huts) hut.Draw(_context);
        _device.SetRenderTarget(null);
        var statistics = _context.Statistics;
        return (statistics.DrawCalls - statistics.ShadowDrawCalls - 1, statistics.ShadowDrawCalls);
    }

    /// <summary>
    /// Ground points for the shadow-presence probe, verified analytically against
    /// every hut box: the shadowed window is fully occluded toward the sun, the lit
    /// window is fully unoccluded, and both are visible from the camera.
    /// </summary>
    public ShadowProbePoints GetShadowProbePoints(Viewport viewport)
    {
        var occluders = BuildOccluders();
        var towardLight = -_light.Direction;
        // Near the top of the middle hut's body, projected along the light onto open ground.
        var middle = _huts[_huts.Length / 2].Transform;
        var inside = Vector3.Transform(new Vector3(0f, 1.5f, 0f), middle);
        var shadowed = inside + _light.Direction * (-inside.Y / _light.Direction.Y);
        if (!AllOccluded(occluders, shadowed, towardLight))
            throw new InvalidOperationException($"Shadow probe point {shadowed} is not fully inside a cast shadow.");
        Vector3? lit = null;
        foreach (var distance in new[] { 3.5f, 3f, 4f, 2.5f })
        foreach (var angle in new[] { 90f, -90f, 180f, 135f, -135f })
        {
            var horizontal = Vector3.Normalize(new Vector3(towardLight.X, 0f, towardLight.Z));
            var direction = Vector3.Transform(horizontal, Matrix.CreateRotationY(MathHelper.ToRadians(angle)));
            var candidate = shadowed + direction * distance;
            if (lit is null && NoneOccluded(occluders, candidate, towardLight) && VisibleFromCamera(occluders, candidate))
                lit = candidate;
        }
        if (lit is null) throw new InvalidOperationException("No unshadowed, visible ground point near the probe.");
        if (!VisibleFromCamera(occluders, shadowed))
            throw new InvalidOperationException($"Shadow probe point {shadowed} is hidden from the capture camera.");

        var shadowedScreen = viewport.Project(shadowed, _camera.Projection, _camera.View, Matrix.Identity);
        var litScreen = viewport.Project(lit.Value, _camera.Projection, _camera.View, Matrix.Identity);
        return new ShadowProbePoints(new Vector2(shadowedScreen.X, shadowedScreen.Y),
            new Vector2(litScreen.X, litScreen.Y));
    }

    private static readonly Vector3[] JitterOffsets =
    {
        Vector3.Zero, new(0.3f, 0f, 0f), new(-0.3f, 0f, 0f), new(0f, 0f, 0.3f), new(0f, 0f, -0.3f)
    };

    private static bool AllOccluded(List<(Matrix Inverse, BoundingBox Box)> occluders, Vector3 point, Vector3 towardLight) =>
        JitterOffsets.All(offset => Hits(occluders, point + offset, towardLight, float.PositiveInfinity));

    private static bool NoneOccluded(List<(Matrix Inverse, BoundingBox Box)> occluders, Vector3 point, Vector3 towardLight) =>
        JitterOffsets.All(offset => !Hits(occluders, point + offset, towardLight, float.PositiveInfinity));

    private bool VisibleFromCamera(List<(Matrix Inverse, BoundingBox Box)> occluders, Vector3 point) =>
        JitterOffsets.All(offset => !Hits(occluders, _camera.Position, point + offset - _camera.Position, 0.999f));

    private List<(Matrix Inverse, BoundingBox Box)> BuildOccluders()
    {
        var occluders = new List<(Matrix, BoundingBox)>();
        foreach (var hut in _huts)
        foreach (var instance in hut.Model.Instances)
            occluders.Add((Matrix.Invert(instance.World * hut.Transform),
                hut.Model.Primitives[instance.PrimitiveIndex].Bounds));
        return occluders;
    }

    /// <summary>Ray origin + t * direction, t in (0, maxT], against every occluder box in its local space.</summary>
    private static bool Hits(List<(Matrix Inverse, BoundingBox Box)> occluders, Vector3 origin, Vector3 direction, float maxT)
    {
        foreach (var (inverse, box) in occluders)
        {
            var localOrigin = Vector3.Transform(origin, inverse);
            var localDirection = Vector3.TransformNormal(direction, inverse);
            var ray = new Ray(localOrigin, localDirection);
            var hit = ray.Intersects(box);
            if (hit is > 0.0001f && hit <= maxT) return true;
        }
        return false;
    }

    private static SceneDocument BuildDocument()
    {
        var nodes = new List<SceneNodeDocument>
        {
            Node("ground", Vector3.Zero, Vector3.Zero, Vector3.One, GroundAsset, castShadows: false)
        };
        for (var row = 0; row < 5; row++)
        for (var column = 0; column < 5; column++)
        {
            var index = row * 5 + column;
            var position = new Vector3((column - 2) * 7f, 0f, (row - 2) * 7f);
            var middle = index == 12;
            var yaw = middle ? 0f : index * 23f;
            var scale = middle ? Vector3.One
                : index % 3 == 0 ? new Vector3(1.25f, 1f, 0.8f)
                : new Vector3(0.8f + index % 4 * 0.12f);
            nodes.Add(Node($"hut-{index:D2}", position, new Vector3(0f, yaw, 0f), scale, HutAsset, castShadows: true));
        }
        return new SceneDocument(SceneDocument.FormatName, SceneDocument.CurrentVersion, "Instanced glTF CSM", nodes);

        static SceneNodeDocument Node(string id, Vector3 position, Vector3 rotation, Vector3 scale, string asset,
            bool castShadows)
        {
            using var properties = JsonDocument.Parse(string.Format(CultureInfo.InvariantCulture,
                "{{\"asset\":\"{0}\",\"castShadows\":{1}}}", asset, castShadows ? "true" : "false"));
            return new SceneNodeDocument(id, id, null, new SceneTransformDocument(position, rotation, scale),
                [new SceneComponentDocument("visual", SceneModelComponentDescriptor.ComponentType,
                    properties.RootElement.Clone())]);
        }
    }

    private static void WriteFixtures(InstancingFixtureDirectory fixtures)
    {
        LowPolyGlbWriter.Write(fixtures.ModelPath("hut.glb"),
            new[]
            {
                new LowPolyMaterial("Hut wall", new Vector4(0.78f, 0.62f, 0.42f, 1f), 0f, 0.8f),
                new LowPolyMaterial("Hut roof", new Vector4(0.62f, 0.12f, 0.08f, 1f), 0.1f, 0.55f, DoubleSided: true)
            },
            new[]
            {
                new LowPolyNode("Body", LowPolyMesh.Box(new Vector3(-1f, 0f, -1f), new Vector3(1f, 1.6f, 1f)), 0,
                    Vector3.Zero, Quaternion.Identity, new Vector3(1.3f, 1f, 0.9f)),
                new LowPolyNode("Roof", LowPolyMesh.Pyramid(1.6f, 0f, 1.2f), 1,
                    new Vector3(0f, 1.6f, 0f), Quaternion.CreateFromAxisAngle(Vector3.Up, MathHelper.PiOver4),
                    Vector3.One)
            });
        LowPolyGlbWriter.Write(fixtures.ModelPath("ground.glb"),
            new[] { new LowPolyMaterial("Ground", new Vector4(0.34f, 0.36f, 0.33f, 1f), 0f, 0.9f) },
            new[]
            {
                new LowPolyNode("Ground", LowPolyMesh.Box(new Vector3(-30f, -0.2f, -30f), new Vector3(30f, 0f, 30f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
    }

    public void Dispose()
    {
        _batches.Dispose();
        _scene.Dispose();
        _cache.Dispose();
        _shadows.Dispose();
        _environment.Dispose();
        _fixtures.Dispose();
    }
}
