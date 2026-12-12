using Nova3D.Benchmarks;

string? captureDirectory = null;
string? performanceReport = null;
string? instancingReport = null;
string? particleReport = null;
VisualBenchmarkScene captureScene = VisualBenchmarkScene.City;
for (int index = 0; index < args.Length; index++)
{
    if (args[index] == "--capture" && index + 1 < args.Length && captureDirectory is null)
    {
        captureDirectory = args[++index];
        continue;
    }

    if (args[index] == "--scene" && index + 1 < args.Length)
    {
        if (!Enum.TryParse(args[++index], ignoreCase: true, out captureScene))
        {
            Console.Error.WriteLine("Unknown scene. Use City, Pbr, Gltf, GltfInstanced, Particles or Atmosphere.");
            return 2;
        }
        continue;
    }

    if (args[index] == "--performance-report" && index + 1 < args.Length && performanceReport is null)
    {
        performanceReport = args[++index];
        continue;
    }

    if (args[index] == "--instancing-benchmark" && index + 1 < args.Length && instancingReport is null)
    {
        instancingReport = args[++index];
        continue;
    }

    if (args[index] == "--particle-benchmark" && index + 1 < args.Length && particleReport is null)
    {
        particleReport = args[++index];
        continue;
    }

    Console.Error.WriteLine("Usage: Nova3D.Benchmarks [--capture OUTPUT_DIRECTORY] [--scene City|Pbr|Gltf|GltfInstanced|Particles|Atmosphere] " +
        "[--performance-report OUTPUT.json] [--instancing-benchmark OUTPUT.json] [--particle-benchmark OUTPUT.json]");
    return 2;
}

int modes = (captureDirectory is null ? 0 : 1) + (performanceReport is null ? 0 : 1) + (instancingReport is null ? 0 : 1) +
    (particleReport is null ? 0 : 1);
if (modes > 1)
{
    Console.Error.WriteLine("--capture, --performance-report, --instancing-benchmark and --particle-benchmark are mutually exclusive.");
    return 2;
}
if (captureDirectory is null && captureScene != VisualBenchmarkScene.City)
{
    Console.Error.WriteLine("--scene is supported only with --capture.");
    return 2;
}

using var game = new Nova3DBenchmarkGame(captureDirectory, captureScene, performanceReport, instancingReport, particleReport);
game.Run();
return game.ExitCode;
