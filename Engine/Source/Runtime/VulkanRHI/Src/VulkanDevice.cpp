#include "Core/RuntimePCH.h"

#include <cstring>
#include <vector>

#include "Core/Config.h"
#include "Core/Logging/Log.h"
#include "VulkanRHI/VulkanDevice.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanDevice";

	// -------------------------------------------------------------------------
	// Lifecycle
	// -------------------------------------------------------------------------

	VulkanDevice::~VulkanDevice()
	{
		Destroy();
	}

	bool VulkanDevice::Initialize(VkInstance instance, VkSurfaceKHR surface)
	{
		if (IsInitialized())
		{
			LOG_ERROR(kLogTag, "VulkanDevice is already initialized.");
			return false;
		}

		m_VkInstance = instance;
		m_VkSurface = surface;

		if (!SelectPhysicalDevice()) return false;
		if (!CreateLogicalDevice()) return false;
		if (!CreateCommandPool()) return false;

		// Device memory is handed out by the GPU allocator from here on: every
		// buffer the wrapped graphics API creates is suballocated out of one of
		// its blocks. It is released in Destroy(), before the logical device.
		if (!m_GpuAllocator.Initialize(m_VkDevice, m_VkPhysicalDevice))
		{
			m_GpuAllocator.Shutdown();
			return false;
		}

		// The allocator's block sizes are render policy, not tuning constants:
		// read them from Resource/render.yaml before anything allocates a block.
		Config& config = Config::Get();
		static constexpr const char* k_pRenderConfigFileName = "render.yaml";
		if (!config.IsFileLoaded(k_pRenderConfigFileName))
		{
			VspString sConfigError;
			if (!config.LoadFile(k_pRenderConfigFileName, sConfigError))
			{
				LOG_ERROR(kLogTag, "The render policy '{}' could not be loaded: {}.",
					k_pRenderConfigFileName, sConfigError.GetData());
				return false;
			}
		}
		m_GpuAllocator.SetBlockSizeLimits(
			static_cast<VkDeviceSize>(config.GetUInt32(k_pRenderConfigFileName, "rhi.gpuAllocator.defaultBlockBytes")),
			static_cast<VkDeviceSize>(config.GetUInt32(k_pRenderConfigFileName, "rhi.gpuAllocator.minimumBlockBytes")),
			static_cast<VkDeviceSize>(config.GetUInt32(k_pRenderConfigFileName, "rhi.gpuAllocator.maximumAutoBlockBytes")));

		return true;
	}

	void VulkanDevice::Destroy()
	{
		// Every resource bound to the allocator has to be gone by now, because the
		// blocks are released before the logical device is.
		m_GpuAllocator.Shutdown();

		if (m_VkCommandPool != VK_NULL_HANDLE)
		{
			vkDestroyCommandPool(m_VkDevice, m_VkCommandPool, nullptr);
			m_VkCommandPool = VK_NULL_HANDLE;
		}

		if (m_VkDevice != VK_NULL_HANDLE)
		{
			vkDestroyDevice(m_VkDevice, nullptr);
			m_VkDevice = VK_NULL_HANDLE;
		}

		m_VkPhysicalDevice = VK_NULL_HANDLE;
		m_VkGraphicsQueue = VK_NULL_HANDLE;
		m_nGraphicsQueueFamilyIndex = 0;
		m_VkInstance = VK_NULL_HANDLE;
		m_VkSurface = VK_NULL_HANDLE;
		m_DeviceProperties = VulkanDeviceProperties();
	}

	void VulkanDevice::WaitIdle() const
	{
		if (m_VkDevice != VK_NULL_HANDLE)
		{
			vkDeviceWaitIdle(m_VkDevice);
		}
	}

	// -------------------------------------------------------------------------
	// Physical device selection + feature path negotiation
	// -------------------------------------------------------------------------

	bool VulkanDevice::SelectPhysicalDevice()
	{
		uint32 nDeviceCount = 0;
		vkEnumeratePhysicalDevices(m_VkInstance, &nDeviceCount, nullptr);
		if (nDeviceCount == 0)
		{
			LOG_ERROR(kLogTag, "No Vulkan-capable device was found on this machine.");
			return false;
		}

		std::vector<VkPhysicalDevice> devices(nDeviceCount);
		vkEnumeratePhysicalDevices(m_VkInstance, &nDeviceCount, devices.data());

		// WHICH device to run on is deployment policy (render.yaml
		// rhi.deviceSelection): prefer a discrete GPU, and prefer a device whose
		// name contains the configured string (a laptop with a docked eGPU picks
		// the one it was told to). The policy only RANKS devices that are already
		// usable - it can never make an unusable device run this engine.
		Config& selectionConfig = Config::Get();
		static constexpr const char* k_pRenderConfigFileName = "render.yaml";
		if (!selectionConfig.IsFileLoaded(k_pRenderConfigFileName))
		{
			VspString sConfigError;
			if (!selectionConfig.LoadFile(k_pRenderConfigFileName, sConfigError))
			{
				LOG_ERROR(kLogTag, "The render policy '{}' could not be loaded: {}.",
					k_pRenderConfigFileName, sConfigError.GetData());
				return false;
			}
		}
		const bool bPreferDiscreteGpu =
			selectionConfig.GetBool(k_pRenderConfigFileName, "rhi.deviceSelection.preferDiscreteGpu");
		const VspString sPreferredDeviceName =
			selectionConfig.GetString(k_pRenderConfigFileName, "rhi.deviceSelection.preferredDeviceName");

		VkPhysicalDevice vkBestDevice = VK_NULL_HANDLE;
		uint32 nBestQueueFamilyIndex = 0;
		int32 nBestScore = -2147483647;

		for (VkPhysicalDevice device : devices)
		{
			uint32 nQueueFamilyCount = 0;
			vkGetPhysicalDeviceQueueFamilyProperties(device, &nQueueFamilyCount, nullptr);
			std::vector<VkQueueFamilyProperties> queueFamilies(nQueueFamilyCount);
			vkGetPhysicalDeviceQueueFamilyProperties(device, &nQueueFamilyCount, queueFamilies.data());

			uint32 nGraphicsQueueFamilyIndex = UINT32_MAX;
			for (uint32 nFamilyIndex = 0; nFamilyIndex < nQueueFamilyCount; ++nFamilyIndex)
			{
				if ((queueFamilies[nFamilyIndex].queueFlags & VK_QUEUE_GRAPHICS_BIT) == 0)
				{
					continue;
				}

				VkBool32 bSupportsPresent = VK_FALSE;
				vkGetPhysicalDeviceSurfaceSupportKHR(device, nFamilyIndex, m_VkSurface, &bSupportsPresent);
				if (bSupportsPresent)
				{
					nGraphicsQueueFamilyIndex = nFamilyIndex;
					break;
				}
			}
			if (nGraphicsQueueFamilyIndex == UINT32_MAX)
			{
				continue;
			}

			VkPhysicalDeviceProperties candidateProperties = {};
			vkGetPhysicalDeviceProperties(device, &candidateProperties);

			int32 nScore = 0;
			switch (candidateProperties.deviceType)
			{
			case VK_PHYSICAL_DEVICE_TYPE_DISCRETE_GPU:
				nScore = bPreferDiscreteGpu ? 20 : 0;
				break;
			case VK_PHYSICAL_DEVICE_TYPE_INTEGRATED_GPU:
				nScore = bPreferDiscreteGpu ? 10 : 0;
				break;
			case VK_PHYSICAL_DEVICE_TYPE_VIRTUAL_GPU:
				nScore = bPreferDiscreteGpu ? 5 : 0;
				break;
			case VK_PHYSICAL_DEVICE_TYPE_CPU:
				nScore = bPreferDiscreteGpu ? 1 : 0;
				break;
			default:
				break;
			}

			// A configured name is a STRONG preference: it outranks the type.
			if (!sPreferredDeviceName.IsEmpty() &&
				std::strstr(candidateProperties.deviceName, sPreferredDeviceName.GetData()) != nullptr)
			{
				nScore += 100;
			}

			if (nScore > nBestScore)
			{
				nBestScore = nScore;
				vkBestDevice = device;
				nBestQueueFamilyIndex = nGraphicsQueueFamilyIndex;
			}
		}

		m_VkPhysicalDevice = vkBestDevice;
		m_nGraphicsQueueFamilyIndex = nBestQueueFamilyIndex;

		if (m_VkPhysicalDevice == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "No Vulkan device with graphics + present support was found.");
			return false;
		}

		VkPhysicalDeviceProperties deviceProperties = {};
		vkGetPhysicalDeviceProperties(m_VkPhysicalDevice, &deviceProperties);

		m_DeviceProperties.uApiVariant = VK_API_VERSION_VARIANT(deviceProperties.apiVersion);
		m_DeviceProperties.uApiMajor = VK_API_VERSION_MAJOR(deviceProperties.apiVersion);
		m_DeviceProperties.uApiMinor = VK_API_VERSION_MINOR(deviceProperties.apiVersion);
		m_DeviceProperties.uApiPatch = VK_API_VERSION_PATCH(deviceProperties.apiVersion);
		m_DeviceProperties.uVendorId = deviceProperties.vendorID;
		m_DeviceProperties.uDeviceId = deviceProperties.deviceID;
		m_DeviceProperties.sDeviceName = VspString(deviceProperties.deviceName);

		// The limits the engine's resources are sized against. The bindless
		// texture array's per-set capacity is the largest of the engine's three
		// capacities the device can actually hold, so it is read here rather than
		// assumed.
		m_DeviceProperties.uMaxPerStageSampledImages = deviceProperties.limits.maxPerStageDescriptorSampledImages;
		m_DeviceProperties.uMaxDescriptorSetSampledImages = deviceProperties.limits.maxDescriptorSetSampledImages;

		// ---- Bindless negotiation: Vulkan 1.3 + descriptor indexing ----
		// This engine has no Vulkan 1.2 fallback path, so any device that is
		// below 1.3 or lacks the bindless features is unsupported.
		VkPhysicalDeviceDescriptorIndexingFeatures indexingFeatures = {};
		indexingFeatures.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DESCRIPTOR_INDEXING_FEATURES;

		// Multiview is asked for in the same query: a render pass that addresses
		// several views at once is what multiview rendering IS, and enabling the
		// feature is part of creating the device.
		VkPhysicalDeviceMultiviewFeatures multiviewFeatures = {};
		multiviewFeatures.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MULTIVIEW_FEATURES;
		indexingFeatures.pNext = &multiviewFeatures;

		VkPhysicalDeviceFeatures2 features2 = {};
		features2.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_FEATURES_2;
		features2.pNext = &indexingFeatures;
		vkGetPhysicalDeviceFeatures2(m_VkPhysicalDevice, &features2);

		VkPhysicalDeviceMultiviewProperties multiviewProperties = {};
		multiviewProperties.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MULTIVIEW_PROPERTIES;

		VkPhysicalDeviceProperties2 properties2 = {};
		properties2.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_PROPERTIES_2;
		properties2.pNext = &multiviewProperties;
		vkGetPhysicalDeviceProperties2(m_VkPhysicalDevice, &properties2);

		m_DeviceProperties.bSupportsMultiview = (multiviewFeatures.multiview == VK_TRUE);
		m_DeviceProperties.uMaxMultiviewViewCount =
			(multiviewProperties.maxMultiviewViewCount > 0) ? multiviewProperties.maxMultiviewViewCount : 1u;

		const bool bIsVulkan13 = deviceProperties.apiVersion >= VK_API_VERSION_1_3;
		const bool bHasBindlessFeatures =
			indexingFeatures.descriptorBindingPartiallyBound == VK_TRUE &&
			indexingFeatures.runtimeDescriptorArray == VK_TRUE &&
			indexingFeatures.shaderSampledImageArrayNonUniformIndexing == VK_TRUE &&
			indexingFeatures.descriptorBindingVariableDescriptorCount == VK_TRUE;

		if (!bIsVulkan13)
		{
			m_DeviceProperties.eFeaturePath = VulkanFeaturePath::Unsupported;
			LOG_ERROR(kLogTag,
				"Unsupported device: this engine requires Vulkan 1.3 or higher (bindless only). Device '{}' reports Vulkan {}.{}.",
				m_DeviceProperties.sDeviceName,
				m_DeviceProperties.uApiMajor,
				m_DeviceProperties.uApiMinor);
			return false;
		}

		if (!bHasBindlessFeatures)
		{
			m_DeviceProperties.eFeaturePath = VulkanFeaturePath::Unsupported;
			LOG_ERROR(kLogTag,
				"Unsupported device: device '{}' is Vulkan 1.3 but lacks the bindless descriptor-indexing features "
				"(descriptorBindingPartiallyBound / runtimeDescriptorArray / shaderSampledImageArrayNonUniformIndexing / "
				"descriptorBindingVariableDescriptorCount).",
				m_DeviceProperties.sDeviceName);
			return false;
		}

		m_DeviceProperties.eFeaturePath = VulkanFeaturePath::Vulkan13Bindless;
		LOG_INFO(kLogTag,
			"Device '{}' (Vulkan {}.{}.{}) -> bindless path (Vulkan 1.3); {} sampled image(s) per stage and {} per set, multiview {} (up to {} view(s)).",
			m_DeviceProperties.sDeviceName,
			m_DeviceProperties.uApiMajor, m_DeviceProperties.uApiMinor, m_DeviceProperties.uApiPatch,
			m_DeviceProperties.uMaxPerStageSampledImages,
			m_DeviceProperties.uMaxDescriptorSetSampledImages,
			m_DeviceProperties.bSupportsMultiview ? "available" : "unavailable",
			m_DeviceProperties.bSupportsMultiview ? m_DeviceProperties.uMaxMultiviewViewCount : 1u);
		return true;
	}

	bool VulkanDevice::CreateLogicalDevice()
	{
		const float k_fQueuePriority = 1.0f;

		VkDeviceQueueCreateInfo queueCreateInfo = {};
		queueCreateInfo.sType = VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO;
		queueCreateInfo.queueFamilyIndex = m_nGraphicsQueueFamilyIndex;
		queueCreateInfo.queueCount = 1;
		queueCreateInfo.pQueuePriorities = &k_fQueuePriority;

		VkPhysicalDeviceFeatures deviceFeatures = {};

		// Bindless is the only supported path: the descriptor-indexing features
		// it relies on are always enabled (SelectPhysicalDevice already
		// verified the device provides them).
		VkPhysicalDeviceDescriptorIndexingFeatures indexingFeatures = {};
		indexingFeatures.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_DESCRIPTOR_INDEXING_FEATURES;
		indexingFeatures.descriptorBindingPartiallyBound = VK_TRUE;
		indexingFeatures.runtimeDescriptorArray = VK_TRUE;
		indexingFeatures.shaderSampledImageArrayNonUniformIndexing = VK_TRUE;
		// The bindless texture array is a VARIABLE-COUNT binding: the layout names
		// the 65535 ceiling and the allocation names the size of each set, which is
		// what this feature is.
		indexingFeatures.descriptorBindingVariableDescriptorCount = VK_TRUE;

		// Multiview is enabled whenever the device offers it, because it is what
		// a render pass with a view mask needs. A device that does not offer it
		// still runs every single-view pass; the renderer refuses a multiview
		// TARGET by name instead of creating a pass the device cannot execute.
		VkPhysicalDeviceMultiviewFeatures multiviewFeatures = {};
		multiviewFeatures.sType = VK_STRUCTURE_TYPE_PHYSICAL_DEVICE_MULTIVIEW_FEATURES;
		multiviewFeatures.multiview = (m_DeviceProperties.bSupportsMultiview ? VK_TRUE : VK_FALSE);
		indexingFeatures.pNext = &multiviewFeatures;

		const char* k_sDeviceExtensions[] = { VK_KHR_SWAPCHAIN_EXTENSION_NAME };

		VkDeviceCreateInfo createInfo = {};
		createInfo.sType = VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO;
		createInfo.queueCreateInfoCount = 1;
		createInfo.pQueueCreateInfos = &queueCreateInfo;
		createInfo.pEnabledFeatures = &deviceFeatures;
		createInfo.enabledExtensionCount = 1;
		createInfo.ppEnabledExtensionNames = k_sDeviceExtensions;
		createInfo.pNext = &indexingFeatures;

		const VkResult eResult = vkCreateDevice(m_VkPhysicalDevice, &createInfo, nullptr, &m_VkDevice);
		if (eResult != VK_SUCCESS || m_VkDevice == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "vkCreateDevice failed (VkResult {}).", static_cast<int32>(eResult));
			return false;
		}

		vkGetDeviceQueue(m_VkDevice, m_nGraphicsQueueFamilyIndex, 0, &m_VkGraphicsQueue);
		return true;
	}

	bool VulkanDevice::CreateCommandPool()
	{
		VkCommandPoolCreateInfo poolCreateInfo = {};
		poolCreateInfo.sType = VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO;
		poolCreateInfo.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT;
		poolCreateInfo.queueFamilyIndex = m_nGraphicsQueueFamilyIndex;

		const VkResult eResult = vkCreateCommandPool(m_VkDevice, &poolCreateInfo, nullptr, &m_VkCommandPool);
		if (eResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateCommandPool failed (VkResult {}).", static_cast<int32>(eResult));
			return false;
		}
		return true;
	}

	// -------------------------------------------------------------------------
	// Helpers
	// -------------------------------------------------------------------------

	VkShaderModule VulkanDevice::CreateShaderModule(const uint32* pSpirvCode, size_t nByteCount) const
	{
		VkShaderModuleCreateInfo moduleCreateInfo = {};
		moduleCreateInfo.sType = VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO;
		moduleCreateInfo.codeSize = nByteCount;
		moduleCreateInfo.pCode = pSpirvCode;

		VkShaderModule shaderModule = VK_NULL_HANDLE;
		const VkResult eResult = vkCreateShaderModule(m_VkDevice, &moduleCreateInfo, nullptr, &shaderModule);
		if (eResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateShaderModule failed (VkResult {}).", static_cast<int32>(eResult));
			return VK_NULL_HANDLE;
		}
		return shaderModule;
	}

	uint32 VulkanDevice::FindMemoryTypeIndex(uint32 uTypeFilter, VkMemoryPropertyFlags eProperties) const
	{
		VkPhysicalDeviceMemoryProperties memoryProperties = {};
		vkGetPhysicalDeviceMemoryProperties(m_VkPhysicalDevice, &memoryProperties);

		for (uint32 nTypeIndex = 0; nTypeIndex < memoryProperties.memoryTypeCount; ++nTypeIndex)
		{
			if ((uTypeFilter & (1u << nTypeIndex)) != 0 &&
				(memoryProperties.memoryTypes[nTypeIndex].propertyFlags & eProperties) == eProperties)
			{
				return nTypeIndex;
			}
		}
		return UINT32_MAX;
	}

	void VulkanDevice::AllocateBuffer(
		VkDeviceSize nByteSize,
		VkBufferUsageFlags eUsage,
		VkMemoryPropertyFlags eProperties,
		VkBuffer& outBuffer,
		VkDeviceMemory& outBufferMemory) const
	{
		outBuffer = VK_NULL_HANDLE;
		outBufferMemory = VK_NULL_HANDLE;

		VkBufferCreateInfo bufferCreateInfo = {};
		bufferCreateInfo.sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO;
		bufferCreateInfo.size = nByteSize;
		bufferCreateInfo.usage = eUsage;
		bufferCreateInfo.sharingMode = VK_SHARING_MODE_EXCLUSIVE;

		if (vkCreateBuffer(m_VkDevice, &bufferCreateInfo, nullptr, &outBuffer) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateBuffer failed (size {} bytes).", static_cast<uint64_t>(nByteSize));
			return;
		}

		VkMemoryRequirements memoryRequirements = {};
		vkGetBufferMemoryRequirements(m_VkDevice, outBuffer, &memoryRequirements);

		const uint32 nMemoryTypeIndex = FindMemoryTypeIndex(memoryRequirements.memoryTypeBits, eProperties);
		if (nMemoryTypeIndex == UINT32_MAX)
		{
			LOG_ERROR(kLogTag, "No suitable memory type for buffer allocation.");
			return;
		}

		VkMemoryAllocateInfo allocateInfo = {};
		allocateInfo.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
		allocateInfo.allocationSize = memoryRequirements.size;
		allocateInfo.memoryTypeIndex = nMemoryTypeIndex;

		if (vkAllocateMemory(m_VkDevice, &allocateInfo, nullptr, &outBufferMemory) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkAllocateMemory failed ({} bytes).", static_cast<uint64_t>(memoryRequirements.size));
			return;
		}

		vkBindBufferMemory(m_VkDevice, outBuffer, outBufferMemory, 0);
	}

	VkCommandBuffer VulkanDevice::BeginOneTimeCommandBuffer() const
	{
		VkCommandBufferAllocateInfo allocateInfo = {};
		allocateInfo.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO;
		allocateInfo.commandPool = m_VkCommandPool;
		allocateInfo.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY;
		allocateInfo.commandBufferCount = 1;

		VkCommandBuffer commandBuffer = VK_NULL_HANDLE;
		vkAllocateCommandBuffers(m_VkDevice, &allocateInfo, &commandBuffer);

		VkCommandBufferBeginInfo beginInfo = {};
		beginInfo.sType = VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO;
		beginInfo.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
		if (vkBeginCommandBuffer(commandBuffer, &beginInfo) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkBeginCommandBuffer failed.");
			return VK_NULL_HANDLE;
		}
		return commandBuffer;
	}

	bool VulkanDevice::EndOneTimeCommandBuffer(VkCommandBuffer commandBuffer) const
	{
		vkEndCommandBuffer(commandBuffer);

		VkSubmitInfo submitInfo = {};
		submitInfo.sType = VK_STRUCTURE_TYPE_SUBMIT_INFO;
		submitInfo.commandBufferCount = 1;
		submitInfo.pCommandBuffers = &commandBuffer;

		const VkResult eSubmitResult = vkQueueSubmit(m_VkGraphicsQueue, 1, &submitInfo, VK_NULL_HANDLE);
		vkQueueWaitIdle(m_VkGraphicsQueue);
		vkFreeCommandBuffers(m_VkDevice, m_VkCommandPool, 1, &commandBuffer);

		if (eSubmitResult != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "One-time command buffer submit failed (VkResult {}).", static_cast<int32>(eSubmitResult));
			return false;
		}
		return true;
	}
}
