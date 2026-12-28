using System.Text;

using VspEditor;

using VspEngine;
using VspEngine.UI.IMGUI;

namespace VspTests
{
	/// <summary>
	/// WHAT THIS ASSEMBLY CAN ANSWER FOR.
	///
	/// The suites that ask a module to answer for itself live here, in their own
	/// assembly, rather than being compiled into the code they test: the editor, the
	/// engine and the game carry no test code, and a run pays for a suite only when
	/// it loads this assembly.
	///
	/// THE DIRECTION OF THE DEPENDENCY IS THE WHOLE DESIGN. The tests reference
	/// VspEditor and VspEngine - never the other way round - so a module cannot name
	/// a suite; it can only run what was REGISTERED. This class is that one
	/// registration, and <see cref="SelfTestRegistry.GetSuites"/> is what a module
	/// reads.
	///
	/// The module initializer runs the moment the runtime loads this assembly, so a
	/// run that stages VspTests.dll has its suites without anyone having to call in.
	/// </summary>
	public static class RegisteredTests
	{
		/// <summary>
		/// Registers every suite once. It is IDEMPOTENT: the registry replaces a name
		/// that is already there, so running it twice cannot double the reports.
		/// </summary>
		public static void RegisterAll()
		{
			// Every suite reports the same way: a line per check plus a summary, which
			// the engine logs with the engine's own PASS/FAIL style.
			RegisterRunner("the YAML layer", YamlSelfTest.Run);
			RegisterRunner("the project configuration codec", VspProjectSelfTest.Run);
			RegisterRunner("the .meta codec", AssetMetaDataSelfTest.Run);
			RegisterRunner("the .assets scene codec", SceneAssetSelfTest.Run);
			RegisterRunner("the authoritative scene serialization", SceneSerializationSelfTest.Run);
			RegisterRunner("the editor's project operations", EditorSelfTest.Run);
			RegisterRunner("the play mode", PlayModeSelfTest.Run);
			RegisterRunner("the editor window", EditorWindowSelfTest.Run);
			RegisterRunner("the editor workspace", EditorWorkspaceTests.Run);
			RegisterRunner("the editor's windows and chrome", EditorUiSelfTest.Run);
			RegisterRunner("the shader build", ShaderBuildSelfTest.Run);
			RegisterRunner("the immediate-mode UI controls", ImGuiUtilityTests.Run);
			RegisterRunner("the immediate-mode UI controls' refusals", ImGuiUtilityTests.RunRefusals);
			RegisterRunner("the managed bridge and script exception containment", BridgeHostSelfTest.Run);
		}

		/// <summary>
		/// One suite, adapted to the registry's shape. The suite's own signature is
		/// <c>Run(out string reportText)</c> - the shape every self-test in this engine
		/// has - and the registry hands the report to a callback instead of an
		/// out-parameter, because a caller that runs SEVERAL suites wants to decide
		/// what to do with each report rather than receive only the last one.
		/// </summary>
		private static void RegisterRunner(string suiteName, SelfTestRunner runner)
		{
			SelfTestRegistry.Register(suiteName, sink =>
			{
				int failedCheckCount = runner(out string reportText);
				sink(reportText);
				return failedCheckCount;
			});
		}

		/// <summary>
		/// The shape every suite in this assembly has: the engine's self-test shape,
		/// one PASS/FAIL line per check plus a summary, and the number of checks that
		/// FAILED as the return value.
		/// </summary>
		private delegate int SelfTestRunner(out string reportText);
	}
}
