# Shaders

MonoGame effects are HLSL-compatible `.fx` files compiled by MGCB or MGFXC.
DesktopGL and DirectX use different shader profiles, so retain the existing
`OPENGL`, `SV_POSITION`, `VS_SHADERMODEL` and `PS_SHADERMODEL` macros.

## Sampler budget

Treat 16 samplers as the hard v0.2 portability limit for a pixel shader. Count
the compiled shader's declared samplers before adding one.

| Shader path | Material | Shadows | IBL | Used | Free |
|---|---:|---:|---:|---:|---:|
| `LargeTerrain.fx` | 8 | 4 | 0 | 12 | 4 |
| `PBR.fx` | 4 | 4 | 3 | 11 | 5 |

Skinning adds a 48-matrix vertex constant palette and **zero samplers**.
`PBRSkinned` and `SkinnedShadowDepth` must remain aligned on the `JointPalette`
parameter and `BLENDINDICES0`/`BLENDWEIGHT0` semantics. On DirectX the complete
PBR pixel path uses `ps_4_0`; its vertex path remains `vs_4_0_level_9_1`, which
is the profile used to establish the 48-joint portable limit.

Static glTF instancing (`InstancedGltfModelBatch`) adds **zero samplers** and
no interpolator: `PBRInstanced` (`PBR.fx`) and `InstancedModelShadow`
(`InstancedShadow.fx`) read the placement from vertex stream 1 as four rows in
`TEXCOORD1`-`TEXCOORD4`, the same layout as `InstanceTransform` and the existing
`InstancedShadow` technique. Both apply the effect's `World` (the glTF node
transform) first and the placement second. `PBRInstanced` transforms normals by
`WorldInverseTranspose` and then by the cofactor matrix of the placement's upper
3x3, which is its inverse transpose scaled by a positive determinant, so
non-uniform placement scale keeps correct normals without a per-instance CPU
inverse. Mirrored placements are rejected on the CPU for that reason.

Games copy these files into their own `Shaders/` folder (the template does it
at creation). A game that adopts `InstancedGltfModelBatch` must refresh its
`PBR.fx` and `InstancedShadow.fx` copies; the batch throws
`InvalidOperationException` naming the missing technique otherwise. The new
techniques are appended, so existing default techniques do not change.

`Particles.fx` (technique `Particles`, used by `ParticleRenderer`) declares
**one sampler** (`ParticleTexture`) and no shadow map; particles are unlit. It
reads a static corner quad from stream 0 (`POSITION0`) and one 44-byte instance
per particle from stream 1: centre `TEXCOORD1`, velocity `TEXCOORD2`, shape
`TEXCOORD3` (size, rotation in radians, streak seconds, atlas frame) and colour
`COLOR0`. It writes premultiplied display-space colour. Required parameters:
`ViewProjection`, `CameraRight`, `CameraUp`, `ParticleTexture`; optional:
`CameraPosition`, `AtlasGrid`, `TexturePremultiplied`. Two DesktopGL rules
learned while writing it apply to every vertex shader with a conditional path:
MojoShader flattens branches and selects, so the unused side must never produce
NaN or Inf (clamp before `rsqrt` and divisions); and it prints GLSL constants
with six decimals, so an epsilon below `0.000001` silently becomes zero.

Scene fog, IBL scale and water parameters add **zero samplers**. Colour grading
adds one (`GradeLut`) used only by the `CompositeGradedLut` and
`CompositeDisplayGradedLut` techniques of `PostProcess.fx`, which then declare
three (scene, bloom, LUT). The `ToneMapping.None` techniques
(`CompositeDisplay`, `CompositeDisplayGraded`, `CompositeDisplayGradedLut`) add
no sampler or parameter; the existing techniques share the grade code
(`Grade`) and render the same pixels as before.

`Water.fx` animates with `t = Time`, where `Time` is the wave phase that
`WaterMaterial` integrates from `WaterAppearance.WaveSpeed` on the CPU. The
0.5.0-rc.1 shader computed `Time * (1 + WaveDelta.z)` with the absolute clock,
which raced or ran backwards while the speed changed; the material now sends
`WaveDelta.z = 0`, so a 0.4 or rc.1 game copy also animates correctly.

The fog factor of `Particles.fx` travels in one new interpolator (`TEXCOORD1`,
`float4`).

The four terrain layers already consume eight samplers because every layer has
an albedo-height and a normal-AO-roughness texture. Do not add a fifth terrain
layer without redesigning the texture representation and validating every
target backend.

## Atmosphere parameters (fog, IBL scale, grading, water)

MonoGame ignores HLSL initialisers: an effect parameter that C# never sets
reads 0 (verified on DesktopGL for `float3 X = float3(1,1,1);`). New parameters
are therefore encoded so that 0 is the default and, where the default must be
exact, the shader adds 0 or multiplies by exactly 1:

| Shader | Parameter | Meaning at 0 |
|---|---|---|
| PBR, Terrain, LargeTerrain, Vegetation, Water, Particles | `FogColor` (float3), `FogParameters` (mode, density, start, end), `FogHeight` (base, falloff, max opacity) | mode 0 = fog off |
| Particles | `FogAdditive` | 1 for additive batches: fade to black |
| PBR, Terrain | `EnvironmentScaleDelta` (float3) | ambient x (1 + 0) |
| Water | `ShallowColorDelta`, `DeepColorDelta`, `SkyColorDelta` (float3) | 0.4 colours |
| Water | `Time` | wave phase integrated on the CPU by `WaterMaterial` (the clock at speed 1) |
| Water | `WaveDelta` (amplitude - 1, frequency - 1, 0, chop) | 0.4 waves; z is always 0 since 0.5.0-rc.2 |
| Water | `WaterSurface` (rough exponent, rough intensity, blend, opacity - 0.82) | blend 0 keeps `pow(nh, 96) * 1.8` |
| PostProcess | `GradeTint`, `GradeSaturationContrast` (s - 1, c - 1), `GradeLift`, `GradeGain`, `GradeGammaExponent` (1/g - 1), `GradeLut`, `GradeLutParameters` | used only by the graded techniques, always bound |

The fog function `SceneFogFactor(worldPosition)` is duplicated in each shader
and mirrors `SceneFog.Evaluate`; change both together. Fog is blended after
tone mapping and before the gamma encode, and gated off in PBR debug views.

DirectX profiles: `PostProcess.fx` graded techniques and the `Water.fx` pixel
shader use `ps_4_0` (the water shader already exceeded `ps_4_0_level_9_1` in
0.4). `Terrain.fx`, `LargeTerrain.fx` and `Vegetation.fx` still do not compile
for DirectX (`texlod` on level_9_1), unchanged from 0.4; DesktopGL is the
supported backend for them.

### Migration note for game-owned shader copies

A generated game owns its `Shaders/` copies, so updating the package does not
change them. Old copies keep working: every new binding is null-conditional,
so fog, IBL `Intensity`/`Tint` and `WaterMaterial.Appearance` simply have no
effect, and `HdrPostProcessPipeline` keeps `CompositeFinal` while the grade is
identity. A non-identity grade throws `InvalidOperationException` naming the
missing `CompositeGraded` technique, and `ToneMapping.None` throws naming
`CompositeDisplay`. To adopt the features:

1. Copy `PBR.fx`, `Terrain.fx`, `LargeTerrain.fx`, `Vegetation.fx`,
   `Water.fx`, `Particles.fx` and `PostProcess.fx` from the package
   `contentFiles/any/any/Shaders/` (or a fresh template) over the game's
   copies. If the game edited `PBR.fx`, `Terrain.fx`, `LargeTerrain.fx` or
   `Vegetation.fx`, merge instead: add the three fog parameters and
   `SceneFogFactor`, then
   `color = lerp(color, FogColor, SceneFogFactor(worldPosition));` after tone
   mapping and before the gamma encode; in PBR and Terrain multiply the ambient
   term by `(1.0 + EnvironmentScaleDelta)`. `Water.fx`, `Particles.fx` and
   `PostProcess.fx` changed structurally (new parameters, an interpolator, new
   techniques): take the new files and re-apply game edits on top.
2. Rebuild content. With fog off and an identity grade the defaults render the
   same pixels as 0.4 (the five existing visual baselines are unchanged).
3. Remove game-side stand-ins: haze veils (use `RenderContext.Fog`), per-frame
   IBL cube re-fills (use `Intensity`/`Tint`), water tint quads and a sped-up
   water clock (use `WaterMaterial.Appearance`), a game-integrated water phase
   (pass the plain clock; the material integrates `WaveSpeed`) and an
   exposure/gain fit that undoes ACES on a display-space scene (use
   `ToneMapping.None`).

## Parameter contracts

Shader parameter names are API. C# bindings use names such as `World`,
`ViewProjection`, `LightDirection`, `ShadowMap0` and `GrassAlbedoHeight`.
Renaming a parameter requires updating its material/system in the same change.
Optional cross-shader parameters may use null-conditional lookup; required
material parameters should fail clearly.

## Matrix and normal rules

- Use MonoGame row-vector order: local transform first, parent/world after it.
- Send `WorldInverseTranspose` for non-uniformly scaled normal transforms.
- Normals are directions: transform with W = 0 and normalize.
- Validate winding and `CullMode` before declaring normals inverted.
- Depth reconstruction and shadow coordinates must use the same conventions as
  the matrices that generated them.

## Shadow depth convention

Every shadow writer and receiver uses the same depth value on every backend:
the light-space `z / w` from the MonoGame light view-projection. Its range is
[0, 1] on DirectX and DesktopGL alike.

- Writers (`ShadowDepth.fx`, both `InstancedShadow.fx` techniques) store
  `clip.z / clip.w` in the `SurfaceFormat.Single` cascade and clear to 1.0.
- Receivers (`PBR.fx`, `Terrain.fx`, `Vegetation.fx`, `LargeTerrain.fx`)
  compute `projected.z = lightPosition.z / lightPosition.w`. They treat values
  outside (0, 1) as uncovered and test `projected.z - bias <= storedDepth`.
- Do not add `z * 0.5 + 0.5` under `#if OPENGL`. MonoGame's GL clip-space
  fix-up rewrites only `gl_Position`, never a custom varying. Remapping one
  side breaks the comparison. Remapping both sides wastes half the precision
  and silently halves every bias. Shadow biases are in [0, 1] light-depth units.

The `pbr-material-csm` capture enforces this end to end: its shadow-presence
probe fails when cast shadows disappear (see [validation.md](validation.md)).
The `gltf-instanced-csm` capture runs the same probe on an instanced caster;
re-introducing the old `* 0.5 + 0.5` remap in `InstancedModelShadow` alone
fails both its shadow probe (luma ratio 1.000) and its parity check (6.7% of
pixels changed).

## Hot reload

`ShaderHotReload.LoadEffect` consumes compiled `.mgfxo`, not `.fx` source.
Reload is transactional: a failed replacement keeps the current effect alive.
Materials must use an effect provider to observe a new handle version.

## Editing checklist

1. Count samplers and interpolators.
2. Confirm DesktopGL profile compatibility.
3. Update C# parameter bindings.
4. Build the Content Pipeline.
5. Run the relevant debug view.
6. Re-run the city benchmark and compare timings.
