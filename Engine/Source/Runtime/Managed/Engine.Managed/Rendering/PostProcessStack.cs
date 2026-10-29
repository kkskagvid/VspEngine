using System.Collections.Generic;

namespace VspEngine.Rendering
{
	/// <summary>
	/// The POST-PROCESSING CHAIN of a frame: the effects a pipeline runs after its
	/// own passes, in the order they were added.
	///
	/// The engine drives it in two steps, because a frame's passes have to be
	/// ordered around the one back-buffer pass it gets:
	///
	///   1. <see cref="RenderIntermediate"/> runs every enabled effect's own
	///      passes, on their own targets, while the back buffer is not being
	///      drawn into;
	///   2. the engine opens the back buffer's pass and calls
	///      <see cref="Composite"/>, where every enabled effect records its final
	///      draw into that one pass.
	///
	/// A chain with no enabled effect is not a chain: <see cref="IsActive"/> is
	/// false and the engine renders straight into the back buffer, so a pipeline
	/// that disables its effects gets the direct path back with no other change.
	/// </summary>
	public sealed class PostProcessStack : System.IDisposable
	{
		private readonly List<PostProcessEffect> effects = new List<PostProcessEffect>();

		/// <summary>True when at least one effect would actually run.</summary>
		public bool IsActive
		{
			get
			{
				for (int effectIndex = 0; effectIndex < effects.Count; ++effectIndex)
				{
					if (effects[effectIndex].IsEnabled)
					{
						return true;
					}
				}
				return false;
			}
		}

		/// <summary>How many effects the chain holds, enabled or not.</summary>
		public int EffectCount => effects.Count;

		/// <summary>Adds an effect to the end of the chain.</summary>
		public void Add(PostProcessEffect effect)
		{
			if (effect == null)
			{
				Debug.LogError("Rendering.PostProcessStack: an effect cannot be null.");
				return;
			}

			effects.Add(effect);
		}

		/// <summary>Removes an effect from the chain and releases it.</summary>
		public bool Remove(PostProcessEffect effect)
		{
			if (effect == null || !effects.Remove(effect))
			{
				return false;
			}

			effect.Dispose();
			return true;
		}

		/// <summary>Removes every effect and releases them.</summary>
		public void Clear()
		{
			for (int effectIndex = 0; effectIndex < effects.Count; ++effectIndex)
			{
				effects[effectIndex].Dispose();
			}
			effects.Clear();
		}

		/// <summary>Runs every enabled effect's own passes.</summary>
		internal void RenderIntermediate(PostProcessContext context)
		{
			for (int effectIndex = 0; effectIndex < effects.Count; ++effectIndex)
			{
				PostProcessEffect effect = effects[effectIndex];
				if (!effect.IsEnabled)
				{
					continue;
				}

				effect.RenderIntermediate(context);
			}
		}

		/// <summary>Records every enabled effect's final draw into the open back-buffer pass.</summary>
		internal void Composite(PostProcessContext context)
		{
			for (int effectIndex = 0; effectIndex < effects.Count; ++effectIndex)
			{
				PostProcessEffect effect = effects[effectIndex];
				if (!effect.IsEnabled)
				{
					continue;
				}

				effect.Composite(context);
			}
		}

		/// <summary>Releases every effect in the chain.</summary>
		public void Dispose() => Clear();
	}
}
