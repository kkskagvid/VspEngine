using System;
using System.Collections.Generic;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT A SHADER COMPILATION DID.
	///
	/// <see cref="CompiledCount"/> and <see cref="OutputDirectory"/> are what the
	/// command line reports ("... N shader(s) compiled into ..."), so the summary
	/// is data rather than a message the caller has to parse back out of a log.
	/// </summary>
	public sealed class ShaderCompileResult
	{
		/// <summary>Whether every shader compiled and every source was staged.</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>How many .vsf sources were compiled.</summary>
		public int CompiledCount { get; internal set; }

		/// <summary>The directory the containers were written to.</summary>
		public string OutputDirectory { get; internal set; } = string.Empty;

		/// <summary>The shader source directory that was compiled.</summary>
		public string ShaderSourceDirectory { get; internal set; } = string.Empty;

		/// <summary>The HLSL cross compiler that ran.</summary>
		public string CompilerPath { get; internal set; } = string.Empty;

		/// <summary>The transcript of the shader step.</summary>
		public string Log { get; internal set; } = string.Empty;

		/// <summary>The .vsf sources that compiled, relative to the source directory.</summary>
		public IReadOnlyList<string> CompiledShaders { get; internal set; } = Array.Empty<string>();
	}
}
