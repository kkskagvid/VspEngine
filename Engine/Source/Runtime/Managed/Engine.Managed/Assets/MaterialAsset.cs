using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine.Rendering;
using VspEngine.Serialization;

namespace VspEngine.Assets;

/// <summary>A shader stem and sparse overrides. Unspecified values come from the compiled shader.</summary>
public sealed class MaterialAsset(string shaderName)
{
	public const string Extension = ".mat";
	public const string DefaultSkybox = "Library/Materials/DefaultSkybox.mat";
	public string ShaderName { get; } = shaderName;
	public Dictionary<string, float> Floats { get; } = new(StringComparer.Ordinal);
	public Dictionary<string, Vector4> Vectors { get; } = new(StringComparer.Ordinal);

	internal static void ValidatePath(string relativePath)
	{
		var parts = relativePath.Split('/', '\\');
		if (Path.IsPathRooted(relativePath) || !relativePath.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
			|| Array.Exists(parts, part =>
				part is "" or "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
			throw new InvalidDataException($"Expected a project-relative material path, got '{relativePath}'.");
	}

	public static string ResolvePath(string directory, string relativePath)
	{
		ValidatePath(relativePath);
		return Path.GetFullPath(relativePath, Path.GetFullPath(directory));
	}

	public static MaterialAsset Load(string path)
	{
		if (!YamlReader.TryParse(File.ReadAllText(path), out var root, out var error)) throw new InvalidDataException(error);
		string shader = root.GetMember("shader")?.GetString() ?? "";
		if (!PipelineFiles.ValidName(shader)) throw new InvalidDataException($"Invalid shader name in '{path}'.");
		foreach (var pair in root.Members)
			if (pair.Key is not ("shader" or "properties")) throw new InvalidDataException($"Unknown material field '{pair.Key}'.");
		var asset = new MaterialAsset(shader);
		if (root.GetMember("properties") is not { } properties) return asset;
		if (!properties.IsMapping) throw new InvalidDataException("Expected a material property mapping.");
		foreach (var (name, value) in properties.Members)
		{
			if (value.IsSequence) asset.Vectors.Add(name, ReadVector(value, name));
			else if (value.TryGetNumber(out var number) && float.IsFinite(number)) asset.Floats.Add(name, number);
			else throw new InvalidDataException($"Invalid material property '{name}'.");
		}
		return asset;
	}

	internal static Vector4 ReadVector(YamlValue value, string name)
	{
		if (value.ItemCount != 4) throw new InvalidDataException($"'{name}' requires four numbers.");
		Vector4 result = default;
		for (int i = 0; i < 4; i++)
		{
			if (!value.Items[i].TryGetNumber(out var number) || !float.IsFinite(number))
				throw new InvalidDataException($"Invalid number in '{name}'.");
			result[i] = number;
		}
		return result;
	}

	internal static YamlValue WriteVector(Vector4 v) => YamlValue.NewSequence()
		.Add(YamlValue.NewNumber(v.X)).Add(YamlValue.NewNumber(v.Y))
		.Add(YamlValue.NewNumber(v.Z)).Add(YamlValue.NewNumber(v.W));

	public string ToYaml()
	{
		var root = YamlValue.NewMapping().Set("shader", YamlValue.NewString(ShaderName));
		var properties = YamlValue.NewMapping();
		foreach (var (key, value) in Floats) properties.Set(key, YamlValue.NewNumber(value));
		foreach (var (key, value) in Vectors) properties.Set(key, WriteVector(value));
		if (properties.MemberCount > 0) root.Set("properties", properties);
		return YamlWriter.ToYaml(root);
	}

	public Shader ResolveShader()
	{
		if (!PipelineFiles.ValidName(ShaderName)) throw new InvalidDataException($"Invalid shader '{ShaderName}'.");
		var shader = Shader.Load(ShaderName) ?? throw new InvalidDataException($"Missing shader '{ShaderName}'.");
		int matched = 0;
		for (int i = 0; i < shader.PropertyCount; i++)
		{
			if (shader.GetProperty(i) is not { } property) continue;
			if (property.Type == ShaderPropertyType.Float && Floats.ContainsKey(property.Name) ||
				property.Type is ShaderPropertyType.Color or ShaderPropertyType.Vector && Vectors.ContainsKey(property.Name))
				matched++;
		}
		if (matched != Floats.Count + Vectors.Count)
			throw new InvalidDataException($"Material properties do not match shader '{ShaderName}'.");
		return shader;
	}

	internal void ApplyProperties(Material material)
	{
		foreach (var (key, value) in Floats)
			if (!material.SetFloat(key, value)) throw new InvalidDataException($"Cannot set float '{key}'.");
		foreach (var (key, value) in Vectors)
			if (!material.SetVector(key, value)) throw new InvalidDataException($"Cannot set vector '{key}'.");
	}

	public Material Instantiate() => Instantiate(ResolveShader());

	internal Material Instantiate(Shader shader)
	{
		var material = Material.Create(shader) ?? throw new InvalidOperationException($"Cannot create material for '{ShaderName}'.");
		try
		{
			ApplyProperties(material);
			return material;
		}
		catch
		{
			material.Destroy();
			throw;
		}
	}
}
