using Microsoft.Xna.Framework.Graphics;
using Nova3D.Production.Profiling;
using Nova3D.Rendering.Atmosphere;

namespace Nova3D.Rendering;

/// <summary>
/// Shared state for one render frame. It deliberately exposes MonoGame's
/// GraphicsDevice instead of wrapping or duplicating its API.
/// </summary>
public sealed class RenderContext
{
    public RenderContext(GraphicsDevice graphicsDevice)
    {
        GraphicsDevice = graphicsDevice ?? throw new ArgumentNullException(nameof(graphicsDevice));
    }

    public GraphicsDevice GraphicsDevice { get; }
    public Camera3D? Camera { get; private set; }
    public RenderStatistics Statistics { get; } = new();
    public RenderStatistics LastFrameStatistics { get; } = new();
    public FrameProfiler Profiler { get; } = new();
    public ulong FrameIndex { get; private set; }

    /// <summary>
    /// Scene fog bound by every Nova3D material and <c>ParticleRenderer</c> on
    /// apply. Off by default; mutate it in place (allocation free). It persists
    /// across frames: <see cref="BeginFrame"/> does not reset it.
    /// </summary>
    public SceneFog Fog { get; } = new();

    public void BeginFrame(Camera3D camera)
    {
        Camera = camera ?? throw new ArgumentNullException(nameof(camera));
        LastFrameStatistics.CopyFrom(Statistics);
        Profiler.BeginFrame();
        Statistics.Reset();
        FrameIndex++;
    }
}
