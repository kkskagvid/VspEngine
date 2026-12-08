using System;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT A PACKAGE RUN WROTE.
	///
	/// OUTPUTDIRECTORY and FILEPATH are named back to the caller because a
	/// package's location is part of its result: the command line prints it, and
	/// the manifest path is what a deployment reads. FILESIZE is the payload's
	/// byte count (the manifest states the same figure per file).
	/// </summary>
	public sealed class PackResult
	{
		/// <summary>Whether the package was written (or, in a dry run, computed).</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>The package directory.</summary>
		public string OutputDirectory { get; internal set; } = string.Empty;

		/// <summary>The package manifest inside it.</summary>
		public string ManifestPath { get; internal set; } = string.Empty;

		/// <summary>Payload files the package holds (the manifest itself is not counted).</summary>
		public int FileCount { get; internal set; }

		/// <summary>Payload bytes the package holds.</summary>
		public long TotalBytes { get; internal set; }

		/// <summary>Entries the descriptor names that a run does not contain (skipped directories).</summary>
		public int Skipped { get; internal set; }

		/// <summary>The run only reported what it would write.</summary>
		public bool DryRun { get; internal set; }
	}
}
