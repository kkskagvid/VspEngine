namespace BuildTool;

internal sealed class RuntimeStager : IStagingStep
{
	public void Stage(BuildContext context)
	{
		if (context.Root is not { } root) return;
		void Copy(string source, string destination)
		{
			if (Directory.Exists(source))
				DirectoryCopier.CopyTree(source, Path.Combine(context.RunDirectory, destination), context.Log);
		}

		var resources = Path.Combine(root, "Engine", "Resources");
		Copy(Path.Combine(resources, "Shaders", "Builtin"), "Builtin");
		string compilerConfig = Path.Combine(resources, "hlslcc.yaml");
		if (File.Exists(compilerConfig)) File.Copy(compilerConfig, Path.Combine(context.RunDirectory, "hlslcc.yaml"), true);
		foreach (string folder in new[] { "Resource", "Config", "Locales" })
			Copy(Path.Combine(resources, folder), folder);
		Copy(context.Assets, "Assets");
		foreach (string folder in new[] { "Config", "Locales", "Ui" })
			Copy(Path.Combine(context.Assets, "Resource", folder), folder);
		Copy(Path.Combine(context.Project?.SourceRootDirectory ?? Path.Combine(root, "Assembly"), "Project"), "Project");
	}
}
