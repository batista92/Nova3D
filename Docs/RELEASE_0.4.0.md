# Nova3D 0.4.0 release checklist

Status: release candidate. Not tagged and not published.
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
- [ ] Windows and Linux CI pass on the release revision.
- [ ] `eng/prepare-release.ps1`: visual suite and relative performance gate
  pass; record hardware/backend. CI's CPU tests are not GPU evidence.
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

- [ ] Build all five `.nupkg` files from one committed revision. Retain the
  archive audit output, `SHA256SUMS.txt` and `RELEASE_PROVENANCE.json` for the
  exact upload files.
- [ ] Confirm every package and the generated template reference `0.4.0`, and
  that `Nova3D.UI.Gum` declares `KernSmith.MonoGameGum` `2026.9.2.1`.
- [ ] Attach all five packages, including template and CLI, to the GitHub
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

- [ ] Record the exact commit SHA and verify a clean source tree.
- [ ] Create annotated `v0.4.0` on that commit only after candidate validation.
- [ ] Create the GitHub Release from that tag with the migration notes, known
  limits, the five exact `.nupkg` archives and their SHA-256 manifest.
- [ ] Verify archive hashes after downloading the release assets and confirm
  the tag points to the package-building commit.

Never publish or move a tag to make incomplete evidence appear complete.
