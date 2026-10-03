namespace VspEditor.Project
{
	/// <summary>
	/// HOW THE PROJECT IS GENERATED: which platform and configuration its content
	/// is built for, whether the shaders are compiled as part of the build, and
	/// whether a run of it opens with the editor on.
	///
	/// These are values a person edits, so they live in the project file and this
	/// class only carries them; nothing here decides what a build does.
	/// </summary>
	public sealed class VspProjectGeneration
	{
		/// <summary>Platform the content is generated for ("x64").</summary>
		public string TargetPlatform { get; set; } = "x64";

		/// <summary>Configuration the content is generated for ("Debug").</summary>
		public string TargetConfiguration { get; set; } = "Debug";

		/// <summary>Whether the shader compiler runs as part of a build.</summary>
		public bool CompileShadersAtBuild { get; set; } = true;

		/// <summary>Whether a run of this project starts with the editor on.</summary>
		public bool EditorEnabledByDefault { get; set; } = true;

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public VspProjectGeneration Clone() => new VspProjectGeneration
		{
			TargetPlatform = TargetPlatform,
			TargetConfiguration = TargetConfiguration,
			CompileShadersAtBuild = CompileShadersAtBuild,
			EditorEnabledByDefault = EditorEnabledByDefault,
		};
	}
}
