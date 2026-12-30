using System.Xml.Linq;

namespace BuildTool;

internal sealed record ManagedSelection(string Name, string Type, SourceSelection Selection)
{
	public string ProjectPath => Path.Combine(Selection.Root, "Engine", "Intermediate", "Managed", Name, Name + ".csproj");

	public IEnumerable<ManagedProject> Scan()
	{
		string extension = Type == "projects" ? ".csproj" : ".cs";
		var paths = Selection.Scan(Name, extension);
		if (paths.Length == 0) throw new InvalidDataException($"Project.yaml: no {extension} files selected for '{Name}'.");
		if (Type == "projects")
		{
			foreach (string path in paths) yield return new ManagedProject(Name, path);
		}
		else yield return new ManagedProject("Managed", ProjectPath, Type, paths);
	}
}

internal sealed record ManagedProject(string Folder, string FilePath, string? Type = null, string[]? Sources = null)
{
	// Existing SDK projects own their Compile items. Only loose sources need a generated project.
	public void Write(BuildManifest manifest, string platform)
	{
		if (Sources == null) return;
		string directory = Path.GetDirectoryName(FilePath)!;
		Directory.CreateDirectory(directory);
		var project = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"),
			new XElement("PropertyGroup",
				new XElement("OutputType", Type == "console" ? "Exe" : "Library"),
				new XElement("TargetFramework", "net10.0"),
				new XElement("Platforms", platform),
				new XElement("PlatformTarget", platform),
				new XElement("EnableDefaultCompileItems", false),
				new XElement("ImplicitUsings", "enable"),
				new XElement("AppendTargetFrameworkToOutputPath", false),
				new XElement("OutputPath", Path.GetRelativePath(directory, Path.Combine(manifest.Root, "Engine", "Binaries", "$(Configuration)"))),
				new XElement("TreatWarningsAsErrors", manifest.WarningsAsErrors),
				new XElement("WarningLevel", manifest.WarningLevel)),
			new XElement("ItemGroup", Sources.Select(file => new XElement("Compile",
				new XAttribute("Include", Path.GetRelativePath(directory, file))))));
		foreach (string configuration in new[] { "Debug", "Release" })
			project.Add(new XElement("PropertyGroup", new XAttribute("Condition", $"'$(Configuration)'=='{configuration}'"),
				new XElement("Optimize", manifest.Optimization(configuration) != "/Od")));
		project.Save(FilePath);
	}
}
