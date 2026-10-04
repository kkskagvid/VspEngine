namespace VspEditor.Project
{
	/// <summary>
	/// HOW THE PROJECT IS BUILT: which platform and configuration its content is
	/// built for, and whether the shaders are compiled as part of the build.
	///
	/// These are members of <c>Project/Config.json</c> - the file that replaced the
	/// .vproject - and this class only CARRIES them: nothing here decides what a
	/// build does. The engine used to call this block "generation" and to write a
	/// .vproject of its own; it no longer creates a project file at all, so the
	/// name now says what the values are FOR (a build) rather than what the editor
	/// used to do with them.
	/// </summary>
	public sealed class VspProjectBuildSettings
	{
		/// <summary>Platform the content is built for ("x64").</summary>
		public string TargetPlatform { get; set; } = "x64";

		/// <summary>Configuration the content is built for ("Debug").</summary>
		public string TargetConfiguration { get; set; } = "Debug";

		/// <summary>Whether the shader compiler runs as part of a build.</summary>
		public bool CompileShadersAtBuild { get; set; } = true;

		/// <summary>A copy, so a caller can compare against the built-in defaults.</summary>
		public VspProjectBuildSettings Clone() => new VspProjectBuildSettings
		{
			TargetPlatform = TargetPlatform,
			TargetConfiguration = TargetConfiguration,
			CompileShadersAtBuild = CompileShadersAtBuild,
		};
	}
}
