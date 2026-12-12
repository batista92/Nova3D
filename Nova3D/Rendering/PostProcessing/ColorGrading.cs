using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.Rendering.PostProcessing;

/// <summary>
/// Colour grading applied by <see cref="HdrPostProcessPipeline"/> in its final
/// composition. Identity by default; while it is identity (only
/// <see cref="ExposureStops"/> may differ) the pipeline keeps the ungraded
/// <c>CompositeFinal</c> technique, so output is unchanged bit for bit.
/// </summary>
/// <remarks>
/// <para>Order, after ACES tone mapping (linear [0, 1]): <see cref="Tint"/>
/// multiply, <see cref="Saturation"/> around Rec. 709 luma,
/// <c>c * Gain + Lift * (1 - c)</c>, <c>c^(1 / Gamma)</c>, gamma 2.2 encode,
/// <see cref="Contrast"/> around display 0.5, then the optional
/// <see cref="Lut"/>. <see cref="ExposureStops"/> scales the HDR input before
/// tone mapping. Each step is exact at its identity value, so a grade that is
/// numerically identity renders the same pixels as no grade.</para>
/// <para>Changing a property allocates nothing. The pipeline borrows
/// <see cref="Lut"/>; the game owns and disposes it.</para>
/// </remarks>
public sealed class ColorGrading
{
    /// <summary>Minimum and maximum side of a strip LUT (<c>size * size</c> by <c>size</c> pixels).</summary>
    public const int MinLutSize = 2;
    public const int MaxLutSize = 64;

    private float _exposureStops;
    private Vector3 _tint = Vector3.One;
    private float _saturation = 1f;
    private float _contrast = 1f;
    private Vector3 _lift = Vector3.Zero;
    private Vector3 _gamma = Vector3.One;
    private Vector3 _gain = Vector3.One;
    private Texture2D? _lut;
    private float _lutStrength = 1f;

    /// <summary>Exposure offset in stops (2^stops multiplier before tone mapping), in [-16, 16].</summary>
    public float ExposureStops
    {
        get => _exposureStops;
        set
        {
            if (!float.IsFinite(value) || value is < -16f or > 16f)
                throw new ArgumentOutOfRangeException(nameof(value), value, "ExposureStops must be in [-16, 16].");
            _exposureStops = value;
        }
    }

    /// <summary>Per-channel multiplier (white balance or tint), each channel finite and in [0, 4].</summary>
    public Vector3 Tint
    {
        get => _tint;
        set => _tint = Channels(value, 0f, 4f, nameof(Tint));
    }

    /// <summary>0 = greyscale, 1 = unchanged, up to 4.</summary>
    public float Saturation
    {
        get => _saturation;
        set => _saturation = Scalar(value, 0f, 4f, nameof(Saturation));
    }

    /// <summary>Display-space contrast around 0.5: 1 = unchanged, in [0, 4].</summary>
    public float Contrast
    {
        get => _contrast;
        set => _contrast = Scalar(value, 0f, 4f, nameof(Contrast));
    }

    /// <summary>Raises (or lowers) the blacks per channel, in [-1, 1]; 0 = unchanged.</summary>
    public Vector3 Lift
    {
        get => _lift;
        set => _lift = Channels(value, -1f, 1f, nameof(Lift));
    }

    /// <summary>Mid-tone power per channel (<c>c^(1/gamma)</c>), in [0.1, 10]; 1 = unchanged.</summary>
    public Vector3 Gamma
    {
        get => _gamma;
        set => _gamma = Channels(value, 0.1f, 10f, nameof(Gamma));
    }

    /// <summary>Scales the whites per channel, in [0, 4]; 1 = unchanged.</summary>
    public Vector3 Gain
    {
        get => _gain;
        set => _gain = Channels(value, 0f, 4f, nameof(Gain));
    }

    /// <summary>
    /// Optional strip LUT applied to the display-space result: <c>size * size</c>
    /// by <c>size</c> pixels, red across each cell, green down, blue selecting the
    /// cell (the common "LUT strip" layout). Start from <see cref="CreateIdentityLut"/>.
    /// </summary>
    public Texture2D? Lut
    {
        get => _lut;
        set
        {
            if (value is not null) ValidateLut(value);
            _lut = value;
        }
    }

    /// <summary>Blend between ungraded (0) and fully LUT-graded (1) colour.</summary>
    public float LutStrength
    {
        get => _lutStrength;
        set => _lutStrength = Scalar(value, 0f, 1f, nameof(LutStrength));
    }

    /// <summary>True when the grade (ignoring <see cref="ExposureStops"/>) changes nothing.</summary>
    public bool IsIdentity =>
        _tint == Vector3.One && _saturation == 1f && _contrast == 1f && _lift == Vector3.Zero &&
        _gamma == Vector3.One && _gain == Vector3.One && (_lut is null || _lutStrength == 0f);

    /// <summary><c>2^ExposureStops</c>; exactly 1 at 0 stops.</summary>
    public float ExposureScale => _exposureStops == 0f ? 1f : MathF.Pow(2f, _exposureStops);

    /// <summary>Restores identity and clears the LUT reference.</summary>
    public void Reset()
    {
        _exposureStops = 0f;
        _tint = Vector3.One;
        _saturation = 1f;
        _contrast = 1f;
        _lift = Vector3.Zero;
        _gamma = Vector3.One;
        _gain = Vector3.One;
        _lut = null;
        _lutStrength = 1f;
    }

    /// <summary>Copies every setting (including the LUT reference) from <paramref name="other"/>.</summary>
    public void CopyFrom(ColorGrading other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _exposureStops = other._exposureStops;
        _tint = other._tint;
        _saturation = other._saturation;
        _contrast = other._contrast;
        _lift = other._lift;
        _gamma = other._gamma;
        _gain = other._gain;
        _lut = other._lut;
        _lutStrength = other._lutStrength;
    }

    /// <summary>
    /// Shader values as offsets from identity, so the graded technique multiplies
    /// by exactly 1 and adds exactly 0 for an identity grade:
    /// (saturation - 1, contrast - 1) and 1/gamma - 1 per channel.
    /// </summary>
    internal void Apply(Effect effect)
    {
        var parameters = effect.Parameters;
        parameters["GradeTint"]?.SetValue(_tint);
        parameters["GradeSaturationContrast"]?.SetValue(new Vector2(_saturation - 1f, _contrast - 1f));
        parameters["GradeLift"]?.SetValue(_lift);
        parameters["GradeGain"]?.SetValue(_gain);
        parameters["GradeGammaExponent"]?.SetValue(new Vector3(
            1f / _gamma.X - 1f, 1f / _gamma.Y - 1f, 1f / _gamma.Z - 1f));
        if (_lut is not null)
        {
            parameters["GradeLut"]?.SetValue(_lut);
            parameters["GradeLutParameters"]?.SetValue(new Vector4(
                _lut.Height, 1f / _lut.Width, 1f / _lut.Height, _lutStrength));
        }
    }

    /// <summary>
    /// Creates an identity strip LUT (<paramref name="size"/>^2 by <paramref name="size"/>,
    /// <see cref="SurfaceFormat.Color"/>). Export it, grade it in an image editor and
    /// load the result as <see cref="Lut"/>. The caller owns the texture.
    /// </summary>
    public static Texture2D CreateIdentityLut(GraphicsDevice device, int size = 16)
    {
        ArgumentNullException.ThrowIfNull(device);
        if (size is < MinLutSize or > MaxLutSize)
            throw new ArgumentOutOfRangeException(nameof(size), size, $"Use {MinLutSize} to {MaxLutSize}.");
        var texture = new Texture2D(device, size * size, size, false, SurfaceFormat.Color);
        texture.SetData(BuildIdentityLut(size));
        return texture;
    }

    /// <summary>Pixels of the identity strip LUT (row-major).</summary>
    public static Color[] BuildIdentityLut(int size)
    {
        if (size is < MinLutSize or > MaxLutSize)
            throw new ArgumentOutOfRangeException(nameof(size), size, $"Use {MinLutSize} to {MaxLutSize}.");
        var pixels = new Color[size * size * size];
        var scale = 255f / (size - 1);
        for (var green = 0; green < size; green++)
        for (var blue = 0; blue < size; blue++)
        for (var red = 0; red < size; red++)
            pixels[green * size * size + blue * size + red] = new Color(
                (int)MathF.Round(red * scale), (int)MathF.Round(green * scale), (int)MathF.Round(blue * scale), 255);
        return pixels;
    }

    private static void ValidateLut(Texture2D lut)
    {
        var size = lut.Height;
        if (size is < MinLutSize or > MaxLutSize || lut.Width != size * size)
            throw new ArgumentException(
                $"A strip LUT must be size*size by size pixels with size {MinLutSize}-{MaxLutSize}; got {lut.Width}x{lut.Height}.",
                nameof(lut));
    }

    private static float Scalar(float value, float min, float max, string name)
    {
        if (!float.IsFinite(value) || value < min || value > max)
            throw new ArgumentOutOfRangeException(name, value, $"{name} must be in [{min}, {max}].");
        return value;
    }

    private static Vector3 Channels(Vector3 value, float min, float max, string name)
    {
        Scalar(value.X, min, max, name);
        Scalar(value.Y, min, max, name);
        Scalar(value.Z, min, max, name);
        return value;
    }
}
