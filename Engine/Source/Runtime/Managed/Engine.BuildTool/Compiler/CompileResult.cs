using System;
using System.Collections.Generic;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT A CODE COMPILATION DID.
	///
	/// The LOG is the whole transcript (the build commands and their output), so
	/// a caller that wants to show why a build failed has the compiler's own words
	/// rather than "the build failed". EXITCODE is the first non-zero exit code the
	/// run met, which is what a command line exits with.
	/// </summary>
	public sealed class CompileResult
	{
		/// <summary>Whether every compile step succeeded (or was legitimately absent).</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>The first non-zero exit code the run met, or 0.</summary>
		public int ExitCode { get; internal set; }

		/// <summary>The transcript of the compile steps.</summary>
		public string Log { get; internal set; } = string.Empty;

		/// <summary>The managed project files that were compiled, in order.</summary>
		public IReadOnlyList<string> CompiledProjects { get; internal set; } = Array.Empty<string>();

		/// <summary>Whether a solution was found and built (false when the native tree is built by CMake).</summary>
		public bool SolutionBuilt { get; internal set; }
	}
}
