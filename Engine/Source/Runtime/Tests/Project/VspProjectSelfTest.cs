using System;
using System.IO;
using System.Text;

using VspEditor;
using VspEditor.Project;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE .vproject CODEC TO ANSWER FOR ITSELF.
	///
	/// It writes a project with a DISTINCTIVE value in every member to a scratch
	/// file, reads it back and compares member by member. That is the only proof
	/// the codec can give: a field the writer forgot or the reader dropped shows up
	/// as a difference, and a field that is written twice shows up as a document
	/// that changes on the second write.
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

			string? scratchDirectory = EditorTemporaryDirectory.Create("vproject");
			if (scratchDirectory == null)
			{
				report.Append("  [FAIL] a scratch directory could not be created, so nothing could be round-tripped\n");
				report.Append("SUMMARY: 0 of 1 check(s) passed\n");
				reportText = report.ToString();
				return 1;
			}

			try
			{
				string projectPath = Path.Combine(scratchDirectory, "RoundTrip.vproject");

				VspProject project = new VspProject
				{
					ProjectName = "RoundTripProject",
					ProjectVersion = "2.3.4",
					GameAssemblyFileName = "Game.dll",
					DefaultSceneAssetPath = "Scenes/Main.assets",
					ShaderSourceDirectory = "ShaderSources",
					AssetDirectory = "AssetRoot",
					SourceDirectory = "SourceRoot",
					OutputDirectory = "RunRoot",
				};
				project.Generation.TargetPlatform = "x64";
				project.Generation.TargetConfiguration = "Release";
				project.Generation.CompileShadersAtBuild = false;
				project.Generation.EditorEnabledByDefault = true;
				project.Packaging.OutputDirectory = "Packaged";
				project.Packaging.Directories.Add(new PackagingEntry("Shaders", "Shaders"));
				project.Packaging.Directories.Add(new PackagingEntry("Assets", "Content"));
				project.Packaging.Files.Add(new PackagingEntry("Game.dll", "Game.dll"));
				project.Packaging.Files.Add(new PackagingEntry("Config/Game.vproject", "Game.vproject"));

				Check(VspProjectFile.Save(projectPath, project, out string _) && File.Exists(projectPath),
					"a project is written to a .vproject file");

				bool didLoad = VspProjectFile.TryLoad(projectPath, out VspProject reloaded, out string _);
				Check(didLoad, "the written .vproject file is read back");

				Check(reloaded.ProjectName == project.ProjectName && reloaded.ProjectVersion == project.ProjectVersion,
					"the project's name and version survive the round trip");
				Check(reloaded.GameAssemblyFileName == project.GameAssemblyFileName &&
					reloaded.DefaultSceneAssetPath == project.DefaultSceneAssetPath,
					"the game assembly and the default scene survive the round trip");
				Check(reloaded.ShaderSourceDirectory == project.ShaderSourceDirectory &&
					reloaded.AssetDirectory == project.AssetDirectory &&
					reloaded.SourceDirectory == project.SourceDirectory &&
					reloaded.OutputDirectory == project.OutputDirectory,
					"every path member survives the round trip");
				Check(reloaded.Generation.TargetPlatform == project.Generation.TargetPlatform &&
					reloaded.Generation.TargetConfiguration == project.Generation.TargetConfiguration &&
					reloaded.Generation.CompileShadersAtBuild == project.Generation.CompileShadersAtBuild &&
					reloaded.Generation.EditorEnabledByDefault == project.Generation.EditorEnabledByDefault,
					"every generation member survives the round trip");
				Check(reloaded.Packaging.OutputDirectory == project.Packaging.OutputDirectory &&
					reloaded.Packaging.Directories.Count == 2 && reloaded.Packaging.Files.Count == 2 &&
					reloaded.Packaging.Directories[1].Source == "Assets" && reloaded.Packaging.Directories[1].Destination == "Content" &&
					reloaded.Packaging.Files[0].Source == "Game.dll",
					"every packaging member survives the round trip");
				Check(VspProjectFile.ToJson(reloaded) == VspProjectFile.ToJson(project),
					"writing the reloaded project produces the same document");

				// A member that is missing keeps its default and is counted - the same
				// contract the game's own project parameters follow.
				string minimalPath = Path.Combine(scratchDirectory, "Minimal.vproject");
				File.WriteAllText(minimalPath, "{ \"project\": { \"name\": \"Minimal\" } }");
				bool didLoadMinimal = VspProjectFile.TryLoad(minimalPath, out VspProject minimal, out string _);
				Check(didLoadMinimal &&
					minimal.ProjectName == "Minimal" &&
					minimal.ProjectVersion == VspProject.Defaults.ProjectVersion &&
					minimal.Generation.TargetPlatform == VspProject.Defaults.Generation.TargetPlatform,
					"a member a file does not state keeps its built-in default");

				// WHAT FOLLOWS PRINTS ENGINE ERRORS ON PURPOSE. The checks below feed
				// a corrupt .vproject and a missing one
				// the reader input it must REFUSE, and the engine prints an error where it
				// detects one (that is the rule this whole codebase follows), so a run of
				// these self-tests logs errors that are deliberate and pass. The line below
				// is what tells a reader - and a log checker - which is which.
				Debug.Log("Editor: the errors logged until the next check summary are DELIBERATE: "
					+ "the self-test is proving that bad input is refused.");
				// A file that is not JSON at all is refused, not half-read.
				string brokenPath = Path.Combine(scratchDirectory, "Broken.vproject");
				File.WriteAllText(brokenPath, "{ this is not json ");
				Check(!VspProjectFile.TryLoad(brokenPath, out VspProject _, out string _),
					"a project file that is not JSON is refused");

				// A missing file is refused with the reason, never an exception.
				Check(!VspProjectFile.TryLoad(Path.Combine(scratchDirectory, "Absent.vproject"), out VspProject _, out string missingError) &&
					missingError.Length > 0,
					"a missing project file is refused with a reason");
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
