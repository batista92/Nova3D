using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Water;

/// <summary>
/// Colour, wave and surface parameters of <c>Water.fx</c>, bound by
/// <see cref="WaterMaterial"/>. The defaults reproduce the 0.4 water exactly
/// (the former shader constants): values are sent as offsets from the defaults,
/// so each enters the shader by adding exactly 0 or multiplying by exactly 1 at
/// its default, and an unbound parameter also means "default". Changing a
/// property allocates nothing.
/// </summary>
public sealed class WaterAppearance
{
    public static readonly Vector3 DefaultShallowColor = new(0.035f, 0.31f, 0.40f);
    public static readonly Vector3 DefaultDeepColor = new(0.018f, 0.15f, 0.24f);
    public static readonly Vector3 DefaultSkyColor = new(0.42f, 0.52f, 0.64f);
    public const float DefaultRoughness = 0.2f;
    public const float DefaultOpacity = 0.82f;

    /// <summary>Specular exponent and intensity of the default surface (the 0.4 constants).</summary>
    internal const float DefaultSpecularPower = 96f;
    internal const float DefaultSpecularIntensity = 1.8f;

    private Vector3 _shallowColor = DefaultShallowColor;
    private Vector3 _deepColor = DefaultDeepColor;
    private Vector3 _skyColor = DefaultSkyColor;
    private float _waveAmplitude = 1f;
    private float _waveFrequency = 1f;
    private float _waveSpeed = 1f;
    private float _chop;
    private float _roughness = DefaultRoughness;
    private float _opacity = DefaultOpacity;

    /// <summary>Linear colour of the lit, shallow tone; channels in [0, 4].</summary>
    public Vector3 ShallowColor { get => _shallowColor; set => _shallowColor = Color(value, nameof(ShallowColor)); }

    /// <summary>Linear colour of the deep tone; channels in [0, 4].</summary>
    public Vector3 DeepColor { get => _deepColor; set => _deepColor = Color(value, nameof(DeepColor)); }

    /// <summary>Linear colour reflected at grazing angles (Fresnel); channels in [0, 4].</summary>
    public Vector3 SkyColor { get => _skyColor; set => _skyColor = Color(value, nameof(SkyColor)); }

    /// <summary>Wave height multiplier (slope of the normal perturbation), in [0, 8]; 1 = default.</summary>
    public float WaveAmplitude { get => _waveAmplitude; set => _waveAmplitude = Range(value, 0f, 8f, nameof(WaveAmplitude)); }

    /// <summary>Spatial frequency multiplier (shorter waves above 1), in [0.05, 8]; 1 = default.</summary>
    public float WaveFrequency { get => _waveFrequency; set => _waveFrequency = Range(value, 0.05f, 8f, nameof(WaveFrequency)); }

    /// <summary>
    /// Animation speed multiplier, in [0, 16]; 1 = default. Use this instead of
    /// speeding up the clock. <see cref="WaterMaterial"/> integrates it over time
    /// (<see cref="WaterMaterial.WavePhase"/>), so it may change every frame: a
    /// ramp changes only the rate, never the position of the waves.
    /// </summary>
    public float WaveSpeed { get => _waveSpeed; set => _waveSpeed = Range(value, 0f, 16f, nameof(WaveSpeed)); }

    /// <summary>Strength of an extra short, steep wave octave (rough sea), in [0, 4]; 0 = default (none).</summary>
    public float Chop { get => _chop; set => _chop = Range(value, 0f, 4f, nameof(Chop)); }

    /// <summary>
    /// Surface roughness in [0.02, 1]; default 0.2 is the 0.4 highlight (exponent 96).
    /// Rougher water spreads and dims the sun highlight.
    /// </summary>
    public float Roughness { get => _roughness; set => _roughness = Range(value, 0.02f, 1f, nameof(Roughness)); }

    /// <summary>Alpha of the water surface in [0, 1]; fog raises it towards 1 with distance.</summary>
    public float Opacity { get => _opacity; set => _opacity = Range(value, 0f, 1f, nameof(Opacity)); }

    /// <summary>True when every value equals the default (the 0.4 look).</summary>
    public bool IsDefault =>
        _shallowColor == DefaultShallowColor && _deepColor == DefaultDeepColor && _skyColor == DefaultSkyColor &&
        _waveAmplitude == 1f && _waveFrequency == 1f && _waveSpeed == 1f && _chop == 0f &&
        _roughness == DefaultRoughness && _opacity == DefaultOpacity;

    /// <summary>Restores the defaults.</summary>
    public void Reset()
    {
        _shallowColor = DefaultShallowColor;
        _deepColor = DefaultDeepColor;
        _skyColor = DefaultSkyColor;
        _waveAmplitude = 1f;
        _waveFrequency = 1f;
        _waveSpeed = 1f;
        _chop = 0f;
        _roughness = DefaultRoughness;
        _opacity = DefaultOpacity;
    }

    /// <summary>Copies every value from <paramref name="other"/>.</summary>
    public void CopyFrom(WaterAppearance other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _shallowColor = other._shallowColor;
        _deepColor = other._deepColor;
        _skyColor = other._skyColor;
        _waveAmplitude = other._waveAmplitude;
        _waveFrequency = other._waveFrequency;
        _waveSpeed = other._waveSpeed;
        _chop = other._chop;
        _roughness = other._roughness;
        _opacity = other._opacity;
    }

    /// <summary>
    /// <c>WaterSurface</c> shader value: (rough specular exponent, rough specular
    /// intensity, rough-highlight blend, opacity - 0.82). At the default roughness
    /// the blend is 0, so the shader keeps the 0.4 highlight (exponent 96,
    /// intensity 1.8) bit for bit; an all-zero (unbound) value is the default.
    /// </summary>
    public Vector4 SurfaceVector
    {
        get
        {
            var opacityDelta = _opacity - DefaultOpacity;
            if (_roughness == DefaultRoughness)
                return new Vector4(0f, 0f, 0f, opacityDelta);
            var (power, intensity) = SpecularLobe(_roughness);
            return new Vector4(power, intensity, 1f, opacityDelta);
        }
    }

    /// <summary>
    /// <c>WaveDelta</c> shader value: (amplitude - 1, frequency - 1, 0, chop). The
    /// speed is not sent here: <see cref="WaterMaterial"/> integrates it into the
    /// phase bound as <c>Time</c>. Z stays 0 so that older shader copies, which
    /// computed <c>Time * (1 + WaveDelta.z)</c>, see the integrated phase unchanged.
    /// </summary>
    public Vector4 WaveVector => new(_waveAmplitude - 1f, _waveFrequency - 1f, 0f, _chop);

    /// <summary>
    /// Blinn-Phong exponent and peak for a roughness: 96 * (0.2 / r)^2, with the
    /// peak scaled by (n + 8) relative to the default lobe (energy normalisation).
    /// </summary>
    public static (float Power, float Intensity) SpecularLobe(float roughness)
    {
        Range(roughness, 0.02f, 1f, nameof(roughness));
        var ratio = DefaultRoughness / roughness;
        var power = DefaultSpecularPower * ratio * ratio;
        return (power, DefaultSpecularIntensity * (power + 8f) / (DefaultSpecularPower + 8f));
    }

    /// <summary>
    /// Binds the values as offsets from the defaults (<c>ShallowColorDelta</c>,
    /// <c>DeepColorDelta</c>, <c>SkyColorDelta</c>, <c>WaveDelta</c>,
    /// <c>WaterSurface</c>), so an unbound shader parameter means "default".
    /// </summary>
    internal void Apply(Effect effect)
    {
        var parameters = effect.Parameters;
        parameters["ShallowColorDelta"]?.SetValue(_shallowColor - DefaultShallowColor);
        parameters["DeepColorDelta"]?.SetValue(_deepColor - DefaultDeepColor);
        parameters["SkyColorDelta"]?.SetValue(_skyColor - DefaultSkyColor);
        parameters["WaveDelta"]?.SetValue(WaveVector);
        parameters["WaterSurface"]?.SetValue(SurfaceVector);
    }

    private static Vector3 Color(Vector3 value, string name)
    {
        Range(value.X, 0f, 4f, name);
        Range(value.Y, 0f, 4f, name);
        Range(value.Z, 0f, 4f, name);
        return value;
    }

    private static float Range(float value, float min, float max, string name)
    {
        if (!float.IsFinite(value) || value < min || value > max)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be in [{min}, {max}].");
        return value;
    }
}
