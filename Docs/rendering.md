# Rendering

## Frame context

Create one `RenderContext` per renderer and call `BeginFrame(camera)` once per
frame. It resets current statistics, preserves the previous frame and starts
the CPU profiler.

```csharp
renderContext.BeginFrame(camera);
material.Apply(renderContext);
```

`Camera3D.ViewProjection` is `View * Projection`, matching MonoGame row-vector
matrix conventions.

## Expected pass order

```text
1. Update camera, culling, LOD and streaming
2. Update CSM matrices
3. Render four shadow cascades
4. Begin HDR scene (clear with RenderContext.Fog.DisplayColor when fog is on)
5. Draw sky and opaque world
6. Draw terrain, vegetation and models
7. Draw water
8. Transparent/effects pass: particles and game blended geometry
   (TransparentPass, ParticleRenderer; depth read, no depth write)
9. Draw debug geometry
10. Resolve HDR, bloom, FXAA, tone mapping (ACES or None) and colour grading
    (HdrPostProcessPipeline.ToneMapping, .Grading)
11. Full-screen overlay: tint or flash (ScreenOverlay)
12. UI
```

Restore `BlendState`, `DepthStencilState` and `RasterizerState` explicitly when
changing passes. Do not assume a previous renderer left the device in a useful
state.

## Transparent/effects pass and overlay

Blended geometry goes after every opaque pass and water so it can test against
their depth. `TransparentPass.Begin(context, mode)` sets additive or
premultiplied-alpha blending, `DepthRead` and no culling, and `End` restores the
previous states; the game sorts its own alpha geometry. `ParticleRenderer`
applies the same states itself, one instanced draw per material batch, and
sorts premultiplied batches back to front. `ScreenOverlay.Draw` covers the
whole back buffer after post-processing and before UI, with an intensity cap
(`MaxIntensity`) for reduced flashing. There are no soft particles: the scene
depth buffer is not readable. See [particles.md](particles.md).

## Fog and colour grading

`RenderContext.Fog` (`SceneFog`, `Nova3D.Rendering.Atmosphere`) is distance
and height fog shared by every forward shader: `PBR.fx` (all three
techniques), `Terrain.fx`, `LargeTerrain.fx`, `Vegetation.fx`, `Water.fx` and
`Particles.fx`. `PbrMaterial`, `TerrainMaterial`, `ForwardLitMaterial`,
`WaterMaterial` and `ParticleRenderer` bind it on every apply, so all families
agree; a game shader can call `SceneFog.Apply(effect)` too. It is off by
default (`FogMode.None`) and then every shader returns its unfogged colour bit
for bit.

```csharp
var fog = renderContext.Fog;
fog.SetExponential(new Vector3(0.20f, 0.23f, 0.26f), density: 0.0065f);
fog.SetHeight(baseHeight: 0f, falloff: 0.025f);   // thinner with altitude
post.BeginScene(fog.DisplayColor);                 // background = fully fogged geometry

post.Grading.ExposureStops = -0.2f;
post.Grading.Saturation = 0.72f;
post.Grading.Contrast = 1.12f;
post.Grading.Tint = new Vector3(0.94f, 0.98f, 1.05f);
```

- Modes: `Linear` (`Start`/`End`), `Exponential` and `ExponentialSquared`
  (`Density`). `SetHeight` makes density fall off as
  `exp(-falloff * (y - base))`; shaders integrate it along the camera ray in
  closed form. `MaxOpacity` caps the factor. `Evaluate(camera, point)` is the
  CPU reference of the shader expression.
- `Color` is linear RGB in the forward shaders' tone-mapped [0, 1] space,
  applied after tone mapping and before their gamma encode: a fully fogged
  pixel writes exactly `Color`. Clear the scene with `DisplayColor` (gamma 2.2)
  so fogged geometry meets the background. The skybox is not fogged.
- Additive particles fade to black and premultiplied ones to the fog colour.
  Water opacity rises to 1 with fog. The legacy grey distance fades in
  `LargeTerrain.fx` (1500-2900) and `Vegetation.fx` (900-1550) are unchanged and
  apply before scene fog.
- Cost: one `length`, two `exp` and a few ALU per pixel (per vertex for
  particles); no sampler, no extra pass.

`HdrPostProcessPipeline.Grading` (`ColorGrading`) runs in the final composite
after tone mapping (ACES by default, see [Tone mapping](#tone-mapping)): `Tint`, `Saturation`, lift/gain, `Gamma`, the gamma-2.2
encode, `Contrast` around 0.5, then an optional strip `Lut`
(`CreateIdentityLut` exports a neutral one). `ExposureStops` scales the HDR
input. While the grade is identity (exposure may differ) the pipeline keeps the
ungraded `CompositeFinal` technique; otherwise it uses `CompositeGraded` or
`CompositeGradedLut` (`LastCompositeTechnique` reports which), and throws
`InvalidOperationException` when an older game copy of `PostProcess.fx` lacks
them. An identity grade through the graded technique is pixel-equal to
`CompositeFinal` (checked by the `atmosphere-grading` capture). Every fog and
grading property is validated and allocation-free to change, so they can follow
storm or lightning state every frame.

### Tone mapping

`HdrPostProcessPipeline.ToneMapping` selects the composite's tone curve:

| Option | Composite | Use it when |
|---|---|---|
| `ToneMapping.Aces` (default) | decode, `Exposure` x grade exposure, ACES, grade, encode: the 0.4 output, bit for bit | the scene target holds HDR or scene-referred colour, or the game is tuned to the 0.4 look |
| `ToneMapping.None` | decode, add bloom, grade exposure only, clamp, grade, encode (`CompositeDisplay*` techniques) | the forward shaders already write final display colour and the game wants grading, bloom or FXAA without a second tone mapping |

Nova3D's own forward shaders tone-map (Reinhard in `PBR.fx`) and gamma-encode,
so under `Aces` they are compressed twice: white ends near 0.86 at the default
`Exposure` 0.95 and dark tones are crushed. `None` ignores the pipeline
`Exposure`; use `Grading.ExposureStops` for a linear exposure change. With an
identity grade, `BloomStrength = 0` and `Fxaa = false` it returns the scene
unchanged within 1/255 (the `atmosphere-grading` tone-mapping probe measures 0
pixels beyond 1/255; `Aces` changes 921,162 of 921,600). An identity grade
through `CompositeDisplayGraded` is pixel-equal to `CompositeDisplay`.

```csharp
post.ToneMapping = ToneMapping.None;  // the scene is already display colour
post.BloomStrength = 0f;              // optional: 0 also skips the three bloom passes
post.Grading.Saturation = 0.84f;      // storm grade on the untouched scene
```

`Fxaa` (default true) turns FXAA off for every `PostProcess.fx` copy (it binds
a zero texel size, so the filter reads the centre texel). `BloomStrength = 0`
skips extract and blur; the output is the same. `None` needs the 0.5
`PostProcess.fx`: with an older game copy `EndScene` throws
`InvalidOperationException` naming the missing `CompositeDisplay` technique.

## Meshes

`Mesh` contains a vertex buffer, index buffer and primitive count. It supports
16-bit and 32-bit indices. Prefer 16-bit indices when a mesh has at most 65,535
vertices. A draw must apply every pass of the active effect technique.

For animated glTF, create one `GltfSkeletonPose` per rendered instance and pass
it to `GltfModelRenderer`. Update the player and call `UpdateBounds` before
culling; `Draw` refreshes bounds again before submission. The renderer selects
static or skinned PBR/shadow techniques per primitive.

## Instancing and LOD

`LodInstancedMeshBatch` performs spatial candidate selection, distance culling,
frustum sphere culling and LOD selection on CPU, then uploads visible instance
transforms to dynamic buffers. LOD distances must be ascending and below the
cull distance. Supply realistic `BoundsRadius` and `BoundsOffset`; incorrect
bounds cause visible popping, not a shadow or camera problem.

### Static glTF instancing

`InstancedGltfModelBatch` draws many static placements of one `GltfModel`
through the glTF PBR materials and casts them into every CSM cascade. A
`GltfModelRenderer` per placement costs one draw per primitive per placement in
the lit pass and in each of the four cascades; the batch costs one draw per
primitive per pass, whatever the number of visible placements.

```csharp
// Load: one batch per repeated GLB, from game-owned world transforms.
var palms = new InstancedGltfModelBatch(GraphicsDevice, palmModel, palmTransforms,
    pbrEffect, sun, environment);

// Draw: shadows with InstancedShadow.fx, lit pass with PBR.fx.
shadows.Update(camera, sun);
for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
{
    shadows.BeginCascade(cascade);
    palms.DrawShadows(renderContext, instancedShadowEffect, shadows.GetLightViewProjection(cascade));
}
shadows.End();
shadows.Apply(pbrEffect);
palms.Draw(renderContext);
```

- Culling: placements are grouped in square XZ chunks (`chunkSize`, default 64
  world units). Each pass tests the batch bounds, then each chunk, then each
  placement sphere in partially visible chunks, against the camera frustum
  (`Draw`) or the cascade's light frustum (`DrawShadows`). Visible transforms
  are uploaded to one dynamic buffer with `SetDataOptions.Discard` per pass.
  Steady-state `Draw` and `DrawShadows` allocate nothing.
- Techniques: `PBRInstanced` in `PBR.fx` and `InstancedModelShadow` in
  `InstancedShadow.fx`. The effect `World` parameter holds each glTF node
  transform; the instance stream (`InstanceTransform`, `TEXCOORD1`-`TEXCOORD4`)
  holds the placement. The batch selects and restores the shadow technique and
  throws `InvalidOperationException` when an effect lacks a technique (an
  outdated game copy of the shader).
- Statistics: each submitted draw is recorded once with its instance count;
  shadow draws use `shadow: true`.
- Ownership: the batch owns its instance buffer, rasterizer state and material
  objects. It borrows the model, effects, light and IBL; dispose it before the
  model.

Limits (0.5): static meshes only. Skinned primitives are rejected
(`ArgumentException`); node animation is not evaluated, the glTF rest pose is
drawn. Placements are copied at construction: rebuild the batch to move, add or
remove one. Placements must be finite, affine and not mirrored (positive
determinant); a mirrored placement would invert winding and normals, so it is
rejected instead of drawn inside out. There is no per-placement LOD, tint or
visibility flag. Alpha `BLEND` stays opaque, as in `GltfModelRenderer`. The
batch needs the HiDef profile (hardware instancing). Draw count scales with
models x primitives x passes: 50 different GLBs still cost about 50 x primitives
draws per pass.

For scene documents, `SceneModelBatchSet` builds the batches from
`nova3d.model` components; see [scenes.md](scenes.md#instancing-static-models).

## Shadows

`CascadedShadowMap.CascadeCount` is fixed at four in v0.2. Call `Update`, render
each cascade between `BeginCascade(i)` and `End`, then call `Apply(effect)` for
receivers. Do not infer shadow coverage from screen distance: diagnose cascade
selection, light-space XY/Z coverage and receiver normals separately.
Casters and receivers share one depth convention, plain light-space z/w in
[0, 1] on every backend; see [shaders.md](shaders.md#shadow-depth-convention).

`Update` and `Apply` allocate no managed memory per frame (since 0.5; 0.4.x
allocated about 1.4 KB per frame: a camera `BoundingFrustum`, corner arrays and
interpolated parameter names). The cascade matrices are bit-identical to 0.4.1.
`Camera3D.Frustum` still returns a new `BoundingFrustum` on every access; per-frame
code should keep one `BoundingFrustum` and assign its `Matrix` instead.

## Statistics

Every renderer must register draw calls and triangle counts in
`RenderContext.Statistics`. Shadow draws use `shadow: true`. Performance work
without statistics and profiler evidence is incomplete.
