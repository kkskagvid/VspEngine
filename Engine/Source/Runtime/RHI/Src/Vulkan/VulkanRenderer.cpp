#include "Core/RuntimePCH.h"

#include "Core/Time.h"

#include <cstdio>
#include <cstring>

#include <glm/glm.hpp>
#include <glm/gtc/matrix_transform.hpp>

#include "Core/EngineSettings.h"
#include "Core/Logging/Log.h"
#include "RHI/ShaderBindings.h"
#include "RHI/Vulkan/VulkanRenderer.h"

#include <cstdio>

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanRenderer";

	// Byte size of the per-draw constant buffer of one frame: one slot per block
	// the frame may set, each slot as large as the range the binding covers.
	// Blocks the engine fills itself and binds statically, one slot each, in the
	// frame-globals buffer: the frame globals, the lighting and the shadow data.
	static constexpr uint32 k_nFrameGlobalBlockCount = 3u;

	// The frame globals block the engine fills itself, member for member what a
	// shader declares inside CONSTANT_BUFFER(PerFrame). It is 16 bytes of content
	// in a 256-byte slot: the slot size is what the engine binds a block with, and
	// a shader that declares more members than this reads zeros.
	struct FrameGlobalsUniformData
	{
		uint32 uFrameIndex = 0u;
		float fElapsedTime = 0.0f;
		float fDeltaTime = 0.0f;
		float fUnscaledDeltaTime = 0.0f;
	};

	// The per-draw constant buffer's size is RUNTIME policy: one slot per block
	// the frame may set (render.yaml rhi.maxDrawConstantBufferCount), each slot as
	// large as the range the binding covers (the 256-byte ShaderBindings
	// contract). It is computed in Initialize() and kept in
	// m_nDrawConstantBufferByteSize.

	// Range one slot of the frame's user block pool covers: the same range every
	// uniform block is bound with, so a block that fits a draw block fits a pool
	// slot.
	static constexpr VkDeviceSize k_nUserBlockSlotByteSize =
		static_cast<VkDeviceSize>(ShaderBindings::k_nDrawConstantBufferByteSize);

	// The bindless slot a frame with NO shadow map writes into VspShadow. Zero is
	// a legal texture slot, so "no map" must be a value no slot can have; a
	// shadow-receiving shader compares against it and stays fully lit.
	static constexpr uint32 k_nNoShadowMapSlot = 0xFFFFFFFFu;

	// The camera block the engine fills has to fit the range it is bound with: a
	// shader that declares a larger camera block is refused while loading it, so
	// the two can never disagree.
	static_assert(VulkanRenderer::GetCameraUniformByteSize() <= ShaderBindings::k_nDrawConstantBufferByteSize,
		"the engine's camera block does not fit the range a uniform block is bound with");
	// -------------------------------------------------------------------------
	// Resource tables
	// -------------------------------------------------------------------------

	// The whole lookup rule is ResolveRhiHandle (RhiTypes.h): kind tag, 1-based
	// slot and slot generation. This wrapper adds the two things a backend has and
	// the type header should not know about - the Log line naming the rejected
	// handle, and "0 means none, not an error". The REJECTION happens always; the
	// Debug switch only decides whether it is also logged, because a shipping
	// build should not format a line for a handle that never resolves.
	template <typename EntryType>
	EntryType* VulkanRenderer::FindResource(RhiHandleKind eKind, ArrayList<EntryType>& Table, uint32 uHandle)
	{
		uint32 uSlotIndex = 0;
		const RhiHandleResolution eResolution = ResolveRhiHandle(eKind, uHandle, Table, uSlotIndex);
		if (eResolution == RhiHandleResolution::Resolved)
		{
			return &Table[uSlotIndex];
		}

		if (eResolution != RhiHandleResolution::InvalidHandle && k_bLogRejectedRhiHandle)
		{
			LOG_WARNING(kLogTag, "Rejected the {} handle {}: {}.", GetRhiHandleKindName(eKind), uHandle,
				GetRhiHandleResolutionName(eResolution));
		}
		return nullptr;
	}

	template <typename EntryType>
	const EntryType* VulkanRenderer::FindResource(
		RhiHandleKind eKind,
		const ArrayList<EntryType>& Table,
		uint32 uHandle) const
	{
		return const_cast<VulkanRenderer*>(this)->FindResource(
			eKind, const_cast<ArrayList<EntryType>&>(Table), uHandle);
	}

	bool VulkanRenderer::GetPipelineShaderStage(
		RhiShaderHandle uShader,
		RhiShaderStage eStage,
		PipelineShaderStage& outStage) const
	{
		const ShaderEntry* pEntry = FindResource(RhiHandleKind::Shader, m_Shaders, uShader);
		if (pEntry == nullptr)
		{
			LOG_ERROR(kLogTag, "The shader handle {} is not live.", uShader);
			return false;
		}
		if (pEntry->eStage != eStage)
		{
			LOG_ERROR(kLogTag, "The shader handle {} was created for the other pipeline stage.", uShader);
			return false;
		}

		outStage.VkShader = pEntry->VkShader;
		outStage.pEntryPointName = pEntry->EntryPointName;
		return true;
	}

	uint32 VulkanRenderer::AcquireBindlessTextureSlot() const
	{
		// The lowest slot no live texture AND NO LIVE RENDER TARGET occupies.
		//
		// A render TARGET publishes its attachments into the same array a texture
		// does, so a texture that took a target's slot would overwrite the
		// descriptor a pass is about to sample - the scene would be sampled through
		// whatever image was created last (a font atlas is a black image with white
		// glyphs, which reads as a black frame). Slots are one namespace and every
		// claim on one has to see every other claim.
		return AcquireBindlessSlotExcluding(-1, -1);
	}

	// -------------------------------------------------------------------------
	// Lifecycle
	// -------------------------------------------------------------------------

	VulkanRenderer::~VulkanRenderer()
	{
		Shutdown();
	}

	bool VulkanRenderer::Initialize(void* pNativeWindowHandle)
	{
		// THE RUN'S POLICY, not literals: engine.yaml owns the window and graphics
		// settings, render.yaml the renderer's own limits. A renderer that cannot
		// read them reports the failure and refuses to start.
		EngineSettings& settings = EngineSettings::Get();
		if (!settings.IsLoaded())
		{
			LOG_ERROR(kLogTag, "EngineSettings is not loaded; the renderer cannot be configured.");
			return false;
		}

		// 1. Context facade (instance + surface + device), then the swapchain
		//    and the per-frame resources.
		if (!m_Context.Initialize(settings.Window.sTitle, pNativeWindowHandle))
		{
			// Device below Vulkan 1.3 lands here: the context has already
			// logged the "Unsupported device" details through the Log module.
			return false;
		}

		// FRAMES IN FLIGHT: a graphics setting (engine.yaml), clamped to the
		// documented capacity of the fixed per-frame arrays.
		m_nFramesInFlight = settings.Graphics.uFramesInFlight;
		if (m_nFramesInFlight == 0)
		{
			LOG_ERROR(kLogTag, "graphics.framesInFlight is 0; the renderer needs at least one frame in flight.");
			return false;
		}
		if (m_nFramesInFlight > k_nMaxFramesInFlight)
		{
			LOG_WARNING(kLogTag, "graphics.framesInFlight is {}; the renderer is built for at most {}, which is used.",
				m_nFramesInFlight, k_nMaxFramesInFlight);
			m_nFramesInFlight = k_nMaxFramesInFlight;
		}

		// RENDER POLICY: the per-frame constant-block slots and therefore the size
		// of the buffers that hold them — render.yaml, parsed and validated once at
		// startup and carried in EngineSettings as typed values. This path no
		// longer opens the document.
		if (!settings.Subsystem.bIsValidated)
		{
			LOG_ERROR(kLogTag, "The validated subsystem documents are not loaded; the renderer has no draw-constant policy.");
			return false;
		}
		m_uMaxDrawConstantBufferCount = settings.Subsystem.Render.uMaxDrawConstantBufferCount;
		if (m_uMaxDrawConstantBufferCount == 0)
		{
			// Unreachable after validation (a zero limit is refused at startup).
			LOG_ERROR(kLogTag, "rhi.maxDrawConstantBufferCount is 0; the renderer cannot bind any draw constants.");
			return false;
		}
		if (m_uMaxDrawConstantBufferCount > ShaderBindings::k_nMaxDrawConstantBufferCount)
		{
			LOG_WARNING(kLogTag, "rhi.maxDrawConstantBufferCount is {}; the engine's documented ceiling is {}, which is used.",
				m_uMaxDrawConstantBufferCount, ShaderBindings::k_nMaxDrawConstantBufferCount);
			m_uMaxDrawConstantBufferCount = ShaderBindings::k_nMaxDrawConstantBufferCount;
		}
		m_nDrawConstantBufferByteSize =
			static_cast<VkDeviceSize>(m_uMaxDrawConstantBufferCount) *
			static_cast<VkDeviceSize>(ShaderBindings::k_nDrawConstantBufferByteSize);

		if (!m_SwapChain.Initialize(m_Context, settings.Window.uWidth, settings.Window.uHeight)) return false;
		if (!CreateFrameResources()) return false;

		// 2. Bindless descriptors: layout + pool + one set per frame. The
		//    texture slots stay empty until the managed render pipeline creates
		//    its textures through CreateTexture.
		//
		//    THE CAPACITY LADDER IS CONFIGURED (engine.yaml
		//    graphics.bindlessCapacities) and the CHOSEN capacity is the largest
		//    ladder value the device's own two limits can hold. A device that
		//    cannot hold even the smallest configured capacity cannot run this
		//    bindless engine and is refused here by name.
		const GraphicsSettings& graphics = settings.Graphics;
		const uint32 uBindlessCapacities[3] =
		{
			graphics.uBindlessCapacitySmall,
			graphics.uBindlessCapacityMedium,
			graphics.uBindlessCapacityLarge,
		};
		if (uBindlessCapacities[0] == 0 ||
			uBindlessCapacities[1] <= uBindlessCapacities[0] ||
			uBindlessCapacities[2] <= uBindlessCapacities[1] ||
			uBindlessCapacities[2] > ShaderBindings::k_nMaxBindlessTextureCount)
		{
			LOG_ERROR(kLogTag,
				"graphics.bindlessCapacities must be three increasing counts ending at or below the {} slot layout ceiling; "
				"the configuration names [{}, {}, {}].",
				ShaderBindings::k_nMaxBindlessTextureCount,
				uBindlessCapacities[0], uBindlessCapacities[1], uBindlessCapacities[2]);
			return false;
		}

		const VulkanDeviceProperties& deviceProperties = m_Context.GetDeviceProperties();
		const uint32 uDeviceSampledImageLimit =
			(deviceProperties.uMaxPerStageSampledImages < deviceProperties.uMaxDescriptorSetSampledImages)
				? deviceProperties.uMaxPerStageSampledImages
				: deviceProperties.uMaxDescriptorSetSampledImages;

		m_nBindlessTextureCapacity = 0;
		for (int32 nCapacityIndex = 2; nCapacityIndex >= 0; --nCapacityIndex)
		{
			if (uDeviceSampledImageLimit >= uBindlessCapacities[nCapacityIndex])
			{
				m_nBindlessTextureCapacity = uBindlessCapacities[nCapacityIndex];
				break;
			}
		}
		if (m_nBindlessTextureCapacity == 0u)
		{
			LOG_ERROR(kLogTag,
				"Unsupported device: '{}' reports {} sampled image(s) per stage and {} per set, and this engine "
				"needs at least {} for its bindless texture array.",
				deviceProperties.sDeviceName,
				deviceProperties.uMaxPerStageSampledImages,
				deviceProperties.uMaxDescriptorSetSampledImages,
				uBindlessCapacities[0]);
			return false;
		}

		// A capacity a configuration or a run forced caps what the device would
		// have chosen. It must be one of the CONFIGURED ladder values: a number
		// outside the ladder would allocate a set the layout was not described
		// for. The run's own override (the Launch command line) wins over the
		// engine.yaml one.
		if (m_nBindlessTextureCapacityOverride == 0u)
		{
			m_nBindlessTextureCapacityOverride = graphics.uBindlessCapacityOverride;
		}
		if (m_nBindlessTextureCapacityOverride != 0u)
		{
			const bool bIsConfiguredCapacity =
				m_nBindlessTextureCapacityOverride == uBindlessCapacities[0] ||
				m_nBindlessTextureCapacityOverride == uBindlessCapacities[1] ||
				m_nBindlessTextureCapacityOverride == uBindlessCapacities[2];
			if (!bIsConfiguredCapacity)
			{
				LOG_ERROR(kLogTag,
					"The bindless texture capacity override {} is not one of the configured capacities [{}, {}, {}].",
					m_nBindlessTextureCapacityOverride,
					uBindlessCapacities[0], uBindlessCapacities[1], uBindlessCapacities[2]);
				return false;
			}

			if (m_nBindlessTextureCapacityOverride < m_nBindlessTextureCapacity)
			{
				LOG_INFO(kLogTag,
					"The bindless texture capacity is capped at {} slot(s) for this run (the device itself reports room for {}).",
					m_nBindlessTextureCapacityOverride, m_nBindlessTextureCapacity);
				m_nBindlessTextureCapacity = m_nBindlessTextureCapacityOverride;
			}
			else
			{
				LOG_INFO(kLogTag,
					"The bindless texture capacity was asked to be {} slot(s), and the device holds {}; the device's own answer is used.",
					m_nBindlessTextureCapacityOverride, m_nBindlessTextureCapacity);
			}
		}

		const VulkanBuffer* ppFrameCameraBuffers[k_nMaxFramesInFlight] = {};
		const VulkanBuffer* ppFrameDrawConstantBuffers[k_nMaxFramesInFlight] = {};
		const VulkanBuffer* ppFrameGlobalBuffers[k_nMaxFramesInFlight] = {};
		const VulkanBuffer* ppFrameMaterialBuffers[k_nMaxFramesInFlight] = {};
		const VulkanBuffer* ppFrameUserBlockBuffers[k_nMaxFramesInFlight] = {};
		for (uint32 uFrameIndex = 0; uFrameIndex < m_nFramesInFlight; ++uFrameIndex)
		{
			ppFrameCameraBuffers[uFrameIndex] = &m_Frames[uFrameIndex].CameraUniformBuffer;
			ppFrameDrawConstantBuffers[uFrameIndex] = &m_Frames[uFrameIndex].DrawConstantBuffer;
			ppFrameGlobalBuffers[uFrameIndex] = &m_Frames[uFrameIndex].FrameGlobalsUniformBuffer;
			ppFrameMaterialBuffers[uFrameIndex] = &m_Frames[uFrameIndex].MaterialUniformBuffer;
			ppFrameUserBlockBuffers[uFrameIndex] = &m_Frames[uFrameIndex].UserBlockUniformBuffer;
		}
		if (!m_BindlessDescriptors.Create(
			m_Context, m_nFramesInFlight, m_nBindlessTextureCapacity,
			ppFrameCameraBuffers, ppFrameDrawConstantBuffers,
			ppFrameGlobalBuffers, ppFrameMaterialBuffers, ppFrameUserBlockBuffers))
		{
			return false;
		}

		// Nothing else is created here: buffers, shaders, textures and
		// pipelines all come from the managed render pipeline through the
		// wrapped graphics API.
		m_bIsInitialized = true;
		LOG_INFO(kLogTag,
			"Renderer ready (feature path: Vulkan 1.3 bindless, {} bindless texture slot(s), {} frame(s) in flight, "
			"{} draw constant slot(s) per frame, multiview {}).",
			m_nBindlessTextureCapacity, m_nFramesInFlight, m_uMaxDrawConstantBufferCount,
			deviceProperties.bSupportsMultiview ? "available" : "unavailable");
		return true;
	}

	void VulkanRenderer::Shutdown()
	{
		if (m_Context.IsInitialized())
		{
			m_Context.WaitIdle();
		}

		// Pipelines reference the swapchain render pass, the resources
		// reference the descriptor sets and the frame resources own the
		// per-frame uniform buffers, so teardown walks the graph backwards.
		DestroyRenderTargets();
		DestroyPipelines();
		DestroyBuffers();
		DestroyTextures();
		DestroyShaders();
		DestroyFrameResources();
		m_BindlessDescriptors.Destroy(m_Context);

		m_SwapChain.Destroy();
		m_Context.Destroy();
		m_bIsInitialized = false;
	}

	void VulkanRenderer::OnWindowResize(uint32 uWidth, uint32 uHeight)
	{
		// The size is REMEMBERED, not acted on. The window reports its new size
		// from the message pump, which runs between two frames, and the swapchain
		// cannot be rebuilt there: the frame the engine is in the middle of may
		// still be in flight, and the very next frame has to draw into a
		// swapchain that matches the window. So the rebuild happens at the top of
		// the next frame (ApplyPendingWindowSize), which is the one place that
		// owns the swapchain's lifetime.
		if (!m_bIsInitialized)
		{
			return;
		}

		m_nPendingWindowWidth = uWidth;
		m_nPendingWindowHeight = uHeight;
		m_bHasPendingWindowSize = true;

		// A window with no client area (minimized) has no swapchain to rebuild,
		// and no frame to draw: the flag is what the frame loop reads.
		m_bIsMinimized = (uWidth == 0 || uHeight == 0);
	}

	void VulkanRenderer::DestroyBuffers()
	{
		if (!m_Context.IsInitialized())
		{
			m_Buffers.Clear();
			return;
		}

		for (size_t nEntryIndex = 0; nEntryIndex < m_Buffers.GetSize(); ++nEntryIndex)
		{
			if (m_Buffers[nEntryIndex].bIsActive)
			{
				m_Buffers[nEntryIndex].Buffer.Destroy(m_Context);
				m_Buffers[nEntryIndex].Release();
			}
		}
		m_Buffers.Clear();
	}

	void VulkanRenderer::DestroyShaders()
	{
		if (!m_Context.IsInitialized())
		{
			m_Shaders.Clear();
			return;
		}

		const VkDevice device = m_Context.GetDevice();
		for (size_t nEntryIndex = 0; nEntryIndex < m_Shaders.GetSize(); ++nEntryIndex)
		{
			ShaderEntry& entry = m_Shaders[nEntryIndex];
			if (entry.bIsActive && entry.VkShader != VK_NULL_HANDLE)
			{
				vkDestroyShaderModule(device, entry.VkShader, nullptr);
			}
			entry.VkShader = VK_NULL_HANDLE;
			entry.Release();
		}
		m_Shaders.Clear();
	}

	void VulkanRenderer::DestroyTextures()
	{
		if (!m_Context.IsInitialized())
		{
			m_Textures.Clear();
			return;
		}

		for (size_t nEntryIndex = 0; nEntryIndex < m_Textures.GetSize(); ++nEntryIndex)
		{
			TextureEntry& entry = m_Textures[nEntryIndex];
			if (entry.bIsActive)
			{
				entry.Image.Destroy(m_Context);
				entry.Release();
			}
		}
		m_Textures.Clear();
	}

	void VulkanRenderer::DestroyPipelines()
	{
		if (!m_Context.IsInitialized())
		{
			m_Pipelines.Clear();
			return;
		}

		for (size_t nEntryIndex = 0; nEntryIndex < m_Pipelines.GetSize(); ++nEntryIndex)
		{
			PipelineEntry& entry = m_Pipelines[nEntryIndex];
			if (entry.bIsActive)
			{
				entry.Pipeline.Destroy(m_Context);
				entry.Release();
			}
		}
		m_Pipelines.Clear();
	}

	// -------------------------------------------------------------------------
	// Wrapped graphics API: buffers
	// -------------------------------------------------------------------------

	RhiBufferHandle VulkanRenderer::CreateBuffer(const RhiBufferDescriptor& descriptor)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "CreateBuffer: the renderer is not initialized.");
			return k_nInvalidRhiHandle;
		}

		VkBufferUsageFlags eUsage = (descriptor.eUsage == RhiBufferUsage::Index)
			? VK_BUFFER_USAGE_INDEX_BUFFER_BIT
			: VK_BUFFER_USAGE_VERTEX_BUFFER_BIT;

		VkMemoryPropertyFlags eProperties = VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT;
		if (descriptor.bIsDynamic)
		{
			// A dynamic buffer is written straight from the CPU every frame.
			eProperties = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
		}
		else
		{
			// A static buffer is filled through a staging copy.
			eUsage |= VK_BUFFER_USAGE_TRANSFER_DST_BIT;
		}

		BufferEntry entry;
		entry.bIsActive = true;
		entry.bIsDynamic = descriptor.bIsDynamic;
		entry.nByteSize = descriptor.uByteSize;

		// Buffers are suballocated out of the device's GPU allocator blocks: the
		// allocator owns the VkDeviceMemory, this renderer owns the VkBuffer, and
		// the two are joined by vkBindBufferMemory at the block offset. A
		// dedicated allocation remains the fallback, so a failed pooled
		// allocation degrades instead of refusing the buffer.
		if (!entry.Buffer.AllocatePooled(m_Context, m_Context.GetGpuAllocator(),
			descriptor.uByteSize, eUsage, eProperties))
		{
			if (!m_bHasReportedPooledAllocationFallback)
			{
				m_bHasReportedPooledAllocationFallback = true;
				LOG_WARNING(kLogTag,
					"A suballocated buffer could not be created; falling back to a dedicated device-memory allocation.");
			}
			if (!entry.Buffer.Allocate(m_Context, descriptor.uByteSize, eUsage, eProperties))
			{
				return k_nInvalidRhiHandle;
			}
		}

		// Recycle a released slot before growing the table. The handle carries the
		// resource KIND and the generation the slot publishes, so the handle that
		// named the released buffer no longer resolves (AcquireRhiHandleSlot).
		return AcquireRhiHandleSlot(m_Buffers, entry, RhiHandleKind::Buffer);
	}

	void VulkanRenderer::DestroyBuffer(RhiBufferHandle uBuffer)
	{
		BufferEntry* pEntry = FindResource(RhiHandleKind::Buffer, m_Buffers, uBuffer);
		if (pEntry == nullptr)
		{
			return;
		}

		m_Context.WaitIdle();
		pEntry->Buffer.Destroy(m_Context);
		pEntry->Release();
		pEntry->bIsDynamic = false;
		pEntry->nByteSize = 0;
	}

	bool VulkanRenderer::UpdateBuffer(
		RhiBufferHandle uBuffer,
		uint32 uByteOffset,
		const void* pData,
		uint32 uByteCount)
	{
		BufferEntry* pEntry = FindResource(RhiHandleKind::Buffer, m_Buffers, uBuffer);
		if (pEntry == nullptr || pData == nullptr || uByteCount == 0)
		{
			LOG_ERROR(kLogTag, "UpdateBuffer: the buffer handle is not live or the range is empty.");
			return false;
		}
		if (static_cast<VkDeviceSize>(uByteOffset) + uByteCount > pEntry->nByteSize)
		{
			LOG_ERROR(kLogTag, "UpdateBuffer: the range [{}, {}) exceeds the {} byte buffer.",
				uByteOffset, uByteOffset + uByteCount, static_cast<uint32>(pEntry->nByteSize));
			return false;
		}

		if (pEntry->bIsDynamic)
		{
			return pEntry->Buffer.WriteData(m_Context, uByteOffset, pData, uByteCount);
		}

		// Static buffer: upload through a host-visible staging buffer and a
		// one-shot copy (the helper waits for the queue, so the buffer is
		// ready before this call returns).
		VkBuffer stagingBuffer = VK_NULL_HANDLE;
		VkDeviceMemory stagingBufferMemory = VK_NULL_HANDLE;
		m_Context.AllocateBuffer(
			uByteCount,
			VK_BUFFER_USAGE_TRANSFER_SRC_BIT,
			VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
			stagingBuffer,
			stagingBufferMemory);
		if (stagingBuffer == VK_NULL_HANDLE)
		{
			return false;
		}

		// A failed map leaves the pointer null, so it is checked before the copy:
		// otherwise the upload of a static buffer would crash instead of failing.
		void* pMappedData = nullptr;
		const VkResult eMapResult =
			vkMapMemory(m_Context.GetDevice(), stagingBufferMemory, 0, uByteCount, 0, &pMappedData);
		if (eMapResult != VK_SUCCESS || pMappedData == nullptr)
		{
			LOG_ERROR(kLogTag, "UpdateBuffer: vkMapMemory failed with {} for {} byte(s).",
				static_cast<int32>(eMapResult), uByteCount);
			vkDestroyBuffer(m_Context.GetDevice(), stagingBuffer, nullptr);
			vkFreeMemory(m_Context.GetDevice(), stagingBufferMemory, nullptr);
			return false;
		}

		memcpy(pMappedData, pData, uByteCount);
		vkUnmapMemory(m_Context.GetDevice(), stagingBufferMemory);

		VkCommandBuffer commandBuffer = m_Context.BeginOneTimeCommandBuffer();
		bool bSuccess = (commandBuffer != VK_NULL_HANDLE);
		if (bSuccess)
		{
			VkBufferCopy copyRegion = {};
			copyRegion.srcOffset = 0;
			copyRegion.dstOffset = uByteOffset;
			copyRegion.size = uByteCount;
			vkCmdCopyBuffer(commandBuffer, stagingBuffer, pEntry->Buffer.GetBuffer(), 1, &copyRegion);
			bSuccess = m_Context.EndOneTimeCommandBuffer(commandBuffer);
		}

		vkDestroyBuffer(m_Context.GetDevice(), stagingBuffer, nullptr);
		vkFreeMemory(m_Context.GetDevice(), stagingBufferMemory, nullptr);
		return bSuccess;
	}

	// -------------------------------------------------------------------------
	// Wrapped graphics API: shaders
	// -------------------------------------------------------------------------

	RhiShaderHandle VulkanRenderer::CreateShader(
		RhiShaderStage eStage,
		const char* pEntryPointName,
		const void* pSpirvCode,
		uint32 uByteCount)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "CreateShader: the renderer is not initialized.");
			return k_nInvalidRhiHandle;
		}
		if (pEntryPointName == nullptr || *pEntryPointName == '\0')
		{
			LOG_ERROR(kLogTag, "CreateShader: the entry point name is empty.");
			return k_nInvalidRhiHandle;
		}

		const VkShaderModule shaderModule = m_Context.CreateShaderModule(
			static_cast<const uint32*>(pSpirvCode), uByteCount);
		if (shaderModule == VK_NULL_HANDLE)
		{
			return k_nInvalidRhiHandle;
		}

		ShaderEntry entry;
		entry.bIsActive = true;
		entry.eStage = eStage;
		entry.VkShader = shaderModule;
		strncpy_s(entry.EntryPointName, sizeof(entry.EntryPointName), pEntryPointName, _TRUNCATE);

		return AcquireRhiHandleSlot(m_Shaders, entry, RhiHandleKind::Shader);
	}

	void VulkanRenderer::DestroyShader(RhiShaderHandle uShader)
	{
		ShaderEntry* pEntry = FindResource(RhiHandleKind::Shader, m_Shaders, uShader);
		if (pEntry == nullptr)
		{
			return;
		}

		m_Context.WaitIdle();
		if (pEntry->VkShader != VK_NULL_HANDLE)
		{
			vkDestroyShaderModule(m_Context.GetDevice(), pEntry->VkShader, nullptr);
			pEntry->VkShader = VK_NULL_HANDLE;
		}
		pEntry->Release();
	}

	// -------------------------------------------------------------------------
	// Wrapped graphics API: textures
	// -------------------------------------------------------------------------

	RhiTextureHandle VulkanRenderer::CreateTexture(
		const RhiTextureDescriptor& descriptor,
		const void* pPixelDataRgba8)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "CreateTexture: the renderer is not initialized.");
			return k_nInvalidRhiHandle;
		}

		const uint32 uBindlessSlot = AcquireBindlessTextureSlot();
		if (uBindlessSlot == UINT32_MAX)
		{
			LOG_ERROR(kLogTag, "CreateTexture: every bindless texture slot is taken.");
			return k_nInvalidRhiHandle;
		}

		TextureEntry entry;
		entry.bIsActive = true;
		entry.uBindlessSlot = uBindlessSlot;
		if (!entry.Image.Create(m_Context, descriptor.uWidth, descriptor.uHeight, pPixelDataRgba8))
		{
			return k_nInvalidRhiHandle;
		}

		// The descriptor sets are read by in-flight frames, so the update has
		// to wait for the device to go idle.
		m_Context.WaitIdle();
		if (!m_BindlessDescriptors.WriteTextureSlot(m_Context, uBindlessSlot, entry.Image.GetView()))
		{
			entry.Image.Destroy(m_Context);
			return k_nInvalidRhiHandle;
		}

		return AcquireRhiHandleSlot(m_Textures, entry, RhiHandleKind::Texture);
	}

	void VulkanRenderer::DestroyTexture(RhiTextureHandle uTexture)
	{
		TextureEntry* pEntry = FindResource(RhiHandleKind::Texture, m_Textures, uTexture);
		if (pEntry == nullptr)
		{
			return;
		}

		m_Context.WaitIdle();
		pEntry->Image.Destroy(m_Context);
		pEntry->Release();
	}

	int32 VulkanRenderer::GetTextureBindlessSlot(RhiTextureHandle uTexture) const
	{
		const TextureEntry* pEntry = FindResource(RhiHandleKind::Texture, m_Textures, uTexture);
		return pEntry != nullptr ? static_cast<int32>(pEntry->uBindlessSlot) : -1;
	}

	// -------------------------------------------------------------------------
	// Wrapped graphics API: pipelines
	// -------------------------------------------------------------------------

	RhiPipelineHandle VulkanRenderer::CreateGraphicsPipeline(const RhiGraphicsPipelineState& state)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "CreateGraphicsPipeline: the renderer is not initialized.");
			return k_nInvalidRhiHandle;
		}

		PipelineShaderStage vertexStage;
		PipelineShaderStage fragmentStage;
		if (!GetPipelineShaderStage(state.uVertexShader, RhiShaderStage::Vertex, vertexStage) ||
			!GetPipelineShaderStage(state.uFragmentShader, RhiShaderStage::Fragment, fragmentStage))
		{
			return k_nInvalidRhiHandle;
		}

		// WHICH RENDER PASS the pipeline is built against follows from the views it
		// draws: single-view pipelines - everything that draws into the window and
		// into an ordinary offscreen target - are built against the SWAPCHAIN pass,
		// which the single-view offscreen pass is compatible with. A multiview
		// pipeline is built against the multiview offscreen pass of its own view
		// count, because a view mask is part of render pass compatibility and the
		// single-view pass could not be bound in it.
		VkRenderPass vkPipelineRenderPass = m_SwapChain.GetRenderPass();
		if (state.uViewCount > 1u)
		{
			vkPipelineRenderPass = EnsureOffscreenRenderPass(state.uViewCount);
			if (vkPipelineRenderPass == VK_NULL_HANDLE)
			{
				LOG_ERROR(kLogTag,
					"CreateGraphicsPipeline: the {}-view render pass could not be created, so the pipeline was not built.",
					state.uViewCount);
				return k_nInvalidRhiHandle;
			}
		}

		PipelineEntry entry;
		entry.bIsActive = true;
		if (!entry.Pipeline.Create(
			m_Context,
			vkPipelineRenderPass,
			m_BindlessDescriptors.GetLayout(),
			m_BindlessDescriptors.GetBindlessLayout(),
			vertexStage,
			fragmentStage,
			state))
		{
			return k_nInvalidRhiHandle;
		}

		return AcquireRhiHandleSlot(m_Pipelines, entry, RhiHandleKind::Pipeline);
	}

	void VulkanRenderer::DestroyGraphicsPipeline(RhiPipelineHandle uPipeline)
	{
		PipelineEntry* pEntry = FindResource(RhiHandleKind::Pipeline, m_Pipelines, uPipeline);
		if (pEntry == nullptr)
		{
			return;
		}

		m_Context.WaitIdle();
		pEntry->Pipeline.Destroy(m_Context);
		pEntry->Release();
	}

	void VulkanRenderer::GetBackbufferExtent(uint32& outWidth, uint32& outHeight) const
	{
		const VkExtent2D extent = m_SwapChain.GetExtent();
		outWidth = extent.width;
		outHeight = extent.height;
	}

	// -------------------------------------------------------------------------
	// FrameResources (command buffers, per-frame uniforms, sync primitives)
	// -------------------------------------------------------------------------

	bool VulkanRenderer::CreateFrameResources()
	{
		
		const VkDevice device = m_Context.GetDevice();

		VkCommandBufferAllocateInfo commandBufferAllocateInfo = {};
		commandBufferAllocateInfo.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO;
		commandBufferAllocateInfo.commandPool = m_Context.GetCommandPool();
		commandBufferAllocateInfo.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
		commandBufferAllocateInfo.commandBufferCount = m_nFramesInFlight;

		VkCommandBuffer commandBuffers[k_nMaxFramesInFlight] = {};
		if (vkAllocateCommandBuffers(device, &commandBufferAllocateInfo, commandBuffers) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkAllocateCommandBuffers failed.");
			return false;
		}

		if (m_SwapChain.GetImageCount() > k_nMaxSwapChainImageCount)
		{
			LOG_ERROR(kLogTag, "The swapchain has {} images, more than the {} the renderer keeps semaphores for.",
				m_SwapChain.GetImageCount(), k_nMaxSwapChainImageCount);
			return false;
		}

		VkSemaphoreCreateInfo semaphoreCreateInfo = {};
		semaphoreCreateInfo.sType = VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO;

		VkFenceCreateInfo fenceCreateInfo = {};
		fenceCreateInfo.sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO;
		fenceCreateInfo.flags = VK_FENCE_CREATE_SIGNALED_BIT;   // First frame passes the wait.

		// The presentation engine may still wait on the semaphore a submit
		// signaled until that image is presented again, so each swapchain image
		// owns its own render-finished semaphore.
		for (uint32 uImageIndex = 0; uImageIndex < k_nMaxSwapChainImageCount; ++uImageIndex)
		{
			if (vkCreateSemaphore(device, &semaphoreCreateInfo, nullptr, &m_RenderFinishedSemaphores[uImageIndex]) != VK_SUCCESS)
			{
				LOG_ERROR(kLogTag, "Failed to create the render-finished semaphores.");
				return false;
			}
		}

		for (uint32 uFrameIndex = 0; uFrameIndex < m_nFramesInFlight; ++uFrameIndex)
		{
			FrameResources& frame = m_Frames[uFrameIndex];
			frame.commandBuffer = commandBuffers[uFrameIndex];

			if (vkCreateSemaphore(device, &semaphoreCreateInfo, nullptr, &frame.imageAvailableSemaphore) != VK_SUCCESS ||
				vkCreateFence(device, &fenceCreateInfo, nullptr, &frame.inFlightFence) != VK_SUCCESS)
			{
				LOG_ERROR(kLogTag, "Failed to create frame sync objects.");
				return false;
			}

			// One uniform buffer per frame so the CPU never races the GPU.
			if (!frame.CameraUniformBuffer.Allocate(
				m_Context,
				sizeof(CameraUniformData),
				VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT,
				VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
			{
				return false;
			}

			// The per-draw blocks of the frame: every draw gets its own slot, so
			// two draws of one frame never share a block.
			if (!frame.DrawConstantBuffer.Allocate(
				m_Context,
				m_nDrawConstantBufferByteSize,
				VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT,
				VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
			{
				return false;
			}

			// The frame's own three blocks in one buffer (globals, lighting,
			// shadow), and the material slot of the frame. Both are sized and
			// aligned exactly like the per-draw blocks, because the engine binds a
			// block with ONE range whatever block it is.
			if (!frame.FrameGlobalsUniformBuffer.Allocate(
				m_Context,
				m_nDrawConstantBufferByteSize * k_nFrameGlobalBlockCount,
				VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT,
				VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
			{
				return false;
			}

			// The material slots of the frame: one per draw, exactly like the
			// per-draw blocks, because a material block is bound through the same
			// dynamic-offset scheme and a draw's material must not be overwritten by
			// the next draw that shares it.
			if (!frame.MaterialUniformBuffer.Allocate(
				m_Context,
				m_nDrawConstantBufferByteSize,
				VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT,
				VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
			{
				return false;
			}

			// The USER BLOCK POOL: one 256-byte slot per binding slot a shader's
			// own constant buffer may take. It is zero-filled by the allocation, so
			// a slot nothing wrote reads zeros rather than the previous frame's
			// bytes.
			if (!frame.UserBlockUniformBuffer.Allocate(
				m_Context,
				k_nUserBlockSlotByteSize * ShaderBindings::k_nMaxUserBlockSlotCount,
				VK_BUFFER_USAGE_UNIFORM_BUFFER_BIT,
				VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT))
			{
				return false;
			}
		}
		return true;
	}

	void VulkanRenderer::DestroyFrameResources()
	{
		if (!m_Context.IsInitialized())
		{
			return;
		}

		const VkDevice device = m_Context.GetDevice();

		for (uint32 uFrameIndex = 0; uFrameIndex < m_nFramesInFlight; ++uFrameIndex)
		{
			FrameResources& frame = m_Frames[uFrameIndex];

			if (frame.inFlightFence != VK_NULL_HANDLE) { vkDestroyFence(device, frame.inFlightFence, nullptr); frame.inFlightFence = VK_NULL_HANDLE; }
			if (frame.imageAvailableSemaphore != VK_NULL_HANDLE) { vkDestroySemaphore(device, frame.imageAvailableSemaphore, nullptr); frame.imageAvailableSemaphore = VK_NULL_HANDLE; }
			frame.CameraUniformBuffer.Destroy(m_Context);
			frame.DrawConstantBuffer.Destroy(m_Context);
			frame.FrameGlobalsUniformBuffer.Destroy(m_Context);
			frame.MaterialUniformBuffer.Destroy(m_Context);
			frame.UserBlockUniformBuffer.Destroy(m_Context);
		}

		for (uint32 uImageIndex = 0; uImageIndex < k_nMaxSwapChainImageCount; ++uImageIndex)
		{
			if (m_RenderFinishedSemaphores[uImageIndex] != VK_NULL_HANDLE)
			{
				vkDestroySemaphore(device, m_RenderFinishedSemaphores[uImageIndex], nullptr);
				m_RenderFinishedSemaphores[uImageIndex] = VK_NULL_HANDLE;
			}
		}

		VkCommandBuffer commandBuffers[k_nMaxFramesInFlight] = {};
		for (uint32 uFrameIndex = 0; uFrameIndex < m_nFramesInFlight; ++uFrameIndex)
		{
			commandBuffers[uFrameIndex] = m_Frames[uFrameIndex].commandBuffer;
		}
		vkFreeCommandBuffers(device, m_Context.GetCommandPool(), m_nFramesInFlight, commandBuffers);
	}

	// -------------------------------------------------------------------------
	// Frame rendering
	// -------------------------------------------------------------------------

	void VulkanRenderer::UpdateCameraUniform(uint32 uFrameIndex)
	{
		const VkExtent2D extent = m_SwapChain.GetExtent();
		if (extent.height == 0)
		{
			return;
		}

		CameraUniformData uniformData = {};

		const RhiFrameCamera& frameCamera = RenderCore::Get().GetFrameCamera();
		if (frameCamera.bIsSet)
		{
			// The camera the render pipeline chose for this frame.
			memcpy(uniformData.m4ViewProjection, frameCamera.m4ViewProjection, sizeof(uniformData.m4ViewProjection));
			memcpy(uniformData.m4View, frameCamera.m4View, sizeof(uniformData.m4View));
			memcpy(uniformData.m4Projection, frameCamera.m4Projection, sizeof(uniformData.m4Projection));
			memcpy(uniformData.m4CameraToWorld, frameCamera.m4CameraToWorld, sizeof(uniformData.m4CameraToWorld));
		}
		else
		{
			// No pipeline handed a camera over: fall back to the projection the
			// engine used before cameras existed - an orthographic box that
			// preserves the window aspect ratio, with world units in [-1, 1] on
			// the shorter axis. Vulkan's viewport transform maps NDC +Y to the
			// BOTTOM of the framebuffer (it uses (y+1)/2, unlike OpenGL), so the
			// ortho's top/bottom are swapped: world +Y ends up at the top.
			const float fAspectRatio = static_cast<float>(extent.width) / static_cast<float>(extent.height);
			const glm::mat4 projectionMatrix = glm::ortho(-fAspectRatio, fAspectRatio, 1.0f, -1.0f, -1.0f, 1.0f);
			memcpy(uniformData.m4ViewProjection, &projectionMatrix[0][0], sizeof(uniformData.m4ViewProjection));
			memcpy(uniformData.m4Projection, &projectionMatrix[0][0], sizeof(uniformData.m4Projection));

			uniformData.m4View[0] = 1.0f;
			uniformData.m4View[5] = 1.0f;
			uniformData.m4View[10] = 1.0f;
			uniformData.m4View[15] = 1.0f;
			uniformData.m4CameraToWorld[0] = 1.0f;
			uniformData.m4CameraToWorld[5] = 1.0f;
			uniformData.m4CameraToWorld[10] = 1.0f;
			uniformData.m4CameraToWorld[15] = 1.0f;
		}

		m_Frames[uFrameIndex].CameraUniformBuffer.WriteData(m_Context, 0, &uniformData, sizeof(CameraUniformData));

		// The frame's OWN blocks. The globals and the lighting are real: a shader
		// reads the frame's index, its clock and its light from the engine instead
		// of being handed them per draw. The shadow block and the material slot are
		// ZERO-FILLED here - the engine binds them so a shader may declare them, and
		// until the engine has shadows and a material to put in them, the honest
		// content is zeros rather than stale bytes from an earlier frame.
		const Time& frameClock = Time::Get();
		FrameGlobalsUniformData frameGlobals;
		frameGlobals.uFrameIndex = static_cast<uint32>(frameClock.GetFrameCount());
		frameGlobals.fElapsedTime = frameClock.GetElapsedTime();
		frameGlobals.fDeltaTime = frameClock.GetDeltaTime();
		frameGlobals.fUnscaledDeltaTime = frameClock.GetUnscaledDeltaTime();

		FrameResources& frame = m_Frames[uFrameIndex];
		if (!frame.FrameGlobalsUniformBuffer.WriteData(m_Context, 0, &frameGlobals, sizeof(frameGlobals)))
		{
			LOG_ERROR(kLogTag, "Failed to write the frame globals block.");
		}

		// The LIGHTING block (slot 1) is real too: the frame's light comes from the
		// frame state (VspRhi_SetFrameLight) and the engine is what puts it in the
		// shader's block - a draw never carries the light itself.
		uint8 sLightingBlock[ShaderBindings::k_nDrawConstantBufferByteSize] = {};
		memcpy(sLightingBlock, RenderCore::Get().GetFrameLightDirection(), sizeof(float) * 4u);

		// The SECOND row is the light's colour: a shader reads the first row as
		// "which way the light travels and how strong it is" and this one as "what
		// colour it is", so the two together are the frame's light.
		memcpy(
			sLightingBlock + (sizeof(float) * 4u),
			RenderCore::Get().GetFrameLightColor(),
			sizeof(float) * 4u);
		frame.FrameGlobalsUniformBuffer.WriteData(
			m_Context,
			ShaderBindings::k_nDrawConstantBufferByteSize,
			sLightingBlock,
			sizeof(sLightingBlock));

		// The SHADOW block (slot 2) holds the light-space matrices of the frame: the
		// engine fits them to the camera the pipeline handed over and the light the
		// frame was given. What it is NOT is a shadow MAP - a depth target rendered
		// from the light and sampled by the draws is a pass of its own and does not
		// exist yet; these are the transforms that pass would use, and filling the
		// block is what lets a shader declare CONSTANT_BUFFER(Shadow) today.
		float shadowMatrixData[32] = {};
		float lightViewMatrix[16] = {};
		float lightViewProjectionMatrix[16] = {};
		float fLightDepthRange = 0.0f;
		if (RenderCore::BuildLightSpaceMatrices(
			RenderCore::Get().GetFrameCamera(),
			RenderCore::Get().GetFrameLightDirection(),
			lightViewMatrix,
			lightViewProjectionMatrix,
			RenderCore::Get().GetFrameShadowDistance(),
			&fLightDepthRange))
		{
			memcpy(shadowMatrixData, lightViewProjectionMatrix, sizeof(lightViewProjectionMatrix));
			memcpy(shadowMatrixData + 16u, lightViewMatrix, sizeof(lightViewMatrix));
		}
		else
		{
			// No camera yet: IDENTITY, so a shader that reads the block reads a
			// transform that changes nothing rather than a zero matrix that would
			// collapse every position onto the origin.
			for (uint32 uDiagonal = 0u; uDiagonal < 4u; ++uDiagonal)
			{
				shadowMatrixData[(uDiagonal * 4u) + uDiagonal] = 1.0f;
				shadowMatrixData[16u + (uDiagonal * 4u) + uDiagonal] = 1.0f;
			}
		}

		uint8 sShadowBlock[ShaderBindings::k_nDrawConstantBufferByteSize] = {};
		memcpy(sShadowBlock, shadowMatrixData, sizeof(shadowMatrixData));

		// THE SHADOW MAP the frame's receiving draws read. The map is a RENDER
		// TARGET the pipeline rendered the casters' depth into; what a shader
		// needs to read it is its BINDLESS SLOT, so that is what goes into the
		// block - at offset 128, the first uint of ShadowParameters, which is the
		// layout Engine/Shaders/Builtin/Vsp/Shadow.hlsl declares and the contract
		// between the engine and a shader (see Engine/Shaders/Runtime/SHADOW_LAYOUT.md).
		//
		// k_nNoShadowMapSlot is what a frame with no map says: ZERO would name the
		// first texture of the bindless array, so "there is no shadow map" has to
		// be a slot that cannot exist.
		uint32 uShadowParameters[4] = { k_nNoShadowMapSlot, 0u, 0u, 0u };
		const RhiRenderTargetHandle uShadowMap = RenderCore::Get().GetFrameShadowMap();
		if (uShadowMap != k_nInvalidRhiHandle)
		{
			// ONE resolve, not "is it live?" plus a raw index: the handle carries
			// its slot, generation and kind, and a stale map handle is rejected by
			// FindResource (with its one validation log) instead of addressing a
			// target that took the slot over.
			const RenderTargetEntry* pShadowEntry =
				FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uShadowMap);
			if (pShadowEntry != nullptr)
			{
				if (pShadowEntry->nDepthBindlessSlot >= 0)
				{
					uShadowParameters[0] = static_cast<uint32>(pShadowEntry->nDepthBindlessSlot);

					// THE MAP'S SIZE TRAVELS WITH ITS SLOT. A shader could ask the
					// texture, but the map is a DEPTH image reached through the same
					// bindless array the colour textures use, and a dimension query on
					// a depth view is not reliably answered (measured: it came back 0,
					// which made every comparison bail out as "lit"). The frame already
					// knows the size it rendered the map at, so it says so.
					uShadowParameters[1] = pShadowEntry->Target.GetWidth();
					uShadowParameters[2] = pShadowEntry->Target.GetHeight();
				}
				else
				{
					// A map the pipeline handed over but whose depth is not published
					// cannot be sampled: the frame is lit rather than shadowed by a
					// map that is not there, and the reason is in the log.
					LOG_WARNING(kLogTag, "The frame's shadow map has no depth texture; the frame is unshadowed.");
				}
			}
			else
			{
				LOG_WARNING(kLogTag, "The frame's shadow map is not live; the frame is unshadowed.");
			}
		}
		memcpy(sShadowBlock + 128, uShadowParameters, sizeof(uShadowParameters));

		// THE BIAS IS A DISTANCE, so it is written in the units the comparison uses
		// (light-space [0, 1] depth) after being expressed in the units a human
		// reasons about (world units). The depth a map stores is a world distance
		// divided by the light's box depth, so a bias that is fixed in NORMALIZED
		// units is a DIFFERENT world distance for every shadow distance: 0.0025 is
		// 12 cm in a 48-unit box and 12.5 cm in a 400-unit one - but the shadow a
		// 1-unit-tall caster throws is only ~2.4% deep in the tight box and ~0.3% in
		// the wide one, so the same constant swallowed the wide case completely.
		//
		// Divided by the range, one number serves every shadow distance.
		const float fNormalBiasWorld = 0.05f;
		const float fDepthBiasWorld = 0.05f;
		const float fDepthBiasNormalized = (fLightDepthRange > 1.0f)
			? (fDepthBiasWorld / fLightDepthRange)
			: 0.0f;
		const float fShadowBias[4] = { fDepthBiasNormalized, fNormalBiasWorld, fLightDepthRange, 0.0f };
		memcpy(sShadowBlock + 144, fShadowBias, sizeof(fShadowBias));

		if (!m_bHasLoggedShadowSetup)
		{
			m_bHasLoggedShadowSetup = true;
			LOG_INFO(kLogTag,
				"Shadow: the light's box is {} world unit(s) deep over {} unit(s) across, bias {:.6f} ({} world unit(s)).",
				fLightDepthRange, fLightDepthRange * 0.5f, fDepthBiasNormalized, fDepthBiasWorld);
		}

		frame.FrameGlobalsUniformBuffer.WriteData(
			m_Context,
			static_cast<VkDeviceSize>(2u) * ShaderBindings::k_nDrawConstantBufferByteSize,
			sShadowBlock,
			sizeof(sShadowBlock));
		// The material buffer is NOT written here: UploadDrawConstants owns it, and
		// it writes one slot per SetMaterialConstants command - the frame's material
		// data comes from the draws, not from the frame's own blocks.
	}

	void VulkanRenderer::RecordFullExtentViewportAndScissor(VkCommandBuffer commandBuffer)
	{
		const VkExtent2D extent = m_SwapChain.GetExtent();
		RecordFullExtentViewportAndScissor(commandBuffer, extent.width, extent.height);
	}

	void VulkanRenderer::RecordFullExtentViewportAndScissor(
		VkCommandBuffer commandBuffer,
		uint32 uWidth,
		uint32 uHeight)
	{
		VkViewport viewport = {};
		viewport.x = 0.0f;
		viewport.y = 0.0f;
		viewport.width = static_cast<float>(uWidth);
		viewport.height = static_cast<float>(uHeight);
		viewport.minDepth = 0.0f;
		viewport.maxDepth = 1.0f;
		vkCmdSetViewport(commandBuffer, 0, 1, &viewport);

		VkRect2D scissor = {};
		scissor.offset = { 0, 0 };
		scissor.extent = { uWidth, uHeight };
		vkCmdSetScissor(commandBuffer, 0, 1, &scissor);
	}

	void VulkanRenderer::RecordRenderPassBegin(VkCommandBuffer commandBuffer, const RenderPassTarget& target)
	{
		VkRenderPassBeginInfo renderPassBeginInfo = {};
		renderPassBeginInfo.sType = VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO;
		renderPassBeginInfo.renderPass = target.vkRenderPass;
		renderPassBeginInfo.framebuffer = target.vkFramebuffer;
		renderPassBeginInfo.renderArea.offset = { 0, 0 };
		renderPassBeginInfo.renderArea.extent = { target.uWidth, target.uHeight };

		// One clear value per attachment: the color target and the depth buffer
		// (cleared to the far plane, which is 1 in Vulkan's depth convention).
		// The color is the TARGET's, which is the frame's for the back buffer and
		// the pass's own for a render target - two passes of one frame clear to
		// different colors and each says which.
		VkClearValue clearValues[2] = {};
		clearValues[0].color = { { target.fClearColor[0], target.fClearColor[1], target.fClearColor[2], target.fClearColor[3] } };
		clearValues[1].depthStencil = { 1.0f, 0 };
		renderPassBeginInfo.clearValueCount = 2;
		renderPassBeginInfo.pClearValues = clearValues;

		vkCmdBeginRenderPass(commandBuffer, &renderPassBeginInfo, VK_SUBPASS_CONTENTS_INLINE);

		// A render pass starts with the viewport and scissor covering the whole
		// attachment; the pipeline may override them per frame.
		RecordFullExtentViewportAndScissor(commandBuffer, target.uWidth, target.uHeight);
	}

	void VulkanRenderer::RecordDefaultRenderPass(VkCommandBuffer commandBuffer, uint32 uImageIndex)
	{
		// Used when the managed render pipeline submitted no usable frame (or
		// a frame without a render pass): the window still clears to the
		// frame's clear color instead of showing stale pixels.
		const RenderCore::FrameClearColor& clearColor = RenderCore::Get().GetClearColor();
		const float fClearColor[4] =
		{
			clearColor.fColorR,
			clearColor.fColorG,
			clearColor.fColorB,
			clearColor.fColorA,
		};

		RenderPassTarget defaultTarget;
		ResolveRenderPassTarget(k_nInvalidRhiHandle, uImageIndex, fClearColor, defaultTarget);
		RecordRenderPassBegin(commandBuffer, defaultTarget);
		vkCmdEndRenderPass(commandBuffer);
	}

	bool VulkanRenderer::PlaybackCommands(VkCommandBuffer commandBuffer, uint32 uImageIndex)
	{
		const ArrayList<RhiCommand>& commands = RenderCore::Get().GetCommands();

		VkPipelineLayout boundPipelineLayout = VK_NULL_HANDLE;
		bool bRenderPassActive = false;

		// Which per-draw block the bound descriptor set currently addresses, and
		// whether one was bound at all. The set is re-bound only when the offset
		// changes, so a run of draws sharing a block binds once.
		bool bHasBoundDrawConstants = false;

		// WHERE the next render pass draws and what it clears to. The back buffer
		// until a SetRenderTarget says otherwise, so a frame that records none
		// behaves exactly as it always did.
		RhiRenderTargetHandle uCurrentRenderTarget = k_nInvalidRhiHandle;
		const RenderCore::FrameClearColor& frameClearColor = RenderCore::Get().GetClearColor();
		float fCurrentClearColor[4] =
		{
			frameClearColor.fColorR,
			frameClearColor.fColorG,
			frameClearColor.fColorB,
			frameClearColor.fColorA,
		};

		// Whether the command list opened a render pass at all: when it did,
		// the caller must not add its fallback clear pass on top of it.
		bool bRenderPassSeen = false;

		// Every command that SET constants owns the slot of its own index, which
		// is what UploadDrawConstants filled; the cursor is the slot of the most
		// recent one.
		uint32 uDrawConstantCursor = 0;

		// The slot of the most recent SetMaterialConstants command, which is what
		// the material binding (binding 4) is offset by - the same scheme as the
		// per-draw block, on its own binding.
		uint32 uMaterialConstantCursor = 0;

		for (size_t nCommandIndex = 0; nCommandIndex < commands.GetSize(); ++nCommandIndex)
		{
			const RhiCommand& command = commands[nCommandIndex];
			switch (command.eType)
			{
			case RhiCommandType::BeginRenderPass:
				if (!bRenderPassActive)
				{
					// The pass records into whatever SetRenderTarget last named:
					// the back buffer, or a target the pipeline created.
					RenderPassTarget passTarget;
					ResolveRenderPassTarget(uCurrentRenderTarget, uImageIndex, fCurrentClearColor, passTarget);
					RecordRenderPassBegin(commandBuffer, passTarget);
					bRenderPassActive = true;
					bRenderPassSeen = true;

					// The target this pass draws into has really been drawn into
					// now, which is what makes a pixel of it readable back: the
					// pass's finalLayout is the layout that copy needs, and no
					// pass means no layout (see ReadRenderTargetViewPixel). Only an
					// OFFSCREEN target is marked; the back buffer has no entry.
					if (passTarget.bIsOffscreen)
					{
						RenderTargetEntry* pPassTarget =
							FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uCurrentRenderTarget);
						if (pPassTarget != nullptr)
						{
							pPassTarget->bWasRenderedInto = true;
						}
					}
				}
				break;

			case RhiCommandType::SetRenderTarget:
				// WHERE the next pass draws, and what it clears to. It is
				// remembered rather than acted on: a render pass may only be
				// begun inside a frame, and this command is what a pipeline
				// records BEFORE it opens one.
				uCurrentRenderTarget = command.uResourceHandle;
				fCurrentClearColor[0] = command.fValue[0];
				fCurrentClearColor[1] = command.fValue[1];
				fCurrentClearColor[2] = command.fValue[2];
				fCurrentClearColor[3] = command.fValue[3];
				break;

			case RhiCommandType::EndRenderPass:
				if (bRenderPassActive)
				{
					vkCmdEndRenderPass(commandBuffer);
					bRenderPassActive = false;
					boundPipelineLayout = VK_NULL_HANDLE;
					bHasBoundDrawConstants = false;
				}
				break;

			case RhiCommandType::SetViewport:
			{
				VkViewport viewport = {};
				viewport.x = command.fValue[0];
				viewport.y = command.fValue[1];
				viewport.width = command.fValue[2];
				viewport.height = command.fValue[3];
				viewport.minDepth = 0.0f;
				viewport.maxDepth = 1.0f;
				vkCmdSetViewport(commandBuffer, 0, 1, &viewport);
				break;
			}

			case RhiCommandType::SetScissor:
			{
				VkRect2D scissor = {};
				scissor.offset = { static_cast<int32>(command.uValueA), static_cast<int32>(command.uValueB) };
				scissor.extent = { command.uValueC, command.uValueD };
				vkCmdSetScissor(commandBuffer, 0, 1, &scissor);
				break;
			}

			case RhiCommandType::BindPipeline:
			{
				const PipelineEntry* pEntry = FindResource(RhiHandleKind::Pipeline, m_Pipelines, command.uResourceHandle);
				if (pEntry == nullptr || !pEntry->Pipeline.IsValid())
				{
					LOG_WARNING(kLogTag, "Frame playback: pipeline handle {} is not live; the command is skipped.",
						command.uResourceHandle);
					break;
				}

				boundPipelineLayout = pEntry->Pipeline.GetLayout();
				vkCmdBindPipeline(commandBuffer, VK_PIPELINE_BIND_POINT_GRAPHICS, pEntry->Pipeline.GetPipeline());

				// The pipeline layout always carries the engine's set at index 0,
				// so binding it with the pipeline keeps the two in sync. The set
				// is bound with the block offset of the most recent SetDrawConstants
				// - a pipeline bound before any block simply starts at slot 0 and is
				// re-bound by the next SetDrawConstants.
				bHasBoundDrawConstants = false;
				break;
			}

			case RhiCommandType::BindVertexBuffer:
			{
				const BufferEntry* pEntry = FindResource(RhiHandleKind::Buffer, m_Buffers, command.uResourceHandle);
				if (pEntry == nullptr)
				{
					LOG_WARNING(kLogTag, "Frame playback: vertex buffer handle {} is not live; the command is skipped.",
						command.uResourceHandle);
					break;
				}

				const VkDeviceSize k_nVertexBufferOffset = 0;
				const VkBuffer vertexBuffer = pEntry->Buffer.GetBuffer();
				vkCmdBindVertexBuffers(commandBuffer, 0, 1, &vertexBuffer, &k_nVertexBufferOffset);
				break;
			}

			case RhiCommandType::BindIndexBuffer:
			{
				const BufferEntry* pEntry = FindResource(RhiHandleKind::Buffer, m_Buffers, command.uResourceHandle);
				if (pEntry == nullptr)
				{
					LOG_WARNING(kLogTag, "Frame playback: index buffer handle {} is not live; the command is skipped.",
						command.uResourceHandle);
					break;
				}

				vkCmdBindIndexBuffer(commandBuffer, pEntry->Buffer.GetBuffer(), 0, VK_INDEX_TYPE_UINT32);
				break;
			}

			case RhiCommandType::SetDrawConstants:
			{
				// The block itself was copied into the frame's buffer by
				// UploadDrawConstants; this command only remembers WHICH slot the
				// draws that follow read. The dynamic offsets are the camera block
				// (always slot 0), this block and the material block.
				uDrawConstantCursor = static_cast<uint32>(nCommandIndex);
				bHasBoundDrawConstants = false;
				break;
			}

			case RhiCommandType::SetMaterialConstants:
			{
				// The block was copied into the frame's material buffer by
				// UploadDrawConstants; this command only remembers which slot the
				// draws that follow read their material from.
				uMaterialConstantCursor = static_cast<uint32>(nCommandIndex);
				bHasBoundDrawConstants = false;
				break;
			}

			case RhiCommandType::Draw:
				if (bRenderPassActive && command.uValueA > 0)
				{
					if (!bHasBoundDrawConstants && boundPipelineLayout != VK_NULL_HANDLE)
					{
						BindEngineDescriptorSet(
							commandBuffer,
							boundPipelineLayout,
							uDrawConstantCursor * ShaderBindings::k_nDrawConstantBufferByteSize,
							uMaterialConstantCursor * ShaderBindings::k_nDrawConstantBufferByteSize);
						bHasBoundDrawConstants = true;
					}
					vkCmdDraw(commandBuffer, command.uValueA, 1, command.uValueB, 0);
				}
				break;

			case RhiCommandType::DrawIndexed:
				if (bRenderPassActive && command.uValueA > 0)
				{
					if (!bHasBoundDrawConstants && boundPipelineLayout != VK_NULL_HANDLE)
					{
						BindEngineDescriptorSet(
							commandBuffer,
							boundPipelineLayout,
							uDrawConstantCursor * ShaderBindings::k_nDrawConstantBufferByteSize,
							uMaterialConstantCursor * ShaderBindings::k_nDrawConstantBufferByteSize);
						bHasBoundDrawConstants = true;
					}
					vkCmdDrawIndexed(commandBuffer, command.uValueA, 1, command.uValueB, 0, command.uValueC);
				}
				break;

			default:
				break;
			}
		}

		if (bRenderPassActive)
		{
			vkCmdEndRenderPass(commandBuffer);
		}
		return bRenderPassSeen;
	}

	void VulkanRenderer::BindEngineDescriptorSet(
		VkCommandBuffer commandBuffer,
		VkPipelineLayout pipelineLayout,
		uint32 uDrawConstantByteOffset,
		uint32 uMaterialConstantByteOffset)
	{
		// One offset per DYNAMIC binding of SET 0, in BINDING order: the camera
		// block (binding 0) is the first slot of its own buffer, the per-draw block
		// (binding 1) is the slot the draw set, and the material block (binding 4)
		// is the slot the draw's material was written to. The user block pool's
		// slots are STATIC descriptors - each names its own fixed offset into the
		// frame's user block buffer - so they add no offset here.
		//
		// SET 1 - the bindless texture array - is bound with them and has no
		// dynamic offset at all: the whole array is one descriptor.
		const uint32 uDynamicOffsets[3] = { 0u, uDrawConstantByteOffset, uMaterialConstantByteOffset };

		const VkDescriptorSet descriptorSets[2] =
		{
			m_BindlessDescriptors.GetSet(m_nCurrentFrameIndex),
			m_BindlessDescriptors.GetBindlessSet(m_nCurrentFrameIndex),
		};

		vkCmdBindDescriptorSets(
			commandBuffer, VK_PIPELINE_BIND_POINT_GRAPHICS, pipelineLayout,
			0, 2, descriptorSets, 3, uDynamicOffsets);
	}

	bool VulkanRenderer::UploadDrawConstants(uint32 uFrameIndex)
	{
		const ArrayList<RhiCommand>& commands = RenderCore::Get().GetCommands();

		FrameResources& frame = m_Frames[uFrameIndex];

		// One slot per command index: playback addresses a block by the index of
		// the command that set it, so this is the offset it computes.
		uint8 sBlockBytes[ShaderBindings::k_nDrawConstantBufferByteSize] = {};

		for (size_t nCommandIndex = 0; nCommandIndex < commands.GetSize(); ++nCommandIndex)
		{
			const RhiCommand& command = commands[nCommandIndex];

			// Both per-draw block kinds are uploaded by the same rule: the command's
			// own index is its slot, and the buffer the slot lives in is the one its
			// binding reads - the per-draw block or the material block.
			const bool bIsDrawBlock = command.eType == RhiCommandType::SetDrawConstants;
			const bool bIsMaterialBlock = command.eType == RhiCommandType::SetMaterialConstants;
			if (!bIsDrawBlock && !bIsMaterialBlock)
			{
				continue;
			}

			if (nCommandIndex >= m_uMaxDrawConstantBufferCount)
			{
				LOG_ERROR(kLogTag, "The frame sets more than {} constant block(s); the rest is not uploaded.",
					m_uMaxDrawConstantBufferCount);
				return false;
			}

			const uint32 uByteCount = command.uValueA;
			if (uByteCount == 0 || uByteCount > ShaderBindings::k_nDrawConstantBufferByteSize)
			{
				LOG_ERROR(kLogTag, "A recorded constant block of {} byte(s) does not fit the {} byte slot.",
					uByteCount, ShaderBindings::k_nDrawConstantBufferByteSize);
				return false;
			}

			// A whole slot is written (zeroes behind the block), so a shader that
			// declares fewer members than the previous draw cannot read stale data.
			memset(sBlockBytes, 0, sizeof(sBlockBytes));
			memcpy(sBlockBytes, command.DrawConstantBytes, uByteCount);

			const uint32 uByteOffset =
				static_cast<uint32>(nCommandIndex) * ShaderBindings::k_nDrawConstantBufferByteSize;

			VulkanBuffer& destinationBuffer =
				bIsMaterialBlock ? frame.MaterialUniformBuffer : frame.DrawConstantBuffer;
			if (!destinationBuffer.WriteData(
				m_Context, uByteOffset, sBlockBytes, ShaderBindings::k_nDrawConstantBufferByteSize))
			{
				// The two kinds share this upload; the message says which one failed
				// rather than making the reader guess.
				if (bIsMaterialBlock)
				{
					LOG_ERROR(kLogTag, "The material block of command {} could not be uploaded.", nCommandIndex);
				}
				else
				{
					LOG_ERROR(kLogTag, "The constant block of command {} could not be uploaded.", nCommandIndex);
				}
				return false;
			}
		}
		return true;
	}

	void VulkanRenderer::RecordCommandBuffer(VkCommandBuffer commandBuffer, uint32 uImageIndex)
	{
		VkCommandBufferBeginInfo beginInfo = {};
		beginInfo.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO;
		vkBeginCommandBuffer(commandBuffer, &beginInfo);

		const RenderCore& renderCore = RenderCore::Get();
		bool bRenderPassRecorded = false;

		if (renderCore.IsFrameValid())
		{
			bRenderPassRecorded = PlaybackCommands(commandBuffer, uImageIndex);
		}

		if (!bRenderPassRecorded)
		{
			// No usable frame (or one without a render pass): fall back to a
			// plain clear so the window always shows the frame's background.
			RecordDefaultRenderPass(commandBuffer, uImageIndex);
		}

		vkEndCommandBuffer(commandBuffer);
	}

	// Rebuilds the swapchain for the size the window last reported. Called at the
	// TOP of a frame, so the frame that follows a resize draws into the new
	// swapchain instead of into the one the window already outgrew - which is
	// what a resize has to do before it does anything else, and why the size is
	// remembered rather than acted on where the message arrives.
	bool VulkanRenderer::ApplyPendingWindowSize()
	{
		if (!m_bHasPendingWindowSize)
		{
			return true;
		}

		m_bHasPendingWindowSize = false;

		if (m_bIsMinimized)
		{
			// A window with no client area has no swapchain to build: the frame
			// loop keeps turning and reports nothing to draw until the window has
			// a size again.
			return true;
		}

		// The formats the offscreen pass was built with, so a swapchain that
		// came back with DIFFERENT ones can be noticed: the offscreen pass has to
		// be rebuilt then, and every render target with it, or a pipeline would
		// name a pass that is no longer compatible with the window's.
		const VkFormat eColorFormatBefore = m_SwapChain.GetImageFormat();
		const VkFormat eDepthFormatBefore = m_SwapChain.GetDepthFormat();

		if (!m_SwapChain.Recreate(m_nPendingWindowWidth, m_nPendingWindowHeight))
		{
			return false;
		}

		// The rebuild threw every image away: nothing this swapchain owns has been
		// presented, so a capture right after a resize knows its image is in the
		// UNDEFINED layout rather than in PRESENT_SRC_KHR.
		ClearPresentedSwapChainImages();

		if ((m_VkOffscreenRenderPasses[1] != VK_NULL_HANDLE) &&
			(m_SwapChain.GetImageFormat() != eColorFormatBefore ||
				m_SwapChain.GetDepthFormat() != eDepthFormatBefore))
		{
			m_Context.WaitIdle();
			DestroyOffscreenRenderPasses();

			LOG_WARNING(kLogTag,
				"The swapchain's attachment formats changed; the offscreen render passes and every render "
				"target are rebuilt around the new ones.");
		}

		// A render target is a view of the frame, so it follows the frame's size.
		RebuildRenderTargets();
		return true;
	}

	bool VulkanRenderer::RenderFrame()
	{
		if (!m_bIsInitialized)
		{
			return true;
		}

		// A frame that REBUILDS the swapchain does not also draw: the rebuild is
		// what the resize costs, the new images have never been presented, and the
		// very next frame picks one of them up and renders into it. Saying so here
		// is also what stops the frame from acquiring an image the presentation
		// engine has not caught up with yet - which is what used to make it rebuild
		// the swapchain a SECOND time in the same frame.
		const bool bIsApplyingWindowSize = m_bHasPendingWindowSize && !m_bIsMinimized;

		if (!ApplyPendingWindowSize())
		{
			return false;   // The failure was already logged inside the swapchain.
		}

		if (bIsApplyingWindowSize)
		{
			return true;
		}

		if (m_bIsMinimized)
		{
			return true;   // Nothing to do while minimized.
		}

		const VkExtent2D frameExtent = m_SwapChain.GetExtent();
		if (frameExtent.width == 0 || frameExtent.height == 0)
		{
			return true;   // Surface not ready (e.g. window still initializing).
		}

		FrameResources& frame = m_Frames[m_nCurrentFrameIndex];

		// The frame's fence is waited on - and NOT reset - before the image is
		// acquired. The reset happens below, immediately before the submit that
		// signals it again, because a frame that acquires no image and submits
		// nothing must LEAVE ITS FENCE SIGNALED: resetting here and returning on
		// an out-of-date swapchain would leave the next frame waiting forever on
		// a fence nothing will ever signal - which is exactly what froze the
		// engine when the window was resized.
		vkWaitForFences(m_Context.GetDevice(), 1, &frame.inFlightFence, VK_TRUE, UINT64_MAX);

		const SwapChainAcquireResult eAcquireResult =
			m_SwapChain.AcquireNextImage(frame.imageAvailableSemaphore);
		if (eAcquireResult == SwapChainAcquireResult::Failed)
		{
			return false;   // The acquire failure was already logged inside the swapchain.
		}
		if (eAcquireResult == SwapChainAcquireResult::OutOfDate)
		{
			// The swapchain no longer matches the window: rebuild it for the size
			// the window reported (or the extent it has, when the resize came
			// from the surface rather than from the window) and retry next frame.
			// Nothing was submitted, so the fence stays signaled and the next
			// frame's wait passes.
			const VkExtent2D extent = m_SwapChain.GetExtent();
			const uint32 uWidth = m_bHasPendingWindowSize ? m_nPendingWindowWidth : extent.width;
			const uint32 uHeight = m_bHasPendingWindowSize ? m_nPendingWindowHeight : extent.height;
			m_bHasPendingWindowSize = false;

			if (uWidth == 0 || uHeight == 0)
			{
				m_bIsMinimized = true;
				return true;
			}
			if (!m_SwapChain.Recreate(uWidth, uHeight))
			{
				return false;
			}
			ClearPresentedSwapChainImages();
			RebuildRenderTargets();
			return true;
		}

		UpdateCameraUniform(m_nCurrentFrameIndex);

		// Every per-draw constant block of the frame goes into the frame's own
		// buffer BEFORE playback, so the offset a command binds is the block that
		// command set. The buffer is rewritten every frame, ahead of the submit.
		if (!UploadDrawConstants(m_nCurrentFrameIndex))
		{
			return false;
		}

		const uint32 uImageIndex = m_SwapChain.GetCurrentImageIndex();
		vkResetCommandBuffer(frame.commandBuffer, 0);
		RecordCommandBuffer(frame.commandBuffer, uImageIndex);

		// THE FENCE IS RESET HERE, and only here: the frame has an image and is
		// about to be submitted, which is the one thing that signals the fence
		// again. Resetting it any earlier would leave a frame that acquires no
		// image (an out-of-date swapchain) with a fence nothing ever signals, and
		// the next frame would wait on it forever - the freeze a window resize
		// used to cause.
		vkResetFences(m_Context.GetDevice(), 1, &frame.inFlightFence);

		bool bIsOutOfDate = false;
		if (!m_SwapChain.SubmitAndPresent(
			frame.commandBuffer,
			frame.imageAvailableSemaphore,
			m_RenderFinishedSemaphores[uImageIndex],
			frame.inFlightFence,
			bIsOutOfDate))
		{
			return false;
		}

		if (bIsOutOfDate)
		{
			// The submit already signaled the frame's fence, so the rebuild is
			// safe here and the frame is still a completed frame.
			const VkExtent2D extent = m_SwapChain.GetExtent();
			const uint32 uWidth = m_bHasPendingWindowSize ? m_nPendingWindowWidth : extent.width;
			const uint32 uHeight = m_bHasPendingWindowSize ? m_nPendingWindowHeight : extent.height;
			m_bHasPendingWindowSize = false;
			m_SwapChain.Recreate(uWidth, uHeight);
			ClearPresentedSwapChainImages();
			RebuildRenderTargets();
		}
		else
		{
			// The frame was presented on the swapchain the renderer is STILL using,
			// so THAT image is now in the layout a later acquire finds it in. The
			// other images of the swapchain are untouched, which is exactly why the
			// record is kept per image rather than per swapchain.
			m_bSwapChainImagePresented[uImageIndex] = true;
		}

		m_nCurrentFrameIndex = (m_nCurrentFrameIndex + 1) % m_nFramesInFlight;
		return true;
	}

	// -------------------------------------------------------------------------
	// Offscreen render targets
	// -------------------------------------------------------------------------
	// A render target is what makes a frame's pixels exist somewhere other than
	// the window: a post-processing pass samples the colour a scene pass wrote, a
	// shadow-receiving shader samples the depth a shadow pass wrote, and a depth
	// texture is read from the same place.
	//
	// The engine owns ONE offscreen render pass. Its attachment FORMATS and its
	// subpass attachment indices are the swapchain's, which is what makes it
	// COMPATIBLE with the pipelines the managed side already created for the
	// window: compatibility is about formats, sample counts and attachment
	// references, never about layouts, so a pipeline built for the back buffer
	// renders into a target with no second pipeline. What differs is where the
	// attachments END - in the layout a shader reads them in - so a target is
	// sampled after the pass that wrote it with no explicit transition.
	// -------------------------------------------------------------------------

	VkRenderPass VulkanRenderer::EnsureOffscreenRenderPass(uint32 uViewCount)
	{
		if (uViewCount == 0u || uViewCount > k_nMaxMultiviewViewCount)
		{
			LOG_ERROR(kLogTag, "An offscreen render pass has 1 to {} view(s); {} was asked for.",
				k_nMaxMultiviewViewCount, uViewCount);
			return VK_NULL_HANDLE;
		}
		if (!m_Context.GetDeviceProperties().bSupportsMultiview && uViewCount > 1u)
		{
			LOG_ERROR(kLogTag,
				"Device '{}' does not offer multiview, so a {}-view render pass cannot be created.",
				m_Context.GetDeviceProperties().sDeviceName, uViewCount);
			return VK_NULL_HANDLE;
		}
		if (uViewCount > m_Context.GetDeviceProperties().uMaxMultiviewViewCount)
		{
			LOG_ERROR(kLogTag, "Device '{}' addresses at most {} view(s) per pass; {} was asked for.",
				m_Context.GetDeviceProperties().sDeviceName,
				m_Context.GetDeviceProperties().uMaxMultiviewViewCount, uViewCount);
			return VK_NULL_HANDLE;
		}

		if (m_VkOffscreenRenderPasses[uViewCount] != VK_NULL_HANDLE)
		{
			return m_VkOffscreenRenderPasses[uViewCount];
		}

		VkAttachmentDescription colorAttachment = {};
		colorAttachment.format = m_SwapChain.GetImageFormat();
		colorAttachment.samples = VK_SAMPLE_COUNT_1_BIT;
		colorAttachment.loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR;
		colorAttachment.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
		colorAttachment.stencilLoadOp = VK_ATTACHMENT_LOAD_OP_DONT_CARE;
		colorAttachment.stencilStoreOp = VK_ATTACHMENT_STORE_OP_DONT_CARE;
		colorAttachment.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;
		// A target exists to be READ, so its colour ends where a shader samples it.
		colorAttachment.finalLayout = VulkanRenderTarget::GetColorSampledLayout();

		VkAttachmentDescription depthAttachment = {};
		depthAttachment.format = m_SwapChain.GetDepthFormat();
		depthAttachment.samples = VK_SAMPLE_COUNT_1_BIT;
		depthAttachment.loadOp = VK_ATTACHMENT_LOAD_OP_CLEAR;
		depthAttachment.storeOp = VK_ATTACHMENT_STORE_OP_STORE;
		depthAttachment.stencilLoadOp = VK_ATTACHMENT_LOAD_OP_DONT_CARE;
		depthAttachment.stencilStoreOp = VK_ATTACHMENT_STORE_OP_DONT_CARE;
		depthAttachment.initialLayout = VK_IMAGE_LAYOUT_UNDEFINED;
		// The depth is what a shadow map and a depth texture ARE, so it is stored
		// and ends in the read-only depth layout a fetch reads it from.
		depthAttachment.finalLayout = VulkanRenderTarget::GetDepthSampledLayout();

		VkAttachmentReference colorAttachmentReference = {};
		colorAttachmentReference.attachment = 0;
		colorAttachmentReference.layout = VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL;

		VkAttachmentReference depthAttachmentReference = {};
		depthAttachmentReference.attachment = 1;
		depthAttachmentReference.layout = VK_IMAGE_LAYOUT_DEPTH_STENCIL_ATTACHMENT_OPTIMAL;

		VkSubpassDescription subpass = {};
		subpass.pipelineBindPoint = VK_PIPELINE_BIND_POINT_GRAPHICS;
		subpass.colorAttachmentCount = 1;
		subpass.pColorAttachments = &colorAttachmentReference;
		subpass.pDepthStencilAttachment = &depthAttachmentReference;

		// THE SUBPASS DEPENDENCIES ARE PART OF RENDER PASS COMPATIBILITY: this pass
		// must declare the SAME two, field for field, as the swapchain's
		// (VulkanSwapChain::CreateRenderPass) or a pipeline built for the window
		// cannot be bound here - the validation layer reports that at DRAW time as
		// "dependencyCount is incompatible", not when either pass is created.
		//
		// The first makes the pass wait for the reads that came before it, the second
		// makes the reads that follow it wait for its writes: together they are what
		// makes a render TARGET readable by the next pass. If you change one pass's
		// dependencies, change the other's the same way.
		VkSubpassDependency dependencies[2] = {};
		dependencies[0].srcSubpass = VK_SUBPASS_EXTERNAL;
		dependencies[0].dstSubpass = 0;
		dependencies[0].srcStageMask =
			VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT | VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT |
			VK_PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT;
		dependencies[0].srcAccessMask = VK_ACCESS_SHADER_READ_BIT;
		dependencies[0].dstStageMask =
			VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT | VK_PIPELINE_STAGE_EARLY_FRAGMENT_TESTS_BIT;
		dependencies[0].dstAccessMask =
			VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT | VK_ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT;

		dependencies[1].srcSubpass = 0;
		dependencies[1].dstSubpass = VK_SUBPASS_EXTERNAL;
		dependencies[1].srcStageMask =
			VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT | VK_PIPELINE_STAGE_LATE_FRAGMENT_TESTS_BIT;
		dependencies[1].srcAccessMask =
			VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT | VK_ACCESS_DEPTH_STENCIL_ATTACHMENT_WRITE_BIT;
		dependencies[1].dstStageMask = VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT;
		dependencies[1].dstAccessMask = VK_ACCESS_SHADER_READ_BIT;

		const VkAttachmentDescription attachments[] = { colorAttachment, depthAttachment };

		// MULTIVIEW: the view MASK is what makes one subpass write several layers
		// of the same attachment. View count 1 declares no multiview at all - the
		// mask is 0 and the pass is the single-view pass every offscreen target
		// shares with the window.
		//
		// The mask is part of render pass COMPATIBILITY, so a pass of n views is a
		// pass of its own: a pipeline built for the window's single-view pass may
		// only be bound in a single-view pass, and a pipeline built for the
		// n-view pass only in a pass whose masks are the same. That is why the
		// renderer keeps ONE PASS PER VIEW COUNT rather than one pass with a
		// variable mask.
		uint32 uViewMask = 0u;
		const uint32 uViewCountForPass = uViewCount;
		VkRenderPassMultiviewCreateInfo multiviewCreateInfo = {};
		multiviewCreateInfo.sType = VK_STRUCTURE_TYPE_RENDER_PASS_MULTIVIEW_CREATE_INFO;
		if (uViewCount > 1u)
		{
			uViewMask = (uViewCountForPass >= 32u)
				? 0xFFFFFFFFu
				: ((1u << uViewCountForPass) - 1u);
			multiviewCreateInfo.subpassCount = 1;
			multiviewCreateInfo.pViewMasks = &uViewMask;
		}

		VkRenderPassCreateInfo renderPassCreateInfo = {};
		renderPassCreateInfo.sType = VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO;
		renderPassCreateInfo.pNext = (uViewCount > 1u) ? &multiviewCreateInfo : nullptr;
		renderPassCreateInfo.attachmentCount = 2;
		renderPassCreateInfo.pAttachments = attachments;
		renderPassCreateInfo.subpassCount = 1;
		renderPassCreateInfo.pSubpasses = &subpass;
		renderPassCreateInfo.dependencyCount = 2;
		renderPassCreateInfo.pDependencies = dependencies;

		const VkResult eResult = vkCreateRenderPass(
			m_Context.GetDevice(), &renderPassCreateInfo, nullptr, &m_VkOffscreenRenderPasses[uViewCount]);
		if (eResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateRenderPass failed for the {}-view offscreen render pass (VkResult {}).",
				uViewCount, static_cast<int32>(eResult));
			return VK_NULL_HANDLE;
		}

		LOG_INFO(kLogTag, "Offscreen render pass ready for {} view(s) (colour format {}, depth format {}).",
			uViewCount, static_cast<int32>(m_SwapChain.GetImageFormat()),
			static_cast<int32>(m_SwapChain.GetDepthFormat()));
		return m_VkOffscreenRenderPasses[uViewCount];
	}

	void VulkanRenderer::DestroyOffscreenRenderPasses()
	{
		if (!m_Context.IsInitialized())
		{
			return;
		}

		for (uint32 uViewCount = 0u; uViewCount <= k_nMaxMultiviewViewCount; ++uViewCount)
		{
			if (m_VkOffscreenRenderPasses[uViewCount] != VK_NULL_HANDLE)
			{
				vkDestroyRenderPass(m_Context.GetDevice(), m_VkOffscreenRenderPasses[uViewCount], nullptr);
				m_VkOffscreenRenderPasses[uViewCount] = VK_NULL_HANDLE;
			}
		}
	}

	uint32 VulkanRenderer::AcquireBindlessSlotExcluding(
		int32 nExcludedColorSlot,
		int32 nExcludedDepthSlot) const
	{
		// The lowest slot neither a live TEXTURE nor a live TARGET occupies, with
		// up to two slots the caller is reserving in the same call skipped: a
		// render target claims a colour slot and a depth slot at once, and the
		// second must not land on the first.
		// The search runs over the slots this device's sets ACTUALLY have, not over
		// the layout's 65535 ceiling: a slot beyond the capacity is a slot no
		// descriptor exists for, so handing one out would name nothing.
		for (uint32 uSlot = 0; uSlot < m_nBindlessTextureCapacity; ++uSlot)
		{
			if (static_cast<int32>(uSlot) == nExcludedColorSlot ||
				static_cast<int32>(uSlot) == nExcludedDepthSlot)
			{
				continue;
			}

			bool bIsOccupied = false;
			for (size_t nTextureIndex = 0; nTextureIndex < m_Textures.GetSize(); ++nTextureIndex)
			{
				if (m_Textures[nTextureIndex].bIsActive && m_Textures[nTextureIndex].uBindlessSlot == uSlot)
				{
					bIsOccupied = true;
					break;
				}
			}

			if (!bIsOccupied)
			{
				for (size_t nTargetIndex = 0; nTargetIndex < m_RenderTargets.GetSize(); ++nTargetIndex)
				{
					const RenderTargetEntry& entry = m_RenderTargets[nTargetIndex];
					if (!entry.bIsActive)
					{
						continue;
					}
					if (entry.nColorBindlessSlot == static_cast<int32>(uSlot) ||
						(entry.bPublishDepth && entry.nDepthBindlessSlot == static_cast<int32>(uSlot)))
					{
						bIsOccupied = true;
						break;
					}
				}
			}

			if (!bIsOccupied)
			{
				return uSlot;
			}
		}
		return UINT32_MAX;
	}

	bool VulkanRenderer::PublishRenderTargetViews(uint32 uRenderTargetIndex)
	{
		if (uRenderTargetIndex >= m_RenderTargets.GetSize())
		{
			LOG_ERROR(kLogTag, "Render target slot {} is out of range.", uRenderTargetIndex + 1u);
			return false;
		}

		RenderTargetEntry& entry = m_RenderTargets[uRenderTargetIndex];
		if (!entry.bIsActive || !entry.Target.IsValid())
		{
			LOG_ERROR(kLogTag, "Render target slot {} is not live, so its views cannot be published.",
				uRenderTargetIndex + 1u);
			return false;
		}

		// The sets may be in flight, so the device is drained first: a descriptor
		// a frame is still reading must not be rewritten under it.
		m_Context.WaitIdle();

		if (entry.nColorBindlessSlot >= 0 &&
			!m_BindlessDescriptors.WriteTextureSlot(m_Context, static_cast<uint32>(entry.nColorBindlessSlot),
				entry.Target.GetColorView(), VulkanRenderTarget::GetColorSampledLayout()))
		{
			return false;
		}

		if (entry.bPublishDepth && entry.nDepthBindlessSlot >= 0 &&
			!m_BindlessDescriptors.WriteTextureSlot(m_Context, static_cast<uint32>(entry.nDepthBindlessSlot),
				entry.Target.GetDepthSampledView(), VulkanRenderTarget::GetDepthSampledLayout()))
		{
			return false;
		}
		return true;
	}

	RhiRenderTargetHandle VulkanRenderer::CreateRenderTarget(const RhiRenderTargetDescriptor& descriptor)
	{
		if (descriptor.uWidth == 0 || descriptor.uHeight == 0)
		{
			LOG_ERROR(kLogTag, "A render target needs a size; {}x{} was asked for.",
				descriptor.uWidth, descriptor.uHeight);
			return k_nInvalidRhiHandle;
		}

		// The pass the target is drawn with: the single-view one every offscreen
		// target shares with the window, or the MULTIVIEW pass of exactly this view
		// count. A pipeline bound in the pass must have been built for it.
		const VkRenderPass vkTargetRenderPass = EnsureOffscreenRenderPass(descriptor.uViewCount);
		if (vkTargetRenderPass == VK_NULL_HANDLE)
		{
			return k_nInvalidRhiHandle;
		}

		// A MULTIVIEW target's attachments are ARRAY views, and the engine's
		// bindless array is an array of Texture2D - one layer per descriptor. An
		// array view is therefore NOT published: a shader cannot sample it through
		// the engine's bindless vocabulary, and publishing it would hand out a
		// descriptor whose view does not match the image type the shaders declare.
		// A multiview target is a RENDER destination, and what it produces is read
		// back by a copy or by the pass that follows it, not by the bindless array.
		const bool bPublishAttachments = (descriptor.uViewCount == 1u);

		uint32 uColorSlot = UINT32_MAX;
		uint32 uDepthSlot = UINT32_MAX;
		if (bPublishAttachments)
		{
			uColorSlot = AcquireBindlessSlotExcluding(-1, -1);
			if (uColorSlot == UINT32_MAX)
			{
				LOG_ERROR(kLogTag, "The bindless texture array has no free slot for a render target.");
				return k_nInvalidRhiHandle;
			}

			// The depth claims the NEXT free slot, skipping the colour this very call
			// is about to take.
			if (descriptor.bHasDepth)
			{
				uDepthSlot = AcquireBindlessSlotExcluding(static_cast<int32>(uColorSlot), -1);
				if (uDepthSlot == UINT32_MAX)
				{
					LOG_ERROR(kLogTag, "The bindless texture array has no free slot for a depth texture.");
					return k_nInvalidRhiHandle;
				}
			}
		}

		RenderTargetEntry entry;
		entry.bIsActive = true;
		entry.bPublishDepth = descriptor.bHasDepth && bPublishAttachments;
		entry.uViewCount = descriptor.uViewCount;
		entry.nColorBindlessSlot = (uColorSlot == UINT32_MAX) ? -1 : static_cast<int32>(uColorSlot);
		entry.nDepthBindlessSlot = (uDepthSlot == UINT32_MAX) ? -1 : static_cast<int32>(uDepthSlot);

		if (!entry.Target.Create(m_Context, vkTargetRenderPass, descriptor.uWidth, descriptor.uHeight,
			descriptor.uViewCount, m_SwapChain.GetImageFormat(), m_SwapChain.GetDepthFormat()))
		{
			// Create() logged the reason.
			return k_nInvalidRhiHandle;
		}

		// A RELEASED SLOT IS REUSED. Every resize rebuilds the frame's target and the
		// post-processing chain's targets, so a long run creates and releases them
		// over and over; appending every time would grow the table (and the memory it
		// holds) with entries nothing can ever reach again. AcquireRhiHandleSlot
		// takes the first inactive entry (or grows the table) and publishes that
		// slot's AGED generation in the handle it returns, so a handle naming the
		// target this one replaced stays dead.
		const RhiRenderTargetHandle uRenderTargetHandle =
			AcquireRhiHandleSlot(m_RenderTargets, entry, RhiHandleKind::RenderTarget);
		const uint32 uRenderTargetIndex = GetRhiHandleSlotIndex(uRenderTargetHandle);

		if (!PublishRenderTargetViews(uRenderTargetIndex))
		{
			RenderTargetEntry& storedEntry = m_RenderTargets[uRenderTargetIndex];
			storedEntry.Target.Destroy(m_Context);
			storedEntry.Release();
			return k_nInvalidRhiHandle;
		}

		const RenderTargetEntry& storedEntry = m_RenderTargets[uRenderTargetIndex];
		LOG_INFO(kLogTag,
			"Render target handle {} created in slot {} ({}x{}, {} view(s), colour slot {}, depth slot {}).",
			uRenderTargetHandle, uRenderTargetIndex + 1u, descriptor.uWidth, descriptor.uHeight,
			descriptor.uViewCount, storedEntry.nColorBindlessSlot, storedEntry.nDepthBindlessSlot);
		return uRenderTargetHandle;
	}

	void VulkanRenderer::DestroyRenderTarget(RhiRenderTargetHandle uRenderTarget)
	{
		RenderTargetEntry* pEntry = FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
		if (pEntry == nullptr)
		{
			// FindResource logged why a non-zero handle did not resolve; a 0
			// handle is "no target", which only this destroy path reports.
			if (uRenderTarget == k_nInvalidRhiHandle)
			{
				LOG_ERROR(kLogTag, "The render target handle 0 names no target; nothing was destroyed.");
			}
			return;
		}

		// A frame may still be sampling these views, so the device is drained
		// before the attachments go away - the same rule CreateTexture follows.
		m_Context.WaitIdle();
		pEntry->Target.Destroy(m_Context);
		pEntry->Release();
		pEntry->nColorBindlessSlot = -1;
		pEntry->nDepthBindlessSlot = -1;
	}

	int32 VulkanRenderer::GetRenderTargetBindlessSlot(
		RhiRenderTargetHandle uRenderTarget,
		RhiRenderTargetAttachment eAttachment) const
	{
		const RenderTargetEntry* pEntry = FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
		if (pEntry == nullptr)
		{
			return -1;
		}
		return (eAttachment == RhiRenderTargetAttachment::Depth) ? pEntry->nDepthBindlessSlot
			: pEntry->nColorBindlessSlot;
	}

	uint32 VulkanRenderer::GetRenderTargetViewCount(RhiRenderTargetHandle uRenderTarget) const
	{
		const RenderTargetEntry* pEntry = FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
		return (pEntry != nullptr) ? pEntry->uViewCount : 1u;
	}

	void VulkanRenderer::GetRenderTargetExtent(
		RhiRenderTargetHandle uRenderTarget,
		uint32& outWidth,
		uint32& outHeight) const
	{
		outWidth = 0;
		outHeight = 0;

		const RenderTargetEntry* pEntry = FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
		if (pEntry == nullptr)
		{
			return;
		}
		outWidth = pEntry->Target.GetWidth();
		outHeight = pEntry->Target.GetHeight();
	}

	// Reads ONE pixel of ONE view of a live target back to the CPU.
	//
	// A multiview target's views are LAYERS of one attachment, and no shader of
	// this engine samples them - the bindless array holds 2D images, not arrays -
	// so a test that wants to know what a PER-VIEW shader wrote has to copy the
	// layer out. The pass that drew into the target left it in the layout its
	// render pass ends with (SHADER_READ_ONLY_OPTIMAL, the layout a shader would
	// read), so this is a transition to TRANSFER_SRC, a ONE-TEXEL copy and the
	// transition BACK: the next frame draws into the same target again and has to
	// find it exactly where the pass expects it.
	bool VulkanRenderer::ReadRenderTargetViewPixel(
		RhiRenderTargetHandle uRenderTarget,
		uint32 uViewIndex,
		uint32 uX,
		uint32 uY,
		uint32& outPixelRgba8)
	{
		outPixelRgba8 = 0u;

		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "Renderer is not initialized.");
			return false;
		}

		RenderTargetEntry* pEntry = FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
		if (pEntry == nullptr)
		{
			// FindResource logged why a non-zero handle did not resolve; a 0
			// handle is "no target", which only this read path reports.
			if (uRenderTarget == k_nInvalidRhiHandle)
			{
				LOG_ERROR(kLogTag, "The render target handle 0 names no target; no pixel was read.");
			}
			return false;
		}

		if (!pEntry->bWasRenderedInto)
		{
			LOG_ERROR(kLogTag,
				"Render target {} has not been drawn into by a submitted frame, so its colour attachment "
				"has no readable content.",
				uRenderTarget);
			return false;
		}

		if (uViewIndex >= pEntry->uViewCount)
		{
			LOG_ERROR(kLogTag, "Render target {} has {} view(s); view {} cannot be read.",
				uRenderTarget, pEntry->uViewCount, uViewIndex);
			return false;
		}

		if (uX >= pEntry->Target.GetWidth() || uY >= pEntry->Target.GetHeight())
		{
			LOG_ERROR(kLogTag, "The pixel ({}, {}) lies outside the {}x{} render target {}.",
				uX, uY, pEntry->Target.GetWidth(), pEntry->Target.GetHeight(), uRenderTarget);
			return false;
		}

		const VkDevice device = m_Context.GetDevice();
		const VkImage vkColorImage = pEntry->Target.GetColorImage();

		// A submitted frame may still be reading the attachment, so the device is
		// drained first - the same rule DestroyRenderTarget follows.
		m_Context.WaitIdle();

		const VkDeviceSize k_nPixelByteSize = 4u;
		VkBuffer stagingBuffer = VK_NULL_HANDLE;
		VkDeviceMemory stagingMemory = VK_NULL_HANDLE;
		m_Context.AllocateBuffer(
			k_nPixelByteSize,
			VK_BUFFER_USAGE_TRANSFER_DST_BIT,
			VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
			stagingBuffer,
			stagingMemory);
		if (stagingBuffer == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "Failed to allocate the staging buffer a render target pixel is read through.");
			return false;
		}

		bool bSuccess = true;
		VkCommandBuffer commandBuffer = m_Context.BeginOneTimeCommandBuffer();
		if (commandBuffer == VK_NULL_HANDLE)
		{
			bSuccess = false;
		}
		else
		{
			VkImageMemoryBarrier barrier = {};
			barrier.sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER;
			barrier.srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
			barrier.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
			barrier.image = vkColorImage;
			barrier.subresourceRange.aspectMask = VK_IMAGE_ASPECT_COLOR_BIT;
			barrier.subresourceRange.baseMipLevel = 0;
			barrier.subresourceRange.levelCount = 1;
			barrier.subresourceRange.baseArrayLayer = uViewIndex;
			barrier.subresourceRange.layerCount = 1;

			barrier.oldLayout = VulkanRenderTarget::GetColorSampledLayout();
			barrier.newLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
			barrier.srcAccessMask = VK_ACCESS_SHADER_READ_BIT;
			barrier.dstAccessMask = VK_ACCESS_TRANSFER_READ_BIT;
			vkCmdPipelineBarrier(commandBuffer,
				VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT,
				0, 0, nullptr, 0, nullptr, 1, &barrier);

			VkBufferImageCopy copyRegion = {};
			copyRegion.bufferOffset = 0;
			copyRegion.bufferRowLength = 0;
			copyRegion.bufferImageHeight = 0;
			copyRegion.imageSubresource.aspectMask = VK_IMAGE_ASPECT_COLOR_BIT;
			copyRegion.imageSubresource.mipLevel = 0;
			copyRegion.imageSubresource.baseArrayLayer = uViewIndex;
			copyRegion.imageSubresource.layerCount = 1;
			copyRegion.imageOffset = { static_cast<int32_t>(uX), static_cast<int32_t>(uY), 0 };
			copyRegion.imageExtent = { 1u, 1u, 1u };
			vkCmdCopyImageToBuffer(commandBuffer, vkColorImage, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
				stagingBuffer, 1, &copyRegion);

			// Hand the layer BACK in the layout the next pass on this target finds
			// it in, whether or not the copy worked: the target's layout is not
			// this function's to change for longer than the copy needs.
			barrier.oldLayout = VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL;
			barrier.newLayout = VulkanRenderTarget::GetColorSampledLayout();
			barrier.srcAccessMask = VK_ACCESS_TRANSFER_READ_BIT;
			barrier.dstAccessMask = VK_ACCESS_SHADER_READ_BIT;
			vkCmdPipelineBarrier(commandBuffer,
				VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT,
				0, 0, nullptr, 0, nullptr, 1, &barrier);

			bSuccess = m_Context.EndOneTimeCommandBuffer(commandBuffer);
		}

		if (bSuccess)
		{
			void* pMappedData = nullptr;
			if (vkMapMemory(device, stagingMemory, 0, k_nPixelByteSize, 0, &pMappedData) != VK_SUCCESS ||
				pMappedData == nullptr)
			{
				LOG_ERROR(kLogTag, "Failed to map the staging buffer a render target pixel is read through.");
				bSuccess = false;
			}
			else
			{
				uint8_t pTexelBytes[4] = {};
				memcpy(pTexelBytes, pMappedData, 4);
				vkUnmapMemory(device, stagingMemory);

				// The byte order is the FORMAT's, not this engine's: a device that
				// stores BGRA has to be reported as RGBA at this boundary, so the
				// two orders are the two the engine's targets can have and any
				// other format is refused by name rather than misread.
				const VkFormat eColorFormat = pEntry->Target.GetColorFormat();
				uint8_t uRed = 0;
				uint8_t uGreen = 0;
				uint8_t uBlue = 0;
				uint8_t uAlpha = 0;
				if (eColorFormat == VK_FORMAT_B8G8R8A8_UNORM || eColorFormat == VK_FORMAT_B8G8R8A8_SRGB)
				{
					uBlue = pTexelBytes[0];
					uGreen = pTexelBytes[1];
					uRed = pTexelBytes[2];
					uAlpha = pTexelBytes[3];
				}
				else if (eColorFormat == VK_FORMAT_R8G8B8A8_UNORM || eColorFormat == VK_FORMAT_R8G8B8A8_SRGB)
				{
					uRed = pTexelBytes[0];
					uGreen = pTexelBytes[1];
					uBlue = pTexelBytes[2];
					uAlpha = pTexelBytes[3];
				}
				else
				{
					LOG_ERROR(kLogTag,
						"Render target {} has the colour format {} ({}), and this readback orders bytes for "
						"B8G8R8A8 and R8G8B8A8 only.",
						uRenderTarget, static_cast<uint32>(eColorFormat), static_cast<int32>(eColorFormat));
					bSuccess = false;
				}

				if (bSuccess)
				{
					outPixelRgba8 = static_cast<uint32>(uRed) |
						(static_cast<uint32>(uGreen) << 8u) |
						(static_cast<uint32>(uBlue) << 16u) |
						(static_cast<uint32>(uAlpha) << 24u);
				}
			}
		}

		vkDestroyBuffer(device, stagingBuffer, nullptr);
		vkFreeMemory(device, stagingMemory, nullptr);
		return bSuccess;
	}

	void VulkanRenderer::RebuildRenderTargets()
	{
		if (!m_Context.IsInitialized() || m_RenderTargets.GetSize() == 0)
		{
			return;
		}

		// The size the swapchain now has is the size a target should have: a
		// target is a view of the frame, and a frame that changed size must not
		// be sampled at the old one.
		const VkExtent2D extent = m_SwapChain.GetExtent();
		if (extent.width == 0 || extent.height == 0)
		{
			return;
		}

		m_Context.WaitIdle();

		for (size_t nTargetIndex = 0; nTargetIndex < m_RenderTargets.GetSize(); ++nTargetIndex)
		{
			RenderTargetEntry& entry = m_RenderTargets[nTargetIndex];
			if (!entry.bIsActive)
			{
				continue;
			}

			// The render pass first: a target's framebuffer names it, and a resize
			// can have thrown the old one away. Each target is rebuilt with the pass
			// of ITS OWN view count.
			const VkRenderPass vkRenderPass = EnsureOffscreenRenderPass(entry.uViewCount);
			if (vkRenderPass == VK_NULL_HANDLE)
			{
				LOG_ERROR(kLogTag, "Render target slot {} has no render pass; it keeps its size.", nTargetIndex + 1u);
				continue;
			}

			if (!entry.Target.Recreate(m_Context, vkRenderPass, extent.width, extent.height))
			{
				LOG_ERROR(kLogTag, "Render target slot {} could not be rebuilt at {}x{}; it keeps its old size.",
					nTargetIndex + 1u, extent.width, extent.height);
				continue;
			}
			PublishRenderTargetViews(static_cast<uint32>(nTargetIndex));
		}

		// The LIVE count, not the table's size: a released entry stays in the table
		// (its slot is reused by the next target) and reporting it as live would
		// make a run that recreates its targets look like it never releases them.
		uint32 uLiveTargetCount = 0;
		for (size_t nTargetIndex = 0; nTargetIndex < m_RenderTargets.GetSize(); ++nTargetIndex)
		{
			if (m_RenderTargets[nTargetIndex].bIsActive)
			{
				++uLiveTargetCount;
			}
		}

		LOG_INFO(kLogTag, "Rebuilt {} live render target(s) at {}x{}.",
			uLiveTargetCount, extent.width, extent.height);
	}

	void VulkanRenderer::ClearPresentedSwapChainImages()
	{
		for (uint32 uImageIndex = 0; uImageIndex < k_nMaxSwapChainImageCount; ++uImageIndex)
		{
			m_bSwapChainImagePresented[uImageIndex] = false;
		}
	}

	void VulkanRenderer::DestroyRenderTargets()
	{
		if (!m_Context.IsInitialized())
		{
			m_RenderTargets.Clear();
			return;
		}

		for (size_t nTargetIndex = 0; nTargetIndex < m_RenderTargets.GetSize(); ++nTargetIndex)
		{
			RenderTargetEntry& entry = m_RenderTargets[nTargetIndex];
			if (entry.bIsActive)
			{
				entry.Target.Destroy(m_Context);
				entry.Release();
			}
		}
		m_RenderTargets.Clear();

		DestroyOffscreenRenderPasses();
	}

	bool VulkanRenderer::ResolveRenderPassTarget(
		RhiRenderTargetHandle uRenderTarget,
		uint32 uImageIndex,
		const float* pClearColor,
		RenderPassTarget& outTarget) const
	{
		for (uint32 uComponent = 0; uComponent < 4u; ++uComponent)
		{
			outTarget.fClearColor[uComponent] = (pClearColor != nullptr) ? pClearColor[uComponent] : 0.0f;
		}

		if (uRenderTarget != k_nInvalidRhiHandle)
		{
			// ONE shared resolve: a stale or released target handle falls back to
			// the back buffer, and FindResource logged why it did not resolve.
			const RenderTargetEntry* pEntry =
				FindResource(RhiHandleKind::RenderTarget, m_RenderTargets, uRenderTarget);
			if (pEntry == nullptr)
			{
				LOG_WARNING(kLogTag, "Frame playback: render target {} is not live; the back buffer is used.",
					uRenderTarget);
			}
			else
			{
				// The pass the target's own framebuffer belongs to: the shared
				// single-view one, or the MULTIVIEW one of its view count.
				outTarget.vkRenderPass = pEntry->Target.GetRenderPass();
				outTarget.vkFramebuffer = pEntry->Target.GetFramebuffer();
				outTarget.uWidth = pEntry->Target.GetWidth();
				outTarget.uHeight = pEntry->Target.GetHeight();
				outTarget.uBindlessColorSlot = (pEntry->nColorBindlessSlot >= 0)
					? static_cast<uint32>(pEntry->nColorBindlessSlot)
					: UINT32_MAX;
				outTarget.bIsOffscreen = true;
				return true;
			}
		}

		const VkExtent2D extent = m_SwapChain.GetExtent();
		outTarget.vkRenderPass = m_SwapChain.GetRenderPass();
		outTarget.vkFramebuffer = m_SwapChain.GetFramebuffer(uImageIndex);
		outTarget.uWidth = extent.width;
		outTarget.uHeight = extent.height;
		outTarget.uBindlessColorSlot = UINT32_MAX;
		return true;
	}

	// -------------------------------------------------------------------------
	// Framebuffer capture (acceptance-test support)
	// -------------------------------------------------------------------------

	// Minimal 32-bit BMP writer: header + bottom-up BGRA rows. The swapchain
	// format is B8G8R8A8, so the bytes map 1:1 onto BMP pixels.
	#pragma pack(push, 1)
	struct BmpFileHeader
	{
		uint16_t uType = 0x4D42;
		uint32 uFileByteSize = 0;
		uint16_t uReserved1 = 0;
		uint16_t uReserved2 = 0;
		uint32 uPixelDataOffset = 54;
	};

	struct BmpInfoHeader
	{
		uint32 uHeaderByteSize = 40;
		int32 nWidth = 0;
		int32 nHeight = 0;
		uint16_t uPlaneCount = 1;
		uint16_t uBitCount = 32;
		uint32 uCompression = 0;
		uint32 uImageByteSize = 0;
		int32 nPixelsPerMeterX = 0;
		int32 nPixelsPerMeterY = 0;
		uint32 uColorCount = 0;
		uint32 uImportantColorCount = 0;
	};
	#pragma pack(pop)

	bool VulkanRenderer::CaptureFramebuffer(const String& sFilePath)
	{
		if (!m_bIsInitialized)
		{
			LOG_ERROR(kLogTag, "Renderer is not initialized.");
			return false;
		}

		const VkDevice device = m_Context.GetDevice();
		vkDeviceWaitIdle(device);

		// Acquire an image from the presentation engine with a fence: the fence
		// is signaled once the image's previous present has fully completed, so
		// its content is guaranteed to be available for reading.
		VkFence acquireFence = VK_NULL_HANDLE;
		{
			VkFenceCreateInfo fenceCreateInfo = {};
			fenceCreateInfo.sType = VK_STRUCTURE_TYPE_FENCE_CREATE_INFO;
			vkCreateFence(device, &fenceCreateInfo, nullptr, &acquireFence);
		}

		uint32 uImageIndex = 0;
		const VkResult eAcquireResult = vkAcquireNextImageKHR(
			device,
			m_SwapChain.GetSwapchain(),
			UINT64_MAX,
			VK_NULL_HANDLE,
			acquireFence,
			&uImageIndex);
		if (eAcquireResult != VK_SUCCESS)
		{
			vkDestroyFence(device, acquireFence, nullptr);
			LOG_ERROR(kLogTag, "vkAcquireNextImageKHR failed during capture.");
			return false;
		}
		vkWaitForFences(device, 1, &acquireFence, VK_TRUE, UINT64_MAX);
		vkDestroyFence(device, acquireFence, nullptr);

		const VkExtent2D extent = m_SwapChain.GetExtent();
		const VkDeviceSize k_nRowByteSize = static_cast<VkDeviceSize>(extent.width) * 4;
		const VkDeviceSize k_nImageByteSize = k_nRowByteSize * extent.height;
		const VkImage sourceImage = m_SwapChain.GetImage(uImageIndex);

		VkBuffer stagingBuffer = VK_NULL_HANDLE;
		VkDeviceMemory stagingMemory = VK_NULL_HANDLE;
		m_Context.AllocateBuffer(
			k_nImageByteSize,
			VK_BUFFER_USAGE_TRANSFER_DST_BIT,
			VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT,
			stagingBuffer,
			stagingMemory);
		if (stagingBuffer == VK_NULL_HANDLE)
		{
			return false;
		}

		auto TransitionForCopy = [&](VkImageLayout oldLayout, VkImageLayout newLayout,
			VkAccessFlags srcAccess, VkAccessFlags dstAccess,
			VkPipelineStageFlags srcStage, VkPipelineStageFlags dstStage) -> bool
		{
			VkCommandBuffer commandBuffer = m_Context.BeginOneTimeCommandBuffer();
			if (commandBuffer == VK_NULL_HANDLE)
			{
				return false;
			}

			VkImageMemoryBarrier barrier = {};
			barrier.sType = VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER;
			barrier.oldLayout = oldLayout;
			barrier.newLayout = newLayout;
			barrier.srcQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
			barrier.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
			barrier.image = sourceImage;
			barrier.srcAccessMask = srcAccess;
			barrier.dstAccessMask = dstAccess;
			barrier.subresourceRange.aspectMask = VK_IMAGE_ASPECT_COLOR_BIT;
			barrier.subresourceRange.baseMipLevel = 0;
			barrier.subresourceRange.levelCount = 1;
			barrier.subresourceRange.baseArrayLayer = 0;
			barrier.subresourceRange.layerCount = 1;

			vkCmdPipelineBarrier(commandBuffer, srcStage, dstStage, 0, 0, nullptr, 0, nullptr, 1, &barrier);
			return m_Context.EndOneTimeCommandBuffer(commandBuffer);
		};

		bool bSuccess = true;
		// After a successful acquire the content is available with no pending
		// accesses: srcAccess = 0, srcStage = TOP_OF_PIPE.
		// The layout the acquired image is in, which its OWN history decides: an
		// image this swapchain has already presented is in PRESENT_SRC_KHR - that is
		// what the semantics of an acquire guarantee - while one it has never
		// presented is still in UNDEFINED. Every image is asked separately, because
		// after a resize the first frame presents one of them and leaves the other
		// untouched, and the capture can acquire either.
		const VkImageLayout ePresentedLayout =
			(uImageIndex < k_nMaxSwapChainImageCount && m_bSwapChainImagePresented[uImageIndex])
			? VK_IMAGE_LAYOUT_PRESENT_SRC_KHR
			: VK_IMAGE_LAYOUT_UNDEFINED;

		bSuccess = bSuccess && TransitionForCopy(
			ePresentedLayout, VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
			0, VK_ACCESS_TRANSFER_READ_BIT,
			VK_PIPELINE_STAGE_TOP_OF_PIPE_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT);

		if (bSuccess)
		{
			VkCommandBuffer commandBuffer = m_Context.BeginOneTimeCommandBuffer();
			if (commandBuffer == VK_NULL_HANDLE)
			{
				bSuccess = false;
			}
			else
			{
				VkBufferImageCopy copyRegion = {};
				copyRegion.imageSubresource.aspectMask = VK_IMAGE_ASPECT_COLOR_BIT;
				copyRegion.imageSubresource.layerCount = 1;
				copyRegion.imageExtent = { extent.width, extent.height, 1 };
				vkCmdCopyImageToBuffer(
					commandBuffer,
					sourceImage,
					VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL,
					stagingBuffer,
					1,
					&copyRegion);
				bSuccess = m_Context.EndOneTimeCommandBuffer(commandBuffer);
			}
		}

		// The image is handed BACK in the layout the PRESENT below requires, always:
		// presenting an image that is not in PRESENT_SRC_KHR is invalid whatever its
		// history, so this end of the round trip is not conditional on it.
		bSuccess = bSuccess && TransitionForCopy(
			VK_IMAGE_LAYOUT_TRANSFER_SRC_OPTIMAL, VK_IMAGE_LAYOUT_PRESENT_SRC_KHR,
			VK_ACCESS_TRANSFER_READ_BIT, 0,
			VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_BOTTOM_OF_PIPE_BIT);

		// Present the acquired image again so the render loop never deadlocks
		// waiting for a free swapchain image. That present is also what puts the
		// image back in the layout the engine's next acquire will find it in, so
		// the record follows it.
		if (bSuccess)
		{
			VkSwapchainKHR swapchain = m_SwapChain.GetSwapchain();
			VkPresentInfoKHR presentInfo = {};
			presentInfo.sType = VK_STRUCTURE_TYPE_PRESENT_INFO_KHR;
			presentInfo.swapchainCount = 1;
			presentInfo.pSwapchains = &swapchain;
			presentInfo.pImageIndices = &uImageIndex;
			vkQueuePresentKHR(m_Context.GetGraphicsQueue(), &presentInfo);

			// The capture presented the image it acquired, so that image is now one
			// this swapchain has presented - the same record the frame loop keeps,
			// so a later acquire of it knows its layout.
			if (uImageIndex < k_nMaxSwapChainImageCount)
			{
				m_bSwapChainImagePresented[uImageIndex] = true;
			}
		}

		if (bSuccess)
		{
			void* pMappedData = nullptr;
			vkMapMemory(device, stagingMemory, 0, k_nImageByteSize, 0, &pMappedData);

			const uint32 uRowByteSize = extent.width * 4;
			const uint32 uImageByteSize = uRowByteSize * extent.height;

			BmpFileHeader fileHeader;
			BmpInfoHeader infoHeader;
			fileHeader.uFileByteSize = sizeof(BmpFileHeader) + sizeof(BmpInfoHeader) + uImageByteSize;
			infoHeader.nWidth = static_cast<int32>(extent.width);
			infoHeader.nHeight = static_cast<int32>(extent.height);
			infoHeader.uImageByteSize = uImageByteSize;

			FILE* pFile = nullptr;
			fopen_s(&pFile, sFilePath.GetData(), "wb");
			if (pFile == nullptr)
			{
				LOG_ERROR(kLogTag, "Failed to open capture file for writing.");
				bSuccess = false;
			}
			else
			{
				fwrite(&fileHeader, sizeof(fileHeader), 1, pFile);
				fwrite(&infoHeader, sizeof(infoHeader), 1, pFile);

				// BMP rows are bottom-up: write them in reverse order.
				const uint8_t* pImageBytes = static_cast<const uint8_t*>(pMappedData);
				for (int32 nRowIndex = static_cast<int32>(extent.height) - 1; nRowIndex >= 0; --nRowIndex)
				{
					fwrite(pImageBytes + static_cast<size_t>(nRowIndex) * uRowByteSize, uRowByteSize, 1, pFile);
				}
				fclose(pFile);
			}

			vkUnmapMemory(device, stagingMemory);
		}

		vkDestroyBuffer(device, stagingBuffer, nullptr);
		vkFreeMemory(device, stagingMemory, nullptr);

		if (!bSuccess)
		{
			LOG_ERROR(kLogTag, "Framebuffer capture failed.");
		}
		return bSuccess;
	}
}
