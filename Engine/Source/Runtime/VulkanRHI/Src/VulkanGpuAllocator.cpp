#include "Core/RuntimePCH.h"

#include <algorithm>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"
#include "VulkanRHI/VulkanGpuAllocator.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "VulkanGpuAllocator";

	// Rounds nValue up to the next multiple of nAlignment (nAlignment 0 and 1
	// both mean "no alignment").
	static VkDeviceSize AlignUp(VkDeviceSize nValue, VkDeviceSize nAlignment)
	{
		if (nAlignment <= 1)
		{
			return nValue;
		}
		const VkDeviceSize nRemainder = nValue % nAlignment;
		return (nRemainder == 0) ? nValue : (nValue + (nAlignment - nRemainder));
	}

	VulkanGpuAllocator::~VulkanGpuAllocator()
	{
		Shutdown();
	}

	// -------------------------------------------------------------------------
	// Lifetime
	// -------------------------------------------------------------------------

	bool VulkanGpuAllocator::Initialize(VkDevice vkDevice, VkPhysicalDevice vkPhysicalDevice)
	{
		if (IsInitialized())
		{
			LOG_ERROR(kLogTag, "The GPU allocator is already initialized.");
			return false;
		}
		if (vkDevice == VK_NULL_HANDLE || vkPhysicalDevice == VK_NULL_HANDLE)
		{
			VSP_RETURN_EMPTY(false, kLogTag, "Initialize: the device or physical device is null.");
		}

		m_vkDevice = vkDevice;
		m_vkPhysicalDevice = vkPhysicalDevice;
		m_Stats = GpuAllocatorStats();

		// The block policy is configuration (render.yaml rhi.gpuAllocator); the
		// device sets it with SetBlockSizeLimits() before the first allocation. A
		// run that never sets it logs the refusal at the first block instead of
		// growing one with a number nobody configured.
		LOG_INFO(kLogTag, "GPU allocator ready; block policy comes from render.yaml.");
		return true;
	}

	void VulkanGpuAllocator::Shutdown()
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		if (!IsInitialized())
		{
			return;
		}

		uint32 uLiveAllocationCount = 0;
		for (size_t nAllocationIndex = 0; nAllocationIndex < m_Allocations.GetSize(); ++nAllocationIndex)
		{
			if (m_Allocations[nAllocationIndex].bIsActive)
			{
				++uLiveAllocationCount;
			}
		}

		// Every block is released here. A live allocation at this point is a
		// resource the caller forgot to destroy; it is reported once instead of
		// silently leaking.
		if (uLiveAllocationCount > 0 && !m_bHasReportedLiveAllocationsAtShutdown)
		{
			m_bHasReportedLiveAllocationsAtShutdown = true;
			LOG_WARNING(kLogTag,
				"Shutdown: {} GPU allocation(s) are still live; their memory is released with the device.",
				uLiveAllocationCount);
		}

		for (size_t nBlockIndex = 0; nBlockIndex < m_Blocks.GetSize(); ++nBlockIndex)
		{
			Block& block = m_Blocks[nBlockIndex];
			if (block.vkMemory != VK_NULL_HANDLE && m_vkDevice != VK_NULL_HANDLE)
			{
				vkFreeMemory(m_vkDevice, block.vkMemory, nullptr);
				block.vkMemory = VK_NULL_HANDLE;
			}
		}

		m_Blocks.Clear();
		m_Allocations.Clear();
		m_uNextAllocationSlotHint = 0;
		m_Stats = GpuAllocatorStats();
		m_vkDevice = VK_NULL_HANDLE;
		m_vkPhysicalDevice = VK_NULL_HANDLE;
	}

	bool VulkanGpuAllocator::IsInitialized() const
	{
		return m_vkDevice != VK_NULL_HANDLE && m_vkPhysicalDevice != VK_NULL_HANDLE;
	}

	// -------------------------------------------------------------------------
	// Handles
	// -------------------------------------------------------------------------
	// A handle is (generation << 32) | (slot index + 1): the generation makes a
	// stale handle fail instead of addressing a newer allocation that reused
	// the slot, and the +1 keeps 0 meaning "invalid".
	// -------------------------------------------------------------------------

	GpuAllocationHandle VulkanGpuAllocator::MakeHandle(uint32 uIndex, uint32 uGeneration)
	{
		return (static_cast<GpuAllocationHandle>(uGeneration) << 32)
			| static_cast<GpuAllocationHandle>(uIndex + 1u);
	}

	bool VulkanGpuAllocator::DecodeHandle(GpuAllocationHandle uHandle, uint32& outIndex, uint32& outGeneration) const
	{
		if (uHandle == k_nInvalidGpuAllocation)
		{
			return false;
		}

		const uint32 uRawIndex = static_cast<uint32>(uHandle & 0xFFFFFFFFull);
		const uint32 uGeneration = static_cast<uint32>(uHandle >> 32);
		if (uRawIndex == 0 || uGeneration == 0)
		{
			return false;
		}

		outIndex = uRawIndex - 1u;
		outGeneration = uGeneration;
		return true;
	}

	const VulkanGpuAllocator::AllocationEntry* VulkanGpuAllocator::FindAllocation(uint32 uIndex, uint32 uGeneration) const
	{
		if (uIndex >= m_Allocations.GetSize())
		{
			return nullptr;
		}

		const AllocationEntry& entry = m_Allocations[uIndex];
		if (!entry.bIsActive || entry.uGeneration != uGeneration)
		{
			return nullptr;
		}
		return &entry;
	}

	const VulkanGpuAllocator::Block* VulkanGpuAllocator::FindBlock(uint32 uIndex) const
	{
		return (uIndex < m_Blocks.GetSize()) ? &m_Blocks[uIndex] : nullptr;
	}

	// -------------------------------------------------------------------------
	// Memory types, blocks and free ranges
	// -------------------------------------------------------------------------

	bool VulkanGpuAllocator::FindMemoryTypeIndex(uint32 uMemoryTypeMask, VkMemoryPropertyFlags eProperties, uint32& outMemoryTypeIndex) const
	{
		VkPhysicalDeviceMemoryProperties memoryProperties = {};
		vkGetPhysicalDeviceMemoryProperties(m_vkPhysicalDevice, &memoryProperties);

		for (uint32 uTypeIndex = 0; uTypeIndex < memoryProperties.memoryTypeCount; ++uTypeIndex)
		{
			if ((uMemoryTypeMask & (1u << uTypeIndex)) == 0)
			{
				continue;
			}
			if ((memoryProperties.memoryTypes[uTypeIndex].propertyFlags & eProperties) == eProperties)
			{
				outMemoryTypeIndex = uTypeIndex;
				return true;
			}
		}
		return false;
	}

	uint32 VulkanGpuAllocator::CreateBlock(uint32 uMemoryTypeIndex, VkDeviceSize nMinimumByteSize)
	{
		if (m_nBlockByteSize == 0 || m_nMaximumAutoBlockByteSize == 0)
		{
			LOG_ERROR(kLogTag,
				"No block-size policy was configured (render.yaml rhi.gpuAllocator); a {} byte allocation cannot be served.",
				static_cast<uint64>(nMinimumByteSize));
			return UINT32_MAX;
		}

		VkDeviceSize nBlockByteSize = std::max<VkDeviceSize>(m_nBlockByteSize, nMinimumByteSize);
		// A single huge request beyond the auto-grown ceiling still gets exactly
		// the block it needs; the ceiling only bounds the blocks this allocator
		// grows for many small allocations.
		if (nBlockByteSize > m_nMaximumAutoBlockByteSize && nMinimumByteSize <= m_nMaximumAutoBlockByteSize)
		{
			nBlockByteSize = m_nMaximumAutoBlockByteSize;
		}

		VkMemoryAllocateInfo allocateInfo = {};
		allocateInfo.sType = VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO;
		allocateInfo.allocationSize = nBlockByteSize;
		allocateInfo.memoryTypeIndex = uMemoryTypeIndex;

		VkDeviceMemory vkMemory = VK_NULL_HANDLE;
		if (vkAllocateMemory(m_vkDevice, &allocateInfo, nullptr, &vkMemory) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkAllocateMemory failed for a {} byte block (memory type {}).",
				static_cast<uint64>(nBlockByteSize), uMemoryTypeIndex);
			return UINT32_MAX;
		}

		Block block;
		block.vkMemory = vkMemory;
		block.uMemoryTypeIndex = uMemoryTypeIndex;
		block.nByteSize = nBlockByteSize;

		FreeRegion wholeBlock;
		wholeBlock.nOffset = 0;
		wholeBlock.nByteSize = nBlockByteSize;
		block.FreeRegions.Add(wholeBlock);

		m_Blocks.Add(std::move(block));
		return static_cast<uint32>(m_Blocks.GetSize() - 1u);
	}

	bool VulkanGpuAllocator::CarveFromBlock(Block& block, VkDeviceSize nByteSize, VkDeviceSize nAlignment, VkDeviceSize& outOffset)
	{
		for (size_t nRegionIndex = 0; nRegionIndex < block.FreeRegions.GetSize(); ++nRegionIndex)
		{
			FreeRegion& region = block.FreeRegions[nRegionIndex];
			if (region.nByteSize == 0)
			{
				continue;
			}

			const VkDeviceSize nAlignedOffset = AlignUp(region.nOffset, nAlignment);
			const VkDeviceSize nPadding = nAlignedOffset - region.nOffset;
			if (nPadding > region.nByteSize)
			{
				continue;
			}
			if (nByteSize > region.nByteSize - nPadding)
			{
				continue;
			}

			const VkDeviceSize nRegionEnd = region.nOffset + region.nByteSize;
			const VkDeviceSize nSuffixOffset = nAlignedOffset + nByteSize;
			const VkDeviceSize nSuffixByteSize = (nRegionEnd > nSuffixOffset) ? (nRegionEnd - nSuffixOffset) : 0;

			if (nPadding > 0)
			{
				// Keep the alignment padding as a (smaller) free range and append
				// the suffix as another: the list is a first-fit list, not a
				// sorted one, so appending needs no insertion.
				region.nByteSize = nPadding;
				if (nSuffixByteSize > 0)
				{
					FreeRegion suffix;
					suffix.nOffset = nSuffixOffset;
					suffix.nByteSize = nSuffixByteSize;
					block.FreeRegions.Add(suffix);
				}
			}
			else if (nSuffixByteSize > 0)
			{
				region.nOffset = nSuffixOffset;
				region.nByteSize = nSuffixByteSize;
			}
			else
			{
				block.FreeRegions.RemoveAt(nRegionIndex);
			}

			outOffset = nAlignedOffset;
			block.nUsedBytes += nByteSize;
			return true;
		}
		return false;
	}

	void VulkanGpuAllocator::ReleaseToBlock(Block& block, VkDeviceSize nOffset, VkDeviceSize nByteSize)
	{
		if (nByteSize == 0)
		{
			return;
		}

		FreeRegion released;
		released.nOffset = nOffset;
		released.nByteSize = nByteSize;
		block.FreeRegions.Add(released);

		// Merge every pair of adjacent ranges until nothing merges. The list
		// stays tiny (a handle's worth of holes per block), so the quadratic
		// scan is cheaper than keeping a sorted structure for it.
		bool bHasMerged = true;
		while (bHasMerged)
		{
			bHasMerged = false;
			for (size_t nFirstIndex = 0; nFirstIndex < block.FreeRegions.GetSize() && !bHasMerged; ++nFirstIndex)
			{
				for (size_t nSecondIndex = nFirstIndex + 1; nSecondIndex < block.FreeRegions.GetSize(); ++nSecondIndex)
				{
					FreeRegion& first = block.FreeRegions[nFirstIndex];
					FreeRegion& second = block.FreeRegions[nSecondIndex];
					if (first.nOffset + first.nByteSize == second.nOffset)
					{
						first.nByteSize += second.nByteSize;
						block.FreeRegions.RemoveAt(nSecondIndex);
						bHasMerged = true;
						break;
					}
					if (second.nOffset + second.nByteSize == first.nOffset)
					{
						second.nByteSize += first.nByteSize;
						block.FreeRegions.RemoveAt(nFirstIndex);
						bHasMerged = true;
						break;
					}
				}
			}
		}
	}

	// -------------------------------------------------------------------------
	// IGpuAllocator
	// -------------------------------------------------------------------------

	GpuAllocationHandle VulkanGpuAllocator::Allocate(const GpuAllocationDescriptor& descriptor)
	{
		if (!IsInitialized())
		{
			LOG_ERROR(kLogTag, "Allocate: the GPU allocator is not initialized.");
			return k_nInvalidGpuAllocation;
		}
		if (descriptor.uByteSize == 0)
		{
			LOG_ERROR(kLogTag, "Allocate: a zero-byte GPU allocation was requested.");
			return k_nInvalidGpuAllocation;
		}

		VkMemoryPropertyFlags eProperties = VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT;
		switch (descriptor.eMemoryDomain)
		{
		case GpuMemoryDomain::HostVisible:
			eProperties = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT;
			break;
		case GpuMemoryDomain::HostVisibleCoherent:
			eProperties = VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
			break;
		case GpuMemoryDomain::DeviceLocal:
		default:
			eProperties = VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT;
			break;
		}

		const VkDeviceSize nAlignment = (descriptor.uAlignment == 0) ? 1 : static_cast<VkDeviceSize>(descriptor.uAlignment);
		const VkDeviceSize nByteSize = static_cast<VkDeviceSize>(descriptor.uByteSize);

		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uMemoryTypeIndex = 0;
		if (!FindMemoryTypeIndex(descriptor.uMemoryTypeMask, eProperties, uMemoryTypeIndex))
		{
			LOG_ERROR(kLogTag,
				"Allocate: no memory type matches the request ({} byte(s), mask 0x{:08X}, properties 0x{:08X}).",
				descriptor.uByteSize, descriptor.uMemoryTypeMask, static_cast<uint32>(eProperties));
			return k_nInvalidGpuAllocation;
		}

		// 1. A block of the wanted memory type that already has a fitting hole.
		uint32 uBlockIndex = UINT32_MAX;
		VkDeviceSize nOffset = 0;
		for (size_t nCandidateIndex = 0; nCandidateIndex < m_Blocks.GetSize(); ++nCandidateIndex)
		{
			Block& candidate = m_Blocks[nCandidateIndex];
			if (candidate.uMemoryTypeIndex != uMemoryTypeIndex)
			{
				continue;
			}
			if (CarveFromBlock(candidate, nByteSize, nAlignment, nOffset))
			{
				uBlockIndex = static_cast<uint32>(nCandidateIndex);
				break;
			}
		}

		// 2. No hole large enough: grow a block that certainly fits this request.
		if (uBlockIndex == UINT32_MAX)
		{
			const uint32 uNewBlockIndex = CreateBlock(uMemoryTypeIndex, nByteSize + nAlignment);
			if (uNewBlockIndex == UINT32_MAX)
			{
				return k_nInvalidGpuAllocation;
			}
			Block& newBlock = m_Blocks[uNewBlockIndex];
			if (!CarveFromBlock(newBlock, nByteSize, nAlignment, nOffset))
			{
				LOG_ERROR(kLogTag, "Allocate: a freshly created block could not satisfy a {} byte allocation.", descriptor.uByteSize);
				return k_nInvalidGpuAllocation;
			}
			uBlockIndex = uNewBlockIndex;
		}

		// 3. Record the allocation in a recycled or a fresh slot.
		uint32 uAllocationIndex = UINT32_MAX;
		for (uint32 nSlotIndex = m_uNextAllocationSlotHint; nSlotIndex < m_Allocations.GetSize(); ++nSlotIndex)
		{
			if (!m_Allocations[nSlotIndex].bIsActive)
			{
				uAllocationIndex = nSlotIndex;
				break;
			}
		}
		if (uAllocationIndex == UINT32_MAX)
		{
			uAllocationIndex = static_cast<uint32>(m_Allocations.GetSize());
			AllocationEntry newEntry;
			m_Allocations.Add(newEntry);
		}

		AllocationEntry& allocation = m_Allocations[uAllocationIndex];
		++allocation.uGeneration;
		if (allocation.uGeneration == 0)
		{
			allocation.uGeneration = 1;
		}
		allocation.bIsActive = true;
		allocation.uBlockIndex = uBlockIndex;
		allocation.nOffset = nOffset;
		allocation.nByteSize = nByteSize;
		allocation.uMemoryTypeIndex = uMemoryTypeIndex;
		allocation.bIsHostVisible = (eProperties & VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT) != 0;
		allocation.bIsHostCoherent = (eProperties & VK_MEMORY_PROPERTY_HOST_COHERENT_BIT) != 0;

		// Slot hint: the next search may start here, but recycled slots below
		// are still found by the next allocation's full scan.
		m_uNextAllocationSlotHint = uAllocationIndex;

		Block& owningBlock = m_Blocks[uBlockIndex];
		++owningBlock.uLiveAllocationCount;

		m_Stats.uTotalAllocatedBytes += nByteSize;
		if (m_Stats.uTotalAllocatedBytes > m_Stats.uPeakAllocatedBytes)
		{
			m_Stats.uPeakAllocatedBytes = m_Stats.uTotalAllocatedBytes;
		}
		++m_Stats.uLiveAllocationCount;
		++m_Stats.uTotalAllocationCount;

		return MakeHandle(uAllocationIndex, allocation.uGeneration);
	}

	void VulkanGpuAllocator::Free(GpuAllocationHandle uAllocation)
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			return;
		}

		AllocationEntry* pAllocation = nullptr;
		if (uAllocationIndex < m_Allocations.GetSize())
		{
			AllocationEntry& candidate = m_Allocations[uAllocationIndex];
			if (candidate.bIsActive && candidate.uGeneration == uGeneration)
			{
				pAllocation = &candidate;
			}
		}
		if (pAllocation == nullptr)
		{
			// A stale or unknown handle: freeing it is a caller bug, but it is
			// not fatal and the allocator's state must stay consistent.
			return;
		}

		if (pAllocation->uBlockIndex < m_Blocks.GetSize())
		{
			Block& block = m_Blocks[pAllocation->uBlockIndex];
			ReleaseToBlock(block, pAllocation->nOffset, pAllocation->nByteSize);
			block.nUsedBytes = (block.nUsedBytes >= pAllocation->nByteSize)
				? (block.nUsedBytes - pAllocation->nByteSize)
				: 0;
			if (block.uLiveAllocationCount > 0)
			{
				--block.uLiveAllocationCount;
			}
		}

		m_Stats.uTotalAllocatedBytes = (m_Stats.uTotalAllocatedBytes >= pAllocation->nByteSize)
			? (m_Stats.uTotalAllocatedBytes - pAllocation->nByteSize)
			: 0;
		if (m_Stats.uLiveAllocationCount > 0)
		{
			--m_Stats.uLiveAllocationCount;
		}
		++m_Stats.uTotalFreeCount;

		pAllocation->bIsActive = false;
		// Invalidate the handle immediately; the slot may be reused later.
		++pAllocation->uGeneration;
		if (pAllocation->uGeneration == 0)
		{
			pAllocation->uGeneration = 1;
		}

		if (m_uNextAllocationSlotHint > uAllocationIndex)
		{
			m_uNextAllocationSlotHint = uAllocationIndex;
		}
	}

	bool VulkanGpuAllocator::IsValid(GpuAllocationHandle uAllocation) const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);
		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			return false;
		}
		return FindAllocation(uAllocationIndex, uGeneration) != nullptr;
	}

	bool VulkanGpuAllocator::GetAllocationInfo(GpuAllocationHandle uAllocation, GpuAllocationInfo& outInfo) const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			return false;
		}
		const AllocationEntry* pAllocation = FindAllocation(uAllocationIndex, uGeneration);
		if (pAllocation == nullptr)
		{
			return false;
		}
		const Block* pBlock = FindBlock(pAllocation->uBlockIndex);
		if (pBlock == nullptr)
		{
			return false;
		}

		outInfo = GpuAllocationInfo();
		outInfo.uByteSize = pAllocation->nByteSize;
		outInfo.uOffsetInBlock = pAllocation->nOffset;
		outInfo.uBlockByteSize = pBlock->nByteSize;
		outInfo.uMemoryTypeIndex = pAllocation->uMemoryTypeIndex;
		outInfo.bIsHostVisible = pAllocation->bIsHostVisible;
		outInfo.bIsHostCoherent = pAllocation->bIsHostCoherent;
		return true;
	}

	void VulkanGpuAllocator::GetStats(GpuAllocatorStats& outStats) const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		outStats = m_Stats;
		outStats.uBlockCount = static_cast<uint32>(m_Blocks.GetSize());
		outStats.uFreeRegionCount = 0;
		outStats.uTotalReservedBytes = 0;
		for (size_t nBlockIndex = 0; nBlockIndex < m_Blocks.GetSize(); ++nBlockIndex)
		{
			const Block& block = m_Blocks[nBlockIndex];
			outStats.uTotalReservedBytes += block.nByteSize;
			outStats.uFreeRegionCount += static_cast<uint32>(block.FreeRegions.GetSize());
		}
	}

	void VulkanGpuAllocator::SetBlockSizeLimits(
		VkDeviceSize nDefaultBlockByteSize,
		VkDeviceSize nMinimumBlockByteSize,
		VkDeviceSize nMaximumAutoBlockByteSize)
	{
		std::lock_guard<std::mutex> lock(m_Mutex);
		m_nBlockByteSize = nDefaultBlockByteSize;
		m_nMinimumBlockByteSize = nMinimumBlockByteSize;
		m_nMaximumAutoBlockByteSize = nMaximumAutoBlockByteSize;

		if (m_nBlockByteSize == 0 || m_nMinimumBlockByteSize == 0 || m_nMaximumAutoBlockByteSize == 0)
		{
			LOG_ERROR(kLogTag,
				"The GPU allocator's block-size policy is incomplete (render.yaml rhi.gpuAllocator: default {}, minimum {}, maximum {}); "
				"no block can be grown.",
				static_cast<uint64>(m_nBlockByteSize), static_cast<uint64>(m_nMinimumBlockByteSize),
				static_cast<uint64>(m_nMaximumAutoBlockByteSize));
			return;
		}
		if (m_nBlockByteSize < m_nMinimumBlockByteSize || m_nBlockByteSize > m_nMaximumAutoBlockByteSize)
		{
			LOG_ERROR(kLogTag,
				"The GPU allocator's default block size ({}) is outside its configured [{}, {}] range; the range is used.",
				static_cast<uint64>(m_nBlockByteSize), static_cast<uint64>(m_nMinimumBlockByteSize),
				static_cast<uint64>(m_nMaximumAutoBlockByteSize));
			m_nBlockByteSize = std::clamp<VkDeviceSize>(
				m_nBlockByteSize, m_nMinimumBlockByteSize, m_nMaximumAutoBlockByteSize);
		}

		LOG_INFO(kLogTag, "GPU allocator block policy: {} KiB default, [{} KiB, {} KiB] range.",
			static_cast<uint64>(m_nBlockByteSize / 1024u),
			static_cast<uint64>(m_nMinimumBlockByteSize / 1024u),
			static_cast<uint64>(m_nMaximumAutoBlockByteSize / 1024u));
	}

	void VulkanGpuAllocator::SetBlockByteSize(uint64 uBlockByteSize)
	{
		std::lock_guard<std::mutex> lock(m_Mutex);
		if (uBlockByteSize == 0)
		{
			LOG_ERROR(kLogTag, "SetBlockByteSize(0) names no size; the configured block size is kept.");
			return;
		}
		if (m_nMinimumBlockByteSize == 0 || m_nMaximumAutoBlockByteSize == 0)
		{
			LOG_ERROR(kLogTag, "SetBlockByteSize: the block-size policy was not configured.");
			return;
		}
		m_nBlockByteSize = std::clamp<VkDeviceSize>(
			static_cast<VkDeviceSize>(uBlockByteSize), m_nMinimumBlockByteSize, m_nMaximumAutoBlockByteSize);
	}

	uint64 VulkanGpuAllocator::GetBlockByteSize() const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);
		return static_cast<uint64>(m_nBlockByteSize);
	}

	// -------------------------------------------------------------------------
	// Vulkan-side helpers
	// -------------------------------------------------------------------------

	GpuAllocationHandle VulkanGpuAllocator::AllocateForRequirements(
		const VkMemoryRequirements& memoryRequirements,
		VkMemoryPropertyFlags eProperties,
		GpuAllocationKind eKind)
	{
		GpuAllocationDescriptor descriptor;
		descriptor.eKind = eKind;
		descriptor.eMemoryDomain = GpuMemoryDomain::DeviceLocal;
		if ((eProperties & VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT) != 0)
		{
			descriptor.eMemoryDomain = ((eProperties & VK_MEMORY_PROPERTY_HOST_COHERENT_BIT) != 0)
				? GpuMemoryDomain::HostVisibleCoherent
				: GpuMemoryDomain::HostVisible;
		}
		descriptor.uByteSize = static_cast<uint64>(memoryRequirements.size);
		descriptor.uAlignment = static_cast<uint64>(memoryRequirements.alignment);
		descriptor.uMemoryTypeMask = memoryRequirements.memoryTypeBits;
		return Allocate(descriptor);
	}

	bool VulkanGpuAllocator::BindBuffer(VkBuffer vkBuffer, GpuAllocationHandle uAllocation) const
	{
		if (vkBuffer == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "BindBuffer: the buffer is null.");
			return false;
		}

		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			LOG_ERROR(kLogTag, "BindBuffer: the GPU allocation handle is invalid.");
			return false;
		}
		const AllocationEntry* pAllocation = FindAllocation(uAllocationIndex, uGeneration);
		if (pAllocation == nullptr)
		{
			LOG_ERROR(kLogTag, "BindBuffer: the GPU allocation is not live.");
			return false;
		}
		const Block* pBlock = FindBlock(pAllocation->uBlockIndex);
		if (pBlock == nullptr || pBlock->vkMemory == VK_NULL_HANDLE)
		{
			LOG_ERROR(kLogTag, "BindBuffer: the allocation's block is gone.");
			return false;
		}

		if (vkBindBufferMemory(m_vkDevice, vkBuffer, pBlock->vkMemory, pAllocation->nOffset) != VK_SUCCESS)
		{
			LOG_ERROR(kLogTag, "vkBindBufferMemory failed ({} byte(s) at offset {}).",
				static_cast<uint64>(pAllocation->nByteSize), static_cast<uint64>(pAllocation->nOffset));
			return false;
		}
		return true;
	}

	VkDeviceMemory VulkanGpuAllocator::GetDeviceMemory(GpuAllocationHandle uAllocation) const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			return VK_NULL_HANDLE;
		}
		const AllocationEntry* pAllocation = FindAllocation(uAllocationIndex, uGeneration);
		if (pAllocation == nullptr)
		{
			return VK_NULL_HANDLE;
		}
		const Block* pBlock = FindBlock(pAllocation->uBlockIndex);
		return (pBlock != nullptr) ? pBlock->vkMemory : VK_NULL_HANDLE;
	}

	VkDeviceSize VulkanGpuAllocator::GetOffset(GpuAllocationHandle uAllocation) const
	{
		std::lock_guard<std::mutex> lock(m_Mutex);

		uint32 uAllocationIndex = 0;
		uint32 uGeneration = 0;
		if (!DecodeHandle(uAllocation, uAllocationIndex, uGeneration))
		{
			return 0;
		}
		const AllocationEntry* pAllocation = FindAllocation(uAllocationIndex, uGeneration);
		return (pAllocation != nullptr) ? pAllocation->nOffset : 0;
	}
}
