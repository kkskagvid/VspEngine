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

		/// <summary>The most views one multiview target of this engine may have.</summary>
		public const int MaxViewCount = 8;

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
		///
		/// viewCount is how many VIEWS the target has. 1 is the ordinary target a
		/// shadow map and a post-processing chain use; more than 1 makes the pass
		/// that draws it a MULTIVIEW one, so one pass writes the same geometry into
		/// every view. A multiview target is drawn by a pipeline built with the same
		/// view count (<see cref="GraphicsPipelineBuilder.SetViewCount"/>), and its
		/// attachments are NOT published as bindless textures: the bindless array is
		/// an array of 2D images, one layer each.
		/// </summary>
		public static RenderTarget? Create(int width, int height, bool withDepth = true, int viewCount = 1)
		{
			if (width <= 0 || height <= 0)
			{
				Debug.LogError("Rendering.RenderTarget: a target needs a size; "
					+ width + "x" + height + " was asked for.");
				return null;
			}
			if (viewCount < 1 || viewCount > MaxViewCount)
			{
				Debug.LogError("Rendering.RenderTarget: a target has 1 to " + MaxViewCount
					+ " view(s); " + viewCount + " was asked for.");
				return null;
			}

			int handle = RhiApi.VspRhi_CreateRenderTarget((uint)width, (uint)height, withDepth ? 1 : 0, (uint)viewCount);
			if (handle == 0)
			{
				// The native side logged why; the caller only has to know it did not.
				return null;
			}

			Debug.Log("Rendering.RenderTarget: target " + width + "x" + height
				+ (withDepth ? " with a depth texture" : " without a depth texture")
				+ ((viewCount > 1) ? (" and " + viewCount + " view(s)") : string.Empty) + " is ready.");
			return new RenderTarget(handle, withDepth);
		}

		/// <summary>The native handle; 0 once the target was released.</summary>
		public int NativeHandle => nativeHandle;

		/// <summary>True while the target is a live device resource.</summary>
		public bool IsValid => nativeHandle != 0;

		/// <summary>True when the depth attachment is published as a readable texture.</summary>
		public bool HasDepth => hasDepth;

		/// <summary>Views the target's attachments have (1 when it is not multiview).</summary>
		public int ViewCount => IsValid ? (int)RhiApi.VspRhi_GetRenderTargetViewCount(nativeHandle) : 0;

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

		/// <summary>
		/// Reads ONE PIXEL of ONE VIEW of the target back to the CPU.
		///
		/// It is the only way to look at what a pass DREW rather than at what a
		/// shader would SAMPLE: a bindless slot hands an image to a shader, while
		/// this hands four bytes to the game. A MULTIVIEW target is exactly the
		/// case a slot cannot serve - its views are array LAYERS, and the bindless
		/// array holds 2D images - so this is how a test sees that each view got
		/// its own content.
		///
		/// It returns false, with the reason in the log, for a released target, a
		/// view or a pixel that does not exist, and for a target no submitted
		/// frame has drawn into yet. The call waits for the device to be idle.
		/// </summary>
		public bool TryReadViewPixel(int viewIndex, int x, int y, out Color color)
		{
			color = default;
			if (!IsValid)
			{
				Debug.LogError("Rendering.RenderTarget: the target is not valid.");
				return false;
			}
			if (viewIndex < 0 || x < 0 || y < 0)
			{
				Debug.LogError("Rendering.RenderTarget: view " + viewIndex + " and pixel (" + x + ", " + y
					+ ") have to be non-negative.");
				return false;
			}

			long pixel = RhiApi.VspRhi_ReadRenderTargetViewPixel(nativeHandle, (uint)viewIndex, (uint)x, (uint)y);
			if (pixel < 0)
			{
				return false;
			}

			color = new Color(
				((pixel >> 0) & 0xFF) / 255.0f,
				((pixel >> 8) & 0xFF) / 255.0f,
				((pixel >> 16) & 0xFF) / 255.0f,
				((pixel >> 24) & 0xFF) / 255.0f);
			return true;
		}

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
