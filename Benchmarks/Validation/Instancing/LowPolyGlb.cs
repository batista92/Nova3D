using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Nova3D.Benchmarks.Validation.Instancing;

/// <summary>Flat-shaded triangle mesh with glTF counter-clockwise front faces.</summary>
internal sealed class LowPolyMesh
{
    private readonly List<Vector3> _positions = new();
    private readonly List<Vector3> _normals = new();

    public IReadOnlyList<Vector3> Positions => _positions;
    public IReadOnlyList<Vector3> Normals => _normals;
    public int TriangleCount => _positions.Count / 3;

    public LowPolyMesh Triangle(Vector3 a, Vector3 b, Vector3 c)
    {
        var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        _positions.Add(a); _positions.Add(b); _positions.Add(c);
        _normals.Add(normal); _normals.Add(normal); _normals.Add(normal);
        return this;
    }

    public LowPolyMesh Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => Triangle(a, b, c).Triangle(a, c, d);

    /// <summary>Axis-aligned box from <paramref name="min"/> to <paramref name="max"/>.</summary>
    public static LowPolyMesh Box(Vector3 min, Vector3 max)
    {
        var mesh = new LowPolyMesh();
        Vector3 P(float x, float y, float z) => new(x == 0 ? min.X : max.X, y == 0 ? min.Y : max.Y, z == 0 ? min.Z : max.Z);
        mesh.Quad(P(0, 0, 1), P(1, 0, 1), P(1, 1, 1), P(0, 1, 1)); // +Z
        mesh.Quad(P(1, 0, 0), P(0, 0, 0), P(0, 1, 0), P(1, 1, 0)); // -Z
        mesh.Quad(P(1, 0, 1), P(1, 0, 0), P(1, 1, 0), P(1, 1, 1)); // +X
        mesh.Quad(P(0, 0, 0), P(0, 0, 1), P(0, 1, 1), P(0, 1, 0)); // -X
        mesh.Quad(P(0, 1, 1), P(1, 1, 1), P(1, 1, 0), P(0, 1, 0)); // +Y
        mesh.Quad(P(0, 0, 0), P(1, 0, 0), P(1, 0, 1), P(0, 0, 1)); // -Y
        return mesh;
    }

    /// <summary>Square pyramid on y = <paramref name="baseY"/> with its apex above the center.</summary>
    public static LowPolyMesh Pyramid(float halfExtent, float baseY, float apexY)
    {
        var mesh = new LowPolyMesh();
        var apex = new Vector3(0f, apexY, 0f);
        var a = new Vector3(-halfExtent, baseY, halfExtent);
        var b = new Vector3(halfExtent, baseY, halfExtent);
        var c = new Vector3(halfExtent, baseY, -halfExtent);
        var d = new Vector3(-halfExtent, baseY, -halfExtent);
        mesh.Triangle(a, b, apex).Triangle(b, c, apex).Triangle(c, d, apex).Triangle(d, a, apex);
        mesh.Quad(d, c, b, a);
        return mesh;
    }

    /// <summary>Prism with <paramref name="sides"/> faces; a zero top radius makes a cone.</summary>
    public static LowPolyMesh Prism(int sides, float bottomRadius, float topRadius, float bottomY, float topY)
    {
        var mesh = new LowPolyMesh();
        var bottomCenter = new Vector3(0f, bottomY, 0f);
        var topCenter = new Vector3(0f, topY, 0f);
        for (var side = 0; side < sides; side++)
        {
            var angle0 = MathHelper.TwoPi * side / sides;
            var angle1 = MathHelper.TwoPi * (side + 1) / sides;
            var direction0 = new Vector3(MathF.Cos(angle0), 0f, -MathF.Sin(angle0));
            var direction1 = new Vector3(MathF.Cos(angle1), 0f, -MathF.Sin(angle1));
            var b0 = bottomCenter + direction0 * bottomRadius;
            var b1 = bottomCenter + direction1 * bottomRadius;
            if (topRadius > 0f)
            {
                var t0 = topCenter + direction0 * topRadius;
                var t1 = topCenter + direction1 * topRadius;
                mesh.Quad(b0, b1, t1, t0);
                mesh.Triangle(topCenter, t0, t1);
            }
            else
            {
                mesh.Triangle(b0, b1, topCenter);
            }
            mesh.Triangle(bottomCenter, b1, b0);
        }
        return mesh;
    }

    /// <summary>Octahedron centred on <paramref name="center"/>.</summary>
    public static LowPolyMesh Octahedron(Vector3 center, Vector3 radius)
    {
        var mesh = new LowPolyMesh();
        var top = center + new Vector3(0f, radius.Y, 0f);
        var bottom = center - new Vector3(0f, radius.Y, 0f);
        Vector3[] ring =
        {
            center + new Vector3(radius.X, 0f, 0f), center + new Vector3(0f, 0f, -radius.Z),
            center - new Vector3(radius.X, 0f, 0f), center + new Vector3(0f, 0f, radius.Z)
        };
        for (var index = 0; index < 4; index++)
        {
            var a = ring[index];
            var b = ring[(index + 1) % 4];
            mesh.Triangle(a, b, top);
            mesh.Triangle(b, a, bottom);
        }
        return mesh;
    }
}

internal sealed record LowPolyMaterial(string Name, Vector4 BaseColor, float Metallic, float Roughness,
    bool DoubleSided = false);

internal sealed record LowPolyNode(string Name, LowPolyMesh Mesh, int Material, Vector3 Translation,
    Quaternion Rotation, Vector3 Scale);

/// <summary>Writes small deterministic GLB fixtures (no textures) for instancing coverage.</summary>
internal static class LowPolyGlbWriter
{
    public static void Write(string path, IReadOnlyList<LowPolyMaterial> materials, IReadOnlyList<LowPolyNode> nodes)
    {
        using var binary = new MemoryStream();
        var views = new List<object>();
        var accessors = new List<object>();
        var meshes = new List<object>();
        foreach (var node in nodes)
        {
            var mesh = node.Mesh;
            var count = mesh.Positions.Count;
            var positionAccessor = AddVec3(binary, views, accessors, mesh.Positions, withBounds: true);
            var normalAccessor = AddVec3(binary, views, accessors, mesh.Normals, withBounds: false);
            var texCoords = new float[count * 2];
            for (var index = 0; index < count; index++)
            {
                texCoords[index * 2] = mesh.Positions[index].X;
                texCoords[index * 2 + 1] = mesh.Positions[index].Z;
            }
            var texCoordAccessor = AddAccessor(binary, views, accessors, FloatBytes(texCoords), 5126, count, "VEC2", 34962, null, null);
            var indices = new byte[count * 2];
            for (var index = 0; index < count; index++) BitConverter.TryWriteBytes(indices.AsSpan(index * 2), (ushort)index);
            var indexAccessor = AddAccessor(binary, views, accessors, indices, 5123, count, "SCALAR", 34963, null, null);
            meshes.Add(new
            {
                name = node.Name,
                primitives = new[]
                {
                    new
                    {
                        attributes = new Dictionary<string, int>
                        {
                            ["POSITION"] = positionAccessor,
                            ["NORMAL"] = normalAccessor,
                            ["TEXCOORD_0"] = texCoordAccessor
                        },
                        indices = indexAccessor,
                        material = node.Material
                    }
                }
            });
        }
        Align(binary);

        var root = new Dictionary<string, object>
        {
            ["asset"] = new { version = "2.0", generator = "Nova3D instancing fixture" },
            ["buffers"] = new[] { new { byteLength = checked((int)binary.Length) } },
            ["bufferViews"] = views,
            ["accessors"] = accessors,
            ["materials"] = materials.Select(material => new
            {
                name = material.Name,
                pbrMetallicRoughness = new
                {
                    baseColorFactor = new[] { material.BaseColor.X, material.BaseColor.Y, material.BaseColor.Z, material.BaseColor.W },
                    metallicFactor = material.Metallic,
                    roughnessFactor = material.Roughness
                },
                doubleSided = material.DoubleSided
            }).ToArray(),
            ["meshes"] = meshes,
            ["nodes"] = nodes.Select((node, index) => new
            {
                name = node.Name,
                mesh = index,
                translation = new[] { node.Translation.X, node.Translation.Y, node.Translation.Z },
                rotation = new[] { node.Rotation.X, node.Rotation.Y, node.Rotation.Z, node.Rotation.W },
                scale = new[] { node.Scale.X, node.Scale.Y, node.Scale.Z }
            }).ToArray(),
            ["scenes"] = new[] { new { nodes = Enumerable.Range(0, nodes.Count).ToArray() } },
            ["scene"] = 0
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(root);
        var jsonLength = Align4(json.Length);
        var binaryLength = Align4(checked((int)binary.Length));
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write(0x46546C67u);
        writer.Write(2u);
        writer.Write(checked((uint)(12 + 8 + jsonLength + 8 + binaryLength)));
        writer.Write(checked((uint)jsonLength));
        writer.Write(0x4E4F534Au);
        writer.Write(json);
        for (var i = json.Length; i < jsonLength; i++) writer.Write((byte)' ');
        writer.Write(checked((uint)binaryLength));
        writer.Write(0x004E4942u);
        writer.Write(binary.ToArray());
        for (var i = binary.Length; i < binaryLength; i++) writer.Write((byte)0);
    }

    private static int AddVec3(MemoryStream binary, List<object> views, List<object> accessors,
        IReadOnlyList<Vector3> values, bool withBounds)
    {
        var floats = new float[values.Count * 3];
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var index = 0; index < values.Count; index++)
        {
            floats[index * 3] = values[index].X;
            floats[index * 3 + 1] = values[index].Y;
            floats[index * 3 + 2] = values[index].Z;
            min = Vector3.Min(min, values[index]);
            max = Vector3.Max(max, values[index]);
        }
        return AddAccessor(binary, views, accessors, FloatBytes(floats), 5126, values.Count, "VEC3", 34962,
            withBounds ? new[] { min.X, min.Y, min.Z } : null, withBounds ? new[] { max.X, max.Y, max.Z } : null);
    }

    private static int AddAccessor(MemoryStream binary, List<object> views, List<object> accessors, byte[] bytes,
        int componentType, int count, string type, int target, float[]? min, float[]? max)
    {
        Align(binary);
        var offset = checked((int)binary.Position);
        binary.Write(bytes);
        var view = views.Count;
        views.Add(new { buffer = 0, byteOffset = offset, byteLength = bytes.Length, target });
        var accessor = new Dictionary<string, object>
        {
            ["bufferView"] = view,
            ["componentType"] = componentType,
            ["count"] = count,
            ["type"] = type
        };
        if (min is not null) accessor["min"] = min;
        if (max is not null) accessor["max"] = max;
        accessors.Add(accessor);
        return accessors.Count - 1;
    }

    private static byte[] FloatBytes(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static void Align(MemoryStream stream)
    {
        while ((stream.Position & 3) != 0) stream.WriteByte(0);
    }

    private static int Align4(int value) => checked((value + 3) & ~3);
}

/// <summary>Temporary fixture folder under the system temp path, removed on dispose.</summary>
internal sealed class InstancingFixtureDirectory : IDisposable
{
    private const string Prefix = "nova3d-instancing-";

    public InstancingFixtureDirectory()
    {
        Root = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Root, "Models"));
    }

    /// <summary>Assets root; models are written below <c>Models/</c>.</summary>
    public string Root { get; }

    public string ModelPath(string fileName) => Path.Combine(Root, "Models", fileName);

    public void Dispose()
    {
        if (!Directory.Exists(Root)) return;
        var full = Path.GetFullPath(Root);
        var temporary = Path.GetFullPath(Path.GetTempPath());
        if (!full.StartsWith(temporary, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetFileName(full).StartsWith(Prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to remove an unexpected fixture directory.");
        Directory.Delete(full, recursive: true);
    }
}
