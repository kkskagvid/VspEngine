#include "Core/RuntimePCH.h"

#include <cstring>
#include "Core/Math/Matrix4x4.h"

#include "Resource/Scene/Camera.h"
#include "Resource/Scene/Scene.h"
#include "Resource/Scene/Transform.h"
#include "Renderer/GraphicsSystem.h"
#include "RHI/RenderCore.h"
#include "ScriptBackend/InteropExport.h"

// -------------------------------------------------------------------------
// Wrapped-graphics-API exports consumed by managed code (C# -> C++ direction).
// VspEngine.Rendering.RhiApi P/Invokes these exact names from Engine.Native.dll.
// The managed render pipeline is the only caller: it creates device resources,
// assembles pipeline state and records one frame per engine frame; the active
// graphics backend plays the recorded commands back while it records the
// swapchain command buffer.
// Everything is plain data in/out - no exceptions cross the boundary.
// -------------------------------------------------------------------------

// -------- Buffers --------

// uBufferUsage: 0 = vertex buffer, 1 = index buffer.
CSHARP_EXPORT uint32 VspRhi_CreateBuffer(uint32 uByteSize, int32 nBufferUsage, int32 bIsDynamic)
{
	Vsp::RhiBufferDescriptor descriptor;
	descriptor.uByteSize = uByteSize;
	descriptor.eUsage = static_cast<Vsp::RhiBufferUsage>(nBufferUsage);
	descriptor.bIsDynamic = (bIsDynamic != 0);
	return Vsp::GraphicsSystem::Get().CreateBuffer(descriptor);
}

CSHARP_EXPORT void VspRhi_DestroyBuffer(uint32 uBuffer)
{
	Vsp::GraphicsSystem::Get().DestroyBuffer(uBuffer);
}

CSHARP_EXPORT int32 VspRhi_UpdateBuffer(uint32 uBuffer, uint32 uByteOffset, const void* pData, uint32 uByteCount)
{
	return Vsp::GraphicsSystem::Get().UpdateBuffer(uBuffer, uByteOffset, pData, uByteCount) ? 1 : 0;
}

// -------- Shaders --------

CSHARP_EXPORT uint32 VspRhi_CreateShader(
	int32 nStage,
	const char* pEntryPointNameUtf8,
	const void* pSpirvCode,
	uint32 uByteCount)
{
	return Vsp::GraphicsSystem::Get().CreateShader(
		static_cast<Vsp::RhiShaderStage>(nStage), pEntryPointNameUtf8, pSpirvCode, uByteCount);
}

CSHARP_EXPORT void VspRhi_DestroyShader(uint32 uShader)
{
	Vsp::GraphicsSystem::Get().DestroyShader(uShader);
}

// -------- Textures (bindless slots) --------

CSHARP_EXPORT uint32 VspRhi_CreateTexture(uint32 uWidth, uint32 uHeight, const void* pPixelDataRgba8)
{
	Vsp::RhiTextureDescriptor descriptor;
	descriptor.uWidth = uWidth;
	descriptor.uHeight = uHeight;
	return Vsp::GraphicsSystem::Get().CreateTexture(descriptor, pPixelDataRgba8);
}

CSHARP_EXPORT void VspRhi_DestroyTexture(uint32 uTexture)
{
	Vsp::GraphicsSystem::Get().DestroyTexture(uTexture);
}

CSHARP_EXPORT int32 VspRhi_GetTextureBindlessSlot(uint32 uTexture)
{
	return Vsp::GraphicsSystem::Get().GetTextureBindlessSlot(uTexture);
}

// -------- Pipeline state builders --------

CSHARP_EXPORT uint32 VspRhi_CreatePipelineBuilder()
{
	return Vsp::GraphicsSystem::Get().CreatePipelineBuilder();
}

CSHARP_EXPORT void VspRhi_DestroyPipelineBuilder(uint32 uBuilder)
{
	Vsp::GraphicsSystem::Get().DestroyPipelineBuilder(uBuilder);
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetShader(uint32 uBuilder, int32 nStage, uint32 uShader)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetShader(
		uBuilder, static_cast<Vsp::RhiShaderStage>(nStage), uShader);
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetVertexStride(uint32 uBuilder, uint32 uVertexStride)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetVertexStride(uBuilder, uVertexStride);
}

CSHARP_EXPORT void VspRhi_PipelineBuilderAddVertexAttribute(
	uint32 uBuilder,
	int32 nShaderLocation,
	uint32 uComponentCount,
	uint32 uByteOffset)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderAddVertexAttribute(
		uBuilder, nShaderLocation, uComponentCount, uByteOffset);
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetTopology(uint32 uBuilder, int32 nTopology)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetTopology(
		uBuilder, static_cast<Vsp::RhiPrimitiveTopology>(nTopology));
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetCullMode(uint32 uBuilder, int32 nCullMode)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetCullMode(
		uBuilder, static_cast<Vsp::RhiCullMode>(nCullMode));
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetDepthState(
	uint32 uBuilder,
	int32 bDepthTestEnabled,
	int32 bDepthWriteEnabled,
	int32 nDepthCompare)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetDepthState(
		uBuilder,
		bDepthTestEnabled != 0,
		bDepthWriteEnabled != 0,
		static_cast<Vsp::RhiCompareOperation>(nDepthCompare));
}

// Views the pass the pipeline is built for has to address: 1 for the window and
// for ordinary offscreen targets, more than 1 to build it against the MULTIVIEW
// pass of that view count.
CSHARP_EXPORT void VspRhi_PipelineBuilderSetViewCount(uint32 uBuilder, uint32 uViewCount)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetViewCount(uBuilder, uViewCount);
}

CSHARP_EXPORT void VspRhi_PipelineBuilderSetBlendEnabled(uint32 uBuilder, int32 bBlendEnabled)
{
	Vsp::GraphicsSystem::Get().PipelineBuilderSetBlendEnabled(uBuilder, bBlendEnabled != 0);
}

CSHARP_EXPORT uint32 VspRhi_PipelineBuilderBuild(uint32 uBuilder)
{
	return Vsp::GraphicsSystem::Get().BuildPipelineFromBuilder(uBuilder);
}

CSHARP_EXPORT void VspRhi_DestroyPipeline(uint32 uPipeline)
{
	Vsp::GraphicsSystem::Get().DestroyGraphicsPipeline(uPipeline);
}

// -------- Frame recording (the command list of one frame) --------
// The frame itself is opened and closed by GameEngine (Core/Engine.h),
// which the host drives once per frame, so the managed side only ever CLOSES the
// command list it recorded - and only through Submit(), which is what tells the
// backend the frame it plays back is complete.

CSHARP_EXPORT void VspRhi_EndFrame()
{
	Vsp::RenderCore::Get().EndFrame();
}

CSHARP_EXPORT int32 VspRhi_IsFrameValid()
{
	return Vsp::RenderCore::Get().IsFrameValid() ? 1 : 0;
}

CSHARP_EXPORT void VspRhi_SetClearColor(float fColorR, float fColorG, float fColorB, float fColorA)
{
	Vsp::RenderCore::Get().SetClearColor(fColorR, fColorG, fColorB, fColorA);
}

// Hands the frame the camera the pipeline renders from. Everything the engine
// needs (the matrices a shader multiplies by and the lens the camera carries)
// travels in one call, so a pipeline sets its camera with one line.
// The frame's light: the direction it travels (xyz) and its intensity (w). The
// backend writes it into the engine's VspLighting block, so a shader reads the
// FRAME's light instead of being handed one per draw.
CSHARP_EXPORT void VspRhi_SetFrameLight(float fLightX, float fLightY, float fLightZ, float fLightW)
{
	Vsp::RenderCore::Get().SetFrameLightDirection(fLightX, fLightY, fLightZ, fLightW);
}

// The COLOUR of that light, linear RGB: the call above says which way it travels
// and how strong it is, this one says what colour it is, and the backend writes
// both into the frame's VspLighting block (as its LightDirection and LightColor
// rows). A frame that never sets one is lit white.
CSHARP_EXPORT void VspRhi_SetFrameLightColor(float fColorRed, float fColorGreen, float fColorBlue)
{
	Vsp::RenderCore::Get().SetFrameLightColor(fColorRed, fColorGreen, fColorBlue);
}

// A tool can look around the world without creating or modifying a scene object.
CSHARP_EXPORT void VspRhi_SetFrameViewDirection(float fEyeX, float fEyeY, float fEyeZ, float fForwardX,
	float fForwardY, float fForwardZ, float fAspect, float fFieldOfViewRadians, float fOrthographicSize)
{
	const Vsp::Vector3 vEye(fEyeX, fEyeY, fEyeZ);
	const Vsp::Vector3 vForward(fForwardX, fForwardY, fForwardZ);
	const Vsp::Matrix4x4 mView = Vsp::Matrix4x4::LookTo(vEye, vForward, Vsp::Vector3(0.0f, 1.0f, 0.0f));
	const Vsp::Matrix4x4 mProjection = fOrthographicSize > 0.0f
		? Vsp::Matrix4x4::Orthographic(fOrthographicSize, fAspect, 0.01f, 10000.0f)
		: Vsp::Matrix4x4::Perspective(fFieldOfViewRadians, fAspect, 0.01f, 10000.0f);
	const Vsp::Matrix4x4 mViewProjection = mProjection * mView;
	const Vsp::Matrix4x4 mCameraToWorld = mView.GetInverse();
	Vsp::RhiFrameCamera pCamera;
	std::memcpy(pCamera.m4View, mView.fElements, sizeof(pCamera.m4View));
	std::memcpy(pCamera.m4Projection, mProjection.fElements, sizeof(pCamera.m4Projection));
	std::memcpy(pCamera.m4ViewProjection, mViewProjection.fElements, sizeof(pCamera.m4ViewProjection));
	std::memcpy(pCamera.m4CameraToWorld, mCameraToWorld.fElements, sizeof(pCamera.m4CameraToWorld));
	pCamera.fPosition[0] = fEyeX;
	pCamera.fPosition[1] = fEyeY;
	pCamera.fPosition[2] = fEyeZ;
	pCamera.fNearClipPlane = 0.01f;
	pCamera.fFarClipPlane = 10000.0f;
	pCamera.bIsSet = true;
	Vsp::RenderCore::Get().SetFrameCamera(pCamera);
}

CSHARP_EXPORT void VspRhi_SetFrameViewProjection(float fEyeX, float fEyeY, float fEyeZ, float fTargetX,
	float fTargetY, float fTargetZ, float fAspect, float fFieldOfViewRadians, float fOrthographicSize)
{
	VspRhi_SetFrameViewDirection(fEyeX, fEyeY, fEyeZ, fTargetX - fEyeX, fTargetY - fEyeY, fTargetZ - fEyeZ,
		fAspect, fFieldOfViewRadians, fOrthographicSize);
}

CSHARP_EXPORT void VspRhi_SetFrameView(float fEyeX, float fEyeY, float fEyeZ, float fTargetX,
	float fTargetY, float fTargetZ, float fAspect)
{
	VspRhi_SetFrameViewProjection(fEyeX, fEyeY, fEyeZ, fTargetX, fTargetY, fTargetZ, fAspect, 0.872664626f, 0.0f);
}

CSHARP_EXPORT void VspRhi_SetFrameCamera(uint32 uCameraHandle)
{
	const Vsp::Camera* pCamera = Vsp::Scene::Get().FindCamera(uCameraHandle);
	if (pCamera == nullptr)
	{
		return;
	}

	Vsp::RhiFrameCamera frameCamera;
	pCamera->GetViewProjectionMatrix(frameCamera.m4ViewProjection);
	pCamera->GetViewMatrix(frameCamera.m4View);
	pCamera->GetProjectionMatrix(frameCamera.m4Projection);

	// The camera-to-world matrix is the view, inverted: the camera's own
	// transform.
	const Vsp::Transform* pTransform = Vsp::Scene::Get().FindTransform(pCamera->GetTransformHandle());
	if (pTransform != nullptr)
	{
		const_cast<Vsp::Transform*>(pTransform)->GetWorldMatrix(frameCamera.m4CameraToWorld);
	}

	pCamera->GetWorldPosition(
		frameCamera.fPosition[0], frameCamera.fPosition[1], frameCamera.fPosition[2]);

	frameCamera.fAperture = pCamera->GetAperture();
	frameCamera.fFocusDistance = pCamera->GetFocusDistance();
	frameCamera.fNearClipPlane = pCamera->GetNearClipPlane();
	frameCamera.fFarClipPlane = pCamera->GetFarClipPlane();
	frameCamera.bIsSet = true;

	Vsp::RenderCore::Get().SetFrameCamera(frameCamera);
}

// WHERE the render pass the next BeginRenderPass opens draws, and the colour it
// clears to. Handle 0 is the BACK BUFFER, so a pipeline that never calls this
// records exactly the frame it always did; any other handle is a render target
// the pipeline created through VspRhi_CreateRenderTarget.
CSHARP_EXPORT void VspRhi_CmdSetRenderTarget(int32 uRenderTarget, float fClearR, float fClearG, float fClearB, float fClearA)
{
	Vsp::RenderCore::Get().SetRenderTarget(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u,
		fClearR, fClearG, fClearB, fClearA);
}

// How far from the camera the frame's shadows are drawn, in world units. 0 keeps
// the camera's far plane, which is the widest (and blurriest) box the light can be
// fitted to; a pipeline that sets a distance gets a map that resolves what is near.
CSHARP_EXPORT void VspRhi_SetFrameShadowDistance(float fShadowDistance)
{
	Vsp::RenderCore::Get().SetFrameShadowDistance(fShadowDistance);
}

// The shadow map the frame's receiving draws read. The engine hands its depth
// texture to every shader through the VspShadow block, so a pipeline renders the
// map once and every lit draw of the frame sees it. Handle 0 means "this frame
// has no shadow map" and is the default.
CSHARP_EXPORT void VspRhi_SetFrameShadowMap(int32 uRenderTarget)
{
	Vsp::RenderCore::Get().SetFrameShadowMap(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u);
}

CSHARP_EXPORT void VspRhi_CmdBeginRenderPass()
{
	Vsp::RenderCore::Get().BeginRenderPass();
}

CSHARP_EXPORT void VspRhi_CmdEndRenderPass()
{
	Vsp::RenderCore::Get().EndRenderPass();
}

CSHARP_EXPORT void VspRhi_CmdSetViewport(float fX, float fY, float fWidth, float fHeight)
{
	Vsp::RenderCore::Get().SetViewport(fX, fY, fWidth, fHeight);
}

CSHARP_EXPORT void VspRhi_CmdSetScissor(int32 nX, int32 nY, uint32 uWidth, uint32 uHeight)
{
	Vsp::RenderCore::Get().SetScissor(nX, nY, uWidth, uHeight);
}

CSHARP_EXPORT void VspRhi_CmdBindPipeline(uint32 uPipeline)
{
	Vsp::RenderCore::Get().BindPipeline(uPipeline);
}

CSHARP_EXPORT void VspRhi_CmdBindVertexBuffer(uint32 uVertexBuffer)
{
	Vsp::RenderCore::Get().BindVertexBuffer(uVertexBuffer);
}

CSHARP_EXPORT void VspRhi_CmdBindIndexBuffer(uint32 uIndexBuffer)
{
	Vsp::RenderCore::Get().BindIndexBuffer(uIndexBuffer);
}

// Sets the per-draw constant block for the draws that follow. The engine has no
// push constants: the block is copied into the frame's draw-constant buffer and
// bound with the dynamic offset of this command.
// The MATERIAL block of the draws that follow: what a draw is made of, bound on
// the engine's material binding with the draw's own dynamic offset.
CSHARP_EXPORT void VspRhi_CmdSetMaterialConstants(const void* pData, uint32 uByteCount)
{
	Vsp::RenderCore::Get().SetMaterialConstants(pData, uByteCount);
}

CSHARP_EXPORT void VspRhi_CmdSetDrawConstants(const void* pData, uint32 uByteCount)
{
	Vsp::RenderCore::Get().SetDrawConstants(pData, uByteCount);
}

CSHARP_EXPORT void VspRhi_CmdDraw(uint32 uVertexCount, uint32 uFirstVertex)
{
	Vsp::RenderCore::Get().Draw(uVertexCount, uFirstVertex);
}

CSHARP_EXPORT void VspRhi_CmdDrawIndexed(uint32 uIndexCount, uint32 uFirstIndex, uint32 uFirstVertex)
{
	Vsp::RenderCore::Get().DrawIndexed(uIndexCount, uFirstIndex, uFirstVertex);
}

// -------- Offscreen render targets --------
// A render target is an image a pass draws INTO and a shader then reads back.
// The colour attachment and the depth attachment each get a BINDLESS SLOT of
// their own, which is the whole hand-off: a post-processing pass samples the
// colour, a shadow-receiving shader fetches the depth, and neither needs a second
// binding. The engine owns the render pass they are drawn with, so a pipeline
// built for the window renders into them unchanged.

// uViewCount is how many VIEWS the target has: 1 is an ordinary target, and more
// than 1 makes the pass that draws it a MULTIVIEW one, whose attachments are
// arrays of that many layers. A target with more than one view is drawn by a
// pipeline built with the SAME view count (VspRhi_PipelineBuilderSetViewCount).
CSHARP_EXPORT int32 VspRhi_CreateRenderTarget(uint32 uWidth, uint32 uHeight, int32 nHasDepth, uint32 uViewCount)
{
	Vsp::RhiRenderTargetDescriptor descriptor;
	descriptor.uWidth = uWidth;
	descriptor.uHeight = uHeight;
	descriptor.bHasColor = true;
	descriptor.bHasDepth = (nHasDepth != 0);
	descriptor.uViewCount = uViewCount;

	return static_cast<int32>(Vsp::GraphicsSystem::Get().CreateRenderTarget(descriptor));
}

CSHARP_EXPORT void VspRhi_DestroyRenderTarget(int32 uRenderTarget)
{
	if (uRenderTarget > 0)
	{
		Vsp::GraphicsSystem::Get().DestroyRenderTarget(static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget));
	}
}

// Bindless slot of one attachment of a live target, or -1 when there is none.
// 0 is the colour attachment and 1 the depth attachment.
CSHARP_EXPORT int32 VspRhi_GetRenderTargetBindlessSlot(int32 uRenderTarget, int32 nAttachment)
{
	const Vsp::RhiRenderTargetAttachment eAttachment =
		(nAttachment == 1) ? Vsp::RhiRenderTargetAttachment::Depth : Vsp::RhiRenderTargetAttachment::Color;

	return Vsp::GraphicsSystem::Get().GetRenderTargetBindlessSlot(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u,
		eAttachment);
}

CSHARP_EXPORT int32 VspRhi_GetRenderTargetWidth(int32 uRenderTarget)
{
	uint32 uWidth = 0;
	uint32 uHeight = 0;
	Vsp::GraphicsSystem::Get().GetRenderTargetExtent(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u,
		uWidth, uHeight);
	return static_cast<int32>(uWidth);
}

CSHARP_EXPORT int32 VspRhi_GetRenderTargetHeight(int32 uRenderTarget)
{
	uint32 uWidth = 0;
	uint32 uHeight = 0;
	Vsp::GraphicsSystem::Get().GetRenderTargetExtent(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u,
		uWidth, uHeight);
	return static_cast<int32>(uHeight);
}

// Views a live target's attachments have. 1 for an unknown or released handle.
CSHARP_EXPORT uint32 VspRhi_GetRenderTargetViewCount(int32 uRenderTarget)
{
	return Vsp::GraphicsSystem::Get().GetRenderTargetViewCount(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u);
}

// ONE PIXEL of ONE VIEW of a live target, as 0xAABBGGRR (red in the lowest
// byte), or -1 when it could not be read - an unknown or released handle, a view
// or a pixel that does not exist, or a target no submitted frame has drawn into.
//
// This is the only way to look at what a pass DREW at rather than at what a
// shader would SAMPLE, and it is what makes a MULTIVIEW test possible: each view
// of a multiview target is an array layer no shader of the engine samples.
CSHARP_EXPORT int64 VspRhi_ReadRenderTargetViewPixel(
	int32 uRenderTarget,
	uint32 uViewIndex,
	uint32 uX,
	uint32 uY)
{
	uint32 uPixel = 0u;
	const bool bRead = Vsp::GraphicsSystem::Get().ReadRenderTargetViewPixel(
		(uRenderTarget > 0) ? static_cast<Vsp::RhiRenderTargetHandle>(uRenderTarget) : 0u,
		uViewIndex, uX, uY, uPixel);
	return bRead ? static_cast<int64>(uPixel) : static_cast<int64>(-1);
}

// The number of sampled-image slots one bindless descriptor set has: how many
// textures and render-target attachments the engine can hold at once. It is the
// capacity the device was measured to support (4096, 8192 or 65535).
CSHARP_EXPORT uint32 VspRhi_GetBindlessTextureCapacity()
{
	return Vsp::GraphicsSystem::Get().GetBindlessTextureCapacity();
}

// The most views ONE multiview render pass of this device may address. 1 means
// the device has no multiview; a target of more views than this cannot exist, so
// the engine refuses it by name.
CSHARP_EXPORT uint32 VspRhi_GetMaxMultiviewViewCount()
{
	return Vsp::GraphicsSystem::Get().GetMaxMultiviewViewCount();
}

// -------- Back buffer --------

CSHARP_EXPORT int32 VspRhi_GetBackbufferWidth()
{
	return static_cast<int32>(Vsp::GraphicsSystem::Get().GetBackbufferWidth());
}

CSHARP_EXPORT int32 VspRhi_GetBackbufferHeight()
{
	return static_cast<int32>(Vsp::GraphicsSystem::Get().GetBackbufferHeight());
}
