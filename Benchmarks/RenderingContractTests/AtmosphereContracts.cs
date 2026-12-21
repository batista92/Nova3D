using Microsoft.Xna.Framework;
using Nova3D.Rendering.Atmosphere;
using Nova3D.Rendering.Lighting;
using Nova3D.Rendering.PostProcessing;
using Nova3D.Rendering.Water;

// Headless regressions for the CPU half of M5c: scene fog (F17), colour grading
// (F17), the sky-gradient IBL baker (F8) and water parameters (F19). GPU
// behaviour (fog on every shader family, pixel-equal identity grade, IBL
// intensity/tint, water look) is covered by the atmosphere-grading capture.
internal static class AtmosphereContracts
{
    public static string Run()
    {
        var checks = 0;
        FogDefaults(); checks++;
        FogValidation(); checks++;
        var fogSamples = FogEvaluation(); checks++;
        GradingDefaults(); checks++;
        GradingValidation(); checks++;
        IdentityLut(); checks++;
        WaterDefaults(); checks++;
        WaterValidation(); checks++;
        var (phaseSteps, phaseExcess) = WavePhase(); checks++;
        var iblError = SkyBaker(); checks++;
        var changes = SteadyStateAllocation(); checks++;
        return $"atmosphere: {checks} checks, fog CPU reference over {fogSamples} points, " +
               $"wave phase over {phaseSteps} steps of speed ramps (worst rate excess {phaseExcess:E1}, 0 B), " +
               $"uniform-sky IBL error {iblError:E1}, 0 B over {changes} fog/grade/water changes";
    }

    /// <summary>
    /// F25: the wave phase is the integral of WaveSpeed over the clock. A constant
    /// speed 1 is the clock bit for bit (0.4 water), a speed change never moves the
    /// phase, and through a ramp the phase advances at a rate between the speeds at
    /// both ends of each step (0.5.0-rc.1 computed time * speed: about 10x during a
    /// 1 -> 2 ramp over 25 s at 220 s, and backwards when the speed dropped).
    /// </summary>
    private static (int Steps, float WorstExcess) WavePhase()
    {
        var phase = new WaterWavePhase();
        foreach (var time in new[] { 0f, 1f / 60f, 0.1f, 1f, 61f / 60f, 220.3f, 4096.017f, 86400.5f })
            Require(phase.Advance(time, 1f) == time, $"speed 1 binds the clock exactly ({time})");
        phase.Reset();
        foreach (var time in new[] { 0.25f, 61f / 60f, 220.3f })
            Require(phase.Advance(time, 2f) == time * 2f, $"a speed constant since the start is time * speed ({time})");

        // A speed change at one instant leaves the phase where it is.
        phase.Reset();
        var held = phase.Advance(100f, 1f);
        foreach (var speed in new[] { 2f, 0f, 16f, 0.5f, 1f })
            Require(phase.Advance(100f, speed) == held, $"changing the speed to {speed} does not move the waves");

        // Tracer Coast's storm at 60 Hz: 1 until 220 s, 1 -> 2 over 25 s, hold, 2 -> 0.5 over 10 s, then 0.
        phase.Reset();
        const float dt = 1f / 60f;
        const int steps = 300 * 60;
        var previous = 0f;
        var previousSpeed = 1f;
        var worst = 0f;
        double exact = 0d;
        for (var step = 0; step <= steps; step++)
        {
            var time = step * dt;
            var speed = Storm(time);
            var value = phase.Advance(time, speed);
            if (step > 0)
            {
                var rate = (value - previous) / dt;
                worst = MathF.Max(worst, MathF.Max(rate - MathF.Max(speed, previousSpeed), MathF.Min(speed, previousSpeed) - rate));
                exact += (double)speed * dt;
            }
            previous = value;
            previousSpeed = speed;
        }
        Require(worst <= 0.02f, $"phase rate stays within the speed band (worst excess {worst})");
        // 220 + 37.5 + 30 + 12.5 + 5 = 305 s of phase: the integral of the profile.
        Require(Math.Abs(previous - exact) < 1e-2, $"phase equals the integrated speed ({previous} vs {exact:F3})");
        Require(previous == phase.Advance(steps * dt + 5f, 0f), "speed 0 freezes the waves");

        // Rewinding the clock (restart) and Reset.
        phase.Reset();
        Require(phase.Advance(3f, 1.5f) == 4.5f, "after Reset the phase is time * speed again");

        // 0 B per observation.
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var step = 0; step < 10000; step++) _ = phase.Advance(step * dt, 1f + (step % 600) / 600f);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (pass == 1) Require(allocated == 0, $"wave phase allocated {allocated} B");
        }
        return (steps, worst);

        static float Storm(float time) =>
            time < 220f ? 1f
            : time < 245f ? 1f + (time - 220f) / 25f
            : time < 260f ? 2f
            : time < 270f ? 2f - 1.5f * (time - 260f) / 10f
            : time < 280f ? 0.5f
            : 0f;
    }

    private static void FogDefaults()
    {
        var fog = new SceneFog();
        Require(fog.Mode == FogMode.None && !fog.IsEnabled, "fog is off by default");
        Require(fog.DistanceVector.X == 0f, "default FogParameters.x is 0 (an unbound shader is fog-free)");
        Require(fog.Evaluate(Vector3.Zero, new Vector3(0f, 0f, -5000f)) == 0f, "no fog factor when off");
        fog.SetLinear(new Vector3(0.2f), 10f, 20f);
        fog.SetHeight(3f, 0.1f);
        fog.MaxOpacity = 0.5f;
        var copy = new SceneFog();
        copy.CopyFrom(fog);
        Require(copy.DistanceVector == fog.DistanceVector && copy.HeightVector == fog.HeightVector && copy.Color == fog.Color,
            "fog CopyFrom");
        fog.Reset();
        Require(fog.Mode == FogMode.None && fog.HeightVector == new Vector3(0f, 0f, 1f) && fog.DistanceVector == new Vector4(0f, 0.01f, 0f, 1000f),
            "fog Reset");
        var display = new SceneFog { Color = new Vector3(0.2f, 0.5f, 1f) }.DisplayColor;
        Require(display.B == 255 && Math.Abs(display.G - MathF.Pow(0.5f, 1f / 2.2f) * 255f) <= 1f &&
                Math.Abs(display.R - MathF.Pow(0.2f, 1f / 2.2f) * 255f) <= 1f, "DisplayColor is the gamma-2.2 fog colour");
    }

    private static void FogValidation()
    {
        var fog = new SceneFog();
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Mode = (FogMode)7, "unknown fog mode");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Color = new Vector3(1.5f, 0f, 0f), "fog colour above 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Color = new Vector3(float.NaN), "NaN fog colour");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Density = -0.1f, "negative density");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Density = float.PositiveInfinity, "infinite density");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.Start = 1000f, "start at end");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.End = 0f, "end at start");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.HeightFalloff = -1f, "negative falloff");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.BaseHeight = float.NaN, "NaN base height");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.MaxOpacity = 1.01f, "max opacity above 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.SetLinear(Vector3.One, 20f, 10f), "reversed linear range");
        ExpectThrows<ArgumentOutOfRangeException>(() => fog.SetExponential(Vector3.One, -1f), "negative exponential density");
        Require(fog.Mode == FogMode.None && fog.DistanceVector == new Vector4(0f, 0.01f, 0f, 1000f),
            "rejected values leave the fog unchanged");
    }

    private static int FogEvaluation()
    {
        var camera = new Vector3(0f, 10f, 0f);
        var fog = new SceneFog();
        var samples = 0;

        fog.SetLinear(new Vector3(0.3f), 100f, 300f);
        Require(fog.Evaluate(camera, camera + new Vector3(0f, 0f, -99f)) == 0f, "linear fog is 0 before Start");
        Require(fog.Evaluate(camera, camera + new Vector3(0f, 0f, -301f)) == 1f, "linear fog is 1 after End");
        Require(Math.Abs(fog.Evaluate(camera, camera + new Vector3(0f, 0f, -200f)) - 0.5f) < 1e-5f, "linear fog midpoint");

        fog.SetExponential(new Vector3(0.3f), 0.01f);
        for (var distance = 0f; distance <= 2000f; distance += 50f, samples++)
        {
            var expected = 1f - MathF.Exp(-0.01f * distance);
            Require(Math.Abs(fog.Evaluate(camera, camera + new Vector3(0f, 0f, -distance)) - expected) < 1e-5f,
                $"exponential fog at {distance}");
        }
        fog.SetExponential(new Vector3(0.3f), 0.01f, squared: true);
        Require(Math.Abs(fog.Evaluate(camera, camera + new Vector3(0f, 0f, -100f)) - (1f - MathF.Exp(-1f))) < 1e-5f,
            "exponential-squared fog");

        // Height falloff: at equal distance, higher targets get less fog; the
        // closed form is continuous across the level-ray special case.
        fog.SetExponential(new Vector3(0.3f), 0.006f);
        fog.SetHeight(0f, 0.03f);
        var previous = float.MaxValue;
        for (var height = 0f; height <= 300f; height += 10f, samples++)
        {
            var direction = Vector3.Normalize(new Vector3(0f, height - camera.Y, -500f));
            var value = fog.Evaluate(camera, camera + direction * 500f);
            Require(value <= previous + 1e-6f && value is >= 0f and <= 1f, $"height fog monotonic at {height}");
            previous = value;
        }
        var level = fog.Evaluate(camera, camera + new Vector3(0f, 0f, -500f));
        var almostLevel = fog.Evaluate(camera, camera + new Vector3(0f, 0.01f, -500f));
        Require(Math.Abs(level - almostLevel) < 1e-3f, "height fog continuous for level rays");
        Require(fog.Evaluate(new Vector3(0f, -20f, 0f), new Vector3(0f, -20f, -500f)) ==
                1f - MathF.Exp(-0.006f * 500f), "below the base height fog is uniform");
        fog.SetHeight(0f, 0f);
        Require(Math.Abs(fog.Evaluate(camera, new Vector3(0f, 200f, -500f)) -
                         (1f - MathF.Exp(-0.006f * Vector3.Distance(camera, new Vector3(0f, 200f, -500f))))) < 1e-5f,
            "zero falloff is uniform fog");
        fog.MaxOpacity = 0.4f;
        Require(fog.Evaluate(camera, new Vector3(0f, 0f, -100000f)) == 0.4f, "MaxOpacity caps the fog factor");
        return samples;
    }

    private static void GradingDefaults()
    {
        var grading = new ColorGrading();
        Require(grading.IsIdentity && grading.Lut is null && grading.ExposureScale == 1f, "grading is identity by default");
        grading.ExposureStops = 1f;
        Require(grading.IsIdentity && grading.ExposureScale == 2f, "exposure alone keeps the identity composite");
        foreach (var change in new Action<ColorGrading>[]
                 {
                     g => g.Saturation = 0.5f, g => g.Contrast = 1.2f, g => g.Tint = new Vector3(1f, 0.9f, 1f),
                     g => g.Lift = new Vector3(0.01f), g => g.Gamma = new Vector3(1.1f), g => g.Gain = new Vector3(0.9f)
                 })
        {
            var graded = new ColorGrading();
            change(graded);
            Require(!graded.IsIdentity, "every grade control leaves identity");
            var copy = new ColorGrading();
            copy.CopyFrom(graded);
            Require(!copy.IsIdentity, "grading CopyFrom");
            graded.Reset();
            Require(graded.IsIdentity && graded.ExposureScale == 1f, "grading Reset");
        }
    }

    private static void GradingValidation()
    {
        var grading = new ColorGrading();
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.ExposureStops = 17f, "exposure above 16 stops");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.ExposureStops = float.NaN, "NaN exposure");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Saturation = -0.1f, "negative saturation");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Contrast = 5f, "contrast above 4");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Tint = new Vector3(1f, -1f, 1f), "negative tint");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Lift = new Vector3(2f), "lift above 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Gamma = new Vector3(0f), "zero gamma");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.Gain = new Vector3(float.PositiveInfinity), "infinite gain");
        ExpectThrows<ArgumentOutOfRangeException>(() => grading.LutStrength = 1.5f, "LUT strength above 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => ColorGrading.BuildIdentityLut(1), "LUT size 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => ColorGrading.BuildIdentityLut(65), "LUT size 65");
        Require(grading.IsIdentity && grading.ExposureScale == 1f, "rejected values leave the grade unchanged");
    }

    private static void IdentityLut()
    {
        foreach (var size in new[] { 2, 16, 32 })
        {
            var pixels = ColorGrading.BuildIdentityLut(size);
            Require(pixels.Length == size * size * size, "identity LUT pixel count");
            for (var green = 0; green < size; green++)
            for (var blue = 0; blue < size; blue++)
            for (var red = 0; red < size; red++)
            {
                var pixel = pixels[green * size * size + blue * size + red];
                Require(pixel.R == (int)MathF.Round(red * 255f / (size - 1)) &&
                        pixel.G == (int)MathF.Round(green * 255f / (size - 1)) &&
                        pixel.B == (int)MathF.Round(blue * 255f / (size - 1)) && pixel.A == 255,
                    $"identity LUT {size} at r{red} g{green} b{blue}");
            }
        }
    }

    private static void WaterDefaults()
    {
        var water = new WaterAppearance();
        Require(water.IsDefault, "water is default");
        Require(water.SurfaceVector == Vector4.Zero && water.WaveVector == Vector4.Zero,
            "default water binds all-zero deltas (identical to an unbound shader)");
        Require(water.ShallowColor == WaterAppearance.DefaultShallowColor && water.DeepColor == WaterAppearance.DefaultDeepColor &&
                water.SkyColor == WaterAppearance.DefaultSkyColor && water.Opacity == 0.82f && water.Roughness == 0.2f,
            "water defaults are the 0.4 constants");
        var (power, intensity) = WaterAppearance.SpecularLobe(WaterAppearance.DefaultRoughness);
        Require(power == 96f && Math.Abs(intensity - 1.8f) < 1e-6f, "default specular lobe is the 0.4 highlight");
        var (roughPower, roughIntensity) = WaterAppearance.SpecularLobe(0.45f);
        Require(roughPower < 96f && roughIntensity < 1.8f, "rougher water spreads and dims the highlight");

        water.Roughness = 0.45f;
        water.WaveAmplitude = 1.8f;
        water.WaveFrequency = 1.4f;
        water.WaveSpeed = 2f;
        water.Chop = 1.2f;
        water.Opacity = 0.9f;
        water.DeepColor = new Vector3(0.01f, 0.05f, 0.08f);
        Require(!water.IsDefault && water.SurfaceVector.Z == 1f && water.SurfaceVector.X == roughPower &&
                Math.Abs(water.SurfaceVector.W - (0.9f - 0.82f)) < 1e-6f, "storm water surface vector");
        // F25: the speed is integrated into the phase on the CPU, never sent as a
        // multiplier of the clock (WaveDelta.z stays 0 for every shader copy).
        Require(Math.Abs(water.WaveVector.X - 0.8f) < 1e-6f && Math.Abs(water.WaveVector.Y - 0.4f) < 1e-6f &&
                water.WaveVector.Z == 0f && water.WaveVector.W == 1.2f, "storm water wave vector");
        var copy = new WaterAppearance();
        copy.CopyFrom(water);
        Require(copy.SurfaceVector == water.SurfaceVector && copy.WaveVector == water.WaveVector && copy.DeepColor == water.DeepColor,
            "water CopyFrom");
        water.Reset();
        Require(water.IsDefault && water.SurfaceVector == Vector4.Zero, "water Reset");
    }

    private static void WaterValidation()
    {
        var water = new WaterAppearance();
        ExpectThrows<ArgumentOutOfRangeException>(() => water.ShallowColor = new Vector3(-0.1f, 0f, 0f), "negative colour");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.SkyColor = new Vector3(float.NaN), "NaN sky colour");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.WaveAmplitude = 9f, "amplitude above 8");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.WaveFrequency = 0f, "zero frequency");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.WaveSpeed = -1f, "negative speed");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.Chop = 5f, "chop above 4");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.Roughness = 0f, "zero roughness");
        ExpectThrows<ArgumentOutOfRangeException>(() => water.Opacity = 1.1f, "opacity above 1");
        ExpectThrows<ArgumentOutOfRangeException>(() => WaterAppearance.SpecularLobe(2f), "lobe roughness above 1");
        Require(water.IsDefault, "rejected values leave the water unchanged");
    }

    private static float SkyBaker()
    {
        // A uniform sky must bake to its own colour: irradiance (normalised by PI)
        // and every prefiltered roughness.
        var color = new Vector3(0.3f, 0.5f, 0.9f);
        var uniform = new SkyGradient(color, color, color);
        var maxError = 0f;
        foreach (var face in IblBaker.Faces)
        {
            foreach (var (u, v) in new[] { (0f, 0f), (0.9f, -0.9f), (-0.5f, 0.7f) })
            {
                var direction = IblBaker.CubeDirection(face, u, v);
                Require(Math.Abs(direction.Length() - 1f) < 1e-5f, "cube directions are unit length");
                maxError = MathF.Max(maxError, MaxDelta(IblBaker.Irradiance(uniform, direction), color));
                foreach (var roughness in new[] { 0f, 0.25f, 0.6f, 1f })
                    maxError = MathF.Max(maxError, MaxDelta(IblBaker.Prefilter(uniform, direction, roughness), color));
            }
        }
        Require(maxError < 1e-4f, $"uniform sky bakes to its colour (error {maxError})");

        // A bright zenith over a dark ground lights up-facing normals most.
        var gradient = new SkyGradient(new Vector3(1f), new Vector3(0.5f), new Vector3(0.05f));
        var up = IblBaker.Irradiance(gradient, Vector3.Up).Y;
        var side = IblBaker.Irradiance(gradient, Vector3.Right).Y;
        var down = IblBaker.Irradiance(gradient, Vector3.Down).Y;
        Require(up > side && side > down, "gradient irradiance orders up > side > down");
        Require(MaxDelta(gradient.Sample(Vector3.Up), new Vector3(1f)) < 1e-6f &&
                gradient.Sample(Vector3.Right) == new Vector3(0.5f) &&
                MaxDelta(gradient.Sample(Vector3.Down), new Vector3(0.05f)) < 1e-6f, "gradient endpoints");

        var lut = IblBaker.BakeBrdfLut(16);
        Require(lut.Length == 256, "BRDF LUT size");
        foreach (var value in lut)
            Require(value.X >= 0f && value.Y >= 0f && value.X + value.Y <= 1.02f, "BRDF scale + bias within energy");
        var smooth = IblBaker.IntegrateBrdf(1f, 0.05f);
        Require(smooth.X + smooth.Y > 0.95f, "smooth head-on BRDF reflects almost everything");

        ExpectThrows<ArgumentOutOfRangeException>(() => new SkyGradient(new Vector3(-1f), Vector3.One, Vector3.One), "negative zenith");
        ExpectThrows<ArgumentOutOfRangeException>(() => new SkyGradient(Vector3.One, new Vector3(float.NaN), Vector3.One), "NaN horizon");
        ExpectThrows<ArgumentOutOfRangeException>(() => new SkyGradient(Vector3.One, Vector3.One, new Vector3(float.PositiveInfinity)), "infinite ground");
        return maxError;
    }

    private static int SteadyStateAllocation()
    {
        var fog = new SceneFog();
        var grading = new ColorGrading();
        var water = new WaterAppearance();
        const int frames = 5000;
        var sink = 0f;
        for (var pass = 0; pass < 2; pass++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var frame = 0; frame < frames; frame++)
            {
                var t = frame / (float)frames;
                fog.SetExponential(new Vector3(0.2f + 0.1f * t), 0.004f + 0.002f * t, squared: (frame & 1) == 0);
                fog.SetHeight(t, 0.02f);
                fog.MaxOpacity = 0.5f + 0.5f * t;
                sink += fog.Evaluate(new Vector3(0f, 10f, 0f), new Vector3(t, 20f, -400f));
                sink += fog.DistanceVector.X + fog.HeightVector.Y + fog.DisplayColor.R;
                grading.ExposureStops = -t;
                grading.Saturation = 1f - 0.3f * t;
                grading.Contrast = 1f + 0.1f * t;
                grading.Tint = new Vector3(1f, 1f - 0.05f * t, 1f);
                sink += grading.ExposureScale + (grading.IsIdentity ? 1f : 0f);
                water.Roughness = 0.2f + 0.3f * t;
                water.WaveSpeed = 1f + t;
                water.Chop = t;
                water.DeepColor = new Vector3(0.018f, 0.15f * (1f - t), 0.24f);
                sink += water.SurfaceVector.X + water.WaveVector.W;
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            // The first pass warms up tiered JIT; the second must allocate nothing.
            if (pass == 1)
                Require(allocated == 0, $"fog/grade/water changes allocated {allocated} B over {frames} frames");
        }
        Require(float.IsFinite(sink), "allocation loop result");
        return frames * 13;
    }

    private static float MaxDelta(Vector3 a, Vector3 b) =>
        MathF.Max(MathF.Abs(a.X - b.X), MathF.Max(MathF.Abs(a.Y - b.Y), MathF.Abs(a.Z - b.Z)));

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Rendering contract failed: " + message);
    }

    private static void ExpectThrows<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException("Rendering contract failed: expected " + typeof(T).Name + " for " + message);
    }
}
