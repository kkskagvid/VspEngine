#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"
#include "Core/String/VspString.h"
#include "VulkanRHI/VulkanGpuAllocator.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VulkanFeaturePath
	// -------------------------------------------------------------------------
	// Which rendering implementation the device runs:
	//   Unsupported      - the device cannot run the engine (it reports
	//                      Vulkan < 1.3 or lacks bindless descriptor indexing)
	//   Vulkan13Bindless - Vulkan 1.3 with descriptor indexing: large sampled
	//                      image arrays indexed with nonuniformEXT
	// There is no Vulkan 1.2 fallback path: this engine only supports the
	// Vulkan 1.3 bindless implementation.
	// -------------------------------------------------------------------------
	enum class VulkanFeaturePath : uint32
	{
		Unsupported = 0,
		Vulkan13Bindless = 1,
	};

	struct VulkanDeviceProperties
	{
		uint32 uApiVariant = 0;
		uint32 uApiMajor = 0;
		uint32 uApiMinor = 0;
		uint32 uApiPatch = 0;
		uint32 uVendorId = 0;
		uint32 uDeviceId = 0;
		VulkanFeaturePath eFeaturePath = VulkanFeaturePath::Unsupported;
		VspString sDeviceName;

		// The device limits the engine's descriptor set is SIZED against, read
		// from VkPhysicalDeviceLimits: how many sampled images one stage and one
		// descriptor set may hold. The bindless texture array's per-set capacity
		// is chosen from them (see VulkanDescriptors::ChooseTextureCapacity).
		uint32 uMaxPerStageSampledImages = 0;
		uint32 uMaxDescriptorSetSampledImages = 0;

		// Multiview (Vulkan 1.3 core): whether the device offers it, and how many
		// views one render pass may address at most. A render pass with a view
		// mask is what renders the same geometry into several array layers of one
		// attachment in one pass; a device that does not offer it can only render
		// single-view, which the renderer reports rather than silently ignoring.
		bool bSupportsMultiview = false;
		uint32 uMaxMultiviewViewCount = 1;
	};

	// -------------------------------------------------------------------------
	// VulkanDevice
	// -------------------------------------------------------------------------
	// Functional unit owning the physical device selection and feature-path
	// negotiation, the logical device, the graphics queue and the command
	// pool, plus the small allocation/command helpers shared by the
	// higher-level units (buffers, images, pipelines, descriptors).
	// Device negotiation happens inside Initialize():
	//   - device apiVersion >= 1.3 with descriptor-indexing features
	//                                -> Vulkan13Bindless path
	//   - anything else (Vulkan < 1.3, or 1.3 without bindless features)
	//                                -> failure with an "unsupported device"
	//                                   error logged through the Log module
	// Every function logs its own errors and never throws.
	// -------------------------------------------------------------------------
	class VulkanDevice
	{
	public:
		~VulkanDevice();

		// Picks the physical device, creates the logical device and the
		// command pool. The instance and surface are borrowed (not owned).
		bool Initialize(VkInstance instance, VkSurfaceKHR surface);

		void Destroy();

		// Waits until every queued device operation finished.
		void WaitIdle() const;

		bool IsInitialized() const { return m_VkDevice != VK_NULL_HANDLE; }

		VkPhysicalDevice GetPhysicalDevice() const { return m_VkPhysicalDevice; }
		VkDevice GetDevice() const { return m_VkDevice; }
		VkQueue GetGraphicsQueue() const { return m_VkGraphicsQueue; }
		uint32 GetGraphicsQueueFamilyIndex() const { return m_nGraphicsQueueFamilyIndex; }
		VkCommandPool GetCommandPool() const { return m_VkCommandPool; }
		const VulkanDeviceProperties& GetDeviceProperties() const { return m_DeviceProperties; }
		bool SupportsBindless() const { return m_DeviceProperties.eFeaturePath == VulkanFeaturePath::Vulkan13Bindless; }

		// -------- Small helpers shared by the higher-level units ------------
		VkShaderModule CreateShaderModule(const uint32* pSpirvCode, size_t nByteCount) const;
		uint32 FindMemoryTypeIndex(uint32 uTypeFilter, VkMemoryPropertyFlags eProperties) const;
		void AllocateBuffer(
			VkDeviceSize nByteSize,
			VkBufferUsageFlags eUsage,
			VkMemoryPropertyFlags eProperties,
			VkBuffer& outBuffer,
			VkDeviceMemory& outBufferMemory) const;

		// One-shot command buffer for upload work.
		VkCommandBuffer BeginOneTimeCommandBuffer() const;
		bool EndOneTimeCommandBuffer(VkCommandBuffer commandBuffer) const;

		// -------- Device memory --------
		// The device's GPU allocator: every buffer the wrapped graphics API
		// creates is bound into one of its blocks instead of receiving its own
		// vkAllocateMemory. It is created with the logical device and released
		// with it, so a resource must be destroyed before the device is.
		VulkanGpuAllocator& GetGpuAllocator() { return m_GpuAllocator; }
		const VulkanGpuAllocator& GetGpuAllocator() const { return m_GpuAllocator; }

	private:
		bool SelectPhysicalDevice();
		bool CreateLogicalDevice();
		bool CreateCommandPool();

		VkInstance m_VkInstance = VK_NULL_HANDLE;    // Borrowed from VulkanInstance.
		VkSurfaceKHR m_VkSurface = VK_NULL_HANDLE;   // Borrowed from VulkanInstance.
		VkPhysicalDevice m_VkPhysicalDevice = VK_NULL_HANDLE;
		VkDevice m_VkDevice = VK_NULL_HANDLE;
		VkQueue m_VkGraphicsQueue = VK_NULL_HANDLE;
		uint32 m_nGraphicsQueueFamilyIndex = 0;
		VkCommandPool m_VkCommandPool = VK_NULL_HANDLE;
		VulkanDeviceProperties m_DeviceProperties;

		// Suballocating device-memory owner; see GetGpuAllocator().
		VulkanGpuAllocator m_GpuAllocator;
	};
}
