namespace VspEngine.Rendering
{
	/// <summary>
	/// One POST-PROCESSING EFFECT. An effect is a step of the frame that runs
	/// after the pipeline's own passes and looks at what they drew, which is what
	/// a bloom, a colour grade or an ambient-occlusion pass is.
	///
	/// An effect has two halves, because a chain of them has to be built out of
	/// render passes and a frame has only one back-buffer pass:
	///
	///   * <see cref="RenderIntermediate"/> runs BEFORE the back buffer's pass is
	///     opened. An effect that needs its own targets - a bright pass, a blur -
	///     opens and closes their passes here, and leaves the result in a target of
	///     its own.
	///   * <see cref="Composite"/> runs INSIDE the back buffer's pass, which the
	///     engine has already opened, and draws the finished picture. It must NOT
	///     open or close a render pass of its own; it records draws.
	///
	/// An effect that needs no intermediate step overrides only the half it needs.
	/// </summary>
	public abstract class PostProcessEffect : System.IDisposable
	{
		/// <summary>The effect's name, as it is reported in the log.</summary>
		public abstract string Name { get; }

		/// <summary>False takes the effect out of the chain without releasing it.</summary>
		public bool IsEnabled { get; set; } = true;

		/// <summary>
		/// Runs the effect's own passes, on its own targets, before the back
		/// buffer's pass is opened. Doing nothing is a valid implementation.
		/// </summary>
		public virtual void RenderIntermediate(PostProcessContext context) { }

		/// <summary>
		/// Records the effect's final draw into the back buffer's pass, which the
		/// engine has already opened. Doing nothing leaves the scene as it was.
		/// </summary>
		public virtual void Composite(PostProcessContext context) { }

		/// <summary>Releases the targets and pipelines the effect created.</summary>
		public virtual void Dispose() { }
	}
}
