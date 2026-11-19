#pragma once

#include <mutex>

#include <vulkan/vulkan.h>

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "RHI/GpuAllocator.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// VulkanGpuAllocator
	// -------------------------------------------------------------------------
	// The Vulkan implementation of RHI/GpuAllocator.h: it owns a small set of
	// VkDeviceMemory BLOCKS (one per memory type it had to use) and serves every
	// allocation out of a free list inside them, instead of calling
	// vkAllocateMemory once per buffer. VMA's "suballocation" idea, reduced to
	// what this engine uses:
	//
	//   * Allocate()      - find a fitting free range in an existing block whose
	//                       VkMemoryType matches the request, or grow a new block
	//                       (max(block size, request size)) and carve from it.
	//   * Free()          - returns the range to its block's free list, merging
	//                       it with its neighbours so a long-lived UI buffer
	//                       cannot fragment a block into unusable holes.
	//   * GetStats()      - reserved/allocated/peak bytes, block/allocation/free
	//                       region counts: the numbers that prove suballocation
	//                       is happening.
	//
	// The class also exposes the few Vulkan-side helpers the backend needs to
	// turn an allocation into a bound resource (BindBuffer, GetDeviceMemory,
	// GetOffset). Those are NOT part of IGpuAllocator: the RHI treats a handle as
	// an opaque memory range, while VulkanBuffer needs the VkDeviceMemory and
	// the offset to call vkBindBufferMemory.
	//
	// Lifetime: Initialize() after the logical device exists, Shutdown() before
	// it is destroyed - every resource bound to an allocation must be gone by
	// then. Every function logs its own errors and never throws.
	// -------------------------------------------------------------------------
	class VulkanGpuAllocator final : public IGpuAllocator
	{
	public:
		VulkanGpuAllocator() = default;
		~VulkanGpuAllocator() override;

		VulkanGpuAllocator(const VulkanGpuAllocator&) = delete;
		VulkanGpuAllocator& operator=(const VulkanGpuAllocator&) = delete;

		// -------- Lifetime --------
		bool Initialize(VkDevice vkDevice, VkPhysicalDevice vkPhysicalDevice);
		void Shutdown();
		bool IsInitialized() const;

		// -------- IGpuAllocator --------
		GpuAllocationHandle Allocate(const GpuAllocationDescriptor& descriptor) override;
		void Free(GpuAllocationHandle uAllocation) override;
		bool IsValid(GpuAllocationHandle uAllocation) const override;
		bool GetAllocationInfo(GpuAllocationHandle uAllocation, GpuAllocationInfo& outInfo) const override;
		void GetStats(GpuAllocatorStats& outStats) const override;
		void SetBlockByteSize(uint64 uBlockByteSize) override;
		uint64 GetBlockByteSize() const override;

		// The block-size POLICY (render.yaml rhi.gpuAllocator section): the size a
		// new block is requested with, the smallest a tuned block may be and the
		// largest one this allocator grows automatically. There is no built-in
		// number: a zero member leaves the allocator unable to grow blocks, which it
		// reports. Must be called before the first allocation.
		void SetBlockSizeLimits(
			VkDeviceSize nDefaultBlockByteSize,
			VkDeviceSize nMinimumBlockByteSize,
			VkDeviceSize nMaximumAutoBlockByteSize);

		// -------- Vulkan-side helpers (used by VulkanBuffer) --------
		// Allocates a range that satisfies a VkMemoryRequirements, which is what
		// makes the result bindable: the descriptor carries the requirement's
		// size, alignment and memory-type mask.
		GpuAllocationHandle AllocateForRequirements(
			const VkMemoryRequirements& memoryRequirements,
			VkMemoryPropertyFlags eProperties,
			GpuAllocationKind eKind);

		// vkBindBufferMemory() the buffer into the allocation's place in its
		// block. False when the allocation does not address a live range.
		bool BindBuffer(VkBuffer vkBuffer, GpuAllocationHandle uAllocation) const;

		// The VkDeviceMemory an allocation lives in (VK_NULL_HANDLE when the
		// handle is not live). The returned memory is shared by every allocation
		// of that block and owned by this allocator - callers never free it.
		VkDeviceMemory GetDeviceMemory(GpuAllocationHandle uAllocation) const;

		// Byte offset of a live allocation inside its block.
		VkDeviceSize GetOffset(GpuAllocationHandle uAllocation) const;

	private:
		// One range of a block that is free for reuse.
		struct FreeRegion
		{
			VkDeviceSize nOffset = 0;
			VkDeviceSize nByteSize = 0;
		};

		// One VkDeviceMemory of one memory type, carved into allocations.
		struct Block
		{
			VkDeviceMemory vkMemory = VK_NULL_HANDLE;
			uint32 uMemoryTypeIndex = 0;
			VkDeviceSize nByteSize = 0;
			VkDeviceSize nUsedBytes = 0;
			uint32 uLiveAllocationCount = 0;
			ArrayList<FreeRegion> FreeRegions;
		};

		// One live (or recycled) allocation. The handle encodes the slot index
		// and the slot's GENERATION, so a stale handle never addresses a newer
		// allocation that reused the slot.
		struct AllocationEntry
		{
			uint32 uGeneration = 0;
			bool bIsActive = false;
			uint32 uBlockIndex = 0;
			VkDeviceSize nOffset = 0;
			VkDeviceSize nByteSize = 0;
			uint32 uMemoryTypeIndex = 0;
			bool bIsHostVisible = false;
			bool bIsHostCoherent = false;
		};

		// -------- Internal helpers --------
		static GpuAllocationHandle MakeHandle(uint32 uIndex, uint32 uGeneration);
		bool DecodeHandle(GpuAllocationHandle uHandle, uint32& outIndex, uint32& outGeneration) const;

		bool FindMemoryTypeIndex(uint32 uMemoryTypeMask, VkMemoryPropertyFlags eProperties, uint32& outMemoryTypeIndex) const;

		// Creates a block of the given memory type large enough for nMinimumByteSize.
		// Returns its index, or UINT32_MAX on failure.
		uint32 CreateBlock(uint32 uMemoryTypeIndex, VkDeviceSize nMinimumByteSize);

		// First-fit carves nByteSize (aligned to nAlignment) out of the block;
		// false when the block has no fitting free range.
		bool CarveFromBlock(Block& block, VkDeviceSize nByteSize, VkDeviceSize nAlignment, VkDeviceSize& outOffset);

		// Adds a freed range to a block and merges it with adjacent free ranges.
		void ReleaseToBlock(Block& block, VkDeviceSize nOffset, VkDeviceSize nByteSize);

		// Returns the live allocation entry, or nullptr (caller holds m_Mutex).
		const AllocationEntry* FindAllocation(uint32 uIndex, uint32 uGeneration) const;
		const Block* FindBlock(uint32 uIndex) const;

		VkDevice m_vkDevice = VK_NULL_HANDLE;
		VkPhysicalDevice m_vkPhysicalDevice = VK_NULL_HANDLE;

		mutable std::mutex m_Mutex;

		// Block policy from the configuration; 0 until SetBlockSizeLimits ran.
		VkDeviceSize m_nBlockByteSize = 0;
		VkDeviceSize m_nMinimumBlockByteSize = 0;
		VkDeviceSize m_nMaximumAutoBlockByteSize = 0;

		// Where the next free slot of m_Allocations is looked for; slots below it
		// may still be recycled, so it is only a hint.
		uint32 m_uNextAllocationSlotHint = 0;

		// One-shot leak report, so a broken shutdown does not flood the log.
		bool m_bHasReportedLiveAllocationsAtShutdown = false;

		ArrayList<Block> m_Blocks;
		ArrayList<AllocationEntry> m_Allocations;

		GpuAllocatorStats m_Stats;
	};
}
