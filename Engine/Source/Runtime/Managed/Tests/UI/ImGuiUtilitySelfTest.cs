using VspEngine.UI.IMGUI;

namespace VspTests
{
	/// <summary>
	/// THE IMMEDIATE-MODE UI LAYER answers for itself here.
	///
	/// The suite itself lives IN THE ENGINE (<c>IMGUIUtility.SelfTest.cs</c>) because
	/// the engine is what the demo run asks, and this is the second caller: register
	/// it with the test assembly so an EDITOR run covers the controls too - the run
	/// that does not draw a game's frame still draws the editor's, and it is the same
	/// controls.
	///
	/// TWO SUITES, because one of them logs on purpose: the happy-path checks keep
	/// their log clean, and the refusals - a frame opened twice, text that is not a
	/// number - are exactly the calls that must LOG the reason they were rejected.
	/// </summary>
	internal static class ImGuiUtilitySelfTest
	{
		/// <summary>What every control draws and what every gesture means.</summary>
		public static int Run(out string reportText)
		{
			return IMGUIUtility.RunSelfTest(out reportText);
		}

		/// <summary>
		/// The refusals. The deliberate [ERROR] lines are ANNOUNCED first, the way the
		/// editor's other suites announce theirs, so a reader of the log knows the
		/// errors between here and the summary are the test working.
		/// </summary>
		public static int RunRefusals(out string reportText)
		{
			VspEngine.Debug.Log("IMGUIUtility: the errors logged until the next check summary are DELIBERATE: "
				+ "the self-test is proving that bad input is refused.");
			return IMGUIUtility.RunRefusalSelfTest(out reportText);
		}
	}
}
