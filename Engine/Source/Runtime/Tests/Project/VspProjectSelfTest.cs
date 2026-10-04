using System;
using System.IO;
using System.Text;

using VspEditor;
using VspEditor.Project;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE PROJECT CONFIGURATION CODEC TO ANSWER FOR ITSELF.
	///
	/// It writes a <c>Project/Config.json</c> with a DISTINCTIVE value in every
	/// member, reads it back and compares member by member - every group of the
	/// document, including the BUILD settings (target platform, target
	/// configuration, compile-at-build) and the RESOURCE setting (the save format)
	/// the file exists for. That is the only proof the reader can give: a member
	/// the reader dropped shows up as a difference.
	///
	/// There is no writer to round-trip through: the editor READS
	/// <c>Project/Config.json</c> and never creates or rewrites it, which is the
	/// behaviour this suite also asserts (a missing file is reported, never
	/// created).
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class VspProjectSelfTest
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

			string? scratchDirectory = EditorTemporaryDirectory.Create("projectconfig");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be read back\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string projectPath = Path.Combine(scratchDirectory, "Config.json");

				// A document that states EVERY member the codec knows.
				string document =
					"{\n" +
					"  \"project\": { \"name\": \"RoundTripProject\", \"version\": \"2.3.4\", \"gameAssembly\": \"Game.dll\", \"defaultScene\": \"Scenes/Main.assets\" },\n" +
					"  \"paths\": { \"shaderSourceDirectory\": \"ShaderSources\", \"assetDirectory\": \"AssetRoot\", \"sourceDirectory\": \"SourceRoot\", \"outputDirectory\": \"RunRoot\" },\n" +
					"  \"build\": { \"targetPlatform\": \"x64\", \"targetConfiguration\": \"Release\", \"compileShadersAtBuild\": false },\n" +
					"  \"resources\": { \"saveFormat\": \"Yaml\" },\n" +
					"  \"packaging\": { \"outputDirectory\": \"Packaged\",\n" +
					"    \"directories\": [ { \"source\": \"Shaders\", \"destination\": \"Shaders\" }, { \"source\": \"Assets\", \"destination\": \"Content\" } ],\n" +
					"    \"files\": [ { \"source\": \"Game.dll\", \"destination\": \"Game.dll\" } ] }\n" +
					"}";
				File.WriteAllText(projectPath, document);

				bool didLoad = VspProjectFile.TryLoad(projectPath, out VspProject reloaded, out string loadError);
				Check(didLoad, "a project configuration is read back (" + loadError + ")");

				Check(reloaded.ProjectName == "RoundTripProject" && reloaded.ProjectVersion == "2.3.4",
					"the project's name and version are read");
				Check(reloaded.GameAssemblyFileName == "Game.dll" &&
					reloaded.DefaultSceneAssetPath == "Scenes/Main.assets",
					"the game assembly and the default scene are read");
				Check(reloaded.ShaderSourceDirectory == "ShaderSources" &&
					reloaded.AssetDirectory == "AssetRoot" &&
					reloaded.SourceDirectory == "SourceRoot" &&
					reloaded.OutputDirectory == "RunRoot",
					"every path member is read");
				Check(reloaded.Build.TargetPlatform == "x64" &&
					reloaded.Build.TargetConfiguration == "Release" &&
					reloaded.Build.CompileShadersAtBuild == false,
					"every BUILD member is read (target platform, target configuration, compile at build)");
				Check(reloaded.Resources.SaveFormat == "Yaml",
					"the RESOURCE save format is read");
				Check(reloaded.Packaging.OutputDirectory == "Packaged" &&
					reloaded.Packaging.Directories.Count == 2 && reloaded.Packaging.Files.Count == 1 &&
					reloaded.Packaging.Directories[1].Source == "Assets" && reloaded.Packaging.Directories[1].Destination == "Content",
					"every packaging member is read");

				// A member that is missing keeps its default and is counted - the same
				// contract the game's own project parameters follow.
				string minimalPath = Path.Combine(scratchDirectory, "Minimal.json");
				File.WriteAllText(minimalPath, "{ \"project\": { \"name\": \"Minimal\" } }");
				bool didLoadMinimal = VspProjectFile.TryLoad(minimalPath, out VspProject minimal, out string _);
				Check(didLoadMinimal &&
					minimal.ProjectName == "Minimal" &&
					minimal.ProjectVersion == VspProject.Defaults.ProjectVersion &&
					minimal.Build.TargetPlatform == VspProject.Defaults.Build.TargetPlatform &&
					minimal.Resources.SaveFormat == VspProject.Defaults.Resources.SaveFormat,
					"a member a file does not state keeps its built-in default");

				// THE PROJECT IS LOOKED FOR AT ONE PLACE, AND THAT PLACE IS A NAME:
				// Project/Config.json, never "whatever ends in the right letters".
				string stagedPath = VspProjectFile.GetStagedProjectPath();
				Check(stagedPath.EndsWith(Path.Combine(VspProject.ProjectDirectoryName, VspProject.ConfigFileName),
						StringComparison.OrdinalIgnoreCase),
					"the project is looked for at Project/Config.json");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// the reader input it must REFUSE, and the engine prints an error where
				// it detects one (that is the rule this whole codebase follows), so a run
				// of these self-tests logs errors that are deliberate and pass. The line
				// below is what tells a reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");

				// A file that is not JSON at all is refused, not half-read.
				string brokenPath = Path.Combine(scratchDirectory, "Broken.json");
				File.WriteAllText(brokenPath, "{ this is not json ");
				Check(!VspProjectFile.TryLoad(brokenPath, out VspProject _, out string _),
					"a project configuration that is not JSON is refused");

				// A missing file is refused with the reason, never created and never an
				// exception: the editor READS the project, it does not write one.
				string absentPath = Path.Combine(scratchDirectory, "Absent.json");
				Check(!VspProjectFile.TryLoad(absentPath, out VspProject _, out string missingError) &&
					missingError.Length > 0 &&
					!File.Exists(absentPath),
					"a missing project configuration is refused with a reason and is not created");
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
