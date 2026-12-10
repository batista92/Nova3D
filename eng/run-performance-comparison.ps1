[CmdletBinding()]
param(
    # Git revision measured as the baseline. Defaults to the newest v* tag that is an
    # ancestor of HEAD and does not point at HEAD (the previous release).
    [string]$BaselineRef,
    [ValidateRange(1, 50)] [int]$Rounds = 7,
    [ValidateRange(0, 1000)] [double]$MaxRegressionPercent = 10,
    [ValidateRange(0, 1000)] [double]$MinDeltaMilliseconds = 0.05,
    [string]$OutputDirectory,
    [string]$BudgetPath,
    [ValidateSet('Normal', 'AboveNormal', 'High')] [string]$Priority = 'AboveNormal',
    [switch]$KeepWorktree
)

# Machine-independent renderer gate: baseline and candidate CityBenchmark builds run
# interleaved on the same machine in the same session, so OS, driver, power plan and
# background load affect both sides equally. See Docs/performance.md.

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $repository 'artifacts\performance\compare'
}
if ([string]::IsNullOrWhiteSpace($BudgetPath)) {
    $BudgetPath = Join-Path $repository 'Benchmarks\PerformanceBudgets\city-benchmark.json'
}
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$BudgetPath = [IO.Path]::GetFullPath($BudgetPath)

if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    throw 'git was not found on PATH; it is required to check out the baseline revision.'
}

function Invoke-Git {
    # git writes progress to stderr; Windows PowerShell 5.1 would turn that into a
    # terminating error under 'Stop', so only the exit code decides failure here.
    $ErrorActionPreference = 'Continue'
    $result = @(& git -C $repository @args 2>&1 | ForEach-Object { "$_" })
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed: $($result -join ' ')" }
    return $result
}

function Remove-BaselineWorktree {
    $ErrorActionPreference = 'Continue'
    & git -C $repository worktree remove --force $worktree 2>&1 | Out-Null
    if (Test-Path -LiteralPath $worktree) { Remove-Item -LiteralPath $worktree -Recurse -Force }
    & git -C $repository worktree prune 2>&1 | Out-Null
}

function Get-GitLine {
    return ([string](@(Invoke-Git @args) | Select-Object -First 1)).Trim()
}

$candidateCommit = Get-GitLine rev-parse HEAD
if ([string]::IsNullOrWhiteSpace($BaselineRef)) {
    $tags = @(Invoke-Git tag --list 'v*' --merged HEAD --sort=-version:refname)
    foreach ($tag in $tags) {
        $tagCommit = Get-GitLine rev-list -n 1 $tag
        if ($tagCommit -ne $candidateCommit) { $BaselineRef = $tag; break }
    }
    if ([string]::IsNullOrWhiteSpace($BaselineRef)) {
        throw 'No previous v* release tag found; pass -BaselineRef explicitly.'
    }
}
$baselineCommit = Get-GitLine rev-parse "$BaselineRef^{commit}"
if ($baselineCommit -eq $candidateCommit) {
    Write-Host "WARN baseline $BaselineRef is the candidate commit; this measures run-to-run noise only."
}

$worktree = Join-Path $repository ("artifacts\perf-baseline\" + $baselineCommit.Substring(0, 12))
if (Test-Path -LiteralPath $worktree) { Remove-BaselineWorktree }
Invoke-Git worktree add --detach $worktree $baselineCommit | Out-Null

try {
    $sides = [ordered]@{
        baseline = Join-Path $worktree 'Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj'
        candidate = Join-Path $repository 'Benchmarks\Nova3D.Benchmarks\Nova3D.Benchmarks.csproj'
    }
    $assemblies = @{}
    foreach ($side in $sides.Keys) {
        Write-Host "RUN  build $side benchmark"
        & dotnet build $sides[$side] -c Release -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "The $side benchmark build failed." }
        $targetPath = ([string](@(& dotnet msbuild $sides[$side] -nologo -getProperty:TargetPath -p:Configuration=Release) |
            Where-Object { $_ -match '\S' } | Select-Object -Last 1)).Trim()
        if (-not (Test-Path -LiteralPath $targetPath)) { throw "The $side benchmark assembly was not found: $targetPath" }
        $assemblies[$side] = $targetPath
    }
    $cli = Join-Path $repository 'Nova3D.Cli\Nova3D.Cli.csproj'
    & dotnet build $cli -c Release -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Nova3D CLI build failed.' }

    if (Test-Path -LiteralPath $OutputDirectory) { Remove-Item -LiteralPath $OutputDirectory -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
    $reports = @{ baseline = @(); candidate = @() }

    for ($round = 1; $round -le $Rounds; $round++) {
        # Alternate the order every round so warm-up, thermal and cache effects cancel out.
        $order = if ($round % 2 -eq 1) { @('baseline', 'candidate') } else { @('candidate', 'baseline') }
        foreach ($side in $order) {
            $reportPath = Join-Path $OutputDirectory ('{0}-{1:00}.json' -f $side, $round)
            $assembly = $assemblies[$side]
            $start = [Diagnostics.ProcessStartInfo]::new('dotnet',
                "`"$assembly`" --performance-report `"$reportPath`"")
            $start.UseShellExecute = $false
            $start.WorkingDirectory = Split-Path -Parent $assembly
            $process = [Diagnostics.Process]::Start($start)
            try {
                try { $process.PriorityClass = [Diagnostics.ProcessPriorityClass]::$Priority } catch { }
                $process.WaitForExit()
                $exitCode = $process.ExitCode
            }
            finally { $process.Dispose() }
            if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $reportPath)) {
                throw "The $side capture failed in round $round (exit $exitCode)."
            }
            $reports[$side] += $reportPath
            Write-Host ('PASS capture {0} round {1}/{2}' -f $side, $round, $Rounds)
        }
    }

    $arguments = @('run', '--project', $cli, '-c', 'Release', '--no-build', '--',
        'performance', 'compare', '--baseline') + $reports.baseline + @('--candidate') + $reports.candidate +
        @('--budget', $BudgetPath,
          '--max-regression', $MaxRegressionPercent.ToString([Globalization.CultureInfo]::InvariantCulture),
          '--min-delta-ms', $MinDeltaMilliseconds.ToString([Globalization.CultureInfo]::InvariantCulture))
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Relative performance gate failed against $BaselineRef. Reports: $OutputDirectory"
    }
    Write-Host "PERFORMANCE COMPARISON PASS | baseline $BaselineRef ($($baselineCommit.Substring(0, 7))) | candidate $($candidateCommit.Substring(0, 7)) | rounds $Rounds | reports $OutputDirectory"
}
finally {
    if (-not $KeepWorktree) { Remove-BaselineWorktree }
}
