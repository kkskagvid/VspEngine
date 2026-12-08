using System;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT A STAGING RUN DID.
	///
	/// COPIED/UP-TO-DATE is the idempotence check a caller reads (a second run
	/// that copies nothing is what "staged" means), FAILED is what made the run
	/// fail, and SKIPPED counts the optional content a project does not ship.
	/// </summary>
	public sealed class StageResult
	{
		/// <summary>Whether every required file and directory was staged.</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>The directory staged into.</summary>
		public string RunDirectory { get; internal set; } = string.Empty;

		/// <summary>The run only reported what it would do.</summary>
		public bool DryRun { get; internal set; }

		/// <summary>Files written (or that a dry run would write).</summary>
		public int Copied { get; internal set; }

		/// <summary>Files already identical to their source.</summary>
		public int UpToDate { get; internal set; }

		/// <summary>Optional entries that were not present and were skipped.</summary>
		public int Skipped { get; internal set; }

		/// <summary>Required entries that could not be staged.</summary>
		public int Failed { get; internal set; }
	}
}
