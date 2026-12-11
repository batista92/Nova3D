# Nova3D 0.4.1 release checklist

Status: [GitHub Release v0.4.1](https://github.com/batista92/Nova3D/releases/tag/v0.4.1)
was published on 2026-12-11. The packages were built and validated from commit
`8f430c90c68370e44cbb51447c03b2ce020aedf1`, and the tag points to that commit.
NuGet publication remains deferred by project decision.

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
- [x] Windows and Linux CI ("Validate Nova3D") passed on `dbac420`. That
  commit contains `8f430c9` plus a documentation-only evidence update, and the
  two were pushed together, so CI did not run on `8f430c9` by itself.
- [x] `eng/prepare-release.ps1` passed on `8f430c9` on 2026-12-11:
  - repository validation passed all 52 steps;
  - the visual suite passed all 3 scenes, and the pbr-material-csm shadow
    probe passed (ratio 0.765, difference 24.9);
  - the relative performance gate passed: `PERFORMANCE COMPARE PASS` against
    `v0.4.0` (`36c4e3d`) over 7 interleaved rounds, with all 6 timing
    metrics and all 5 structural metrics within tolerance;
  - every paired p95 was 3–7% lower than `v0.4.0` (frame interval 6.34 →
    5.83 ms), with no regression.

  Hardware and settings: Windows 11 (10.0.26300), DesktopGL, NVIDIA GeForce
  GTX 1660 SUPER, 1280x720. NVIDIA "Threaded optimization" was Off and no
  other GPU workload was running. The full log is kept with the local
  packages (`prepare-release-0.4.1.log`).
- [ ] A generated `--ui` game is published and smoke-tested on a clean target
  machine. This is carried over from 0.4.0 and is still open.

## Package identity and provenance

- [x] All five `.nupkg` files were built from one committed revision
  (`8f430c9`). `RELEASE_PROVENANCE.json` was prepared at
  2026-12-11T18:28:30Z. `SHA256SUMS.txt`:

  ```text
  4d907b9d7da697ab48b7a785cd3921bec13edc5331109c9794f06521d36717c5  Nova3D.0.4.1.nupkg
  724dad6567de7fd6015ce0100f7640097ec4777ccdfee1c49e5f31b8187fce2f  Nova3D.Physics.Bepu.0.4.1.nupkg
  94c76b3df50f1daeae388ccf57edc0fe375c04b7b877860a83d94c43683ed277  Nova3D.UI.Gum.0.4.1.nupkg
  7c081f191db44fed88ab3f5f77902a063e01ce4aee6c6006e3b074e6d9e70499  Nova3D.Cli.0.4.1.nupkg
  96d15195fc65dca79d3a0bfeb2d40c52c7f271614b612ddf25fe16e465532540  Nova3D.Templates.0.4.1.nupkg
  ```

- [x] Every package and the generated template reference `0.4.1`.
  `eng/validate.ps1` checks this (`Test-ReleaseVersions`, package audit).
- [x] All five packages, `SHA256SUMS.txt` and `RELEASE_PROVENANCE.json` are
  attached to the GitHub Release. They are local-feed packages, not
  published on nuget.org.

## Tag and GitHub Release

- [x] Record the exact package-building commit SHA:
  `8f430c90c68370e44cbb51447c03b2ce020aedf1`. This evidence update is a later
  documentation-only commit, and the tag must not point to it.
- [x] `v0.4.1` was created on `8f430c9` after candidate validation. The GitHub
  API resolves the tag to commit `8f430c90c68370e44cbb51447c03b2ce020aedf1`.
  It is a lightweight tag created through `gh release create --target`, not
  an annotated one.
- [x] The GitHub Release was created from that tag, with the shadow-fix
  migration steps for existing games, the five `.nupkg` archives, the
  SHA-256 manifest and the provenance file.
- [x] The release assets were downloaded again and checked: all five
  `.nupkg` match `SHA256SUMS.txt`, and the manifest and provenance are
  byte-identical to the local copies.

Never publish or move a tag to make incomplete evidence appear complete.
