using System;

namespace VspEditor.Project
{
	/// <summary>
	/// THE CURRENT PROJECT, as <c>Project/Config.json</c> describes it.
	///
	/// A project is IDENTITY (what it is), PATHS (where its parts live), BUILD
	/// settings (which platform and configuration its content is built for),
	/// RESOURCE settings (which format its documents are saved in) and PACKAGING
	/// settings (what a build ships). It is plain data: the editor reads it and
	/// nothing in this class touches a file - <see cref="VspProjectFile"/> does
	/// that.
	///
	/// THE FILE IS THE PROJECT'S CONFIGURATION, NOT A DOCUMENT THE EDITOR WRITES.
	/// The editor used to create and generate a .vproject of its own; it no longer
	/// does. <c>Project/Config.json</c> belongs to the project (the game stages it,
	/// next to its assets), it is edited like any other source file, and the editor
	/// only READS it - so what a project IS cannot drift from what a build staged,
	/// and a run cannot leave a file behind that nobody wrote on purpose.
	///
	/// Every member has a built-in default, so the file may state only what it
	/// cares about; a member that is missing or mistyped keeps its default and is
	/// counted by the reader, exactly like the game's own project parameters.
	/// </summary>
	public sealed class VspProject
	{
		/// <summary>
		/// The DIRECTORY the project's configuration is staged in, relative to the
		/// run directory: a project's own <c>Project</c> folder, staged beside the
		/// assets it describes.
		/// </summary>
		public const string ProjectDirectoryName = "Project";

		/// <summary>
		/// The FILE NAME of that configuration. It is a fixed name rather than a
		/// discovered extension: a project is <c>Project/Config.json</c>, exactly
		/// like the game's own parameters are <c>Config/DemoProject.json</c>, so
		/// nothing has to guess which file in a directory is the project.
		/// </summary>
		public const string ConfigFileName = "Config.json";

		/// <summary>What every member falls back to.</summary>
		public static readonly VspProject Defaults = new VspProject();

		/// <summary>The project of this editor session; the defaults until <see cref="Load"/> ran.</summary>
		public static VspProject Current { get; private set; } = Defaults;

		// -------- Identity --------

		/// <summary>
		/// Name of the project. The default is a PLACEHOLDER a file is expected to
		/// replace; it names no game, because a project is what the editor OPENS rather
		/// than something the editor decides.
		/// </summary>
		public string ProjectName { get; set; } = "Project";

		/// <summary>Version the project calls itself.</summary>
		public string ProjectVersion { get; set; } = "1.0.0";

		/// <summary>
		/// File name of the game assembly the launcher hosts. An EMPTY default means
		/// "whatever the run was configured to load": the editor does not name a game.
		/// </summary>
		public string GameAssemblyFileName { get; set; } = string.Empty;

		/// <summary>Asset path of the scene the editor opens, relative to the asset directory.</summary>
		public string DefaultSceneAssetPath { get; set; } = "Scenes/Demo.assets";

		// -------- Paths --------

		/// <summary>Directory the shader sources are read from.</summary>
		public string ShaderSourceDirectory { get; set; } = "Shaders";

		/// <summary>Directory the project's assets live in.</summary>
		public string AssetDirectory { get; set; } = "Assets";

		/// <summary>Directory the project's managed source lives in.</summary>
		public string SourceDirectory { get; set; } = ".";

		/// <summary>Directory a built run of the project is written to.</summary>
		public string OutputDirectory { get; set; } = ".";

		// -------- Settings --------

		/// <summary>Which platform and configuration the content is built for.</summary>
		public VspProjectBuildSettings Build { get; set; } = new VspProjectBuildSettings();

		/// <summary>Which format the project's resource documents are saved in.</summary>
		public VspProjectResources Resources { get; set; } = new VspProjectResources();

		/// <summary>What a build ships and where it goes.</summary>
		public VspProjectPackaging Packaging { get; set; } = new VspProjectPackaging();

		/// <summary>
		/// The absolute path of the project's file, or empty while it has none - it
		/// is where the editor reports it read the project from.
		/// </summary>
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

			if (System.IO.Path.IsPathRooted(DefaultSceneAssetPath))
			{
				return DefaultSceneAssetPath;
			}

			return System.IO.Path.Combine(GetAssetDirectoryPath(), DefaultSceneAssetPath);
		}

		/// <summary>The project's asset directory as an absolute path, or empty.</summary>
		public string GetAssetDirectoryPath()
		{
			if (string.IsNullOrEmpty(AssetDirectory))
			{
				return string.Empty;
			}
			if (System.IO.Path.IsPathRooted(AssetDirectory))
			{
				return AssetDirectory;
			}

			// Paths in the project are relative to the RUN directory, exactly like the
			// engine's own path configuration - the project's file sits under it
			// (Project\Config.json), so resolving against the file's directory would
			// put "Assets" under "Project".
			string baseDirectory = VspEngine.Application.ExecutableDirectory;
			if (string.IsNullOrEmpty(baseDirectory) && !string.IsNullOrEmpty(FilePath))
			{
				baseDirectory = System.IO.Path.GetDirectoryName(FilePath) ?? string.Empty;
			}
			return System.IO.Path.GetFullPath(System.IO.Path.Combine(baseDirectory, AssetDirectory));
		}

		/// <summary>Publishes a loaded project as the session's <see cref="Current"/>.</summary>
		public static void Publish(VspProject project) => Current = project ?? Defaults;

		/// <summary>A deep copy, so a caller can edit without touching the original.</summary>
		public VspProject Clone() => new VspProject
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
}
