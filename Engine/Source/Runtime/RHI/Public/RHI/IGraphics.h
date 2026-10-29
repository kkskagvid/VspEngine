#pragma once

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "RHI/GpuAllocator.h"
#include "RHI/RhiTypes.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// IGraphics
	// -------------------------------------------------------------------------
	// Interface every graphics backend implements. It has two halves:
	//   - the backend lifetime (initialize / resize / present / shutdown), and
	//   - the wrapped graphics API the managed render pipeline drives:
	//     device resource creation (buffers, shaders, textures, pipelines) plus
	//     the command list recorded in RenderCore, which RenderFrame() plays
	//     back into the swapchain command buffer.
	// Implementations never throw and report failures through the engine log
	// (Log) instead of out-parameters: every function logs its own errors
	// internally and returns an invalid handle (0) on failure.
	// -------------------------------------------------------------------------
	class RUNTIME_API IGraphics
	{
	public:
		virtual ~IGraphics() = default;

		// -------- Backend lifetime --------
		virtual bool Initialize(void* pNativeWindowHandle) = 0;
		virtual void Shutdown() = 0;
		virtual void OnWindowResize(uint32 uWidth, uint32 uHeight) = 0;

		// Plays back the frame recorded in RenderCore and presents it.
		virtual bool RenderFrame() = 0;

		// -------- Wrapped graphics API: buffers --------
		virtual RhiBufferHandle CreateBuffer(const RhiBufferDescriptor& descriptor) = 0;
		virtual void DestroyBuffer(RhiBufferHandle uBuffer) = 0;
		virtual bool UpdateBuffer(RhiBufferHandle uBuffer, uint32 uByteOffset, const void* pData, uint32 uByteCount) = 0;

		// -------- Wrapped graphics API: shaders --------
		// pEntryPointName names the function inside the module the stage runs;
		// HLSL shaders call theirs PassVertex / PassFragment.
		virtual RhiShaderHandle CreateShader(
			RhiShaderStage eStage,
			const char* pEntryPointName,
			const void* pSpirvCode,
			uint32 uByteCount) = 0;
		virtual void DestroyShader(RhiShaderHandle uShader) = 0;

		// -------- Wrapped graphics API: textures (bindless slots) --------
		virtual RhiTextureHandle CreateTexture(const RhiTextureDescriptor& descriptor, const void* pPixelDataRgba8) = 0;
		virtual void DestroyTexture(RhiTextureHandle uTexture) = 0;

		// Bindless array slot the texture occupies; -1 when the handle is not
		// a live texture. Shaders index the bindless array with this value.
		virtual int32 GetTextureBindlessSlot(RhiTextureHandle uTexture) const = 0;

		// -------- Wrapped graphics API: offscreen render targets --------
		// A render target is an image a pass draws INTO and a shader then reads
		// back: the colour attachment and the depth attachment each get a bindless
		// slot of their own, so a post-processing pass samples the colour a scene
		// pass wrote and a shadow-receiving shader samples the depth a shadow pass
		// wrote, with no other hand-off.
		virtual RhiRenderTargetHandle CreateRenderTarget(const RhiRenderTargetDescriptor& descriptor) = 0;
		virtual void DestroyRenderTarget(RhiRenderTargetHandle uRenderTarget) = 0;

		// Bindless slot of one attachment of a live target, or -1 when there is
		// none (an unknown handle, or a target without that attachment).
		virtual int32 GetRenderTargetBindlessSlot(
			RhiRenderTargetHandle uRenderTarget,
			RhiRenderTargetAttachment eAttachment) const = 0;

		// Pixel size of a live target; both outputs stay 0 for an unknown handle.
		virtual void GetRenderTargetExtent(
			RhiRenderTargetHandle uRenderTarget,
			uint32& outWidth,
			uint32& outHeight) const = 0;

		// Views a live target's attachments have (1 for an unknown handle, so a
		// caller that asks about a released target is told "not multiview" rather
		// than handed a number nothing has).
		virtual uint32 GetRenderTargetViewCount(RhiRenderTargetHandle uRenderTarget) const = 0;

		// Reads ONE PIXEL of ONE VIEW of a live target back to the CPU, as
		// 0xAABBGGRR - red in the lowest byte, whatever byte order the device
		// stores. It is the only way to look at what a pass DREW rather than at
		// what a shader would SAMPLE, which is what a multiview test needs: each
		// view of a multiview target is a layer no shader of the engine reads.
		//
		// The target has to have been drawn into by a submitted frame, because
		// what makes the copy legal is the layout that pass left behind. The call
		// drains the device, and returns false - with the reason in the log - for
		// an unknown handle, a released target, a view or a pixel that does not
		// exist, or a target nothing has drawn into yet.
		virtual bool ReadRenderTargetViewPixel(
			RhiRenderTargetHandle uRenderTarget,
			uint32 uViewIndex,
			uint32 uX,
			uint32 uY,
			uint32& outPixelRgba8) = 0;

		// Sampled-image slots one bindless descriptor set has, i.e. how many
		// textures and render-target attachments the engine can hold at once. It
		// is the capacity the device was measured to support (4096, 8192 or
		// 65535), not the layout's ceiling.
		virtual uint32 GetBindlessTextureCapacity() const = 0;

		// The most VIEWS one multiview render pass of this device may address
		// (VkPhysicalDeviceMultiviewProperties::maxMultiviewViewCount). 1 means
		// the device has no multiview at all, and a caller that wants N views can
		// only have min(N, this, the engine's own cap).
		virtual uint32 GetMaxMultiviewViewCount() const = 0;

		// -------- Wrapped graphics API: pipelines --------
		virtual RhiPipelineHandle CreateGraphicsPipeline(const RhiGraphicsPipelineState& state) = 0;
		virtual void DestroyGraphicsPipeline(RhiPipelineHandle uPipeline) = 0;

		// -------- GPU memory allocator --------
		// The backend's device-memory allocator, or nullptr when the backend has
		// none. The interface is API-agnostic (RHI/GpuAllocator.h): a handle
		// addresses backend memory, never a Vulkan (or other API) object, so the
		// rest of the engine can inspect and suballocate video memory without
		// including a backend header. VulkanRHI returns its internal
		// VulkanGpuAllocator here.
		virtual IGpuAllocator* GetGpuAllocator() const { return nullptr; }

		// -------- Wrapped graphics API: the back buffer --------
		virtual void GetBackbufferExtent(uint32& outWidth, uint32& outHeight) const = 0;

		// -------- Host-facing backend services --------
		// A DIAGNOSTIC cap on the bindless sampled-image capacity (0 = measure
		// the device). Set before Initialize().
		virtual void SetBindlessTextureCapacityOverride(uint32 uCapacity) = 0;

		// Saves the last presented framebuffer (BMP). Used by acceptance runs.
		virtual bool CaptureFramebuffer(const VspString& sFilePath) = 0;

		// One-line description of the device and API feature path, for the log.
		virtual const char* GetDeviceDescription() const = 0;
	};
}