using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>One thing a package ships, and where it lands.</summary>
	public sealed class PackagingEntry
	{
		public PackagingEntry()
		{
		}

		public PackagingEntry(string source, string destination)
		{
			Source = source;
			Destination = destination;
		}

		/// <summary>The file or directory, relative to the RUN directory (or rooted).</summary>
		public string Source { get; set; } = string.Empty;

		/// <summary>Where it lands inside the package, relative to the package directory.</summary>
		public string Destination { get; set; } = string.Empty;
	}

	/// <summary>
	/// A PROJECT AS ITS DESCRIPTOR (<c>Project/Config.yaml</c>) DESCRIBES IT.
	///
	/// The descriptor is the project's own file, not something the build tool
	/// writes: it carries the identity (name, version), where the content lives,
	/// which configuration it is built for, and WHAT A PACKAGE SHIPS. This class
	/// only READS it - the same members, with the same meaning, the editor's
	/// ProjectFile reads - because the editor and the build tool must agree about
	/// what a project is.
	///
	/// THE DOCUMENT IS THE REPOSITORY'S YAML SUBSET (docs/Yaml-Configuration.md):
	/// block mappings and sequences, read by the build tool's own codec so it does
	/// not need the engine. A missing or mistyped member keeps its default rather
	/// than taking the file down: a descriptor may state only what it cares about.
	/// </summary>
	public sealed class ProjectDescriptor
	{
		/// <summary>The directory a run stages a project's configuration in.</summary>
		public const string ProjectDirectoryName = "Project";

		/// <summary>The descriptor's file name inside that directory.</summary>
		public const string ConfigFileName = "Config.yaml";

		public string FilePath { get; private set; } = string.Empty;

		/// <summary>The directory the descriptor's relative source paths are relative to.</summary>
		public string SourceRootDirectory { get; private set; } = string.Empty;

		public string ProjectName { get; private set; } = "Project";

		public string ProjectVersion { get; private set; } = "1.0.0";

		/// <summary>Directory the project's assets live in, relative to the source root.</summary>
		public string AssetDirectory { get; private set; } = "Assets";

		/// <summary>Directory the shader sources live in, relative to the asset directory.</summary>
		public string ShaderSourceDirectory { get; private set; } = "Shaders";

		public string TargetPlatform { get; private set; } = "x64";

		public string TargetConfiguration { get; private set; } = "Debug";

		public bool CompileShadersAtBuild { get; private set; } = true;

		/// <summary>Directory a package is written to, relative to the run directory.</summary>
		public string PackagingOutputDirectory { get; private set; } = string.Empty;

		/// <summary>Directories a package ships whole.</summary>
		public IReadOnlyList<PackagingEntry> PackagingDirectories { get; private set; } = Array.Empty<PackagingEntry>();

		/// <summary>Single files a package ships.</summary>
		public IReadOnlyList<PackagingEntry> PackagingFiles { get; private set; } = Array.Empty<PackagingEntry>();

		/// <summary>Reads a project descriptor. False only when the file cannot be read or is not a mapping.</summary>
		public static bool TryLoad(string filePath, out ProjectDescriptor descriptor, out string errorText)
		{
			descriptor = new ProjectDescriptor();
			errorText = string.Empty;

			if (string.IsNullOrWhiteSpace(filePath))
			{
				errorText = "no project descriptor path was given";
				return false;
			}

			string normalizedPath = PathUtilities.Normalize(filePath);
			string text;
			try
			{
				if (!File.Exists(normalizedPath))
				{
					errorText = "the project descriptor '" + normalizedPath + "' does not exist";
					return false;
				}
				text = File.ReadAllText(normalizedPath);
			}
			catch (Exception exception)
			{
				errorText = "cannot read the project descriptor '" + normalizedPath + "': " + exception.Message;
				return false;
			}

			if (!YamlSubset.TryParse(text, out YamlNode root, out string yamlError))
			{
				errorText = "the project descriptor '" + normalizedPath + "' is not valid YAML: " + yamlError;
				return false;
			}

			if (!root.IsMapping)
			{
				errorText = "the project descriptor '" + normalizedPath + "' is not a YAML mapping";
				return false;
			}

			descriptor.FilePath = normalizedPath;
			string? projectDirectory = Path.GetDirectoryName(normalizedPath);
			string? sourceRoot = string.IsNullOrEmpty(projectDirectory) ? null : Path.GetDirectoryName(projectDirectory);
			descriptor.SourceRootDirectory = string.IsNullOrEmpty(sourceRoot)
				? (projectDirectory ?? string.Empty)
				: PathUtilities.Normalize(sourceRoot);

			YamlNode? project = root.GetMember("project");
			descriptor.ProjectName = ReadString(project, "name", descriptor.ProjectName);
			descriptor.ProjectVersion = ReadString(project, "version", descriptor.ProjectVersion);

			YamlNode? paths = root.GetMember("paths");
			descriptor.AssetDirectory = ReadString(paths, "assetDirectory", descriptor.AssetDirectory);
			descriptor.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", descriptor.ShaderSourceDirectory);

			YamlNode? build = root.GetMember("build");
			descriptor.TargetPlatform = ReadString(build, "targetPlatform", descriptor.TargetPlatform);
			descriptor.TargetConfiguration = ReadString(build, "targetConfiguration", descriptor.TargetConfiguration);
			descriptor.CompileShadersAtBuild = ReadBoolean(build, "compileShadersAtBuild", descriptor.CompileShadersAtBuild);

			YamlNode? packaging = root.GetMember("packaging");
			descriptor.PackagingOutputDirectory = ReadString(packaging, "outputDirectory", descriptor.PackagingOutputDirectory);
			descriptor.PackagingDirectories = ReadPackagingEntries(packaging, "directories");
			descriptor.PackagingFiles = ReadPackagingEntries(packaging, "files");
			return true;
		}

		private static string ReadString(YamlNode? parent, string memberName, string fallback)
		{
			YamlNode? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member != null && member.IsScalar && member.GetString().Length > 0)
			{
				return member.GetString();
			}
			return fallback;
		}

		private static bool ReadBoolean(YamlNode? parent, string memberName, bool fallback)
		{
			YamlNode? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member != null && member.TryGetBoolean(out bool value))
			{
				return value;
			}
			return fallback;
		}

		private static IReadOnlyList<PackagingEntry> ReadPackagingEntries(YamlNode? packaging, string memberName)
		{
			List<PackagingEntry> entries = new List<PackagingEntry>();
			YamlNode? member = packaging != null && packaging.IsMapping ? packaging.GetMember(memberName) : null;
			if (member == null || !member.IsSequence)
			{
				return entries;
			}

			foreach (YamlNode item in member.Items)
			{
				if (!item.IsMapping)
				{
					continue;
				}

				string source = ReadString(item, "source", string.Empty);
				if (source.Length == 0)
				{
					continue;
				}

				string destination = ReadString(item, "destination", source);
				entries.Add(new PackagingEntry(source, destination));
			}
			return entries;
		}
	}
}
