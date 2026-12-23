# Nova3D 0.4 compatibility and migration

This page describes the 0.4 source/GitHub release. Publication on nuget.org is
still deferred; keep all five Nova3D local-feed packages at the same version.
For upgrades from 0.2, apply [compatibility-0.3.md](compatibility-0.3.md) first.

## Upgrade from 0.3.0

1. Update `Nova3D` to `0.4.0`; update `Nova3D.Physics.Bepu`, `Nova3D.UI.Gum`
   and the `Nova3D.Cli` tool to `0.4.0` when used. Do not mix Nova3D package
   versions. Core, physics and CLI have no API change in this release.
2. `Nova3D.UI.Gum` now depends on `KernSmith.MonoGameGum` `2026.9.2.1`, which
   brings FreeType native libraries for Windows, Linux and macOS. Keep it at
   the same version as `Gum.MonoGame`; do not add a different KernSmith version
   to the game.
3. Runtime fonts are on by default (`GumUiHostOptions.EnableRuntimeFonts`).
   In 0.3 every theme font size, family and weight silently fell back to Gum's
   18-pixel Arial, so text now renders at the requested size. Review every
   screen: labels and buttons sized around the fallback font may now clip.
   Register shipped fonts with `GumUiHost.RegisterFont` and require
   `GumUiHost.PropertyErrors` to stay empty. `EnableRuntimeFonts = false`
   restores the 0.3 behavior temporarily; it is not a supported end state.
4. `GumUiTheme.Apply(Label)` now applies `LabelColor ?? ForegroundColor`. Labels
   that relied on Gum's default white text change color; set `LabelColor` or
   the label's `Color` after applying the theme to keep a specific color.
5. `GumUiAccessibilitySettings.ApplyHitTarget` no longer adds the minimum hit
   target to `RelativeToChildren` sizes (which acted as padding and inflated
   buttons). It raises absolute sizes and sets `MinWidth`/`MinHeight` instead.
   Buttons that looked tall in 0.3 become compact; give them absolute sizes in
   canvas units if the design needs a specific height.
6. Scaling is opt-in. The default stays `Expand` with no reference resolution,
   and `ZoomHeight`/`ZoomWidth` without `ReferenceResolution` keep the legacy
   startup-size behavior. For stable menus across resolutions use
   `ScalingMode = GumUiScalingMode.Fit` with an explicit `ReferenceResolution`
   and author sizes in that canvas; see [ui.md](ui.md).
7. The runtime font generator, registered fonts and
   `TextRuntime.UseFontOversampling` are process-wide Gum state. `GumUiHost`
   installs and restores them; keep one host per process.
8. For generated projects, reinstall the `0.4.0` template and create a fresh
   `--ui` project to compare the starter. It now uses `Fit` at 1920x1080 and an
   intentionally unstyled overlay; do not overwrite an existing game's authored
   files with it.

This is a source-migration statement, not a binary compatibility guarantee:
rebuild consumers and run their own Release, resize and visual checks.

## Shadow depth fix for existing games

Fixed in 0.4.1. Update all five packages to `0.4.1` together; 0.4.1 has no
API change. Every template up to and including 0.4.0 shipped
`ShadowDepth.fx` and `InstancedShadow.fx` with a DesktopGL-only depth remap.
`PBR.fx` and `Terrain.fx` receivers then saw no cast shadows on DesktopGL. A
generated game owns its `Shaders/` copies, so updating the package does not
fix it. Apply the same change by hand:

1. In `Shaders/ShadowDepth.fx` and `Shaders/InstancedShadow.fx`, delete the
   remap and its `#if OPENGL`/`#endif` lines, keeping the plain z/w store:

   ```hlsl
   output.Depth = clipPosition.z / clipPosition.w;   // ShadowDepth.fx
   output.Depth=clip.z/clip.w;                       // InstancedShadow.fx
   ```

   The deleted lines are `output.Depth = output.Depth * 0.5 + 0.5;` and
   `output.Depth=output.Depth*0.5+0.5;`.
2. If the game uses `Shaders/Vegetation.fx` or `Shaders/LargeTerrain.fx`, also
   delete their receiver-side `p.z=p.z*0.5+0.5;` / `test.z=test.z*0.5+0.5;`
   blocks and double their bias constants (`Vegetation.fx`:
   `max(0.0006,0.0028*(1.0-nDotL))`; `LargeTerrain.fx`:
   `max(.0005,.0024*(1-nl))`). That keeps their existing results. Do not
   change only step 1 for them: they would then compare a remapped receiver
   against an unremapped caster.
3. Any game-authored shader that samples `ShadowMap0..3` must compare the plain
   [0, 1] z/w of its light-space position; see [shaders.md](shaders.md).
4. Rebuild content, check that PBR/terrain surfaces now receive shadows, then
   check for acne or peter-panning before you tune any game-specific bias.

## Fog, grading, IBL scale and water parameters (0.5.0)

Released in 0.5.0; see [compatibility-0.5.md](compatibility-0.5.md). The new C# API is additive and old game
`Shaders/` copies keep rendering as before, but fog, IBL `Intensity`/`Tint` and
`WaterMaterial.Appearance` have no effect until the game refreshes `PBR.fx`,
`Terrain.fx`, `LargeTerrain.fx`, `Vegetation.fx`, `Water.fx`, `Particles.fx`
and `PostProcess.fx`; a non-identity `HdrPostProcessPipeline.Grading` throws
with an old `PostProcess.fx`. Follow the
[migration note in shaders.md](shaders.md#migration-note-for-game-owned-shader-copies).

## Audio pause groups, voice handles, crossfade and warm-up (0.5.0)

Released in 0.5.0. The API is additive and existing calls keep
their 0.4 behaviour:

- `SoundEffectPool.Play`/`Play3D` still return the `SoundEffectInstance` (or
  `null`) and play at options-volume x bus volume; `SetActive(false)` still
  pauses everything and rejects new plays, including UI sounds.
- `MusicChannel` is unchanged and does not follow bus pause.
- Nothing pauses until the game calls `AudioBus.Pause`. From then on a play on
  a paused bus returns a voice that is held (`SoundState.Paused`), not
  `null`; check `IsEffectivelyPaused` before playing if the game prefers to
  drop it.
- `Play3D` now also applies 3D right after the voice starts (DesktopGL ignored
  the earlier call), so a 3D voice no longer starts at its pan position for
  one frame.

A game that tracked pooled instances to pause gameplay audio, gave a looping
voice its own bus to change its volume, faded `MusicChannel` out and in, or
played every voice at load to avoid allocations can replace those with
`AudioBus.Pause`, `SoundVoice.SetVolume`, `CrossfadeMusicPlayer` and
`AudioSystem.WarmUp` ([audio.md](audio.md)).

## Persisted and automation formats

The package version and a document's schema version are independent. The
following versions remain `1` in Nova3D 0.4:

| Format | Version field | Contract and compatibility rule |
|---|---|---|
| `nova3d.scene` | `version: 1` | [scene schema](Schemas/nova3d.scene.1.schema.json); unknown scene versions are rejected. Prefabs also use scene/1. |
| `nova3d.visual-capture` | `version: 1` | [capture schema](Schemas/nova3d.visual-capture.1.schema.json); capture metadata accompanies a PNG. |
| `nova3d.visual-baseline` | `version: 1` | [baseline schema](Schemas/nova3d.visual-baseline.1.schema.json); compare requires a matching capture version and scene. |
| `nova3d.performance-report` | `version: 1` | [report schema](Schemas/nova3d.performance-report.1.schema.json). |
| `nova3d.performance-budget` | `version: 1` | [budget schema](Schemas/nova3d.performance-budget.1.schema.json). |
| CLI JSON result | `schemaVersion: 1` | [CLI schema](Schemas/nova3d-cli-result-v1.schema.json); use stable exit codes and `recommendedActions`. |
| `nova3d.data` | game-selected `version` | Persistence envelope; the game selects its own `type` and version and provides explicit migrations. |
| input binding profile | `version: 1` | [input contract](input.md); game owns save location and profile lifecycle. |

Do not change a document version merely because the NuGet version changes.
When changing one of these contracts, add a new schema/version, parser or
migration behavior, regression fixtures and documentation in the same change.
Do not reinterpret an existing version silently. For saved game data, register
an explicit migration; newer unknown versions must fail rather than partially
loading.

## Release verification

`eng/validate.ps1` checks coordinated versions, compiles the solution consumer
and shaders, runs CPU contracts (including UI canvas scaling), builds samples,
audits all five package archives, installs the CLI in isolation and builds six
generated variants. `-WindowedSmoke` adds the GumMenus resize/font/hit-test
capture run. Visual and performance regression scripts require the controlled
graphics machine and are separate release evidence. See
[validation.md](validation.md) and [releasing.md](releasing.md).
