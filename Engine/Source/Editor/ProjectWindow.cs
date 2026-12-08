using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Serialization;
using VspEngine.UI;
using VspEngine.UI.IMGUI;

namespace VspEditor
{
	/// <summary>
	/// HOW THE PROJECT IS BUILT: which platform and configuration its content is
	/// built for, and whether the shaders are compiled as part of a build.
	///
	/// These are members of <c>Project/Config.yaml</c> - the file that replaced the
	/// .vproject - and this class only CARRIES them: nothing here decides what a
	/// build does.
	/// </summary>
	public sealed class ProjectBuildSettings
	{
		/// <summary>Platform the content is built for ("x64").</summary>
		public string TargetPlatform { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.defaultTargetPlatform");

		/// <summary>Configuration the content is built for ("Debug").</summary>
		public string TargetConfiguration { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.defaultTargetConfiguration");

		/// <summary>Whether the shader compiler runs as part of a build.</summary>
		public bool CompileShadersAtBuild { get; set; } =
			EngineConfiguration.GetBool(EngineConfiguration.EditorFileName, "project.compileShadersAtBuild");

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public ProjectBuildSettings Clone() => new ProjectBuildSettings
		{
			TargetPlatform = TargetPlatform,
			TargetConfiguration = TargetConfiguration,
			CompileShadersAtBuild = CompileShadersAtBuild,
		};
	}

	/// <summary>HOW THE PROJECT'S RESOURCES ARE SAVED: the format every resource document is written in.</summary>
	public sealed class ProjectResources
	{
		/// <summary>Format resource documents are saved in ("Json" or "Yaml").</summary>
		public string SaveFormat { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.saveFormat");

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public ProjectResources Clone() => new ProjectResources
		{
			SaveFormat = SaveFormat,
		};
	}

	/// <summary>One thing a build ships, and where it lands.</summary>
	public sealed class PackagingEntry
	{
		public string Source { get; set; } = string.Empty;
		public string Destination { get; set; } = string.Empty;

		public PackagingEntry()
		{
		}

		public PackagingEntry(string source, string destination)
		{
			Source = source;
			Destination = destination;
		}

		public PackagingEntry Clone() => new PackagingEntry(Source, Destination);
	}

	/// <summary>WHAT A BUILD SHIPS AND WHERE IT GOES: a destination, whole directories and single files.</summary>
	public sealed class ProjectPackaging
	{
		/// <summary>Directory the packaged project is written to.</summary>
		public string OutputDirectory { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.packageOutputDirectory");

		/// <summary>Directories copied whole, each into its destination.</summary>
		public List<PackagingEntry> Directories { get; } = new List<PackagingEntry>();

		/// <summary>Single files copied into their destination.</summary>
		public List<PackagingEntry> Files { get; } = new List<PackagingEntry>();

		public ProjectPackaging Clone()
		{
			ProjectPackaging clone = new ProjectPackaging { OutputDirectory = OutputDirectory };
			foreach (PackagingEntry entry in Directories)
			{
				clone.Directories.Add(entry.Clone());
			}
			foreach (PackagingEntry entry in Files)
			{
				clone.Files.Add(entry.Clone());
			}
			return clone;
		}
	}

	/// <summary>
	/// THE CURRENT PROJECT, as <c>Project/Config.yaml</c> describes it.
	///
	/// A project is IDENTITY (what it is), PATHS (where its parts live), BUILD
	/// settings, RESOURCE settings (which format its documents are saved in) and
	/// PACKAGING settings (what a build ships). It is plain data: nothing in this
	/// class touches a file - <see cref="ProjectFile"/> does that.
	///
	/// THE FILE IS THE PROJECT'S CONFIGURATION, NOT A DOCUMENT THE EDITOR WRITES:
	/// it belongs to the project, is staged by the project's build next to its
	/// assets, and the editor only READS it.
	///
	/// Every member has a built-in default, so the file may state only what it cares
	/// about; a member that is missing or mistyped keeps its default and is counted
	/// by the reader.
	/// </summary>
	public sealed class Project
	{
		/// <summary>
		/// The DIRECTORY the project's configuration is staged in, relative to the run
		/// directory. It is a business default of the editor, so it lives in
		/// Resource/editor.yaml ("project.directoryName").
		/// </summary>
		public static readonly string ProjectDirectoryName =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.directoryName");

		/// <summary>The FILE NAME of that configuration (Resource/editor.yaml).</summary>
		public static readonly string ConfigFileName =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.configFileName");

		/// <summary>What every member falls back to.</summary>
		public static readonly Project Defaults = new Project();

		/// <summary>The project of this editor session; the defaults until one is loaded.</summary>
		public static Project Current { get; private set; } = Defaults;

		// THE DEFAULTS ARE CONFIGURATION (Resource/editor.yaml, "project"): what a
		// project calls itself and where its parts live WHEN its own descriptor does
		// not say. The project's file is still the authority; these are the fallbacks
		// the editor ships with.
		/// <summary>Name of the project.</summary>
		public string ProjectName { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.defaultProjectName");

		/// <summary>Version the project calls itself.</summary>
		public string ProjectVersion { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.defaultVersion");

		/// <summary>File name of the game assembly the launcher hosts (empty = whatever the run loads).</summary>
		public string GameAssemblyFileName { get; set; } = string.Empty;

		/// <summary>Asset path of the scene the editor opens, relative to the asset directory.</summary>
		public string DefaultSceneAssetPath { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.defaultSceneAssetPath");

		/// <summary>Directory the shader sources are read from, relative to the asset directory.</summary>
		public string ShaderSourceDirectory { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.shaderSourceDirectory");

		/// <summary>Directory the project's assets live in.</summary>
		public string AssetDirectory { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.assetDirectory");

		/// <summary>Directory the project's managed source lives in.</summary>
		public string SourceDirectory { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.sourceDirectory");

		/// <summary>Directory a built run of the project is written to.</summary>
		public string OutputDirectory { get; set; } =
			EngineConfiguration.GetString(EngineConfiguration.EditorFileName, "project.outputDirectory");

		/// <summary>Which platform and configuration the content is built for.</summary>
		public ProjectBuildSettings Build { get; set; } = new ProjectBuildSettings();

		/// <summary>Which format the project's resource documents are saved in.</summary>
		public ProjectResources Resources { get; set; } = new ProjectResources();

		/// <summary>What a build ships and where it goes.</summary>
		public ProjectPackaging Packaging { get; set; } = new ProjectPackaging();

		/// <summary>The absolute path of the project's file, or empty while it has none.</summary>
		public string FilePath { get; set; } = string.Empty;

		/// <summary>Whether a loaded project states a non-empty identity.</summary>
		public bool IsValid => !string.IsNullOrEmpty(ProjectName);

		/// <summary>The default scene as an absolute path, or empty when there is none.</summary>
		public string GetDefaultScenePath()
		{
			if (string.IsNullOrEmpty(DefaultSceneAssetPath))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(DefaultSceneAssetPath))
			{
				return DefaultSceneAssetPath;
			}
			return Path.Combine(GetAssetDirectoryPath(), DefaultSceneAssetPath);
		}

		/// <summary>The project's asset directory as an absolute path, or empty.</summary>
		public string GetAssetDirectoryPath()
		{
			if (string.IsNullOrEmpty(AssetDirectory))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(AssetDirectory))
			{
				return AssetDirectory;
			}

			// Paths in the project are relative to the RUN directory, exactly like the
			// engine's own path configuration - the project's file sits under it
			// (Project\Config.yaml), so resolving against the file's directory would
			// put "Assets" under "Project".
			string baseDirectory = VspEngine.Application.ExecutableDirectory;
			if (string.IsNullOrEmpty(baseDirectory) && !string.IsNullOrEmpty(FilePath))
			{
				baseDirectory = Path.GetDirectoryName(FilePath) ?? string.Empty;
			}
			return Path.GetFullPath(Path.Combine(baseDirectory, AssetDirectory));
		}

		/// <summary>
		/// The project's SHADER SOURCE directory as an absolute path, or empty. It is
		/// the asset directory plus <see cref="ShaderSourceDirectory"/> - the game's
		/// shaders live under its assets - and a rooted value is taken as it is.
		/// </summary>
		public string GetShaderSourceDirectoryPath()
		{
			if (string.IsNullOrEmpty(ShaderSourceDirectory))
			{
				return string.Empty;
			}
			if (Path.IsPathRooted(ShaderSourceDirectory))
			{
				return ShaderSourceDirectory;
			}

			string assetDirectory = GetAssetDirectoryPath();
			return string.IsNullOrEmpty(assetDirectory)
				? string.Empty
				: Path.GetFullPath(Path.Combine(assetDirectory, ShaderSourceDirectory));
		}

		/// <summary>Publishes a loaded project as the session's <see cref="Current"/>.</summary>
		public static void Publish(Project project) => Current = project ?? Defaults;

		/// <summary>A deep copy, so a caller can edit without touching the original.</summary>
		public Project Clone() => new Project
		{
			ProjectName = ProjectName,
			ProjectVersion = ProjectVersion,
			GameAssemblyFileName = GameAssemblyFileName,
			DefaultSceneAssetPath = DefaultSceneAssetPath,
			ShaderSourceDirectory = ShaderSourceDirectory,
			AssetDirectory = AssetDirectory,
			SourceDirectory = SourceDirectory,
			OutputDirectory = OutputDirectory,
			Build = Build.Clone(),
			Resources = Resources.Clone(),
			Packaging = Packaging.Clone(),
			FilePath = FilePath,
		};
	}

	/// <summary>
	/// FINDS AND READS <c>Project/Config.yaml</c>: the file that describes a project.
	///
	/// THE EDITOR DOES NOT CREATE IT AND DOES NOT WRITE IT: it belongs to the
	/// project, is staged by the project's build next to its assets, and is edited
	/// like any other source file. It is read through the engine's own JSON reader,
	/// so a member that is missing or of the wrong type keeps its built-in default
	/// and is COUNTED, then reported in one summary warning.
	///
	/// Nothing throws: a file failure comes back as a false return with the reason
	/// in <c>errorText</c>.
	/// </summary>
	public static class ProjectFile
	{
		/// <summary>
		/// FINDS the project a run staged: <c>&lt;executable&gt;/Project/Config.yaml</c>
		/// - a directory AND a file name, never an extension to search for.
		/// </summary>
		public static bool TryFindStagedProject(out string filePath, out string errorText)
		{
			filePath = string.Empty;
			errorText = string.Empty;

			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			if (string.IsNullOrEmpty(executableDirectory))
			{
				errorText = "the run does not know its own executable directory";
				return false;
			}

			string projectDirectory = Path.Combine(executableDirectory, Project.ProjectDirectoryName);
			if (!Directory.Exists(projectDirectory))
			{
				errorText = "there is no '" + Project.ProjectDirectoryName + "' directory under '" + executableDirectory + "'";
				return false;
			}

			string candidatePath = Path.Combine(projectDirectory, Project.ConfigFileName);
			if (!File.Exists(candidatePath))
			{
				errorText = "the '" + projectDirectory + "' directory holds no '" + Project.ConfigFileName + "'";
				return false;
			}

			filePath = candidatePath;
			return true;
		}

		/// <summary>The path a project's configuration is looked for at, whether or not it exists.</summary>
		public static string GetStagedProjectPath()
		{
			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			string relativePath = Path.Combine(Project.ProjectDirectoryName, Project.ConfigFileName);
			if (string.IsNullOrEmpty(executableDirectory))
			{
				return relativePath;
			}
			return Path.GetFullPath(Path.Combine(executableDirectory, relativePath));
		}

		/// <summary>
		/// Reads a project file into a fresh project. A missing or malformed member
		/// keeps its default; the count of them is reported once. Returns false only
		/// when the file itself could not be read.
		/// </summary>
		public static bool TryLoad(string filePath, out Project project, out string errorText)
		{
			project = Project.Defaults.Clone();
			errorText = string.Empty;

			if (string.IsNullOrEmpty(filePath))
			{
				errorText = "no project file path was given";
				return false;
			}

			// THE DESCRIPTOR IS THE REPOSITORY'S YAML SUBSET (docs/Yaml-Configuration.md),
			// read through the engine's own managed reader: the editor and the build
			// tool read the same document with the same codec.
			string documentText;
			try
			{
				if (!File.Exists(filePath))
				{
					errorText = "the project file '" + filePath + "' does not exist";
					return false;
				}
				documentText = File.ReadAllText(filePath);
			}
			catch (Exception exception)
			{
				errorText = "the project file '" + filePath + "' could not be read: " + exception.Message;
				return false;
			}

			if (!YamlReader.TryParse(documentText, out YamlValue root, out string yamlError))
			{
				errorText = "the project file '" + filePath + "' is not valid YAML: " + yamlError;
				return false;
			}

			if (!root.IsMapping)
			{
				errorText = "the project file '" + filePath + "' is not a YAML mapping";
				return false;
			}

			int mismatchedMemberCount = 0;

			YamlValue? identity = root.GetMember("project");
			project.ProjectName = ReadString(identity, "name", project.ProjectName, ref mismatchedMemberCount);
			project.ProjectVersion = ReadString(identity, "version", project.ProjectVersion, ref mismatchedMemberCount);
			project.GameAssemblyFileName = ReadString(identity, "gameAssembly", project.GameAssemblyFileName, ref mismatchedMemberCount);
			project.DefaultSceneAssetPath = ReadString(identity, "defaultScene", project.DefaultSceneAssetPath, ref mismatchedMemberCount);

			YamlValue? paths = root.GetMember("paths");
			project.ShaderSourceDirectory = ReadString(paths, "shaderSourceDirectory", project.ShaderSourceDirectory, ref mismatchedMemberCount);
			project.AssetDirectory = ReadString(paths, "assetDirectory", project.AssetDirectory, ref mismatchedMemberCount);
			project.SourceDirectory = ReadString(paths, "sourceDirectory", project.SourceDirectory, ref mismatchedMemberCount);
			project.OutputDirectory = ReadString(paths, "outputDirectory", project.OutputDirectory, ref mismatchedMemberCount);

			YamlValue? build = root.GetMember("build");
			project.Build.TargetPlatform = ReadString(build, "targetPlatform", project.Build.TargetPlatform, ref mismatchedMemberCount);
			project.Build.TargetConfiguration = ReadString(build, "targetConfiguration", project.Build.TargetConfiguration, ref mismatchedMemberCount);
			project.Build.CompileShadersAtBuild = ReadBoolean(build, "compileShadersAtBuild", project.Build.CompileShadersAtBuild, ref mismatchedMemberCount);

			YamlValue? resources = root.GetMember("resources");
			project.Resources.SaveFormat = ReadString(resources, "saveFormat", project.Resources.SaveFormat, ref mismatchedMemberCount);

			YamlValue? packaging = root.GetMember("packaging");
			project.Packaging.OutputDirectory = ReadString(packaging, "outputDirectory", project.Packaging.OutputDirectory, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "directories", project.Packaging.Directories, ref mismatchedMemberCount);
			ReadPackagingEntries(packaging, "files", project.Packaging.Files, ref mismatchedMemberCount);

			project.FilePath = filePath;

			if (mismatchedMemberCount > 0)
			{
				Debug.LogWarning("Editor: " + mismatchedMemberCount + " member(s) of '" + filePath
					+ "' are missing or are not of the type they should be; those keep their built-in default.");
			}

			Debug.Log("Editor: project '" + project.ProjectName + "' v" + project.ProjectVersion
				+ " read from '" + filePath + "' (assembly '" + project.GameAssemblyFileName
				+ "', assets '" + project.AssetDirectory + "', default scene '"
				+ project.DefaultSceneAssetPath + "', built for " + project.Build.TargetConfiguration
				+ "|" + project.Build.TargetPlatform + ", resources saved as "
				+ project.Resources.SaveFormat + ").");
			return true;
		}

		/// <summary>Reads a project file and publishes it as the session's current project.</summary>
		public static bool Load(string filePath)
		{
			if (TryLoad(filePath, out Project project, out string _))
			{
				Project.Publish(project);
				return true;
			}

			Project.Publish(Project.Defaults);
			return false;
		}

		private static void ReadPackagingEntries(YamlValue? parent, string memberName, List<PackagingEntry> target, ref int mismatchedMemberCount)
		{
			YamlValue? array = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (array == null || !array.IsSequence)
			{
				++mismatchedMemberCount;
				return;
			}

			for (int elementIndex = 0; elementIndex < array.ItemCount; ++elementIndex)
			{
				YamlValue? element = array.GetItem(elementIndex);
				if (element == null || !element.IsMapping)
				{
					++mismatchedMemberCount;
					continue;
				}

				string source = element.GetMember("source") is YamlValue sourceMember && sourceMember.IsScalar
					? sourceMember.GetString()
					: string.Empty;
				string destination = element.GetMember("destination") is YamlValue destinationMember && destinationMember.IsScalar
					? destinationMember.GetString()
					: string.Empty;
				if (source.Length == 0)
				{
					++mismatchedMemberCount;
					continue;
				}

				target.Add(new PackagingEntry(source, destination.Length > 0 ? destination : source));
			}
		}

		private static string ReadString(YamlValue? parent, string memberName, string fallback, ref int mismatchedMemberCount)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member == null || !member.IsScalar)
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return member.GetString(fallback);
		}

		private static bool ReadBoolean(YamlValue? parent, string memberName, bool fallback, ref int mismatchedMemberCount)
		{
			YamlValue? member = parent != null && parent.IsMapping ? parent.GetMember(memberName) : null;
			if (member == null || !member.TryGetBoolean(out bool value))
			{
				++mismatchedMemberCount;
				return fallback;
			}
			return value;
		}
	}

	/// <summary>
	/// THE OPERATIONS THAT MAKE THE PROJECT BROWSER AN EDITOR TOOL: list the
	/// project's assets, create one and delete one.
	///
	/// Every operation reports through a bool and an <c>errorText</c>, and each
	/// failure is LOGGED where it is detected. Nothing throws.
	///
	/// THERE IS NO "SAVE PROJECT": the editor does not create or write the project
	/// file, so it has no operation that could generate one.
	/// </summary>
	public static class ProjectAssets
	{
		/// <summary>The absolute asset directory the project names, or empty.</summary>
		public static string AssetDirectoryPath => Project.Current.GetAssetDirectoryPath();

		/// <summary>Lists the project's assets, reading each one's metadata sidecar.</summary>
		public static List<AssetEntry> List(out string errorText) =>
			AssetDatabase.List(AssetDirectoryPath, out errorText);

		/// <summary>
		/// Creates a new asset: an .assets document of the given type plus the
		/// .meta that gives it an identity.
		/// </summary>
		public static bool Create(string assetType, string fileName, out string errorText)
		{
			errorText = string.Empty;
			string assetDirectory = AssetDirectoryPath;
			if (string.IsNullOrEmpty(assetDirectory))
			{
				errorText = "the project does not name an asset directory, so an asset cannot be created";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			string safeType = string.IsNullOrEmpty(assetType) ? "Unknown" : assetType;
			string safeFileName = string.IsNullOrEmpty(fileName) ? safeType + AssetDocumentFile.FileExtension : fileName;

			try
			{
				string assetPath = Path.Combine(assetDirectory, safeFileName);
				if (File.Exists(assetPath))
				{
					errorText = "the asset '" + assetPath + "' already exists";
					Debug.LogError("Editor: " + errorText + ".");
					return false;
				}

				// A SCENE IS CREATED AS A SCENE DOCUMENT. A Scene asset goes through the
				// engine's scene codec, so the file the editor creates is already the
				// versioned document a save writes and a game reads - not a generic empty
				// container that only LOOKS like a scene by its kind.
				if (string.Equals(safeType, SceneAssetCodec.SceneDocumentKind, StringComparison.OrdinalIgnoreCase))
				{
					SceneAssetCodec sceneCodec = new SceneAssetCodec();
					if (!sceneCodec.TryWrite(new SceneRecord(), out string sceneDocumentText, out errorText))
					{
						Debug.LogError("Editor: the new scene asset could not be written: " + errorText + ".");
						return false;
					}
					File.WriteAllText(assetPath, sceneDocumentText);
				}
				else
				{
					AssetDocument document = new AssetDocument { Kind = safeType };
					if (!AssetDocumentFile.Save(assetPath, document, out errorText))
					{
						return false;
					}
				}

				AssetMetaData metadata = AssetMetaData.CreateDefault(safeType);
				metadata.ImporterType = "EditorCreated";
				if (!AssetMetaDataFile.Save(assetPath + AssetMetaDataFile.FileExtension, metadata, out errorText))
				{
					return false;
				}

				Debug.Log("Editor: created the asset '" + safeFileName + "' of type '" + safeType
					+ "' (guid " + metadata.AssetGuid + ").");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot create the asset '" + safeFileName + "': " + exception.Message;
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}
		}

		/// <summary>Deletes an asset and the metadata sidecar that belongs to it.</summary>
		public static bool Delete(string assetFilePath, out string errorText)
		{
			errorText = string.Empty;
			if (string.IsNullOrEmpty(assetFilePath))
			{
				errorText = "no asset path was given";
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}

			try
			{
				bool didDelete = false;
				if (File.Exists(assetFilePath))
				{
					File.Delete(assetFilePath);
					didDelete = true;
				}

				// The canonical sidecar and, if the project predates the .meta
				// rename, the legacy one: an asset's identity never outlives it.
				string metadataPath = assetFilePath + AssetMetaDataFile.FileExtension;
				if (File.Exists(metadataPath))
				{
					File.Delete(metadataPath);
					didDelete = true;
				}

				string legacyMetadataPath = assetFilePath + AssetMetaDataFile.LegacyFileExtension;
				if (!string.Equals(legacyMetadataPath, metadataPath, StringComparison.OrdinalIgnoreCase) &&
					File.Exists(legacyMetadataPath))
				{
					File.Delete(legacyMetadataPath);
					didDelete = true;
				}

				if (!didDelete)
				{
					errorText = "the asset '" + assetFilePath + "' does not exist";
					Debug.LogError("Editor: " + errorText + ".");
					return false;
				}

				Debug.Log("Editor: deleted the asset '" + assetFilePath + "'.");
				return true;
			}
			catch (Exception exception)
			{
				errorText = "cannot delete the asset '" + assetFilePath + "': " + exception.Message;
				Debug.LogError("Editor: " + errorText + ".");
				return false;
			}
		}
	}

	/// <summary>
	/// THE PROJECT BROWSER, AS A WINDOW: the project's assets as a folder list
	/// beside a list of the files in the selected folder, with a search that filters
	/// both, and the create/delete actions a browser needs.
	///
	/// THE DRAWING IS <see cref="OnGUI"/>: the base class draws the window's chrome
	/// and then calls it. The listing is what the DISK says, read on demand: a file
	/// added outside the editor shows up when the browser is refreshed, and nothing
	/// is cached between refreshes.
	///
	/// Nothing throws: an unreadable asset directory is reported once and the window
	/// draws its chrome with no rows.
	/// </summary>
	public sealed class ProjectWindow : EditorDockWindow
	{
		private const int SearchFieldId = 3900;
		private const int FolderRowIdBase = 3600;
		private const int AssetRowIdBase = 3100;
		private const int ActionButtonIdBase = 3000;
		private const int ScrollbarId = 3950;

		// Layout metrics and the asset-type catalog are the editor's configuration
		// (Resource/editor.yaml); the ids stay code.
		private static readonly float ScrollbarWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.projectScrollbarWidth");
		private static readonly float FolderColumnWidth =
			EngineConfiguration.GetFloat(EngineConfiguration.EditorFileName, "metrics.projectFolderColumnWidth");

		private static readonly string[] AssetTypes =
			EngineConfiguration.GetStringArray(EngineConfiguration.EditorFileName, "catalog.assetTypes");

		private readonly List<AssetEntry> assets = new List<AssetEntry>();
		private readonly List<string> folders = new List<string>();
		private readonly List<AssetEntry> visibleAssets = new List<AssetEntry>();
		private readonly List<string> visibleFolders = new List<string>();
		private readonly HashSet<string> collapsedFolders = new HashSet<string>(StringComparer.Ordinal);

		private string searchText = string.Empty;
		private string errorText = string.Empty;
		private bool needsRefresh = true;
		private int selectedAssetIndex = -1;
		private int selectedFolderIndex = -1;
		private int createTypeIndex;
		private float folderScroll;
		private float assetScroll;

		/// <summary>Opens the window at a rectangle. The application places it.</summary>
		public ProjectWindow(string title, UiRect initialBounds)
			: base(title, initialBounds)
		{
			Icon = EditorIcon.Project;
		}

		/// <summary>Rows the project view drew last frame.</summary>
		public int ItemCount { get; private set; }

		/// <summary>Assets the last walk found.</summary>
		public int AssetCount => assets.Count;

		/// <summary>The asset the browser has selected, or null.</summary>
		public AssetEntry? SelectedAsset =>
			selectedAssetIndex >= 0 && selectedAssetIndex < assets.Count ? assets[selectedAssetIndex] : null;

		/// <summary>The last reason the asset walk failed, or empty.</summary>
		public string LastError => errorText;

		/// <summary>Asks the browser to read the disk again on its next draw.</summary>
		public void RequestRefresh() => needsRefresh = true;

		/// <summary>The text the search field holds; empty means "no filtering".</summary>
		public string SearchText
		{
			get => searchText;
			set => searchText = value ?? string.Empty;
		}

		/// <summary>Creates an asset of the type the browser has chosen.</summary>
		public bool CreateSelectedType() =>
			ProjectAssets.Create(AssetTypes[Math.Clamp(createTypeIndex, 0, AssetTypes.Length - 1)], string.Empty, out errorText);

		/// <summary>Deletes the asset the browser has selected.</summary>
		public bool DeleteSelected()
		{
			AssetEntry? selected = SelectedAsset;
			if (selected == null)
			{
				errorText = "no asset is selected";
				Debug.LogError("Editor: the project browser has no asset selected to delete.");
				return false;
			}

			bool didDelete = ProjectAssets.Delete(selected.FilePath, out errorText);
			if (didDelete)
			{
				selectedAssetIndex = -1;
				RequestRefresh();
			}
			return didDelete;
		}

		/// <summary>
		/// WHAT THE WINDOW SHOWS, drawn by the base class once the chrome is done.
		/// </summary>
		protected override void OnGUI()
		{
			ItemCount = 0;
			UiRect content = ContentBounds;
			if (content.Width <= 16.0f || content.Height <= 16.0f)
			{
				return;
			}

			if (needsRefresh)
			{
				Refresh();
			}

			UiRect actionRow = new UiRect(content.Left, content.Top, content.Width, EditorColors.RowHeight);
			DrawActionRow(actionRow);

			UiRect searchRow = new UiRect(content.Left, actionRow.Bottom + 2.0f, content.Width, EditorColors.RowHeight);
			Ui.InputFieldControl(SearchFieldId, searchRow, ref searchText, Font, "Search assets");
			FilterRows();

			UiRect listArea = new UiRect(content.Left, searchRow.Bottom + 2.0f, content.Width, MathF.Max(0.0f, content.Bottom - searchRow.Bottom - 2.0f));
			if (listArea.Height <= 1.0f)
			{
				return;
			}

			float folderWidth = MathF.Min(FolderColumnWidth, MathF.Max(60.0f, listArea.Width * 0.4f));
			UiRect folderArea = new UiRect(listArea.Left, listArea.Top, folderWidth, listArea.Height);
			UiRect assetArea = new UiRect(folderArea.Right + 2.0f, listArea.Top, MathF.Max(20.0f, listArea.Right - folderArea.Right - 2.0f), listArea.Height);

			Ui.Rectangle(folderArea, EditorColors.InputBackground);
			Ui.Rectangle(assetArea, EditorColors.InputBackground);

			DrawFolderList(folderArea);
			DrawAssetList(assetArea);
		}

		/// <summary>The three actions a browser offers: create, delete and refresh.</summary>
		private void DrawActionRow(UiRect row)
		{
			UiRect dropdown = new UiRect(row.Left, row.Top, MathF.Min(110.0f, row.Width * 0.4f), row.Height);
			UiRect createButton = new UiRect(dropdown.Right + 3.0f, row.Top, 54.0f, row.Height);
			UiRect deleteButton = new UiRect(createButton.Right + 3.0f, row.Top, 54.0f, row.Height);
			UiRect refreshButton = new UiRect(deleteButton.Right + 3.0f, row.Top, 62.0f, row.Height);

			Ui.DropdownControl(ActionButtonIdBase, dropdown, AssetTypes, ref createTypeIndex, Font, "Type");
			FieldCountingButton(ActionButtonIdBase + 1, createButton, "Create");
			FieldCountingButton(ActionButtonIdBase + 2, deleteButton, "Delete");
			FieldCountingButton(ActionButtonIdBase + 3, refreshButton, "Refresh");
		}

		/// <summary>A button that also counts as a drawn item, so the report follows the rows.</summary>
		private void FieldCountingButton(int id, UiRect bounds, string label)
		{
			ItemCount++;
			if (!Ui.ButtonControl(id, bounds, label, Font))
			{
				return;
			}

			switch (id - ActionButtonIdBase)
			{
				case 1:
					CreateSelectedType();
					break;
				case 2:
					DeleteSelected();
					break;
				default:
					RequestRefresh();
					break;
			}
		}

		/// <summary>The folders the assets live in, as a list a person clicks.</summary>
		private void DrawFolderList(UiRect area)
		{
			float contentHeight = visibleFolders.Count * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - area.Height);
			if (area.Contains(Ui.FrameInput.MousePosition))
			{
				folderScroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * 3.0f;
			}
			folderScroll = Math.Clamp(folderScroll, 0.0f, maximumScroll);

			for (int folderIndex = 0; folderIndex < visibleFolders.Count; ++folderIndex)
			{
				float rowTop = area.Top - folderScroll + (folderIndex * EditorColors.RowHeight);
				if (rowTop + EditorColors.RowHeight <= area.Top || rowTop >= area.Bottom)
				{
					continue;
				}

				UiRect rowBounds = new UiRect(area.Left, MathF.Max(rowTop, area.Top), area.Width, MathF.Min(rowTop + EditorColors.RowHeight, area.Bottom) - MathF.Max(rowTop, area.Top));
				bool isSelected = folderIndex == selectedFolderIndex;
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				Ui.Label(Font, visibleFolders[folderIndex], new Vector2(rowBounds.Left + 6.0f, rowTop + 3.0f),
					isSelected ? EditorColors.TextBright : EditorColors.Text);
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					selectedFolderIndex = folderIndex;
				}
			}

			if (contentHeight > area.Height + 0.5f)
			{
				UiRect barBounds = new UiRect(area.Right - ScrollbarWidth, area.Top, ScrollbarWidth, area.Height);
				float scrollFraction = maximumScroll > 0.0f ? folderScroll / maximumScroll : 0.0f;
				if (Ui.ScrollbarControl(ScrollbarId, barBounds, ref scrollFraction, area.Height / MathF.Max(1.0f, contentHeight)))
				{
					folderScroll = scrollFraction * maximumScroll;
				}
			}
		}

		/// <summary>The assets of the selected folder, as a list a person clicks.</summary>
		private void DrawAssetList(UiRect area)
		{
			float contentHeight = visibleAssets.Count * EditorColors.RowHeight;
			float maximumScroll = MathF.Max(0.0f, contentHeight - area.Height);
			if (area.Contains(Ui.FrameInput.MousePosition))
			{
				assetScroll -= Ui.FrameInput.ScrollDelta.Y * EditorColors.RowHeight * 3.0f;
			}
			assetScroll = Math.Clamp(assetScroll, 0.0f, maximumScroll);

			for (int assetRowIndex = 0; assetRowIndex < visibleAssets.Count; ++assetRowIndex)
			{
				AssetEntry entry = visibleAssets[assetRowIndex];
				float rowTop = area.Top - assetScroll + (assetRowIndex * EditorColors.RowHeight);
				if (rowTop + EditorColors.RowHeight <= area.Top || rowTop >= area.Bottom)
				{
					continue;
				}

				float visibleTop = MathF.Max(rowTop, area.Top);
				float visibleBottom = MathF.Min(rowTop + EditorColors.RowHeight, area.Bottom);
				UiRect rowBounds = new UiRect(area.Left, visibleTop, area.Width, MathF.Max(0.0f, visibleBottom - visibleTop));

				int assetIndex = assets.IndexOf(entry);
				bool isSelected = assetIndex == selectedAssetIndex;
				if (isSelected)
				{
					Ui.Rectangle(rowBounds, EditorColors.Selection);
				}
				else if (rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					Ui.Rectangle(rowBounds, EditorColors.Hover);
				}

				Ui.Label(Font, entry.FileName, new Vector2(rowBounds.Left + 6.0f, rowTop + 3.0f),
					isSelected ? EditorColors.TextBright : EditorColors.Text);
				Ui.Label(Font, entry.AssetType, new Vector2(rowBounds.Left + MathF.Max(90.0f, rowBounds.Width * 0.55f), rowTop + 3.0f), EditorColors.TextDim);
				ItemCount++;

				if (Ui.FrameInput.WasMouseButtonPressed && rowBounds.Contains(Ui.FrameInput.MousePosition))
				{
					selectedAssetIndex = assetIndex;
				}
			}

			if (visibleAssets.Count == 0)
			{
				Ui.Label(Font, errorText.Length > 0 ? errorText : "No assets", new Vector2(area.Left + 6.0f, area.Top + 3.0f), EditorColors.TextFaint);
			}

			if (contentHeight > area.Height + 0.5f)
			{
				UiRect barBounds = new UiRect(area.Right - ScrollbarWidth, area.Top, ScrollbarWidth, area.Height);
				float scrollFraction = maximumScroll > 0.0f ? assetScroll / maximumScroll : 0.0f;
				if (Ui.ScrollbarControl(ScrollbarId + 1, barBounds, ref scrollFraction, area.Height / MathF.Max(1.0f, contentHeight)))
				{
					assetScroll = scrollFraction * maximumScroll;
				}
			}
		}

		/// <summary>Reads the asset directory through the project's own walk.</summary>
		private void Refresh()
		{
			needsRefresh = false;
			assets.Clear();
			folders.Clear();

			List<AssetEntry> found = ProjectAssets.List(out errorText);
			assets.AddRange(found);
			if (errorText.Length > 0)
			{
				Debug.LogError("Editor: the project's assets could not be listed: " + errorText + ".");
			}

			folders.Add(".");
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				string folder = assets[assetIndex].Folder;
				if (!folders.Contains(folder))
				{
					folders.Add(folder);
				}
			}

			selectedFolderIndex = 0;
			selectedAssetIndex = assets.Count > 0 ? 0 : -1;
		}

		/// <summary>Applies the folder and the search to the two lists the window draws.</summary>
		private void FilterRows()
		{
			visibleFolders.Clear();
			for (int folderIndex = 0; folderIndex < folders.Count; ++folderIndex)
			{
				if (searchText.Length == 0 || Contains(folders[folderIndex], searchText))
				{
					visibleFolders.Add(folders[folderIndex]);
				}
			}

			visibleAssets.Clear();
			for (int assetIndex = 0; assetIndex < assets.Count; ++assetIndex)
			{
				AssetEntry entry = assets[assetIndex];
				bool matchesFolder = selectedFolderIndex <= 0 ||
					(selectedFolderIndex - 1 < visibleFolders.Count && entry.Folder == visibleFolders[Math.Max(0, selectedFolderIndex - 1)]);
				bool matchesSearch = searchText.Length == 0 ||
					Contains(entry.FileName, searchText) || Contains(entry.AssetType, searchText) || Contains(entry.Folder, searchText);

				if (matchesFolder && matchesSearch)
				{
					visibleAssets.Add(entry);
				}
			}
		}

		private static bool Contains(string text, string fragment) =>
			text.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
	}
}