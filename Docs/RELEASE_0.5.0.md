# Nova3D 0.5.0 release checklist

Status: version bumped to `0.5.0`; release evidence pending. The local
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
- [ ] Relative performance gate against `v0.4.1`. The milestone runs do not
  count as release evidence, because another game was using 26–57% of the
  CPU during them:
  - M5a passed only at 11 rounds, after failing twice at 7;
  - M5b passed at 7;
  - M5c failed at 7 on shadow CPU p95 (+11.7%, +0.074 ms).

  `prepare-release` must pass at 7 rounds on an idle machine. Close games,
  launchers and browsers, and set NVIDIA Threaded optimization to Off. If
  shadow CPU fails again, investigate before release.
- [ ] Windows and Linux CI pass on the release revision.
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
- [ ] Run `eng/prepare-release.ps1` on that commit and keep
  `SHA256SUMS.txt`, `RELEASE_PROVENANCE.json` and the log.

## Tag and GitHub Release

- [ ] Create `v0.5.0` on the package-building commit only.
- [ ] Create the GitHub Release with the five `.nupkg` files, the manifest
  and the provenance, plus the shader-refresh migration notes.
- [ ] Download the release assets and verify their hashes.

Never publish or move a tag to make incomplete evidence appear complete.
