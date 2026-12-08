using System;
using System.Collections.Generic;

namespace VspEngine.BuildTool
{
	/// <summary>How one step of a pipeline run went.</summary>
	public sealed class BuildStepResult
	{
		/// <summary>The step's name ("import", "compile", "stage", "shaders", "pack").</summary>
		public string Name { get; internal set; } = string.Empty;

		/// <summary>Whether the step succeeded (a skipped step is successful).</summary>
		public bool Success { get; internal set; }

		/// <summary>Whether the step had nothing to do and was not run.</summary>
		public bool Skipped { get; internal set; }

		/// <summary>What the step reported in one line.</summary>
		public string Message { get; internal set; } = string.Empty;

		/// <summary>How long the step took.</summary>
		public long DurationMilliseconds { get; internal set; }
	}

	/// <summary>
	/// WHAT A FULL BUILD RUN DID: the per-step results, the run's own summary and
	/// the step results themselves, so a caller can report exactly which part of
	/// the pipeline failed instead of one opaque "build failed".
	/// 
	/// A FAILED STEP STOPS THE RUN: packaging a run directory that was never
	/// staged would ship a package of stale files, which is worse than no package.
	/// The remaining steps are recorded as skipped, with the reason.
	/// </summary>
	public sealed class PipelineResult
	{
		/// <summary>Whether every step that ran succeeded.</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>The run only reported what it would do.</summary>
		public bool DryRun { get; internal set; }

		/// <summary>The run directory the run staged into.</summary>
		public string RunDirectory { get; internal set; } = string.Empty;

		/// <summary>The package directory, when a package was written.</summary>
		public string PackageDirectory { get; internal set; } = string.Empty;

		/// <summary>Everything the import step did, when it ran.</summary>
		public ImportResult? Import { get; internal set; }

		/// <summary>Everything the compile step did, when it ran.</summary>
		public CompileResult? Compile { get; internal set; }

		/// <summary>Everything the staging step did, when it ran.</summary>
		public StageResult? Stage { get; internal set; }

		/// <summary>Everything the shader step did, when it ran.</summary>
		public ShaderCompileResult? Shaders { get; internal set; }

		/// <summary>Everything the pack step did, when it ran.</summary>
		public PackResult? Pack { get; internal set; }

		/// <summary>The steps in the order they ran (skipped steps are included).</summary>
		public IReadOnlyList<BuildStepResult> Steps { get; internal set; } = Array.Empty<BuildStepResult>();
	}
}
