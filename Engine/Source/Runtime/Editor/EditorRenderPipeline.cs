using System;

using VspEngine;
using VspEngine.Rendering;

namespace VspEditor
{
	/// <summary>
	/// THE EDITOR'S OWN PIPELINE, for the runs where the editor IS the application.
	///
	/// A run that installs no pipeline is still framed by the engine - it opens the
	/// pass, paints the sky and draws the interface - but it has NO CAMERA, so there
	/// is no sky to paint and nothing to look at. This pipeline is what gives such a
	/// run the SCENE's own camera as the frame's.
	///
	/// IT RECORDS NO PASSES OF ITS OWN, and that is the point: an editor's window is
	/// the sky, the two view pictures and the panels over them, and the pictures are
	/// drawn by the editor's own off-screen passes
	/// (<c>RenderPipelineManager.FramePrepassHook</c>, see
	/// <see cref="EditorApplication"/>), which run whether or not the run has a game
	/// pipeline. A viewport that depended on being the run's pipeline would stop
	/// working the moment a game opened the editor over its own run.
	///
	/// Nothing here throws: a scene with no camera reports null and the engine opens
	/// the frame without one.
	/// </summary>
	internal sealed class EditorRenderPipeline : RenderPipeline
	{
		/// <summary>
		/// The camera the FRAME is looked at with: the scene's own, so the sky behind the
		/// editor matches the scene the editor is editing.
		/// </summary>
		public override Camera? Camera => VspEngine.Camera.GetMainCamera();

		/// <summary>Records nothing: everything the editor draws is an off-screen pass.</summary>
		public override void Render(ScriptableRenderContext context)
		{
		}
	}
}
