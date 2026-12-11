using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Transparency;

/// <summary>
/// Device-state scope for the transparent/effects pass: blended game geometry
/// drawn after the opaque world and water and before post-processing. Inside
/// <see cref="Begin"/> and <see cref="End"/> the device uses the selected
/// premultiplied blend mode, tests against the scene depth without writing it
/// (<see cref="DepthStencilState.DepthRead"/>) and does not cull; <see cref="End"/>
/// restores the states found by <see cref="Begin"/>.
/// </summary>
/// <remarks>
/// Draw with an effect whose output is premultiplied (<c>rgb * a, a</c>). Sort
/// <see cref="TransparentBlendMode.PremultipliedAlpha"/> geometry back to front
/// yourself; <see cref="Particles.ParticleRenderer"/> sorts its own particles and
/// sets the same states, so it does not need this scope. The pass owns its
/// additive blend state; dispose it on the graphics thread.
/// </remarks>
public sealed class TransparentPass : IDisposable
{
    private readonly BlendState _additive;
    private GraphicsDevice? _device;
    private BlendState? _previousBlend;
    private DepthStencilState? _previousDepth;
    private RasterizerState? _previousRasterizer;
    private bool _disposed;

    public TransparentPass()
    {
        _additive = TransparentBlendStates.CreateAdditive();
    }

    /// <summary>True between <see cref="Begin"/> and <see cref="End"/>.</summary>
    public bool IsActive => _device is not null;

    /// <summary>Blend mode currently applied by the active pass.</summary>
    public TransparentBlendMode BlendMode { get; private set; }

    /// <summary>The blend state used for <paramref name="mode"/>.</summary>
    public BlendState GetBlendState(TransparentBlendMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return TransparentBlendStates.Select(mode, _additive);
    }

    /// <summary>Saves the device states and applies the transparent pass states.</summary>
    public void Begin(RenderContext context, TransparentBlendMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        if (IsActive) throw new InvalidOperationException("The transparent pass has already begun.");
        var device = context.GraphicsDevice;
        var blend = TransparentBlendStates.Select(mode, _additive);
        _previousBlend = device.BlendState;
        _previousDepth = device.DepthStencilState;
        _previousRasterizer = device.RasterizerState;
        _device = device;
        BlendMode = mode;
        device.BlendState = blend;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;
    }

    /// <summary>Switches the blend mode inside an active pass.</summary>
    public void SetBlendMode(TransparentBlendMode mode)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var device = _device ?? throw new InvalidOperationException("Begin must be called before SetBlendMode.");
        device.BlendState = TransparentBlendStates.Select(mode, _additive);
        BlendMode = mode;
    }

    /// <summary>Restores the states found by <see cref="Begin"/>.</summary>
    public void End()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var device = _device ?? throw new InvalidOperationException("Begin must be called before End.");
        device.BlendState = _previousBlend;
        device.DepthStencilState = _previousDepth;
        device.RasterizerState = _previousRasterizer;
        _previousBlend = null;
        _previousDepth = null;
        _previousRasterizer = null;
        _device = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _additive.Dispose();
        _disposed = true;
    }
}
