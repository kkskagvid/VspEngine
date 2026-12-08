using System;
using System.IO;
using System.Text;

using VspEditor;

using VspEngine;

namespace VspTests
{
	/// <summary>
	/// ASKS THE SHADER BUILD TO ANSWER FOR ITSELF.
	///
	/// THE ROADMAP'S ITEM 2 IS TWO FACTS: VspBuildTool compiles shaders, and the
	/// editor recompiles them when the scene changes or a game is playtested. The
	/// first fact is the build tool's own acceptance run (RunAcceptance.VspBuildTool.ps1,
	/// which really runs the compiler); what is checked HERE is the editor's half,
	/// headlessly - because it is the half that decides WHEN a build happens:
	///
	///   * a scene's SIGNATURE changes when the scene changes and stays the same when
	///     it does not, so "the scene changed" is a fact rather than a guess;
	///   * the first capture of a session asks for a build, an unchanged scene does
	///     not, and a changed one does;
	///   * the tool the editor drives and the compiler it passes it are STAGED next to
	///     the executable, and the shader sources are where the editor looks for them;
	///   * the project's own compile-at-build flag is what gates it.
	///
	/// Returns the number of checks that FAILED and fills <paramref name="reportText"/>
	/// with one line per check plus the summary.
	/// </summary>
	public static class ShaderBuildSelfTest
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

			SceneRecord scene = MakeScene((1u, 0u, "Cube", new[] { "MeshFilter" }));
			string signature = EditorApplication.ShaderBuild.ComputeSceneSignature(scene);

			// 1 - the same scene is the same signature.
			string sameSignature = EditorApplication.ShaderBuild.ComputeSceneSignature(
				MakeScene((1u, 0u, "Cube", new[] { "MeshFilter" })));
			Check(string.Equals(signature, sameSignature, StringComparison.Ordinal),
				"a scene that did not change has the same build signature");

			// 2 - an object that appears is a change.
			string withAddedObject = EditorApplication.ShaderBuild.ComputeSceneSignature(
				MakeScene(
					(1u, 0u, "Cube", new[] { "MeshFilter" }),
					(2u, 0u, "Sun", Array.Empty<string>())));
			Check(!string.Equals(withAddedObject, signature, StringComparison.Ordinal),
				"an object that appears in the scene changes its build signature");

			// 3 - a rename is a change.
			string withRenamedObject = EditorApplication.ShaderBuild.ComputeSceneSignature(
				MakeScene((1u, 0u, "Renamed Cube", new[] { "MeshFilter" })));
			Check(!string.Equals(withRenamedObject, signature, StringComparison.Ordinal),
				"an object that is renamed changes the scene's build signature");

			// 4 - a component that appears, and a parent link that changes, are changes
			//     too: the signature describes what the scene is MADE OF.
			string withAddedComponent = EditorApplication.ShaderBuild.ComputeSceneSignature(
				MakeScene((1u, 0u, "Cube", new[] { "MeshFilter", "MeshRenderer" })));
			string withChangedParent = EditorApplication.ShaderBuild.ComputeSceneSignature(
				MakeScene(
					(1u, 0u, "Stage", Array.Empty<string>()),
					(2u, 1u, "Cube", new[] { "MeshFilter" })));
			Check(!string.Equals(withAddedComponent, signature, StringComparison.Ordinal) &&
				!string.Equals(withChangedParent, signature, StringComparison.Ordinal),
				"a component that appears and a parent link that changes both change the signature");

			// 5 - the FIRST capture of a session asks for a build: nothing has been built
			//     for the scene the editor just opened.
			Check(EditorApplication.ShaderBuild.ShouldRecompileScene(signature, null),
				"a scene nothing has been built for asks for a shader build");

			// 6 - an unchanged scene does NOT ask for another build, which is what keeps
			//     the compiler out of every frame that changed nothing.
			Check(!EditorApplication.ShaderBuild.ShouldRecompileScene(signature, signature),
				"a scene that did not change asks for no shader build");

			// 7 - a changed scene asks for one.
			Check(EditorApplication.ShaderBuild.ShouldRecompileScene(withAddedObject, signature),
				"a changed scene asks for a shader build");

			// 8 - THE RUN STAGES WHAT THE EDITOR DRIVES: the build tool it runs and the
			//     cross compiler it passes to it both sit next to the executable.
			string executableDirectory = VspEngine.Application.ExecutableDirectory;
			bool hasTool = !string.IsNullOrEmpty(executableDirectory) &&
				File.Exists(Path.Combine(executableDirectory, EditorApplication.ShaderBuild.ToolFileName));
			bool hasCompiler = !string.IsNullOrEmpty(executableDirectory) &&
				File.Exists(Path.Combine(executableDirectory, EditorApplication.ShaderBuild.CompilerFileName));
			Check(hasTool && hasCompiler,
				"the build tool and the HLSL compiler the editor drives are staged next to the executable [tool="
					+ hasTool + " compiler=" + hasCompiler + "]");

			// 9 - and the SHADER SOURCES are where the editor looks for them: the
			//     project's shader directory, or the run directory's shader folder.
			string shaderSourceDirectory = EditorApplication.ShaderBuild.ResolveShaderSourceDirectory(executableDirectory);
			int shaderFileCount = EditorApplication.ShaderBuild.CountShaderFiles(shaderSourceDirectory);
			Check(shaderSourceDirectory.Length > 0 && shaderFileCount > 0,
				"the shader sources the editor compiles are found and hold .vsf files [directory='"
					+ shaderSourceDirectory + "' files=" + shaderFileCount + "]");

			// 10 - the PROJECT decides whether the editor builds at all, and a project
			//      that turned it off is refused without running anything.
			Project previousProject = Project.Current;
			try
			{
				Project noBuildProject = Project.Defaults.Clone();
				noBuildProject.ProjectName = "ShaderBuildSelfTest";
				noBuildProject.Build.CompileShadersAtBuild = false;
				Project.Publish(noBuildProject);

				bool wasDisabled = !EditorApplication.ShaderBuild.IsEnabled;
				bool didRefuse = !EditorApplication.ShaderBuild.Recompile("the shader build suite asked");
				Check(wasDisabled && didRefuse,
					"a project that disabled shader compilation is not built by the editor");
			}
			finally
			{
				Project.Publish(previousProject);
			}

			report.Append("SUMMARY: ").Append(checkCount - failedCheckCount).Append(" of ").Append(checkCount).Append(" check(s) passed\n");
			reportText = report.ToString();
			return failedCheckCount;
		}

		/// <summary>Builds a scene record out of the objects a check needs, in order.</summary>
		private static SceneRecord MakeScene(params (uint Handle, uint ParentHandle, string Name, string[] Components)[] objects)
		{
			SceneRecord scene = new SceneRecord();
			for (int objectIndex = 0; objectIndex < objects.Length; ++objectIndex)
			{
				SceneObjectRecord record = new SceneObjectRecord
				{
					Name = objects[objectIndex].Name,
					GameObjectHandle = objects[objectIndex].Handle,
					ParentGameObjectHandle = objects[objectIndex].ParentHandle,
				};

				for (int componentIndex = 0; componentIndex < objects[objectIndex].Components.Length; ++componentIndex)
				{
					record.Components.Add(new SceneComponentRecord { ComponentType = objects[objectIndex].Components[componentIndex] });
				}

				scene.Objects.Add(record);
			}
			return scene;
		}
	}
}
