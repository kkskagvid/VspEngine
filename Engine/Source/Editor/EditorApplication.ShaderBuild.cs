using System;
using System.IO;
using System.Globalization;
using VspEngine;

namespace VspEditor
{
	public static partial class EditorApplication
	{
		// -----------------------------------------------------------------
		// The shader build, through BuildTool
		// -----------------------------------------------------------------

		/// <summary>The signature of the scene the shaders were last compiled for, or null.</summary>
		public static string? LastCompiledSceneSignature { get; private set; }

		/// <summary>
		/// THE SCENE-CHANGE TRIGGER: whenever the scene the editor shows is not the one
		/// the shaders were last built for, the shaders are built again. The signature is
		/// what "the same scene" means - the objects, their parents, their names and their
		/// components - so a frame that changed nothing does not build anything.
		/// </summary>
		private static void UpdateShaderBuildForScene()
		{
			string signature = ShaderBuild.ComputeSceneSignature(currentScene);
			if (!ShaderBuild.ShouldRecompileScene(signature, LastCompiledSceneSignature))
			{
				return;
			}

			// The signature is remembered BEFORE the build, whether or not it succeeds: an
			// editor that retried a broken build every frame would spend the whole session
			// in the compiler.
			LastCompiledSceneSignature = signature;
			ShaderBuild.Recompile("the scene changed");
		}

		/// <summary>
		/// THE EDITOR'S HALF OF "VspEditor works in coordination with BuildTool": the
		/// shaders of the project are compiled by running the build tool, because the
		/// compiler itself is a build-time program and the runtime only loads what it
		/// wrote.
		///
		/// Nothing throws: a tool that is not there, a compiler that is not there, a
		/// timeout or a non-zero exit is LOGGED inside the call that detected it and
		/// reported as false - the editor keeps running, with the shaders it already has.
		/// </summary>
		public static class ShaderBuild
		{
			/// <summary>The build tool's file name; it sits next to the run's executable.</summary>
			public static readonly string ToolFileName =
				"BuildTool.dll";

			/// <summary>The cross compiler's file name; it sits next to the executable too.</summary>
			public static readonly string CompilerFileName =
				"HLSLCC.exe";

			/// <summary>How long a shader build may take before it is given up on.</summary>
			public static readonly int TimeoutMilliseconds = 120000;

			/// <summary>True when the project asked for its shaders to be compiled as part of a build.</summary>
			public static bool IsEnabled => Project.Current.Build.CompileShadersAtBuild;

			private static System.Diagnostics.Process? s_pProcess;
			private static System.Threading.Tasks.Task<string>? s_pDiagnostics;
			private static string? s_sPendingReason;
			private static string s_sActiveReason = string.Empty;
			private static long s_iRequestedAt;
			private static long s_iStartedAt;
			public static bool IsCompiling => s_pProcess != null || s_sPendingReason != null;

			/// <summary>Queues a debounced shader build and returns whether the request was accepted.</summary>
			public static bool Recompile(string reason)
			{
				if (!IsEnabled) return false;
				s_sPendingReason = reason;
				s_iRequestedAt = Environment.TickCount64;
				return true;
			}

			internal static void Tick()
			{
				if (s_pProcess != null)
				{
					try
					{
						if (!s_pProcess.HasExited)
						{
							if (Environment.TickCount64 - s_iStartedAt <= TimeoutMilliseconds) return;
							s_pProcess.Kill(true);
							Debug.LogError("Shader compilation exceeded its time limit");
						}
						else
						{
							if (s_pDiagnostics?.IsCompleted != true) return;
							bool bSuccess = s_pProcess.ExitCode == 0;
							if (bSuccess)
							{
								RefreshInspectorResources();
								Debug.Log("Shaders compiled for " + s_sActiveReason);
							}
							else Debug.LogError("Shader compilation failed. " + s_pDiagnostics.GetAwaiter().GetResult().Trim());
							Notify(bSuccess ? "Shader build completed" : "Shader build failed. See Console");
						}
					}
					catch (Exception pError) { Debug.LogError("Shader build failed. " + pError.Message); }
					s_pProcess.Dispose();
					s_pProcess = null;
					s_pDiagnostics = null;
				}
				if (s_sPendingReason == null || Environment.TickCount64 - s_iRequestedAt < 400) return;
				string sReason = s_sPendingReason;
				s_sPendingReason = null;
				StartBuild(sReason);
			}

			internal static void Shutdown()
			{
				s_sPendingReason = null;
				try { if (s_pProcess is { HasExited: false }) s_pProcess.Kill(true); }
				catch (Exception pError) { Debug.LogWarning("Could not stop shader compiler. " + pError.Message); }
				s_pProcess?.Dispose();
				s_pProcess = null;
				s_pDiagnostics = null;
			}

			private static bool StartBuild(string reason)
			{
				if (!IsEnabled)
				{
					Debug.Log("Editor: the project disabled shader compilation (compileShadersAtBuild is false), "
						+ "so the shaders were left as they are for " + reason + ".");
					return false;
				}

				string executableDirectory = VspEngine.Application.ExecutableDirectory;
				if (string.IsNullOrEmpty(executableDirectory))
				{
					Debug.LogError("Editor: the run does not know its own executable directory, so the shaders "
						+ "could not be recompiled for " + reason + ".");
					return false;
				}

				string toolPath = Path.Combine(executableDirectory, ToolFileName);
				if (!File.Exists(toolPath))
				{
					Debug.LogError("Editor: '" + toolPath + "' does not exist, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string compilerPath = Path.Combine(executableDirectory, CompilerFileName);
				if (!File.Exists(compilerPath))
				{
					Debug.LogError("Editor: '" + compilerPath + "' does not exist, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string shaderSourceDirectory = ResolveShaderSourceDirectory(executableDirectory);
				if (string.IsNullOrEmpty(shaderSourceDirectory))
				{
					Debug.LogError("Editor: no shader source directory could be found, so the shaders could not be "
						+ "recompiled for " + reason + ".");
					return false;
				}

				string shaderOutputDirectory = Path.Combine(executableDirectory, "Shaders");
				int shaderFileCount = CountShaderFiles(shaderSourceDirectory);

				try
				{
					System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo("dotnet")
					{
						UseShellExecute = false,
						CreateNoWindow = true,
						RedirectStandardError = true,
						WorkingDirectory = executableDirectory,
					};
					startInfo.ArgumentList.Add(toolPath);
					startInfo.ArgumentList.Add("shaders");
					startInfo.ArgumentList.Add("--config");
					startInfo.ArgumentList.Add(Project.Current.Build.TargetConfiguration);
					startInfo.ArgumentList.Add("--platform");
					startInfo.ArgumentList.Add(Project.Current.Build.TargetPlatform);
					startInfo.ArgumentList.Add("--output");
					startInfo.ArgumentList.Add(executableDirectory);
					startInfo.ArgumentList.Add("--shader-source");
					startInfo.ArgumentList.Add(shaderSourceDirectory);
					startInfo.ArgumentList.Add("--hlslcc");
					startInfo.ArgumentList.Add(compilerPath);

					s_pProcess = System.Diagnostics.Process.Start(startInfo);
					if (s_pProcess == null) return false;
					s_pDiagnostics = s_pProcess.StandardError.ReadToEndAsync();
					s_iStartedAt = Environment.TickCount64;
					s_sActiveReason = reason;
				}
				catch (Exception exception)
				{
					Debug.LogError("Editor: BuildTool could not be run (" + exception.Message
						+ "), so the shaders could not be recompiled for " + reason + ".");
					return false;
				}

				Debug.Log($"Editor: BuildTool [{s_pProcess.Id}] shaders started for {reason}: "
					+ shaderFileCount + " shader file(s) into '" + shaderOutputDirectory + "'.");
				return true;
			}

			/// <summary>
			/// WHERE THE SHADER SOURCES ARE: the project's own shader source directory when
			/// the project names one that exists, and the run directory's shader folder
			/// otherwise - which is where a staged run keeps the .vsf files the compiler
			/// reads. Empty when neither exists.
			/// </summary>
			public static string ResolveShaderSourceDirectory(string executableDirectory)
			{
				string projectShaderDirectory = Project.Current.GetShaderSourceDirectoryPath();
				if (!string.IsNullOrEmpty(projectShaderDirectory) && CountShaderFiles(projectShaderDirectory) > 0)
				{
					return projectShaderDirectory;
				}

				string runShaderDirectory = Path.Combine(executableDirectory, "Shaders");
				return Directory.Exists(runShaderDirectory) ? runShaderDirectory : string.Empty;
			}

			/// <summary>How many .vsf files a directory holds, at any depth.</summary>
			public static int CountShaderFiles(string directory)
			{
				try
				{
					return Directory.Exists(directory)
						? Directory.GetFiles(directory, "*.vsf", SearchOption.AllDirectories).Length
						: 0;
				}
				catch (Exception exception)
				{
					Debug.LogWarning("Editor: '" + directory + "' could not be read for .vsf files: " + exception.Message);
					return 0;
				}
			}

			/// <summary>
			/// A SCENE'S SIGNATURE: one string over the objects, their parent links, their
			/// names and the components they carry. Two captures that describe the same
			/// scene produce the same string, and any structural change to the scene
			/// produces a different one - which is what makes "the scene changed" a fact
			/// rather than a guess.
			/// </summary>
			public static string ComputeSceneSignature(SceneRecord scene)
			{
				System.Text.StringBuilder builder = new System.Text.StringBuilder(scene.Objects.Count * 32);
				builder.Append(scene.Objects.Count).Append(';');
				for (int objectIndex = 0; objectIndex < scene.Objects.Count; ++objectIndex)
				{
					SceneObjectRecord objectRecord = scene.Objects[objectIndex];
					builder.Append(objectRecord.GameObjectHandle).Append(':')
						.Append(objectRecord.ParentGameObjectHandle).Append(':')
						.Append(objectRecord.Name).Append(':');
					for (int componentIndex = 0; componentIndex < objectRecord.Components.Count; ++componentIndex)
					{
						builder.Append(objectRecord.Components[componentIndex].ComponentType).Append(',');
					}
					builder.Append('|');
				}
				return builder.ToString();
			}

			/// <summary>
			/// WHETHER A SCENE IS A DIFFERENT SCENE from the one the shaders were built for:
			/// true when the signature changed, false when it did not. The FIRST capture of
			/// a session (nothing built yet) is a change by definition - the editor opened a
			/// scene, and its shaders should be the ones that scene describes.
			/// </summary>
			public static bool ShouldRecompileScene(string signature, string? lastSignature) =>
				!string.Equals(signature, lastSignature, StringComparison.Ordinal);
		}


	}
}
