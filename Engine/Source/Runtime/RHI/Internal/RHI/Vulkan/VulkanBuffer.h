#pragma once

#include <vulkan/vulkan.h>

#include "Core/Core.h"
#include "RHI/GpuAllocator.h"

namespace Vsp
{
	class VulkanContext;
	class VulkanGpuAllocator;

	// -------------------------------------------------------------------------
	// VulkanBuffer
	// -------------------------------------------------------------------------
	// Functional unit owning one VkBuffer plus its bound device memory.
	// Allocate() creates buffer + memory with the requested usage and memory
	// properties; WriteData() maps the memory, copies the bytes and unmaps
	// (the buffer must be host-visible). Destroy() releases everything.
	// Every function logs its own errors through the Log module and never
	// throws.
	// -------------------------------------------------------------------------
	class VulkanBuffer
	{
	public:
		VulkanBuffer() = default;
		~VulkanBuffer();

		// A buffer owns its handles, so it moves but never copies; moving
		// leaves the source empty (Destroy() on it then does nothing).
		VulkanBuffer(const VulkanBuffer&) = delete;
		VulkanBuffer& operator=(const VulkanBuffer&) = delete;
		VulkanBuffer(VulkanBuffer&& Other) noexcept;
		VulkanBuffer& operator=(VulkanBuffer&& Other) noexcept;

		// Creates the buffer and its device memory. Returns false on failure.
		bool Allocate(
			const VulkanContext& context,
			VkDeviceSize nByteSize,
			VkBufferUsageFlags eUsage,
			VkMemoryPropertyFlags eProperties);

		// Creates the buffer and binds it into a SUBALLOCATED range of the GPU
		// allocator (the block-owned path): the buffer's VkDeviceMemory is shared
		// with every other pooled buffer of the same memory type, and the
		// allocation is returned to the allocator by Destroy() (or the pooled
		// Destroy overload). Returns false on failure; on failure the temporary
		// VkBuffer is released and nothing is left bound to the allocator.
		bool AllocatePooled(
			const VulkanContext& context,
			VulkanGpuAllocator& allocator,
			VkDeviceSize nByteSize,
			VkBufferUsageFlags eUsage,
			VkMemoryPropertyFlags eProperties);

		// Maps, copies nByteCount bytes to nByteOffset and unmaps. Fails when
		// the buffer is not host-visible or the range exceeds the allocation.
		bool WriteData(
			const VulkanContext& context,
			VkDeviceSize nByteOffset,
			const void* pData,
			VkDeviceSize nByteCount);

		void Destroy(const VulkanContext& context);

		bool IsValid() const { return m_VkBuffer != VK_NULL_HANDLE; }
		VkBuffer GetBuffer() const { return m_VkBuffer; }
		VkDeviceMemory GetDeviceMemory() const { return m_VkDeviceMemory; }
		VkDeviceSize GetByteSize() const { return m_nByteSize; }

	private:
		VkBuffer m_VkBuffer = VK_NULL_HANDLE;
		VkDeviceMemory m_VkDeviceMemory = VK_NULL_HANDLE;
		VkDeviceSize m_nByteSize = 0;

		// Set when the buffer's memory came from the GPU allocator instead of a
		// dedicated vkAllocateMemory. m_nMemoryOffset is where the buffer starts
		// inside that shared VkDeviceMemory.
		VulkanGpuAllocator* m_pPooledAllocator = nullptr;
		GpuAllocationHandle m_uGpuAllocation = k_nInvalidGpuAllocation;
		VkDeviceSize m_nMemoryOffset = 0;
	};
}
