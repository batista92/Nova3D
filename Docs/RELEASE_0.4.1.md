# Nova3D 0.4.1 release checklist

Status: candidate, not published. NuGet publication remains deferred by
project decision.

0.4.1 is a patch release with one fix: cascaded shadows on DesktopGL. There is
no API change. See the [repository changelog](https://github.com/batista92/Nova3D/blob/main/CHANGELOG.md)
and [compatibility-0.4.md](compatibility-0.4.md#shadow-depth-fix-for-existing-games).

After committing the candidate, run `eng/prepare-release.ps1` on a machine with
a GPU while no other GPU workload runs. Set the NVIDIA "Threaded optimization"
setting to Off; see [performance.md](performance.md#release-performance-gate).
The script refuses a dirty tree or an existing `v0.4.1` tag. It runs repository
and visual validation and the relative performance gate against `v0.4.0`,
verifies all five package hashes and writes
`artifacts/packages/RELEASE_PROVENANCE.json` with the source commit. It neither
publishes nor tags.

## Candidate contents

- `Nova3D` and `Nova3D.Templates`: `ShadowDepth.fx` and `InstancedShadow.fx`
  store the plain z/w depth on every backend.
  - Until now they remapped it with `* 0.5 + 0.5` under `OPENGL`, so the
    `PBR.fx` and `Terrain.fx` receivers saw almost no cast shadows on
    DesktopGL. This affected every release since 0.1.0.
  - `Vegetation.fx`, `LargeTerrain.fx` and the benchmark `LargeWorld.fx` drop
    their compensating receiver remap and double their bias constants. Their
    results are unchanged.
- Visual regression:
  - the `pbr-material-csm` scene has a shadow-presence probe that fails with
    exit code 3 when no cast shadow is found;
  - its baseline was updated;
  - the `city-benchmark` and `gltf-static-animated` baselines are unchanged.
- `Nova3D.Physics.Bepu`, `Nova3D.UI.Gum`, `Nova3D.Cli`: version coordination
  only.

Found by the anchor game Tracer Coast (its `NOVA3D_NEEDS.md` F11). It was
reproduced before the fix: with the old shader the probe fails, with a lit/shadow
luma ratio of 0.987 and a difference of 1.4. With the fix it passes, at a ratio
of 0.765 and a difference of 24.9.

## Automated evidence

- [x] Fix commit `39cc2e3`: `eng/validate.ps1` passed (52 steps) and
  `eng/run-visual-regression.ps1` passed (3 scenes).
- [ ] Windows and Linux CI ("Validate Nova3D") pass on the release revision.
- [ ] `eng/prepare-release.ps1` passes on the release revision: repository
  validation, the visual suite and the relative performance gate against
  `v0.4.0`. Record the GPU, the resolution and the driver settings.
- [ ] A generated `--ui` game is published and smoke-tested on a clean target
  machine. This is carried over from 0.4.0 and is still open.

## Package identity and provenance

- [ ] Build all five `.nupkg` files from one committed revision, and attach
  `SHA256SUMS.txt` and `RELEASE_PROVENANCE.json`.
- [ ] Confirm that every package and the generated template reference `0.4.1`.
- [ ] Attach all five packages to the GitHub Release.

## Tag and GitHub Release

- [ ] Record the exact package-building commit SHA.
- [ ] Create `v0.4.1` on that commit only after candidate validation.
- [ ] Create the GitHub Release from that tag with the shadow-fix migration
  steps for existing games, the five `.nupkg` archives and the SHA-256
  manifest.
- [ ] Download the release assets and verify their hashes.

Never publish or move a tag to make incomplete evidence appear complete.
