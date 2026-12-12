# Nova3D 0.5.0 release checklist

Status: in preparation. The local integration packages `0.5.0-rc.1` come from
commit `74397c1` and are being adopted by the anchor game, Tracer Coast
(milestone M5i). NuGet publication remains deferred by project decision.

The release is ready only after:
- the game adopts the rc packages and any defect found there is fixed;
- the final 0.5.0 candidate passes `eng/prepare-release.ps1` on an idle
  machine.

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

- [ ] Tracer Coast builds on the rc packages, replaces its stand-ins, and its
  captures and allocation checks pass (M5i). Any rc defect is fixed in
  Nova3D before the final version bump.

## Package identity and provenance

- [ ] Bump all five packages, the template references and
  `eng/prepare-release.ps1` to `0.5.0`, then commit.
- [ ] Run `eng/prepare-release.ps1` on that commit and keep
  `SHA256SUMS.txt`, `RELEASE_PROVENANCE.json` and the log.

## Tag and GitHub Release

- [ ] Create `v0.5.0` on the package-building commit only.
- [ ] Create the GitHub Release with the five `.nupkg` files, the manifest
  and the provenance, plus the shader-refresh migration notes.
- [ ] Download the release assets and verify their hashes.

Never publish or move a tag to make incomplete evidence appear complete.
