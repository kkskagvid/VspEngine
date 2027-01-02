namespace BuildTool;

internal sealed class BinaryStager : IStagingStep
{
	public void Stage(BuildContext context)
	{
		string binaries = context.Binaries;
		string run = context.RunDirectory;
		if (PathUtilities.IsSamePath(binaries, run)) return;

		string[] names = ["Engine.Native", "Engine.Managed", "Engine.Managed.UI", "Engine.Managed.Profiler",
			"Launch_Game", "Launch_Editor", "Editor", "GameAssembly", "HLSLCC", "VspTests", "BuildTool", "AssimpNet", "tbbmalloc", "tbbmalloc_debug", "vulkan-1"];
		foreach (string file in Directory.EnumerateFiles(binaries))
		{
			string name = Path.GetFileName(file);
			if (names.Contains(Path.GetFileNameWithoutExtension(file)) ||
				name is "hlslcc.yaml" or "game.manifest" or "editor.manifest" or "Launch.runtimeconfig.json" or "BuildTool.runtimeconfig.json" or "BuildTool.deps.json")
				File.Copy(file, Path.Combine(run, name), true);
		}
		foreach (string folder in new[] { "runtimes", "Shaders", "ShaderLibrary", "Library", "Config", "Locales", "Ui", "Assets", "Project", "Resource" })
		{
			string from = Path.Combine(binaries, folder);
			if (Directory.Exists(from)) DirectoryCopier.CopyTree(from, Path.Combine(run, folder), context.Log);
		}
	}
}
