# Nova3D 0.4.0 release checklist

Status: [GitHub Release v0.4.0](https://github.com/batista92/Nova3D/releases/tag/v0.4.0)
published 2026-12-11. The packages were built and validated from commit
`ee1a4829a7f6cdda134b42ea3d6d2c65edc6cec4`. The tag points to the next commit,
`36c4e3d6dc60d3c861ad4e54d8a7666f929c84e9` (see
[Tag and GitHub Release](#tag-and-github-release)).
NuGet publication remains deferred by project decision.

After committing the candidate, run `eng/prepare-release.ps1` on a machine
with a GPU. It refuses a dirty tree or an existing `v0.4.0` tag, runs repository
and visual validation plus the relative performance gate against `v0.3.0`
(see [performance.md](performance.md#release-performance-gate)), verifies all
five package hashes and writes
`artifacts/packages/RELEASE_PROVENANCE.json` with the source commit. It does
not publish or tag. Keep that provenance file with the release evidence.

## Candidate contents

- `Nova3D.UI.Gum`: `GumUiScalingMode.Fit` with an explicit reference
  resolution, runtime fonts through KernSmith (`RegisterFont`,
  `PropertyErrors`), theme label/button/checkbox/slider styling and the
  corrected hit-target rule (AI_GATE N3D-002 to N3D-005).
- `Samples/GumMenus`: three contrasting menu identities and a windowed
  resize/font/bounds/pointer smoke.
- `Nova3D.Templates`: `--ui` starter on `Fit` at 1920x1080, unstyled overlay,
  font instructions and resolution/identity checks in the presentation brief
  and review.
- `Nova3D`, `Nova3D.Physics.Bepu`, `Nova3D.Cli`: version coordination only.

See [compatibility-0.4.md](compatibility-0.4.md) for the upgrade notes and the
behavior changes. The [repository changelog](https://github.com/batista92/Nova3D/blob/main/CHANGELOG.md)
records the full candidate.

## Automated evidence

- Pre-bump check on 2026-12-10, commit `8bc82ff` (same code, version 0.3.0):
  `eng/validate.ps1 -WindowedSmoke` passed all 53 steps on Windows 11; GitHub
  Actions "Validate Nova3D" passed on the same commit. GumMenus smoke passed 18
  captures over three styles at 1920x1080, 1280x720, 1024x768 and 2560x1080.
- [ ] Windows `eng/validate.ps1 -WindowedSmoke` passes on the release revision.
  Not run on `ee1a482`. `eng/prepare-release.ps1` ran `validate.ps1` without
  `-WindowedSmoke` (52 steps, PASS). The windowed step last passed on `8bc82ff`,
  and the GumMenus smoke last passed on `a01a6f2`. `ee1a482` changes only the
  performance CLI, scripts, contract tests and docs, not UI code.
- [x] Windows (`windows-2022`) and Linux (`ubuntu-22.04`) CI ("Validate
  Nova3D") passed on `ee1a482` and on the tagged commit `36c4e3d`.
- [x] `eng/prepare-release.ps1` on `ee1a482`, 2026-12-10: repository validation
  (52 steps), three exact visual comparisons (city-benchmark,
  pbr-material-csm, gltf-static-animated) and the relative performance gate
  passed: `PERFORMANCE COMPARE PASS` against `v0.3.0` over 7 interleaved
  rounds. Hardware: Windows 11 (10.0.26300)/DesktopGL, NVIDIA GeForce GTX 1660
  SUPER, 1280x720, HiDef, no MSAA. Caveat: the NVIDIA "Threaded optimization"
  setting was `Auto` during this run, so the driver's two speed states were
  active. The candidate ran in the fast state in 6 of 7 rounds and the
  baseline in 1 of 7. The large paired improvements (draw −39%, shadow −64%,
  post −81%) therefore come from the driver state, not from a code change. The
  gate shows no regression; it does not show an improvement. See
  [performance.md](performance.md#release-performance-gate).
- First candidate attempt (commit `a01a6f2`): repository validation (52 steps)
  and the visual suite passed, but the absolute CityBenchmark budget failed
  4–6 of 11 limits. The unchanged `v0.3.0` code failed the same budget on the
  same reference GPU (frame p95 8.0–8.3 ms vs 6.5 ms) after the machine's OS
  reinstall, driver update and new background software, so the release gate
  was changed to the relative comparison instead of raising the budget.
- [ ] Publish and smoke a generated `--ui` game on a clean target machine,
  including KernSmith/FreeType native libraries, audio and input. An
  SDK-machine build is insufficient.

Known gaps: runtime fonts are not yet verified on Linux or macOS; keyboard and
gamepad menu navigation after a resize is not covered by the automated smoke;
G9.1d (presentation in new agent-built games) is still pending.

## Package identity and provenance

- [x] Build all five `.nupkg` files from one committed revision (`ee1a482`).
  `SHA256SUMS.txt` and `RELEASE_PROVENANCE.json` (source commit `ee1a482`,
  prepared 2026-12-10T21:49:40Z) are attached to the release.
- [x] Confirm every package and the generated template reference `0.4.0`, and
  that `Nova3D.UI.Gum` declares `KernSmith.MonoGameGum` `2026.9.2.1`. Checked
  in the downloaded release archives: `Nova3D.UI.Gum` depends on Nova3D 0.4.0,
  Gum.MonoGame 2026.9.2.1 and KernSmith.MonoGameGum 2026.9.2.1, and the
  template's `Nova3DGame.csproj` references Nova3D, Nova3D.Physics.Bepu and
  Nova3D.UI.Gum 0.4.0.
- [x] Attach all five packages, including template and CLI, to the GitHub
  Release. They are local-feed packages, not packages published on nuget.org.

Packages remain unsigned (`dotnet nuget verify` reports `NU3004`); the SHA-256
manifest detects byte changes but does not authenticate an author.
[NuGet.org repository-signs packages](https://learn.microsoft.com/en-us/nuget/reference/signed-packages-reference)
after publication; [author signing requires a suitable registered certificate](https://learn.microsoft.com/en-us/nuget/create-packages/sign-a-package).

For local use from this source checkout, run `eng/install-template.ps1` and
`eng/install-cli.ps1`. For GitHub Release downloads, keep all five `.nupkg`
files together in one local package source before installing the template or
CLI; generated games must restore the matching core and optional packages.

## Tag and GitHub Release

- [x] Record the exact commit SHA and verify a clean source tree:
  `ee1a4829a7f6cdda134b42ea3d6d2c65edc6cec4` (`prepare-release.ps1` refuses a
  dirty tree).
- [ ] Create annotated `v0.4.0` on that commit only after candidate validation.
  Deviation: `v0.4.0` is a lightweight tag created by the GitHub Release form,
  and it points to `36c4e3d` ("Update performance.md"), one commit after the
  package-building commit. The only difference between the two commits is a
  10-line documentation note in `Docs/performance.md` about the NVIDIA
  "Threaded optimization" setting. There is no code change. The packaged copy
  of `performance.md` in `Nova3D.Templates` does not include that note. The
  tag was not moved after publication.
- [x] Create the GitHub Release from that tag with the migration notes, known
  limits, the five exact `.nupkg` archives and their SHA-256 manifest.
- [x] Verify archive hashes after downloading the release assets: all five
  `.nupkg` match `SHA256SUMS.txt`. The provenance and manifest are
  byte-identical to the local `artifacts/packages` copies.
- [ ] Confirm the tag points to the package-building commit. It does not; see
  the deviation above.

Never publish or move a tag to make incomplete evidence appear complete.
