using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Nova3D.Production.Assets.Gltf;
using Nova3D.Rendering;
using Nova3D.Rendering.Models;

namespace Nova3D.Production.Scenes.BuiltIns;

/// <summary>
/// Opt-in instancing for static <c>nova3d.model</c> components: groups the given
/// components by shared <see cref="GltfModel"/> and <see cref="SceneModelComponent.CastsShadows"/>
/// and creates one <see cref="InstancedGltfModelBatch"/> per group from their
/// current world transforms.
/// </summary>
/// <remarks>
/// The game chooses which components are static (for example by tag) and must
/// stop drawing those components itself; the set does not change them. It is a
/// snapshot: later changes to a component's transform, visibility or shadow flag
/// are not observed, so rebuild the set instead. Models are shared only when the
/// descriptor loads them through a shared <c>SceneAssetCache&lt;GltfModel&gt;</c>.
/// The set owns its batches and borrows the models: dispose it before the scene
/// instance (and its cache leases). Create, draw and dispose it on the graphics thread.
/// </remarks>
public sealed class SceneModelBatchSet : IDisposable
{
    private readonly InstancedGltfModelBatch[] _batches;
    private readonly SceneModelComponent[] _components;
    private bool _disposed;

    private SceneModelBatchSet(InstancedGltfModelBatch[] batches, SceneModelComponent[] components)
    {
        _batches = batches;
        _components = components;
    }

    /// <summary>Batches in first-appearance order of their model in the input.</summary>
    public IReadOnlyList<InstancedGltfModelBatch> Batches => _batches;

    /// <summary>Every component represented by a batch; the game must not draw these again.</summary>
    public IReadOnlyList<SceneModelComponent> Components => _components;

    /// <summary>
    /// Builds batches from <paramref name="components"/>. Hidden components
    /// (<see cref="SceneModelComponent.Visible"/> false) are skipped and left to the game.
    /// <paramref name="createBatch"/> receives one model and the world transforms
    /// of its placements, for example
    /// <c>(model, transforms) =&gt; new InstancedGltfModelBatch(device, model, transforms, pbr, sun, ibl)</c>.
    /// </summary>
    public static SceneModelBatchSet Create(IEnumerable<SceneModelComponent> components,
        Func<GltfModel, IReadOnlyList<Matrix>, InstancedGltfModelBatch> createBatch)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(createBatch);
        var groups = new List<(GltfModel Model, bool CastsShadows, List<Matrix> Transforms)>();
        var lookup = new Dictionary<(GltfModel, bool), int>(new GroupKeyComparer());
        var batched = new List<SceneModelComponent>();
        foreach (var component in components)
        {
            ArgumentNullException.ThrowIfNull(component, nameof(components));
            if (!component.Visible) continue;
            var key = (component.Model, component.CastsShadows);
            if (!lookup.TryGetValue(key, out var group))
            {
                group = groups.Count;
                lookup.Add(key, group);
                groups.Add((component.Model, component.CastsShadows, new List<Matrix>()));
            }
            groups[group].Transforms.Add(component.Transform);
            batched.Add(component);
        }

        var batches = new List<InstancedGltfModelBatch>(groups.Count);
        try
        {
            foreach (var group in groups)
            {
                var batch = createBatch(group.Model, group.Transforms.ToArray()) ??
                    throw new InvalidOperationException("The batch factory returned null.");
                batches.Add(batch);
                if (!ReferenceEquals(batch.Model, group.Model))
                    throw new InvalidOperationException("The batch factory must use the model it was given.");
                batch.CastsShadows = group.CastsShadows;
            }
        }
        catch
        {
            foreach (var batch in batches) batch.Dispose();
            throw;
        }
        return new SceneModelBatchSet(batches.ToArray(), batched.ToArray());
    }

    public void Draw(RenderContext context)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        for (var index = 0; index < _batches.Length; index++) _batches[index].Draw(context);
    }

    public void DrawShadows(RenderContext context, Effect instancedShadowEffect, Matrix lightViewProjection)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        for (var index = 0; index < _batches.Length; index++)
            _batches[index].DrawShadows(context, instancedShadowEffect, lightViewProjection);
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var batch in _batches) batch.Dispose();
        _disposed = true;
    }

    private sealed class GroupKeyComparer : IEqualityComparer<(GltfModel Model, bool CastsShadows)>
    {
        public bool Equals((GltfModel Model, bool CastsShadows) x, (GltfModel Model, bool CastsShadows) y) =>
            ReferenceEquals(x.Model, y.Model) && x.CastsShadows == y.CastsShadows;

        public int GetHashCode((GltfModel Model, bool CastsShadows) value) =>
            HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value.Model), value.CastsShadows);
    }
}
