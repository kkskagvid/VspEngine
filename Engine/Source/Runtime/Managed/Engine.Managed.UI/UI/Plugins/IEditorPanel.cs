using VspEngine.UI.IMGUI;

namespace VspEngine.UI.Plugins
{
	/// <summary>
	/// WHAT AN EDITOR PANEL PLUGIN ANSWERS FOR.
	///
	/// A plugin is an OPTIONAL assembly next to the executable that the editor
	/// discovers when it starts (for example Engine.Managed.Profiler.dll). It is
	/// loaded into the editor's own load context and drawn by the editor as a
	/// panel inside the editor's frame, so it can use the UI wrapper's controls
	/// without the editor or the engine ever referencing the plugin.
	///
	/// The direction is one way: a plugin references the UI wrapper (this
	/// contract), the editor references the UI wrapper, and the editor names the
	/// plugin only through this interface.
	/// </summary>
	public interface IEditorPanel
	{
		/// <summary>The panel's caption, e.g. "Profiler": what its title bar shows.</summary>
		string Title { get; }

		/// <summary>
		/// Draws the panel into the frame the immediate-mode layer has open. The
		/// editor owns the rectangle; the panel draws itself inside it and keeps
		/// whatever state it needs between frames.
		/// </summary>
		void Draw(IMGUIUtility ui, UiRect bounds, Font? font);
	}
}
