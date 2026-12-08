using System;
using System.Collections.Generic;
using System.IO;

namespace VspEngine.BuildTool
{
	/// <summary>
	/// TURNS THE FILES IN AN ASSETS DIRECTORY INTO ENGINE ASSETS.
	///
	/// A file becomes an asset when it has a metadata sidecar: the sidecar carries
	/// the GUID that everything else refers to and the importer's settings. A
	/// source placed in Assets/ without one is therefore not an asset yet, and
	/// this class is what makes it one - on every run, idempotently.
	///
	/// THE RULES, and each is a failure mode that was worth designing for:
	///   - sidecars (&lt;file&gt;.meta and the legacy &lt;file&gt;.vmeta) are not
	///     assets, so they never receive their own sidecar;
	///   - hidden and temporary files (".DS_Store", "~$doc", "x.tmp", a hidden
	///     attribute) are not content, so they are ignored;
	///   - an EXISTING usable GUID is never regenerated, whatever else about the
	///     document looks stale - a new GUID would detach every reference;
	///   - a legacy .vmeta is MIGRATED to the canonical .meta (keeping its GUID)
	///     and the legacy file is left where it is, because this tool never
	///     deletes a file it did not create as its own output;
	///   - dry-run computes exactly the same counts and writes nothing.
	///
	/// Nothing throws: a walk or a write that fails is a result with the reason.
	/// </summary>
	public static class SourceImporter
	{
		/// <summary>
		/// Ensures every source file under <paramref name="assetsDirectory"/> has
		/// its canonical .meta sidecar.
		/// </summary>
		public static ImportResult Import(string assetsDirectory, bool dryRun, Action<string>? log = null)
		{
			ImportResult result = new ImportResult { DryRun = dryRun };
			List<string> createdPaths = new List<string>();
			List<string> updatedPaths = new List<string>();
			List<string> removedPaths = new List<string>();

			string assetsRoot = PathUtilities.Normalize(assetsDirectory);
			if (assetsRoot.Length == 0)
			{
				return Fail(result, "no asset directory was named");
			}

			if (!Directory.Exists(assetsRoot))
			{
				return Fail(result, "the asset directory '" + assetsRoot + "' does not exist");
			}

			string[] filePaths;
			try
			{
				filePaths = Directory.GetFiles(assetsRoot, "*", SearchOption.AllDirectories);
			}
			catch (Exception exception)
			{
				return Fail(result, "cannot walk the asset directory '" + assetsRoot + "': " + exception.Message);
			}

			Array.Sort(filePaths, StringComparer.OrdinalIgnoreCase);

			HashSet<string> sourceFilePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			List<string> sidecarPaths = new List<string>();

			foreach (string filePath in filePaths)
			{
				if (IsUnderHiddenDirectory(assetsRoot, filePath) || PathUtilities.IsHiddenOrTemporary(filePath))
				{
					continue;
				}

				string extension = Path.GetExtension(filePath);
				if (string.Equals(extension, MetaDocument.FileExtension, StringComparison.OrdinalIgnoreCase) ||
					string.Equals(extension, MetaDocument.LegacyFileExtension, StringComparison.OrdinalIgnoreCase))
				{
					sidecarPaths.Add(filePath);
					continue;
				}

				sourceFilePaths.Add(filePath);
				ImportOneFile(assetsRoot, filePath, dryRun, result, createdPaths, updatedPaths, log);
			}

			// Orphans: a sidecar whose source file is gone. Counted and logged; the
			// file is NOT deleted, because it holds an identity this tool cannot
			// restore once it is gone.
			foreach (string sidecarPath in sidecarPaths)
			{
				string extension = Path.GetExtension(sidecarPath);
				string sourceCandidatePath = sidecarPath.Substring(0, sidecarPath.Length - extension.Length);
				if (sourceFilePaths.Contains(sourceCandidatePath) ||
					string.Equals(extension, MetaDocument.LegacyFileExtension, StringComparison.OrdinalIgnoreCase) &&
					File.Exists(sourceCandidatePath))
				{
					continue;
				}

				if (File.Exists(sourceCandidatePath))
				{
					continue;
				}

				++result.Removed;
				removedPaths.Add(Path.GetRelativePath(assetsRoot, sidecarPath).Replace('\\', '/'));
				log?.Invoke("SourceImporter: orphaned sidecar '" + DescribeRelative(assetsRoot, sidecarPath)
					+ "' (its source file is gone; reported, not deleted).");
			}

			result.CreatedPaths = createdPaths;
			result.UpdatedPaths = updatedPaths;
			result.RemovedPaths = removedPaths;
			log?.Invoke("SourceImporter: " + result.Created + " created, " + result.Updated + " updated, "
				+ result.Unchanged + " unchanged, " + result.Removed + " orphaned, " + result.Failed + " failed"
				+ (dryRun ? " (dry run: nothing was written)." : "."));

			result.Success = result.Failed == 0;
			if (!result.Success)
			{
				result.ErrorText = result.Failed + " source file(s) could not be given metadata; see the log";
			}
			return result;
		}

		private static void ImportOneFile(
			string assetsRoot,
			string sourceFilePath,
			bool dryRun,
			ImportResult result,
			List<string> createdPaths,
			List<string> updatedPaths,
			Action<string>? log)
		{
			string canonicalPath = sourceFilePath + MetaDocument.FileExtension;
			string legacyPath = sourceFilePath + MetaDocument.LegacyFileExtension;
			string relativePath = DescribeRelative(assetsRoot, sourceFilePath);

			if (File.Exists(canonicalPath))
			{
				if (MetaDocument.TryLoad(canonicalPath, out MetaDocument document, out string loadError))
				{
					if (document.HasIdentity)
					{
						// THE IDENTITY IS THE CONTRACT: a usable GUID is never
						// regenerated, whatever else looks stale.
						++result.Unchanged;
						return;
					}

					document.EnsureComplete(sourceFilePath);
					if (WriteSidecar(canonicalPath, document, dryRun, log, "repaired", out string repairError))
					{
						++result.Updated;
						updatedPaths.Add(DescribeRelative(assetsRoot, canonicalPath));
					}
					else
					{
						++result.Failed;
						log?.Invoke("SourceImporter: " + repairError + ".");
					}
					return;
				}

				// The file exists but cannot be understood. Rebuilding it is the only
				// thing that can be done; the reason is logged so a person can see the
				// document that was lost.
				log?.Invoke("SourceImporter: the metadata '" + DescribeRelative(assetsRoot, canonicalPath)
					+ "' is unreadable (" + loadError + "); "
					+ (dryRun ? "it would be rebuilt" : "it is rebuilt") + " from the importer catalog.");
				MetaDocument rebuilt = MetaDocument.CreateFor(sourceFilePath);
				if (WriteSidecar(canonicalPath, rebuilt, dryRun, log, "rebuilt", out string rebuildError))
				{
					++result.Updated;
					updatedPaths.Add(DescribeRelative(assetsRoot, canonicalPath));
				}
				else
				{
					++result.Failed;
					log?.Invoke("SourceImporter: " + rebuildError + ".");
				}
				return;
			}

			if (File.Exists(legacyPath))
			{
				// Migration: the canonical name is written, the GUID is carried over,
				// and the legacy file stays where it is.
				MetaDocument migrated;
				if (MetaDocument.TryLoad(legacyPath, out MetaDocument legacyDocument, out string legacyError) &&
					legacyDocument.HasIdentity)
				{
					migrated = legacyDocument;
				}
				else
				{
					migrated = MetaDocument.CreateFor(sourceFilePath);
					log?.Invoke("SourceImporter: the legacy metadata '" + DescribeRelative(assetsRoot, legacyPath)
						+ "' has no usable identity (" + legacyError + "); "
						+ (dryRun ? "it would be rebuilt" : "it is rebuilt") + " from the importer catalog.");
				}

				migrated.EnsureComplete(sourceFilePath);
				if (WriteSidecar(canonicalPath, migrated, dryRun, log, "migrated", out string migrationError))
				{
					++result.Updated;
					updatedPaths.Add(DescribeRelative(assetsRoot, canonicalPath));
					if (!dryRun)
					{
						log?.Invoke("SourceImporter: migrated '" + DescribeRelative(assetsRoot, legacyPath)
							+ "' to '" + DescribeRelative(assetsRoot, canonicalPath) + "' (guid preserved).");
					}
				}
				else
				{
					++result.Failed;
					log?.Invoke("SourceImporter: " + migrationError + ".");
				}
				return;
			}

			MetaDocument created = MetaDocument.CreateFor(sourceFilePath);
			if (!WriteSidecar(canonicalPath, created, dryRun, log, "created", out string createError))
			{
				++result.Failed;
				log?.Invoke("SourceImporter: " + createError + ".");
				return;
			}

			++result.Created;
			createdPaths.Add(DescribeRelative(assetsRoot, canonicalPath));

			// A DRY RUN REPORTS ONLY THE CONDITIONAL FORM, which the sidecar writer
			// already logged ("would have created ..."); a past-tense "created" line
			// for a file that does not exist would be a lie in the log.
			if (!dryRun)
			{
				log?.Invoke("SourceImporter: created '" + DescribeRelative(assetsRoot, canonicalPath) + "' (" + relativePath + ").");
			}
		}

		private static bool WriteSidecar(string sidecarPath, MetaDocument document, bool dryRun, Action<string>? log, string action, out string errorText)
		{
			if (dryRun)
			{
				errorText = string.Empty;
				log?.Invoke("SourceImporter: would have " + action + " the metadata '" + sidecarPath + "' (dry run: nothing was written).");
				return true;
			}

			return document.TrySave(sidecarPath, out errorText);
		}

		private static ImportResult Fail(ImportResult result, string errorText)
		{
			result.Success = false;
			result.ErrorText = errorText;
			return result;
		}

		private static string DescribeRelative(string root, string path) =>
			Path.GetRelativePath(root, path).Replace('\\', '/');

		/// <summary>
		/// Whether the file sits in a directory the walk must not descend into: a
		/// folder whose name starts with a dot or a tilde is version-control or
		/// editor metadata, not project content.
		/// </summary>
		private static bool IsUnderHiddenDirectory(string root, string filePath)
		{
			string relativePath = Path.GetRelativePath(root, filePath);
			string[] segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
			for (int segmentIndex = 0; segmentIndex < segments.Length - 1; ++segmentIndex)
			{
				string segment = segments[segmentIndex];
				if (segment.Length > 0 && (segment[0] == '.' || segment[0] == '~'))
				{
					return true;
				}
			}
			return false;
		}
	}
}
