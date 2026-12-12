# Visual baselines

Committed visual references are grouped by scene and capture-contract version:

```text
<scene>/v<version>/
  baseline.png
  baseline.capture.json
  baseline.json
```

Do not replace these files by copying over them manually. Capture the controlled
scene, review it, then use `nova3d visual update-baseline ... --accept` so hashes,
environment and tolerances remain synchronized. See `Docs/performance.md`.

The suite contains `city-benchmark`, `pbr-material-csm`, `gltf-static-animated`,
`gltf-instanced-csm`, `particles-effects` and `atmosphere-grading`. Run
`eng/run-visual-regression.ps1` on the controlled graphics machine to capture
and compare all six. The
`pbr-material-csm` and `gltf-instanced-csm` captures additionally assert that
cast shadows are present (the instanced one also checks parity with the
per-placement path and zero steady-state allocation); `particles-effects`
asserts depth occlusion of particles, particle presence, the overlay intensity
cap and zero steady-state allocation; `atmosphere-grading` asserts fog
convergence on every forward shader family, height falloff, pixel-equal
identity grading, identity-LUT and saturation behaviour, IBL intensity/tint,
water parameters, default-valued unbound parameters and zero steady-state
allocation. A matching baseline does not by itself
prove a scene renders correctly.
