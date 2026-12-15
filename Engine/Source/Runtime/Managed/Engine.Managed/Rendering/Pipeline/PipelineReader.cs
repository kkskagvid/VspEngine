using System;
using System.Collections.Generic;
using System.IO;
using VspEngine.Serialization;

namespace VspEngine.Rendering;

internal static class PipelineReader
{
	public static RenderPipelineAsset Parse(string name, string yaml)
	{
		if (!YamlReader.TryParse(yaml, out var root, out string error)) throw new InvalidDataException(error);
		CheckKeys(root, "sky", "shadowResolution", "shadowDistance", "bloomIntensity", "bloomThreshold", "passes");
		if (root.GetMember("passes") is not { IsSequence: true, ItemCount: > 0 and <= 64 } sequence)
			throw new InvalidDataException("Expected 1 to 64 mesh passes.");
		var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var passes = new List<MeshPass>();
		foreach (var item in sequence.Items)
		{
			CheckKeys(item, "name", "shader", "pass", "variant", "cull", "depth", "writeDepth", "blend",
				"metallic", "roughness", "ambient", "bands", "extrusion", "rim", "red", "green", "blue", "alpha", "layer");
			string label = Required(item, "name");
			if (!names.Add(label)) throw new InvalidDataException($"Duplicate pass '{label}'.");
			string shader = Required(item, "shader");
			if (!PipelineFiles.ValidName(shader)) throw new InvalidDataException($"Invalid shader stem '{shader}'.");
			passes.Add(new MeshPass(label, shader, Required(item, "pass"),
				Integer(item, "variant", 0, 0, 65535), Choice(item, "cull", CullMode.Back),
				Choice(item, "depth", CompareOperation.LessOrEqual), Flag(item, "writeDepth", true), Flag(item, "blend", false),
				Number(item, "metallic", 0), Number(item, "roughness", 0.5f, 0.04f), Number(item, "ambient", 0.25f, 0, 4),
				Integer(item, "bands", 3, 2, 16), Number(item, "extrusion", 0), Number(item, "rim", 0, 0, 4),
				Number(item, "red", 1, 0, 8), Number(item, "green", 1, 0, 8), Number(item, "blue", 1, 0, 8),
				Number(item, "alpha", 1), Integer(item, "layer", -1, -1, 31)));
		}
		int resolution = Integer(root, "shadowResolution", 0, 0, 4096);
		if (resolution != 0 && (resolution < 128 || (resolution & (resolution - 1)) != 0))
			throw new InvalidDataException("shadowResolution must be zero or a power of two from 128 to 4096.");
		return new(name, Flag(root, "sky", true), resolution, Number(root, "shadowDistance", 24, 0.01f, 10000),
			Number(root, "bloomIntensity", 0, 0, 8), Number(root, "bloomThreshold", 0.62f, 0, 16), passes.AsReadOnly());
	}

	private static void CheckKeys(YamlValue mapping, params string[] keys)
	{
		if (!mapping.IsMapping) throw new InvalidDataException("Expected a mapping.");
		foreach (var pair in mapping.Members)
			if (Array.IndexOf(keys, pair.Key) < 0) throw new InvalidDataException($"Unknown pipeline field '{pair.Key}'.");
	}

	private static string Required(YamlValue item, string key) =>
		item.GetMember(key) is { IsScalar: true } value && !string.IsNullOrWhiteSpace(value.Scalar)
			? value.Scalar : throw new InvalidDataException($"Missing '{key}'.");

	private static bool Flag(YamlValue item, string key, bool fallback)
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return value.TryGetBoolean(out bool result) ? result : throw new InvalidDataException($"Invalid boolean '{key}'.");
	}

	private static T Choice<T>(YamlValue item, string key, T fallback) where T : struct, Enum
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return Enum.TryParse<T>(value.Scalar, true, out var parsed) && Enum.IsDefined(parsed)
			? parsed : throw new InvalidDataException($"Invalid '{key}' setting.");
	}

	private static int Integer(YamlValue item, string key, int fallback, int min, int max)
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return value.TryGetInteger(out int n) && n >= min && n <= max
			? n : throw new InvalidDataException($"Expected '{key}' between {min} and {max}.");
	}

	private static float Number(YamlValue item, string key, float fallback, float min = 0, float max = 1)
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return value.TryGetNumber(out float n) && n >= min && n <= max
			? n : throw new InvalidDataException($"Expected '{key}' between {min} and {max}.");
	}
}
