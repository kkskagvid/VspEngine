#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Logging/Log.h"
#include "RHI/Vulkan/VulkanBuffer.h"
#include "RHI/Vulkan/VulkanGpuAllocator.h"
#include "RHI/Vulkan/VulkanRHI.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanBuffer";

	VulkanBuffer::~VulkanBuffer()
	{
		// The context outlives the buffer in every use of this unit; if the
		// buffer is still alive past its context the handles are already
		// invalid and nothing can be destroyed here safely. Destroy() is the
		// explicit teardown path.
	}

	VulkanBuffer::VulkanBuffer(VulkanBuffer&& Other) noexcept
		: m_VkBuffer(Other.m_VkBuffer)
		, m_VkDeviceMemory(Other.m_VkDeviceMemory)
		, m_nByteSize(Other.m_nByteSize)
		, m_pPooledAllocator(Other.m_pPooledAllocator)
		, m_uGpuAllocation(Other.m_uGpuAllocation)
		, m_nMemoryOffset(Other.m_nMemoryOffset)
	{
		Other.m_VkBuffer = VK_NULL_HANDLE;
		Other.m_VkDeviceMemory = VK_NULL_HANDLE;
		Other.m_nByteSize = 0;
		Other.m_pPooledAllocator = nullptr;
		Other.m_uGpuAllocation = k_nInvalidGpuAllocation;
		Other.m_nMemoryOffset = 0;
	}

	VulkanBuffer& VulkanBuffer::operator=(VulkanBuffer&& Other) noexcept
	{
		if (this != &Other)
		{
			m_VkBuffer = Other.m_VkBuffer;
			m_VkDeviceMemory = Other.m_VkDeviceMemory;
			m_nByteSize = Other.m_nByteSize;
			m_pPooledAllocator = Other.m_pPooledAllocator;
			m_uGpuAllocation = Other.m_uGpuAllocation;
			m_nMemoryOffset = Other.m_nMemoryOffset;

			Other.m_VkBuffer = VK_NULL_HANDLE;
			Other.m_VkDeviceMemory = VK_NULL_HANDLE;
			Other.m_nByteSize = 0;
			Other.m_pPooledAllocator = nullptr;
			Other.m_uGpuAllocation = k_nInvalidGpuAllocation;
			Other.m_nMemoryOffset = 0;
		}
		return *this;
	}

	bool VulkanBuffer::Allocate(
		const VulkanContext& context,
		VkDeviceSize nByteSize,
		VkBufferUsageFlags eUsage,
		VkMemoryPropertyFlags eProperties)
	{
		if (IsValid())
		{
			LOG_ERROR(kLogTag, "VulkanBuffer is already allocated.");
			return false;
		}

		VkBuffer buffer = VK_NULL_HANDLE;
		VkDeviceMemory bufferMemory = VK_NULL_HANDLE;
		context.AllocateBuffer(nByteSize, eUsage, eProperties, buffer, bufferMemory);
		if (buffer == VK_NULL_HANDLE)
		{
			return false;
		}

		m_VkBuffer = buffer;
		m_VkDeviceMemory = bufferMemory;
		m_nByteSize = nByteSize;
		return true;
	}

	bool VulkanBuffer::AllocatePooled(
		const VulkanContext& context,
		VulkanGpuAllocator& allocator,
		VkDeviceSize nByteSize,
		VkBufferUsageFlags eUsage,
		VkMemoryPropertyFlags eProperties)
	{
		if (IsValid())
		{
			LOG_ERROR(kLogTag, "VulkanBuffer is already allocated.");
			return false;
		}
		if (nByteSize == 0)
		{
			LOG_ERROR(kLogTag, "A pooled buffer cannot be zero bytes.");
			return false;
		}

		// The VkBuffer is created first: its memory requirements (size, alignment
		// and the set of legal memory types) are what the allocator has to
		// satisfy, and offset binding requires both the alignment and a memory
		// type the buffer accepts.
		VkBufferCreateInfo bufferCreateInfo = {};
		bufferCreateInfo.sType = VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO;
		bufferCreateInfo.size = nByteSize;
		bufferCreateInfo.usage = eUsage;
		bufferCreateInfo.sharingMode = VK_SHARING_MODE_EXCLUSIVE;

		VkBuffer buffer = VK_NULL_HANDLE;
		if (vkCreateBuffer(context.GetDevice(), &bufferCreateInfo, nullptr, &buffer) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkCreateBuffer failed for a pooled {} byte buffer.", static_cast<uint64>(nByteSize));
			return false;
		}

		VkMemoryRequirements memoryRequirements = {};
		vkGetBufferMemoryRequirements(context.GetDevice(), buffer, &memoryRequirements);

		const GpuAllocationHandle uAllocation = allocator.AllocateForRequirements(
			memoryRequirements, eProperties, GpuAllocationKind::Buffer);
		if (uAllocation == k_nInvalidGpuAllocation)
		{
			// The allocator has logged why; the temporary buffer is no longer
			// useful.
			vkDestroyBuffer(context.GetDevice(), buffer, nullptr);
			return false;
		}

		if (!allocator.BindBuffer(buffer, uAllocation))
		{
			allocator.Free(uAllocation);
			vkDestroyBuffer(context.GetDevice(), buffer, nullptr);
			return false;
		}

		m_VkBuffer = buffer;
		m_VkDeviceMemory = allocator.GetDeviceMemory(uAllocation);
		m_nByteSize = nByteSize;
		m_pPooledAllocator = &allocator;
		m_uGpuAllocation = uAllocation;
		m_nMemoryOffset = allocator.GetOffset(uAllocation);
		return true;
	}

	bool VulkanBuffer::WriteData(
		const VulkanContext& context,
		VkDeviceSize nByteOffset,
		const void* pData,
		VkDeviceSize nByteCount)
	{
		if (!IsValid())
		{
			LOG_ERROR(kLogTag, "Cannot write to an unallocated buffer.");
			return false;
		}
		if (pData == nullptr || nByteCount == 0 || nByteOffset + nByteCount > m_nByteSize)
		{
			LOG_ERROR(kLogTag, "Invalid data range for buffer write.");
			return false;
		}

		if (m_pPooledAllocator != nullptr)
		{
			// A pooled buffer's memory is a range of a block shared with other
			// buffers, so it has to be written at its offset inside that block.
			// The block is mapped whole (the range mapping alignment of a shared
			// block is the driver's business, the whole-memory mapping is not).
			void* pMappedBlock = nullptr;
			if (vkMapMemory(context.GetDevice(), m_VkDeviceMemory, 0, VK_WHOLE_SIZE, 0, &pMappedBlock) != VK_SUCCESS)
			{
				LOG_ERROR(kLogTag, "vkMapMemory failed for a pooled buffer's block.");
				return false;
			}

			uint8_t* pDestination = static_cast<uint8_t*>(pMappedBlock) + m_nMemoryOffset + nByteOffset;
			memcpy(pDestination, pData, static_cast<size_t>(nByteCount));
			vkUnmapMemory(context.GetDevice(), m_VkDeviceMemory);
			return true;
		}

		void* pMappedData = nullptr;
		if (vkMapMemory(context.GetDevice(), m_VkDeviceMemory, nByteOffset, nByteCount, 0, &pMappedData) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkMapMemory failed.");
			return false;
		}

		memcpy(pMappedData, pData, static_cast<size_t>(nByteCount));
		vkUnmapMemory(context.GetDevice(), m_VkDeviceMemory);
		return true;
	}

	void VulkanBuffer::Destroy(const VulkanContext& context)
	{
		if (m_VkBuffer == VK_NULL_HANDLE)
		{
			return;
		}

		if (m_pPooledAllocator != nullptr && m_uGpuAllocation != k_nInvalidGpuAllocation)
		{
			// The buffer is unbound by its destruction; the memory itself belongs
			// to the allocator's block and is returned as a range.
			vkDestroyBuffer(context.GetDevice(), m_VkBuffer, nullptr);
			m_pPooledAllocator->Free(m_uGpuAllocation);
			m_pPooledAllocator = nullptr;
			m_uGpuAllocation = k_nInvalidGpuAllocation;
			m_nMemoryOffset = 0;
			m_VkBuffer = VK_NULL_HANDLE;
			m_VkDeviceMemory = VK_NULL_HANDLE;
			m_nByteSize = 0;
			return;
		}

		if (m_VkDeviceMemory != VK_NULL_HANDLE)
		{
			vkDestroyBuffer(context.GetDevice(), m_VkBuffer, nullptr);
			vkFreeMemory(context.GetDevice(), m_VkDeviceMemory, nullptr);
			m_VkBuffer = VK_NULL_HANDLE;
			m_VkDeviceMemory = VK_NULL_HANDLE;
			m_nByteSize = 0;
		}
	}
}
