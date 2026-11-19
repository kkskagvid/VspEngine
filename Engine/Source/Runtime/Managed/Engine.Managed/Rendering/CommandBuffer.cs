using System;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>
	/// Records the graphics commands of one frame. Every call forwards straight
	/// into the native command list; the native backend plays the recorded
	/// commands back while it records the swapchain command buffer, so recording
	/// is cheap and nothing is submitted before <see cref="Submit"/>.
	/// </summary>
	public sealed class CommandBuffer
	{
		// Byte size of the per-draw constant block the engine binds. It is the
		// range one binding of the engine's descriptor set covers (see
		// EngineHost/Graphics/ShaderBindings.h), so a block that does not fit it
		// cannot be drawn with - the native side reports that and drops the block.
		public const int MaxDrawConstantByteCount = 256;

		// Scratch buffer constant blocks are marshalled through, reused so
		// recording a frame does not allocate.
		private readonly byte[] drawConstantScratch = new byte[MaxDrawConstantByteCount];

		// The colour a target is cleared to when the caller does not name one: the
		// configured default (render.managed.yaml, "rendering.defaultClearColor"),
		// not a second copy of black.
		private static readonly Color DefaultClearColor = EngineConfiguration.GetColor(
			EngineConfiguration.ManagedRenderFileName, "rendering.defaultClearColor");

		internal CommandBuffer() { }

		/// <summary>
		/// Starts the frame's render pass, clearing the render target to the
		/// given color first.
		/// </summary>
		public void BeginRenderPass(Color clearColor)
		{
			RhiApi.VspRhi_SetClearColor(clearColor.R, clearColor.G, clearColor.B, clearColor.A);
			RhiApi.VspRhi_CmdBeginRenderPass();
		}

		/// <summary>Ends the frame's render pass.</summary>
		public void EndRenderPass() => RhiApi.VspRhi_CmdEndRenderPass();

		/// <summary>
		/// Chooses WHERE the next <see cref="BeginRenderPass"/> draws, and the
		/// colour it clears to. A null target means the BACK BUFFER, which is what
		/// a frame uses unless it says otherwise.
		///
		/// It is remembered rather than acted on: this command says where the NEXT
		/// pass goes, so a pipeline records it in front of the pass it describes.
		/// A pass on a target ends in the layout a shader reads it in, so the pass
		/// that follows may sample it with no explicit transition.
		/// </summary>
		public void SetRenderTarget(RenderTarget? renderTarget, Color clearColor)
		{
			int handle = 0;
			if (renderTarget != null)
			{
				if (!renderTarget.IsValid)
				{
					Debug.LogError("Rendering.CommandBuffer: the render target is not valid; "
						+ "the next pass draws into the back buffer.");
				}
				else
				{
					handle = renderTarget.NativeHandle;
				}
			}

			RhiApi.VspRhi_CmdSetRenderTarget(handle, clearColor.R, clearColor.G, clearColor.B, clearColor.A);
		}

		/// <summary>Chooses the given target as the next pass's, clearing to the configured default colour.</summary>
		public void SetRenderTarget(RenderTarget? renderTarget) =>
			SetRenderTarget(renderTarget, DefaultClearColor);

		/// <summary>
		/// Hands the frame a shadow map: the render target a shadow-casting pass
		/// drew the casters' depth into. The engine writes its depth texture into
		/// the <c>VspShadow</c> block every draw of the frame reads, so a pipeline
		/// renders the map once and every lit draw sees it.
		///
		/// It is FRAME state, so a pipeline that casts shadows sets it every frame;
		/// a frame that sets none has no shadow map and is fully lit.
		/// </summary>
		public void SetShadowMap(RenderTarget? shadowMap)
		{
			int handle = 0;
			if (shadowMap != null && shadowMap.IsValid)
			{
				handle = shadowMap.NativeHandle;
			}

			RhiApi.VspRhi_SetFrameShadowMap(handle);
		}

		/// <summary>Sets the viewport rectangle in pixels.</summary>
		public void SetViewport(float x, float y, float width, float height) =>
			RhiApi.VspRhi_CmdSetViewport(x, y, width, height);

		/// <summary>Sets the scissor rectangle in pixels.</summary>
		public void SetScissor(int x, int y, uint width, uint height) =>
			RhiApi.VspRhi_CmdSetScissor(x, y, width, height);

		/// <summary>Binds the pipeline the following draws use.</summary>
		public void BindPipeline(GraphicsPipeline pipeline)
		{
			if (pipeline == null)
			{
				throw new ArgumentNullException(nameof(pipeline));
			}

			RhiApi.VspRhi_CmdBindPipeline(pipeline.NativeHandle);
		}

		/// <summary>Binds the vertex buffer the following draws read from.</summary>
		public void BindVertexBuffer(VertexBuffer vertexBuffer)
		{
			if (vertexBuffer == null)
			{
				throw new ArgumentNullException(nameof(vertexBuffer));
			}

			RhiApi.VspRhi_CmdBindVertexBuffer(vertexBuffer.NativeHandle);
		}

		/// <summary>Binds the index buffer <see cref="DrawIndexed"/> walks.</summary>
		public void BindIndexBuffer(IndexBuffer indexBuffer)
		{
			if (indexBuffer == null)
			{
				throw new ArgumentNullException(nameof(indexBuffer));
			}

			RhiApi.VspRhi_CmdBindIndexBuffer(indexBuffer.NativeHandle);
		}

		/// <summary>
		/// Makes the whole frame render from this camera: the backend fills the
		/// engine's camera uniform buffer with its matrices and lens, which is
		/// what every shader reads as the camera block.
		/// </summary>
		public void SetCamera(Camera camera)
		{
			if (camera == null)
			{
				throw new ArgumentNullException(nameof(camera));
			}

			RhiApi.VspRhi_SetFrameCamera(camera.NativeHandle);
		}

		/// <summary>
		/// Sets the constant block of the draws that follow: the values the
		/// bound pipeline reads as its per-draw block. The engine has no push
		/// constants - the block is copied into the frame's draw-constant buffer
		/// and bound with that draw's own offset, so two draws never share one.
		///
		/// The block layout is the one the shader declares (its
		/// <c>CONSTANT_BUFFER(&lt;Name&gt;)</c> block), and the engine compares
		/// its size with the one the shader reflected.
		/// </summary>
		public void SetDrawConstants<TValue>(in TValue value) where TValue : struct
		{
			int byteCount = Marshal.SizeOf<TValue>();
			if (byteCount <= 0 || byteCount > MaxDrawConstantByteCount)
			{
				Debug.LogError("Rendering.CommandBuffer: a per-draw constant block of " + byteCount
					+ " bytes does not fit the " + MaxDrawConstantByteCount + " bytes the engine binds.");
				return;
			}

			MemoryMarshal.Write(drawConstantScratch.AsSpan(), in value);
			RhiApi.VspRhi_CmdSetDrawConstants(drawConstantScratch, (uint)byteCount);
		}

		/// <summary>
		/// Sets the MATERIAL block of the draws that follow: what a draw is made of
		/// (the values a shader reads from its
		/// <c>CONSTANT_BUFFER(PerMaterial)</c> block), as opposed to
		/// <see cref="SetDrawConstants"/>, which is where the draw is.
		///
		/// The engine gives every draw its own slot in the frame's material buffer
		/// and binds it with that draw's dynamic offset, exactly like the per-draw
		/// block, so two draws of one material set the same bytes and neither
		/// overwrites the other.
		/// </summary>
		public void SetMaterialConstants<TValue>(in TValue value) where TValue : struct
		{
			int byteCount = Marshal.SizeOf<TValue>();
			if (byteCount <= 0 || byteCount > MaxDrawConstantByteCount)
			{
				Debug.LogError("Rendering.CommandBuffer: a material block of " + byteCount
					+ " bytes does not fit the " + MaxDrawConstantByteCount + " bytes the engine binds.");
				return;
			}

			MemoryMarshal.Write(drawConstantScratch.AsSpan(), in value);
			RhiApi.VspRhi_CmdSetMaterialConstants(drawConstantScratch, (uint)byteCount);
		}

		/// <summary>Records one non-indexed draw.</summary>
		public void Draw(uint vertexCount, uint firstVertex = 0) =>
			RhiApi.VspRhi_CmdDraw(vertexCount, firstVertex);

		/// <summary>
		/// Records one indexed draw: the vertices come from the bound vertex
		/// buffer, in the order the bound index buffer lists them.
		/// </summary>
		public void DrawIndexed(uint indexCount, uint firstIndex = 0, uint baseVertex = 0) =>
			RhiApi.VspRhi_CmdDrawIndexed(indexCount, firstIndex, baseVertex);

		/// <summary>
		/// Closes the frame's command list. The render pipeline manager calls it
		/// through <see cref="ScriptableRenderContext.Submit"/>; a frame that was
		/// never closed is closed for the pipeline when it returns.
		/// </summary>
		internal void Submit() => RhiApi.VspRhi_EndFrame();
	}
}