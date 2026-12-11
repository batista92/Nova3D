using System.Globalization;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Particles;

/// <summary>
/// Reads a <see cref="ParticleEffectDescription"/> from the small
/// <c>nova3d.particle-effect</c> version 1 JSON format documented in
/// <c>Docs/particles.md</c>. Unknown properties are rejected. Load at startup or
/// on hot reload, not per frame.
/// </summary>
public static class ParticleEffectJson
{
    public const string FormatName = "nova3d.particle-effect";
    public const int CurrentVersion = 1;

    private static readonly JsonDocumentOptions Options = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static ParticleEffectDescription Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path), path);
    }

    /// <summary>Parses and validates one effect. <paramref name="source"/> names the input in errors.</summary>
    public static ParticleEffectDescription Parse(string json, string source = "particle effect")
    {
        ArgumentNullException.ThrowIfNull(json);
        // Accept a UTF-8 byte order mark left in the string by some editors.
        if (json.Length > 0 && json[0] == '﻿') json = json[1..];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"{source}: invalid JSON: {exception.Message}", exception);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Error(source, "$", "must be an object");
            var format = root.TryGetProperty("format", out var formatElement) ? formatElement.GetString() : null;
            if (format != FormatName) throw Error(source, "format", $"must be \"{FormatName}\"");
            if (!root.TryGetProperty("version", out var versionElement) ||
                versionElement.ValueKind != JsonValueKind.Number || versionElement.GetInt32() != CurrentVersion)
                throw Error(source, "version", $"must be {CurrentVersion}");

            var description = new ParticleEffectDescription();
            foreach (var property in root.EnumerateObject())
            {
                var value = property.Value;
                var name = property.Name;
                switch (name)
                {
                    case "format":
                    case "version":
                        break;
                    case "name": description.Name = String(value, source, name); break;
                    case "lifetime": description.Lifetime = Range(value, source, name); break;
                    case "emissionRate": description.EmissionRate = Number(value, source, name); break;
                    case "burstCount": description.BurstCount = Integer(value, source, name); break;
                    case "emissionShape": description.EmissionShape = Enum<ParticleEmissionShape>(value, source, name); break;
                    case "shapeSize": description.ShapeSize = Vector(value, source, name); break;
                    case "direction": description.Direction = Vector(value, source, name); break;
                    case "spreadDegrees": description.SpreadDegrees = Number(value, source, name); break;
                    case "speed": description.Speed = Range(value, source, name); break;
                    case "inheritVelocity": description.InheritVelocity = Number(value, source, name); break;
                    case "gravity": description.Gravity = Vector(value, source, name); break;
                    case "drag": description.Drag = Number(value, source, name); break;
                    case "rotationDegrees": description.RotationDegrees = Range(value, source, name); break;
                    case "rotationSpeedDegrees": description.RotationSpeedDegrees = Range(value, source, name); break;
                    case "size": description.Size = Curve(value, source, name); break;
                    case "sizeScale": description.SizeScale = Range(value, source, name); break;
                    case "color": description.Color = Gradient(value, source, name); break;
                    case "renderShape": description.RenderShape = Enum<ParticleRenderShape>(value, source, name); break;
                    case "streakSeconds": description.StreakSeconds = Number(value, source, name); break;
                    case "frameCount": description.FrameCount = Integer(value, source, name); break;
                    case "frameMode": description.FrameMode = Enum<ParticleFrameMode>(value, source, name); break;
                    default: throw Error(source, name, "is not a particle effect property");
                }
            }

            try
            {
                description.Validate();
            }
            catch (ArgumentException exception)
            {
                throw new FormatException($"{source}: {exception.Message}", exception);
            }
            return description;
        }
    }

    private static FormatException Error(string source, string property, string message) =>
        new($"{source}: '{property}' {message}.");

    private static string String(JsonElement value, string source, string name) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Error(source, name, "must be a string");

    private static float Number(JsonElement value, string source, string name) =>
        value.ValueKind == JsonValueKind.Number ? value.GetSingle() : throw Error(source, name, "must be a number");

    private static int Integer(JsonElement value, string source, string name) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var result)
            ? result : throw Error(source, name, "must be an integer");

    private static TEnum Enum<TEnum>(JsonElement value, string source, string name) where TEnum : struct, Enum
    {
        var text = String(value, source, name);
        if (System.Enum.TryParse<TEnum>(text, ignoreCase: true, out var result) && System.Enum.IsDefined(result) &&
            !int.TryParse(text, out _))
            return result;
        throw Error(source, name, $"must be one of {string.Join(", ", System.Enum.GetNames<TEnum>())}");
    }

    /// <summary>A number (constant) or [min, max].</summary>
    private static ParticleRange Range(JsonElement value, string source, string name)
    {
        if (value.ValueKind == JsonValueKind.Number) return value.GetSingle();
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2)
            return new ParticleRange(Number(value[0], source, name), Number(value[1], source, name));
        throw Error(source, name, "must be a number or [min, max]");
    }

    private static Vector3 Vector(JsonElement value, string source, string name)
    {
        if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 3)
            return new Vector3(Number(value[0], source, name), Number(value[1], source, name), Number(value[2], source, name));
        throw Error(source, name, "must be [x, y, z]");
    }

    /// <summary>A number (constant) or [[time, value], ...].</summary>
    private static ParticleCurve Curve(JsonElement value, string source, string name)
    {
        if (value.ValueKind == JsonValueKind.Number) return ParticleCurve.Constant(value.GetSingle());
        if (value.ValueKind != JsonValueKind.Array) throw Error(source, name, "must be a number or [[time, value], ...]");
        var keys = new List<(float, float)>();
        foreach (var key in value.EnumerateArray())
        {
            if (key.ValueKind != JsonValueKind.Array || key.GetArrayLength() != 2)
                throw Error(source, name, "keys must be [time, value]");
            keys.Add((Number(key[0], source, name), Number(key[1], source, name)));
        }
        try
        {
            return new ParticleCurve(keys.ToArray());
        }
        catch (ArgumentException exception)
        {
            throw Error(source, name, exception.Message.TrimEnd('.'));
        }
    }

    /// <summary>A color string (constant) or [[time, color], ...]; colors are "#RRGGBB" or "#RRGGBBAA".</summary>
    private static ParticleGradient Gradient(JsonElement value, string source, string name)
    {
        if (value.ValueKind == JsonValueKind.String) return ParticleGradient.Constant(ParseColor(value, source, name));
        if (value.ValueKind != JsonValueKind.Array) throw Error(source, name, "must be a color or [[time, color], ...]");
        var keys = new List<(float, Color)>();
        foreach (var key in value.EnumerateArray())
        {
            if (key.ValueKind != JsonValueKind.Array || key.GetArrayLength() != 2)
                throw Error(source, name, "keys must be [time, \"#RRGGBBAA\"]");
            keys.Add((Number(key[0], source, name), ParseColor(key[1], source, name)));
        }
        try
        {
            return new ParticleGradient(keys.ToArray());
        }
        catch (ArgumentException exception)
        {
            throw Error(source, name, exception.Message.TrimEnd('.'));
        }
    }

    private static Color ParseColor(JsonElement value, string source, string name)
    {
        var text = String(value, source, name);
        if (text.Length is 7 or 9 && text[0] == '#' &&
            uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var packed))
        {
            if (text.Length == 7) packed = packed << 8 | 0xFF;
            return new Color((int)(packed >> 24), (int)(packed >> 16 & 0xFF), (int)(packed >> 8 & 0xFF), (int)(packed & 0xFF));
        }
        throw Error(source, name, "colors must be \"#RRGGBB\" or \"#RRGGBBAA\"");
    }
}
