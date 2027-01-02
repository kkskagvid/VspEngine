using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VspEngine.Assets;
using VspEngine.Serialization;

namespace VspEngine.Rendering;

/// <summary>Project graphics settings, pipeline assets and compiled pipeline scripts.</summary>
public static class PipelineFiles
{
	private static readonly Dictionary<string, Type> scripts = new(StringComparer.Ordinal)
	{
		[typeof(DefaultRenderPipeline).FullName!] = typeof(DefaultRenderPipeline)
	};
	private static string projectRoot = Application.ExecutableDirectory;
	private static string assetDirectory = Path.Combine(projectRoot, "Assets");
	internal static string SettingsPath => Path.Combine(projectRoot, "Project", "Graphics.yaml");
	private static string DirectoryPath => Path.Combine(assetDirectory, "Rendering");

	public static void OpenProject(string root, string assets, string gameAssembly)
	{
		projectRoot = Path.GetFullPath(root);
		assetDirectory = Path.GetFullPath(assets, projectRoot);
		scripts.Clear();
		scripts.Add(typeof(DefaultRenderPipeline).FullName!, typeof(DefaultRenderPipeline));
		string assemblyPath = Path.GetFullPath(gameAssembly, Application.ExecutableDirectory);
		foreach (var type in NativeBridge.ProjectTypes<RenderPipeline>(assemblyPath))
			if (type.IsVisible && !scripts.TryAdd(type.FullName!, type))
				Debug.LogWarning($"Duplicate pipeline script '{type.FullName}' ignored.");
		RenderPipelineManager.RequestReload();
	}

	public static IEnumerable<string> Scripts => scripts.Keys.Order(StringComparer.Ordinal);

	internal static bool ValidName(string name) => name.Length > 0 &&
		name.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.')
		&& !name.StartsWith('.') && !name.EndsWith('.');

	public static IEnumerable<string> Available() => Directory.Exists(DirectoryPath)
		? Directory.EnumerateFiles(DirectoryPath, "*.yaml").Select(p => Path.GetFileNameWithoutExtension(p))
			.Where(ValidName).OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
		: Array.Empty<string>();

	public static string AssetPath(string name)
	{
		if (!ValidName(name)) throw new InvalidDataException($"Invalid pipeline name '{name}'.");
		return Path.Combine(DirectoryPath, name + ".yaml");
	}

	internal static string SkyboxPath(string path) =>
		MaterialAsset.ResolvePath(path.StartsWith("Library/Materials/", StringComparison.Ordinal) ? projectRoot : assetDirectory, path);

	internal static string ReadSelection()
	{
		if (!File.Exists(SettingsPath)) return "Default";
		if (!YamlReader.TryParse(File.ReadAllText(SettingsPath), out var root, out string error))
			throw new InvalidDataException(error);
		string path = root.GetMember("renderPipeline")?.GetString() ?? "";
		string name = Path.GetFileNameWithoutExtension(path);
		if (path != $"Rendering/{name}.yaml" || !ValidName(name))
			throw new InvalidDataException($"Invalid renderPipeline asset path '{path}'.");
		return name;
	}

	internal static RenderPipeline Create(RenderPipelineAsset asset)
	{
		if (!scripts.TryGetValue(asset.Script, out var type))
			throw new InvalidDataException($"Unknown RenderPipeline script '{asset.Script}'.");
		return (RenderPipeline)Activator.CreateInstance(type)!;
	}

	public static void Validate(RenderPipelineAsset asset)
	{
		using var script = Create(asset);
		foreach (var pass in script.GetPasses(asset)) MeshPassCompiler.Resolve(pass);
		if (asset.Skybox != null) SkyboxRenderer.Validate(MaterialAsset.Load(SkyboxPath(asset.Skybox)));
	}

	public static void Select(string name)
	{
		Validate(RenderPipelineAsset.Parse(File.ReadAllText(AssetPath(name))));
		var settings = YamlValue.NewMapping().Set("renderPipeline", YamlValue.NewString($"Rendering/{name}.yaml"));
		UAssets.WriteAtomic(SettingsPath, UAssets.Utf8.GetBytes(YamlWriter.ToYaml(settings)));
		RenderPipelineManager.RequestReload();
	}
}
