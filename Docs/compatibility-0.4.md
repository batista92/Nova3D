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
