using Microsoft.Xna.Framework.Graphics;

namespace Nova3D.World.Terrain;

public sealed record TerrainLayer(string ShaderName, Texture2D AlbedoHeight,
    Texture2D NormalAoRoughness);

/// <summary>Named terrain textures; texture ownership remains with the asset source.</summary>
public sealed class TerrainLayerSet
{
    private readonly TerrainLayer[] _layers;

    public TerrainLayerSet(IEnumerable<TerrainLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        _layers = layers.ToArray();
        if (_layers.Length == 0) throw new ArgumentException("At least one terrain layer is required.", nameof(layers));
        if (_layers.Any(layer => string.IsNullOrWhiteSpace(layer.ShaderName)))
            throw new ArgumentException("Every terrain layer requires a shader name.", nameof(layers));
        if (_layers.Select(layer => layer.ShaderName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != _layers.Length)
            throw new ArgumentException("Terrain layer shader names must be unique.", nameof(layers));
        // Parameter names are built once: composing them per Apply allocated
        // two strings per layer every frame.
        _albedoNames = _layers.Select(layer => layer.ShaderName + "AlbedoHeight").ToArray();
        _surfaceNames = _layers.Select(layer => layer.ShaderName + "NormalAoRoughness").ToArray();
    }

    private readonly string[] _albedoNames;
    private readonly string[] _surfaceNames;

    public IReadOnlyList<TerrainLayer> Layers => _layers;

    /// <summary>Binds every layer's textures; allocates nothing.</summary>
    public void Apply(Effect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        for (var i = 0; i < _layers.Length; i++)
        {
            var layer = _layers[i];
            var albedo = effect.Parameters[_albedoNames[i]] ??
                throw new InvalidOperationException($"Shader is missing '{_albedoNames[i]}'.");
            var surface = effect.Parameters[_surfaceNames[i]] ??
                throw new InvalidOperationException($"Shader is missing '{_surfaceNames[i]}'.");
            albedo.SetValue(layer.AlbedoHeight);
            surface.SetValue(layer.NormalAoRoughness);
        }
    }
}
