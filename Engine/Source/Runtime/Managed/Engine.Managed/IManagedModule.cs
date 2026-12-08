namespace VspEngine
{
	/// <summary>
	/// ENTRY POINT OF A MANAGED MODULE THAT IS NOT THE GAME.
	///
	/// The native host loads the manifest's assemblies one at a time through the
	/// bridge's LoadAssembly entry point; right after an assembly is loaded, the
	/// bridge instantiates every concrete <see cref="IManagedModule"/> it declares
	/// (in that assembly) and calls <see cref="OnLoad"/> exactly once, before any
	/// of the module's other code runs.
	///
	/// WHY IT EXISTS. The engine's frame still draws the interface, but the
	/// interface's wrapper is a module of its own (Engine.Managed.UI) that the
	/// engine must not reference - the dependency goes UI -> engine, never back.
	/// Engine.Managed.UI implements this interface to hand the frame its
	/// frame/interface bridge (see <see cref="Rendering.UiFrameBridge"/>): the
	/// engine then draws the interface without ever naming the UI assembly.
	///
	/// A module that does not implement it is ordinary: the game assembly, the
	/// editor and the test assembly are all loaded this way and declare no
	/// module bootstrap.
	/// </summary>
	public interface IManagedModule
	{
		/// <summary>
		/// Called once, right after the module's assembly was loaded into the
		/// bridge's load context. Throwing is contained by the bridge and reported
		/// in the engine log; it never fails the load.
		/// </summary>
		void OnLoad();

		/// <summary>
		/// Called once, when the run starts shutting down and BEFORE any script
		/// instance is destroyed (NativeBridge.NotifyAppExit), in reverse load
		/// order. This is where a module drops the bridges and static state that
		/// must not outlive the run.
		///
		/// It has a DEFAULT implementation on purpose: the interface predates the
		/// ordered-shutdown slot, and a module that owns nothing to release needs
		/// no change. Throwing is contained by the bridge and reported in the
		/// engine log; it never fails the shutdown.
		/// </summary>
		void OnUnload()
		{
		}
	}
}
