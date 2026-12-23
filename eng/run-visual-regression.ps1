[CmdletBinding()]
param(
    [string]$OutputRoot,
    [string]$BaselineRoot
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repository 'artifacts\visual-captures\suite'
}
if ([string]::IsNullOrWhiteSpace($BaselineRoot)) {
    $BaselineRoot = Join-Path $repository 'Benchmarks\VisualBaselines'
}
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$BaselineRoot = [IO.Path]::GetFullPath($BaselineRoot)
$benchmark = Join-Path $repository 'Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj'
$cli = Join-Path $repository 'Nova3D.Cli\Nova3D.Cli.csproj'
$diffRoot = Join-Path $repository 'artifacts\visual-diffs\suite'

& dotnet build $benchmark -c Release
if ($LASTEXITCODE -ne 0) { throw 'Visual benchmark build failed.' }
& dotnet build $cli -c Release
if ($LASTEXITCODE -ne 0) { throw 'Nova3D CLI build failed.' }

$scenes = @(
    @{ Argument = 'City'; Name = 'city-benchmark' },
    @{ Argument = 'Pbr'; Name = 'pbr-material-csm' },
    @{ Argument = 'Gltf'; Name = 'gltf-static-animated' },
    @{ Argument = 'GltfInstanced'; Name = 'gltf-instanced-csm' },
    @{ Argument = 'Particles'; Name = 'particles-effects' },
    @{ Argument = 'Atmosphere'; Name = 'atmosphere-grading' }
)

# Written only after every scene passes; prepare-release reads it for provenance.
$summaryPath = Join-Path $OutputRoot 'suite-summary.json'
if (Test-Path -LiteralPath $summaryPath) { Remove-Item -LiteralPath $summaryPath }

foreach ($scene in $scenes) {
    $captureDirectory = Join-Path $OutputRoot $scene.Name
    # The Pbr capture also runs the shadow-presence probe (SHADOW PROBE line):
    # floor inside a cast shadow must be clearly darker than nearby lit floor.
    # It exits nonzero when shadows are missing, even if a baseline matches.
    # GltfInstanced runs the same probe on an instanced caster, a parity check
    # against the per-placement GltfModelRenderer path (INSTANCING PARITY) and a
    # zero steady-state allocation check (ALLOCATION PROBE).
    # Particles re-renders the same state to prove particles test scene depth
    # (PARTICLE DEPTH PROBE), are drawn (PARTICLE PRESENCE), that the overlay is
    # clamped to its reduced-flashing cap (OVERLAY CAP PROBE), and that
    # simulation and drawing allocate nothing (ALLOCATION PROBE).
    # Atmosphere captures storm fog + grade + IBL scale + rough water, then
    # re-renders to prove: far surfaces of every shader family converge to the
    # fog colour while near ones are untouched (FOG CONVERGENCE), height falloff
    # (HEIGHT FOG PROBE), identity grading is pixel-equal (GRADING IDENTITY),
    # an identity LUT stays within 2/255 (GRADING LUT), saturation 0 is grey,
    # IBL intensity/tint scale the ambient term (IBL SCALE PROBE), water
    # parameters change the water, the wave phase integrates a ramping speed
    # (WATER PHASE PROBE), ToneMapping.None with an identity grade equals its
    # display-space input within 1/255 (TONE MAPPING PROBE), unbound parameters
    # load as defaults (ATMOSPHERE CONTRACT) and animating all of it allocates
    # nothing.
    & dotnet run --project $benchmark -c Release --no-build -- `
        --capture $captureDirectory --scene $scene.Argument
    if ($LASTEXITCODE -ne 0) {
        throw "Visual capture or capture assertion failed for $($scene.Name) (exit $LASTEXITCODE)."
    }

    $capture = Join-Path $captureDirectory ($scene.Name + '.png')
    $diff = Join-Path $diffRoot ($scene.Name + '.png')
    & dotnet run --project $cli -c Release --no-build -- visual compare `
        $capture --baseline-root $BaselineRoot --diff $diff
    if ($LASTEXITCODE -ne 0) {
        throw "Visual comparison failed for $($scene.Name). Diff: $diff"
    }
}

$summary = [ordered]@{ result = 'PASS'; scenes = @($scenes | ForEach-Object { $_.Name }) }
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 3) + [Environment]::NewLine,
    [Text.UTF8Encoding]::new($false))
Write-Host "VISUAL SUITE PASS | scenes $($scenes.Count) | captures $OutputRoot | diffs $diffRoot"
