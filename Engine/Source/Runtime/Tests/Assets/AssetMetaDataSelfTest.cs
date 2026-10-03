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
	/// ASKS THE .vmeta CODEC TO ANSWER FOR ITSELF: it writes metadata with a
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

			string? scratchDirectory = EditorTemporaryDirectory.Create("vmeta");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be round-tripped\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string metaPath = Path.Combine(scratchDirectory, "Cube.vmeta");

				AssetMetaData meta = new AssetMetaData
				{
					AssetGuid = "6f9619ff-8b86-d011-b42d-00cf4fc964ff",
					AssetType = "Mesh",
					ImporterName = "DefaultMeshImporter",
				};
				meta.SetImportSetting("scale", "1.5");
				meta.SetImportSetting("generateColliders", "false");
				meta.References.Add("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
				meta.References.Add("9c8b7a65-4321-4fed-8cba-0123456789ab");

				Check(AssetMetaDataFile.Save(metaPath, meta, out string _) && File.Exists(metaPath),
					"metadata is written to a .vmeta file");

				bool didLoad = AssetMetaDataFile.TryLoad(metaPath, out AssetMetaData reloaded, out string _);
				Check(didLoad, "the written .vmeta file is read back");
				Check(reloaded.AssetGuid == meta.AssetGuid && reloaded.AssetType == meta.AssetType &&
					reloaded.ImporterName == meta.ImporterName,
					"the GUID, the type and the importer survive the round trip");
				Check(reloaded.ImportSettings.Count == 2 &&
					reloaded.GetImportSetting("scale") == "1.5" &&
					reloaded.GetImportSetting("generateColliders") == "false",
					"the import settings survive the round trip");
				Check(reloaded.References.Count == 2 &&
					reloaded.References[1] == "9c8b7a65-4321-4fed-8cba-0123456789ab",
					"the references survive the round trip");
				Check(AssetMetaDataFile.TryParse(AssetMetaDataFile.ToYaml(meta), out AssetMetaData parsed, out string _) &&
					parsed.AssetGuid == meta.AssetGuid,
					"a .vmeta document can be parsed without touching a file");

				// A member of the wrong shape keeps its default instead of taking the
				// whole document down.
				Check(AssetMetaDataFile.TryParse("guid: g\nimporter: 5\nreferences: 7\n",
					out AssetMetaData degraded, out string _) &&
					degraded.AssetGuid == "g" &&
					degraded.AssetType == new AssetMetaData().AssetType &&
					degraded.ImporterName.Length == 0 && degraded.References.Count == 0,
					"a member of the wrong shape keeps its default");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// a malformed .vmeta and a missing one
				// input it must REFUSE, and the engine prints an error where it detects one
				// (the rule this whole codebase follows), so a run of these self-tests logs
				// errors that are deliberate and pass. The line below is what tells a
				// reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");
				// A malformed document is refused, and the refusal names the line.
				bool malformedRefused = !AssetMetaDataFile.TryParse("guid: g\n  type: Mesh\n", out AssetMetaData _, out string malformedError);
				Check(malformedRefused, "a malformed .vmeta document is refused");

				// A missing file is refused with a reason, never an exception.
				Check(!AssetMetaDataFile.TryLoad(Path.Combine(scratchDirectory, "Absent.vmeta"), out AssetMetaData _, out string missingError) &&
					missingError.Length > 0,
					"a missing .vmeta file is refused with a reason");
			}
			finally
			{
				EditorTemporaryDirectory.Delete(scratchDirectory);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}
	}
}
