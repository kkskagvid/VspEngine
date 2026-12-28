using System;

namespace VspEngine.Rendering
{
	/// <summary>
	/// THE SEAM BETWEEN THE ENGINE'S FRAME AND THE INTERFACE.
	///
	/// THE PROBLEM IT SOLVES. The engine's frame draws the interface inside the
	/// frame it opens (after the pipeline's passes, before the pass is closed), so
	/// <see cref="RenderPipelineManager"/> is the one caller of the UI system. The
	/// UI wrapper, however, is its own module (Engine.Managed.UI) and REFERENCES
	/// the engine: the engine must not reference it back, or the modules would
	/// depend on each other. The frame therefore cannot name UiSystem.
	///
	/// THE ANSWER IS THIS TABLE. It holds the two calls the frame makes - draw the
	/// interface into the frame, and release the interface's device resources -
	/// and Engine.Managed.UI installs them from its <see cref="IManagedModule"/>
	/// bootstrap when the native host loads it. Until it is loaded the frame is an
	/// ordinary frame without an interface; a run whose manifest omits the UI
	/// module therefore still runs and simply draws no interface.
	///
	/// The engine owns the calls: nothing else writes these delegates.
	/// </summary>
	public static class UiFrameBridge
	{
		/// <summary>
		/// Draws the interface into the frame's open render pass. Handed the
		/// frame's command buffer and backbuffer size; returns true when an
		/// interface was drawn, exactly like UiSystem.RenderFrame it forwards to.
		/// Null until Engine.Managed.UI is loaded.
		/// </summary>
		public static Func<CommandBuffer, int, int, bool>? RenderFrame { get; set; }

		/// <summary>Draws game canvases into the embedded scene image before the editor overlay.</summary>
		public static Func<CommandBuffer, int, int, bool>? RenderSceneFrame { get; set; }

		/// <summary>
		/// Releases the interface's graphics resources. Called while the graphics
		/// backend is still alive, exactly like the frame's own pipeline is.
		/// Null until Engine.Managed.UI is loaded.
		/// </summary>
		public static Action? Release { get; set; }
	}
}
