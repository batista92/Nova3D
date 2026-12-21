# Materials

Materials express render semantics and parameter binding. They do not own the
effect or textures they reference.

## Material base

`Material.Effect` may come from a fixed `Effect` or `Func<Effect>`. Use the
provider form for versioned shader hot reload:

```csharp
var material = new PbrMaterial(
    "building", () => shaderHandle.Value, sun, environment);
```

Do not cache `material.Effect` across frames when using a provider.

## PBR material

`PbrMaterial` uses metallic-roughness PBR with direct directional light and
split-sum IBL. Supported inputs are:

- linear albedo factor;
- metallic, roughness and ambient-occlusion factors;
- base-color texture, interpreted as sRGB;
- tangent-space normal texture and normal scale;
- glTF metallic-roughness texture: G = roughness, B = metallic;
- occlusion texture: R = occlusion;
- exposure and debug views.

Normal mapping reconstructs the tangent basis from world-position and UV
derivatives. v0.2 supports `TEXCOORD_0` only. glTF alpha `BLEND` is currently
rendered as opaque.

`PBR.fx` contains `PBR`, `PBRSkinned` and `PBRInstanced`. `GltfModelRenderer`
selects `PBR` or `PBRSkinned`; game code should pass its `GltfSkeletonPose`
instead of changing the effect technique or uploading `JointPalette` directly.

`InstancedGltfModelBatch` creates one `PbrMaterial` per glTF material with the
`PBRInstanced` technique and the same factor/texture mapping as
`GltfModelRenderer`, so an instanced placement shades like a single one (the
`gltf-instanced-csm` capture checks pixel parity). All three techniques share one
pixel shader and the same 11 samplers. `ApplySurface(world)` still receives the
glTF node transform; the placement comes from the instance stream. A material
used directly with `PBRInstanced` must be drawn with an `InstanceTransform`
stream bound, as the batch does.

Every PBR technique also binds `RenderContext.Fog` (see
[rendering.md](rendering.md#fog-and-colour-grading)) and the environment's
`Scale`.

## Image-based lighting

`ImageBasedLighting` holds the split-sum textures (environment, irradiance,
GGX-prefiltered cubes and the BRDF LUT). Two factories bake them on the CPU and
upload once, on the graphics thread:

```csharp
// LoadContent; dispose in UnloadContent.
var sky = ImageBasedLighting.CreateGradient(GraphicsDevice,
    zenith: new Vector3(0.32f, 0.40f, 0.55f),
    horizon: new Vector3(0.50f, 0.52f, 0.54f),
    ground: new Vector3(0.14f, 0.12f, 0.10f));   // environmentSize: 32 (4-256, power of two)
var flat = ImageBasedLighting.CreateUniform(GraphicsDevice, new Vector3(0.4f));

// Every frame, no texture re-upload, 0 B:
sky.Intensity = stormDarkness;                 // >= 0, default 1
sky.Tint = new Vector3(0.85f, 0.92f, 1.10f);   // >= 0 per channel, default 1
```

Colours are linear radiance (finite, >= 0). The gradient is
`lerp(horizon, zenith, sqrt(y))` above the horizon and
`lerp(horizon, ground, sqrt(-y))` below. Baking uses 256 cosine samples per
irradiance texel (8x8 faces), 128 GGX samples per prefiltered texel (one mip
per roughness step, `PrefilteredMipCount` = log2(size) + 1) and a 64x64 BRDF
LUT (about 1.6 million samples for a 32-pixel gradient), so bake at load or on
a level change, never per frame. Factory instances own their textures and `Dispose` releases them; the
public constructor borrows game-made textures and `Dispose` leaves them alone.
`Intensity` and `Tint` multiply the whole ambient (diffuse plus specular IBL)
term through `EnvironmentScaleDelta`. `Terrain.fx` declares the same parameter
for games that bind IBL to it by hand.

## Terrain material

`TerrainMaterial` binds directional light, texture scale, triplanar sharpness,
scene fog and a `TerrainLayerSet`. Layer texture names must match shader
parameter names. `TerrainLayerSet.Apply` builds those names once and allocates
nothing per frame.

## Forward-lit and water materials

`ForwardLitMaterial` is the lightweight path used by benchmark geometry and
vegetation; it binds scene fog. `WaterMaterial` binds camera, sun, the wave
phase, scene fog and its `Appearance` for `WaterRenderer`. Do not add gameplay state to
either material.

`WaterMaterial.Appearance` (`WaterAppearance`) sets the water look; the defaults
are the 0.4 constants and render the same pixels:

| Property | Default | Range | Effect |
|---|---|---|---|
| `ShallowColor` | (0.035, 0.31, 0.40) | [0, 4] | lit, shallow tone |
| `DeepColor` | (0.018, 0.15, 0.24) | [0, 4] | deep tone |
| `SkyColor` | (0.42, 0.52, 0.64) | [0, 4] | Fresnel reflection at grazing angles |
| `WaveAmplitude` | 1 | [0, 8] | normal-slope multiplier |
| `WaveFrequency` | 1 | [0.05, 8] | spatial frequency (shorter waves above 1) |
| `WaveSpeed` | 1 | [0, 16] | animation speed; may change every frame (see below); use it instead of speeding up the time passed to `Draw` |
| `Chop` | 0 | [0, 4] | extra short, steep octave for rough sea |
| `Roughness` | 0.2 | [0.02, 1] | sun highlight: exponent 96 * (0.2 / r)^2, energy-normalised peak |
| `Opacity` | 0.82 | [0, 1] | surface alpha; fog raises it towards 1 |

Values are validated, allocation-free to change and sent as offsets from the
defaults, so an unbound parameter also means the default.

Pass the plain game clock to `WaterRenderer.Draw(context, time)`. The material
integrates the speed over it on the CPU: each apply advances
`WaterMaterial.WavePhase` by `(time - previous time) * WaveSpeed` and binds the
phase as the shader's `Time`. A speed ramp or drop therefore changes only how
fast the waves move, never where they are. At a constant speed 1 the phase is
the clock bit for bit (the 0.4 water); until the first speed change it is
`time * WaveSpeed`. Call `ResetWavePhase()` when the clock restarts (a new
level); rewinding the clock without it moves the waves back by
`rewind * WaveSpeed`. A game that drives `Water.fx` without `WaterMaterial`
binds its own integrated phase as `Time` and leaves `WaveDelta.z` at 0.

0.5.0-rc.1 multiplied the clock by the current speed in the shader, so a ramp
from 1 to 2 over 25 s starting at 220 s ran about 10x fast and a speed drop ran
backwards. Remove a game-side workaround that passed `phase / WaveSpeed` as the
time: with 0.5.0 it would integrate the speed twice.

## Color space

Perform lighting in linear space and gamma-encode once at final output. Base
color textures are sRGB data; normal, metallic, roughness, AO, height and shadow
maps are linear data. Never apply gamma correction to data textures.
