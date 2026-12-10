using System.Text.Json;

string root = Path.Combine(Path.GetTempPath(), "nova3d-performance-contract-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    string reportPath = Path.Combine(root, "report.json");
    string budgetPath = Path.Combine(root, "budget.json");
    WriteReport(reportPath, frameP95: 4.2, adapter: "Contract GPU");
    WriteBudget(budgetPath, frameLimit: 6.0, adapter: "Contract GPU");

    CommandResult pass = Run("performance", "check", reportPath, "--budget", budgetPath);
    Require(pass.ExitCode == 0 && pass.Output.Contains("PERFORMANCE PASS"), "passing budget");

    WriteReport(reportPath, frameP95: 4.2, adapter: "Other GPU");
    CommandResult auxiliary = Run("performance", "check", reportPath, "--budget", budgetPath);
    Require(auxiliary.ExitCode == 0 && auxiliary.Output.Contains("WARN environment"), "environment warning");

    WriteReport(reportPath, frameP95: 8.0, adapter: "Contract GPU");
    CommandResult regression = Run("performance", "check", reportPath, "--budget", budgetPath);
    Require(regression.ExitCode == 1, "budget failure exit code");
    Require(regression.Error.Contains("FAIL frame-interval-p95-ms"), "failed metric");
    Require(regression.Error.Contains("ACTION |"), "actionable failure");

    CommandResult json = Run("--format", "json", "performance", "check", reportPath, "--budget", budgetPath);
    using JsonDocument document = JsonDocument.Parse(json.Output);
    Require(json.ExitCode == 1, "JSON failure exit code");
    Require(document.RootElement.GetProperty("status").GetString() == "fail", "JSON status");
    Require(document.RootElement.GetProperty("summary").GetString()!.StartsWith("PERFORMANCE FAIL"), "JSON summary");
    Require(document.RootElement.GetProperty("recommendedActions").GetArrayLength() == 1, "JSON action");
    Require(string.IsNullOrEmpty(json.Error), "JSON stderr");

    File.WriteAllText(reportPath,
        "{\"format\":\"nova3d.performance-report\",\"version\":1,\"scene\":\"contract-scene\"}");
    CommandResult incomplete = Run("performance", "check", reportPath, "--budget", budgetPath);
    Require(incomplete.ExitCode == 1 && incomplete.Error.Contains("ACTION |"), "incomplete report diagnostic");

    Console.WriteLine("Performance G8.4 PASS | budget | environment | failure | action | JSON | incomplete report");

    // Relative same-machine gate (nova3d performance compare).
    WriteBudget(budgetPath, frameLimit: 6.0, adapter: "Contract GPU");
    string[] baseline = WriteRuns("base", 3, frameP95: 4.0, drawP95: 1.0);
    string[] equal = WriteRuns("equal", 3, frameP95: 4.1, drawP95: 1.02);
    CommandResult comparePass = Compare(baseline, equal, "--budget", budgetPath);
    Require(comparePass.ExitCode == 0 && comparePass.Output.Contains("PERFORMANCE COMPARE PASS"), "compare pass");
    Require(comparePass.Output.Contains("structural 5"), "compare applies structural limits");

    // Absolute timings far above the budget still pass when both sides are equally slow:
    // the comparison is independent of how fast the machine is.
    string[] slowBase = WriteRuns("slow-base", 3, frameP95: 20.0, drawP95: 9.0);
    string[] slowCandidate = WriteRuns("slow-cand", 3, frameP95: 20.5, drawP95: 9.1);
    CommandResult slowMachine = Compare(slowBase, slowCandidate, "--budget", budgetPath);
    Require(slowMachine.ExitCode == 0, "compare ignores absolute machine speed");

    string[] regressed = WriteRuns("regressed", 3, frameP95: 4.0, drawP95: 1.3);
    CommandResult compareFail = Compare(baseline, regressed, "--budget", budgetPath);
    Require(compareFail.ExitCode == 1, "compare regression exit code");
    Require(compareFail.Error.Contains("FAIL draw-cpu-p95-ms") && compareFail.Error.Contains("+30.0%"), "compare failed metric");
    Require(compareFail.Error.Contains("PERFORMANCE COMPARE FAIL") && compareFail.Error.Contains("ACTION |"), "compare action");

    CommandResult tolerant = Compare(baseline, regressed, "--max-regression", "35");
    Require(tolerant.ExitCode == 0, "compare tolerance option");

    // Median of runs absorbs one outlier on either side.
    string[] outlier = WriteRuns("outlier", 3, frameP95: 4.0, drawP95: 1.0, lastDrawP95: 3.0);
    Require(Compare(baseline, outlier).ExitCode == 0, "compare median absorbs outlier");

    // Bimodal driver state: rounds run in a fast (1 ms) or slow (3 ms) state shared by both
    // members of a pair. Side medians would differ (1 vs 3, +200%); paired rounds do not.
    string[] bimodalBase = WriteRuns("bimodal-base", 5, frameP95: 4.0, drawP95: 1.0, drawPerRun: new[] { 1.0, 1.0, 1.0, 3.0, 3.0 });
    string[] bimodalCand = WriteRuns("bimodal-cand", 5, frameP95: 4.0, drawP95: 1.0, drawPerRun: new[] { 1.0, 3.0, 1.0, 3.0, 3.0 });
    Require(Compare(bimodalBase, bimodalCand).ExitCode == 0, "compare pairs rounds across driver states");
    string[] bimodalSlower = WriteRuns("bimodal-slow", 5, frameP95: 4.0, drawP95: 1.0, drawPerRun: new[] { 1.3, 1.3, 1.3, 3.9, 3.9 });
    Require(Compare(bimodalBase, bimodalSlower).ExitCode == 1, "compare detects a regression across driver states");

    Require(Compare(baseline, equal[..2]).ExitCode == 2, "compare rejects unpaired report counts");

    // Tiny absolute deltas are below the noise floor even when the percentage is large.
    string[] tinyBase = WriteRuns("tiny-base", 3, frameP95: 4.0, drawP95: 1.0, postP95: 0.05);
    string[] tinyCand = WriteRuns("tiny-cand", 3, frameP95: 4.0, drawP95: 1.0, postP95: 0.08);
    Require(Compare(tinyBase, tinyCand).ExitCode == 0, "compare minimum delta floor");
    Require(Compare(tinyBase, tinyCand, "--min-delta-ms", "0").ExitCode == 1, "compare floor option");

    string[] otherMachine = WriteRuns("other", 3, frameP95: 4.0, drawP95: 1.0, adapter: "Other GPU");
    CommandResult mixed = Compare(baseline, otherMachine);
    Require(mixed.ExitCode == 1 && mixed.Error.Contains("different environments"), "compare rejects mixed machines");

    string[] heavy = WriteRuns("heavy", 3, frameP95: 4.0, drawP95: 1.0, drawCalls: 650);
    CommandResult structural = Compare(baseline, heavy, "--budget", budgetPath);
    Require(structural.ExitCode == 1 && structural.Error.Contains("FAIL draw-calls-max"), "compare structural limit");

    CommandResult single = Compare(baseline[..1], equal[..1]);
    Require(single.ExitCode == 0 && single.Output.Contains("WARN runs"), "compare few-runs warning");

    CommandResult compareJson = Run(new[] { "--format", "json", "performance", "compare", "--baseline" }
        .Concat(baseline).Append("--candidate").Concat(regressed).ToArray());
    using (JsonDocument compareDocument = JsonDocument.Parse(compareJson.Output))
    {
        Require(compareJson.ExitCode == 1 && string.IsNullOrEmpty(compareJson.Error), "compare JSON exit/stderr");
        Require(compareDocument.RootElement.GetProperty("summary").GetString()!
            .StartsWith("PERFORMANCE COMPARE FAIL"), "compare JSON summary");
    }

    Require(Run("performance", "compare", "--baseline", baseline[0]).ExitCode == 2, "compare usage error");
    Require(Run("performance", "compare", "--baseline", baseline[0], "--candidate", equal[0],
        "--max-regression", "abc").ExitCode == 2, "compare invalid tolerance");

    Console.WriteLine("Performance compare PASS | paired median | machine-independent | bimodal states | tolerance | outlier | noise floor | mixed machines | structural | JSON | usage");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
}

string[] WriteRuns(string name, int count, double frameP95, double drawP95, string adapter = "Contract GPU",
    double postP95 = 0.05, long drawCalls = 450, double? lastDrawP95 = null, double[]? drawPerRun = null)
{
    string[] paths = new string[count];
    for (int index = 0; index < count; index++)
    {
        paths[index] = Path.Combine(root, $"{name}-{index}.json");
        double draw = drawPerRun is not null ? drawPerRun[index]
            : index == count - 1 && lastDrawP95 is double outlierDraw ? outlierDraw : drawP95;
        WriteReport(paths[index], frameP95, adapter, draw, postP95, drawCalls);
    }
    return paths;
}

CommandResult Compare(string[] baselineRuns, string[] candidateRuns, params string[] options) =>
    Run(new[] { "performance", "compare", "--baseline" }.Concat(baselineRuns)
        .Append("--candidate").Concat(candidateRuns).Concat(options).ToArray());

void WriteReport(string path, double frameP95, string adapter, double drawP95 = 1, double postP95 = 0.05,
    long drawCalls = 450)
{
    object timing(double p95) => new { average = p95 * 0.8, p50 = p95 * 0.75, p95, maximum = p95 * 1.2 };
    object count(long maximum) => new { average = maximum * 0.95, maximum };
    var report = new
    {
        format = "nova3d.performance-report", version = 1, scene = "contract-scene",
        width = 1280, height = 720, warmupFrames = 180, sampleFrames = 240,
        backend = "DesktopGL", graphicsAdapter = adapter, graphicsProfile = "HiDef",
        multiSampleCount = 0, operatingSystem = "Contract OS", processArchitecture = "X64",
        metrics = new
        {
            frameIntervalMilliseconds = timing(frameP95), updateCpuMilliseconds = timing(2),
            drawCpuMilliseconds = timing(drawP95), shadowCpuMilliseconds = timing(0.2),
            worldCpuMilliseconds = timing(0.8), postCpuMilliseconds = timing(postP95),
            drawCalls = count(drawCalls), triangles = count(62000), shadowTriangles = count(255000),
            shadowDrawCalls = count(20), instances = count(12000), visibleChunks = count(420),
            candidates = count(11500)
        }
    };
    File.WriteAllText(path, JsonSerializer.Serialize(report));
}

void WriteBudget(string path, double frameLimit, string adapter)
{
    var budget = new
    {
        format = "nova3d.performance-budget", version = 1, scene = "contract-scene", minimumSampleFrames = 240,
        referenceEnvironment = new { width = 1280, height = 720, backend = "DesktopGL", graphicsAdapter = adapter, graphicsProfile = "HiDef", multiSampleCount = 0 },
        limits = new
        {
            frameIntervalP95Milliseconds = frameLimit, updateCpuP95Milliseconds = 3.0,
            drawCpuP95Milliseconds = 1.5, shadowCpuP95Milliseconds = 0.3,
            worldCpuP95Milliseconds = 1.2, postCpuP95Milliseconds = 0.1,
            drawCallsMaximum = 500, trianglesMaximum = 70000, shadowTrianglesMaximum = 280000,
            shadowDrawCallsMaximum = 24, candidatesMaximum = 12000
        }
    };
    File.WriteAllText(path, JsonSerializer.Serialize(budget));
}

CommandResult Run(params string[] args)
{
    using StringWriter output = new();
    using StringWriter error = new();
    int exitCode = Nova3DCli.Run(args, output, error);
    return new CommandResult(exitCode, output.ToString(), error.ToString());
}

static void Require(bool condition, string evidence)
{
    if (!condition) throw new InvalidOperationException($"Performance contract failed: {evidence}.");
}

internal sealed record CommandResult(int ExitCode, string Output, string Error);
