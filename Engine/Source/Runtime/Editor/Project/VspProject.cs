using System;

namespace VspEditor.Project
{
	/// <summary>
	/// THE CURRENT PROJECT, as the .vproject file describes it.
	///
	/// A project is IDENTITY (what it is), PATHS (where its parts live), a DEFAULT
	/// SCENE (what the editor opens), GENERATION settings (how it is built) and
	/// PACKAGING settings (what a build ships). It is plain data: the editor reads
	/// it, edits it and writes it back, and nothing in this class touches a file -
	/// <see cref="VspProjectFile"/> does that.
	///
	/// Every member has a built-in default, so a project file may state only what
	/// it cares about; a member that is missing or mistyped keeps its default and
	/// is counted by the reader, exactly like the game's own project parameters.
	/// </summary>
	public sealed class VspProject
	{
		/// <summary>Extension every project file carries.</summary>
		public const string FileExtension = ".vproject";

		/// <summary>
		/// The DIRECTORY a project file is looked for in, relative to the run
		/// directory: the same "Config" the engine's own configuration is staged into.
		///
		/// The FILE NAME is deliberately not part of this: the editor asks the
		/// directory what projects are in it (<see cref="VspProjectFile" />), so a game
		/// whose project is not called "Assembly" is opened by the same editor. What
		/// used to be here was `Config\\Assembly.vproject` - a literal that named the
		/// demo's game and made every other project invisible to the editor.
		/// </summary>
		public const string ProjectDirectoryName = "Config";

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

		/// <summary>How the project is generated.</summary>
		public VspProjectGeneration Generation { get; set; } = new VspProjectGeneration();

		/// <summary>What a build ships and where it goes.</summary>
		public VspProjectPackaging Packaging { get; set; } = new VspProjectPackaging();

		/// <summary>
		/// The absolute path of the project's file, or empty while it has none - it
		/// is where a save writes back to.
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
			// engine's own path configuration - the project file itself sits under it
			// (Config\Assembly.vproject), so resolving against the file's directory
			// would put "Assets" under "Config".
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
			Generation = Generation.Clone(),
			Packaging = Packaging.Clone(),
			FilePath = FilePath,
		};
	}
}
