# Changelog

All notable changes to Nova3D are recorded in this file.

## [Unreleased]

### Fixed

- `eng/prepare-release.ps1` recorded `visualSuite: "PASS (3 scenes)"` in
  `RELEASE_PROVENANCE.json` whatever the suite ran (0.5.0 ran 6 scenes).
  `run-visual-regression.ps1` now writes `suite-summary.json` after every scene
  passes, and the provenance takes the scene count from it.

## [0.5.0] - 2026-12-23

### Added

- `InstancedGltfModelBatch` (`Nova3D.Rendering.Models`): many static placements
  of one `GltfModel` drawn with hardware instancing through the glTF PBR
  materials, plus instanced casting into every CSM cascade. One draw per glTF
  primitive per pass instead of one per placement; placements are culled per
  XZ chunk and per instance against the camera or cascade light frustum, and
  steady-state submission allocates nothing. Static meshes only: skinned
  primitives and mirrored placements are rejected. On the scrolling-shooter-like
  instancing benchmark (2,880 placements of 48 GLBs, four cascades, 1280x720)
  draws fall from 1,176 to 387 on average and CPU draw p50 by 31-42% across two
  runs ([performance.md](Docs/performance.md#static-gltf-instancing-benchmark)).
- `PBRInstanced` technique in `PBR.fx` and `InstancedModelShadow` technique (with
  a `World` parameter for the glTF node transform) in `InstancedShadow.fx`. Zero
  added samplers; existing techniques are unchanged. Games that adopt the batch
  must refresh their `Shaders/` copies of both files.
- `SceneModelBatchSet` (`Nova3D.Production.Scenes.BuiltIns`): opt-in instancing
  for game-selected static `nova3d.model` components, grouped by shared model
  and `castShadows`. The scene format is unchanged.
- `gltf-instanced-csm` visual baseline: a scene document of instanced two-node
  GLBs with four real cascades. Its capture also asserts a cast shadow from an
  instanced caster, pixel parity with the per-placement `GltfModelRenderer` path
  and zero steady-state allocation (exit code 4 on failure).
- `--instancing-benchmark OUTPUT.json` mode in the benchmark host, and the
  headless `RenderingContractTests` regression in `eng/validate.ps1` and CI.
- Transparent/effects pass (`Nova3D.Rendering.Transparency`): `TransparentPass`
  sets additive or premultiplied-alpha blending with depth read and no depth
  write for game-drawn blended geometry, after opaque and water and before
  post-processing ([particles.md](Docs/particles.md),
  [rendering.md](Docs/rendering.md#expected-pass-order)).
- Particle system (`Nova3D.Rendering.Particles`): fixed-capacity
  `ParticleEmitter` pools with deterministic seeds, one-shot `Burst` and
  continuous `Emit` along a moving source (`ParticleStream`), gravity, drag,
  rotation, size and colour over life, camera-facing billboards and
  velocity-stretched streaks, optional texture atlas; `ParticleRenderer` draws
  one instanced call per material and sorts premultiplied batches back to front.
  Descriptions are built in code or loaded from `nova3d.particle-effect` JSON
  (`ParticleEffectJson`). A full pool rejects spawns deterministically
  (`DroppedCount`); steady-state simulation and drawing allocate nothing. At
  50,000 live particles (1280x720, GTX 1660 SUPER) simulation costs 0.57 ms,
  draw submission 1.78 ms and the GPU-inclusive draw +2.43 ms (p50). No soft
  particles: the scene depth buffer is not readable.
- `Particles.fx` shader (technique `Particles`, one sampler) in the package and
  template `Shaders/`, built by the template `Content.mgcb`.
- `ScreenOverlay`: full-screen tint or flash after post-processing and before
  UI, additive or premultiplied, with an intensity cap (`MaxIntensity`) a game
  sets from its reduced-flashing setting.
- `particles-effects` visual baseline (bursts, atlas smoke, trail, streaks and
  rain over a lit, shadowed floor with a capped tint). Its capture asserts depth
  occlusion behind a wall, particle presence, the overlay cap and zero
  steady-state allocation (exit code 4). Particle contracts (determinism, pool
  exhaustion, continuous emission, integration, sorting, JSON, 0 B over 2,000
  frames) run in `RenderingContractTests`; `--particle-benchmark OUTPUT.json`
  measures 5k/20k/50k particles.
- Scene fog (`Nova3D.Rendering.Atmosphere`): `RenderContext.Fog` (`SceneFog`,
  `FogMode`) adds linear, exponential or exponential-squared distance fog with
  optional height falloff, colour, density and a maximum opacity, applied
  consistently by `PBR.fx` (all techniques), `Terrain.fx`, `LargeTerrain.fx`,
  `Vegetation.fx`, `Water.fx` and `Particles.fx`. Off by default (shaders return
  their unfogged colour exactly); no sampler or pass; `Evaluate` is the CPU
  reference and `DisplayColor` the matching clear colour.
- Colour grading: `HdrPostProcessPipeline.Grading` (`ColorGrading`) with
  exposure stops, tint, saturation, contrast, lift/gamma/gain and an optional
  strip LUT (`CreateIdentityLut`). Identity by default and then the pipeline
  keeps `CompositeFinal`; new `CompositeGraded` and `CompositeGradedLut`
  techniques in `PostProcess.fx`; an identity grade through them is pixel-equal.
- `ImageBasedLighting.CreateGradient(zenith, horizon, ground)` and
  `CreateUniform` bake every IBL texture (environment, irradiance, GGX
  prefiltered cubes and BRDF LUT) and own them (`OwnsTextures`, `Dispose`);
  runtime `Intensity` and `Tint` scale the ambient term through
  `EnvironmentScaleDelta` without re-upload. `ImageBasedLighting` is now
  `IDisposable`; constructor-made instances still borrow their textures.
- `WaterMaterial.Appearance` (`WaterAppearance`): shallow, deep and sky
  colours, wave amplitude, frequency, speed and chop, roughness and opacity.
  The defaults render the 0.4 water bit for bit.
- `atmosphere-grading` visual baseline with fog convergence on every shader
  family, height fog, identity/LUT/saturation grading, IBL scale, water and
  allocation probes (exit code 4), plus headless atmosphere contracts in
  `RenderingContractTests`. The five existing baselines are unchanged.
- Existing games: old `Shaders/` copies keep working but ignore the new
  parameters, and a non-identity grade throws with an old `PostProcess.fx`.
  Refresh `PBR.fx`, `Terrain.fx`, `LargeTerrain.fx`, `Vegetation.fx`,
  `Water.fx`, `Particles.fx` and `PostProcess.fx`; see
  [shaders.md](Docs/shaders.md#migration-note-for-game-owned-shader-copies).
- Audio pause groups: `AudioBus.Pause`, `Resume`, `IsPaused` and
  `IsEffectivelyPaused`. Pausing a bus pauses every voice on it and its child
  buses at once and holds new plays there (started silently and paused, then
  resumed with the bus); other buses, such as a UI bus, keep playing. Bus
  pause, focus loss (`AudioSystem.SetActive`) and explicit music pause are
  independent reasons: a voice resumes only when none holds it, and voices
  gameplay paused itself are never resumed
  ([audio.md](Docs/audio.md#pause-groups)).
- `SoundVoice` handles from `SoundEffectPool.PlayVoice`/`PlayVoice3D`: a
  readonly, generation-checked struct with `SetVolume`, `SetPitch`, `SetPan`,
  `Stop`, `State` and `Instance`. A stale handle (voice finished, stopped,
  stolen or pool disposed) is a no-op that returns `false`. The pool now plays
  each voice at voice gain x bus effective volume and keeps the voice gain
  across its per-frame bus re-apply.
- `CrossfadeMusicPlayer` (`AudioSystem.CreateCrossfadeMusic`): two looped
  `SoundEffectInstance` decks for content-pipeline `SoundEffect` music with an
  equal-power crossfade (`EqualPowerGains`), same-track restart, `Pause`/
  `Resume` that freeze the fade, bus pause and focus handling, and `Prepare`
  for allocation-free track changes. Tracks are decoded in memory (about
  10 MiB per minute at 44.1 kHz stereo); `MusicChannel` is unchanged.
- `AudioSystem.WarmUp()` and `SoundEffectPool.WarmUp()`: play every idle voice
  (and one prepared instance per music deck) together silently, exercise
  pause/resume/3D once and stop them, so MonoGame DesktopGL's growth of its
  in-use OpenAL source list (56/88/152/280 B at 5/9/17/33 simultaneous voices)
  and first-call costs happen at load instead of in the first busy gameplay
  frames ([performance.md](Docs/performance.md#audio-warm-up)).
- `AudioContractTests` covers pause flags, the crossfade curve and 0 B pure
  updates without a device; with an audio device it checks pause groups with a
  UI bus, focus interaction in every order, held plays, handle generations,
  volume composition, crossfade decks and 0 B over 600 warmed frames at 50
  simultaneous voices (280 B without `WarmUp`). Without a device that part is
  skipped with a `SKIP device audio contracts` message. The contract now also
  runs in the Linux CI job.
- `HdrPostProcessPipeline.ToneMapping` (`ToneMapping.Aces`, the default and
  the 0.4 output, or `ToneMapping.None`) for scenes whose shaders already write
  display colour: `None` skips the ACES curve and the pipeline `Exposure`, so
  grading, bloom and FXAA run on the untouched scene. New `CompositeDisplay`,
  `CompositeDisplayGraded` and `CompositeDisplayGradedLut` techniques in
  `PostProcess.fx` (no added sampler). `HdrPostProcessPipeline.Fxaa` (default
  true) turns FXAA off with every shader copy, and `BloomStrength = 0` now skips
  the three bloom passes. The `atmosphere-grading` capture checks that `None`
  with an identity grade, no bloom and no FXAA equals its display-space input
  (0 pixels beyond 1/255; ACES changes 921,162 of 921,600) (Tracer Coast F27).
- `ParticleScale` and a `scale` argument on `ParticleEmitter.Burst` and `Emit`:
  per-spawn multipliers of sprite size, extent (emission offset and speed),
  lifetime and straight RGBA colour, stored per particle, so one emitter serves
  an effect at several sizes and a dimmer reduced-flashing variant. `default`
  is the identity and spawns bit-identical particles; a scale consumes no random
  numbers and allocates nothing (Tracer Coast F26).
- `WaterMaterial.WavePhase` and `ResetWavePhase()`.

### Changed

- `Water.fx` uses `ps_4_0` on DirectX (it exceeded `ps_4_0_level_9_1` already
  in 0.4 and did not compile there). DesktopGL is unchanged.
- `SoundEffectPool.Play3D` applies the listener/emitter again right after the
  voice starts, because DesktopGL reserves the native source in `Play` and
  ignores an `Apply3D` made before it. Other existing audio calls behave as in
  0.4 ([compatibility-0.4.md](Docs/compatibility-0.4.md#audio-pause-groups-voice-handles-crossfade-and-warm-up-050)).

### Fixed

- Changing `WaterAppearance.WaveSpeed` while the water animates no longer
  sweeps the waves (0.5.0-rc.1 defect, Tracer Coast F25). `Water.fx` computed
  the phase as `Time * (1 + WaveDelta.z)`, so its rate was
  `speed + time * dSpeed/dt`: a 1 -> 2 ramp over 25 s at 220 s ran about 10x
  fast, and a speed drop ran backwards (-40 per second measured). `WaterMaterial`
  now integrates the speed over the clock on the CPU and binds the phase as
  `Time`; `WaveDelta.z` is always 0 (`WaterAppearance.WaveVector.Z` is 0) and
  the shader uses `t = Time`. A constant speed 1 binds the clock bit for bit,
  so default water renders as in 0.4. 0.4 and rc.1 game copies of `Water.fx`
  animate correctly with the new material too. Covered by the `WATER PHASE
  PROBE` of the `atmosphere-grading` capture (fails on rc.1) and a headless
  contract.
- `nova3d --version` reports the package version including a prerelease suffix
  (for example `0.5.0-rc.1`). Up to 0.4.1 it printed only
  `major.minor.build` from the assembly version, so a prerelease CLI failed the
  isolated-install check in `eng/validate.ps1`.
- `TerrainLayerSet.Apply` (every `TerrainMaterial` apply) no longer allocates:
  it built two interpolated parameter names per layer per frame (488 B per
  frame with four layers), found by the `atmosphere-grading` allocation probe.

- `CascadedShadowMap.Update` and `Apply` no longer allocate per frame. 0.4.x
  allocated 1,384 B per frame (936 B in `Update`: a camera `BoundingFrustum`,
  `GetCorners()` and one `Vector3[8]` per cascade; 448 B in `Apply`: eight
  interpolated parameter names). Cascade matrices are bit-identical to 0.4.1,
  checked by `RenderingContractTests`; all existing visual baselines are
  unchanged.

## [0.4.1] - 2026-12-11

Patch release. No API change; all five packages and the generated template
references move to `0.4.1`. Existing games must also patch their own
`Shaders/` copies; see
[compatibility-0.4.md](Docs/compatibility-0.4.md#shadow-depth-fix-for-existing-games).

### Fixed

- DesktopGL cascaded shadows on `PBR.fx` and `Terrain.fx` receivers: since the
  shadow shaders were introduced (0.1.0), `ShadowDepth.fx` and
  `InstancedShadow.fx` remapped the stored depth with `depth * 0.5 + 0.5` under
  `OPENGL`, but MonoGame projections already produce z/w in [0, 1] and the GL
  clip-space fix-up applies only to `gl_Position`. Stored depth was therefore
  >= 0.5 while these receivers compared the unremapped z/w: receivers in the
  near half of the light depth range were never shadowed and the rest compared
  against a wrong depth, so DesktopGL PBR and terrain surfaces showed
  essentially no cast shadows. Writers now store z/w unchanged on every backend. `Vegetation.fx`, `LargeTerrain.fx` and
  the benchmark `LargeWorld.fx` had compensated by remapping the receiver too;
  that remap is removed and their bias constants are doubled, which is the
  same comparison in [0, 1] units (the city capture is pixel-identical).
  Generated games carry their own `Shaders/` copies; see
  [compatibility-0.4.md](Docs/compatibility-0.4.md#shadow-depth-fix-for-existing-games).
- the `pbr-material-csm` visual scene now lights the spheres from the side so
  their shadows fall on visible floor, its capture fails (exit code 3) when a
  shadow-presence probe finds no cast shadow, and its baseline was updated. The
  `city-benchmark` and `gltf-static-animated` baselines are unchanged.

## [0.4.0] - 2026-12-10

Upgrade notes and behavior changes: [compatibility-0.4.md](Docs/compatibility-0.4.md).

### Added

- `GumUiScalingMode.Fit` and `GumUiHostOptions.ReferenceResolution`: UI authored
  in reference canvas units scales uniformly to any window and keeps the whole
  design area visible; `GumUiCanvasLayout.Compute` exposes the allocation-free
  policy and `GumUiHost.Layout` the current canvas;
- runtime font generation in `Nova3D.UI.Gum` through `KernSmith.MonoGameGum`
  2026.9.2.1 (pinned with Gum), `GumUiHost.RegisterFont` for fonts shipped with
  the game, `CrispScaledText` oversampling and `GumUiHost.PropertyErrors`;
- `GumUiTheme.LabelColor`, `ButtonFont`, `CheckBox` styling, slider thumb accent
  and `ValidateLabelContrast`;
- `Samples/GumMenus` rewritten as three contrasting menu identities with OFL
  fonts and a `--smoke` resize/font/bounds/pointer check that writes PNGs;
- `Benchmarks/UiContractTests` (validate.ps1 and Linux CI) and the opt-in
  `validate.ps1 -WindowedSmoke` step;
- template `Assets/Fonts/README.md`, menu-composition and resolution fields in
  `GAME_DESIGN.md`, and resize/identity checks in `PRESENTATION_REVIEW.md`;
- `nova3d performance compare` and `eng/run-performance-comparison.ps1`: a
  machine-independent performance gate that measures the previous release and
  the candidate interleaved on the same machine, pairs the rounds, gates on the
  median per-round p95 change (+10% and +0.05 ms by default) and applies the
  budget's structural limits as absolute bounds. Pairing is required because
  the NVIDIA/Windows reference machine runs each process in one of two driver
  states regardless of code.

### Changed

- all five packages and the generated template references move to `0.4.0`;
  `Nova3D.UI.Gum` adds the `KernSmith.MonoGameGum` dependency;
- `eng/prepare-release.ps1` uses the relative performance gate; the absolute
  timing budget (`run-performance-regression.ps1`) is now reference-environment
  diagnostics. It had blocked 0.4.0 on the reference GPU itself because the
  unchanged 0.3.0 code also measured about 30% slower after an OS reinstall;
- the roadmap now targets 1.0 through an external anchor game; the history of
  phases 1–7 moved to `Docs/history/ROADMAP-0.1-0.3.md`;
- the `--ui` template creates the host with `Fit` at 1920x1080 and an
  explicitly unstyled starter overlay;
- `GumUiTheme.Apply(Label)` now applies `LabelColor`/`ForegroundColor`
  (previously label color was left at Gum's default);
- `GumUiAccessibilitySettings.ApplyHitTarget` only raises absolute dimensions
  and uses `MinWidth`/`MinHeight` for relative ones.

### Fixed

- theme font sizes, families and weights were silently replaced by Gum's
  default 18-pixel font because no font generator was registered;
- `ZoomHeight`/`ZoomWidth` scale depended on the window size at host creation;
  set `ReferenceResolution` to make it deterministic (legacy behavior is kept
  when it is null);
- hit-target enforcement inflated `RelativeToChildren` button heights by adding
  the minimum as padding.

## [0.3.0] - 2026-10-03

### Added

- versioned `nova3d.scene` version 1 authoring contract, strict CPU-only parser,
  deterministic writer, aggregated semantic validator, explicit component
  descriptor registry, JSON Schema, authoring recipe and minimal reference
  document for the v0.3 scene pipeline;
- two-phase scene preparation and instantiation, parent-first resolved
  transforms, graphics-thread affinity, disposable runtime ownership and
  reverse-order rollback for partial failures;
- explicit built-in scene components for renderable GLB/glTF models, cameras,
  directional lights, spawn points and tags, including stable property
  diagnostics and optional-module registry extension;
- contained scene asset resolution with actionable path diagnostics,
  thread-affine reference-counted caching, explicit model leases and
  cancellation-safe scene rollback;
- CPU-only `scene/1` prefab expansion with isolated IDs, nested reuse, typed
  component/transform overrides and recursive-reference diagnostics;
- node/model bounds and name-anchor diagnostics, a `DataDrivenScene` sample,
  and an optional `--scene` project-template variant;
- glTF skinning data import with four vertex influences, 48-joint local
  palettes, inverse bind matrices and LINEAR/STEP TRS animation clips;
- allocation-free skeleton pose evaluation, clip playback controls and simple
  two-clip cross-fading;
- PBR and shadow skinning techniques, conservative animated bounds, skeleton
  debug rendering and the external-GLB `AnimatedCharacter` sample;
- audio buses with mute/fades, bounded native SFX voice pools, 3D
  listener/emitter playback, music looping and focus-loss lifecycle;
- platform user-data paths and strict versioned JSON persistence with atomic
  replacement, backup recovery, semantic validation, save slots and migration;
- separate `Nova3D.Cli` .NET tool package, repository-local installer and
  isolated package installation regression;
- `nova3d doctor` diagnostics for SDK, project target, Nova3D reference,
  restore state and declared MonoGame content paths;
- distributed `nova3d validate` restore, doctor preflight and Release/MGCB
  build for a consuming project;
- CPU-only `nova3d inspect <model.glb>` container, external-resource and
  documented importer-compatibility diagnostics;
- `nova3d inspect <scene.json>` using the authoritative scene parser,
  built-in validation, prefab expansion and portable asset resolution;
- transactional `nova3d publish --runtime <RID>` self-contained Release
  publishing to the unambiguous `dist/<RID>` directory;
- versioned Nova3D CLI automation contract with compact human output, stable
  exit codes, single-document `--format json`, closed stdin and actionable
  failures;
- deterministic one-shot visual capture with fixed plan inputs, warm-up frame,
  PNG output and versioned GPU/backend metadata, integrated into CityBenchmark;
- visual regression CLI with scene/version baselines, explicit reviewed updates,
  configurable pixel tolerances, comparison metrics and PNG diff evidence;
- initial controlled-GPU visual suite covering city terrain/vegetation,
  CSM, water/PostFX, focused PBR materials and generated static/animated GLBs;
- versioned CityBenchmark performance reports and committed budgets for frame,
  CPU passes, draws, triangles and candidates, with a machine-readable CLI gate
  and a controlled script that preserves the physics regression;

### Changed

- coordinated package and generated-template references for the 0.3.0 release;
  added Windows package/template CI, Linux CPU-contract CI and an
  explicit compatibility/format-version guide;
- audio coordination and persistence remain in the core `Nova3D` package after
  a two-consumer repetition/dependency audit; BEPU and Gum remain optional;
- Windows publishing now uses an explicit `dist/win-x64` output so RID staging
  under `bin/` cannot be mistaken for the distributable folder;
- generated projects ignore `dist/`.

## [0.2.0] - 2026-09-26

### Added

- optional `Nova3D.Physics.Bepu` integration with fixed-step simulation;
- optional `Nova3D.UI.Gum` integration for menus, HUD and navigation;
- `--physics` and `--ui` project-template variants;
- focused recipes, API index, troubleshooting and agent skill;
- repository, sample and generated-project validation;
- automated package payload, metadata and dependency auditing;
- external Marble3D AI gate.

### Changed

- the template, optional modules and core package now share version `0.2.0`;
- the local template installer discovers the package produced by the build.

### Fixed

- generated projects now ignore `bin/` and `obj/`;
- issue ownership includes `Nova3D.Templates`.

## [0.1.0] - 2026-09-20

- initial reusable Nova3D toolkit extracted from the CityBuilder benchmarks;
- rendering, terrain, vegetation, streaming, water, post-processing and glTF;
- MIT licensing and initial package metadata.
