using Microsoft.Xna.Framework;
using Nova3D.UI.Gum;

// CPU-only contract for the UI canvas policy. No window, GraphicsDevice or Gum service.
var reference = new Point(1920, 1080);
(int W, int H)[] windows =
{
    (1920, 1080), (1280, 720), (960, 540), (3840, 2160), (2560, 1080),
    (1024, 768), (800, 600), (1080, 1920), (3440, 1440), (1, 1)
};

// Fit: whole reference always visible; uniform zoom; canvas exactly covers the window.
foreach ((int w, int h) in windows)
{
    GumUiCanvasLayout fit = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, w, h, reference);
    Require(fit.CanvasWidth >= reference.X - 0.01f && fit.CanvasHeight >= reference.Y - 0.01f,
        $"Fit keeps the {reference} design area inside {w}x{h} (canvas {fit.CanvasWidth}x{fit.CanvasHeight})");
    Require(Near(fit.CanvasWidth * fit.Zoom, w) && Near(fit.CanvasHeight * fit.Zoom, h),
        $"Fit canvas covers the {w}x{h} back buffer");
    Require(Near(fit.Zoom, MathF.Min(w / 1920f, h / 1080f)), $"Fit zoom is the limiting ratio at {w}x{h}");
}

// Same window always yields the same layout: no dependence on startup size or history.
GumUiCanvasLayout first = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1920, 1080, reference);
GumUiCanvasLayout afterOthers = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1920, 1080, reference);
Require(first == afterOthers && Near(first.Zoom, 1f), "Fit at the reference resolution is 1:1");
Require(Near(GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1280, 720, reference).Zoom, 2f / 3f),
    "Fit scales 1080p-authored UI down at 720p");
Require(Near(GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 3840, 2160, reference).Zoom, 2f),
    "Fit scales 1080p-authored UI up at 4K");

// Ultrawide and portrait extend the free axis instead of cropping the design area.
GumUiCanvasLayout ultrawide = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 2560, 1080, reference);
Require(Near(ultrawide.CanvasWidth, 2560f) && Near(ultrawide.CanvasHeight, 1080f), "Fit 21:9 widens canvas");
GumUiCanvasLayout fourThree = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1024, 768, reference);
Require(Near(fourThree.CanvasWidth, 1920f) && Near(fourThree.CanvasHeight, 1440f), "Fit 4:3 heightens canvas");

// ZoomHeight/ZoomWidth with a reference: dominant axis exact, other axis follows aspect.
GumUiCanvasLayout zoomHeight = GumUiCanvasLayout.Compute(GumUiScalingMode.ZoomHeight, 1024, 768, reference);
Require(Near(zoomHeight.CanvasHeight, 1080f) && zoomHeight.CanvasWidth < 1920f,
    "ZoomHeight keeps height and may crop width on 4:3 (documented difference from Fit)");
GumUiCanvasLayout zoomWidth = GumUiCanvasLayout.Compute(GumUiScalingMode.ZoomWidth, 2560, 1080, reference);
Require(Near(zoomWidth.CanvasWidth, 1920f) && zoomWidth.CanvasHeight < 1080f,
    "ZoomWidth keeps width and may crop height on 21:9");

// Expand never scales; DefaultZoom multiplies every policy.
GumUiCanvasLayout expand = GumUiCanvasLayout.Compute(GumUiScalingMode.Expand, 2560, 1440, reference);
Require(Near(expand.Zoom, 1f) && Near(expand.CanvasWidth, 2560f), "Expand is 1 canvas unit per pixel");
GumUiCanvasLayout zoomed = GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1920, 1080, reference, defaultZoom: 1.25f);
Require(Near(zoomed.Zoom, 1.25f) && Near(zoomed.CanvasWidth, 1536f), "DefaultZoom multiplies the fitted zoom");

// Invalid inputs fail explicitly.
Expect<ArgumentOutOfRangeException>(() => GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 0, 720, reference), "zero width");
Expect<ArgumentOutOfRangeException>(() => GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1280, 720, Point.Zero), "zero reference");
Expect<ArgumentOutOfRangeException>(() => GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1280, 720, reference, float.NaN), "NaN zoom");
Expect<ArgumentOutOfRangeException>(() => GumUiCanvasLayout.Compute((GumUiScalingMode)42, 1280, 720, reference), "unknown mode");

// Public option defaults that the template and docs rely on.
Require(GumUiHostOptions.DefaultReferenceResolution == reference, "default reference is 1920x1080");
var defaults = new GumUiHostOptions();
Require(defaults.EnableRuntimeFonts && defaults.CrispScaledText, "runtime fonts and crisp text default on");
Require(defaults.ScalingMode == GumUiScalingMode.Expand && defaults.ReferenceResolution is null,
    "existing hosts keep Expand unless they opt into Fit");

// Allocation-free policy evaluation (it runs on every resize).
long before = GC.GetAllocatedBytesForCurrentThread();
float checksum = 0f;
for (int i = 0; i < 10_000; i++)
    checksum += GumUiCanvasLayout.Compute(GumUiScalingMode.Fit, 1000 + i % 900, 700 + i % 300, reference).Zoom;
long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
Require(allocated == 0 && checksum > 0f, $"canvas policy allocates 0 B (measured {allocated} B)");

Console.WriteLine($"UI canvas PASS | Fit/ZoomHeight/ZoomWidth/Expand | {windows.Length} window sizes | 0 B/compute");

static bool Near(float a, float b) => MathF.Abs(a - b) <= 0.01f * MathF.Max(1f, MathF.Abs(b));

static void Require(bool condition, string evidence)
{
    if (!condition) throw new InvalidOperationException($"UI regression failed: {evidence}.");
}

static void Expect<T>(Action action, string evidence) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}: {evidence}.");
}
