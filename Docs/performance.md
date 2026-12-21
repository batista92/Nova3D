# Performance

The CityBenchmark is the regression baseline for Nova3D. Do not optimize from
FPS alone; record resolution, camera position, visibility and frame timings.

Reference validation scene:

```text
Terrain       2048 x 2048
Trees         10,000
Buildings     1,000
Vehicles      500
CSM           4 cascades
Water         enabled
PostFX        HDR + bloom + FXAA
Observed      about 3.31 ms / 302 FPS on the original validation machine
```

That number is evidence from one machine, not a universal target.

## Measurement

- `RenderStatistics`: draws, triangles, visible instances and shadow draws.
- `FrameProfiler`: named CPU sections such as shadow, world and post.
- Window title: quick live diagnostics, not stored benchmark data.
- GPU timings are not implemented in v0.2; do not label CPU timings as GPU.

## Performance rules

- Cull before uploading instance data.
- Use `StaticSpatialGrid` to reduce candidate counts.
- Use instancing for repeated meshes.
- Use LOD for terrain chunks and repeated geometry.
- Budget streaming work per update.
- Rebuild only dirty terrain chunks.
- Avoid allocating arrays or GPU objects every frame.
- Do not call `GetData` on GPU resources during normal rendering.
- Do not trade correctness for a higher FPS without a debug comparison.
- Compare milliseconds, draw calls, triangles and candidate counts before and
  after a renderer change.

## Regression procedure

1. Use the same build configuration and window resolution.
2. Use a comparable camera position.
3. Let streaming and smoothed timings stabilize.
4. Record CPU shadow/world/post timings and render statistics.
5. Change one system.
6. Repeat and explain any material regression.

## Deterministic visual capture

`VisualCapturePlan` records the scene name, exact resolution, random seed,
fixed timestep and warm-up count. A game must actually apply those inputs;
recording them is not a substitute for deterministic scene setup.
`VisualCaptureSession.CompleteFrame` is called once after final back-buffer
composition. On frame `WarmupFrames + 1`, it performs the one intentional GPU
readback and writes:

```text
<scene>.png
<scene>.capture.json
```

The metadata uses `nova3d.visual-capture` version 1 and records the backend,
adapter, graphics profile, color/depth formats, MSAA, OS and architecture. Its
schema is [nova3d.visual-capture.1.schema.json](Schemas/nova3d.visual-capture.1.schema.json).
Construct and call the session on the graphics thread. It owns no persistent
GPU resource; the temporary readback texture is disposed before the call
returns. Never run capture readback during normal gameplay frames.

The CityBenchmark is the first capture host:

```powershell
dotnet run --project .\Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj `
  -c Release -- --capture .\artifacts\visual-captures\city
```

Capture mode fixes 1280×720, camera, seed `9127`, 1/60-second updates, no MSAA
and 120 warm-up frames; it excludes interactive UI/input and exits after frame
121. Byte-identical output is expected only when the complete recorded
environment is controlled. G8.2 owns baseline storage, tolerance, comparison
metrics and explicit baseline updates.

## Visual baseline comparison

Baselines live under `Benchmarks/VisualBaselines/<scene>/v<capture-version>`.
Create or replace one only after reviewing the capture:

```powershell
nova3d visual update-baseline .\artifacts\visual-captures\city\city-benchmark.png `
  --baseline-root .\Benchmarks\VisualBaselines --accept
```

Compare a later deterministic capture with:

```powershell
nova3d visual compare .\artifacts\visual-captures\city\city-benchmark.png `
  --baseline-root .\Benchmarks\VisualBaselines `
  --diff .\artifacts\visual-diffs\city-benchmark.png
```

The versioned `baseline.json` stores SHA-256 hashes, environment and default
per-channel/changed-pixel tolerances. CLI overrides are available for diagnosis,
but changing the committed policy requires another explicit baseline update.
Review the generated diff before accepting any visual change. Cross-GPU results
are auxiliary; the official gate must use a controlled environment.

## Initial visual coverage

Run the complete controlled-GPU suite with:

```powershell
.\eng\run-visual-regression.ps1
```

| Baseline scene | Coverage |
|---|---|
| `city-benchmark` | four-cascade CSM, chunked terrain, vegetation, water, HDR, bloom and FXAA |
| `pbr-material-csm` | PBR metallic/dielectric/roughness response and PBR cascade bindings |
| `gltf-static-animated` | generated GLB import, static PBR draw, skinned animation and static/skinned shadow techniques |
| `gltf-instanced-csm` | `SceneModelBatchSet` and `InstancedGltfModelBatch`: 25 two-node GLB placements from a scene document (non-uniform node and placement scale, double-sided roof) through `PBRInstanced` and `InstancedModelShadow` with four real CSM cascades |
| `particles-effects` | `ParticleRenderer`, `TransparentPass` and `ScreenOverlay`: additive fire and spark-streak bursts, premultiplied atlas smoke, a moving missile trail and camera-following rain over a lit, CSM-shadowed floor, a translucent panel and a capped red tint; fixed seeds and fixed steps |
| `atmosphere-grading` | `SceneFog`, `ColorGrading`, `ImageBasedLighting.CreateGradient` with runtime intensity/tint and `WaterAppearance`: a storm look (exponential height fog, cool desaturated grade, dimmed blue ambient, rough dark water) over near and far PBR, `PBRInstanced`, LargeTerrain, Vegetation, Water and particle objects; fixed seeds and fixed steps |

Beyond its baseline, the `gltf-instanced-csm` capture exits with code 4 when any
of three probes fails: the shadow-presence probe on ground shadowed by an
instanced caster (`SHADOW PROBE`); pixel parity with the same frame drawn by one
`GltfModelRenderer` per placement (`INSTANCING PARITY`: at most 0.2% of pixels
differ by more than 24/255 and mean difference at most 0.25; measured 1 pixel,
mean 0.0001, with 50 -> 2 lit and 200 -> 8 shadow draws); and zero managed
allocation in `CascadedShadowMap.Update`/`Apply` and batch submission over 32
steady-state frames (`ALLOCATION PROBE`).

The `particles-effects` capture also exits with code 4 when a probe fails:
`PARTICLE DEPTH PROBE` (a burst behind a wall changes no pixel, and at least
500 pixels when the wall is omitted, so the test cannot pass vacuously; measured
0 and 1,586), `PARTICLE PRESENCE` (at least 2% of pixels change and three
particle draws; measured 6.6% and 1,630 particles), `OVERLAY CAP PROBE` (a 0.6
tint request capped at 0.2 matches the expected blend within 3/255 on 99.5% of
pixels; measured 100%) and `ALLOCATION PROBE` (0 B over 32 frames of
simulation and drawing).

The `atmosphere-grading` capture re-renders the scene and exits with code 4
when a probe fails: `FOG CONVERGENCE` (linear fog 120 -> 400: for each of PBR,
PBRInstanced, LargeTerrain, Vegetation, Water and particles, the near object
changes by at most 1/255, the far object lands within 3/255 of the fog
background and differs by at least 12/255 without fog; measured near 0, far
1.0, no-fog contrast 25-176), `HEIGHT FOG PROBE` (the top of a far pillar is at
least 10/255 further from the fog colour than its base; measured 3.3 vs 24.0,
CPU factor 0.927 vs 0.591), `GRADING IDENTITY PROBE` (identity grade through
`CompositeGraded` versus `CompositeFinal`: 0 pixels differ), `GRADING LUT
PROBE` (identity 16^3 LUT: 0 pixels beyond 2/255; measured max 1),
`GRADING SATURATION PROBE` (saturation 0 leaves max chroma <= 1),
`IBL SCALE PROBE` (pillar luma 85.6 / 125.9 / 163.6 at intensity 0 / 1 / 3 and
a red tint keeps only red), `WATER PARAMETER PROBE` (storm water differs from
default by >= 8/255; measured 27.3), `WATER PHASE PROBE` (a fresh
`WaterMaterial` through a 60 Hz clock with `WaveSpeed` 1 -> 2 over 25 s at
220 s and 2 -> 0.5 over 10 s at 260 s: the bound phase advances at a rate
between the speeds at both ends of each step, within 0.02, and allocates
nothing; measured rate 0.50-2.00, 0.5.0-rc.1 measured -40.0 to 11.8),
`TONE MAPPING PROBE` (the frame drawn without post into the same HDR format
is the reference input: `ToneMapping.None` with an identity grade, no bloom and
no FXAA leaves 0 pixels beyond 1/255, the forced graded and identity-LUT
`CompositeDisplay*` techniques match it, saturation 0 is grey; default ACES
changes 921,162 of 921,600 pixels, max 123/255), `ATMOSPHERE CONTRACT` (IBL
ownership and dispose, validation, tone-mapping defaults and validation,
unbound new parameters load as 0 = default) and
`ALLOCATION PROBE` (0 B per frame over 32 frames while animating fog, grade,
IBL scale and water, broken down by pass).

The GLB probe creates its tiny fixtures at runtime, then removes them after GPU
resources are disposed. This avoids an external download or an asset-license
dependency in regression coverage. Its animation evaluates a fixed absolute
pose because a fixed-step loop may legally run multiple updates before one
captured draw.

The repository validation builds every probe but does not open graphical
windows. `run-visual-regression.ps1` is the separate controlled-machine gate.

## Static glTF instancing benchmark

The benchmark host compares `InstancedGltfModelBatch` with one
`GltfModelRenderer` per placement on a stage shaped like a scrolling shooter: 48
generated low-poly GLBs (1-3 nodes each), 2,880 static placements on a 64 x 2,400
unit strip, a large ground, four 2,048-pixel CSM cascades and a 60-degree rail
camera (distance 70, 35-degree FOV) at 1280x720 without MSAA. Both paths cull
each pass against the camera or cascade frustum. Four rounds alternate the path
order inside one process (60 warm-up and 600 sampled frames along the whole rail
per path and round), so both paths share driver state:

```powershell
dotnet run --project .\Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj `
  -c Release -- --instancing-benchmark .\artifacts\performance\gltf-instancing.json
```

It prints `INSTANCING BENCHMARK PASS|FAIL` and writes the JSON report. It exits
with code 5 when the instanced path allocates in steady state (rounds 2-4) or does
not reduce the maximum draw count. Measured on the GTX 1660 SUPER reference PC,
Threaded optimization Off, with other desktop software running (CPU timings,
not GPU time). Render counts are deterministic; timings are two separate runs:

| Metric | Per placement | Instanced | Change |
|---|---:|---:|---:|
| draws, average / maximum | 1,176 / 1,423 | 387 / 415 | -67% / -71% |
| shadow draws, average | 1,039 | 317 | -69% |
| run A: draw CPU p50 / p95 | 4.41 / 7.57 ms | 3.03 / 5.52 ms | -31% / -27% |
| run A: frame interval p50 / p95 | 4.85 / 8.35 ms | 3.46 / 6.31 ms | -29% / -24% |
| run B: draw CPU p50 / p95 | 3.05 / 3.72 ms | 1.77 / 2.22 ms | -42% / -40% |
| run B: frame interval p50 / p95 | 3.15 / 3.86 ms | 1.87 / 2.33 ms | -41% / -40% |
| paired per-round p95 ratio, CPU / frame | | A 0.70 / 0.72, B 0.57 / 0.59 | |
| steady-state draw allocation | 0 B | 0 B | |
Triangles are unchanged (about 18,700 per frame). The remaining instanced draws
are one per model primitive per pass (48 models x about 1.75 primitives x 5
passes), which a single-mesh batch cannot reduce further.

## Particle benchmark

The benchmark host measures particle cost at 0, 5,000, 20,000 and 50,000 live
particles at 1280x720 over the `particles-effects` stage (lit floor, CSM, HDR
post). The mix is 40% additive fire billboards, 20% additive spark streaks, 30%
sorted premultiplied smoke (2x2 atlas) and 10% sorted rain streaks, in three
particle draws per frame (fire and sparks share a material). Each level runs 90
warm-up frames, 300 frames without synchronization (CPU simulation, CPU draw
submission and frame interval) and 300 frames where the particle draws are
bracketed by blocking 1-pixel back-buffer readbacks ("GPU-inclusive": CPU
submit, GPU execution and readback latency; MonoGame has no GPU timestamps):

```powershell
dotnet run --project .\Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj `
  -c Release -- --particle-benchmark .\artifacts\performance\particles.json
```

It prints `PARTICLE BENCHMARK PASS|FAIL` and exits with code 6 when steady-state
simulation or drawing allocates, or when a frame needs more than three particle
draws. Measured on the GTX 1660 SUPER reference PC with a game client running in
the background (p50 milliseconds; GPU-inclusive is the increase over the empty
level):

| Live particles (sorted) | Simulation CPU | Draw CPU | GPU-inclusive | Frame interval |
|---|---:|---:|---:|---:|
| 0 | 0.00 | 0.00 | 0.00 | 0.77 |
| 5,002 (2,001) | 0.06 | 0.22 | +0.34 | 0.85 |
| 20,007 (8,002) | 0.21 | 0.67 | +0.98 | 1.41 |
| 50,005 (20,001) | 0.57 | 1.78 | +2.43 | 2.96 |

A second run gave 0.52 / 1.55 / +2.39 / 2.61 ms at 50,000 and matched the
other levels within 0.03 ms. Steady-state allocation is 0 B at every level. Cost is linear in the particle
count; draw CPU includes building instances, the radix sort of the
premultiplied batches and the buffer upload.

## Audio warm-up

MonoGame DesktopGL allocates inside its audio backend the first time more
voices play together than ever before in the process: the OpenAL in-use source
list grows from 4 to 8, 16, 32 and 64 entries (56, 88, 152 and 280 B), and the
first pause, `State` read and `Apply3D` allocate once. A game that measures
allocations per gameplay frame sees these in its first busy moments. Call
`AudioSystem.WarmUp()` at load after creating pools and preparing music; see
[audio.md](audio.md#warm-up).

`AudioContractTests` (in `validate.ps1`) reports the cold cost (296 B for a
first 20-voice burst) and fails if 600 warmed frames at 50 simultaneous voices
(48 pooled, two crossfade decks, with steals, handle changes, bus pause,
focus loss and crossfades) allocate. Without `WarmUp` that run allocates 280 B.
The device part is skipped with a message on machines without an audio device.

## Release performance gate

Absolute milliseconds depend on the machine and on its state: the same PC
measured the identical CityBenchmark about 30% slower after an OS reinstall,
a driver update and new background software. A release gate based only on
absolute timings therefore works on one computer at one moment. The release
gate is relative instead:

```powershell
.\eng\run-performance-comparison.ps1                 # previous v* tag vs HEAD
.\eng\run-performance-comparison.ps1 -BaselineRef v0.3.0 -Rounds 7
```

The script checks out the baseline revision (default: the newest `v*` tag that
is an ancestor of HEAD and is not HEAD) into a temporary git worktree under
`artifacts/perf-baseline`, builds both CityBenchmark versions, and captures
`-Rounds` reports per side (default 7). Rounds alternate the order
(baseline/candidate, then candidate/baseline) so warm-up and thermal effects
cancel, and both processes run at `AboveNormal` priority. It then runs:

```powershell
nova3d performance compare --baseline <reports> --candidate <reports> `
  --budget .\Benchmarks\PerformanceBudgets\city-benchmark.json
```

| Check | Rule | Machine dependent? |
|---|---|---|
| Timings (frame, update, draw, shadow, world, post) | rounds are paired; the median per-round p95 change may not exceed +10% **and** +0.05 ms | no: both sides share the machine and session |
| Structural counts (draws, triangles, shadow triangles/draws, candidates) | absolute limits from the budget | no: deterministic for the fixed scene |
| Environment | all reports must have the same resolution, backend, adapter, profile, MSAA, OS and architecture | rejects mixed-machine comparisons |

Why paired rounds: on the GTX 1660 SUPER/Windows reference machine, each
benchmark process lands in one of two driver states for its whole lifetime
(shadow CPU p95 about 0.16 ms or 0.5 ms, post 0.05 or 0.28 ms, frame p50 4.0 or
5.3 ms) independent of code, focus, GPU clocks or CPU affinity; consecutive
processes usually share the state. Comparing each side's median would compare
different states whenever one side drew more "fast" runs; comparing each
candidate run with the baseline run next to it does not. Calibration on that
machine (5 rounds): unchanged rendering code (A/A, and v0.3.0 against 0.4.0)
never exceeded a paired +2% on any metric, and an injected 0.8 ms update cost
failed the gate at +18%.

On that machine the two states come from the NVIDIA driver setting
**Threaded optimization** (NVIDIA Control Panel > Manage 3D settings > Global
settings) left at `Auto`. With it set to `Off`, 8 of 8 consecutive processes
landed in one state (frame p50 4.59–4.69 ms; section timings like the former
slow state). Before running the release gate on an NVIDIA GPU, set Threaded
optimization to `Off` and leave it unchanged for the whole comparison. The
script cannot read this driver setting, so it does not check it. Paired rounds
still protect the gate if the setting is left at `Auto`, but the reports are
noisier.

The CPU section timings include time the OpenGL driver blocks or queues work.
Adding CPU work inside `Draw` can move work between sections or change the
driver state, so judge a renderer change by all six metrics together, not by
one section.

Reports stay under `artifacts/performance/compare`. On failure, re-run on an
idle machine first; if the same metric regresses again, profile it before
accepting the change. Do not raise the tolerance to make a regression pass.
The comparison cannot tell whether the scene is fast enough for a particular
game's target hardware; that is a product budget measured on that hardware.

## Reference-environment budget

Run the absolute renderer budget and the preserved headless physics regression
on the budget's reference machine with:

```powershell
.\eng\run-performance-regression.ps1
```

The script warms the fixed CityBenchmark for 180 frames, samples 240 frames at
1280x720 without MSAA, writes
`artifacts/performance/city-benchmark.json`, then evaluates it against
`Benchmarks/PerformanceBudgets/city-benchmark.json`. Use `-SkipPhysics` only
when the regular repository validation has already covered physics.

The report contract is `nova3d.performance-report` version 1. It records the
environment plus average, p50, p95 and maximum timings, and average/maximum
render counts. `frameIntervalMilliseconds` is observed presentation interval;
all fields ending in `CpuMilliseconds` are CPU timings. Nova3D still has no GPU
timestamp query and must not describe either value as GPU time.

Automated capture disables MonoGame's inactive-window sleep so focus changes do
not add an artificial delay to every frame. Current timing limits include the
observed run-to-run CPU variance; structural draw, triangle and candidate
limits remain exact upper bounds for this scene.

Evaluate a stored report directly, including from an agent or CI job:

```powershell
nova3d performance check .\artifacts\performance\city-benchmark.json `
  --budget .\Benchmarks\PerformanceBudgets\city-benchmark.json

nova3d --format json performance check .\artifacts\performance\city-benchmark.json `
  --budget .\Benchmarks\PerformanceBudgets\city-benchmark.json
```

Exit code `1` identifies every exceeded metric and returns an action. Hardware,
backend or resolution different from the budget reference emits a warning: the
result remains useful evidence for that environment only. Since 0.4 the
absolute check is diagnostic, not the release gate; even on the reference GPU,
an OS or driver change can move every timing. Never raise a budget merely to make a regression pass;
profile and explain it first. The normative schemas are
[nova3d.performance-report.1.schema.json](Schemas/nova3d.performance-report.1.schema.json)
and [nova3d.performance-budget.1.schema.json](Schemas/nova3d.performance-budget.1.schema.json).
