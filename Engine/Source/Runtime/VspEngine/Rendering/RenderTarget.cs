using System;

namespace VspEngine.Rendering
{
	/// <summary>
	/// An OFFSCREEN RENDER TARGET: an image a pass draws into and a shader then
	/// reads back. It is what makes a frame's pixels exist somewhere other than
	/// the window, and every effect that needs to look at what was rendered is
	/// built on it - a shadow map is a target whose DEPTH is read, a depth
	/// texture is the same thing, and a post-processing chain is a target whose
	/// COLOUR is sampled by the next pass.
	///
	/// A target always owns BOTH attachments: an engine pass declares a colour
	/// attachment and a depth attachment, and a target that had only one of them
	/// would need a second render pass and a second family of pipelines.
	/// <see cref="HasDepth"/> says whether the depth is PUBLISHED as a texture a
	/// shader may read; a colour-only target simply never samples it.
	///
	/// Each attachment has a BINDLESS SLOT (<see cref="ColorBindlessSlot"/> and
	/// <see cref="DepthBindlessSlot"/>), which is the whole hand-off to a shader:
	/// a pass puts the slot in its per-draw block and the shader indexes the same
	/// bindless array every texture of the frame lives in.
	///
	/// The engine owns the render pass a target is drawn with, and it keeps the
	/// target's size following the window: after a resize the engine rebuilds
	/// every live target, so <see cref="Width"/> and <see cref="Height"/> are read
	/// from the native target rather than cached here.
	///
	/// Nothing throws: a target that could not be created is invalid and the
	/// reason is in the engine log.
	/// </summary>
	public sealed class RenderTarget : IDisposable
	{
		/// <summary>Which attachment of a target a caller wants the bindless slot of.</summary>
		public enum Attachment
		{
			/// <summary>The image the pass writes its colours into.</summary>
			Color = 0,

			/// <summary>The depth image the pass tests against, and a shadow map IS.</summary>
			Depth = 1,
		}

		private int nativeHandle;
		private bool hasDepth;

		private RenderTarget(int handle, bool withDepth)
		{
			nativeHandle = handle;
			hasDepth = withDepth;
		}

		/// <summary>
		/// Creates a render target of the given size. Returns null when the engine
		/// refused it - the reason is already in the log.
		/// </summary>
		public static RenderTarget? Create(int width, int height, bool withDepth = true)
		{
			if (width <= 0 || height <= 0)
			{
				Debug.LogError("Rendering.RenderTarget: a target needs a size; "
					+ width + "x" + height + " was asked for.");
				return null;
			}

			int handle = RhiApi.VspRhi_CreateRenderTarget((uint)width, (uint)height, withDepth ? 1 : 0);
			if (handle == 0)
			{
				// The native side logged why; the caller only has to know it did not.
				return null;
			}

			Debug.Log("Rendering.RenderTarget: target " + width + "x" + height
				+ (withDepth ? " with a depth texture" : " without a depth texture") + " is ready.");
			return new RenderTarget(handle, withDepth);
		}

		/// <summary>The native handle; 0 once the target was released.</summary>
		public int NativeHandle => nativeHandle;

		/// <summary>True while the target is a live device resource.</summary>
		public bool IsValid => nativeHandle != 0;

		/// <summary>True when the depth attachment is published as a readable texture.</summary>
		public bool HasDepth => hasDepth;

		/// <summary>The target's current width, in pixels (the engine follows the window).</summary>
		public int Width => IsValid ? RhiApi.VspRhi_GetRenderTargetWidth(nativeHandle) : 0;

		/// <summary>The target's current height, in pixels.</summary>
		public int Height => IsValid ? RhiApi.VspRhi_GetRenderTargetHeight(nativeHandle) : 0;

		/// <summary>
		/// The bindless slot of the colour attachment, or -1. Write it into a
		/// per-draw block and a shader reads the image a pass on this target wrote.
		/// </summary>
		public int ColorBindlessSlot => GetBindlessSlot(Attachment.Color);

		/// <summary>
		/// The bindless slot of the depth attachment, or -1. This is what a shadow
		/// map is: the depth a light-space pass wrote, fetched by the receiving
		/// shader.
		/// </summary>
		public int DepthBindlessSlot => GetBindlessSlot(Attachment.Depth);

		/// <summary>Bindless slot of one attachment, or -1 when there is none.</summary>
		public int GetBindlessSlot(Attachment attachment) =>
			IsValid ? RhiApi.VspRhi_GetRenderTargetBindlessSlot(nativeHandle, (int)attachment) : -1;

		/// <summary>Releases the target's attachments and frees its bindless slots.</summary>
		public void Dispose()
		{
			if (nativeHandle == 0)
			{
				return;
			}

			RhiApi.VspRhi_DestroyRenderTarget(nativeHandle);
			nativeHandle = 0;
		}
	}
}
