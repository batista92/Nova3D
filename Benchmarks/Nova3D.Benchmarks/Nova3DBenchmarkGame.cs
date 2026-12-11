using Nova3D.Benchmarks.CityBenchmark;
using Nova3D.Benchmarks.UiBenchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Production.Assets;
using Nova3D.Resources;
using Nova3D.Production.Configuration;
using Nova3D.Production.Logging;
using Nova3D.Production.VisualTesting;
using Nova3D.UI.Gum;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Benchmarks.Validation.VisualCoverage;
using Nova3D.Benchmarks.Validation.Performance;
using Nova3D.Benchmarks.Validation.Instancing;
using Nova3D.Benchmarks.Validation.Particles;
using System.Diagnostics;

namespace Nova3D.Benchmarks;

public enum VisualBenchmarkScene
{
    City,
    Pbr,
    Gltf,
    GltfInstanced,
    Particles
}

public sealed class Nova3DBenchmarkGame : Game
{
    private readonly GraphicsDeviceManager _graphics;
    private readonly FileLogger _logger;
    private readonly FileAssetManager _fileAssets;
    private readonly Nova3DConfiguration _configuration;
    private LargeWorldScene? _scene;
    private PbrScene? _pbrScene;
    private GltfVisualScene? _gltfScene;
    private InstancedGltfVisualScene? _instancedScene;
    private GltfInstancingBenchmark? _instancingBenchmark;
    private readonly string? _instancingReportPath;
    private ParticleVisualScene? _particleScene;
    private ParticleBenchmark? _particleBenchmark;
    private readonly string? _particleReportPath;
    private ResourceLibrary? _resources;
    private ShaderLibrary? _shaders;
    private GumUiSpike? _ui;
    private GumUiHost? _uiHost;
    private readonly string? _captureDirectory;
    private readonly VisualCapturePlan? _capturePlan;
    private VisualCaptureSession? _capture;
    private readonly VisualBenchmarkScene _captureScene;
    private PerformanceReportSession? _performance;
    private readonly string? _performanceReportPath;
    private double _lastUpdateCpuMilliseconds;
    private long _lastDrawStartTimestamp;
    private TimeSpan _benchmarkTotalTime;

    public Nova3DBenchmarkGame(
        string? captureDirectory = null,
        VisualBenchmarkScene captureScene = VisualBenchmarkScene.City,
        string? performanceReportPath = null,
        string? instancingReportPath = null,
        string? particleReportPath = null)
    {
        _captureDirectory = captureDirectory;
        _captureScene = captureScene;
        _performanceReportPath = performanceReportPath;
        _instancingReportPath = instancingReportPath;
        _particleReportPath = particleReportPath;
        _capturePlan = captureDirectory is null
            ? null
            : new VisualCapturePlan(
                captureScene switch
                {
                    VisualBenchmarkScene.City => "city-benchmark",
                    VisualBenchmarkScene.Pbr => "pbr-material-csm",
                    VisualBenchmarkScene.Gltf => "gltf-static-animated",
                    VisualBenchmarkScene.GltfInstanced => "gltf-instanced-csm",
                    VisualBenchmarkScene.Particles => "particles-effects",
                    _ => throw new ArgumentOutOfRangeException(nameof(captureScene))
                },
                1280,
                720,
                seed: 9127,
                fixedTimeStep: TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60),
                warmupFrames: captureScene == VisualBenchmarkScene.City ? 120 : 60);
        bool automatedBenchmark = _capturePlan is not null || performanceReportPath is not null ||
            instancingReportPath is not null || particleReportPath is not null;
        _logger = new FileLogger(Path.Combine(AppContext.BaseDirectory, "Logs", "nova3d-benchmarks.log"));
        _fileAssets = new FileAssetManager(_logger);
        _configuration = ConfigurationLoader.LoadOrDefault(
            Path.Combine(AppContext.BaseDirectory, "Config", "nova3d.json"), _logger);
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = automatedBenchmark ? 1280 : _configuration.Window.Width,
            PreferredBackBufferHeight = automatedBenchmark ? 720 : _configuration.Window.Height,
            SynchronizeWithVerticalRetrace = !automatedBenchmark && _configuration.Window.VSync,
            PreferMultiSampling = !automatedBenchmark,
            GraphicsProfile = GraphicsProfile.HiDef
        };

        _graphics.PreparingDeviceSettings += (_, args) =>
            args.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount =
                automatedBenchmark ? 0 : 4;

        Content.RootDirectory = "Content";
        IsFixedTimeStep = _capturePlan is not null;
        if (automatedBenchmark)
            InactiveSleepTime = TimeSpan.Zero;
        if (_capturePlan is not null)
            TargetElapsedTime = _capturePlan.FixedTimeStep;
        IsMouseVisible = !automatedBenchmark;
        Window.AllowUserResizing = !automatedBenchmark;
        Window.Title = "Nova3D - CityBenchmark";
        _logger.Log(LogLevel.Information, "Game", "Nova3D benchmark host initialized.");
    }

    protected override void Initialize()
    {
        base.Initialize();
        if (_capturePlan is not null)
        {
            _capture = new VisualCaptureSession(
                GraphicsDevice,
                _capturePlan,
                _captureDirectory!,
                backend: "DesktopGL");
            _logger.Log(LogLevel.Information, "Capture",
                $"Deterministic capture armed for frame {_capturePlan.CaptureFrame}.");
            return;
        }

        if (_instancingReportPath is not null || _particleReportPath is not null)
            return;

        if (_performanceReportPath is not null)
        {
            _performance = new PerformanceReportSession(GraphicsDevice, _performanceReportPath);
            _logger.Log(LogLevel.Information, "Performance", "Performance report session armed.");
            return;
        }

        _uiHost = new GumUiHost(this, new GumUiHostOptions
        {
            ScalingMode = GumUiScalingMode.Expand,
            InputMode = GumUiInputMode.Overlay,
            Accessibility = new GumUiAccessibilitySettings
            {
                TextScale = 1f,
                MinimumHitTarget = 44f,
                MinimumContrastRatio = 4.5f,
                ReducedMotion = true
            }
        });
        _ui = new GumUiSpike(_uiHost, Exit);
        _logger.Log(LogLevel.Information, "UI", "Gum U1 spike initialized.");
    }

    protected override void LoadContent()
    {
        _resources = new ResourceLibrary(Content);
        _shaders = new ShaderLibrary(_resources);
        _shaders.Load("large-world", "Shaders/LargeWorld");
        _shaders.Load("large-terrain", "Shaders/LargeTerrain");
        _shaders.Load("water", "Shaders/Water");
        _shaders.Load("vegetation", "Shaders/Vegetation");
        _shaders.Load("skybox", "Shaders/Skybox");
        _shaders.Load("shadow-depth", "Shaders/ShadowDepth");
        _shaders.Load("instanced-shadow", "Shaders/InstancedShadow");
        _shaders.Load("post-process", "Shaders/PostProcess");
        _shaders.Load("pbr", "Shaders/PBR");
        _shaders.Load("particles", "Shaders/Particles");
        if (_particleReportPath is not null)
        {
            _particleBenchmark = new ParticleBenchmark(GraphicsDevice, _shaders.Get("pbr"), _shaders.Get("particles"),
                _particleReportPath);
            _logger.Log(LogLevel.Information, "Game", "Particle benchmark loaded.");
            return;
        }
        if (_instancingReportPath is not null)
        {
            _instancingBenchmark = new GltfInstancingBenchmark(
                GraphicsDevice,
                _shaders.Get("pbr"),
                _shaders.Get("shadow-depth"),
                _shaders.Get("instanced-shadow"),
                _instancingReportPath);
            _logger.Log(LogLevel.Information, "Game", "glTF instancing benchmark loaded.");
            return;
        }
        switch (_captureScene)
        {
            case VisualBenchmarkScene.City:
                _scene = new LargeWorldScene(
                    GraphicsDevice,
                    _shaders.Get("large-world"),
                    _shaders.Get("large-terrain"),
                    _shaders.Get("water"),
                    _shaders.Get("vegetation"),
                    _shaders.Get("skybox"),
                    _shaders.Get("shadow-depth"),
                    _shaders.Get("instanced-shadow"),
                    _shaders.Get("post-process"),
                    _shaders.Get("pbr"),
                    _configuration,
                    _logger);
                break;
            case VisualBenchmarkScene.Pbr:
                _pbrScene = new PbrScene(
                    GraphicsDevice,
                    _shaders.Get("pbr"),
                    _shaders.Get("skybox"),
                    _shaders.Get("shadow-depth"));
                break;
            case VisualBenchmarkScene.Gltf:
                _gltfScene = new GltfVisualScene(
                    GraphicsDevice,
                    _shaders.Get("pbr"),
                    _shaders.Get("shadow-depth"));
                break;
            case VisualBenchmarkScene.GltfInstanced:
                _instancedScene = new InstancedGltfVisualScene(
                    GraphicsDevice,
                    _shaders.Get("pbr"),
                    _shaders.Get("shadow-depth"),
                    _shaders.Get("instanced-shadow"));
                break;
            case VisualBenchmarkScene.Particles:
                _particleScene = new ParticleVisualScene(
                    GraphicsDevice,
                    _shaders.Get("pbr"),
                    _shaders.Get("shadow-depth"),
                    _shaders.Get("post-process"),
                    _shaders.Get("particles"));
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
        _logger.Log(LogLevel.Information, "Game", $"{_captureScene} benchmark scene loaded.");
    }

    protected override void Update(GameTime gameTime)
    {
        // File-backed resources are polled and swapped on the graphics thread.
        _fileAssets.Update();
        if (_instancingBenchmark is not null || _particleBenchmark is not null)
        {
            base.Update(gameTime);
            return;
        }

        if (_capture is not null)
        {
            _scene?.Update(gameTime, Window, acceptInput: false);
            _pbrScene?.Update(gameTime, Window, acceptInput: false);
            _gltfScene?.Update(gameTime);
            _instancedScene?.Update();
            _particleScene?.Update();
            base.Update(gameTime);
            return;
        }

        if (_performance is not null)
        {
            TimeSpan step = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);
            _benchmarkTotalTime += step;
            long updateStart = Stopwatch.GetTimestamp();
            _scene?.Update(new GameTime(_benchmarkTotalTime, step), Window, acceptInput: false);
            _lastUpdateCpuMilliseconds = Stopwatch.GetElapsedTime(updateStart).TotalMilliseconds;
            base.Update(gameTime);
            return;
        }

        _uiHost?.Update(gameTime);
        if (_uiHost?.Navigation.BackPressed == true && !(_ui?.HandleBack() ?? false))
            Exit();
        if (_ui is not null && _scene is not null)
            _ui.Update(gameTime, _scene.HudMarkerPosition, _scene.View, _scene.Projection, GraphicsDevice.Viewport);
        if (_uiHost is null || !(_uiHost.CapturesMouse || _uiHost.CapturesKeyboard || _uiHost.CapturesGamePad))
            _scene?.Update(gameTime, Window);
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        long drawStart = Stopwatch.GetTimestamp();
        double frameIntervalMilliseconds = _lastDrawStartTimestamp == 0
            ? 0
            : Stopwatch.GetElapsedTime(_lastDrawStartTimestamp, drawStart).TotalMilliseconds;
        _lastDrawStartTimestamp = drawStart;
        GraphicsDevice.Clear(new Color(18, 22, 30));
        _scene?.Draw(GraphicsDevice.Viewport.AspectRatio);
        _pbrScene?.Draw(GraphicsDevice.Viewport.AspectRatio);
        _gltfScene?.Draw();
        _instancedScene?.Draw();
        _particleScene?.Draw();
        if (_particleBenchmark is not null)
        {
            _particleBenchmark.Draw();
            if (_particleBenchmark.Completed)
            {
                Console.WriteLine(_particleBenchmark.Summary);
                _logger.Log(_particleBenchmark.Passed ? LogLevel.Information : LogLevel.Error, "Performance",
                    _particleBenchmark.Summary);
                if (!_particleBenchmark.Passed)
                    ExitCode = 6;
                Exit();
            }
        }
        if (_instancingBenchmark is not null)
        {
            _instancingBenchmark.Draw();
            if (_instancingBenchmark.Completed)
            {
                Console.WriteLine(_instancingBenchmark.Summary);
                _logger.Log(_instancingBenchmark.Passed ? LogLevel.Information : LogLevel.Error, "Performance",
                    _instancingBenchmark.Summary);
                if (!_instancingBenchmark.Passed)
                    ExitCode = 5;
                Exit();
            }
        }
        double drawCpuMilliseconds = Stopwatch.GetElapsedTime(drawStart).TotalMilliseconds;
        _uiHost?.Draw();
        VisualCaptureResult? captureResult = _capture?.CompleteFrame();
        if (captureResult is not null)
        {
            string message = $"VISUAL CAPTURE PASS | frame {captureResult.Metadata.CaptureFrame} | " +
                $"{captureResult.Metadata.Width}x{captureResult.Metadata.Height} | {captureResult.ImagePath}";
            Console.WriteLine(message);
            _logger.Log(LogLevel.Information, "Capture", message);
            if (_pbrScene is not null)
                AssertShadowPresence(captureResult);
            if (_instancedScene is not null)
                AssertInstancedScene(captureResult);
            if (_particleScene is not null)
                AssertParticleScene(captureResult);
            Exit();
        }
        if (_performance is not null && _scene is not null)
        {
            PerformanceReport? report = _performance.Record(
                frameIntervalMilliseconds,
                _lastUpdateCpuMilliseconds,
                drawCpuMilliseconds,
                _scene.GetPerformanceSnapshot());
            if (report is not null)
            {
                string message = $"PERFORMANCE CAPTURE PASS | frames {report.SampleFrames} | " +
                    $"p95 {report.Metrics.FrameIntervalMilliseconds.P95:F3} ms | " +
                    $"draws {report.Metrics.DrawCalls.Maximum} | tris {report.Metrics.Triangles.Maximum} | " +
                    _performanceReportPath;
                Console.WriteLine(message);
                _logger.Log(LogLevel.Information, "Performance", message);
                Exit();
            }
        }
        base.Draw(gameTime);
    }

    /// <summary>
    /// Visual baselines alone accepted an unshadowed PBR scene for several
    /// releases, so the PBR capture also asserts that a cast shadow is present.
    /// The back buffer still holds the exact pixels the PNG was written from.
    /// </summary>
    private void AssertShadowPresence(VisualCaptureResult captureResult)
    {
        ShadowProbePoints points = _pbrScene!.GetShadowProbePoints(GraphicsDevice.Viewport);
        int width = captureResult.Metadata.Width;
        int height = captureResult.Metadata.Height;
        Color[] pixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(pixels);
        ShadowProbeResult result = ShadowPresenceProbe.Evaluate(pixels, width, height, points);
        Console.WriteLine(result.Message);
        _logger.Log(result.Passed ? LogLevel.Information : LogLevel.Error, "Capture", result.Message);
        if (!result.Passed)
            ExitCode = 3;
    }

    /// <summary>
    /// The instanced glTF capture asserts three things beyond its baseline: a cast
    /// shadow from an instanced caster on the ground, pixel parity with the same
    /// frame drawn through one GltfModelRenderer per placement, and zero managed
    /// allocation in CSM update/apply and batch submission after warm-up.
    /// </summary>
    private void AssertInstancedScene(VisualCaptureResult captureResult)
    {
        InstancedGltfVisualScene scene = _instancedScene!;
        int width = captureResult.Metadata.Width;
        int height = captureResult.Metadata.Height;
        Color[] instancedPixels = new Color[width * height];
        GraphicsDevice.GetBackBufferData(instancedPixels);
        bool passed = true;

        ShadowProbeResult shadow = ShadowPresenceProbe.Evaluate(
            instancedPixels, width, height, scene.GetShadowProbePoints(GraphicsDevice.Viewport));
        Console.WriteLine(shadow.Message);
        _logger.Log(shadow.Passed ? LogLevel.Information : LogLevel.Error, "Capture", shadow.Message);
        passed &= shadow.Passed;

        int instancedDraws = scene.InstancedDraws;
        int instancedShadowDraws = scene.InstancedShadowDraws;
        using RenderTarget2D reference = new(GraphicsDevice, width, height, false,
            SurfaceFormat.Color, DepthFormat.Depth24);
        (int referenceDraws, int referenceShadowDraws) = scene.DrawReference(reference);
        Color[] referencePixels = new Color[width * height];
        reference.GetData(referencePixels);
        InstancingParityResult parity = InstancingParityProbe.Evaluate(instancedPixels, referencePixels);
        string parityMessage = parity.Message + $" | lit draws {referenceDraws} -> {instancedDraws}" +
            $" | shadow draws {referenceShadowDraws} -> {instancedShadowDraws}";
        bool drawsReduced = instancedDraws < referenceDraws && instancedShadowDraws < referenceShadowDraws;
        Console.WriteLine(parityMessage);
        _logger.Log(parity.Passed && drawsReduced ? LogLevel.Information : LogLevel.Error, "Capture", parityMessage);
        passed &= parity.Passed && drawsReduced;

        bool allocationFree = scene.AllocationSamples > 0 && scene.MaxCascadeAllocation == 0 &&
                              scene.MaxBatchAllocation == 0;
        string allocationMessage = $"ALLOCATION PROBE {(allocationFree ? "PASS" : "FAIL")} | frames {scene.AllocationSamples}" +
            $" | CSM update+apply max {scene.MaxCascadeAllocation} B | instanced shadows+lit max {scene.MaxBatchAllocation} B";
        Console.WriteLine(allocationMessage);
        _logger.Log(allocationFree ? LogLevel.Information : LogLevel.Error, "Capture", allocationMessage);
        passed &= allocationFree;
        if (!passed)
            ExitCode = 4;
    }

    /// <summary>
    /// The particle capture asserts three things beyond its baseline, each by
    /// re-rendering the same simulation state without one part: the occluded burst
    /// behind the wall leaves every pixel unchanged (particles test scene depth),
    /// particles visibly change the frame, and the damage tint matches its
    /// reduced-flashing cap (0.2, not the requested 0.6). It also requires zero
    /// managed allocation in simulation, the transparent pass, particle draws and
    /// the overlay after warm-up.
    /// </summary>
    private void AssertParticleScene(VisualCaptureResult captureResult)
    {
        ParticleVisualScene scene = _particleScene!;
        int width = captureResult.Metadata.Width;
        int height = captureResult.Metadata.Height;
        Color[] captured = new Color[width * height];
        GraphicsDevice.GetBackBufferData(captured);
        bool passed = true;

        Color[] Render(ParticleSceneOmit omit)
        {
            GraphicsDevice.Clear(new Color(18, 22, 30));
            scene.DrawProbe(omit);
            Color[] pixels = new Color[width * height];
            GraphicsDevice.GetBackBufferData(pixels);
            return pixels;
        }

        (Vector2 center, bool inFront) = scene.ProjectOccludedCenter(GraphicsDevice.Viewport);
        bool centerOnScreen = inFront && center.X > 0 && center.Y > 0 && center.X < width && center.Y < height;
        int depthChanged = ParticleProbes.CountChanged(captured, Render(ParticleSceneOmit.OccludedEmitter), 2);
        // Without the wall the same burst must be clearly visible, so zero change
        // above proves the depth test rather than an invisible emitter.
        int unoccludedChanged = ParticleProbes.CountChanged(Render(ParticleSceneOmit.Props),
            Render(ParticleSceneOmit.Props | ParticleSceneOmit.OccludedEmitter), 8);
        bool depthPassed = centerOnScreen && scene.OccludedCount > 0 && depthChanged == 0 && unoccludedChanged >= 500;
        Report(depthPassed, $"PARTICLE DEPTH PROBE {(depthPassed ? "PASS" : "FAIL")} | occluded particles {scene.OccludedCount}" +
            $" at ({center.X:F0}, {center.Y:F0}) | pixels changed behind the wall {depthChanged}, without the wall {unoccludedChanged}");
        passed &= depthPassed;

        int particleChanged = ParticleProbes.CountChanged(captured, Render(ParticleSceneOmit.AllParticles), 8);
        double fraction = particleChanged / (double)captured.Length;
        bool presence = fraction >= 0.02 && scene.ParticleDraws == 3;
        Report(presence, $"PARTICLE PRESENCE {(presence ? "PASS" : "FAIL")} | {scene.ParticleCount} particles in " +
            $"{scene.ParticleDraws} draws | {fraction:P1} of pixels changed");
        passed &= presence;

        OverlayProbeResult overlay = ParticleProbes.EvaluateOverlay(captured, Render(ParticleSceneOmit.Overlay),
            ParticleVisualScene.OverlayColor, ParticleVisualScene.OverlayCap);
        bool overlayPassed = overlay.Passed && Math.Abs(scene.OverlayIntensity - ParticleVisualScene.OverlayCap) < 1e-6f;
        Report(overlayPassed, $"OVERLAY CAP PROBE {(overlayPassed ? "PASS" : "FAIL")} | requested {ParticleVisualScene.OverlayRequest}" +
            $", cap {ParticleVisualScene.OverlayCap}, drawn {scene.OverlayIntensity} | {overlay.Message}");
        passed &= overlayPassed;

        bool allocationFree = scene.AllocationSamples > 0 && scene.MaxAllocation == 0;
        Report(allocationFree, $"ALLOCATION PROBE {(allocationFree ? "PASS" : "FAIL")} | frames {scene.AllocationSamples}" +
            $" | simulation + transparent pass + particles + overlay max {scene.MaxAllocation} B");
        passed &= allocationFree;
        if (!passed)
            ExitCode = 4;

        void Report(bool ok, string message)
        {
            Console.WriteLine(message);
            _logger.Log(ok ? LogLevel.Information : LogLevel.Error, "Capture", message);
        }
    }

    /// <summary>Process exit code: nonzero when a capture assertion failed.</summary>
    public int ExitCode { get; private set; }

    protected override void UnloadContent()
    {
        _ui?.Dispose();
        _ui = null;
        _uiHost?.Dispose();
        _uiHost = null;
        _scene?.Dispose();
        _scene = null;
        _pbrScene?.Dispose();
        _pbrScene = null;
        _gltfScene?.Dispose();
        _gltfScene = null;
        _instancedScene?.Dispose();
        _instancedScene = null;
        _instancingBenchmark?.Dispose();
        _instancingBenchmark = null;
        _particleScene?.Dispose();
        _particleScene = null;
        _particleBenchmark?.Dispose();
        _particleBenchmark = null;
        _shaders?.Clear();
        _shaders = null;
        _resources?.Clear();
        _resources = null;
        _logger.Log(LogLevel.Information, "Game", "Content unloaded.");
        base.UnloadContent();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _fileAssets.Dispose();
        _logger.Dispose();
    }
}
