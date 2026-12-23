# Nova3D 0.5.0 release checklist

Status: published on 2026-12-23 as a GitHub Release on commit `542aebe`;
see [Tag and GitHub Release](#tag-and-github-release). One gate is still open:
the clean-machine `--ui` game smoke. The local
integration packages `0.5.0-rc.1` came from commit `74397c1`. The anchor game,
Tracer Coast, adopted them in milestone M5i and logged three rc defects
(F25-F27). Milestone M5j fixed them in the `0.5.0-rc.2` packages. On
2026-12-23 the owner closed the game at M5i, so it never adopted rc.2 (see
[Anchor-game adoption](#anchor-game-adoption)). NuGet publication remains
deferred by project decision.

The release is ready only after the 0.5.0 commit passes
`eng/prepare-release.ps1` on an idle machine.

## Candidate contents

All the gaps come from Tracer Coast's `NOVA3D_NEEDS.md`.

| Gap | Change | Commit |
|---|---|---|
| F12 | `CascadedShadowMap.Update`/`Apply` allocate 0 B per frame | `4361e0b` |
| F14 | `InstancedGltfModelBatch`, `SceneModelBatchSet`, `PBRInstanced`/`InstancedModelShadow` | `9f635cf` |
| F1, F2, F20 | `TransparentPass`, particles, `nova3d.particle-effect` JSON, `ScreenOverlay` | `7b32e20` |
| F8, F17–F19 | scene fog, colour grading, IBL factory and scale, `WaterAppearance` | `4a5c586`, `f20dd30` |
| F21–F24 | audio pause groups, `SoundVoice`, `CrossfadeMusicPlayer`, `WarmUp` | `a090c23` |
| (CLI) | `nova3d --version` keeps a prerelease suffix | `74397c1` |
| F25, F26, F27 (M5j) | water wave phase integrated on the CPU (rc.1 defect), `ParticleScale` per-burst scale/tint, `HdrPostProcessPipeline.ToneMapping` (`None`) and `Fxaa`; packages `0.5.0-rc.2` | `4cdb93c`, `b5ee41a` |

The upgrade notes are in [compatibility-0.5.md](compatibility-0.5.md).

## Automated evidence

- [x] Each milestone passed `eng/validate.ps1` (53 to 55 steps) and the
  visual suite, and none of them changed an existing baseline.
- [x] `prepare-release` on `542aebe` (2026-12-23): validation passed 55
  steps. The visual suite passed 6 scenes, with both shadow probes passing
  (ratios 0.765 and 0.791) and no baseline changed.
- [x] Relative performance gate against `v0.4.1`: passed at 7 interleaved
  rounds. GTX 1660 SUPER, DesktopGL 1280x720. Paired p95 against the
  +10% tolerance:

  | Metric | Change |
  |---|---|
  | frame | +6.4% (+0.287 ms) |
  | update | -3.3% |
  | draw | +4.6% |
  | shadow | -0.5% |
  | world | +9.2% (+0.096 ms) |
  | post | -5.1% |

  **The machine was not idle**: the owner chose to run with a game launcher
  and a browser open, at 24–54% CPU before the run. Part of the frame and
  world increase may be load. The earlier M5c shadow failure did not repeat.
  The milestone runs (M5a, M5b, M5c) were taken under load and do not count.
- [x] Windows and Linux CI passed on the release revision `542aebe`.
- Known provenance defect: `RELEASE_PROVENANCE.json` says
  `visualSuite: "PASS (3 scenes)"`, because `eng/prepare-release.ps1`
  hardcoded that label since 0.4. The suite ran 6 scenes; the attached
  `prepare-release-0.5.0.log` shows all 6. The file was published unedited,
  and the script was fixed after the release.
- [ ] A generated `--ui` game is published and smoke-tested on a clean target
  machine. This has been open since 0.4.0.

## Anchor-game adoption

- [x] Tracer Coast builds on `0.5.0-rc.1`, replaces its stand-ins, and its
  captures and allocation checks pass (M5i). It found F25 (blocker), F26 and
  F27.
- [x] F25-F27 fixed in Nova3D with regressions (M5j, `0.5.0-rc.2`): the
  `atmosphere-grading` capture adds the water phase and tone-mapping probes
  (both fail on rc.1), and `RenderingContractTests` the wave-phase and particle
  scale contracts. Existing baselines are unchanged.
- [ ] Not done; waived by the owner. Tracer Coast was to adopt `0.5.0-rc.2`,
  drop its F25 and F27 workarounds and re-run its captures. The owner closed
  the game on 2026-12-23 at M5i (rc.1). The F25-F27 fixes are covered only by
  the Nova3D regressions above, not by a game. Open toolkit gaps the game left:
  water has no vertex displacement and no scene-depth access, and primitive
  instancing (F28) is missing.

## Package identity and provenance

- [x] Bump all five packages, the template references and
  `eng/prepare-release.ps1` to `0.5.0`, then commit.
- [x] Run `eng/prepare-release.ps1` on that commit (`542aebe`, the
  `release: prepare 0.5.0` commit) and keep `SHA256SUMS.txt`,
  `RELEASE_PROVENANCE.json` and the log. A local backup is in
  `artifacts/releases/0.5.0`, with hashes verified 5/5.

## Tag and GitHub Release

- [x] Create `v0.5.0` on the package-building commit only. The tag resolves
  to `542aebe9ac1b04f74178f2a3b485694418d1452b`.
- [x] Create the GitHub Release with the five `.nupkg` files, the manifest,
  the provenance and the `prepare-release` log, plus the shader-refresh
  migration notes. Published 2026-12-23T16:42:28Z:
  https://github.com/batista92/Nova3D/releases/tag/v0.5.0
- [x] Download the release assets and verify their hashes: 5/5 packages match,
  and the manifest and provenance are identical to the local backup.

Never publish or move a tag to make incomplete evidence appear complete.
