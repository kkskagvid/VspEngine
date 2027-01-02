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

		Copy(Path.Combine(context.Library, "ShaderLibrary"), "ShaderLibrary");
		Copy(Path.Combine(context.Library, "Materials"), Path.Combine("Library", "Materials"));
		Copy(Path.Combine(context.Library, "Config"), "Config");
		string compilerConfig = Path.Combine(context.Library, "Config", "hlslcc.yaml");
		if (File.Exists(compilerConfig)) File.Copy(compilerConfig, Path.Combine(context.RunDirectory, "hlslcc.yaml"), true);
		Copy(context.Assets, "Assets");
		foreach (string folder in new[] { "Config", "Locales", "Ui" })
			Copy(Path.Combine(context.Assets, "Resource", folder), folder);
		Copy(Path.Combine(context.Project?.SourceRootDirectory ?? Path.Combine(root, "Assembly"), "Project"), "Project");
	}
}
