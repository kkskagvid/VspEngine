using System;

namespace VspEngine.Rendering
{
	/// <summary>
	/// Base class of every render pipeline. A pipeline owns the rendering flow of
	/// a frame: it decides which passes run, which state they set and what they
	/// draw, using only the wrapped graphics API through the command buffer of
	/// the context it is handed.
	///
	/// The active pipeline is chosen by <see cref="RenderPipelineManager"/>; the
	/// engine installs a default one at startup, and a game assembly replaces it
	/// whenever it wants its own flow.
	/// </summary>
	public abstract class RenderPipeline : IDisposable
	{
		/// <summary>
		/// The camera this pipeline renders the frame from, or null for a frame
		/// nobody looks at.
		///
		/// The engine asks for it BEFORE it opens the frame, because the frame needs
		/// it: the camera block a shader reads is filled from it, and the sky is
		/// painted with it. A pipeline that creates its resources on demand is
		/// therefore asked once before its first Render - which is exactly when it
		/// should build them.
		/// </summary>
		public virtual Camera? Camera => null;

		public virtual bool DrawSky => true;

		// Runs before gathering the draw list, choosing the camera and allocating frame targets.
		public virtual void PrepareFrame() { }

		/// <summary>
		/// The POST-PROCESSING chain the frame runs after this pipeline's own
		/// passes, or null for a pipeline that draws straight into the frame.
		///
		/// When there is one, the engine renders the pipeline's passes into an
		/// OFFSCREEN target instead of the back buffer and hands that target to the
		/// chain, so an effect can sample what the pipeline drew. The chain's own
		/// intermediate passes run on targets of its own, and its last step draws
		/// into the frame's back buffer - which the engine opens for it, exactly as
		/// it opens the pass the pipeline's passes ran in.
		/// </summary>
		public virtual PostProcessStack? PostProcess => null;

		/// <summary>
		/// Runs the frame's OFF-SCREEN prepasses, BEFORE the engine opens the frame's
		/// own render pass. A shadow map is the reason this exists: it is a pass of
		/// its own on a render target, and a pass may only be opened while no other
		/// pass is, so it has to happen before the frame's pass - which is exactly
		/// where the engine calls this.
		///
		/// What a prepass leaves behind is frame state, not pixels: the shadow pass
		/// hands its map to the frame (<see cref="CommandBuffer.SetShadowMap"/>), and
		/// every lit draw of the frame then reads it. A pipeline without prepasses
		/// does nothing here, which is the default.
		/// </summary>
		public virtual void RenderPrepasses(ScriptableRenderContext context) { }

		/// <summary>
		/// Builds and records the frame's passes into whatever target the engine
		/// chose: the back buffer for a pipeline with no post-processing chain, or
		/// an offscreen target its chain then reads.
		/// </summary>
		public abstract void Render(ScriptableRenderContext context);

		/// <summary>Releases the graphics resources the pipeline created.</summary>
		public virtual void Dispose() { }
	}
}
