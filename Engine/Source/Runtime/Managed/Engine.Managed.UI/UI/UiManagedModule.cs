using VspEngine;
using VspEngine.Rendering;

namespace VspEngine.UI
{
	/// <summary>
	/// THE UI MODULE'S BOOTSTRAP: what makes the interface part of a frame.
	///
	/// The native host loads Engine.Managed.UI.dll as one of the run's managed
	/// modules; the bridge calls <see cref="OnLoad"/> right after, and this is
	/// where the UI system hands the frame the two calls it makes (draw the
	/// interface, release its resources) through
	/// <see cref="UiFrameBridge"/>. The engine never names this assembly - the
	/// dependency stays UI -> engine - but the frame still draws the interface.
	///
	/// It is internal and instantiated by reflection: it is the assembly's entry
	/// point, not an API a game calls.
	/// </summary>
	internal sealed class UiManagedModule : IManagedModule
	{
		public void OnLoad()
		{
			UiFrameBridge.RenderFrame = UiSystem.RenderFrame;
			UiFrameBridge.RenderSceneFrame = UiSystem.RenderSceneFrame;
			UiFrameBridge.Release = UiSystem.Release;

			Debug.Log("Engine.Managed.UI: the interface module is loaded; the engine's frame now draws the interface.");
		}
	}
}
