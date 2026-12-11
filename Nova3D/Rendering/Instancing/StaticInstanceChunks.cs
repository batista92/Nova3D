using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Instancing;

/// <summary>
/// Groups static instance bounding spheres into square XZ chunks and culls them
/// against a frustum: a chunk outside the frustum is skipped, a chunk fully
/// inside is accepted without per-instance tests, and only intersecting chunks
/// test each sphere. Instances are stored chunk-contiguous, so the output is a
/// list of positions in <see cref="Order"/>. Culling never allocates.
/// </summary>
internal sealed class StaticInstanceChunks
{
    private readonly BoundingSphere[] _spheres;
    private readonly int[] _chunkStarts;
    private readonly int[] _chunkCounts;
    private readonly BoundingBox[] _chunkBounds;

    public StaticInstanceChunks(IReadOnlyList<BoundingSphere> spheres, float chunkSize)
    {
        ArgumentNullException.ThrowIfNull(spheres);
        if (spheres.Count == 0) throw new ArgumentException("At least one instance is required.", nameof(spheres));
        if (!float.IsFinite(chunkSize) || chunkSize <= 0f) throw new ArgumentOutOfRangeException(nameof(chunkSize));
        ChunkSize = chunkSize;

        var groups = new SortedDictionary<(int X, int Z), List<int>>();
        for (var index = 0; index < spheres.Count; index++)
        {
            var center = spheres[index].Center;
            var key = ((int)MathF.Floor(center.X / chunkSize), (int)MathF.Floor(center.Z / chunkSize));
            if (!groups.TryGetValue(key, out var members)) groups.Add(key, members = new List<int>());
            members.Add(index);
        }

        Order = new int[spheres.Count];
        _spheres = new BoundingSphere[spheres.Count];
        _chunkStarts = new int[groups.Count];
        _chunkCounts = new int[groups.Count];
        _chunkBounds = new BoundingBox[groups.Count];
        var position = 0;
        var chunk = 0;
        var minimum = new Vector3(float.MaxValue);
        var maximum = new Vector3(float.MinValue);
        foreach (var members in groups.Values)
        {
            _chunkStarts[chunk] = position;
            _chunkCounts[chunk] = members.Count;
            var chunkMinimum = new Vector3(float.MaxValue);
            var chunkMaximum = new Vector3(float.MinValue);
            foreach (var index in members)
            {
                var sphere = spheres[index];
                Order[position] = index;
                _spheres[position++] = sphere;
                var radius = new Vector3(sphere.Radius);
                chunkMinimum = Vector3.Min(chunkMinimum, sphere.Center - radius);
                chunkMaximum = Vector3.Max(chunkMaximum, sphere.Center + radius);
            }
            _chunkBounds[chunk++] = new BoundingBox(chunkMinimum, chunkMaximum);
            minimum = Vector3.Min(minimum, chunkMinimum);
            maximum = Vector3.Max(maximum, chunkMaximum);
        }
        Bounds = new BoundingBox(minimum, maximum);
    }

    public float ChunkSize { get; }
    public int Count => _spheres.Length;
    public int ChunkCount => _chunkStarts.Length;

    /// <summary>Source instance index stored at each chunk-contiguous position.</summary>
    public int[] Order { get; }

    /// <summary>Union of every instance sphere's bounding box.</summary>
    public BoundingBox Bounds { get; }

    /// <summary>Chunks that were not disjoint in the last <see cref="Cull"/>.</summary>
    public int LastVisibleChunks { get; private set; }

    /// <summary>Instances tested individually in the last <see cref="Cull"/>.</summary>
    public int LastSphereTests { get; private set; }

    /// <summary>
    /// Writes the chunk-contiguous positions of potentially visible instances to
    /// <paramref name="visiblePositions"/> and returns their count.
    /// </summary>
    public int Cull(BoundingFrustum frustum, int[] visiblePositions)
    {
        ArgumentNullException.ThrowIfNull(frustum);
        ArgumentNullException.ThrowIfNull(visiblePositions);
        if (visiblePositions.Length < _spheres.Length)
            throw new ArgumentException("The output must hold every instance.", nameof(visiblePositions));

        LastVisibleChunks = 0;
        LastSphereTests = 0;
        var count = 0;
        var bounds = Bounds;
        frustum.Contains(ref bounds, out ContainmentType all);
        if (all == ContainmentType.Disjoint) return 0;
        for (var chunk = 0; chunk < _chunkStarts.Length; chunk++)
        {
            var start = _chunkStarts[chunk];
            var end = start + _chunkCounts[chunk];
            ContainmentType containment;
            if (all == ContainmentType.Contains)
            {
                containment = ContainmentType.Contains;
            }
            else
            {
                var chunkBounds = _chunkBounds[chunk];
                frustum.Contains(ref chunkBounds, out containment);
            }
            if (containment == ContainmentType.Disjoint) continue;
            LastVisibleChunks++;
            if (containment == ContainmentType.Contains)
            {
                for (var position = start; position < end; position++) visiblePositions[count++] = position;
                continue;
            }

            LastSphereTests += end - start;
            for (var position = start; position < end; position++)
            {
                var sphere = _spheres[position];
                frustum.Intersects(ref sphere, out bool intersects);
                if (intersects) visiblePositions[count++] = position;
            }
        }
        return count;
    }
}
