using Microsoft.Xna.Framework;
using Nova3D.Rendering.Particles;
using Nova3D.Rendering.Transparency;

// Headless regressions for the CPU half of the particle system (F1) and the
// overlay intensity cap (F20). GPU behaviour is covered by the particles-effects
// visual capture.
internal static class ParticleContracts
{
    public static string Run()
    {
        var checks = 0;
        Determinism(); checks++;
        PoolExhaustion(); checks++;
        ContinuousEmission(); checks++;
        Integration(); checks++;
        OverLife(); checks++;
        var scaled = SpawnScale(); checks++;
        var sorted = Sorting(); checks++;
        var (frames, particles) = SteadyStateAllocation(); checks++;
        OverlayLimit(); checks++;
        Json(); checks++;
        Validation(); checks++;
        return $"particles: {checks} checks, 0 B over {frames} frames with {particles} live particles, " +
               $"radix sort of {sorted} back to front, {scaled} scaled spawns checked against unscaled twins";
    }

    private static ParticleEffectDescription Fire() => new()
    {
        Name = "fire",
        Lifetime = new ParticleRange(0.4f, 0.9f),
        BurstCount = 40,
        EmissionShape = ParticleEmissionShape.Sphere,
        ShapeSize = new Vector3(0.5f),
        SpreadDegrees = 180f,
        Speed = new ParticleRange(2f, 8f),
        Gravity = new Vector3(0f, 2f, 0f),
        Drag = 2f,
        RotationDegrees = new ParticleRange(0f, 360f),
        RotationSpeedDegrees = new ParticleRange(-90f, 90f),
        Size = new ParticleCurve((0f, 0.5f), (0.3f, 2f), (1f, 3f)),
        SizeScale = new ParticleRange(0.7f, 1.3f),
        Color = new ParticleGradient((0f, new Color(255, 240, 180, 255)), (0.5f, new Color(255, 96, 32, 192)),
            (1f, new Color(64, 16, 0, 0))),
        FrameCount = 4
    };

    private static ParticleEffectDescription Smoke() => new()
    {
        Name = "smoke",
        Lifetime = new ParticleRange(1.5f, 2.5f),
        EmissionRate = 60f,
        Direction = Vector3.Up,
        SpreadDegrees = 25f,
        Speed = new ParticleRange(0.5f, 1.5f),
        InheritVelocity = 0.2f,
        Drag = 0.5f,
        Size = ParticleCurve.Linear(0.8f, 4f),
        Color = ParticleGradient.Linear(new Color(90, 90, 90, 200), new Color(60, 60, 60, 0)),
        FrameCount = 4,
        FrameMode = ParticleFrameMode.OverLife
    };

    private static ParticleEffectDescription Sparks() => new()
    {
        Name = "sparks",
        Lifetime = new ParticleRange(0.3f, 0.6f),
        BurstCount = 30,
        SpreadDegrees = 70f,
        Speed = new ParticleRange(10f, 20f),
        Gravity = new Vector3(0f, -9.8f, 0f),
        Size = ParticleCurve.Constant(0.08f),
        Color = ParticleGradient.Linear(new Color(255, 220, 140, 255), new Color(255, 80, 20, 0)),
        RenderShape = ParticleRenderShape.Streak,
        StreakSeconds = 0.04f
    };

    private static void Determinism()
    {
        var builderA = new ParticleBatchBuilder(4096);
        var builderB = new ParticleBatchBuilder(4096);
        var a = new[] { new ParticleEmitter(Fire(), 1024, 77), new ParticleEmitter(Smoke(), 1024, 78) };
        var b = new[] { new ParticleEmitter(Fire(), 1024, 77), new ParticleEmitter(Smoke(), 1024, 78) };
        var streamA = new ParticleStream();
        var streamB = new ParticleStream();
        for (var frame = 0; frame < 240; frame++)
        {
            Step(a, ref streamA, frame);
            Step(b, ref streamB, frame);
            builderA.Clear();
            builderB.Clear();
            foreach (var emitter in a) builderA.Add(emitter);
            foreach (var emitter in b) builderB.Add(emitter);
            Require(builderA.Count == builderB.Count, "same seed, same particle count");
            for (var index = 0; index < builderA.Count; index++)
                Require(builderA.Instances[index].Equals(builderB.Instances[index]), $"frame {frame} particle {index} differs");
        }
        Require(builderA.Count > 0, "determinism scene produced particles");

        var other = new ParticleEmitter(Fire(), 64, 78);
        var reference = new ParticleEmitter(Fire(), 64, 77);
        other.Burst(Vector3.Zero, 8);
        reference.Burst(Vector3.Zero, 8);
        Require(!other.Particles.SequenceEqualTo(reference.Particles), "different seeds produce different particles");

        static void Step(ParticleEmitter[] emitters, ref ParticleStream stream, int frame)
        {
            const float step = 1f / 60f;
            foreach (var emitter in emitters) emitter.Update(step);
            if (frame % 20 == 0) emitters[0].Burst(new Vector3(frame * 0.1f, 0f, 0f));
            if (frame % 30 == 5)
                emitters[0].Burst(new Vector3(0f, frame * 0.1f, 0f), 10,
                    new ParticleScale(2f, 1.5f, 0.8f, new Vector4(1f, 0.8f, 0.6f, 0.5f)));
            var source = new Vector3(MathF.Cos(frame * 0.05f) * 5f, 1f, MathF.Sin(frame * 0.05f) * 5f);
            emitters[1].Emit(ref stream, source, step);
        }
    }

    private static void PoolExhaustion()
    {
        var emitter = new ParticleEmitter(Fire(), 100, 5);
        Require(emitter.Burst(Vector3.Zero, 150) == 100, "burst into an empty 100-particle pool spawns 100");
        Require(emitter.ActiveCount == 100 && emitter.DroppedCount == 50 && emitter.SpawnedCount == 100,
            "50 spawns dropped, nothing replaced");
        var before = emitter.Particles.ToArray();
        Require(emitter.Burst(Vector3.One, 10) == 0 && emitter.DroppedCount == 60, "full pool rejects every spawn");
        var stream = new ParticleStream();
        Require(emitter.Particles.SequenceEqualTo(before), "rejected spawns leave live particles untouched");

        // A rejected spawn consumes no random numbers: after expiry the pool
        // continues the exact sequence of an emitter that never overflowed.
        var control = new ParticleEmitter(Fire(), 100, 5);
        control.Burst(Vector3.Zero, 100);
        for (var frame = 0; frame < 60; frame++)
        {
            emitter.Update(1f / 60f);
            control.Update(1f / 60f);
        }
        Require(emitter.ActiveCount == 0 && control.ActiveCount == 0, "every particle expired after its lifetime");
        emitter.Burst(Vector3.Zero, 20);
        control.Burst(Vector3.Zero, 20);
        Require(emitter.Particles.SequenceEqualTo(control.Particles), "overflow does not perturb later spawns");

        var continuous = new ParticleEmitter(Smoke(), 10, 3);
        for (var frame = 0; frame < 120; frame++)
        {
            continuous.Update(1f / 60f);
            continuous.Emit(ref stream, Vector3.Zero, 1f / 60f);
        }
        Require(continuous.ActiveCount is > 0 and <= 10 && continuous.DroppedCount > 0 &&
                continuous.SpawnedCount + continuous.DroppedCount == 120,
            $"continuous emission into a full pool: {continuous.SpawnedCount} + {continuous.DroppedCount} of 120");

        var builder = new ParticleBatchBuilder(64);
        builder.Clear();
        builder.Add(new ParticleEmitter(Fire(), 50, 1).WithBurst(50));
        builder.Add(new ParticleEmitter(Fire(), 50, 2).WithBurst(50));
        Require(builder.Count == 64 && builder.Truncated == 36, "batch truncates beyond its capacity, in add order");
    }

    private static ParticleEmitter WithBurst(this ParticleEmitter emitter, int count)
    {
        emitter.Burst(Vector3.Zero, count);
        return emitter;
    }

    private static void ContinuousEmission()
    {
        var description = Smoke();
        description.EmissionRate = 30f;
        description.Speed = 0f;
        description.SpreadDegrees = 0f;
        description.Lifetime = 10f;
        var emitter = new ParticleEmitter(description, 1000, 1);
        var stream = new ParticleStream();
        var total = 0;
        for (var frame = 0; frame < 60; frame++) total += emitter.Emit(ref stream, Vector3.Zero, 1f / 60f);
        Require(total == 30 && emitter.ActiveCount == 30, $"30/s for one second emits exactly 30 (got {total})");

        // A moving source spreads one step's particles along its path.
        emitter.Clear();
        stream.Reset();
        description.EmissionRate = 600f;
        var mover = new ParticleEmitter(description, 1000, 1);
        mover.Emit(ref stream, Vector3.Zero, 0f);
        var spawned = mover.Emit(ref stream, new Vector3(10f, 0f, 0f), 1f / 60f);
        Require(spawned == 10, "600/s over one 1/60 s step emits 10");
        // Particle k crosses at fraction f = k / 10 of the step, at x = 10 f, then is
        // pre-aged by (1 - f) / 60 s at the inherited 0.2 * 600 = 120 units/s: x = 2 + 8 f.
        var xs = mover.Particles.ToArray().Select(particle => particle.Position.X).Order().ToArray();
        for (var index = 0; index < xs.Length; index++)
            Require(MathF.Abs(xs[index] - (2f + 8f * (index + 1) / 10f)) < 1e-3f,
                $"trail particle {index} at {xs[index]:F4} along the path");
        Require(mover.Particles.ToArray().All(particle => MathF.Abs(particle.Velocity.X - 120f) < 1e-2f),
            "trail inherits 20% of the source velocity");

        var rate = new ParticleEmitter(description, 1000, 1);
        var scaled = new ParticleStream();
        var scaledTotal = 0;
        for (var frame = 0; frame < 60; frame++) scaledTotal += rate.Emit(ref scaled, Vector3.Zero, 1f / 60f, 0.25f);
        Require(scaledTotal == 150, $"rate scale 0.25 emits 150 of 600 (got {scaledTotal})");
    }

    private static void Integration()
    {
        // Semi-implicit Euler with constant gravity and no drag:
        // p_n = p_0 + v_0 n dt + g dt^2 n (n + 1) / 2.
        var description = new ParticleEffectDescription
        {
            Name = "ballistic", Lifetime = 10f, Speed = 5f, Direction = new Vector3(1f, 1f, 0f),
            Gravity = new Vector3(0f, -9.8f, 0f)
        };
        var emitter = new ParticleEmitter(description, 1, 1);
        emitter.Burst(Vector3.Zero, 1);
        const float dt = 1f / 60f;
        const int steps = 90;
        for (var step = 0; step < steps; step++) emitter.Update(dt);
        var v0 = Vector3.Normalize(new Vector3(1f, 1f, 0f)) * 5f;
        var expected = v0 * steps * dt + new Vector3(0f, -9.8f, 0f) * dt * dt * steps * (steps + 1) / 2f;
        var actual = emitter.Particles[0].Position;
        Require(Vector3.Distance(actual, expected) < 1e-3f, $"ballistic position {actual} vs {expected}");

        description.Drag = 1.5f;
        description.Gravity = Vector3.Zero;
        var damped = new ParticleEmitter(description, 1, 1);
        damped.Burst(Vector3.Zero, 1);
        for (var step = 0; step < 60; step++) damped.Update(dt);
        var speed = damped.Particles[0].Velocity.Length();
        Require(MathF.Abs(speed - 5f * MathF.Exp(-1.5f)) < 1e-3f, $"drag damps speed exponentially ({speed})");

        description.Lifetime = 0.5f;
        var shortLived = new ParticleEmitter(description, 1, 1);
        shortLived.Burst(Vector3.Zero, 1);
        for (var step = 0; step < 29; step++) shortLived.Update(dt);
        Require(shortLived.ActiveCount == 1, "alive before its lifetime");
        shortLived.Update(dt);
        shortLived.Update(dt);
        Require(shortLived.ActiveCount == 0, "removed once its lifetime elapsed");
    }

    private static void OverLife()
    {
        var description = Smoke();
        description.Lifetime = 1f;
        description.SizeScale = 1f;
        var emitter = new ParticleEmitter(description, 4, 1);
        var stream = new ParticleStream();
        emitter.Burst(Vector3.Zero, 1);
        for (var step = 0; step < 33; step++) emitter.Update(1f / 60f);
        var builder = new ParticleBatchBuilder(4);
        builder.Clear();
        builder.Add(emitter);
        var instance = builder.Instances[0];
        Require(MathF.Abs(instance.Shape.X - 2.56f) < 0.06f, $"size at 55% of life follows the curve ({instance.Shape.X})");
        Require(Math.Abs(instance.Color.A - 90) <= 3, $"alpha at 55% of life is interpolated ({instance.Color.A})");
        Require(instance.Shape.W == 2f, $"frame over life at 55% of life is 2 of 4 ({instance.Shape.W})");
        Require(instance.Shape.Z == 0f, "billboards carry no streak length");

        var sparks = new ParticleEmitter(Sparks(), 8, 1);
        sparks.Burst(Vector3.Zero, 1);
        builder.Clear();
        builder.Add(sparks);
        Require(MathF.Abs(builder.Instances[0].Shape.Z - 0.04f) < 1e-6f, "streaks carry their stretch seconds");
        _ = stream;
    }

    /// <summary>
    /// F26: per-burst/per-emit size, extent, lifetime and colour multipliers. An
    /// identity scale is bit-identical to no scale; a scale multiplies exactly the
    /// documented quantities of the particles it spawns, consumes no random numbers
    /// (later spawns match an unscaled twin) and leaves live particles alone.
    /// </summary>
    private static int SpawnScale()
    {
        var plain = new ParticleEmitter(Fire(), 256, 41);
        var one = new ParticleEmitter(Fire(), 256, 41);
        var zero = new ParticleEmitter(Fire(), 256, 41);
        plain.Burst(new Vector3(1f, 2f, 3f), 40, Vector3.Up, new Vector3(4f, 0f, 0f));
        one.Burst(new Vector3(1f, 2f, 3f), 40, Vector3.Up, new Vector3(4f, 0f, 0f), ParticleScale.One);
        zero.Burst(new Vector3(1f, 2f, 3f), 40, Vector3.Up, new Vector3(4f, 0f, 0f), new ParticleScale());
        Require(one.Particles.SequenceEqualTo(plain.Particles) && zero.Particles.SequenceEqualTo(plain.Particles),
            "an identity scale spawns bit-identical particles");
        Require(ParticleScale.One.IsIdentity && new ParticleScale(1f, 1f, 1f, Vector4.One).IsIdentity &&
                default(ParticleScale) == new ParticleScale() && default(ParticleScale).Size == 1f &&
                default(ParticleScale).Color == Vector4.One, "default(ParticleScale) reads as all ones");

        // Same seed, same calls; only the scale differs.
        var tint = new Vector4(1f, 0.8f, 0.6f, 0.55f);
        var big = new ParticleScale(size: 3f, extent: 2f, lifetime: 1.5f, color: tint);
        var reference = new ParticleEmitter(Fire(), 256, 42);
        var scaled = new ParticleEmitter(Fire(), 256, 42);
        reference.Burst(Vector3.Zero, 30);
        scaled.Burst(Vector3.Zero, 30, big);
        var count = 0;
        for (var index = 0; index < 30; index++, count++)
        {
            var a = reference.Particles[index];
            var b = scaled.Particles[index];
            Require(b.Position == a.Position * 2f, $"extent doubles the emission offset ({index})");
            Require(b.Velocity == a.Velocity * 2f, $"extent doubles the sampled speed ({index})");
            Require(b.SizeScale == a.SizeScale * 3f, $"size triples the sprite size ({index})");
            Require(MathF.Abs(b.InverseLifetime * 1.5f - a.InverseLifetime) <= a.InverseLifetime * 1e-6f,
                $"lifetime x1.5 ({index})");
            Require(b.Rotation == a.Rotation && b.RotationSpeed == a.RotationSpeed && b.Frame == a.Frame,
                $"other samples unchanged ({index})");
            Require(b.Tinted && b.ColorScale == tint && !a.Tinted, $"colour scale stored per particle ({index})");
        }

        // Gather: size and straight-alpha colour multiplied, then clamped.
        var builderA = new ParticleBatchBuilder(64);
        var builderB = new ParticleBatchBuilder(64);
        builderA.Clear();
        builderB.Clear();
        builderA.Add(reference);
        builderB.Add(scaled);
        for (var index = 0; index < 30; index++)
        {
            var a = builderA.Instances[index];
            var b = builderB.Instances[index];
            Require(MathF.Abs(b.Shape.X - a.Shape.X * 3f) <= a.Shape.X * 1e-5f, $"drawn size x3 ({index})");
            Require(b.Color.R == a.Color.R && Math.Abs(b.Color.G - a.Color.G * 0.8f) <= 1f &&
                    Math.Abs(b.Color.B - a.Color.B * 0.6f) <= 1f && Math.Abs(b.Color.A - a.Color.A * 0.55f) <= 1f,
                $"drawn colour scaled ({index}: {a.Color} -> {b.Color})");
        }
        Require(ParticleBatchBuilder.Tint(new Color(200, 100, 50, 255), new Vector4(2f)) == new Color(255, 200, 100, 255),
            "a brightening colour scale clamps to 1");

        // No random numbers consumed: the next unscaled burst matches the twin's.
        reference.Clear();
        scaled.Clear();
        reference.Burst(Vector3.Zero, 12);
        scaled.Burst(Vector3.Zero, 12);
        Require(scaled.Particles.SequenceEqualTo(reference.Particles), "a scale consumes no random numbers");

        // A scaled burst leaves live particles alone and expires at its own lifetime.
        var live = scaled.Particles.ToArray();
        scaled.Burst(Vector3.One, 5, new ParticleScale(lifetime: 0.01f));
        for (var index = 0; index < live.Length; index++)
            Require(scaled.Particles[index].Equals(live[index]), "earlier particles untouched");
        scaled.Update(0.02f);
        Require(scaled.ActiveCount == live.Length, "short-lived scaled particles expired, the others did not");

        // Continuous emission: same count and path, scaled particles.
        var smoke = Smoke();
        smoke.SpreadDegrees = 0f;
        var streamA = new ParticleStream();
        var streamB = new ParticleStream();
        var trailA = new ParticleEmitter(smoke, 256, 43);
        var trailB = new ParticleEmitter(smoke, 256, 43);
        for (var frame = 0; frame < 30; frame++)
        {
            var at = new Vector3(frame * 0.5f, 0f, 0f);
            var spawnedA = trailA.Emit(ref streamA, at, 1f / 60f);
            var spawnedB = trailB.Emit(ref streamB, at, 1f / 60f, 1f, new ParticleScale(size: 2f, color: new Vector4(0.5f)));
            Require(spawnedA == spawnedB, "a scale does not change the emission rate");
        }
        Require(trailA.ActiveCount > 0 && trailA.ActiveCount == trailB.ActiveCount, "scaled stream emitted");
        for (var index = 0; index < trailA.ActiveCount; index++, count++)
        {
            var a = trailA.Particles[index];
            var b = trailB.Particles[index];
            Require(b.Position == a.Position && b.SizeScale == a.SizeScale * 2f && b.ColorScale == new Vector4(0.5f),
                $"scaled stream particle {index}");
        }

        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(size: -1f), "negative size");
        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(extent: float.NaN), "NaN extent");
        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(lifetime: 0f), "zero lifetime");
        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(size: 1001f), "size above the maximum");
        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(color: new Vector4(1f, -0.1f, 1f, 1f)), "negative colour");
        ExpectThrows<ArgumentOutOfRangeException>(() => _ = new ParticleScale(color: new Vector4(17f)), "colour above 16");
        Require(new ParticleScale(size: 0f).Size == 0f, "size 0 is accepted (invisible)");
        return count;
    }

    private static int Sorting()
    {
        var description = Smoke();
        description.EmissionShape = ParticleEmissionShape.Box;
        description.ShapeSize = new Vector3(40f, 10f, 40f);
        var emitter = new ParticleEmitter(description, 5000, 11);
        emitter.Burst(Vector3.Zero, 5000);
        var builder = new ParticleBatchBuilder(5000);
        builder.Clear();
        builder.Add(emitter);
        var camera = new Vector3(5f, 20f, 70f);
        var forward = Vector3.Normalize(-camera);
        builder.SortBackToFront(camera, forward);
        var depths = builder.Instances.Take(builder.Count).Select(item => Vector3.Dot(item.Position - camera, forward)).ToArray();
        var tolerance = (depths.Max() - depths.Min()) / 65535f * 1.01f;
        for (var index = 1; index < depths.Length; index++)
            Require(depths[index] <= depths[index - 1] + tolerance, $"sorted back to front at {index}");
        var positions = new HashSet<Vector3>(emitter.Particles.ToArray().Select(particle => particle.Position));
        Require(builder.Instances.Take(builder.Count).All(item => positions.Contains(item.Position)) &&
                builder.Instances.Take(builder.Count).Select(item => item.Position).Distinct().Count() == positions.Count,
            "sorting is a permutation");
        return builder.Count;
    }

    private static (int Frames, int Particles) SteadyStateAllocation()
    {
        var emitters = new[]
        {
            new ParticleEmitter(Fire(), 4096, 1),
            new ParticleEmitter(Smoke(), 2048, 2),
            new ParticleEmitter(Sparks(), 4096, 3)
        };
        var smokeDescription = Smoke();
        smokeDescription.EmissionRate = 4000f;
        var heavySmoke = new ParticleEmitter(smokeDescription, 2048, 4);
        var builder = new ParticleBatchBuilder(16384);
        var streams = new ParticleStream[8];
        var heavyStreams = new ParticleStream[8];
        var camera = new Vector3(0f, 30f, 60f);
        var forward = Vector3.Normalize(-camera);
        const int Warmup = 300;
        const int Frames = 2000;
        long allocated = 0;
        var maxLive = 0;
        for (var frame = 0; frame < Warmup + Frames; frame++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            const float step = 1f / 60f;
            foreach (var emitter in emitters) emitter.Update(step);
            heavySmoke.Update(step);
            emitters[0].Burst(new Vector3(frame % 13, 0f, 0f));
            emitters[2].Burst(new Vector3(0f, 1f, frame % 7), 30, Vector3.Up, new Vector3(3f, 0f, 0f),
                new ParticleScale(1f + frame % 5, 1.2f, 0.9f, new Vector4(1f, 1f, 1f, 0.55f)));
            for (var index = 0; index < streams.Length; index++)
            {
                var angle = frame * 0.03f + index;
                emitters[1].Emit(ref streams[index], new Vector3(MathF.Cos(angle) * 9f, 2f, MathF.Sin(angle) * 9f),
                    Vector3.Up, step, 1f, new ParticleScale(size: 1f + index * 0.25f, color: new Vector4(0.9f)));
                heavySmoke.Emit(ref heavyStreams[index], new Vector3(index, 0f, 0f), step);
            }
            builder.Clear();
            builder.Add(emitters[1]);
            builder.Add(heavySmoke);
            builder.SortBackToFront(camera, forward);
            builder.Clear();
            builder.Add(emitters[0]);
            builder.Add(emitters[2]);
            _ = ScreenOverlay.LimitIntensity(frame * 0.01f, 0.25f);
            if (frame >= Warmup) allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            maxLive = Math.Max(maxLive, emitters.Sum(emitter => emitter.ActiveCount) + heavySmoke.ActiveCount);
        }
        Require(heavySmoke.ActiveCount == heavySmoke.Capacity && heavySmoke.DroppedCount > 0, "a full pool is exercised");
        Require(allocated == 0, $"particle emission, simulation, gather and sort allocated {allocated} B over {Frames} frames");
        return (Frames, maxLive);
    }

    private static void OverlayLimit()
    {
        Require(ScreenOverlay.LimitIntensity(0.8f, 1f) == 0.8f, "uncapped request passes");
        Require(ScreenOverlay.LimitIntensity(0.8f, 0.25f) == 0.25f, "reduced-flashing cap clamps the request");
        Require(ScreenOverlay.LimitIntensity(0.1f, 0.25f) == 0.1f, "requests below the cap pass");
        Require(ScreenOverlay.LimitIntensity(0.8f, 0f) == 0f, "cap 0 disables the overlay");
        Require(ScreenOverlay.LimitIntensity(-1f, 1f) == 0f, "negative intensity resolves to 0");
        Require(ScreenOverlay.LimitIntensity(float.NaN, 1f) == 0f, "NaN intensity never flashes");
        Require(ScreenOverlay.LimitIntensity(float.PositiveInfinity, 1f) == 0f, "infinite intensity never flashes");
        Require(ScreenOverlay.LimitIntensity(3f, 7f) == 1f, "cap is itself limited to 1");
    }

    private static void Json()
    {
        const string json = """
            {
              "format": "nova3d.particle-effect",
              "version": 1,
              "name": "explosion-fire",
              "lifetime": [0.4, 0.9],
              "burstCount": 60,
              "emissionShape": "sphere",
              "shapeSize": [0.6, 0, 0],
              "spreadDegrees": 180,
              "speed": [3, 9],
              "gravity": [0, 1.5, 0],
              "drag": 2,
              "rotationDegrees": [0, 360],
              "size": [[0, 0.6], [0.25, 2.4], [1, 3.2]],
              "sizeScale": [0.7, 1.3],
              "color": [[0, "#FFF0B4FF"], [0.5, "#FF6020C0"], [1, "#40100000"]],
              "renderShape": "billboard",
              "frameCount": 4,
              "frameMode": "random"
            }
            """;
        var description = ParticleEffectJson.Parse("﻿" + json, "test.json");
        Require(description.Name == "explosion-fire" && description.BurstCount == 60 &&
                description.Lifetime == new ParticleRange(0.4f, 0.9f) &&
                description.EmissionShape == ParticleEmissionShape.Sphere && description.FrameCount == 4 &&
                description.Size.Keys.Count == 3 && MathF.Abs(description.Size.Evaluate(0.25f) - 2.4f) < 1e-5f &&
                description.Color.Evaluate(1f).W == 0f, "JSON fields map to the description");
        _ = new ParticleEmitter(description, 16);

        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("\"drag\"", "\"dragg\"")), "unknown property");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("\"version\": 1", "\"version\": 2")), "future version");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("nova3d.particle-effect", "nova3d.scene")), "wrong format");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("[0.4, 0.9]", "[0.9, 0.4]")), "inverted range");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("\"sphere\"", "\"cone\"")), "unknown enum");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("\"sphere\"", "\"1\"")), "numeric enum");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("#FF6020C0", "red")), "bad color");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse(json.Replace("[0.25, 2.4]", "[1.5, 2.4]")), "curve time");
        ExpectThrows<FormatException>(() => ParticleEffectJson.Parse("{"), "malformed JSON");
    }

    private static void Validation()
    {
        ExpectThrows<ArgumentOutOfRangeException>(() => new ParticleEmitter(Fire(), 0), "zero capacity");
        ExpectThrows<ArgumentException>(() => new ParticleEmitter(Fire().With(d => d.Lifetime = 0f), 8), "zero lifetime");
        ExpectThrows<ArgumentException>(() => new ParticleEmitter(Fire().With(d => d.SpreadDegrees = 200f), 8), "spread");
        ExpectThrows<ArgumentException>(() => new ParticleEmitter(Fire().With(d => d.Direction = Vector3.Zero), 8), "direction");
        ExpectThrows<ArgumentException>(() => new ParticleEmitter(Fire().With(d => d.FrameCount = 0), 8), "frame count");
        ExpectThrows<ArgumentException>(() => new ParticleCurve(), "empty curve");
        ExpectThrows<ArgumentException>(() => new ParticleCurve((0.5f, 1f), (0.2f, 1f)), "descending curve");
        var emitter = new ParticleEmitter(Fire(), 8);
        ExpectThrows<ArgumentOutOfRangeException>(() => emitter.Update(-1f), "negative step");
        ExpectThrows<ArgumentOutOfRangeException>(() => emitter.Update(float.NaN), "NaN step");
        ExpectThrows<ArgumentException>(() => emitter.Burst(new Vector3(float.NaN), 1), "NaN position");
        ExpectThrows<ArgumentOutOfRangeException>(() => emitter.Burst(Vector3.Zero, -1), "negative count");

        // The emitter copies the description: later edits do not leak in.
        var description = Fire();
        var copy = new ParticleEmitter(description, 8, 1);
        description.Lifetime = 100f;
        copy.Burst(Vector3.Zero, 1);
        Require(copy.Particles[0].InverseLifetime > 1f / 1f, "emitter keeps the validated copy");
        ExpectThrows<ArgumentOutOfRangeException>(() => new ParticleMaterial(TransparentBlendMode.Additive, atlasColumns: 0), "atlas");
    }

    private static ParticleEffectDescription With(this ParticleEffectDescription description,
        Action<ParticleEffectDescription> change)
    {
        change(description);
        return description;
    }

    private static bool SequenceEqualTo(this ReadOnlySpan<Particle> span, ReadOnlySpan<Particle> other)
    {
        if (span.Length != other.Length) return false;
        for (var index = 0; index < span.Length; index++)
            if (!span[index].Equals(other[index])) return false;
        return true;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Particle contract failed: " + message);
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
        throw new InvalidOperationException("Particle contract failed: expected " + typeof(T).Name + " for " + message);
    }
}
