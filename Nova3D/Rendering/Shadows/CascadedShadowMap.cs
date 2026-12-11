using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Rendering.Shadows;

public sealed class CascadedShadowMap : IDisposable
{
    public const int CascadeCount = 4;

    private readonly GraphicsDevice _device;
    private readonly RenderTarget2D[] _maps = new RenderTarget2D[CascadeCount];
    private readonly CascadeFrustumFitter _fitter = new();
    private readonly Matrix[] _lightViewProjections;
    private readonly float[] _splits;
    private readonly float[] _blendStarts;
    // Cached names: interpolating them in Apply allocated eight strings per call.
    private static readonly string[] LightViewProjectionNames =
        { "LightViewProjection0", "LightViewProjection1", "LightViewProjection2", "LightViewProjection3" };
    private static readonly string[] ShadowMapNames = { "ShadowMap0", "ShadowMap1", "ShadowMap2", "ShadowMap3" };

    public CascadedShadowMap(GraphicsDevice device, int resolution = 4096)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        if (resolution <= 0) throw new ArgumentOutOfRangeException(nameof(resolution));
        Resolution = resolution;
        _lightViewProjections = _fitter.LightViewProjections;
        _splits = _fitter.Splits;
        _blendStarts = _fitter.BlendStarts;
        for (var i = 0; i < CascadeCount; i++)
            _maps[i] = new RenderTarget2D(device, resolution, resolution, false, SurfaceFormat.Single,
                DepthFormat.Depth24, 0, RenderTargetUsage.DiscardContents);
        CasterRasterizer = new RasterizerState
        {
            CullMode = CullMode.CullClockwiseFace,
            DepthBias = 0.003f,
            SlopeScaleDepthBias = 4f
        };
    }

    public int Resolution { get; }
    public float SplitLambda { get; set; } = 0.76f;
    public float BlendStart { get; set; } = 0.88f;
    public float DepthPadding { get; set; } = 600f;
    public float FadeStart { get; set; } = 3100f;
    public float FadeEnd { get; set; } = 3200f;
    public RasterizerState CasterRasterizer { get; }
    public float DebugMaxXY { get; private set; }
    public float DebugMinZ { get; private set; }
    public float DebugMaxZ { get; private set; }

    public Matrix GetLightViewProjection(int cascade) => _lightViewProjections[ValidateCascade(cascade)];

    /// <summary>
    /// Fits the four cascades to <paramref name="camera"/>. Allocation-free in
    /// steady state: the camera frustum, corner and split arrays are owned by
    /// this instance. <see cref="Apply"/> is allocation-free as well.
    /// </summary>
    public void Update(Camera3D camera, NovaDirectionalLight light)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(light);
        _fitter.Fit(camera, light.Direction, Resolution, SplitLambda, BlendStart, DepthPadding);
        DebugMaxXY = _fitter.DebugMaxXY;
        DebugMinZ = _fitter.DebugMinZ;
        DebugMaxZ = _fitter.DebugMaxZ;
    }

    public void BeginCascade(int cascade)
    {
        _device.SetRenderTarget(_maps[ValidateCascade(cascade)]);
        _device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, Color.White, 1f, 0);
        _device.DepthStencilState = DepthStencilState.Default;
        _device.BlendState = BlendState.Opaque;
        _device.RasterizerState = CasterRasterizer;
    }

    public void End() => _device.SetRenderTarget(null);

    public void Apply(Effect effect, int debugMode = 0)
    {
        ArgumentNullException.ThrowIfNull(effect);
        for (var i = 0; i < CascadeCount; i++)
        {
            effect.Parameters[LightViewProjectionNames[i]]?.SetValue(_lightViewProjections[i]);
            effect.Parameters[ShadowMapNames[i]]?.SetValue(_maps[i]);
        }
        effect.Parameters["ShadowMapTexelSize"]?.SetValue(new Vector2(1f / Resolution));
        effect.Parameters["ShadowFadeRange"]?.SetValue(new Vector2(FadeStart, FadeEnd));
        effect.Parameters["CascadeSplits"]?.SetValue(new Vector4(_splits[0], _splits[1], _splits[2], _splits[3]));
        effect.Parameters["CascadeBlendStarts"]?.SetValue(new Vector4(_blendStarts[0], _blendStarts[1], _blendStarts[2], _blendStarts[3]));
        effect.Parameters["ShadowDebugMode"]?.SetValue((float)debugMode);
    }

    public void Dispose()
    {
        foreach (var map in _maps) map.Dispose();
        CasterRasterizer.Dispose();
    }

    private static int ValidateCascade(int cascade)
    {
        if ((uint)cascade >= CascadeCount) throw new ArgumentOutOfRangeException(nameof(cascade));
        return cascade;
    }
}
