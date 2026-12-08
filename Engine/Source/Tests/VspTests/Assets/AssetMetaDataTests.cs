using System;
using System.IO;
using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.Assets;
using VspEngine.Serialization;

namespace VspTests
{
	/// <summary>
	/// ASKS THE .meta CODEC TO ANSWER FOR ITSELF: it writes metadata with a
	/// distinctive value in every member, reads it back and compares - including
	/// the cases that must be REFUSED (malformed YAML, a missing file) and the one
	/// that must DEGRADE (a member of the wrong shape keeps its default).
	/// </summary>
	public static class AssetMetaDataSelfTest
	{
		public static int Run(out string reportText)
		{
			StringBuilder report = new StringBuilder();
			int checkCount = 0;
			int failedCheckCount = 0;

			void Check(bool hasPassed, string description)
			{
				++checkCount;
				if (!hasPassed)
				{
					++failedCheckCount;
				}
				report.Append(hasPassed ? "  [PASS] " : "  [FAIL] ").Append(description).Append('\n');
			}

			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("vmeta");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be round-tripped\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string metaPath = Path.Combine(scratchDirectory, "Cube" + AssetMetaDataFile.FileExtension);

				AssetMetaData meta = new AssetMetaData
				{
					FileFormatVersion = AssetMetaData.CurrentFileFormatVersion,
					AssetGuid = "6f9619ff-8b86-d011-b42d-00cf4fc964ff",
					AssetType = "Mesh",
					ImporterType = "DefaultMeshImporter",
					ImporterSerializedVersion = AssetMetaData.CurrentImporterSerializedVersion,
				};
				meta.SetImportSetting("scale", "1.5");
				meta.SetImportSetting("generateColliders", "false");
				meta.References.Add("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
				meta.References.Add("9c8b7a65-4321-4fed-8cba-0123456789ab");

				Check(AssetMetaDataFile.Save(metaPath, meta, out string _) && File.Exists(metaPath),
					"metadata is written to a .meta file");

				bool didLoad = AssetMetaDataFile.TryLoad(metaPath, out AssetMetaData reloaded, out string _);
				Check(didLoad, "the written .meta file is read back");
				Check(reloaded.FileFormatVersion == meta.FileFormatVersion &&
					reloaded.AssetGuid == meta.AssetGuid && reloaded.AssetType == meta.AssetType &&
					reloaded.ImporterType == meta.ImporterType &&
					reloaded.ImporterSerializedVersion == meta.ImporterSerializedVersion,
					"the file format version, the GUID, the asset type and the importer's own type and "
					+ "serializedVersion survive the round trip");
				Check(reloaded.ImportSettings.Count == 2 &&
					reloaded.GetImportSetting("scale") == "1.5" &&
					reloaded.GetImportSetting("generateColliders") == "false",
					"the import settings survive the round trip");
				Check(reloaded.References.Count == 2 &&
					reloaded.References[1] == "9c8b7a65-4321-4fed-8cba-0123456789ab",
					"the references survive the round trip");
				Check(AssetMetaDataFile.TryParse(AssetMetaDataFile.ToYaml(meta), out AssetMetaData parsed, out string _) &&
					parsed.AssetGuid == meta.AssetGuid,
					"a .meta document can be parsed without touching a file");

				// A member of the wrong shape keeps its default instead of taking the
				// whole document down. The Importer block is a MAPPING here, so its own
				// members are what degrade.
				Check(AssetMetaDataFile.TryParse(
					"fileFormatVersion: 2\nguid: g\ntype: Mesh\nImporter:\n  type:\n    nested: 1\n  serializedVersion: notanumber\nreferences: 7\n",
					out AssetMetaData degraded, out string _) &&
					degraded.FileFormatVersion == 2 &&
					degraded.AssetGuid == "g" &&
					degraded.AssetType == "Mesh" &&
					degraded.ImporterType.Length == 0 &&
					degraded.ImporterSerializedVersion == new AssetMetaData().ImporterSerializedVersion &&
					degraded.References.Count == 0,
					"a member of the wrong shape keeps its default");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// a malformed .meta and a missing one
				// input it must REFUSE, and the engine prints an error where it detects one
				// (the rule this whole codebase follows), so a run of these self-tests logs
				// errors that are deliberate and pass. The line below is what tells a
				// reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");
				// A malformed document is refused, and the refusal names the line.
				bool malformedRefused = !AssetMetaDataFile.TryParse("fileFormatVersion: 2\n  guid: g\n", out AssetMetaData _, out string malformedError);
				Check(malformedRefused, "a malformed .meta document is refused");

				// A missing file is refused with a reason, never an exception.
				Check(!AssetMetaDataFile.TryLoad(Path.Combine(scratchDirectory, "Absent" + AssetMetaDataFile.FileExtension), out AssetMetaData _, out string missingError) &&
					missingError.Length > 0,
					"a missing .meta file is refused with a reason");

				// THE CANONICAL EXTENSION, and the legacy one that is still read: an
				// asset whose sidecar a pre-rename build wrote keeps its identity.
				Check(AssetMetaDataFile.FileExtension == ".meta",
					"the canonical sidecar extension is .meta");
				string legacySidecarPath = Path.Combine(scratchDirectory, "Legacy.vmeta");
				File.WriteAllText(legacySidecarPath, AssetMetaDataFile.ToYaml(meta));
				Check(AssetMetaDataFile.TryFindSidecar(Path.Combine(scratchDirectory, "Legacy"), out string foundSidecarPath) &&
					string.Equals(foundSidecarPath, legacySidecarPath, StringComparison.OrdinalIgnoreCase) &&
					AssetMetaDataFile.TryLoad(foundSidecarPath, out AssetMetaData legacyMetadata, out string _) &&
					legacyMetadata.AssetGuid == meta.AssetGuid,
					"a legacy .vmeta sidecar is found and read when there is no canonical .meta");
			}
			finally
			{
				EditorApplication.TemporaryDirectory.Delete(scratchDirectory);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}