namespace BuildTool;

internal static class SidecarImporter
{
	public static void ImportOneFile(
		string assetsRoot,
		string sourceFilePath,
		bool dryRun,
		ImportResult result,
		List<string> createdPaths,
		List<string> updatedPaths,
		Action<string>? log)
	{
		string canonicalPath = Path.ChangeExtension(sourceFilePath, MetaDocument.FileExtension);
		string legacyPath = sourceFilePath + MetaDocument.LegacyFileExtension;
		string relativePath = DescribeRelative(assetsRoot, sourceFilePath);

		if (File.Exists(canonicalPath))
		{
			if (MetaReader.TryLoad(canonicalPath, out MetaDocument document, out string loadError))
			{
				if (document.HasIdentity)
				{
					// THE IDENTITY IS THE CONTRACT: a usable GUID is never
					// regenerated, whatever else looks stale.
					++result.Unchanged;
					return;
				}

				document.EnsureComplete(sourceFilePath);
				if (WriteSidecar(canonicalPath, sourceFilePath, document, dryRun, log, "repaired", out string repairError))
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
			if (WriteSidecar(canonicalPath, sourceFilePath, rebuilt, dryRun, log, "rebuilt", out string rebuildError))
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
			if (MetaReader.TryLoad(legacyPath, out MetaDocument legacyDocument, out string legacyError) &&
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
			if (WriteSidecar(canonicalPath, sourceFilePath, migrated, dryRun, log, "migrated", out string migrationError))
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
		if (!WriteSidecar(canonicalPath, sourceFilePath, created, dryRun, log, "created", out string createError))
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

	private static bool WriteSidecar(string sidecarPath, string sourceFilePath, MetaDocument document, bool dryRun, Action<string>? log, string action, out string errorText)
	{
		if (dryRun)
		{
			errorText = string.Empty;
			log?.Invoke("SourceImporter: would have " + action + " the metadata '" + sidecarPath + "' (dry run: nothing was written).");
			return true;
		}

		return UAssetsWriter.TrySave(document, sidecarPath, sourceFilePath, out errorText);
	}

	private static string DescribeRelative(string root, string path) =>
		Path.GetRelativePath(root, path).Replace('\\', '/');
}
