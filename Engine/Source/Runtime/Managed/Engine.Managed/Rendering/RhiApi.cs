using System;
using System.Runtime.InteropServices;

namespace VspEngine.Rendering
{
	/// <summary>The pipeline stage a shader is compiled for.</summary>
	public enum ShaderStage
	{
		Vertex = 0,
		Fragment = 1,
	}

	/// <summary>Primitive topologies the wrapped graphics API understands.</summary>
	public enum PrimitiveTopology
	{
		TriangleList = 0,
		TriangleStrip = 1,
		LineList = 2,
		PointList = 3,
	}

	/// <summary>Which faces the rasterizer throws away.</summary>
	public enum CullMode
	{
		/// <summary>Draw both sides (what flat content usually wants).</summary>
		None = 0,

		/// <summary>Throw away front faces (looking at a shape from inside).</summary>
		Front = 1,

		/// <summary>Throw away back faces (what a closed 3D shape wants).</summary>
		Back = 2,
	}

	/// <summary>How a depth test compares a fragment with the depth buffer.</summary>
	public enum CompareOperation
	{
		Never = 0,
		Less = 1,
		Equal = 2,
		LessOrEqual = 3,
		Greater = 4,
		NotEqual = 5,
		GreaterOrEqual = 6,
		Always = 7,
	}

	/// <summary>What a buffer holds.</summary>
	public enum BufferUsage
	{
		Vertex = 0,
		Index = 1,
	}

	/// <summary>
	/// Raw P/Invoke bindings of the native wrapped graphics API (VspRhi_* in
	/// Engine.Native). The managed render pipeline is the only caller: it creates
	/// device resources, assembles pipeline state and records the frame's
	/// command list. No managed code ever sees a Vulkan handle.
	///
	/// Every create function returns 0 on failure; the native side has already
	/// written the reason into the engine log.
	/// </summary>
	internal static class RhiApi
	{

		// ---- Buffers ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_CreateBuffer(uint byteSize, int bufferUsage, int isDynamic);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyBuffer(uint buffer);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_UpdateBuffer(uint buffer, uint byteOffset, [In] byte[] data, uint byteCount);

		// ---- Shaders ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_CreateShader(
			int stage,
			[MarshalAs(UnmanagedType.LPUTF8Str)] string entryPointName,
			[In] byte[] spirvCode,
			uint byteCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyShader(uint shader);

		// ---- Textures (bindless slots) ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_CreateTexture(uint width, uint height, [In] byte[] rgbaPixels);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyTexture(uint texture);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetTextureBindlessSlot(uint texture);

		// ---- Offscreen render targets ----
		// A render target is an image a pass draws INTO and a shader then reads
		// back: the colour attachment and the depth attachment each get a BINDLESS
		// SLOT of their own, which is the whole hand-off. It is what a shadow map,
		// a depth texture and a post-processing chain are built from.
		//
		// viewCount is how many VIEWS the target has: 1 is an ordinary target, and
		// more than 1 makes the pass that draws it a MULTIVIEW one - both
		// attachments become arrays of that many layers and one pass writes every
		// view. A multiview target is drawn by a pipeline built with the same view
		// count, because a view mask is part of render pass compatibility.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_CreateRenderTarget(uint width, uint height, int hasDepth, uint viewCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyRenderTarget(int renderTarget);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetRenderTargetBindlessSlot(int renderTarget, int attachment);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetRenderTargetWidth(int renderTarget);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetRenderTargetHeight(int renderTarget);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_GetRenderTargetViewCount(int renderTarget);

		// ONE pixel of ONE VIEW of a live target, as 0xAABBGGRR, or -1 when it
		// could not be read. It is the only way to see what a pass DREW rather
		// than what a shader would sample, which is what a multiview test needs.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern long VspRhi_ReadRenderTargetViewPixel(
			int renderTarget, uint viewIndex, uint x, uint y);

		// Sampled-image slots one bindless descriptor set has: how many textures
		// and render-target attachments the engine can hold at once.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_GetBindlessTextureCapacity();

		// Views ONE multiview render pass of this device may address (1 when the
		// device has no multiview).
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_GetMaxMultiviewViewCount();

		// ---- Pipeline state builders ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_CreatePipelineBuilder();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyPipelineBuilder(uint builder);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetShader(uint builder, int stage, uint shader);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetVertexStride(uint builder, uint vertexStride);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderAddVertexAttribute(uint builder, int shaderLocation, uint componentCount, uint byteOffset);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetTopology(uint builder, int topology);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetCullMode(uint builder, int cullMode);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetDepthState(
			uint builder, int depthTestEnabled, int depthWriteEnabled, int depthCompare);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetBlendEnabled(uint builder, int blendEnabled);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_PipelineBuilderSetViewCount(uint builder, uint viewCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern uint VspRhi_PipelineBuilderBuild(uint builder);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_DestroyPipeline(uint pipeline);

		// ---- Frame recording ----
		// The frame is opened by the engine's rendering system before the scripts
		// run; a pipeline records into it and closes it through Submit().
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_EndFrame();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_IsFrameValid();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetClearColor(float red, float green, float blue, float alpha);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameCamera(uint camera);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameViewDirection(float fEyeX, float fEyeY, float fEyeZ,
			float fForwardX, float fForwardY, float fForwardZ, float fAspect, float fFieldOfViewRadians, float fOrthographicSize);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameLight(float lightX, float lightY, float lightZ, float lightW);

		// The COLOUR of that light, linear RGB: the call above says which way it
		// travels and how strong it is, this one says what colour it is. Both are
		// written into the frame's lighting block, as its LightDirection and
		// LightColor rows.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameLightColor(float colorRed, float colorGreen, float colorBlue);

		// WHERE the next render pass draws and what it clears to. Handle 0 is the
		// BACK BUFFER, so a pipeline that never calls this records exactly the
		// frame it always did.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdSetRenderTarget(int renderTarget, float clearR, float clearG, float clearB, float clearA);

		// The shadow map the frame's receiving draws read: the engine hands its
		// depth texture to every shader through the VspShadow block. 0 means "this
		// frame has no shadow map" and is the default - it is per-frame state, so a
		// pipeline that casts shadows sets it every frame.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameShadowMap(int renderTarget);

		// How far from the camera the frame's shadows are drawn. It belongs to the
		// frame like the light does, because the engine fits the light's box to it.
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_SetFrameShadowDistance(float shadowDistance);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdBeginRenderPass();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdEndRenderPass();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdSetViewport(float x, float y, float width, float height);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdSetScissor(int x, int y, uint width, uint height);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdBindPipeline(uint pipeline);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdBindVertexBuffer(uint vertexBuffer);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdBindIndexBuffer(uint indexBuffer);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdSetDrawConstants([In] byte[] data, uint byteCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdSetMaterialConstants([In] byte[] data, uint byteCount);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdDraw(uint vertexCount, uint firstVertex);

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern void VspRhi_CmdDrawIndexed(uint indexCount, uint firstIndex, uint firstVertex);

		// ---- Back buffer ----
		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetBackbufferWidth();

		[DllImport(NativeLibrary.Name, CallingConvention = CallingConvention.Cdecl)]
		internal static extern int VspRhi_GetBackbufferHeight();
	}
}
