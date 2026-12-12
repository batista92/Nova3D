using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.Atmosphere;

/// <summary>How <see cref="SceneFog"/> grows with distance.</summary>
public enum FogMode
{
    /// <summary>No fog (default). Shaders return their unfogged colour exactly.</summary>
    None = 0,

    /// <summary>0 before <see cref="SceneFog.Start"/>, 1 after <see cref="SceneFog.End"/>, linear between.</summary>
    Linear = 1,

    /// <summary><c>1 - exp(-density * distance)</c>.</summary>
    Exponential = 2,

    /// <summary><c>1 - exp(-(density * distance)^2)</c>: a clear near zone and a steeper wall.</summary>
    ExponentialSquared = 3
}

/// <summary>
/// Distance and height fog shared by every Nova3D forward shader (PBR, its
/// skinned and instanced techniques, terrain, vegetation, water and particles).
/// One instance lives on <see cref="RenderContext.Fog"/>; materials and
/// <c>ParticleRenderer</c> bind it on every apply, so all passes agree.
/// </summary>
/// <remarks>
/// <para>Off by default (<see cref="FogMode.None"/>): shaders then return their
/// unfogged colour bit for bit. Changing a property allocates nothing; it is
/// safe to animate every frame.</para>
/// <para><see cref="Color"/> is linear RGB in the forward shaders' tone-mapped
/// [0, 1] output space: a fully fogged pixel writes exactly that colour before
/// the shader's gamma encode. Clear the HDR scene with <see cref="DisplayColor"/>
/// so the background matches fully fogged geometry. The sky is not fogged.</para>
/// <para>Height falloff makes density <c>exp(-HeightFalloff * (y - BaseHeight))</c>
/// above <see cref="BaseHeight"/> and full below it; shaders integrate it along
/// the camera ray in closed form (heights below the base are clamped to it).</para>
/// </remarks>
public sealed class SceneFog
{
    /// <summary>Shader parameter: <c>float3</c> linear fog colour.</summary>
    public const string ColorParameter = "FogColor";

    /// <summary>Shader parameter: <c>float4</c> (mode, density, start, end).</summary>
    public const string DistanceParameter = "FogParameters";

    /// <summary>Shader parameter: <c>float3</c> (base height, height falloff, max opacity).</summary>
    public const string HeightParameter = "FogHeight";

    private FogMode _mode;
    private Vector3 _color = new(0.5f, 0.55f, 0.6f);
    private float _density = 0.01f;
    private float _start;
    private float _end = 1000f;
    private float _baseHeight;
    private float _heightFalloff;
    private float _maxOpacity = 1f;

    public FogMode Mode
    {
        get => _mode;
        set
        {
            if (value is < FogMode.None or > FogMode.ExponentialSquared)
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unknown fog mode.");
            _mode = value;
        }
    }

    /// <summary>Linear RGB fog colour, each channel in [0, 1].</summary>
    public Vector3 Color
    {
        get => _color;
        set
        {
            if (!InUnitRange(value.X) || !InUnitRange(value.Y) || !InUnitRange(value.Z))
                throw new ArgumentOutOfRangeException(nameof(value), value, "Fog colour channels must be finite and in [0, 1].");
            _color = value;
        }
    }

    /// <summary>Extinction per world unit for the exponential modes; finite and &gt;= 0.</summary>
    public float Density
    {
        get => _density;
        set => _density = NonNegative(value, nameof(Density));
    }

    /// <summary>Distance where linear fog starts; finite, &gt;= 0 and below <see cref="End"/>.</summary>
    public float Start
    {
        get => _start;
        set
        {
            NonNegative(value, nameof(Start));
            if (value >= _end) throw new ArgumentOutOfRangeException(nameof(value), value, "Start must be below End.");
            _start = value;
        }
    }

    /// <summary>Distance where linear fog is complete; finite and above <see cref="Start"/>.</summary>
    public float End
    {
        get => _end;
        set
        {
            if (!float.IsFinite(value) || value <= _start)
                throw new ArgumentOutOfRangeException(nameof(value), value, "End must be finite and above Start.");
            _end = value;
        }
    }

    /// <summary>World height at and below which fog has full density.</summary>
    public float BaseHeight
    {
        get => _baseHeight;
        set
        {
            if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "BaseHeight must be finite.");
            _baseHeight = value;
        }
    }

    /// <summary>Density decay per world unit above <see cref="BaseHeight"/>; 0 (default) is uniform fog.</summary>
    public float HeightFalloff
    {
        get => _heightFalloff;
        set => _heightFalloff = NonNegative(value, nameof(HeightFalloff));
    }

    /// <summary>Upper bound of the fog factor in [0, 1]; below 1 keeps distant shapes faintly visible.</summary>
    public float MaxOpacity
    {
        get => _maxOpacity;
        set
        {
            if (!InUnitRange(value)) throw new ArgumentOutOfRangeException(nameof(value), value, "MaxOpacity must be in [0, 1].");
            _maxOpacity = value;
        }
    }

    public bool IsEnabled => _mode != FogMode.None && _maxOpacity > 0f;

    /// <summary>
    /// Gamma-2.2 encoded <see cref="Color"/>: the value a fully fogged pixel
    /// writes into the HDR scene target. Use it as the <c>BeginScene</c> clear colour.
    /// </summary>
    public Color DisplayColor => new(
        MathF.Pow(_color.X, 1f / 2.2f), MathF.Pow(_color.Y, 1f / 2.2f), MathF.Pow(_color.Z, 1f / 2.2f));

    /// <summary>Sets linear fog from <paramref name="start"/> to <paramref name="end"/>.</summary>
    public void SetLinear(Vector3 color, float start, float end)
    {
        if (!float.IsFinite(start) || start < 0f || !float.IsFinite(end) || end <= start)
            throw new ArgumentOutOfRangeException(nameof(end), "Use 0 <= start < end, both finite.");
        Color = color;
        _start = start;
        _end = end;
        _mode = FogMode.Linear;
    }

    /// <summary>Sets exponential (or exponential-squared) fog.</summary>
    public void SetExponential(Vector3 color, float density, bool squared = false)
    {
        NonNegative(density, nameof(density));
        Color = color;
        _density = density;
        _mode = squared ? FogMode.ExponentialSquared : FogMode.Exponential;
    }

    /// <summary>Sets the height falloff; <paramref name="falloff"/> 0 makes fog uniform again.</summary>
    public void SetHeight(float baseHeight, float falloff)
    {
        BaseHeight = baseHeight;
        HeightFalloff = falloff;
    }

    /// <summary>Restores the default: no fog, default colour and ranges.</summary>
    public void Reset()
    {
        _mode = FogMode.None;
        _color = new Vector3(0.5f, 0.55f, 0.6f);
        _density = 0.01f;
        _start = 0f;
        _end = 1000f;
        _baseHeight = 0f;
        _heightFalloff = 0f;
        _maxOpacity = 1f;
    }

    /// <summary>Copies every setting from <paramref name="other"/>.</summary>
    public void CopyFrom(SceneFog other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _mode = other._mode;
        _color = other._color;
        _density = other._density;
        _start = other._start;
        _end = other._end;
        _baseHeight = other._baseHeight;
        _heightFalloff = other._heightFalloff;
        _maxOpacity = other._maxOpacity;
    }

    /// <summary>Packed <c>FogParameters</c> value: (mode, density, start, end).</summary>
    public Vector4 DistanceVector => new((float)_mode, _density, _start, _end);

    /// <summary>Packed <c>FogHeight</c> value: (base height, falloff, max opacity).</summary>
    public Vector3 HeightVector => new(_baseHeight, _heightFalloff, _maxOpacity);

    /// <summary>
    /// Binds the fog to <paramref name="effect"/> when it declares the fog
    /// parameters (game shaders may call this too). Allocation free.
    /// </summary>
    public void Apply(Effect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        var parameters = effect.Parameters;
        parameters[ColorParameter]?.SetValue(_color);
        parameters[DistanceParameter]?.SetValue(DistanceVector);
        parameters[HeightParameter]?.SetValue(HeightVector);
    }

    /// <summary>
    /// CPU reference of the shader fog factor for a point; the shaders implement
    /// the same expression (used by tests and for game-side checks).
    /// </summary>
    public float Evaluate(Vector3 cameraPosition, Vector3 worldPosition)
    {
        if (_mode == FogMode.None) return 0f;
        var distance = Vector3.Distance(cameraPosition, worldPosition);
        var h0 = MathF.Max(cameraPosition.Y - _baseHeight, 0f);
        var h1 = MathF.Max(worldPosition.Y - _baseHeight, 0f);
        var e0 = MathF.Exp(-MathF.Min(_heightFalloff * h0, 80f));
        var e1 = MathF.Exp(-MathF.Min(_heightFalloff * h1, 80f));
        var dh = _heightFalloff * (h1 - h0);
        var heightScale = MathF.Abs(dh) > 0.0001f ? (e0 - e1) / dh : e0;
        var opticalDepth = MathF.Min(_density * distance * heightScale, 80f);
        var fog = _mode switch
        {
            FogMode.Linear => Math.Clamp((distance - _start) / MathF.Max(_end - _start, 0.0001f), 0f, 1f) * heightScale,
            FogMode.Exponential => 1f - MathF.Exp(-opticalDepth),
            _ => 1f - MathF.Exp(-opticalDepth * opticalDepth)
        };
        return Math.Clamp(fog, 0f, 1f) * _maxOpacity;
    }

    private static bool InUnitRange(float value) => float.IsFinite(value) && value is >= 0f and <= 1f;

    private static float NonNegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be finite and >= 0.");
        return value;
    }
}
