#pragma once

#include <vulkan/vulkan.h>

#include "Core/Templates/ArrayList.h"
#include "RHI/IGraphics.h"
#include "RHI/RenderCore.h"
#include "RHI/RhiTypes.h"
#include "RHI/Vulkan/VulkanBuffer.h"
#include "RHI/Vulkan/VulkanDescriptors.h"
#include "RHI/Vulkan/VulkanImage.h"
#include "RHI/Vulkan/VulkanPipeline.h"
#include "RHI/Vulkan/VulkanRenderTarget.h"
#include "RHI/Vulkan/VulkanRHI.h"
#include "RHI/Vulkan/VulkanSwapChain.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VulkanRenderer
	// -------------------------------------------------------------------------
	// The Vulkan backend behind the wrapped graphics API. It is the
	// orchestrator that owns and wires the functional units together:
	//   - VulkanContext (instance + surface + device facade)
	//   - VulkanSwapChain (swapchain, image views, depth images, framebuffers,
	//     the render pass with its color AND depth attachments)
	//   - VulkanBuffer   (per-frame camera uniforms and every managed buffer)
	//   - VulkanImage    (textures created through CreateTexture)
	//   - VulkanDescriptors (bindless layout/pool/sets - the only supported path)
	//   - VulkanPipeline (graphics pipelines created through the pipeline builders)
	//
	// Two halves:
	//   - RenderFrame() plays back the command list recorded in RenderCore (the
	//     managed render pipeline submitted it through NativeExports) into the
	//     swapchain command buffer;
	//   - the Create*/Destroy* overrides implement the resource side of the
	//     wrapped graphics API the managed render pipeline calls.
	// It only runs the Vulkan 1.3 bindless implementation: devices below
	// Vulkan 1.3 (or without bindless descriptor indexing) are rejected
	// during device negotiation - there is no Vulkan 1.2 fallback path.
	//
	// The name says what it is: THE Vulkan renderer of the engine. It is not a
	// 2D renderer and never was one in practice - it serves whatever a render
	// pipeline records, into one render pass with a colour AND a depth
	// attachment, and the engine has no separate 2D path: 2D content is 3D
	// content on a plane, drawn through the same pass, the same depth buffer and
	// the same camera as everything else. A 3D renderer, a UI renderer and an
	// editor viewport all record into it through the same wrapped graphics API.
	// All errors are logged through the Log module; nothing throws and every
	// creation function returns an invalid (0) handle on failure.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API VulkanRenderer : public IGraphics
	{
	public:
		// CAPACITY, not policy: the frame resources and descriptor sets are fixed
		// arrays, so this is the most frames in flight the renderer can run. The
		// configured count (engine.yaml graphics.framesInFlight) is clamped to it
		// at Initialize; every per-frame loop below uses the configured count.
		static constexpr uint32 k_nMaxFramesInFlight = 4;

		// The presentation engine keeps a reference to the semaphore a submit
		// signaled until the image is presented again, so there has to be one
		// render-finished semaphore PER SWAPCHAIN IMAGE - a per-frame-in-flight
		// semaphore would be re-signaled while still in use.
		static constexpr uint32 k_nMaxSwapChainImageCount = 8;

		// The most views one MULTIVIEW render pass of this engine may address.
		// The device may offer fewer (VkPhysicalDeviceMultiviewProperties::
		// maxMultiviewViewCount); a target that asks for more is refused by name.
		static constexpr uint32 k_nMaxMultiviewViewCount = 8;

		~VulkanRenderer() override;

		// -------- Backend lifetime --------
		bool Initialize(void* pNativeWindowHandle) override;
		void Shutdown() override;
		void OnWindowResize(uint32 uWidth, uint32 uHeight) override;
		bool RenderFrame() override;

		// -------- Wrapped graphics API: buffers --------
		RhiBufferHandle CreateBuffer(const RhiBufferDescriptor& descriptor) override;
		void DestroyBuffer(RhiBufferHandle uBuffer) override;
		bool UpdateBuffer(RhiBufferHandle uBuffer, uint32 uByteOffset, const void* pData, uint32 uByteCount) override;

		// -------- Wrapped graphics API: shaders --------
		RhiShaderHandle CreateShader(
			RhiShaderStage eStage,
			const char* pEntryPointName,
			const void* pSpirvCode,
			uint32 uByteCount) override;
		void DestroyShader(RhiShaderHandle uShader) override;

		// -------- Wrapped graphics API: textures (bindless slots) --------
		RhiTextureHandle CreateTexture(const RhiTextureDescriptor& descriptor, const void* pPixelDataRgba8) override;
		void DestroyTexture(RhiTextureHandle uTexture) override;
		int32 GetTextureBindlessSlot(RhiTextureHandle uTexture) const override;

		// -------- Wrapped graphics API: pipelines --------
		RhiPipelineHandle CreateGraphicsPipeline(const RhiGraphicsPipelineState& state) override;
		void DestroyGraphicsPipeline(RhiPipelineHandle uPipeline) override;

		// -------- Wrapped graphics API: offscreen render targets --------
		RhiRenderTargetHandle CreateRenderTarget(const RhiRenderTargetDescriptor& descriptor) override;
		void DestroyRenderTarget(RhiRenderTargetHandle uRenderTarget) override;
		int32 GetRenderTargetBindlessSlot(
			RhiRenderTargetHandle uRenderTarget,
			RhiRenderTargetAttachment eAttachment) const override;
		void GetRenderTargetExtent(
			RhiRenderTargetHandle uRenderTarget,
			uint32& outWidth,
			uint32& outHeight) const override;
		uint32 GetRenderTargetViewCount(RhiRenderTargetHandle uRenderTarget) const override;
		bool ReadRenderTargetViewPixel(
			RhiRenderTargetHandle uRenderTarget,
			uint32 uViewIndex,
			uint32 uX,
			uint32 uY,
			uint32& outPixelRgba8) override;

		// The number of sampled-image slots every bindless descriptor set of this
		// renderer was allocated with (4096, 8192 or 65535 - see
		// ShaderBindings::ChooseBindlessTextureCapacity).
		uint32 GetBindlessTextureCapacity() const override { return m_nBindlessTextureCapacity; }

		// The device's GPU memory allocator (RHI/GpuAllocator.h). It is what every
		// buffer this renderer creates is bound into: the interface is what the
		// rest of the engine sees, so no caller needs a Vulkan header to inspect
		// or measure video memory.
		IGpuAllocator* GetGpuAllocator() const override
		{
			return const_cast<VulkanGpuAllocator*>(&m_Context.GetGpuAllocator());
		}

		// CAPS the capacity the device's own limits would choose, and has to be set
		// BEFORE Initialize(). It is a DIAGNOSTIC: the smaller sets are the same
		// code path with fewer slots, and a run on a device that would never choose
		// 4096 is how that path is exercised. 0 - the default - measures the device,
		// and a value the device cannot hold is not honoured (the device's own
		// answer is kept, and the log says so).
		void SetBindlessTextureCapacityOverride(uint32 uCapacity) override { m_nBindlessTextureCapacityOverride = uCapacity; }

		// Views the DEVICE can address in one multiview pass. It is 1 when the
		// device has no multiview, and the offscreen pass of a view count above it
		// is refused by name rather than created.
		uint32 GetMaxMultiviewViewCount() const override { return m_Context.GetDeviceProperties().uMaxMultiviewViewCount; }

		// -------- Wrapped graphics API: the back buffer --------
		void GetBackbufferExtent(uint32& outWidth, uint32& outHeight) const override;

		// Reads the most recently presented swapchain image back to the CPU and
		// writes it as a 32-bit BMP (used by automated acceptance tests).
		bool CaptureFramebuffer(const String& sFilePath) override;

		const char* GetDeviceDescription() const override { return m_Context.GetDeviceProperties().sDeviceName.GetData(); }

		const VulkanDeviceProperties& GetDeviceProperties() const { return m_Context.GetDeviceProperties(); }

		// Bytes the engine's camera block occupies. A shader whose camera block is
		// larger than this cannot be drawn with, so the number is checked against
		// the range a uniform block is bound with while this file compiles.
		static constexpr uint32 GetCameraUniformByteSize();

	private:
		// One buffer created through the wrapped graphics API. The ACTIVE flag and
		// the slot GENERATION come from RhiHandleSlot (RhiTypes.h): releasing the
		// buffer ages the generation, so every handle naming it stops resolving.
		struct BufferEntry : RhiHandleSlot
		{
			bool bIsDynamic = false;
			VkDeviceSize nByteSize = 0;
			VulkanBuffer Buffer;
		};

		// One compiled shader module created through the wrapped graphics API,
		// together with the entry point the stage will run.
		struct ShaderEntry : RhiHandleSlot
		{
			RhiShaderStage eStage = RhiShaderStage::Vertex;
			VkShaderModule VkShader = VK_NULL_HANDLE;
			char EntryPointName[k_nMaxShaderEntryPointNameLength] = {};
		};

		// One texture; uBindlessSlot is where the shaders find it.
		struct TextureEntry : RhiHandleSlot
		{
			uint32 uBindlessSlot = 0;
			VulkanImage Image;
		};

		// One graphics pipeline created through the wrapped graphics API.
		struct PipelineEntry : RhiHandleSlot
		{
			VulkanPipeline Pipeline;
		};

		// One OFFSCREEN render target created through the wrapped graphics API:
		// the attachments, the framebuffer that binds them to the engine's
		// offscreen render pass, and the BINDLESS SLOTS the colour and the depth
		// occupy so a shader can read what a pass on this target wrote.
		struct RenderTargetEntry : RhiHandleSlot
		{
			// True when the depth attachment is published as a bindless texture.
			// A target the RHI did not ask the depth of keeps the slot at -1, so
			// nothing can sample an attachment nobody wanted.
			bool bPublishDepth = false;

			int32 nColorBindlessSlot = -1;
			int32 nDepthBindlessSlot = -1;

			// Views the target's attachments have. 1 is the single-view target a
			// shadow map and a post-processing chain use; more than 1 makes the
			// render pass the target is drawn with a MULTIVIEW one, so one pass
			// writes the same geometry into several array layers.
			uint32 uViewCount = 1;

			// True once a recorded frame has opened a pass on this target. It is
			// what makes reading a pixel back LEGAL: an attachment is in
			// SHADER_READ_ONLY_OPTIMAL because a pass ended on it, and a target no
			// pass has touched is still UNDEFINED - reading that one would copy
			// bytes nothing wrote.
			bool bWasRenderedInto = false;

			VulkanRenderTarget Target;
		};

		struct FrameResources
		{
			VkCommandBuffer commandBuffer = VK_NULL_HANDLE;
			VulkanBuffer CameraUniformBuffer;

			// The per-draw constant blocks of this frame: one 256-byte slot per
			// recorded SetDrawConstants command, read through the dynamic offset
			// playback binds. The CPU never races the GPU because every frame in
			// flight owns its own buffer.
			VulkanBuffer DrawConstantBuffer;

			// The frame's own blocks, one 256-byte slot each, bound STATICALLY (they
			// do not change between the draws of one frame): slot 0 is the frame
			// globals, 1 the lighting, 2 the shadow data - the three fixed blocks the
			// engine fills itself. They live in one buffer because they are read
			// through one binding each, and a binding is a range.
			VulkanBuffer FrameGlobalsUniformBuffer;

			// The material block of the frame, read through a DYNAMIC offset: like
			// the per-draw blocks, one slot per draw, so two draws never share one.
			VulkanBuffer MaterialUniformBuffer;

			// THE USER BLOCK POOL of the frame: one 256-byte slot per binding slot
			// of the engine's set a shader's OWN constant buffer may take
			// (ShaderBindings::k_nMaxUserBlockSlotCount of them). Binding 8 + slot
			// names this buffer at that slot's offset, so a shader that declares a
			// block the engine does not know by name reads zeros until the frame
			// writes that slot - and a shader that never declares one costs nothing
			// but the descriptor.
			VulkanBuffer UserBlockUniformBuffer;

			VkSemaphore imageAvailableSemaphore = VK_NULL_HANDLE;
			VkFence inFlightFence = VK_NULL_HANDLE;
		};

		// The engine's camera block: binding 0 of the engine descriptor set. A
		// shader declares the members it needs (the first one is
		// "column_major float4x4 ViewProjectionMatrix"), and the render pipeline
		// decides WHICH camera fills it by handing one to the frame
		// (VspRhi_SetFrameCamera).
		//
		// The layout is the one a shader declares, member for member, and it is
		// EXACTLY the range the engine binds a block with
		// (ShaderBindings::k_nDrawConstantBufferByteSize) - a shader whose camera
		// block is larger than this cannot be drawn with, which the engine reports
		// while loading it.
		//
		// Those four matrices are therefore the whole block: what a shader
		// transforms with, and the order its own declaration has to keep. The lens
		// a Camera carries (its aperture, its focus distance, its clip planes) is
		// the pipeline's - the engine hands the camera over whole, and the block a
		// draw is bound with is one Vulkan range wide.
		struct CameraUniformData
		{
			float m4ViewProjection[16];    // offset 0
			float m4View[16];              // offset 64
			float m4Projection[16];        // offset 128
			float m4CameraToWorld[16];     // offset 192
		};

		// -------- Creation / destruction helpers --------
		bool CreateFrameResources();
		void DestroyFrameResources();

		// Rebuilds the swapchain for the size the window last reported
		// (OnWindowResize remembers it). Called at the TOP of a frame, before the
		// image is acquired, so a frame never draws into a swapchain the window
		// already outgrew - and never leaves a frame's fence reset without a
		// submit (see RenderFrame). Returns false on a hard failure.
		bool ApplyPendingWindowSize();

		void DestroyBuffers();
		void DestroyShaders();
		void DestroyTextures();
		void DestroyPipelines();
		void DestroyRenderTargets();

		// -------- Offscreen render targets --------
		// Creates the render pass offscreen targets with uViewCount views are
		// rendered with, and returns it (VK_NULL_HANDLE on failure). Its
		// attachment formats and its subpass attachment indices are the
		// swapchain's, which is what makes it COMPATIBLE with the pipelines the
		// managed side already built for the window: a pipeline needs no second
		// variant to render into a target. Only the LAYOUTS differ, because an
		// offscreen attachment ends where a shader can read it.
		//
		// One render pass exists PER VIEW COUNT, because a view mask is part of
		// render pass compatibility: a pipeline built for the single-view window
		// pass cannot be bound in a multiview pass, and a pipeline built for a
		// multiview pass may only be bound in a pass with the SAME mask. A
		// multiview pipeline is therefore created against the pass this returns.
		VkRenderPass EnsureOffscreenRenderPass(uint32 uViewCount);

		// Destroys every offscreen render pass. Called when the swapchain's
		// attachment formats change, because a pass built around the old ones is
		// no longer compatible with the window's.
		void DestroyOffscreenRenderPasses();

		// The lowest bindless slot neither a live texture nor a live target
		// occupies, with up to two slots this call is reserving at the same time
		// skipped. A render target claims a COLOUR slot and a DEPTH slot in one
		// call, and the second claim must not be handed the first one's slot.
		uint32 AcquireBindlessSlotExcluding(int32 nExcludedColorSlot, int32 nExcludedDepthSlot) const;

		// Writes a target's views into the bindless array, at the slots the target
		// recorded. The caller must have waited for the device to be idle.
		bool PublishRenderTargetViews(uint32 uRenderTargetIndex);

		// Rebuilds every live render target at the size the swapchain now has.
		// Called after a resize, because a target that kept its old size would
		// sample the wrong pixels and a framebuffer that disagrees with its
		// attachments is invalid.
		void RebuildRenderTargets();

		// The attachment a pass records into, and the colour it clears to. Every
		// field is 0 for the back buffer.
		struct RenderPassTarget
		{
			VkRenderPass vkRenderPass = VK_NULL_HANDLE;
			VkFramebuffer vkFramebuffer = VK_NULL_HANDLE;
			uint32 uWidth = 0;
			uint32 uHeight = 0;
			float fClearColor[4] = {};
			uint32 uBindlessColorSlot = UINT32_MAX;

			// False when the target resolved to the BACK BUFFER: only a pass on a
			// real target marks that target as drawn into (see PlaybackCommands).
			bool bIsOffscreen = false;
		};

		// Resolves a recorded SetRenderTarget handle into what a pass needs, or
		// into the back buffer's pass and framebuffer when the handle is 0 or is
		// not a live target.
		bool ResolveRenderPassTarget(
			RhiRenderTargetHandle uRenderTarget,
			uint32 uImageIndex,
			const float* pClearColor,
			RenderPassTarget& outTarget) const;

		// -------- Resource tables --------
		// Resolves a handle against one resource table through the shared
		// RhiHandleSlot contract (RhiTypes.h): the kind tag, the 1-based slot and
		// the slot generation are all compared, so a handle naming a destroyed or
		// recycled resource does not resolve. A rejected NON-ZERO handle writes one
		// line to the log (Debug handle validation); 0 means "none" and is silent.
		template <typename EntryType>
		EntryType* FindResource(RhiHandleKind eKind, ArrayList<EntryType>& Table, uint32 uHandle);

		template <typename EntryType>
		const EntryType* FindResource(RhiHandleKind eKind, const ArrayList<EntryType>& Table, uint32 uHandle) const;

		// ---- Pipeline builders are resolved through GraphicsSystem, so the
		// ---- backend only resolves its own handles here.
		bool GetPipelineShaderStage(RhiShaderHandle uShader, RhiShaderStage eStage, PipelineShaderStage& outStage) const;
		uint32 AcquireBindlessTextureSlot() const;

		// -------- Frame helpers --------
		void UpdateCameraUniform(uint32 uFrameIndex);

		// Copies every per-draw constant block of the frame into the frame's
		// draw-constant buffer, one slot each, so the dynamic offset of a command
		// addresses the block that command set. Returns false when a block does
		// not fit the slots the buffer has.
		bool UploadDrawConstants(uint32 uFrameIndex);

		// Binds the engine's descriptor set (set 0) with the three dynamic offsets
		// its dynamic bindings need, in binding order: the frame's camera block
		// (binding 0, always slot 0), the per-draw block (binding 1) and the draw's
		// material block (binding 4), each at the byte offset of its slot in the
		// frame's own buffer. The user block pool's slots are static descriptors
		// that name their own offsets, so they need no offset here.
		void BindEngineDescriptorSet(
			VkCommandBuffer commandBuffer,
			VkPipelineLayout pipelineLayout,
			uint32 uDrawConstantByteOffset,
			uint32 uMaterialConstantByteOffset);

		void RecordCommandBuffer(VkCommandBuffer commandBuffer, uint32 uImageIndex);

		// Plays the commands recorded in RenderCore back into the command
		// buffer. Returns true when the command list opened a render pass
		// itself (the caller then does not need its default pass).
		bool PlaybackCommands(VkCommandBuffer commandBuffer, uint32 uImageIndex);

		void RecordDefaultRenderPass(VkCommandBuffer commandBuffer, uint32 uImageIndex);
		// Opens the render pass a RenderPassTarget resolved to: its render pass,
		// its framebuffer, its extent and its clear colour, with the viewport and
		// scissor covering that attachment.
		void RecordRenderPassBegin(VkCommandBuffer commandBuffer, const RenderPassTarget& target);

		void RecordFullExtentViewportAndScissor(VkCommandBuffer commandBuffer);
		void RecordFullExtentViewportAndScissor(VkCommandBuffer commandBuffer, uint32 uWidth, uint32 uHeight);

		// -------- Device / swapchain --------
		VulkanContext m_Context;
		VulkanSwapChain m_SwapChain;
		FrameResources m_Frames[k_nMaxFramesInFlight];
		uint32 m_nCurrentFrameIndex = 0;

		// Frames in flight this run uses (engine.yaml graphics.framesInFlight,
		// clamped to k_nMaxFramesInFlight) and the per-draw constant-block count
		// (render.yaml rhi.maxDrawConstantBufferCount, clamped to
		// ShaderBindings::k_nMaxDrawConstantBufferCount). Both are read once in
		// Initialize so the arrays above can stay fixed.
		uint32 m_nFramesInFlight = 0;
		uint32 m_uMaxDrawConstantBufferCount = 0;
		VkDeviceSize m_nDrawConstantBufferByteSize = 0;

		// One render-finished semaphore per swapchain image (see
		// k_nMaxSwapChainImageCount); indexed by the acquired image.
		VkSemaphore m_RenderFinishedSemaphores[k_nMaxSwapChainImageCount] = {};

		// -------- Bindless descriptors (the only supported path) --------
		VulkanDescriptors m_BindlessDescriptors;

		// The render pass an OFFSCREEN target is rendered with, ONE PER VIEW
		// COUNT (index = view count, so index 0 is unused). Created the first time
		// a target of that view count is asked for and destroyed with the
		// renderer, because a target's framebuffer has to name it.
		VkRenderPass m_VkOffscreenRenderPasses[k_nMaxMultiviewViewCount + 1u] = {};

		// The capacity every bindless descriptor set was allocated with, read back
		// from the descriptors: a texture slot is checked against THIS, not against
		// the layout's 65535 ceiling.
		uint32 m_nBindlessTextureCapacity = 0;

		// The capacity a RUN forced, or 0 to measure the device. It is applied
		// once, while the renderer initializes, and read by nothing else.
		uint32 m_nBindlessTextureCapacityOverride = 0;

		// -------- Resources created through the wrapped graphics API --------
		ArrayList<BufferEntry> m_Buffers;
		ArrayList<ShaderEntry> m_Shaders;
		ArrayList<TextureEntry> m_Textures;
		ArrayList<PipelineEntry> m_Pipelines;
		ArrayList<RenderTargetEntry> m_RenderTargets;

		// -------- State --------
		bool m_bIsMinimized = false;
		bool m_bIsInitialized = false;

		// The window size the last resize reported, and whether one is waiting to
		// be applied. The swapchain is rebuilt from these at the top of the next
		// frame, never where the message arrives.
		uint32 m_nPendingWindowWidth = 0;
		uint32 m_nPendingWindowHeight = 0;
		bool m_bHasPendingWindowSize = false;

		// WHICH swapchain image has been presented, one flag per image. It is what
		// the framebuffer capture has to know before it touches an image it
		// acquired: an image this swapchain has already presented is in
		// PRESENT_SRC_KHR, and one it has NOT - a swapchain was just rebuilt by a
		// resize, or the capture took the image the frame was not going to present
		// - is still in UNDEFINED. The distinction is PER IMAGE, not per swapchain:
		// after a rebuild the first frame presents one image and leaves the other
		// untouched, and a capture can acquire either.
		bool m_bSwapChainImagePresented[k_nMaxSwapChainImageCount] = {};

		// One-shot: the frame states the light's box and bias once, because those
		// numbers are what a shadow complaint is always about.
		bool m_bHasLoggedShadowSetup = false;

		// Set when a pooled buffer allocation failed and the buffer fell back to
		// a dedicated vkAllocateMemory; the reason is logged once.
		bool m_bHasReportedPooledAllocationFallback = false;

		// Forgets that any image of the swapchain has been presented. Called
		// wherever the swapchain is rebuilt, because the rebuild replaces every
		// image with one that has never been presented.
		void ClearPresentedSwapChainImages();
	};
#pragma warning(pop)

	// Defined here because it sizes a private struct, and used at file scope to
	// check that the block the engine fills fits the range it is bound with.
	constexpr uint32 VulkanRenderer::GetCameraUniformByteSize()
	{
		return static_cast<uint32>(sizeof(VulkanRenderer::CameraUniformData));
	}
}