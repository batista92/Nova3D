using Microsoft.Xna.Framework;
using Nova3D.Rendering;
using Nova3D.Rendering.Instancing;
using Nova3D.Rendering.Shadows;

// Headless regressions for the CPU halves of CSM fitting (F12), static glTF
// instancing culling (F14), particles (F1, F20) and atmosphere (F8, F17-F19). GPU behaviour is covered by
// the gltf-instanced-csm and particles-effects visual captures.

var checks = 0;

// F12: the allocation-free fitter must reproduce the 0.4.1 algorithm exactly,
// so existing shadow baselines cannot move.
var cameras = new[]
{
    new Camera3D { Position = new Vector3(0f, 60.6f, 35f), Direction = Vector3.Normalize(new Vector3(0f, -60.6f, -35f)), NearPlane = 38.5f, FarPlane = 112f, FieldOfView = MathHelper.ToRadians(35f) },
    new Camera3D { Position = new Vector3(120f, 18f, -40f), Direction = Vector3.Normalize(new Vector3(-0.7f, -0.2f, 0.6f)), NearPlane = 0.5f, FarPlane = 3200f },
    new Camera3D { Position = new Vector3(0f, 24f, 30f), Direction = Vector3.Normalize(new Vector3(0f, -24f, -30f)), NearPlane = 1f, FarPlane = 120f }
};
var lightDirections = new[]
{
    Vector3.Normalize(new Vector3(-0.4f, -1f, -0.3f)),
    Vector3.Normalize(new Vector3(-0.85f, -0.7f, -0.45f))
};
var fitter = new CascadeFrustumFitter();
foreach (var camera in cameras)
foreach (var light in lightDirections)
foreach (var resolution in new[] { 1024, 2048, 4096 })
{
    camera.SetAspectRatio(16f / 9f);
    fitter.Fit(camera, light, resolution, 0.76f, 0.88f, 600f);
    var expected = ReferenceFit(camera, light, resolution, 0.76f, 0.88f, 600f);
    for (var cascade = 0; cascade < CascadedShadowMap.CascadeCount; cascade++)
    {
        Require(fitter.LightViewProjections[cascade] == expected.LightViewProjections[cascade], $"cascade {cascade} matrix");
        Require(fitter.Splits[cascade] == expected.Splits[cascade], $"cascade {cascade} split");
        Require(fitter.BlendStarts[cascade] == expected.BlendStarts[cascade], $"cascade {cascade} blend start");
    }
    Require(fitter.DebugMaxXY == expected.MaxXY && fitter.DebugMinZ == expected.MinZ && fitter.DebugMaxZ == expected.MaxZ,
        "debug coverage values");
    checks++;
}

var moving = cameras[0];
for (var frame = 0; frame < 16; frame++) fitter.Fit(moving, lightDirections[0], 2048, 0.5f, 0.88f, 600f);
var before = GC.GetAllocatedBytesForCurrentThread();
for (var frame = 0; frame < 2000; frame++)
{
    moving.Position += new Vector3(0f, 0f, -0.1f);
    fitter.Fit(moving, lightDirections[frame & 1], 2048, 0.5f, 0.88f, 600f);
}
var fitAllocation = GC.GetAllocatedBytesForCurrentThread() - before;
Require(fitAllocation == 0, $"CSM fit allocated {fitAllocation} B over 2000 frames");
checks++;

// F14: chunked culling must accept exactly the spheres a brute-force frustum
// test accepts, for camera and orthographic light frusta, without allocating.
var random = new Random(9127);
var spheres = new BoundingSphere[5000];
for (var index = 0; index < spheres.Length; index++)
    spheres[index] = new BoundingSphere(new Vector3(
        (float)(random.NextDouble() * 2 - 1) * 60f, (float)random.NextDouble() * 4f,
        (float)(random.NextDouble() * 2 - 1) * 1200f), 0.5f + (float)random.NextDouble() * 4f);
var chunks = new StaticInstanceChunks(spheres, 48f);
Require(chunks.Count == spheres.Length, "chunk instance count");
Require(chunks.ChunkCount > 1 && chunks.ChunkCount < spheres.Length, "chunk grouping");
Require(chunks.Order.Distinct().Count() == spheres.Length, "chunk order is a permutation");
var visible = new int[spheres.Length];
var frusta = new List<BoundingFrustum>();
for (var index = 0; index < 120; index++)
{
    var target = new Vector3(0f, 0f, (float)(random.NextDouble() * 2 - 1) * 1100f);
    var eye = target + new Vector3((float)(random.NextDouble() * 2 - 1) * 40f, 20f + (float)random.NextDouble() * 60f, 35f);
    frusta.Add(new BoundingFrustum(Matrix.CreateLookAt(eye, target, Vector3.Up) *
        Matrix.CreatePerspectiveFieldOfView(MathHelper.ToRadians(35f + index % 30), 16f / 9f, 1f, 150f + index * 4f)));
    var light = Vector3.Normalize(new Vector3(-0.4f, -1f, -0.3f));
    frusta.Add(new BoundingFrustum(Matrix.CreateLookAt(target - light * 5000f, target, Vector3.Up) *
        Matrix.CreateOrthographic(30f + index, 30f + index, 4000f, 5600f)));
}
frusta.Add(new BoundingFrustum(Matrix.CreateLookAt(new Vector3(0f, 50f, 3000f), new Vector3(0f, 50f, 4000f), Vector3.Up) *
    Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, 16f / 9f, 1f, 500f)));
frusta.Add(new BoundingFrustum(Matrix.CreateLookAt(new Vector3(0f, 5000f, 0f), Vector3.Zero, Vector3.Forward) *
    Matrix.CreateOrthographic(4000f, 4000f, 1f, 10000f)));
var anyPartial = false;
var anyEmpty = false;
foreach (var frustum in frusta)
{
    var count = chunks.Cull(frustum, visible);
    var accepted = new HashSet<int>();
    for (var index = 0; index < count; index++) Require(accepted.Add(chunks.Order[visible[index]]), "duplicate instance");
    for (var index = 0; index < spheres.Length; index++)
        Require(accepted.Contains(index) == frustum.Intersects(spheres[index]), $"instance {index} culling mismatch");
    anyPartial |= count > 0 && count < spheres.Length;
    anyEmpty |= count == 0;
}
Require(anyPartial && anyEmpty, "frusta cover partial and empty results");
Require(chunks.Cull(frusta[^1], visible) == spheres.Length && chunks.LastSphereTests == 0,
    "a frustum containing every chunk accepts them without sphere tests");
checks++;

foreach (var frustum in frusta) chunks.Cull(frustum, visible);
before = GC.GetAllocatedBytesForCurrentThread();
for (var repeat = 0; repeat < 10; repeat++)
    foreach (var frustum in frusta)
    {
        frustum.Matrix = frustum.Matrix;
        chunks.Cull(frustum, visible);
    }
var cullAllocation = GC.GetAllocatedBytesForCurrentThread() - before;
Require(cullAllocation == 0, $"chunk culling allocated {cullAllocation} B");
checks++;

ExpectThrows<ArgumentException>(() => new StaticInstanceChunks(Array.Empty<BoundingSphere>(), 32f), "empty instances");
ExpectThrows<ArgumentOutOfRangeException>(() => new StaticInstanceChunks(spheres, 0f), "zero chunk size");
ExpectThrows<ArgumentOutOfRangeException>(() => new StaticInstanceChunks(spheres, float.NaN), "NaN chunk size");
ExpectThrows<ArgumentException>(() => chunks.Cull(frusta[0], new int[10]), "short output");
checks++;

// F1/F20: particle emission, simulation, gather/sort and the overlay intensity cap.
var particleSummary = ParticleContracts.Run();
checks++;

// F8/F17/F18/F19: scene fog, colour grading, sky-gradient IBL baking and water parameters.
var atmosphereSummary = AtmosphereContracts.Run();
checks++;

Console.WriteLine($"RENDERING CONTRACT PASS | checks {checks} | CSM fit 0 B/2000 frames, bit-identical to 0.4.1 | " +
                  $"chunk cull {spheres.Length} spheres x {frusta.Count} frusta, {chunks.ChunkCount} chunks, 0 B | " +
                  particleSummary + " | " + atmosphereSummary);
return 0;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("Rendering contract failed: " + message);
}

static void ExpectThrows<T>(Action action, string message) where T : Exception
{
    try
    {
        action();
    }
    catch (T)
    {
        return;
    }
    throw new InvalidOperationException("Rendering contract failed: expected " + typeof(T).Name + " for " + message);
}

// The CascadedShadowMap.Update body shipped in 0.4.1, kept verbatim (allocations included)
// as the reference for bit-identical cascade matrices.
static (Matrix[] LightViewProjections, float[] Splits, float[] BlendStarts, float MaxXY, float MinZ, float MaxZ) ReferenceFit(
    Camera3D camera, Vector3 lightDirection, int resolution, float splitLambda, float blendStart, float depthPadding)
{
    const int CascadeCount = 4;
    var lightViewProjections = new Matrix[CascadeCount];
    var splits = new float[CascadeCount];
    var blendStarts = new float[CascadeCount];
    var near = camera.NearPlane;
    var far = camera.FarPlane;
    for (var i = 1; i <= CascadeCount; i++)
    {
        var ratio = i / (float)CascadeCount;
        splits[i - 1] = MathHelper.Lerp(near + (far - near) * ratio,
            near * MathF.Pow(far / near, ratio), splitLambda);
    }

    var cameraCorners = camera.Frustum.GetCorners();
    var debugMaxXY = 0f;
    var debugMinZ = float.MaxValue;
    var debugMaxZ = float.MinValue;
    var previous = near;
    for (var cascade = 0; cascade < CascadeCount; cascade++)
    {
        var split = splits[cascade];
        blendStarts[cascade] = MathHelper.Lerp(previous, split, blendStart);
        var nearAmount = (previous - near) / (far - near);
        var farAmount = (split - near) / (far - near);
        var corners = new Vector3[8];
        for (var corner = 0; corner < 4; corner++)
        {
            corners[corner] = Vector3.Lerp(cameraCorners[corner], cameraCorners[corner + 4], nearAmount);
            corners[corner + 4] = Vector3.Lerp(cameraCorners[corner], cameraCorners[corner + 4], farAmount);
        }

        var center = Vector3.Zero;
        foreach (var corner in corners) center += corner;
        center /= 8f;
        var lightRight = Vector3.Normalize(Vector3.Cross(Vector3.Up, lightDirection));
        var lightUp = Vector3.Normalize(Vector3.Cross(lightDirection, lightRight));
        var lightView = Matrix.CreateLookAt(center - lightDirection * 5000f, center, lightUp);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var corner in corners)
        {
            var lightSpace = Vector3.Transform(corner, lightView);
            min = Vector3.Min(min, lightSpace);
            max = Vector3.Max(max, lightSpace);
        }

        var extent = MathF.Ceiling(MathF.Max(max.X - min.X, max.Y - min.Y) * 8f) / 16f;
        var texel = extent * 2f / resolution;
        var centerX = MathF.Round(((min.X + max.X) * 0.5f) / texel) * texel;
        var centerY = MathF.Round(((min.Y + max.Y) * 0.5f) / texel) * texel;
        var nearPlane = MathF.Max(1f, -max.Z - depthPadding);
        var farPlane = -min.Z + depthPadding;
        var lightProjection = Matrix.CreateOrthographicOffCenter(
            centerX - extent, centerX + extent, centerY - extent, centerY + extent,
            nearPlane, farPlane);
        lightViewProjections[cascade] = lightView * lightProjection;

        foreach (var corner in corners)
        {
            var clip = Vector4.Transform(new Vector4(corner, 1f), lightViewProjections[cascade]);
            var inverseW = 1f / clip.W;
            debugMaxXY = MathF.Max(debugMaxXY,
                MathF.Max(MathF.Abs(clip.X * inverseW), MathF.Abs(clip.Y * inverseW)));
            debugMinZ = MathF.Min(debugMinZ, clip.Z * inverseW);
            debugMaxZ = MathF.Max(debugMaxZ, clip.Z * inverseW);
        }
        previous = split;
    }
    return (lightViewProjections, splits, blendStarts, debugMaxXY, debugMinZ, debugMaxZ);
}
