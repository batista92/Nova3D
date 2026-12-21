# Particles, transparent pass and screen overlay

Nova3D draws blended effects in one **transparent/effects pass** after opaque
geometry and water and before post-processing, plus an optional
**full-screen overlay** after post-processing and before UI. Three types cover
it:

| Type | Namespace | Purpose |
| --- | --- | --- |
| `TransparentPass` | `Nova3D.Rendering.Transparency` | Blend, depth and raster state for game-drawn blended geometry (additive or premultiplied alpha, depth read, no depth write) |
| `ParticleEmitter` + `ParticleRenderer` | `Nova3D.Rendering.Particles` | Pooled CPU-simulated particles drawn as instanced billboards or velocity streaks |
| `ScreenOverlay` | `Nova3D.Rendering.Transparency` | Full-screen tint or flash with a blend mode and an accessibility intensity cap |

See [rendering.md](rendering.md#expected-pass-order) for the frame order.

## Blend modes

`TransparentBlendMode.Additive` adds light (fire, sparks, muzzle flashes,
tracers); it is order independent and never darkens. `PremultipliedAlpha`
covers what is behind it (smoke, dust, rain, glass); output colour is
`rgb * a, a` and the batch is sorted back to front. Both test depth against the
scene (`DepthStencilState.DepthRead`), never write depth and disable culling.

## Transparent pass for game geometry

```csharp
// Load
var transparent = new TransparentPass();

// Draw, after opaque world and water, inside the HDR scene target
transparent.Begin(renderContext, TransparentBlendMode.Additive);
myGlowEffect.CurrentTechnique.Passes[0].Apply();
device.DrawIndexedPrimitives(...);           // game-owned geometry, premultiplied output
transparent.SetBlendMode(TransparentBlendMode.PremultipliedAlpha);
// ... glass panels, game-sorted back to front ...
transparent.End();                            // restores the previous blend/depth/raster states
```

The pass only owns states: the game sorts its own alpha geometry and its
shaders must write premultiplied colour (`rgb * a, a`). `Begin` while active
throws.

## Particle emitters

```csharp
// Load: descriptions are data; emitters own fixed pools.
var fire = new ParticleEffectDescription
{
    Name = "fire",
    Lifetime = new ParticleRange(0.4f, 0.8f),
    BurstCount = 60,
    EmissionShape = ParticleEmissionShape.Sphere,
    ShapeSize = new Vector3(0.3f, 0f, 0f),
    SpreadDegrees = 180f,
    Speed = new ParticleRange(2f, 6f),
    Drag = 2f,
    Gravity = new Vector3(0f, 1.5f, 0f),
    Size = ParticleCurve.Linear(0.6f, 2.2f),
    Color = new ParticleGradient((0f, new Color(255, 220, 120, 255)),
                                 (1f, new Color(200, 40, 10, 0))),
};
var explosions = new ParticleEmitter(fire, capacity: 2048, seed: 11);
var smoke = new ParticleEmitter(ParticleEffectJson.Load("Content/Effects/smoke.json"), 1024, seed: 12);
var renderer = new ParticleRenderer(GraphicsDevice, Content.Load<Effect>("Shaders/Particles"));
var additive = new ParticleMaterial(TransparentBlendMode.Additive);              // DefaultTexture
var smokeMaterial = new ParticleMaterial(TransparentBlendMode.PremultipliedAlpha,
    smokeAtlas, atlasColumns: 2, atlasRows: 2);

// Update (fixed or variable step)
explosions.Burst(hitPosition);                                   // one-shot
smoke.Emit(ref missile.SmokeStream, missile.Position, dt);       // continuous trail
explosions.Update(dt);
smoke.Update(dt);

// Draw, after opaque and water, before post
renderer.Begin(renderContext, additive);
renderer.Add(explosions);           // every emitter sharing the material: one draw
renderer.End();
renderer.Draw(renderContext, smokeMaterial, smoke);   // Begin + Add + End shortcut
```

- **Pool.** `capacity` is fixed at construction. A spawn into a full pool is
  rejected: live particles are untouched, `DroppedCount` increases and no random
  number is consumed, so exhaustion is deterministic. Dead particles are
  swap-removed during `Update`. Steady-state `Burst`, `Emit`, `Update` and
  drawing allocate nothing.
- **Simulation.** CPU, semi-implicit Euler per `Update(dt)`:
  `v = (v + gravity * dt) * exp(-drag * dt); p += v * dt`. Size and colour over
  life are pre-sampled into 64-entry tables. Lifetime, speed, rotation, rotation
  speed and size scale are `ParticleRange`s sampled per particle.
- **Determinism.** Each emitter has its own xorshift RNG from `seed`; the same
  seed, calls and `dt` sequence give bit-identical particles. `Reseed`,
  `Clear` and `ResetCounters` restart an effect without reallocating.
- **Continuous emission.** One `ParticleStream` per moving source (a missile, a
  rotor, the camera for rain). `Emit` spawns `EmissionRate * rateScale * dt`
  particles, carries the fraction to the next call, places them along the path
  from the previous position and pre-ages them, so trails stay continuous at any
  speed or frame rate. The stream's velocity (path / dt) times `InheritVelocity`
  is added to each particle. Call `stream.Reset()` when the source teleports.
  `rateScale` is the game's knob for weather intensity or reduced motion.
- **Shapes.** `Billboard`: camera-facing quad of side `size`, rotated.
  `Streak`: quad of width `size` and length `max(size, speed * StreakSeconds)`
  along the velocity, head at the particle (sparks, tracers, rain).
- **Atlas.** `ParticleMaterial` gives the grid (1 to 16 per axis); the
  description's `FrameCount` frames are picked at random or played over life.
- **Per-spawn scale.** `Burst` and `Emit` take an optional `ParticleScale`, so
  one emitter serves an effect at many sizes and brightnesses (see below).

### Per-burst scale and tint

```csharp
// One fire emitter for every explosion size, and the reduced-flashing variant.
var dim = settings.ReducedFlashing ? new Vector4(1f, 1f, 1f, 0.55f) : Vector4.One;
var blast = new ParticleScale(size: radius / 2f, extent: radius / 2f, lifetime: 1.4f, color: dim);
fire.Burst(position, 13, blast);                               // description's direction
muzzle.Burst(barrel, 2, forward, gunshipVelocity, ParticleScale.Tint(dim));
smoke.Emit(ref wreck.Smoke, wreck.Position, dt, strength, new ParticleScale(size: 1.5f));
```

| Multiplier | Applies to | Range |
| --- | --- | --- |
| `Size` | sprite size (with the size curve and `SizeScale`) | [0, 1000] |
| `Extent` | emission-shape offset and sampled speed: the burst covers proportionally more space in the same time | [0, 1000] |
| `Lifetime` | sampled lifetime; size, colour and frames still span the whole life | (0, 1000] |
| `Color` | straight RGBA of the colour gradient, rounded and clamped to 255 per channel | [0, 16] per channel |

The scale is stored in each particle it spawns (size and lifetime in existing
fields, colour in 20 bytes per particle) and never changes particles already
alive. `default(ParticleScale)` and `ParticleScale.One` are the identity and
spawn bit-identical particles to a call without a scale. A scale consumes no
random numbers, so seeded runs stay deterministic, and it allocates nothing.
Inherited source velocity, gravity and drag stay per emitter: for a strongly
geometric scale keep gravity small or use separate emitters. For additive
effects scaling alpha or RGB dims them; for premultiplied ones alpha scales
coverage.

## Renderer

`ParticleRenderer` draws one instanced call per `Begin`/`End` batch (one
material), whatever the number of emitters and particles. Billboards and
streaks mix in one batch. Premultiplied batches are radix-sorted back to front
by view depth across all their emitters; additive batches are not sorted.
`capacity` (default 16,384, up to 1,048,576) bounds one batch: particles beyond
it are not drawn and reported in `TruncatedLastBatch`. `ParticlesLastBatch`
reports the drawn count; statistics record one draw with the particle count as
instances. The renderer owns its buffers, the additive blend state and
`DefaultTexture` (soft disc); it borrows the effect, textures and emitters.

Textures are straight alpha unless the material sets
`texturePremultiplied: true` (MonoGame's content pipeline premultiplies by
default; set the flag for pipeline-built textures).

### Shader

`Particles.fx` (technique `Particles`) ships in the package and template
`Shaders/` and builds with the template's `Content.mgcb`. It declares one
sampler, no shadow maps and writes display-space premultiplied colour like the
other forward shaders. Required parameters: `ViewProjection`, `CameraRight`,
`CameraUp`, `ParticleTexture`; optional: `CameraPosition` (streak width
orientation), `AtlasGrid`, `TexturePremultiplied`, the scene fog parameters and `FogAdditive`. A game copy
missing a required parameter or the technique throws
`InvalidOperationException`.

`RenderContext.Fog` applies per particle (evaluated at the particle centre in
the vertex shader): premultiplied particles fade to the fog colour and additive
ones fade out, so far fire does not glow through dense fog. See
[rendering.md](rendering.md#fog-and-colour-grading).

Two DesktopGL rules apply to edits (MojoShader translation): branches and
selects are flattened, so the unused path must never produce NaN or Inf (guard
every `rsqrt`/division with `max`); and GLSL constants are printed with six
decimals, so an epsilon below `0.000001` becomes zero.

## Screen overlay

```csharp
var overlay = new ScreenOverlay(GraphicsDevice) { MaxIntensity = settings.ReducedFlashing ? 0.2f : 1f };

// After post-processing has resolved to the back buffer, before UI:
overlay.Draw(renderContext, Color.White, flashIntensity, TransparentBlendMode.Additive);   // lightning
overlay.Draw(renderContext, new Color(220, 30, 30), damage, TransparentBlendMode.PremultipliedAlpha); // hit tint
```

The drawn alpha is `color.A / 255 * min(intensity, MaxIntensity)`; a zero result
draws nothing and returns `false`. `LastIntensity` reports what was applied and
`ScreenOverlay.LimitIntensity` exposes the clamp for tests. Nova3D only caps:
the game owns the policy (which setting sets `MaxIntensity`, flash duration and
frequency, and whether to replace flashes with a non-flashing cue). For
photosensitivity guidance, keep large bright flashes below three per second and
use a low cap (0.2 or less) when reduced flashing is on.

## JSON effect format

```json
{
  "format": "nova3d.particle-effect",
  "version": 1,
  "name": "smoke",
  "lifetime": [1.5, 2.5],
  "emissionRate": 40,
  "emissionShape": "sphere",
  "shapeSize": [0.2, 0, 0],
  "direction": [0, 1, 0],
  "spreadDegrees": 25,
  "speed": [0.5, 1.2],
  "drag": 0.8,
  "rotationDegrees": [0, 360],
  "rotationSpeedDegrees": [-40, 40],
  "size": [[0, 0.6], [1, 3]],
  "color": [[0, "#5A5A5AC0"], [1, "#40404000"]],
  "frameCount": 4
}
```

| Field | JSON | Default |
| --- | --- | --- |
| `format`, `version` | required, `"nova3d.particle-effect"`, `1` | |
| `name` | string | `"particles"` |
| `lifetime`, `speed`, `rotationDegrees`, `rotationSpeedDegrees`, `sizeScale` | number or `[min, max]` | 1, 0, 0, 0, 1 |
| `emissionRate`, `spreadDegrees`, `inheritVelocity`, `drag`, `streakSeconds` | number | 0, 0, 0, 0, 0.05 |
| `burstCount`, `frameCount` | integer | 0, 1 |
| `shapeSize`, `direction`, `gravity` | `[x, y, z]` | 0, up, 0 |
| `emissionShape` | `point`, `sphere`, `box` | `point` |
| `renderShape` | `billboard`, `streak` | `billboard` |
| `frameMode` | `random`, `overLife` | `random` |
| `size` | number or `[[t, value], ...]` (up to 8 keys, ascending t in [0, 1]) | 1 |
| `color` | `"#RRGGBB[AA]"` or `[[t, "#RRGGBB[AA]"], ...]`, straight alpha | white |

Unknown properties, wrong types, numeric strings for enums and invalid values
throw `FormatException` naming the file and property. The same validation
applies to code-built descriptions (`ArgumentException` from
`ParticleEffectDescription.Validate` or the emitter constructor).

## Limits (0.5)

- **No soft particles.** Nova3D has no readable scene depth texture (the HDR
  target's depth buffer cannot be sampled), so particles intersect geometry
  with a hard edge. Keep large smoke quads small near walls and the floor, or
  spawn them away from geometry.
- CPU simulation only: at 50,000 live particles the benchmark measured about
  0.6 ms of simulation and 1.8 ms of draw submission (p50) on the development
  machine ([performance.md](performance.md#particle-benchmark)). No GPU compute,
  collisions, sub-emitters, lights or shadows from particles; particles are
  unlit and receive no shadows.
- World space only: particles do not follow their emitter after spawn (move
  the stream instead). Box shapes are world-aligned.
- Sorting is per batch: two premultiplied batches are not interleaved with
  each other or with game-drawn alpha geometry. Draw the farther group first.
- glTF `BLEND` materials still render opaque in `GltfModelRenderer` and
  `InstancedGltfModelBatch`; `TransparentPass` is for game-drawn geometry.
- Requires the HiDef profile (hardware instancing).

## Regression coverage

- `RenderingContractTests` (`eng/validate.ps1`): determinism (with scaled
  bursts), deterministic pool exhaustion, continuous emission along a path,
  integration against the closed form, size/colour/frame over life, per-spawn
  scale (identity is bit-identical, exact multipliers against an unscaled twin,
  no random numbers consumed, live particles untouched, scaled streams,
  validation), back-to-front sort, JSON parsing and rejection, overlay clamp,
  and 0 B over 2,000 steady frames with full emitters and scaled spawns.
- `particles-effects` visual baseline (`eng/run-visual-regression.ps1`): additive
  bursts, alpha atlas smoke, a missile trail, sparks and rain streaks over a
  lit, shadowed floor, with a capped red tint. Its capture also asserts that
  particles behind a wall are hidden (and visible without it), particle
  presence in three draws, the overlay cap within 3/255 and zero steady-state
  allocation (exit code 4).
- `--particle-benchmark OUTPUT.json` in the benchmark host (5k/20k/50k).
