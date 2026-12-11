using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Benchmarks.Validation.Instancing;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Models;
using Nova3D.Rendering.Particles;
using Nova3D.Rendering.Shadows;
using Nova3D.Rendering.Transparency;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Benchmarks.Validation.Particles;

/// <summary>
/// Particle cost against live particle count at 1280x720: 0, 5k, 20k and 50k
/// particles in a fixed mix (40% additive fire billboards, 20% additive spark
/// streaks, 30% sorted alpha smoke from a 2x2 atlas, 10% sorted alpha rain
/// streaks) over a PBR ground, three particle draws per frame. Each level runs
/// an unsynchronized phase (frame interval, simulation CPU, particle draw CPU,
/// allocation) and a synchronized phase that brackets the particle draws with
/// blocking 1-pixel back-buffer readbacks. The synchronized time is CPU submit
/// plus GPU execution plus readback latency; Nova3D has no GPU timestamp query,
/// so it is reported as "GPU-inclusive", never as GPU time.
/// </summary>
internal sealed class ParticleBenchmark : IDisposable
{
    public static readonly int[] Levels = { 0, 5000, 20000, 50000 };
    public const int WarmupFrames = 90;
    public const int SampleFrames = 300;
    private const float Step = 1f / 60f;
    private const float Lifetime = 1f;
    private const float AreaHalfSize = 18f;

    private readonly InstancingFixtureDirectory _fixtures = new();
    private readonly GraphicsDevice _device;
    private readonly Effect _pbrEffect;
    private readonly Effect _particleEffect;
    private readonly string _reportPath;
    private readonly IblEnvironment _environment;
    private readonly RenderContext _context;
    private readonly CascadedShadowMap _shadows;
    private readonly GltfModel _groundModel;
    private readonly GltfModelRenderer _ground;
    private readonly Texture2D _smokeAtlas;
    private readonly ParticleMaterial _additive = new(TransparentBlendMode.Additive);
    private readonly ParticleMaterial _smokeMaterial;
    private readonly ParticleMaterial _rainMaterial = new(TransparentBlendMode.PremultipliedAlpha);
    private readonly Color[] _syncPixel = new Color[1];
    private readonly NovaDirectionalLight _light = new(
        Vector3.Normalize(new Vector3(-0.5f, -1f, -0.3f)), new Vector3(1f, 0.96f, 0.9f), 3f);
    private readonly Camera3D _camera = new()
    {
        Position = new Vector3(0f, 26f, 34f),
        Direction = Vector3.Normalize(new Vector3(0f, -26f, -34f)),
        FieldOfView = MathHelper.ToRadians(45f),
        NearPlane = 1f,
        FarPlane = 150f
    };
    private readonly List<LevelResult> _results = new();
    private LevelState? _level;
    private int _levelIndex;
    private int _frame;
    private long _lastDrawStart;

    public ParticleBenchmark(GraphicsDevice device, Effect pbrEffect, Effect particleEffect, string reportPath)
    {
        _device = device;
        _pbrEffect = pbrEffect;
        _particleEffect = particleEffect;
        _reportPath = Path.GetFullPath(reportPath);
        _environment = new IblEnvironment(device);
        var ibl = new ImageBasedLighting(_environment.EnvironmentMap, _environment.IrradianceMap,
            _environment.PrefilteredMap, _environment.BrdfLut, _environment.PrefilterMipCount);
        _context = new RenderContext(device);
        _shadows = new CascadedShadowMap(device, 2048);
        var groundPath = _fixtures.ModelPath("ground.glb");
        LowPolyGlbWriter.Write(groundPath,
            new[] { new LowPolyMaterial("Ground", new Vector4(0.42f, 0.4f, 0.36f, 1f), 0f, 0.9f) },
            new[]
            {
                new LowPolyNode("Ground", LowPolyMesh.Box(new Vector3(-60f, -0.2f, -60f), new Vector3(60f, 0f, 60f)), 0,
                    Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
        _groundModel = new GltfImporter(device).Load(groundPath);
        _ground = new GltfModelRenderer(_groundModel, pbrEffect, _light, ibl);
        _smokeAtlas = ParticleFixtures.CreateSmokeAtlas(device);
        _smokeMaterial = new ParticleMaterial(TransparentBlendMode.PremultipliedAlpha, _smokeAtlas, 2, 2);
        _level = new LevelState(this, Levels[0]);
    }

    public bool Completed { get; private set; }
    public bool Passed { get; private set; }
    public string Summary { get; private set; } = string.Empty;

    public void Draw()
    {
        if (Completed) return;
        var level = _level!;
        var drawStart = Stopwatch.GetTimestamp();
        var frameInterval = _lastDrawStart == 0 ? 0d : Stopwatch.GetElapsedTime(_lastDrawStart, drawStart).TotalMilliseconds;
        _lastDrawStart = drawStart;
        _camera.SetViewport(_device.Viewport);
        var synced = _frame >= WarmupFrames + SampleFrames;
        var sampling = _frame >= WarmupFrames;

        var allocationStart = GC.GetAllocatedBytesForCurrentThread();
        var simulationStart = Stopwatch.GetTimestamp();
        level.Simulate();
        var simulation = Stopwatch.GetElapsedTime(simulationStart).TotalMilliseconds;
        var simulationBytes = GC.GetAllocatedBytesForCurrentThread() - allocationStart;

        _context.BeginFrame(_camera);
        _shadows.Update(_camera, _light);
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++) _shadows.BeginCascade(cascade);
        _shadows.End();
        _device.Clear(new Color(34, 40, 52));
        _shadows.Apply(_pbrEffect);
        _ground.Draw(_context);
        if (synced) Sync();

        var drawsBefore = _context.Statistics.DrawCalls;
        var particleBytesStart = GC.GetAllocatedBytesForCurrentThread();
        var particleStart = Stopwatch.GetTimestamp();
        var live = level.Draw(_context);
        var particleCpu = Stopwatch.GetElapsedTime(particleStart).TotalMilliseconds;
        var particleBytes = GC.GetAllocatedBytesForCurrentThread() - particleBytesStart;
        if (synced) Sync();
        var particleInclusive = Stopwatch.GetElapsedTime(particleStart).TotalMilliseconds;
        var particleDraws = _context.Statistics.DrawCalls - drawsBefore;

        if (sampling)
        {
            if (synced) level.GpuInclusive.Add(particleInclusive);
            else level.Add(frameInterval, simulation, particleCpu, simulationBytes + particleBytes, live, particleDraws,
                level.SortedLastFrame);
        }
        if (++_frame < WarmupFrames + 2 * SampleFrames) return;
        _results.Add(level.Finish());
        _frame = 0;
        _lastDrawStart = 0;
        if (++_levelIndex < Levels.Length)
        {
            _level = new LevelState(this, Levels[_levelIndex]);
            return;
        }
        Finish();
    }

    /// <summary>Blocks until the GPU has executed every command issued so far.</summary>
    private void Sync() => _device.GetBackBufferData(new Rectangle(0, 0, 1, 1), _syncPixel, 0, 1);

    private void Finish()
    {
        Completed = true;
        var baseline = _results[0];
        var allocationFree = _results.All(result => result.MaxAllocatedBytes == 0);
        var drawsBounded = _results.Skip(1).All(result => result.MaxParticleDraws <= 3);
        Passed = allocationFree && drawsBounded;
        var report = new Dictionary<string, object>
        {
            ["format"] = "nova3d.particle-benchmark",
            ["version"] = 1,
            ["scene"] = new
            {
                mix = "40% additive fire billboards, 20% additive spark streaks, 30% sorted alpha smoke (2x2 atlas), 10% sorted alpha rain streaks",
                particleDrawsPerFrame = 3,
                lifetimeSeconds = Lifetime,
                width = _device.PresentationParameters.BackBufferWidth,
                height = _device.PresentationParameters.BackBufferHeight,
                adapter = GraphicsAdapter.DefaultAdapter.Description,
                warmupFrames = WarmupFrames,
                samplesPerPhase = SampleFrames,
                gpuInclusiveNote = "particle draws bracketed by blocking 1-pixel readbacks: CPU submit + GPU execution + readback latency; not a GPU timestamp"
            },
            ["levels"] = _results.Select(result => new
            {
                target = result.Target,
                liveParticles = new { average = result.LiveAverage, maximum = result.LiveMaximum },
                sortedParticles = result.SortedAverage,
                particleDraws = result.MaxParticleDraws,
                simulationCpuMilliseconds = result.Simulation,
                particleDrawCpuMilliseconds = result.ParticleCpu,
                frameIntervalMilliseconds = result.FrameInterval,
                gpuInclusiveMilliseconds = result.GpuInclusive,
                gpuInclusiveOverEmptyP50Milliseconds = result.GpuInclusive.P50 - baseline.GpuInclusive.P50,
                steadyStateAllocatedBytesMaximum = result.MaxAllocatedBytes
            }).ToArray(),
            ["passed"] = Passed
        };
        Directory.CreateDirectory(Path.GetDirectoryName(_reportPath)!);
        File.WriteAllText(_reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        var lines = _results.Select(result => string.Format(CultureInfo.InvariantCulture,
            "{0} live (sorted {1}): sim CPU p50 {2:F2} ms, draw CPU p50 {3:F2} ms, GPU-incl p50 {4:F2} ms (+{5:F2}), frame p50 {6:F2} ms",
            Math.Round(result.LiveAverage), Math.Round(result.SortedAverage), result.Simulation.P50, result.ParticleCpu.P50,
            result.GpuInclusive.P50, result.GpuInclusive.P50 - baseline.GpuInclusive.P50, result.FrameInterval.P50));
        Summary = $"PARTICLE BENCHMARK {(Passed ? "PASS" : "FAIL")} | " + string.Join(" | ", lines) +
                  $" | draws per frame {_results.Max(result => result.MaxParticleDraws)} | steady alloc max " +
                  $"{_results.Max(result => result.MaxAllocatedBytes)} B | {_reportPath}";
    }

    public void Dispose()
    {
        _level?.Renderer.Dispose();
        _ground.Dispose();
        _groundModel.Dispose();
        _smokeAtlas.Dispose();
        _shadows.Dispose();
        _environment.Dispose();
        _fixtures.Dispose();
    }

    private sealed class LevelState
    {
        private readonly ParticleBenchmark _owner;
        private readonly ParticleEmitter _fire;
        private readonly ParticleEmitter _sparks;
        private readonly ParticleEmitter _smoke;
        private readonly ParticleEmitter _rain;
        private readonly ParticleStream[] _streams = new ParticleStream[16];
        private readonly ParticleStream[] _sparkStreams = new ParticleStream[16];
        private readonly ParticleStream[] _smokeStreams = new ParticleStream[16];
        private ParticleStream _rainStream;
        private readonly List<double> _frameInterval = new();
        private readonly List<double> _simulation = new();
        private readonly List<double> _particleCpu = new();
        private readonly List<int> _live = new();
        private readonly List<int> _sorted = new();
        private long _maxAllocated;
        private int _maxDraws;
        private int _frame;

        public LevelState(ParticleBenchmark owner, int target)
        {
            _owner = owner;
            Target = target;
            var capacity = Math.Max(1, target);
            Renderer = new ParticleRenderer(owner._device, owner._particleEffect, capacity);
            _fire = Create(ParticleFixtures.Fire(), target * 0.4f, 1);
            _sparks = Create(ParticleFixtures.Sparks(), target * 0.2f, 2);
            _smoke = Create(ParticleFixtures.Smoke(), target * 0.3f, 3);
            _rain = Create(ParticleFixtures.Rain(), target * 0.1f, 4);
        }

        public int Target { get; }
        public ParticleRenderer Renderer { get; }
        public int SortedLastFrame { get; private set; }
        public List<double> GpuInclusive { get; } = new();

        /// <summary>Constant lifetime and a rate of share / lifetime keep the live count at the share.</summary>
        private static ParticleEmitter Create(ParticleEffectDescription description, float share, uint seed)
        {
            description.Lifetime = Lifetime;
            description.EmissionRate = share / Lifetime;
            description.BurstCount = 0;
            return new ParticleEmitter(description, Math.Max(1, (int)MathF.Ceiling(share * 1.02f) + 16), seed);
        }

        public void Simulate()
        {
            _fire.Update(Step);
            _sparks.Update(Step);
            _smoke.Update(Step);
            _rain.Update(Step);
            if (Target == 0) return;
            _frame++;
            const float sources = 16f;
            for (var index = 0; index < _streams.Length; index++)
            {
                var angle = index * MathHelper.TwoPi / sources + _frame * 0.01f;
                var radius = 4f + index % 4 * 3.5f;
                var source = new Vector3(MathF.Cos(angle) * radius, 1f + index % 3, MathF.Sin(angle) * radius);
                _fire.Emit(ref _streams[index], source, Step, 1f / sources);
                _sparks.Emit(ref _sparkStreams[index], source, Vector3.Up, Step, 1f / sources);
                _smoke.Emit(ref _smokeStreams[index], source + new Vector3(0f, 1.5f, 0f), Vector3.Up, Step, 1f / sources);
            }
            _rain.Emit(ref _rainStream, _owner._camera.Position + new Vector3(0f, -12f, -30f), Step);
        }

        public int Draw(RenderContext context)
        {
            var renderer = Renderer;
            renderer.Begin(context, _owner._additive);
            renderer.Add(_fire);
            renderer.Add(_sparks);
            renderer.End();
            var live = renderer.ParticlesLastBatch;
            renderer.Begin(context, _owner._smokeMaterial);
            renderer.Add(_smoke);
            renderer.End();
            SortedLastFrame = renderer.ParticlesLastBatch;
            renderer.Draw(context, _owner._rainMaterial, _rain);
            SortedLastFrame += renderer.ParticlesLastBatch;
            return live + SortedLastFrame;
        }

        public void Add(double frameInterval, double simulation, double particleCpu, long allocated, int live, int draws,
            int sorted)
        {
            _frameInterval.Add(frameInterval);
            _simulation.Add(simulation);
            _particleCpu.Add(particleCpu);
            _live.Add(live);
            _sorted.Add(sorted);
            _maxAllocated = Math.Max(_maxAllocated, allocated);
            _maxDraws = Math.Max(_maxDraws, draws);
        }

        public LevelResult Finish()
        {
            Renderer.Dispose();
            return new LevelResult(Target, _live.Average(), _live.Max(), _sorted.Average(), _maxDraws,
                Stats.Of(_simulation), Stats.Of(_particleCpu), Stats.Of(_frameInterval), Stats.Of(GpuInclusive),
                _maxAllocated);
        }
    }

    private sealed record LevelResult(int Target, double LiveAverage, int LiveMaximum, double SortedAverage,
        int MaxParticleDraws, Stats Simulation, Stats ParticleCpu, Stats FrameInterval, Stats GpuInclusive,
        long MaxAllocatedBytes);

    private sealed record Stats(double Average, double P50, double P95, double Maximum)
    {
        public static Stats Of(List<double> values)
        {
            var sorted = values.Order().ToArray();
            return new Stats(sorted.Average(), Percentile(sorted, 50), Percentile(sorted, 95), sorted[^1]);
        }

        private static double Percentile(double[] sorted, int percentile)
        {
            var index = (int)Math.Ceiling(percentile / 100d * sorted.Length) - 1;
            return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
        }
    }
}
