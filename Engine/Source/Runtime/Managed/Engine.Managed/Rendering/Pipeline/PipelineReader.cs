using System;
using System.IO;
using VspEngine.Serialization;
using VspEngine.Assets;

namespace VspEngine.Rendering;

internal static class PipelineReader
{
	public static RenderPipelineAsset Parse(string yaml)
	{
		if (!YamlReader.TryParse(yaml, out var root, out string error)) throw new InvalidDataException(error);
		CheckKeys(root, "script", "skybox", "clearColor", "shadowResolution", "shadowDistance", "bloomIntensity", "bloomThreshold");
		string script = Required(root, "script");
		string? skybox = root.GetMember("skybox") switch
		{
			null => MaterialAsset.DefaultSkybox,
			{ IsScalar: true, ScalarType: YamlScalarType.Null } => null,
			_ => Required(root, "skybox")
		};
		if (skybox != null) MaterialAsset.ValidatePath(skybox);
		var color = RenderPipelineAsset.Default.ClearColor;
		if (root.GetMember("clearColor") is { } clear)
		{
			var v = MaterialAsset.ReadVector(clear, "clearColor");
			for (int i = 0; i < 4; i++)
				if (v[i] < 0 || v[i] > 1) throw new InvalidDataException("Expected clearColor channels in [0, 1].");
			color = new Color(v.X, v.Y, v.Z, v.W);
		}
		int resolution = Integer(root, "shadowResolution", 0, 0, 4096);
		if (resolution != 0 && (resolution < 128 || (resolution & (resolution - 1)) != 0))
			throw new InvalidDataException("shadowResolution must be zero or a power of two from 128 to 4096.");
		return new(script, skybox, color, resolution, Number(root, "shadowDistance", 24, 0.01f, 10000),
			Number(root, "bloomIntensity", 0, 0, 8), Number(root, "bloomThreshold", 0.62f, 0, 16));
	}

	private static void CheckKeys(YamlValue mapping, params string[] keys)
	{
		if (!mapping.IsMapping) throw new InvalidDataException("Expected a mapping.");
		foreach (var pair in mapping.Members)
			if (Array.IndexOf(keys, pair.Key) < 0) throw new InvalidDataException($"Unknown pipeline field '{pair.Key}'.");
	}

	private static string Required(YamlValue item, string key) =>
		item.GetMember(key) is { IsScalar: true, ScalarType: YamlScalarType.String } value && !string.IsNullOrWhiteSpace(value.Scalar)
			? value.Scalar : throw new InvalidDataException($"Missing '{key}'.");

	private static int Integer(YamlValue item, string key, int fallback, int min, int max)
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return value.TryGetInteger(out int n) && n >= min && n <= max
			? n : throw new InvalidDataException($"Expected '{key}' between {min} and {max}.");
	}

	private static float Number(YamlValue item, string key, float fallback, float min = 0, float max = 1)
	{
		if (item.GetMember(key) is not { } value) return fallback;
		return value.TryGetNumber(out float n) && float.IsFinite(n) && n >= min && n <= max
			? n : throw new InvalidDataException($"Expected '{key}' between {min} and {max}.");
	}
}
