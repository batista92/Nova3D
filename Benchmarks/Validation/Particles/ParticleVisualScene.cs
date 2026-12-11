using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Benchmarks.Validation.Instancing;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Models;
using Nova3D.Rendering.Particles;
using Nova3D.Rendering.PostProcessing;
using Nova3D.Rendering.Shadows;
using Nova3D.Rendering.Transparency;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Benchmarks.Validation.Particles;

/// <summary>Which parts of the frame a probe re-render leaves out.</summary>
[Flags]
internal enum ParticleSceneOmit
{
    None = 0,
    OccludedEmitter = 1,
    AllParticles = 2,
    Overlay = 4,
    Props = 8
}

/// <summary>
/// Visual coverage for the transparent/effects pass (F2), particles (F1) and the
/// screen overlay (F20) over a lit floor with four-cascade shadows, through the
/// HDR/bloom/FXAA pipeline. The frame order is the documented one: shadows,
/// opaque world, transparent pass (blended game geometry, then particles), post,
/// overlay. Simulation advances only on captured-path draws, with a fixed
/// 1/60 s step and fixed seeds, so frame 61 is deterministic.
/// </summary>
internal sealed class ParticleVisualScene : IDisposable
{
    private const float Step = 1f / 60f;
    private const int AllocationSampleStart = 30;
    private static readonly Vector3 OccludedCenter = new(4f, 1.5f, -7f);

    private readonly InstancingFixtureDirectory _fixtures = new();
    private readonly GraphicsDevice _device;
    private readonly Effect _pbrEffect;
    private readonly Effect _shadowEffect;
    private readonly IblEnvironment _environment;
    private readonly RenderContext _context;
    private readonly CascadedShadowMap _shadows;
    private readonly HdrPostProcessPipeline _post;
    private readonly GltfModel _groundModel;
    private readonly GltfModel _propsModel;
    private readonly GltfModelRenderer _ground;
    private readonly GltfModelRenderer _props;
    private readonly TransparentPass _transparent = new();
    private readonly BasicEffect _panelEffect;
    private readonly VertexPositionColor[] _panel = new VertexPositionColor[6];
    private readonly ParticleRenderer _particles;
    private readonly ScreenOverlay _overlay;
    private readonly Texture2D _smokeAtlas;
    private readonly ParticleMaterial _additive = new(TransparentBlendMode.Additive);
    private readonly ParticleMaterial _smokeMaterial;
    private readonly ParticleMaterial _rainMaterial = new(TransparentBlendMode.PremultipliedAlpha);
    private readonly ParticleEmitter _fire = new(ParticleFixtures.Fire(), 1024, 11);
    private readonly ParticleEmitter _smoke = new(ParticleFixtures.Smoke(), 512, 12);
    private readonly ParticleEmitter _sparks = new(ParticleFixtures.Sparks(), 512, 13);
    private readonly ParticleEmitter _trail = new(ParticleFixtures.TrailSmoke(), 512, 14);
    private readonly ParticleEmitter _exhaust = new(ParticleFixtures.Exhaust(), 256, 15);
    private readonly ParticleEmitter _rain = new(ParticleFixtures.Rain(), 2048, 16);
    private readonly ParticleEmitter _occluded = new(ParticleFixtures.Occluded(), 256, 17);
    private ParticleStream _trailStream;
    private ParticleStream _exhaustStream;
    private ParticleStream _rainStream;
    private readonly NovaDirectionalLight _light = new(
        Vector3.Normalize(new Vector3(-0.6f, -0.9f, -0.35f)), new Vector3(1f, 0.95f, 0.88f), 3f);
    private readonly Camera3D _camera = new()
    {
        Position = new Vector3(0f, 9f, 18f),
        Direction = Vector3.Normalize(new Vector3(0f, 1.5f, 0f) - new Vector3(0f, 9f, 18f)),
        NearPlane = 0.5f,
        FarPlane = 100f
    };
    private int _frame;

    public ParticleVisualScene(GraphicsDevice device, Effect pbrEffect, Effect shadowEffect, Effect postEffect,
        Effect particleEffect)
    {
        _device = device;
        _pbrEffect = pbrEffect;
        _shadowEffect = shadowEffect;
        _environment = new IblEnvironment(device);
        var ibl = new ImageBasedLighting(_environment.EnvironmentMap, _environment.IrradianceMap,
            _environment.PrefilteredMap, _environment.BrdfLut, _environment.PrefilterMipCount);
        _context = new RenderContext(device);
        _shadows = new CascadedShadowMap(device, 2048);
        _post = new HdrPostProcessPipeline(device, postEffect);

        LowPolyGlbWriter.Write(_fixtures.ModelPath("ground.glb"),
            new[] { new LowPolyMaterial("Ground", new Vector4(0.42f, 0.4f, 0.36f, 1f), 0f, 0.9f) },
            new[]
            {
                new LowPolyNode("Ground", LowPolyMesh.Box(new Vector3(-20f, -0.2f, -20f), new Vector3(20f, 0f, 20f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
        LowPolyGlbWriter.Write(_fixtures.ModelPath("props.glb"),
            new[]
            {
                new LowPolyMaterial("Concrete", new Vector4(0.62f, 0.6f, 0.56f, 1f), 0f, 0.8f),
                new LowPolyMaterial("Steel", new Vector4(0.25f, 0.35f, 0.5f, 1f), 0.5f, 0.45f)
            },
            new[]
            {
                // The wall hides the occluded burst from the camera (depth-test probe).
                new LowPolyNode("Wall", LowPolyMesh.Box(new Vector3(1.5f, 0f, -2.5f), new Vector3(5.5f, 5.5f, -1.5f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One),
                new LowPolyNode("Pillar", LowPolyMesh.Box(new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 3f, 0.5f)), 1,
                    new Vector3(-6.5f, 0f, -1f), Quaternion.Identity, Vector3.One),
                new LowPolyNode("Crate", LowPolyMesh.Box(new Vector3(-0.8f, 0f, -0.8f), new Vector3(0.8f, 1.6f, 0.8f)), 1,
                    new Vector3(-1.5f, 0f, 5.5f), Quaternion.CreateFromAxisAngle(Vector3.Up, 0.5f), Vector3.One)
            });
        var importer = new GltfImporter(device);
        _groundModel = importer.Load(_fixtures.ModelPath("ground.glb"));
        _propsModel = importer.Load(_fixtures.ModelPath("props.glb"));
        _ground = new GltfModelRenderer(_groundModel, pbrEffect, _light, ibl);
        _props = new GltfModelRenderer(_propsModel, pbrEffect, _light, ibl);

        // Blended game geometry for the transparent pass: a translucent panel.
        _panelEffect = new BasicEffect(device) { VertexColorEnabled = false, DiffuseColor = new Vector3(0.3f, 0.75f, 1f), Alpha = 0.35f };
        var a = new Vector3(-5.5f, 0.2f, 1.5f);
        var b = new Vector3(-2.5f, 0.2f, 0.5f);
        var c = new Vector3(-2.5f, 3.2f, 0.5f);
        var d = new Vector3(-5.5f, 3.2f, 1.5f);
        _panel[0].Position = a; _panel[1].Position = b; _panel[2].Position = c;
        _panel[3].Position = a; _panel[4].Position = c; _panel[5].Position = d;

        _particles = new ParticleRenderer(device, particleEffect, 8192);
        _overlay = new ScreenOverlay(device) { MaxIntensity = OverlayCap };
        _smokeAtlas = ParticleFixtures.CreateSmokeAtlas(device);
        _smokeMaterial = new ParticleMaterial(TransparentBlendMode.PremultipliedAlpha, _smokeAtlas, 2, 2);
    }

    /// <summary>Requested damage-tint intensity and the reduced-flashing cap it is clamped to.</summary>
    public const float OverlayRequest = 0.6f;
    public const float OverlayCap = 0.2f;
    public static readonly Color OverlayColor = new(220, 30, 30);

    public long MaxAllocation { get; private set; }
    public int AllocationSamples { get; private set; }
    public int ParticleDraws { get; private set; }
    public int ParticleCount { get; private set; }
    public int OccludedCount => _occluded.ActiveCount;
    public float OverlayIntensity { get; private set; }

    public void Update() => _camera.SetViewport(_device.Viewport);

    /// <summary>Captured path: advances the simulation one fixed step, then renders.</summary>
    public void Draw()
    {
        _frame++;
        var before = GC.GetAllocatedBytesForCurrentThread();
        Simulate();
        var simulationBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        var renderBytes = Render(ParticleSceneOmit.None);
        if (_frame >= AllocationSampleStart)
        {
            MaxAllocation = Math.Max(MaxAllocation, simulationBytes + renderBytes);
            AllocationSamples++;
        }
    }

    /// <summary>Re-renders the current state (no simulation step) without the selected parts.</summary>
    public void DrawProbe(ParticleSceneOmit omit) => Render(omit);

    /// <summary>Viewport position of the occluded burst centre and whether it lies in front of the camera.</summary>
    public (Vector2 Screen, bool InFront) ProjectOccludedCenter(Viewport viewport)
    {
        var projected = viewport.Project(OccludedCenter, _camera.Projection, _camera.View, Matrix.Identity);
        return (new Vector2(projected.X, projected.Y), projected.Z is > 0f and < 1f);
    }

    private void Simulate()
    {
        _fire.Update(Step);
        _smoke.Update(Step);
        _sparks.Update(Step);
        _trail.Update(Step);
        _exhaust.Update(Step);
        _rain.Update(Step);
        _occluded.Update(Step);

        switch (_frame)
        {
            case 1: Explode(new Vector3(-4f, 0.6f, 2f)); break;
            case 30: Explode(new Vector3(-1.5f, 0.6f, -4f)); break;
            case 50: Explode(new Vector3(2.5f, 0.6f, 4f)); break;
        }
        if (_frame % 15 == 1) _occluded.Burst(OccludedCenter);

        var angle = 0.9f + _frame * 0.04f;
        var missile = new Vector3(MathF.Cos(angle) * 4.5f, 3f + 0.4f * MathF.Sin(2f * angle), 3f + MathF.Sin(angle) * 4.5f);
        _trail.Emit(ref _trailStream, missile, Vector3.Up, Step);
        _exhaust.Emit(ref _exhaustStream, missile, Step);
        // Rain volume follows the camera.
        _rain.Emit(ref _rainStream, _camera.Position + new Vector3(0f, -2f, -14f), Step);
    }

    private void Explode(Vector3 position)
    {
        _fire.Burst(position);
        _smoke.Burst(position);
        _sparks.Burst(position, 40, Vector3.Up);
    }

    private long Render(ParticleSceneOmit omit)
    {
        _camera.SetViewport(_device.Viewport);
        _context.BeginFrame(_camera);
        _shadows.Update(_camera, _light);
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
        {
            _shadows.BeginCascade(cascade);
            if ((omit & ParticleSceneOmit.Props) == 0)
                _props.DrawShadows(_context, _shadowEffect, _shadows.GetLightViewProjection(cascade));
        }
        _shadows.End();

        _post.BeginScene(new Color(34, 40, 52));
        _shadows.Apply(_pbrEffect);
        _ground.Draw(_context);
        if ((omit & ParticleSceneOmit.Props) == 0) _props.Draw(_context);

        // Transparent/effects pass: after opaque (and water), before post.
        var before = GC.GetAllocatedBytesForCurrentThread();
        _transparent.Begin(_context, TransparentBlendMode.PremultipliedAlpha);
        _panelEffect.View = _camera.View;
        _panelEffect.Projection = _camera.Projection;
        foreach (var pass in _panelEffect.CurrentTechnique.Passes)
        {
            pass.Apply();
            _device.DrawUserPrimitives(PrimitiveType.TriangleList, _panel, 0, 2);
            _context.Statistics.RecordDraw(2);
        }
        _transparent.End();

        var particleDraws = 0;
        var particleCount = 0;
        if ((omit & ParticleSceneOmit.AllParticles) == 0)
        {
            _particles.Begin(_context, _additive);
            _particles.Add(_fire);
            _particles.Add(_sparks);
            _particles.Add(_exhaust);
            if ((omit & ParticleSceneOmit.OccludedEmitter) == 0) _particles.Add(_occluded);
            _particles.End();
            particleCount += _particles.ParticlesLastBatch;
            particleDraws++;

            _particles.Begin(_context, _smokeMaterial);
            _particles.Add(_smoke);
            _particles.Add(_trail);
            _particles.End();
            particleCount += _particles.ParticlesLastBatch;
            particleDraws++;

            // Rain uses the default soft sprite: a second premultiplied batch.
            _particles.Draw(_context, _rainMaterial, _rain);
            particleCount += _particles.ParticlesLastBatch;
            particleDraws++;
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        _post.EndScene(_context.Statistics);

        if ((omit & ParticleSceneOmit.Overlay) == 0)
        {
            var overlayStart = GC.GetAllocatedBytesForCurrentThread();
            _overlay.Draw(_context, OverlayColor, OverlayRequest, TransparentBlendMode.PremultipliedAlpha);
            bytes += GC.GetAllocatedBytesForCurrentThread() - overlayStart;
            OverlayIntensity = _overlay.LastIntensity;
        }
        if (omit == ParticleSceneOmit.None)
        {
            ParticleDraws = particleDraws;
            ParticleCount = particleCount;
        }
        return bytes;
    }

    public void Dispose()
    {
        _particles.Dispose();
        _overlay.Dispose();
        _transparent.Dispose();
        _panelEffect.Dispose();
        _smokeAtlas.Dispose();
        _ground.Dispose();
        _props.Dispose();
        _groundModel.Dispose();
        _propsModel.Dispose();
        _post.Dispose();
        _shadows.Dispose();
        _environment.Dispose();
        _fixtures.Dispose();
    }
}
