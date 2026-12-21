using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Benchmarks.Validation.Instancing;
using Nova3D.Benchmarks.Validation.Terrain;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering;
using Nova3D.Rendering.Atmosphere;
using Nova3D.Rendering.Instancing;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Materials;
using Nova3D.Rendering.Models;
using Nova3D.Rendering.Particles;
using Nova3D.Rendering.PostProcessing;
using Nova3D.Rendering.Shadows;
using Nova3D.Rendering.Transparency;
using Nova3D.Rendering.Water;
using Nova3D.World.Terrain;
using Nova3D.World.Vegetation;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;
using TerrainVertex = Nova3D.World.Terrain.TerrainVertex;

namespace Nova3D.Benchmarks.Validation.Atmosphere;

/// <summary>A shader family covered by the fog probes, with one near and one far surface point.</summary>
internal readonly record struct FogProbeTarget(string Family, Vector3 Near, Vector3 Far);

/// <summary>Result of <see cref="AtmosphereVisualScene.ProbeWavePhase"/>: wave phase rates seen by the shader.</summary>
internal readonly record struct WavePhaseProbeResult(bool Passed, float MinRate, float MaxRate, float WorstExcess,
    float WorstTime, float FinalPhase, long Allocated);

/// <summary>
/// Visual coverage for M5c (F8, F17, F18, F19): scene fog on every forward
/// shader family (PBR, PBRInstanced, LargeTerrain, Vegetation, Water and both
/// particle blend modes), colour grading in the post pipeline, a sky-gradient
/// IBL from <see cref="ImageBasedLighting.CreateGradient"/> with runtime
/// intensity/tint, and storm water parameters. Each family has a near object
/// (inside the fog-free zone of the probe's linear fog) and a far one (past the
/// fog end), so probes can check both ends. Fixed seeds and fixed steps make
/// frame 61 deterministic.
/// </summary>
internal sealed class AtmosphereVisualScene : IDisposable
{
    private const float Step = 1f / 60f;
    private const int AllocationSampleStart = 30;

    /// <summary>Linear fog used by the convergence probe: nothing before 120 units, opaque after 400.</summary>
    public const float ProbeFogStart = 120f;
    public const float ProbeFogEnd = 400f;
    public static readonly Vector3 FogColor = new(0.2f, 0.23f, 0.26f);

    /// <summary>Surface points on each family's near and far object (front faces, burst centres).</summary>
    public static readonly FogProbeTarget[] Targets =
    {
        new("PBR", new Vector3(-8f, 3f, 11.05f), new Vector3(-110f, 40f, -539.5f)),
        new("PBRInstanced", new Vector3(8f, 2.5f, 6.05f), new Vector3(40f, 50f, -579.5f)),
        new("LargeTerrain", new Vector3(-31f, TerrainHeight(-31f, -40f), -40f),
            new Vector3(-215f, TerrainHeight(-215f, -560f), -560f)),
        new("Vegetation", new Vector3(-18f, 3.2f, -20f), new Vector3(-40f, 22f, -600f)),
        new("Water", new Vector3(30f, 0.3f, -40f), new Vector3(260f, 0.3f, -480f)),
        new("Particles", new Vector3(14f, 4f, -15f), new Vector3(115f, 40f, -600f))
    };

    /// <summary>Front face of the far PBR pillar, low and high, for the height-fog probe.</summary>
    public static readonly Vector3 HeightProbeLow = new(-110f, 12f, -539.5f);
    public static readonly Vector3 HeightProbeHigh = new(-110f, 108f, -539.5f);

    private readonly InstancingFixtureDirectory _fixtures = new();
    private readonly GraphicsDevice _device;
    private readonly Effect _pbrEffect;
    private readonly Effect _shadowEffect;
    private readonly Effect _instancedShadowEffect;
    private readonly Effect _terrainEffect;
    private readonly Effect _vegetationEffect;
    private readonly RenderContext _context;
    private readonly CascadedShadowMap _shadows;
    private readonly HdrPostProcessPipeline _post;
    private readonly ImageBasedLighting _ibl;
    private readonly GltfModel _groundModel;
    private readonly GltfModel _pillarModel;
    private readonly GltfModel _towerModel;
    private readonly GltfModelRenderer _ground;
    private readonly GltfModelRenderer _pillars;
    private readonly InstancedGltfModelBatch _towers;
    private readonly TerrainMaterialTextures _terrainTextures;
    private readonly TerrainMaterial _terrainMaterial;
    private readonly Mesh _terrainMesh;
    private readonly Mesh _treeMesh;
    private readonly VertexBuffer _treeInstances;
    private readonly VertexBufferBinding[] _treeBindings = new VertexBufferBinding[2];
    private readonly ForwardLitMaterial _treeMaterial;
    private readonly WaterRenderer _water;
    private readonly Effect _waterEffect;
    private readonly ParticleRenderer _particles;
    private readonly ParticleMaterial _additive = new(TransparentBlendMode.Additive);
    private readonly ParticleMaterial _smokeMaterial = new(TransparentBlendMode.PremultipliedAlpha);
    // Far bursts use larger sprites so they stay visible without fog.
    private readonly ParticleEmitter _fire = new(Fire(2.5f, 1.5f), 256, 31);
    private readonly ParticleEmitter _farFire = new(Fire(40f, 24f), 256, 33);
    private readonly ParticleEmitter _smoke = new(Smoke(4f, 2f), 256, 32);
    private readonly ParticleEmitter _farSmoke = new(Smoke(60f, 30f), 256, 34);
    private readonly Texture2D _identityLut;
    private readonly NovaDirectionalLight _light = new(
        Vector3.Normalize(new Vector3(-0.45f, -0.75f, -0.5f)), new Vector3(1f, 0.95f, 0.88f), 2.2f);
    private readonly Camera3D _camera = new()
    {
        Position = new Vector3(0f, 8f, 40f),
        Direction = Vector3.Normalize(new Vector3(0f, 6f, -200f) - new Vector3(0f, 8f, 40f)),
        NearPlane = 0.5f,
        FarPlane = 1400f
    };
    private int _frame;

    public AtmosphereVisualScene(GraphicsDevice device, Effect pbrEffect, Effect shadowEffect,
        Effect instancedShadowEffect, Effect terrainEffect, Effect vegetationEffect, Effect waterEffect,
        Effect postEffect, Effect particleEffect)
    {
        _device = device;
        _pbrEffect = pbrEffect;
        _shadowEffect = shadowEffect;
        _instancedShadowEffect = instancedShadowEffect;
        _terrainEffect = terrainEffect;
        _vegetationEffect = vegetationEffect;
        _context = new RenderContext(device);
        _shadows = new CascadedShadowMap(device, 2048);
        _post = new HdrPostProcessPipeline(device, postEffect);
        // F8: the package factory bakes every IBL texture from three sky colours.
        _ibl = ImageBasedLighting.CreateGradient(device,
            zenith: new Vector3(0.32f, 0.4f, 0.55f), horizon: new Vector3(0.5f, 0.52f, 0.54f),
            ground: new Vector3(0.14f, 0.12f, 0.1f));
        _identityLut = ColorGrading.CreateIdentityLut(device);
        // MonoGame ignores HLSL initialisers, so every new parameter is encoded so
        // that its load-time value (0) is the default. Read before any material
        // binds the effects: this is what a manually driven effect uses.
        UnboundParameterMissing = null;
        UnboundParameterMaxAbs = 0f;
        ReadUnbound(pbrEffect, "EnvironmentScaleDelta");
        ReadUnbound(pbrEffect, SceneFog.DistanceParameter);
        ReadUnbound(terrainEffect, SceneFog.DistanceParameter);
        ReadUnbound(vegetationEffect, SceneFog.DistanceParameter);
        ReadUnbound(particleEffect, SceneFog.DistanceParameter);
        ReadUnbound(waterEffect, SceneFog.DistanceParameter);
        ReadUnbound(waterEffect, "ShallowColorDelta");
        ReadUnbound(waterEffect, "DeepColorDelta");
        ReadUnbound(waterEffect, "SkyColorDelta");
        ReadUnbound(waterEffect, "WaveDelta");
        ReadUnbound(waterEffect, "WaterSurface");

        WriteFixtures();
        var importer = new GltfImporter(device);
        _groundModel = importer.Load(_fixtures.ModelPath("ground.glb"));
        _pillarModel = importer.Load(_fixtures.ModelPath("pillars.glb"));
        _towerModel = importer.Load(_fixtures.ModelPath("tower.glb"));
        _ground = new GltfModelRenderer(_groundModel, pbrEffect, _light, _ibl);
        _pillars = new GltfModelRenderer(_pillarModel, pbrEffect, _light, _ibl);
        _towers = new InstancedGltfModelBatch(device, _towerModel,
            new[]
            {
                Matrix.CreateTranslation(8f, 0f, 5f),
                Matrix.CreateScale(20f) * Matrix.CreateTranslation(40f, 0f, -600f)
            }, pbrEffect, _light, _ibl);

        _terrainTextures = new TerrainMaterialTextures(device);
        _terrainMaterial = new TerrainMaterial("atmosphere-terrain", terrainEffect, _light,
            new TerrainLayerSet(new[]
            {
                new TerrainLayer("Grass", _terrainTextures.AlbedoHeightMaps[0], _terrainTextures.NormalAoRoughnessMaps[0]),
                new TerrainLayer("Dirt", _terrainTextures.AlbedoHeightMaps[1], _terrainTextures.NormalAoRoughnessMaps[1]),
                new TerrainLayer("Rock", _terrainTextures.AlbedoHeightMaps[2], _terrainTextures.NormalAoRoughnessMaps[2]),
                new TerrainLayer("Sand", _terrainTextures.AlbedoHeightMaps[3], _terrainTextures.NormalAoRoughnessMaps[3])
            }));
        _terrainMesh = CreateTerrain(device);

        _treeMesh = ConiferMeshFactory.Create(device, 8, 3);
        var trees = new[]
        {
            new InstanceTransform(Matrix.CreateScale(2f) * Matrix.CreateTranslation(-18f, 0f, -20f)),
            new InstanceTransform(Matrix.CreateScale(1.6f) * Matrix.CreateTranslation(-24f, 0f, -36f)),
            new InstanceTransform(Matrix.CreateScale(14f) * Matrix.CreateTranslation(-40f, 0f, -600f))
        };
        _treeInstances = new VertexBuffer(device, InstanceTransform.VertexDeclaration, trees.Length, BufferUsage.WriteOnly);
        _treeInstances.SetData(trees);
        _treeBindings[0] = new VertexBufferBinding(_treeMesh.VertexBuffer);
        _treeBindings[1] = new VertexBufferBinding(_treeInstances, 0, 1);
        _treeMaterial = new ForwardLitMaterial("atmosphere-trees", vegetationEffect, _light.Direction);

        _waterEffect = waterEffect;
        _water = new WaterRenderer(CreateWater(device), new WaterMaterial("atmosphere-water", waterEffect, _light));
        _particles = new ParticleRenderer(device, particleEffect, 1024);
        _fire.Burst(new Vector3(14f, 4f, -15f), 30);
        _farFire.Burst(new Vector3(115f, 40f, -600f), 30);
        _smoke.Burst(new Vector3(17f, 5f, -18f), 24);
        _farSmoke.Burst(new Vector3(125f, 45f, -610f), 24);
    }

    public RenderContext Context => _context;
    public SceneFog Fog => _context.Fog;
    public HdrPostProcessPipeline Post => _post;
    public ImageBasedLighting Ibl => _ibl;
    public WaterAppearance Water => _water.Material.Appearance;
    public Texture2D IdentityLut => _identityLut;
    public long MaxAllocation { get; private set; }
    public int AllocationSamples { get; private set; }
    /// <summary>Largest |component| of the new parameters at load (must be 0 = default).</summary>
    public float UnboundParameterMaxAbs { get; private set; }

    /// <summary>First expected parameter missing from a compiled effect, or null.</summary>
    public string? UnboundParameterMissing { get; private set; }

    private void ReadUnbound(Effect effect, string name)
    {
        var parameter = effect.Parameters[name];
        if (parameter is null)
        {
            UnboundParameterMissing ??= name;
            return;
        }

        var value = parameter.ColumnCount switch
        {
            3 => new Vector4(parameter.GetValueVector3(), 0f),
            4 => parameter.GetValueVector4(),
            _ => new Vector4(parameter.GetValueSingle(), 0f, 0f, 0f)
        };
        var max = MathF.Max(MathF.Max(MathF.Abs(value.X), MathF.Abs(value.Y)), MathF.Max(MathF.Abs(value.Z), MathF.Abs(value.W)));
        UnboundParameterMaxAbs = MathF.Max(UnboundParameterMaxAbs, max);
    }

    public void Update() => _camera.SetViewport(_device.Viewport);

    /// <summary>
    /// The captured storm look: exponential height fog, a cool desaturated grade,
    /// dimmed blue-tinted ambient and rough, darker water.
    /// </summary>
    public void ApplyStormLook()
    {
        Fog.Reset();
        Fog.SetExponential(FogColor, 0.0065f);
        Fog.SetHeight(baseHeight: 0f, falloff: 0.025f);
        var grading = _post.Grading;
        grading.Reset();
        grading.ExposureStops = -0.2f;
        grading.Saturation = 0.72f;
        grading.Contrast = 1.12f;
        grading.Tint = new Vector3(0.94f, 0.98f, 1.05f);
        grading.Lift = new Vector3(0.01f, 0.012f, 0.02f);
        grading.Gain = new Vector3(0.96f, 0.98f, 1f);
        _ibl.Intensity = 0.6f;
        _ibl.Tint = new Vector3(0.85f, 0.92f, 1.1f);
        var water = Water;
        water.Reset();
        water.ShallowColor = new Vector3(0.05f, 0.16f, 0.19f);
        water.DeepColor = new Vector3(0.01f, 0.06f, 0.08f);
        water.SkyColor = new Vector3(0.3f, 0.34f, 0.38f);
        water.WaveAmplitude = 1.8f;
        water.WaveFrequency = 1.4f;
        water.WaveSpeed = 2f;
        water.Chop = 1.2f;
        water.Roughness = 0.45f;
        water.Opacity = 0.9f;
    }

    /// <summary>Everything off/identity: no fog, identity grade, IBL scale 1, default water.</summary>
    public void ApplyNeutral()
    {
        Fog.Reset();
        _post.Grading.Reset();
        _post.ForceGradedComposite = false;
        _ibl.Intensity = 1f;
        _ibl.Tint = Vector3.One;
        Water.Reset();
    }

    /// <summary>Captured path: one fixed simulation step, the storm look with a little per-frame animation, then render.</summary>
    public void Draw()
    {
        _frame++;
        var before = GC.GetAllocatedBytesForCurrentThread();
        ApplyStormLook();
        // Animate every runtime parameter (as a storm and lightning would) to
        // prove that changes allocate nothing; frame 61 lands on fixed values.
        var wave = MathF.Sin(_frame * 0.37f);
        Fog.Density = 0.0065f + 0.0005f * wave * (_frame == 61 ? 0f : 1f);
        _ibl.Intensity = _frame == 61 ? 0.6f : 0.6f + 0.4f * MathF.Max(wave, 0f);
        _post.Grading.Saturation = _frame == 61 ? 0.72f : 0.72f + 0.05f * wave;
        Water.Chop = _frame == 61 ? 1.2f : 1.2f + 0.2f * wave;
        _fire.Update(Step * 0.05f);
        _farFire.Update(Step * 0.05f);
        _smoke.Update(Step * 0.05f);
        _farSmoke.Update(Step * 0.05f);
        Render(_frame * Step);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (_frame >= AllocationSampleStart)
        {
            MaxAllocation = Math.Max(MaxAllocation, bytes);
            AllocationSamples++;
            for (var index = 0; index < _sectionMax.Length; index++)
                _sectionMax[index] = Math.Max(_sectionMax[index], _sectionBytes[index]);
        }
    }

    /// <summary>Re-renders the current simulation state with the current settings.</summary>
    public void Render() => Render(61 * Step);

    /// <summary>
    /// F25: drives a fresh <see cref="WaterMaterial"/> through a game-like 60 Hz
    /// clock (Tracer Coast's storm: constant speed 1 until 220 s, a 1 -> 2 ramp over
    /// 25 s, then a 2 -> 0.5 drop over 10 s) and reads back what the shader sees.
    /// The rc.1 <c>Water.fx</c> animates with <c>Time * (1 + WaveDelta.z)</c>; the 0.4
    /// and 0.5 shaders with <c>Time</c>, which is the same value whenever z is 0 (as
    /// the 0.5 material binds it). The effective phase is computed from the bound
    /// values that way, so the probe judges the rc.1 and the fixed material alike. The
    /// phase must advance at the current speed: its rate per step stays between the
    /// speeds at both ends of the step (rc.1 raced at about 10x, then ran backwards).
    /// </summary>
    public WavePhaseProbeResult ProbeWavePhase()
    {
        var material = new WaterMaterial("phase-probe", _waterEffect, _light);
        var time = _waterEffect.Parameters["Time"];
        var delta = _waterEffect.Parameters["WaveDelta"];
        const float dt = 1f / 60f;
        const int frames = 290 * 60;
        var previousPhase = 0f;
        var previousSpeed = 1f;
        var worstExcess = 0f;
        var minRate = float.MaxValue;
        var maxRate = float.MinValue;
        var worstTime = 0f;
        long allocated = 0;
        for (var frame = 0; frame <= frames; frame++)
        {
            var seconds = frame * dt;
            var speed = seconds < 220f ? 1f
                : seconds < 245f ? 1f + (seconds - 220f) / 25f
                : seconds < 260f ? 2f
                : seconds < 270f ? 2f - 1.5f * (seconds - 260f) / 10f
                : 0.5f;
            var before = GC.GetAllocatedBytesForCurrentThread();
            material.Appearance.WaveSpeed = speed;
            material.Time = seconds;
            material.Apply(_context);
            if (frame > 60) allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            var phase = time.GetValueSingle() * (1f + delta.GetValueVector4().Z);
            if (frame > 0)
            {
                var rate = (phase - previousPhase) / dt;
                minRate = MathF.Min(minRate, rate);
                maxRate = MathF.Max(maxRate, rate);
                // Float time at 290 s has a 3e-5 s step; allow 0.02 of rate noise.
                var excess = MathF.Max(rate - MathF.Max(speed, previousSpeed), MathF.Min(speed, previousSpeed) - rate);
                if (excess > worstExcess)
                {
                    worstExcess = excess;
                    worstTime = seconds;
                }
            }
            previousPhase = phase;
            previousSpeed = speed;
        }
        var passed = worstExcess <= 0.02f && allocated == 0;
        return new WavePhaseProbeResult(passed, minRate, maxRate, worstExcess, worstTime, previousPhase, allocated);
    }

    /// <summary>Viewport pixel of a world point and whether it lies in front of the camera.</summary>
    public (Vector2 Screen, bool Visible) Project(Vector3 world, Viewport viewport)
    {
        var projected = viewport.Project(world, _camera.Projection, _camera.View, Matrix.Identity);
        var visible = projected.Z is > 0f and < 1f && projected.X >= 2f && projected.Y >= 2f &&
                      projected.X < viewport.Width - 2 && projected.Y < viewport.Height - 2;
        return (new Vector2(projected.X, projected.Y), visible);
    }

    public Vector3 CameraPosition => _camera.Position;

    /// <summary>Largest per-frame allocation of each render section over the sampled frames.</summary>
    public string AllocationBreakdown
    {
        get
        {
            var parts = new string[SectionNames.Length];
            for (var index = 0; index < parts.Length; index++) parts[index] = $"{SectionNames[index]} {_sectionMax[index]}";
            return string.Join(", ", parts);
        }
    }

    private static readonly string[] SectionNames =
        { "shadows", "pbr", "instanced", "terrain", "vegetation", "water", "particles", "post" };
    private readonly long[] _sectionBytes = new long[8];
    private readonly long[] _sectionMax = new long[8];
    private long _sectionMark;

    private void Mark(int section)
    {
        var now = GC.GetAllocatedBytesForCurrentThread();
        _sectionBytes[section] = now - _sectionMark;
        _sectionMark = now;
    }

    /// <summary>
    /// F27 reference: the same frame drawn straight into <paramref name="target"/>
    /// (display colour, what the forward shaders write) without the post pipeline,
    /// so a composite can be compared with its own input.
    /// </summary>
    public void RenderWithoutPost(RenderTarget2D target)
    {
        ArgumentNullException.ThrowIfNull(target);
        Render(61 * Step, target);
        _device.SetRenderTarget(null);
    }

    private void Render(float time, RenderTarget2D? directTarget = null)
    {
        _sectionMark = GC.GetAllocatedBytesForCurrentThread();
        _camera.SetViewport(_device.Viewport);
        _context.BeginFrame(_camera);
        _shadows.Update(_camera, _light);
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
        {
            _shadows.BeginCascade(cascade);
            var lightViewProjection = _shadows.GetLightViewProjection(cascade);
            _pillars.DrawShadows(_context, _shadowEffect, lightViewProjection);
            _towers.DrawShadows(_context, _instancedShadowEffect, lightViewProjection);
        }
        _shadows.End();
        Mark(0);

        // The background matches fully fogged geometry.
        if (directTarget is null)
            _post.BeginScene(Fog.DisplayColor);
        else
        {
            _device.SetRenderTarget(directTarget);
            _device.Clear(Fog.DisplayColor);
        }
        _device.BlendState = BlendState.Opaque;
        _device.DepthStencilState = DepthStencilState.Default;
        _shadows.Apply(_pbrEffect);
        _ground.Draw(_context);
        _pillars.Draw(_context);
        Mark(1);
        _towers.Draw(_context);
        Mark(2);

        _device.BlendState = BlendState.Opaque;
        _device.DepthStencilState = DepthStencilState.Default;
        _device.RasterizerState = RasterizerState.CullNone;
        _terrainMaterial.Apply(_context);
        _shadows.Apply(_terrainEffect);
        _terrainMesh.Bind(_device);
        foreach (var pass in _terrainEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _terrainMesh.PrimitiveCount);
            _context.Statistics.RecordDraw(_terrainMesh.PrimitiveCount);
        }
        Mark(3);

        _shadows.Apply(_vegetationEffect);
        _treeMaterial.Apply(_context);
        _device.SetVertexBuffers(_treeBindings);
        _device.Indices = _treeMesh.IndexBuffer;
        foreach (var pass in _vegetationEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawInstancedPrimitives(PrimitiveType.TriangleList, 0, 0, _treeMesh.PrimitiveCount, 3);
            _context.Statistics.RecordDraw(_treeMesh.PrimitiveCount * 3L, 3);
        }
        Mark(4);

        _water.Draw(_context, time);
        Mark(5);
        _particles.Begin(_context, _smokeMaterial);
        _particles.Add(_smoke);
        _particles.Add(_farSmoke);
        _particles.End();
        _particles.Begin(_context, _additive);
        _particles.Add(_fire);
        _particles.Add(_farFire);
        _particles.End();
        Mark(6);
        if (directTarget is null)
            _post.EndScene(_context.Statistics);
        Mark(7);
    }

    private static ParticleEffectDescription Fire(float size, float spread) => new()
    {
        Name = "atmosphere-fire",
        Lifetime = new ParticleRange(1000f, 1000f),
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(spread),
        SpreadDegrees = 180f,
        Speed = new ParticleRange(0f, 0.5f),
        Size = ParticleCurve.Constant(size),
        Color = ParticleGradient.Constant(new Color(255, 150, 60, 255))
    };

    private static ParticleEffectDescription Smoke(float size, float spread) => new()
    {
        Name = "atmosphere-smoke",
        Lifetime = new ParticleRange(1000f, 1000f),
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(spread),
        SpreadDegrees = 180f,
        Speed = new ParticleRange(0f, 0.3f),
        Size = ParticleCurve.Constant(size),
        Color = ParticleGradient.Constant(new Color(40, 38, 36, 235))
    };

    private void WriteFixtures()
    {
        LowPolyGlbWriter.Write(_fixtures.ModelPath("ground.glb"),
            new[] { new LowPolyMaterial("Ground", new Vector4(0.36f, 0.33f, 0.28f, 1f), 0f, 0.95f) },
            new[]
            {
                new LowPolyNode("Ground", LowPolyMesh.Box(new Vector3(-400f, -1f, -1000f), new Vector3(400f, 0f, 60f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
        LowPolyGlbWriter.Write(_fixtures.ModelPath("pillars.glb"),
            new[] { new LowPolyMaterial("Brick", new Vector4(0.62f, 0.22f, 0.12f, 1f), 0f, 0.7f) },
            new[]
            {
                new LowPolyNode("NearPillar", LowPolyMesh.Box(new Vector3(-1f, 0f, -1f), new Vector3(1f, 6f, 1f)), 0,
                    new Vector3(-8f, 0f, 10f), Quaternion.Identity, Vector3.One),
                new LowPolyNode("FarPillar", LowPolyMesh.Box(new Vector3(-20f, 0f, -20f), new Vector3(20f, 120f, 20f)), 0,
                    new Vector3(-110f, 0f, -560f), Quaternion.Identity, Vector3.One)
            });
        LowPolyGlbWriter.Write(_fixtures.ModelPath("tower.glb"),
            new[]
            {
                new LowPolyMaterial("Steel", new Vector4(0.75f, 0.7f, 0.35f, 1f), 0.6f, 0.4f),
                new LowPolyMaterial("Roof", new Vector4(0.2f, 0.45f, 0.25f, 1f), 0f, 0.8f)
            },
            new[]
            {
                new LowPolyNode("Body", LowPolyMesh.Box(new Vector3(-1f, 0f, -1f), new Vector3(1f, 5f, 1f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One),
                new LowPolyNode("Roof", LowPolyMesh.Pyramid(1.4f, 5f, 6.5f), 1,
                    Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
    }

    /// <summary>
    /// LargeTerrain strip on the left: flat near the camera, rising into a ridge
    /// facing the camera beyond 450 units.
    /// </summary>
    private static Mesh CreateTerrain(GraphicsDevice device)
    {
        const int segments = 96;
        const float minX = -300f, maxX = -26f, minZ = -720f, maxZ = 36f;
        var vertices = new TerrainVertex[(segments + 1) * (segments + 1)];
        for (var row = 0; row <= segments; row++)
        for (var column = 0; column <= segments; column++)
        {
            var x = MathHelper.Lerp(minX, maxX, column / (float)segments);
            var z = MathHelper.Lerp(minZ, maxZ, row / (float)segments);
            var position = new Vector3(x, TerrainHeight(x, z), z);
            const float e = 0.5f;
            var normal = Vector3.Normalize(new Vector3(
                TerrainHeight(x - e, z) - TerrainHeight(x + e, z), 2f * e,
                TerrainHeight(x, z - e) - TerrainHeight(x, z + e)));
            vertices[row * (segments + 1) + column] = new TerrainVertex(position, normal, Color.White);
        }
        var indices = new int[segments * segments * 6];
        var index = 0;
        for (var row = 0; row < segments; row++)
        for (var column = 0; column < segments; column++)
        {
            var a = row * (segments + 1) + column;
            var b = a + 1;
            var c = a + segments + 1;
            var d = c + 1;
            indices[index++] = a; indices[index++] = c; indices[index++] = b;
            indices[index++] = b; indices[index++] = c; indices[index++] = d;
        }
        return Mesh.Create(device, vertices, indices);
    }

    public static float TerrainHeight(float x, float z)
    {
        var bumps = 1.6f + 1.1f * MathF.Sin(x * 0.11f) * MathF.Cos(z * 0.13f);
        var ridge = 110f * SmoothStep(-430f, -620f, z) * SmoothStep(-150f, -190f, x);
        return bumps + ridge;
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        var t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Water quad on the right half, counter-clockwise from above (WaterRenderer culls clockwise).</summary>
    private static Mesh CreateWater(GraphicsDevice device)
    {
        const float y = 0.3f;
        var vertices = new[]
        {
            new TerrainVertex(new Vector3(24f, y, 50f), Vector3.Up, Color.White),
            new TerrainVertex(new Vector3(500f, y, 50f), Vector3.Up, Color.White),
            new TerrainVertex(new Vector3(500f, y, -1000f), Vector3.Up, Color.White),
            new TerrainVertex(new Vector3(24f, y, -1000f), Vector3.Up, Color.White)
        };
        return Mesh.Create(device, vertices, new ushort[] { 0, 1, 2, 0, 2, 3 });
    }

    public void Dispose()
    {
        _particles.Dispose();
        _water.Dispose();
        _treeInstances.Dispose();
        _treeMesh.Dispose();
        _terrainMesh.Dispose();
        _terrainTextures.Dispose();
        _towers.Dispose();
        _pillars.Dispose();
        _ground.Dispose();
        _groundModel.Dispose();
        _pillarModel.Dispose();
        _towerModel.Dispose();
        _identityLut.Dispose();
        _ibl.Dispose();
        _post.Dispose();
        _shadows.Dispose();
        _fixtures.Dispose();
    }
}
