using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Transparency;

/// <summary>
/// Full-screen tint or flash drawn over the current render target: lightning,
/// damage, fades. Call it after the world/post-processing output and before
/// the UI so menus and HUD stay readable on top of it.
/// </summary>
/// <remarks>
/// <para><see cref="MaxIntensity"/> is the accessibility cap: every request is
/// clamped to it before drawing. A game maps its own reduced-flashing setting to
/// it (for example 0.25, or 0 to disable flashes) and keeps the policy, flash
/// frequency included, in game code.</para>
/// <para>The overlay owns a <see cref="BasicEffect"/> and its blend state; dispose
/// it on the graphics thread. It neither reads nor writes depth.</para>
/// </remarks>
public sealed class ScreenOverlay : IDisposable
{
    private readonly BasicEffect _effect;
    private readonly BlendState _additive;
    private readonly VertexPositionColor[] _vertices = new VertexPositionColor[3];
    private float _maxIntensity = 1f;
    private bool _disposed;

    public ScreenOverlay(GraphicsDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _effect = new BasicEffect(device)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
            TextureEnabled = false,
            World = Matrix.Identity,
            View = Matrix.Identity,
            Projection = Matrix.Identity
        };
        _additive = TransparentBlendStates.CreateAdditive();
        // One triangle that covers the whole clip-space square.
        _vertices[0].Position = new Vector3(-1f, -1f, 0f);
        _vertices[1].Position = new Vector3(-1f, 3f, 0f);
        _vertices[2].Position = new Vector3(3f, -1f, 0f);
    }

    /// <summary>
    /// Accessibility cap in [0, 1] applied to every <see cref="Draw"/> request.
    /// 1 leaves requests unchanged; 0 disables the overlay.
    /// </summary>
    public float MaxIntensity
    {
        get => _maxIntensity;
        set => _maxIntensity = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f)
            : throw new ArgumentOutOfRangeException(nameof(value), "MaxIntensity must be finite.");
    }

    /// <summary>Intensity actually drawn by the last <see cref="Draw"/> (after the cap); 0 when skipped.</summary>
    public float LastIntensity { get; private set; }

    /// <summary>
    /// Clamps a requested intensity to [0, <paramref name="maxIntensity"/>]. Non-finite
    /// requests resolve to 0, so a broken flash curve can never flash at full strength.
    /// </summary>
    public static float LimitIntensity(float requested, float maxIntensity)
    {
        if (!float.IsFinite(requested) || !float.IsFinite(maxIntensity)) return 0f;
        return Math.Clamp(requested, 0f, Math.Clamp(maxIntensity, 0f, 1f));
    }

    /// <summary>
    /// Draws <paramref name="color"/> over the whole viewport. The effective alpha
    /// is <c>color.A / 255 * min(intensity, MaxIntensity)</c>. Additive adds the
    /// premultiplied color (flash); premultiplied alpha blends toward it (tint).
    /// Returns false, without a draw call, when the effective alpha is zero.
    /// </summary>
    public bool Draw(RenderContext context, Color color, float intensity,
        TransparentBlendMode blendMode = TransparentBlendMode.Additive)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        var limited = LimitIntensity(intensity, _maxIntensity);
        var alpha = color.A / 255f * limited;
        LastIntensity = alpha > 0f ? limited : 0f;
        if (alpha <= 0f) return false;

        var premultiplied = new Color(color.R / 255f * alpha, color.G / 255f * alpha, color.B / 255f * alpha, alpha);
        _vertices[0].Color = premultiplied;
        _vertices[1].Color = premultiplied;
        _vertices[2].Color = premultiplied;

        var device = context.GraphicsDevice;
        var previousBlend = device.BlendState;
        var previousDepth = device.DepthStencilState;
        var previousRasterizer = device.RasterizerState;
        device.BlendState = TransparentBlendStates.Select(blendMode, _additive);
        device.DepthStencilState = DepthStencilState.None;
        device.RasterizerState = RasterizerState.CullNone;
        foreach (var pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _vertices, 0, 1);
            context.Statistics.RecordDraw(1);
        }
        device.BlendState = previousBlend;
        device.DepthStencilState = previousDepth;
        device.RasterizerState = previousRasterizer;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _effect.Dispose();
        _additive.Dispose();
        _disposed = true;
    }
}
