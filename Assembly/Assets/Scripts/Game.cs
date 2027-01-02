using System.IO;
using VspEngine;
using VspEngine.Assets;
using VspEngine.Serialization;

namespace Assembly;

public sealed class Game : IGameModule
{
	public void OnGameLoad()
	{
		string config = Application.GetExecutableFilePath("Project/Config.yaml");
		if (!YamlReader.TryParse(File.ReadAllText(config), out var root, out string error))
			throw new InvalidDataException(error);
		string assets = root.GetMember("paths")?.GetMember("assetDirectory")?.GetString()
			?? throw new InvalidDataException("Missing paths.assetDirectory");
		string scene = root.GetMember("project")?.GetMember("defaultScene")?.GetString()
			?? throw new InvalidDataException("Missing project.defaultScene");
		SceneSerializer.AssetDirectory = Path.GetFullPath(assets, Application.ExecutableDirectory);
		VspEngine.Rendering.PipelineFiles.OpenProject(Application.ExecutableDirectory,
			SceneSerializer.AssetDirectory, typeof(Game).Assembly.Location);
		string path = Path.Combine(SceneSerializer.AssetDirectory, scene);
		if (!path.EndsWith(AssetMetaDataFile.FileExtension, System.StringComparison.OrdinalIgnoreCase))
			path = AssetMetaDataFile.GetSidecarPath(path);
		UAssets.Load(path).InstantiateScene(true);
		Debug.Log($"Game loaded {scene} with {Application.GameObjectCount} objects.");
	}

	public void OnGameUnload() { }
}
