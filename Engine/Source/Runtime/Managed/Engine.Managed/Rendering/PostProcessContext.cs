namespace VspEngine.Rendering
{
	/// <summary>
	/// What a POST-PROCESSING EFFECT is handed when it runs: the command buffer
	/// it records into, the frame's context, and the image the scene was rendered
	/// into.
	///
	/// The source is what makes post-processing possible at all: the engine
	/// renders the pipeline's passes into an offscreen <see cref="RenderTarget"/>
	/// when a pipeline has a chain, and hands that target over, so an effect
	/// samples the finished picture instead of being inside the pass that drew it.
	/// <see cref="SourceColorBindlessSlot"/> and <see cref="SourceDepthBindlessSlot"/>
	/// are the slots a shader reads it through.
	/// </summary>
	public readonly struct PostProcessContext
	{
		internal PostProcessContext(
			CommandBuffer commandBuffer,
			ScriptableRenderContext renderContext,
			RenderTarget source,
			int sourceColorBindlessSlot,
			int sourceDepthBindlessSlot)
		{
			CommandBuffer = commandBuffer;
			RenderContext = renderContext;
			Source = source;
			SourceColorBindlessSlot = sourceColorBindlessSlot;
			SourceDepthBindlessSlot = sourceDepthBindlessSlot;
		}

		/// <summary>The command buffer the effect records its passes into.</summary>
		public CommandBuffer CommandBuffer { get; }

		/// <summary>The frame's own context: its draw list and its target size.</summary>
		public ScriptableRenderContext RenderContext { get; }

		/// <summary>The target the pipeline's passes were rendered into.</summary>
		public RenderTarget Source { get; }

		/// <summary>Bindless slot of the scene's colour, or -1.</summary>
		public int SourceColorBindlessSlot { get; }

		/// <summary>Bindless slot of the scene's depth, or -1 when the target has none.</summary>
		public int SourceDepthBindlessSlot { get; }

		/// <summary>Width of the image being processed, in pixels.</summary>
		public int Width => Source.Width;

		/// <summary>Height of the image being processed, in pixels.</summary>
		public int Height => Source.Height;
	}
}
