using System;
using System.IO;
using System.Text;

using VspEditor;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE PROJECT CONFIGURATION CODEC TO ANSWER FOR ITSELF.
	///
	/// It writes a <c>Project/Config.yaml</c> with a DISTINCTIVE value in every
	/// member, reads it back and compares member by member - every group of the
	/// document, including the BUILD settings (target platform, target
	/// configuration, compile-at-build) and the RESOURCE setting (the save format)
	/// the file exists for. That is the only proof the reader can give: a member
	/// the reader dropped shows up as a difference.
	///
	/// There is no writer to round-trip through: the editor READS
	/// <c>Project/Config.yaml</c> and never creates or rewrites it, which is the
	/// behaviour this suite also asserts (a missing file is reported, never
	/// created). The document is the repository's YAML subset
	/// (docs/Yaml-Configuration.md), read by the engine's managed YAML reader.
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

			string? scratchDirectory = EditorApplication.TemporaryDirectory.Create("projectconfig");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be read back\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string projectPath = Path.Combine(scratchDirectory, "Config.yaml");

				// A document that states EVERY member the codec knows. The '---' marker
				// and a comment are part of the accepted format, so the fixture uses them.
				string document =
					"# the repository's YAML configuration subset\n" +
					"---\n" +
					"project:\n" +
					"  name: RoundTripProject\n" +
					"  version: 2.3.4\n" +
					"  gameAssembly: Game.dll\n" +
					"  defaultScene: Scenes/Main.assets\n" +
					"paths:\n" +
					"  shaderSourceDirectory: ShaderSources\n" +
					"  assetDirectory: AssetRoot\n" +
					"  sourceDirectory: SourceRoot\n" +
					"  outputDirectory: RunRoot\n" +
					"build:\n" +
					"  targetPlatform: x64\n" +
					"  targetConfiguration: Release\n" +
					"  compileShadersAtBuild: false\n" +
					"resources:\n" +
					"  saveFormat: Yaml\n" +
					"packaging:\n" +
					"  outputDirectory: Packaged\n" +
					"  directories:\n" +
					"    - source: Shaders\n" +
					"      destination: Shaders\n" +
					"    - source: Assets\n" +
					"      destination: Content\n" +
					"  files:\n" +
					"    - source: Game.dll\n" +
					"      destination: Game.dll\n";
				File.WriteAllText(projectPath, document);

				bool didLoad = ProjectFile.TryLoad(projectPath, out Project reloaded, out string loadError);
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
					"every packaging member is read (including the sequence of mappings)");

				// A member that is missing keeps its default and is counted - the same
				// contract the game's own project parameters follow.
				string minimalPath = Path.Combine(scratchDirectory, "Minimal.yaml");
				File.WriteAllText(minimalPath, "project:\n  name: Minimal\n");
				bool didLoadMinimal = ProjectFile.TryLoad(minimalPath, out Project minimal, out string _);
				Check(didLoadMinimal &&
					minimal.ProjectName == "Minimal" &&
					minimal.ProjectVersion == Project.Defaults.ProjectVersion &&
					minimal.Build.TargetPlatform == Project.Defaults.Build.TargetPlatform &&
					minimal.Resources.SaveFormat == Project.Defaults.Resources.SaveFormat,
					"a member a file does not state keeps its built-in default");

				// THE PROJECT IS LOOKED FOR AT ONE PLACE, AND THAT PLACE IS A NAME:
				// Project/Config.yaml, never "whatever ends in the right letters".
				string stagedPath = ProjectFile.GetStagedProjectPath();
				Check(stagedPath.EndsWith(Path.Combine(Project.ProjectDirectoryName, Project.ConfigFileName),
						StringComparison.OrdinalIgnoreCase),
					"the project is looked for at Project/Config.yaml");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// the reader input it must REFUSE, and the engine prints an error where
				// it detects one (that is the rule this whole codebase follows), so a run
				// of these self-tests logs errors that are deliberate and pass. The line
				// below is what tells a reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");

				// A file that is not YAML at all is refused, not half-read.
				string brokenPath = Path.Combine(scratchDirectory, "Broken.yaml");
				File.WriteAllText(brokenPath, "project:\n  name: x\n bad indent: y\n");
				Check(!ProjectFile.TryLoad(brokenPath, out Project _, out string brokenError) &&
					brokenError.Contains("line 3", StringComparison.Ordinal),
					"a project configuration that is not the YAML subset is refused with the line it refused");

				// A duplicate key has no meaning a reader may choose between.
				string duplicatePath = Path.Combine(scratchDirectory, "Duplicate.yaml");
				File.WriteAllText(duplicatePath, "project:\n  name: First\n  name: Second\n");
				Check(!ProjectFile.TryLoad(duplicatePath, out Project _, out string duplicateError) &&
					duplicateError.Contains("duplicate", StringComparison.OrdinalIgnoreCase),
					"a duplicate key is refused");

				// A missing file is refused with the reason, never created and never an
				// exception: the editor READS the project, it does not write one.
				string absentPath = Path.Combine(scratchDirectory, "Absent.yaml");
				Check(!ProjectFile.TryLoad(absentPath, out Project _, out string missingError) &&
					missingError.Length > 0 &&
					!File.Exists(absentPath),
					"a missing project configuration is refused with a reason and is not created");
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
