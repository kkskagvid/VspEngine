using System;
using System.Collections.Generic;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// WHAT AN IMPORT RUN DID, and the counts are the report: a caller (the
	/// command line, the pipeline, a test) reads CREATED/UNCHANGED to see that the
	/// run was idempotent, and REMOVED to see the sidecars whose source file went
	/// away.
	///
	/// ORPHANED SIDECARS ARE REPORTED, NEVER DELETED: the sidecar holds the
	/// asset's identity, and a file the tool cannot see this run (a directory it
	/// was not given, an artefact of a half-finished move) must not cost the
	/// project its references. The count and the paths are the report; the person
	/// decides.
	/// </summary>
	public sealed class ImportResult
	{
		/// <summary>Whether the run completed; false means <see cref="ErrorText"/> says why.</summary>
		public bool Success { get; internal set; }

		/// <summary>The reason the run failed, or empty.</summary>
		public string ErrorText { get; internal set; } = string.Empty;

		/// <summary>The run only reported what it would do.</summary>
		public bool DryRun { get; internal set; }

		/// <summary>Source files that received a new .meta.</summary>
		public int Created { get; internal set; }

		/// <summary>Source files whose existing .meta was repaired or migrated from a legacy .vmeta.</summary>
		public int Updated { get; internal set; }

		/// <summary>Source files whose .meta was already usable and was left untouched.</summary>
		public int Unchanged { get; internal set; }

		/// <summary>Sidecars whose source file no longer exists (reported, never deleted).</summary>
		public int Removed { get; internal set; }

		/// <summary>Source files whose sidecar could not be written.</summary>
		public int Failed { get; internal set; }

		/// <summary>The sidecars this run created, as paths relative to the asset directory.</summary>
		public IReadOnlyList<string> CreatedPaths { get; internal set; } = Array.Empty<string>();

		/// <summary>The sidecars this run rewrote, as paths relative to the asset directory.</summary>
		public IReadOnlyList<string> UpdatedPaths { get; internal set; } = Array.Empty<string>();

		/// <summary>The orphaned sidecars this run found, as paths relative to the asset directory.</summary>
		public IReadOnlyList<string> RemovedPaths { get; internal set; } = Array.Empty<string>();
	}
}
