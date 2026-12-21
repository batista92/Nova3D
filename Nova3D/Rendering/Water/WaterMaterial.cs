using Microsoft.Xna.Framework.Graphics;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.Materials;
using NovaDirectionalLight = Nova3D.Rendering.Lighting.DirectionalLight;

namespace Nova3D.Rendering.Water;

public sealed class WaterMaterial : Material
{
    public WaterMaterial(string name, Effect effect, NovaDirectionalLight light,
        string? technique = null) : base(name, effect, technique)
    {
        Light = light ?? throw new ArgumentNullException(nameof(light));
    }

    public WaterMaterial(string name, Func<Effect> effectProvider, NovaDirectionalLight light,
        string? technique = null) : base(name, effectProvider, technique)
    {
        Light = light ?? throw new ArgumentNullException(nameof(light));
    }

    private WaterWavePhase _wavePhase;

    public NovaDirectionalLight Light { get; }

    /// <summary>
    /// Clock in seconds (<see cref="WaterRenderer.Draw"/> sets it). The waves do not
    /// use it directly: each apply integrates <see cref="WaterAppearance.WaveSpeed"/>
    /// over the clock into <see cref="WavePhase"/>.
    /// </summary>
    public float Time { get; set; }

    /// <summary>
    /// Wave phase bound by the last apply, in seconds of default-speed animation:
    /// it advances by <c>(Time - previous Time) * WaveSpeed</c>, so changing the
    /// speed changes only the rate. Equal to <see cref="Time"/> while the speed
    /// stays 1 (the 0.4 water), and <c>Time * WaveSpeed</c> until the first speed change.
    /// </summary>
    public float WavePhase => _wavePhase.Phase;

    /// <summary>
    /// Forgets the speed history (a level restart that rewinds the clock): the next
    /// apply binds <c>Time * WaveSpeed</c>, like a new material.
    /// </summary>
    public void ResetWavePhase() => _wavePhase.Reset();

    /// <summary>
    /// Colours, waves, roughness and opacity; the defaults are the 0.4 look.
    /// Mutate in place (allocation free). Older game copies of <c>Water.fx</c>
    /// ignore these values; refresh the copy to use them.
    /// </summary>
    public WaterAppearance Appearance { get; } = new();

    protected override void ApplyParameters(RenderContext context)
    {
        var camera = context.Camera ?? throw new InvalidOperationException(
            "RenderContext.BeginFrame must be called before applying materials.");
        Effect.Parameters["ViewProjection"]?.SetValue(camera.ViewProjection);
        Effect.Parameters["CameraPosition"]?.SetValue(camera.Position);
        Effect.Parameters["LightDirection"]?.SetValue(Light.Direction);
        // The shader parameter "Time" carries the integrated phase. WaveDelta.z
        // is 0, so 0.4 and 0.5.0-rc.1 game copies of Water.fx (t = Time or
        // Time * (1 + WaveDelta.z)) animate correctly too.
        Effect.Parameters["Time"]?.SetValue(_wavePhase.Advance(Time, Appearance.WaveSpeed));
        Appearance.Apply(Effect);
        context.Fog.Apply(Effect);
    }
}
