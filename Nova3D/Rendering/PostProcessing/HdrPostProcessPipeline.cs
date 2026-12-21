using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.PostProcessing;

/// <summary>
/// HDR scene target followed by bloom, FXAA, tone mapping (<see cref="ToneMapping.Aces"/>
/// by default, or <see cref="ToneMapping.None"/> for a display-space scene), optional
/// colour grading and final composition.
/// </summary>
public sealed class HdrPostProcessPipeline : IDisposable
{
    private readonly GraphicsDevice _device;
    private readonly Effect _effect;
    private readonly SpriteBatch _spriteBatch;
    private RenderTarget2D? _hdrScene;
    private RenderTarget2D? _bloomA;
    private RenderTarget2D? _bloomB;
    private bool _sceneActive;

    public HdrPostProcessPipeline(GraphicsDevice device, Effect effect)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        _effect = effect ?? throw new ArgumentNullException(nameof(effect));
        _spriteBatch = new SpriteBatch(device);
    }

    /// <summary>Technique used while <see cref="Grading"/> is identity (the 0.4 composition).</summary>
    public const string CompositeTechnique = "CompositeFinal";

    /// <summary>Technique used for a non-identity grade without a LUT.</summary>
    public const string GradedTechnique = "CompositeGraded";

    /// <summary>Technique used for a non-identity grade with a LUT.</summary>
    public const string GradedLutTechnique = "CompositeGradedLut";

    /// <summary>Technique used with <see cref="ToneMapping.None"/> while <see cref="Grading"/> is identity.</summary>
    public const string DisplayTechnique = "CompositeDisplay";

    /// <summary>Technique used with <see cref="ToneMapping.None"/> for a non-identity grade without a LUT.</summary>
    public const string DisplayGradedTechnique = "CompositeDisplayGraded";

    /// <summary>Technique used with <see cref="ToneMapping.None"/> for a non-identity grade with a LUT.</summary>
    public const string DisplayGradedLutTechnique = "CompositeDisplayGradedLut";

    private ToneMapping _toneMapping = ToneMapping.Aces;

    /// <summary>
    /// Scene-linear multiplier before the ACES curve (<see cref="ToneMapping.Aces"/>
    /// only). <see cref="ToneMapping.None"/> ignores it; use
    /// <see cref="ColorGrading.ExposureStops"/> for a linear exposure change there.
    /// </summary>
    public float Exposure { get; set; } = 0.95f;

    /// <summary>
    /// Bloom added before tone mapping. At 0 the extract and blur passes are
    /// skipped (three fewer draws); the output is the same.
    /// </summary>
    public float BloomStrength { get; set; } = 0.12f;

    /// <summary>
    /// Tone curve of the composite. <see cref="ToneMapping.Aces"/> (default) is
    /// the 0.4 output. Use <see cref="ToneMapping.None"/> when the scene shaders
    /// already write final display colour, so that grading, bloom and FXAA run
    /// without a second tone mapping. <c>None</c> needs the <c>PostProcess.fx</c>
    /// shipped with this package (older game copies lack its techniques).
    /// </summary>
    public ToneMapping ToneMapping
    {
        get => _toneMapping;
        set
        {
            if (value is not (ToneMapping.Aces or ToneMapping.None))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown tone mapping.");
            _toneMapping = value;
        }
    }

    /// <summary>
    /// FXAA in the composite (default true). When false the composite reads the
    /// scene texel unfiltered; works with every <c>PostProcess.fx</c> copy.
    /// </summary>
    public bool Fxaa { get; set; } = true;

    /// <summary>
    /// Colour grade applied in the final composition; identity by default.
    /// Mutate it in place (allocation free). A non-identity grade needs the
    /// <c>PostProcess.fx</c> that declares the <c>CompositeGraded</c> techniques
    /// (shipped with this package; older game copies lack them).
    /// </summary>
    public ColorGrading Grading { get; } = new();

    /// <summary>Composition technique used by the last <see cref="EndScene"/>.</summary>
    public string LastCompositeTechnique { get; private set; } = CompositeTechnique;

    /// <summary>
    /// Test hook: routes even an identity grade through the graded technique, to
    /// prove that identity grading renders the same pixels as no grading.
    /// </summary>
    internal bool ForceGradedComposite { get; set; }

    public void BeginScene(Color clearColor)
    {
        if (_sceneActive) throw new InvalidOperationException("The HDR scene has already begun.");
        EnsureTargets();
        _device.SetRenderTarget(_hdrScene);
        _device.Clear(clearColor);
        _sceneActive = true;
    }

    public void EndScene(RenderStatistics? statistics = null)
    {
        if (!_sceneActive) throw new InvalidOperationException("BeginScene must be called before EndScene.");
        var halfRect = new Rectangle(0, 0, _bloomA!.Width, _bloomA.Height);

        if (BloomStrength != 0f)
        {
            _device.SetRenderTarget(_bloomA);
            _device.Clear(Color.Transparent);
            DrawFullscreen(_hdrScene!, halfRect, "ExtractBloom", statistics);

            _device.SetRenderTarget(_bloomB);
            _device.Clear(Color.Transparent);
            _effect.Parameters["SourceTexelSize"].SetValue(new Vector2(1f / _bloomA.Width, 1f / _bloomA.Height));
            DrawFullscreen(_bloomA, halfRect, "BlurH", statistics);

            _device.SetRenderTarget(_bloomA);
            _device.Clear(Color.Transparent);
            DrawFullscreen(_bloomB!, halfRect, "BlurV", statistics);
        }

        _device.SetRenderTarget(null);
        // FXAA off: a zero texel size makes every neighbour tap the centre texel,
        // so the FXAA contrast is 0 and the composite reads the texel unfiltered.
        _effect.Parameters["SourceTexelSize"].SetValue(Fxaa
            ? new Vector2(1f / _hdrScene!.Width, 1f / _hdrScene.Height)
            : Vector2.Zero);
        // At BloomStrength 0 the stale bloom texture (8-bit, always finite) is multiplied by 0.
        _effect.Parameters["BloomTexture"].SetValue(_bloomA);
        var display = _toneMapping == ToneMapping.None;
        _effect.Parameters["Exposure"].SetValue(display ? Grading.ExposureScale : Exposure * Grading.ExposureScale);
        _effect.Parameters["BloomStrength"].SetValue(BloomStrength);
        var graded = ForceGradedComposite || !Grading.IsIdentity;
        var technique = graded
            ? Grading.Lut is null ? display ? DisplayGradedTechnique : GradedTechnique
                : display ? DisplayGradedLutTechnique : GradedLutTechnique
            : display ? DisplayTechnique : CompositeTechnique;
        if (technique != CompositeTechnique && _effect.Techniques[technique] is null)
        {
            _sceneActive = false;
            throw new InvalidOperationException(
                $"The post-process effect has no '{technique}' technique. " +
                (display ? "ToneMapping.None" : "Colour grading") + " needs the PostProcess.fx " +
                "shipped with this Nova3D package; refresh the game's Shaders/ copy (see Docs/shaders.md).");
        }
        if (graded) Grading.Apply(_effect);
        LastCompositeTechnique = technique;
        DrawFullscreen(_hdrScene!, new Rectangle(0, 0, _hdrScene!.Width, _hdrScene.Height),
            technique, statistics);
        _sceneActive = false;
    }

    private void EnsureTargets()
    {
        var width = _device.PresentationParameters.BackBufferWidth;
        var height = _device.PresentationParameters.BackBufferHeight;
        if (_hdrScene?.Width == width && _hdrScene.Height == height) return;
        ReleaseTargets();
        _hdrScene = new RenderTarget2D(_device, width, height, false, SurfaceFormat.HdrBlendable, DepthFormat.Depth24);
        _bloomA = new RenderTarget2D(_device, Math.Max(1, width / 2), Math.Max(1, height / 2),
            false, SurfaceFormat.Color, DepthFormat.None);
        _bloomB = new RenderTarget2D(_device, _bloomA.Width, _bloomA.Height,
            false, SurfaceFormat.Color, DepthFormat.None);
    }

    private void DrawFullscreen(Texture2D source, Rectangle destination, string technique,
        RenderStatistics? statistics)
    {
        var viewport = _device.Viewport;
        _effect.Parameters["MatrixTransform"].SetValue(
            Matrix.CreateOrthographicOffCenter(0f, viewport.Width, viewport.Height, 0f, 0f, 1f));
        _effect.CurrentTechnique = _effect.Techniques[technique];
        _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
            DepthStencilState.None, RasterizerState.CullNone, _effect);
        _spriteBatch.Draw(source, destination, Color.White);
        _spriteBatch.End();
        statistics?.RecordDraw(2);
    }

    private void ReleaseTargets()
    {
        _hdrScene?.Dispose();
        _bloomA?.Dispose();
        _bloomB?.Dispose();
        _hdrScene = null;
        _bloomA = null;
        _bloomB = null;
    }

    public void Dispose()
    {
        ReleaseTargets();
        _spriteBatch.Dispose();
    }
}
