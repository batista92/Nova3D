using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Models;
using Nova3D.Rendering.Shadows;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Benchmarks.Validation.Instancing;

/// <summary>
/// Measures static glTF instancing against one <see cref="GltfModelRenderer"/>
/// per placement on a scrolling-shooter-like stage: 48 low-poly GLBs, 2,880
/// static placements along a 2,400-unit strip, a large ground, four CSM cascades
/// and a 60-degree rail camera, at 1280x720. Both paths cull against the camera
/// or cascade frustum. Rounds alternate the path order in one process so both
/// share driver state; the report holds render counts, CPU draw time, frame
/// interval and steady-state draw allocations for each path.
/// </summary>
internal sealed class GltfInstancingBenchmark : IDisposable
{
    public const int ModelCount = 48;
    public const int PlacementsPerModel = 60;
    public const int Rounds = 4;
    public const int WarmupFrames = 60;
    public const int SampleFrames = 600;
    private const float StageHalfLength = 1200f;
    private const float StageHalfWidth = 32f;

    private readonly InstancingFixtureDirectory _fixtures = new();
    private readonly GraphicsDevice _device;
    private readonly Effect _pbrEffect;
    private readonly Effect _shadowEffect;
    private readonly Effect _instancedShadowEffect;
    private readonly string _reportPath;
    private readonly IblEnvironment _environment;
    private readonly RenderContext _context;
    private readonly CascadedShadowMap _shadows;
    private readonly GltfModel[] _models = new GltfModel[ModelCount];
    private readonly GltfModel _groundModel;
    private readonly GltfModelRenderer _ground;
    private readonly GltfModelRenderer[] _individual;
    private readonly BoundingBox[] _individualBounds;
    private readonly InstancedGltfModelBatch[] _batches = new InstancedGltfModelBatch[ModelCount];
    private readonly BoundingFrustum _frustum = new(Matrix.Identity);
    private readonly NovaDirectionalLight _light = new(
        Vector3.Normalize(new Vector3(-0.4f, -1f, -0.3f)), new Vector3(1f, 0.96f, 0.9f), 3f);
    private readonly Camera3D _camera = new()
    {
        FieldOfView = MathHelper.ToRadians(35f),
        NearPlane = 70f * 0.55f,
        FarPlane = 70f * 1.6f
    };
    private readonly List<FrameSample>[] _samples = { new(), new() };
    private int _round;
    private int _blockInRound;
    private int _blockFrame;
    private long _lastDrawStart;

    public GltfInstancingBenchmark(GraphicsDevice device, Effect pbrEffect, Effect shadowEffect,
        Effect instancedShadowEffect, string reportPath)
    {
        _device = device;
        _pbrEffect = pbrEffect;
        _shadowEffect = shadowEffect;
        _instancedShadowEffect = instancedShadowEffect;
        _reportPath = Path.GetFullPath(reportPath);
        _environment = new IblEnvironment(device);
        var ibl = new ImageBasedLighting(_environment.EnvironmentMap, _environment.IrradianceMap,
            _environment.PrefilteredMap, _environment.BrdfLut, _environment.PrefilterMipCount);
        _context = new RenderContext(device);
        _shadows = new CascadedShadowMap(device, 2048) { SplitLambda = 0.5f };

        var importer = new GltfImporter(device);
        for (var model = 0; model < ModelCount; model++)
        {
            var path = _fixtures.ModelPath($"prop-{model:D2}.glb");
            WriteModel(path, model);
            _models[model] = importer.Load(path);
        }
        var groundPath = _fixtures.ModelPath("ground.glb");
        LowPolyGlbWriter.Write(groundPath,
            new[] { new LowPolyMaterial("Sand", new Vector4(0.55f, 0.5f, 0.36f, 1f), 0f, 0.9f) },
            new[]
            {
                new LowPolyNode("Ground", LowPolyMesh.Box(new Vector3(-150f, -1f, -StageHalfLength - 150f),
                    new Vector3(150f, 0f, StageHalfLength + 150f)), 0, Vector3.Zero, Quaternion.Identity, Vector3.One)
            });
        _groundModel = importer.Load(groundPath);
        _ground = new GltfModelRenderer(_groundModel, pbrEffect, _light, ibl);

        var random = new Random(9127);
        var transforms = new Matrix[ModelCount][];
        _individual = new GltfModelRenderer[ModelCount * PlacementsPerModel];
        _individualBounds = new BoundingBox[_individual.Length];
        for (var model = 0; model < ModelCount; model++)
        {
            transforms[model] = new Matrix[PlacementsPerModel];
            for (var placement = 0; placement < PlacementsPerModel; placement++)
            {
                var scale = 0.8f + (float)random.NextDouble() * 0.6f;
                var stretch = random.Next(4) == 0 ? new Vector3(scale * 1.2f, scale, scale * 0.85f) : new Vector3(scale);
                var transform = Matrix.CreateScale(stretch) *
                    Matrix.CreateRotationY((float)random.NextDouble() * MathHelper.TwoPi) *
                    Matrix.CreateTranslation(
                        ((float)random.NextDouble() * 2f - 1f) * StageHalfWidth,
                        0f,
                        ((float)random.NextDouble() * 2f - 1f) * StageHalfLength);
                transforms[model][placement] = transform;
                var index = model * PlacementsPerModel + placement;
                var renderer = new GltfModelRenderer(_models[model], pbrEffect, _light, ibl) { Transform = transform };
                renderer.UpdateBounds();
                _individual[index] = renderer;
                _individualBounds[index] = renderer.Bounds;
            }
            _batches[model] = new InstancedGltfModelBatch(device, _models[model], transforms[model], pbrEffect,
                _light, ibl);
        }
    }

    public bool Completed { get; private set; }
    public bool Passed { get; private set; }
    public string Summary { get; private set; } = string.Empty;

    private bool InstancedBlock => (_blockInRound == 0) == (_round % 2 == 1);

    public void Draw()
    {
        if (Completed) return;
        var drawStart = Stopwatch.GetTimestamp();
        var frameInterval = _lastDrawStart == 0 ? 0d : Stopwatch.GetElapsedTime(_lastDrawStart, drawStart).TotalMilliseconds;
        _lastDrawStart = drawStart;

        var progress = Math.Max(0, _blockFrame - WarmupFrames) / (float)(SampleFrames - 1);
        var target = new Vector3(0f, 7f, MathHelper.Lerp(StageHalfLength - 60f, -StageHalfLength + 60f, progress));
        var pitch = MathHelper.ToRadians(60f);
        _camera.Position = target + new Vector3(0f, MathF.Sin(pitch), MathF.Cos(pitch)) * 70f;
        _camera.Direction = Vector3.Normalize(target - _camera.Position);
        _camera.SetViewport(_device.Viewport);

        var instanced = InstancedBlock;
        var allocationStart = GC.GetAllocatedBytesForCurrentThread();
        var cpuStart = Stopwatch.GetTimestamp();
        _context.BeginFrame(_camera);
        _shadows.Update(_camera, _light);
        for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
        {
            _shadows.BeginCascade(cascade);
            var lightViewProjection = _shadows.GetLightViewProjection(cascade);
            if (instanced)
            {
                for (var index = 0; index < _batches.Length; index++)
                    _batches[index].DrawShadows(_context, _instancedShadowEffect, lightViewProjection);
            }
            else
            {
                _frustum.Matrix = lightViewProjection;
                for (var index = 0; index < _individual.Length; index++)
                    if (_frustum.Intersects(_individualBounds[index]))
                        _individual[index].DrawShadows(_context, _shadowEffect, lightViewProjection);
            }
        }
        _shadows.End();
        _device.Clear(new Color(120, 160, 200));
        _shadows.Apply(_pbrEffect);
        _ground.Draw(_context);
        if (instanced)
        {
            for (var index = 0; index < _batches.Length; index++) _batches[index].Draw(_context);
        }
        else
        {
            _frustum.Matrix = _camera.ViewProjection;
            for (var index = 0; index < _individual.Length; index++)
                if (_frustum.Intersects(_individualBounds[index]))
                    _individual[index].Draw(_context);
        }
        var cpu = Stopwatch.GetElapsedTime(cpuStart).TotalMilliseconds;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;

        if (_blockFrame >= WarmupFrames)
        {
            var statistics = _context.Statistics;
            _samples[instanced ? 1 : 0].Add(new FrameSample(_round, cpu, frameInterval, statistics.DrawCalls,
                statistics.ShadowDrawCalls, statistics.Triangles + statistics.ShadowTriangles, allocated));
        }
        if (++_blockFrame < WarmupFrames + SampleFrames) return;
        _blockFrame = 0;
        _lastDrawStart = 0;
        if (++_blockInRound < 2) return;
        _blockInRound = 0;
        if (++_round < Rounds) return;
        Finish();
    }

    private void Finish()
    {
        Completed = true;
        var individual = _samples[0];
        var instanced = _samples[1];
        // Paired by round: compares the two paths inside the same process state.
        var cpuRatios = new List<double>();
        var frameRatios = new List<double>();
        for (var round = 0; round < Rounds; round++)
        {
            cpuRatios.Add(P(instanced, round, sample => sample.DrawCpuMilliseconds, 95) /
                          P(individual, round, sample => sample.DrawCpuMilliseconds, 95));
            frameRatios.Add(P(instanced, round, sample => sample.FrameIntervalMilliseconds, 95) /
                            P(individual, round, sample => sample.FrameIntervalMilliseconds, 95));
        }
        // Round 0 may contain one-time driver/effect state creation; rounds 1+ are steady state.
        var maxInstancedAllocation = instanced.Where(sample => sample.Round > 0).Max(sample => sample.AllocatedBytes);
        var maxIndividualAllocation = individual.Where(sample => sample.Round > 0).Max(sample => sample.AllocatedBytes);
        var maxIndividualDraws = individual.Max(sample => sample.DrawCalls);
        var maxInstancedDraws = instanced.Max(sample => sample.DrawCalls);
        Passed = maxInstancedAllocation == 0 && maxInstancedDraws < maxIndividualDraws;

        var report = new Dictionary<string, object>
        {
            ["format"] = "nova3d.gltf-instancing-benchmark",
            ["version"] = 1,
            ["scene"] = new
            {
                models = ModelCount,
                placements = ModelCount * PlacementsPerModel,
                stage = $"{StageHalfWidth * 2:F0} x {StageHalfLength * 2:F0} units",
                cascades = CascadedShadowMap.CascadeCount,
                shadowResolution = _shadows.Resolution,
                width = _device.PresentationParameters.BackBufferWidth,
                height = _device.PresentationParameters.BackBufferHeight,
                adapter = GraphicsAdapter.DefaultAdapter.Description,
                rounds = Rounds,
                samplesPerRound = SampleFrames
            },
            ["individual"] = Describe(individual),
            ["instanced"] = Describe(instanced),
            ["pairedRoundP95Ratio"] = new
            {
                drawCpu = Median(cpuRatios),
                frameInterval = Median(frameRatios)
            },
            ["passed"] = Passed
        };
        Directory.CreateDirectory(Path.GetDirectoryName(_reportPath)!);
        File.WriteAllText(_reportPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        Summary = string.Format(CultureInfo.InvariantCulture,
            "INSTANCING BENCHMARK {0} | placements {1} | draws avg {2:F0} -> {3:F0} | max {4} -> {5} | " +
            "shadow draws avg {6:F0} -> {7:F0} | draw CPU p50 {8:F2} -> {9:F2} ms, p95 {10:F2} -> {11:F2} ms | " +
            "frame p50 {12:F2} -> {13:F2} ms, p95 {14:F2} -> {15:F2} ms | paired p95 ratio CPU {16:F2}, frame {17:F2} | " +
            "steady draw alloc max {18} -> {19} B | {20}",
            Passed ? "PASS" : "FAIL", ModelCount * PlacementsPerModel,
            individual.Average(sample => sample.DrawCalls), instanced.Average(sample => sample.DrawCalls),
            maxIndividualDraws, maxInstancedDraws,
            individual.Average(sample => sample.ShadowDrawCalls), instanced.Average(sample => sample.ShadowDrawCalls),
            P(individual, -1, sample => sample.DrawCpuMilliseconds, 50), P(instanced, -1, sample => sample.DrawCpuMilliseconds, 50),
            P(individual, -1, sample => sample.DrawCpuMilliseconds, 95), P(instanced, -1, sample => sample.DrawCpuMilliseconds, 95),
            P(individual, -1, sample => sample.FrameIntervalMilliseconds, 50), P(instanced, -1, sample => sample.FrameIntervalMilliseconds, 50),
            P(individual, -1, sample => sample.FrameIntervalMilliseconds, 95), P(instanced, -1, sample => sample.FrameIntervalMilliseconds, 95),
            Median(cpuRatios), Median(frameRatios),
            maxIndividualAllocation, maxInstancedAllocation, _reportPath);
    }

    private static object Describe(List<FrameSample> samples) => new
    {
        frames = samples.Count,
        drawCalls = new { average = samples.Average(s => s.DrawCalls), maximum = samples.Max(s => s.DrawCalls) },
        shadowDrawCalls = new { average = samples.Average(s => s.ShadowDrawCalls), maximum = samples.Max(s => s.ShadowDrawCalls) },
        triangles = new { average = samples.Average(s => (double)s.Triangles), maximum = samples.Max(s => s.Triangles) },
        drawCpuMilliseconds = Stats(samples, s => s.DrawCpuMilliseconds),
        frameIntervalMilliseconds = Stats(samples, s => s.FrameIntervalMilliseconds),
        drawAllocatedBytes = new
        {
            average = samples.Average(s => (double)s.AllocatedBytes),
            maximum = samples.Max(s => s.AllocatedBytes),
            steadyStateMaximum = samples.Where(s => s.Round > 0).Max(s => s.AllocatedBytes),
            allocatingFrames = samples.Count(s => s.AllocatedBytes > 0)
        }
    };

    private static object Stats(List<FrameSample> samples, Func<FrameSample, double> value) => new
    {
        average = samples.Average(value),
        p50 = P(samples, -1, value, 50),
        p95 = P(samples, -1, value, 95),
        maximum = samples.Max(value)
    };

    private static double P(List<FrameSample> samples, int round, Func<FrameSample, double> value, int percentile)
    {
        var values = samples.Where(sample => round < 0 || sample.Round == round).Select(value).Order().ToArray();
        var index = (int)Math.Ceiling(percentile / 100d * values.Length) - 1;
        return values[Math.Clamp(index, 0, values.Length - 1)];
    }

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) * 0.5;
    }

    /// <summary>Eight low-poly prop kinds in six tints and proportions each (1-3 nodes).</summary>
    private static void WriteModel(string path, int index)
    {
        var kind = index % 8;
        var variant = index / 8;
        var tint = 0.8f + variant * 0.06f;
        var size = 0.8f + variant * 0.1f;
        Vector4 Color(float r, float g, float b) => new(r * tint, g * tint, b * tint, 1f);
        var scale = new Vector3(size);
        LowPolyMaterial[] materials;
        LowPolyNode[] nodes;
        switch (kind)
        {
            case 0: // palm
                materials = new[]
                {
                    new LowPolyMaterial("Trunk", Color(0.45f, 0.32f, 0.2f), 0f, 0.9f),
                    new LowPolyMaterial("Leaves", Color(0.2f, 0.55f, 0.18f), 0f, 0.7f, DoubleSided: true)
                };
                nodes = new[]
                {
                    new LowPolyNode("Trunk", LowPolyMesh.Prism(6, 0.3f, 0.2f, 0f, 5f), 0, Vector3.Zero, Quaternion.Identity, scale),
                    new LowPolyNode("Crown", LowPolyMesh.Octahedron(Vector3.Zero, new Vector3(2.4f, 0.6f, 2.4f)), 1,
                        new Vector3(0f, 5f * size, 0f), Quaternion.Identity, scale)
                };
                break;
            case 1: // shrub
                materials = new[] { new LowPolyMaterial("Shrub", Color(0.25f, 0.5f, 0.2f), 0f, 0.8f) };
                nodes = new[]
                {
                    new LowPolyNode("Shrub", LowPolyMesh.Octahedron(new Vector3(0f, 0.7f, 0f), new Vector3(1.2f, 0.8f, 1.1f)), 0,
                        Vector3.Zero, Quaternion.Identity, scale)
                };
                break;
            case 2: // house
                materials = new[]
                {
                    new LowPolyMaterial("Wall", Color(0.85f, 0.8f, 0.7f), 0f, 0.85f),
                    new LowPolyMaterial("Roof", Color(0.6f, 0.2f, 0.12f), 0f, 0.6f)
                };
                nodes = new[]
                {
                    new LowPolyNode("Walls", LowPolyMesh.Box(new Vector3(-2f, 0f, -1.5f), new Vector3(2f, 2.4f, 1.5f)), 0,
                        Vector3.Zero, Quaternion.Identity, scale),
                    new LowPolyNode("Roof", LowPolyMesh.Pyramid(2.4f, 0f, 1.6f), 1, new Vector3(0f, 2.4f * size, 0f),
                        Quaternion.Identity, new Vector3(size * 1.05f, size, size * 0.8f))
                };
                break;
            case 3: // container
                materials = new[] { new LowPolyMaterial("Steel", Color(0.2f + variant * 0.1f, 0.35f, 0.55f - variant * 0.05f), 0.6f, 0.45f) };
                nodes = new[]
                {
                    new LowPolyNode("Container", LowPolyMesh.Box(new Vector3(-3f, 0f, -1.2f), new Vector3(3f, 2.6f, 1.2f)), 0,
                        Vector3.Zero, Quaternion.Identity, scale)
                };
                break;
            case 4: // tower
                materials = new[]
                {
                    new LowPolyMaterial("Stone", Color(0.6f, 0.58f, 0.55f), 0f, 0.9f),
                    new LowPolyMaterial("Cap", Color(0.3f, 0.3f, 0.35f), 0.4f, 0.5f)
                };
                nodes = new[]
                {
                    new LowPolyNode("Shaft", LowPolyMesh.Prism(8, 1.2f, 1f, 0f, 6f), 0, Vector3.Zero, Quaternion.Identity, scale),
                    new LowPolyNode("Cap", LowPolyMesh.Prism(8, 1.4f, 0f, 0f, 2f), 1, new Vector3(0f, 6f * size, 0f),
                        Quaternion.Identity, scale)
                };
                break;
            case 5: // crate stack
                materials = new[] { new LowPolyMaterial("Wood", Color(0.6f, 0.45f, 0.25f), 0f, 0.8f) };
                var crate = LowPolyMesh.Box(new Vector3(-0.6f, 0f, -0.6f), new Vector3(0.6f, 1.2f, 0.6f));
                nodes = new[]
                {
                    new LowPolyNode("Crate A", crate, 0, new Vector3(-0.7f, 0f, 0f), Quaternion.Identity, scale),
                    new LowPolyNode("Crate B", crate, 0, new Vector3(0.7f, 0f, 0.1f), Quaternion.CreateFromAxisAngle(Vector3.Up, 0.3f), scale),
                    new LowPolyNode("Crate C", crate, 0, new Vector3(0f, 1.2f * size, 0f), Quaternion.CreateFromAxisAngle(Vector3.Up, 0.6f), scale)
                };
                break;
            case 6: // rock
                materials = new[] { new LowPolyMaterial("Rock", Color(0.45f, 0.43f, 0.4f), 0f, 0.95f) };
                nodes = new[]
                {
                    new LowPolyNode("Rock", LowPolyMesh.Octahedron(new Vector3(0f, 0.5f, 0f), new Vector3(1.7f, 0.9f, 1.3f)), 0,
                        Vector3.Zero, Quaternion.CreateFromAxisAngle(Vector3.Up, 0.4f), scale)
                };
                break;
            default: // silo
                materials = new[]
                {
                    new LowPolyMaterial("Silo", Color(0.75f, 0.75f, 0.72f), 0.5f, 0.4f),
                    new LowPolyMaterial("Base", Color(0.35f, 0.33f, 0.3f), 0f, 0.9f)
                };
                nodes = new[]
                {
                    new LowPolyNode("Tank", LowPolyMesh.Prism(12, 1.5f, 1.5f, 0.4f, 3.4f), 0, Vector3.Zero, Quaternion.Identity, scale),
                    new LowPolyNode("Base", LowPolyMesh.Box(new Vector3(-1.8f, 0f, -1.8f), new Vector3(1.8f, 0.4f, 1.8f)), 1,
                        Vector3.Zero, Quaternion.Identity, scale)
                };
                break;
        }
        LowPolyGlbWriter.Write(path, materials, nodes);
    }

    public void Dispose()
    {
        foreach (var batch in _batches) batch?.Dispose();
        foreach (var renderer in _individual) renderer?.Dispose();
        _ground.Dispose();
        _groundModel.Dispose();
        foreach (var model in _models) model?.Dispose();
        _shadows.Dispose();
        _environment.Dispose();
        _fixtures.Dispose();
    }

    private readonly record struct FrameSample(int Round, double DrawCpuMilliseconds, double FrameIntervalMilliseconds,
        int DrawCalls, int ShadowDrawCalls, long Triangles, long AllocatedBytes);
}
