using Nova3D.Benchmarks.CityBenchmark;
using Nova3D.Benchmarks.UiBenchmark;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Production.Assets;
using Nova3D.Resources;
using Nova3D.Production.Configuration;
using Nova3D.Production.Logging;
using Nova3D.Production.VisualTesting;
using Nova3D.Rendering.PostProcessing;
using Nova3D.UI.Gum;
using Nova3D.Benchmarks.Validation.Pbr;
using Nova3D.Benchmarks.Validation.VisualCoverage;
using Nova3D.Benchmarks.Validation.Performance;
using Nova3D.Benchmarks.Validation.Instancing;
using Nova3D.Benchmarks.Validation.Particles;
using Nova3D.Benchmarks.Validation.Atmosphere;
using System.Diagnostics;

namespace Nova3D.Benchmarks;

public enum VisualBenchmarkScene
{
    City,
    Pbr,
    Gltf,
    GltfInstanced,
    Particles,
    Atmosphere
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
    private AtmosphereVisualScene? _atmosphereScene;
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
                    VisualBenchmarkScene.Atmosphere => "atmosphere-grading",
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
            case VisualBenchmarkScene.Atmosphere:
                _atmosphereScene = new AtmosphereVisualScene(
                    GraphicsDevice,
                    _shaders.Get("pbr"),
                    _shaders.Get("shadow-depth"),
                    _shaders.Get("instanced-shadow"),
                    _shaders.Get("large-terrain"),
                    _shaders.Get("vegetation"),
                    _shaders.Get("water"),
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
            _atmosphereScene?.Update();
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
        _atmosphereScene?.Draw();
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
            if (_atmosphereScene is not null)
                AssertAtmosphereScene(captureResult);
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

    /// <summary>
    /// The atmosphere capture asserts, by re-rendering the same state with other
    /// settings: fog leaves near surfaces untouched and drives far surfaces of
    /// every shader family to the background fog colour (which they visibly differ
    /// from without fog); height falloff thins fog with altitude; an identity grade
    /// through the graded technique renders the same pixels as no grade, an identity
    /// LUT stays within 2/255 and zero saturation is grey; IBL intensity and tint
    /// scale the ambient light; storm water parameters change the water; the water
    /// wave phase follows the integral of a ramping WaveSpeed (F25); ToneMapping.None
    /// with an identity grade reproduces its display-space input (F27); the IBL
    /// contract holds; and animating all of it allocates nothing.
    /// </summary>
    private void AssertAtmosphereScene(VisualCaptureResult captureResult)
    {
        AtmosphereVisualScene scene = _atmosphereScene!;
        int width = captureResult.Metadata.Width;
        int height = captureResult.Metadata.Height;
        Viewport viewport = GraphicsDevice.Viewport;
        bool passed = true;

        Color[] Render(Action configure)
        {
            scene.ApplyNeutral();
            configure();
            GraphicsDevice.Clear(new Color(18, 22, 30));
            scene.Render();
            Color[] pixels = new Color[width * height];
            GraphicsDevice.GetBackBufferData(pixels);
            return pixels;
        }
        Vector3 Mean(Color[] pixels, Vector2 point, int radius = 1) =>
            AtmosphereProbes.Mean(pixels, width, height, point, radius);

        // 1. Fog convergence on every shader family, linear fog 120 -> 400 units.
        Color[] off = Render(() => { });
        Color[] fogged = Render(() => scene.Fog.SetLinear(AtmosphereVisualScene.FogColor,
            AtmosphereVisualScene.ProbeFogStart, AtmosphereVisualScene.ProbeFogEnd));
        var skyPoint = new Vector2(width * 0.5f, 10f);
        Vector3 skyOff = Mean(off, skyPoint);
        Vector3 skyFog = Mean(fogged, skyPoint);
        var details = new List<string>();
        bool fogPassed = true;
        foreach (FogProbeTarget target in AtmosphereVisualScene.Targets)
        {
            (Vector2 near, bool nearVisible) = scene.Project(target.Near, viewport);
            (Vector2 far, bool farVisible) = scene.Project(target.Far, viewport);
            float nearDelta = AtmosphereProbes.MaxChannelDelta(Mean(off, near), Mean(fogged, near));
            float farToSky = AtmosphereProbes.MaxChannelDelta(Mean(fogged, far), skyFog);
            float farContrast = AtmosphereProbes.MaxChannelDelta(Mean(off, far), skyOff);
            bool ok = nearVisible && farVisible && nearDelta <= 1f && farToSky <= 3f && farContrast >= 12f;
            fogPassed &= ok;
            details.Add($"{target.Family} near {nearDelta:F1} far->fog {farToSky:F1} (no fog {farContrast:F0})" +
                        (ok ? "" : $" FAIL at ({near.X:F0},{near.Y:F0})/({far.X:F0},{far.Y:F0})"));
        }
        Report(fogPassed, $"FOG CONVERGENCE {(fogPassed ? "PASS" : "FAIL")} | near max delta <= 1, far within 3/255 of fog " +
            $"background, far visible without fog (>= 12) | {string.Join(" | ", details)}");
        passed &= fogPassed;

        // 2. Height falloff: the far pillar is less fogged at its top than at its base.
        Color[] heightFog = Render(() =>
        {
            scene.Fog.SetExponential(AtmosphereVisualScene.FogColor, 0.006f);
            scene.Fog.SetHeight(0f, 0.03f);
        });
        (Vector2 low, _) = scene.Project(AtmosphereVisualScene.HeightProbeLow, viewport);
        (Vector2 high, _) = scene.Project(AtmosphereVisualScene.HeightProbeHigh, viewport);
        Vector3 skyHeight = Mean(heightFog, skyPoint);
        float lowToFog = AtmosphereProbes.MaxChannelDelta(Mean(heightFog, low), skyHeight);
        float highToFog = AtmosphereProbes.MaxChannelDelta(Mean(heightFog, high), skyHeight);
        var cpuFog = new Nova3D.Rendering.Atmosphere.SceneFog();
        cpuFog.SetExponential(AtmosphereVisualScene.FogColor, 0.006f);
        cpuFog.SetHeight(0f, 0.03f);
        float cpuLow = cpuFog.Evaluate(scene.CameraPosition, AtmosphereVisualScene.HeightProbeLow);
        float cpuHigh = cpuFog.Evaluate(scene.CameraPosition, AtmosphereVisualScene.HeightProbeHigh);
        bool heightPassed = highToFog >= lowToFog + 10f && cpuHigh < cpuLow;
        Report(heightPassed, $"HEIGHT FOG PROBE {(heightPassed ? "PASS" : "FAIL")} | distance to fog colour: base {lowToFog:F1}, " +
            $"top {highToFog:F1} (min +10) | CPU fog factor base {cpuLow:F3}, top {cpuHigh:F3}");
        passed &= heightPassed;

        // 3. Grading: identity through the graded technique is pixel-equal to no grade.
        void Storm()
        {
            scene.ApplyStormLook();
            scene.Post.Grading.Reset();
        }
        Color[] ungraded = Render(Storm);
        Color[] identityGraded = Render(() => { Storm(); scene.Post.ForceGradedComposite = true; });
        string forcedTechnique = scene.Post.LastCompositeTechnique;
        var identity = AtmosphereProbes.Compare(ungraded, identityGraded, 0);
        bool identityPassed = identity.Changed == 0 && forcedTechnique == Nova3D.Rendering.PostProcessing.HdrPostProcessPipeline.GradedTechnique;
        Report(identityPassed, $"GRADING IDENTITY PROBE {(identityPassed ? "PASS" : "FAIL")} | {forcedTechnique} vs CompositeFinal: " +
            $"{identity.Changed} pixels differ, max {identity.Maximum}");
        passed &= identityPassed;

        Color[] lutGraded = Render(() => { Storm(); scene.Post.Grading.Lut = scene.IdentityLut; });
        var lut = AtmosphereProbes.Compare(ungraded, lutGraded, 2);
        bool lutPassed = lut.Changed == 0 && scene.Post.LastCompositeTechnique == Nova3D.Rendering.PostProcessing.HdrPostProcessPipeline.GradedLutTechnique;
        Report(lutPassed, $"GRADING LUT PROBE {(lutPassed ? "PASS" : "FAIL")} | identity 16^3 LUT: {lut.Changed} pixels beyond 2/255, " +
            $"max {lut.Maximum}, mean {lut.Mean:F3}");
        passed &= lutPassed;

        Color[] grey = Render(() => { Storm(); scene.Post.Grading.Saturation = 0f; });
        int chroma = AtmosphereProbes.MaxChroma(grey);
        int stormChroma = AtmosphereProbes.MaxChroma(ungraded);
        bool greyPassed = chroma <= 1 && stormChroma >= 20;
        Report(greyPassed, $"GRADING SATURATION PROBE {(greyPassed ? "PASS" : "FAIL")} | saturation 0: max |R-G|,|G-B| {chroma} " +
            $"(max 1), ungraded {stormChroma}");
        passed &= greyPassed;

        // 4. IBL intensity and tint scale the ambient light (fog off, identity grade).
        (Vector2 pillar, _) = scene.Project(AtmosphereVisualScene.Targets[0].Near, viewport);
        Vector3 IblMean(float intensity, Vector3 tint) => Mean(Render(() =>
        {
            scene.Ibl.Intensity = intensity;
            scene.Ibl.Tint = tint;
        }), pillar, 4);
        Vector3 ibl0 = IblMean(0f, Vector3.One);
        Vector3 ibl1 = IblMean(1f, Vector3.One);
        Vector3 ibl3 = IblMean(3f, Vector3.One);
        Vector3 iblRed = IblMean(3f, new Vector3(1f, 0f, 0f));
        float l0 = AtmosphereProbes.Luma(ibl0), l1 = AtmosphereProbes.Luma(ibl1), l3 = AtmosphereProbes.Luma(ibl3);
        bool iblPassed = l1 >= l0 + 3f && l3 >= l1 + 3f && iblRed.Y < ibl3.Y - 3f && iblRed.Z < ibl3.Z - 3f &&
                         Math.Abs(iblRed.X - ibl3.X) < Math.Abs(iblRed.Y - ibl3.Y);
        Report(iblPassed, $"IBL SCALE PROBE {(iblPassed ? "PASS" : "FAIL")} | pillar luma at intensity 0/1/3: {l0:F1}/{l1:F1}/{l3:F1}" +
            $" | red tint x3 RGB ({iblRed.X:F0},{iblRed.Y:F0},{iblRed.Z:F0}) vs white ({ibl3.X:F0},{ibl3.Y:F0},{ibl3.Z:F0})");
        passed &= iblPassed;

        // 5. Storm water parameters change the water.
        (Vector2 water, _) = scene.Project(AtmosphereVisualScene.Targets[4].Near, viewport);
        Vector3 waterDefault = Mean(off, water, 6);
        Vector3 waterStorm = Mean(Render(() =>
        {
            scene.ApplyStormLook();
            scene.Fog.Reset();
            scene.Post.Grading.Reset();
            scene.Ibl.Intensity = 1f;
            scene.Ibl.Tint = Vector3.One;
        }), water, 6);
        float waterDelta = AtmosphereProbes.MaxChannelDelta(waterDefault, waterStorm);
        bool waterPassed = waterDelta >= 8f;
        Report(waterPassed, $"WATER PARAMETER PROBE {(waterPassed ? "PASS" : "FAIL")} | storm vs default water mean delta {waterDelta:F1} (min 8)");
        passed &= waterPassed;

        // 5b. F25: the wave phase follows the integral of WaveSpeed (no race, never backwards).
        WavePhaseProbeResult phase = scene.ProbeWavePhase();
        Report(phase.Passed, $"WATER PHASE PROBE {(phase.Passed ? "PASS" : "FAIL")} | speed 1 -> 2 over 25 s at 220 s, " +
            $"2 -> 0.5 over 10 s at 260 s | phase rate {phase.MinRate:F2} to {phase.MaxRate:F2} per s, worst excess over the " +
            $"speed band {phase.WorstExcess:F3} at {phase.WorstTime:F2} s (max 0.02) | final phase {phase.FinalPhase:F1} | " +
            $"{phase.Allocated} B over {290 * 60} applies");
        passed &= phase.Passed;

        // 5c. F27: a display-space scene through the composite, compared with its
        // input: the same frame drawn into the same kind of HDR target (so blending
        // accumulates at the same precision) and copied unfiltered to 8 bits.
        using (RenderTarget2D direct = new(GraphicsDevice, width, height, false, SurfaceFormat.HdrBlendable, DepthFormat.Depth24))
        using (RenderTarget2D quantized = new(GraphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.None))
        using (SpriteBatch copy = new(GraphicsDevice))
        {
            scene.ApplyNeutral();
            scene.RenderWithoutPost(direct);
            GraphicsDevice.SetRenderTarget(quantized);
            copy.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None,
                RasterizerState.CullNone);
            copy.Draw(direct, Vector2.Zero, Color.White);
            copy.End();
            GraphicsDevice.SetRenderTarget(null);
            Color[] input = new Color[width * height];
            quantized.GetData(input);
            HdrPostProcessPipeline post = scene.Post;
            float exposure = post.Exposure, bloom = post.BloomStrength;
            // The defect: ACES (the default, kept bit-identical) re-maps the display-space input.
            Color[] aces = Render(() => { });
            var acesDelta = AtmosphereProbes.Compare(input, aces, 1);
            Color[] acesFlat = Render(() => { post.Exposure = 1f; post.BloomStrength = 0f; post.Fxaa = false; });
            var acesFlatDelta = AtmosphereProbes.Compare(input, acesFlat, 1);
            // The fix: ToneMapping.None with an identity grade, no bloom and no FXAA is the input.
            void Display()
            {
                post.ToneMapping = ToneMapping.None;
                post.BloomStrength = 0f;
                post.Fxaa = false;
            }
            Color[] none = Render(Display);
            string noneTechnique = post.LastCompositeTechnique;
            var noneDelta = AtmosphereProbes.Compare(input, none, 1);
            Color[] noneForced = Render(() => { Display(); post.ForceGradedComposite = true; });
            string forcedDisplayTechnique = post.LastCompositeTechnique;
            var noneForcedDelta = AtmosphereProbes.Compare(none, noneForced, 0);
            Color[] noneLut = Render(() => { Display(); post.Grading.Lut = scene.IdentityLut; });
            string lutDisplayTechnique = post.LastCompositeTechnique;
            var noneLutDelta = AtmosphereProbes.Compare(none, noneLut, 2);
            Color[] noneStorm = Render(() => { Display(); post.Grading.Saturation = 0f; });
            int noneGrey = AtmosphereProbes.MaxChroma(noneStorm);
            post.ToneMapping = ToneMapping.Aces;
            post.Fxaa = true;
            post.Exposure = exposure;
            post.BloomStrength = bloom;
            bool tonePassed = acesDelta.Changed > 0 && noneDelta.Changed == 0 &&
                              noneTechnique == HdrPostProcessPipeline.DisplayTechnique &&
                              noneForcedDelta.Changed == 0 && forcedDisplayTechnique == HdrPostProcessPipeline.DisplayGradedTechnique &&
                              noneLutDelta.Changed == 0 && lutDisplayTechnique == HdrPostProcessPipeline.DisplayGradedLutTechnique &&
                              noneGrey <= 1;
            Report(tonePassed, $"TONE MAPPING PROBE {(tonePassed ? "PASS" : "FAIL")} | composite vs its display-space input: " +
                $"default ACES {acesDelta.Changed} pixels beyond 1/255 (max {acesDelta.Maximum}, mean {acesDelta.Mean:F2}), " +
                $"ACES at exposure 1 without bloom/FXAA {acesFlatDelta.Changed} (max {acesFlatDelta.Maximum}); " +
                $"None + identity {noneDelta.Changed} beyond 1/255 (max {noneDelta.Maximum}, mean {noneDelta.Mean:F3}, {noneTechnique}) | " +
                $"{forcedDisplayTechnique} identity vs {noneTechnique}: {noneForcedDelta.Changed} differ | " +
                $"{lutDisplayTechnique} identity LUT: {noneLutDelta.Changed} beyond 2/255 | None saturation 0 max chroma {noneGrey}");
            passed &= tonePassed;
        }

        // 6. IBL contract: ownership, validation, defaults and shader initialisers.
        var contract = new List<string>();
        void Check(bool condition, string name) { if (!condition) contract.Add(name); }
        void Throws(Action action, string name)
        {
            try { action(); contract.Add(name + " did not throw"); }
            catch (ArgumentException) { }
        }
        Check(scene.Ibl.OwnsTextures, "factory IBL owns textures");
        using (var borrowed = new Nova3D.Rendering.Lighting.ImageBasedLighting(scene.Ibl.EnvironmentMap, scene.Ibl.IrradianceMap,
                   scene.Ibl.PrefilteredMap, scene.Ibl.BrdfLut, scene.Ibl.PrefilteredMipCount))
        {
            Check(!borrowed.OwnsTextures && borrowed.Intensity == 1f && borrowed.Tint == Vector3.One, "borrowed defaults");
        }
        Check(!scene.Ibl.EnvironmentMap.IsDisposed, "borrowed dispose kept textures");
        var uniform = Nova3D.Rendering.Lighting.ImageBasedLighting.CreateUniform(GraphicsDevice, new Vector3(0.4f), 4);
        Check(uniform.PrefilteredMipCount == 3, "uniform mip count");
        uniform.Dispose();
        Check(uniform.EnvironmentMap.IsDisposed && uniform.IrradianceMap.IsDisposed && uniform.PrefilteredMap.IsDisposed &&
              uniform.BrdfLut.IsDisposed, "factory dispose releases textures");
        Throws(() => scene.Ibl.Intensity = -0.1f, "negative intensity");
        Throws(() => scene.Ibl.Intensity = float.NaN, "NaN intensity");
        Throws(() => scene.Ibl.Tint = new Vector3(1f, -1f, 1f), "negative tint");
        Throws(() => Nova3D.Rendering.Lighting.ImageBasedLighting.CreateGradient(GraphicsDevice, Vector3.One, Vector3.One,
            new Vector3(float.PositiveInfinity), 8), "infinite ground");
        Throws(() => Nova3D.Rendering.Lighting.ImageBasedLighting.CreateGradient(GraphicsDevice, Vector3.One, Vector3.One,
            Vector3.One, 12), "non power of two size");
        Throws(() => scene.Post.Grading.Lut = scene.Ibl.BrdfLut, "non-strip LUT");
        Check(scene.Post.ToneMapping == ToneMapping.Aces && scene.Post.Fxaa, "ACES and FXAA are the composite defaults");
        Throws(() => scene.Post.ToneMapping = (ToneMapping)7, "unknown tone mapping");
        Check(scene.UnboundParameterMissing is null, $"parameter {scene.UnboundParameterMissing} missing");
        Check(scene.UnboundParameterMaxAbs == 0f, $"unbound parameter value {scene.UnboundParameterMaxAbs} (expected 0 = default)");
        bool contractPassed = contract.Count == 0;
        Report(contractPassed, $"ATMOSPHERE CONTRACT {(contractPassed ? "PASS" : "FAIL")} | IBL ownership, validation, " +
            $"unbound fog/IBL-scale/water parameters load as 0 = default{(contractPassed ? "" : " | " + string.Join(", ", contract))}");
        passed &= contractPassed;

        // 7. Animating fog, grade, IBL scale and water every frame allocates nothing.
        bool allocationFree = scene.AllocationSamples > 0 && scene.MaxAllocation == 0;
        Report(allocationFree, $"ALLOCATION PROBE {(allocationFree ? "PASS" : "FAIL")} | frames {scene.AllocationSamples} | " +
            $"parameter changes + shadows + PBR/instanced/terrain/vegetation/water/particles + graded post max {scene.MaxAllocation} B ({scene.AllocationBreakdown})");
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
        _atmosphereScene?.Dispose();
        _atmosphereScene = null;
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
