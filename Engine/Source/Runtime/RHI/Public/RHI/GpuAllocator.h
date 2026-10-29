#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// GPU memory allocator interface
	// -------------------------------------------------------------------------
	// The RHI's view of VIDEO MEMORY, deliberately separate from its view of
	// resources. A resource (RhiBufferHandle, RhiTextureHandle, ...) is created
	// and destroyed by the backend; the MEMORY a resource sits in is what the
	// allocator hands out, so the backend can serve many resources from a few
	// large device allocations instead of one vkAllocateMemory per buffer.
	//
	// Nothing here names a Vulkan (or any other API) type: a handle addresses
	// backend memory, and the allocation's offset/size are plain integers. The
	// concrete binding of a resource to that memory stays inside the backend
	// (VulkanGpuAllocator in VulkanRHI), which is also why an allocation's
	// memory type index is reported as an opaque number for diagnostics only.
	//
	// Ownership: Allocate() transfers one memory range to the caller; Free()
	// returns it (and the allocator may then reuse or release the block). Every
	// allocation must be freed before the allocator is destroyed; the backend
	// reports the ones still live at shutdown instead of silently leaking.
	// -------------------------------------------------------------------------

	// An allocation handle. 0 never addresses a live allocation; handles are
	// reused only after the allocation they named was freed.
	using GpuAllocationHandle = uint64;

	static constexpr GpuAllocationHandle k_nInvalidGpuAllocation = 0;

	// What an allocation is for. The allocator may use it as a placement hint
	// (e.g. keep images in device-local blocks), but it never changes the
	// meaning of the handle.
	enum class GpuAllocationKind : uint32
	{
		Buffer = 0,
		Image = 1,
	};

	// Where the memory must be reachable from - the RHI-level equivalent of
	// Vulkan memory property bits.
	enum class GpuMemoryDomain : uint32
	{
		// Fast device memory the CPU never maps.
		DeviceLocal = 0,

		// Device memory the CPU may map (staging buffers, dynamic vertex data).
		HostVisible = 1,

		// Host-visible memory whose writes the device sees without an explicit
		// flush (the usual choice for per-frame dynamic buffers).
		HostVisibleCoherent = 2,
	};

	// One memory request.
	struct GpuAllocationDescriptor
	{
		GpuAllocationKind eKind = GpuAllocationKind::Buffer;
		GpuMemoryDomain eMemoryDomain = GpuMemoryDomain::DeviceLocal;

		// Bytes requested. 0 is refused (the allocator logs why).
		uint64 uByteSize = 0;

		// Required start alignment of the returned range. A backend raises this
		// to the alignment its own resource requires; a caller that knows the
		// requirement (e.g. from a resource) passes it here.
		uint64 uAlignment = 1;

		// Backend memory-type filter, as an opaque mask: every bit names one of
		// the backend's own memory types, and 0xFFFFFFFF means "any type that
		// satisfies the domain". The RHI never interprets the bits.
		uint32 uMemoryTypeMask = 0xFFFFFFFFu;

		// Diagnostics only; may be null.
		const char* pDebugName = nullptr;
	};

	// What an existing allocation is, for diagnostics and for the backend that
	// wants to bind a resource at the returned offset.
	struct GpuAllocationInfo
	{
		uint64 uByteSize = 0;

		// Offset inside the owning block. The backend combines it with the
		// block's own handle when it binds a resource.
		uint64 uOffsetInBlock = 0;

		// Total size of the block this allocation lives in.
		uint64 uBlockByteSize = 0;

		// Backend memory-type index (opaque to the RHI; reported for logs).
		uint32 uMemoryTypeIndex = 0;

		bool bIsHostVisible = false;
		bool bIsHostCoherent = false;
	};

	// The allocator's bookkeeping, as one value. Every number is a measurement
	// of the allocator's own state - what makes "the allocator is actually
	// suballocating" observable instead of a claim.
	struct GpuAllocatorStats
	{
		// Bytes the allocator has reserved from the device (sum of block sizes).
		uint64 uTotalReservedBytes = 0;

		// Bytes live allocations occupy (including the alignment padding the
		// allocator had to add).
		uint64 uTotalAllocatedBytes = 0;

		// High-water mark of uTotalAllocatedBytes.
		uint64 uPeakAllocatedBytes = 0;

		// Number of device-memory blocks the allocator owns.
		uint32 uBlockCount = 0;

		// Allocations currently live.
		uint32 uLiveAllocationCount = 0;

		// Free ranges the allocator tracks across its blocks.
		uint32 uFreeRegionCount = 0;

		// Cumulative counters (successful Allocate/Free calls).
		uint64 uTotalAllocationCount = 0;
		uint64 uTotalFreeCount = 0;
	};

	// -------------------------------------------------------------------------
	// IGpuAllocator
	// -------------------------------------------------------------------------
	// Implemented by a backend (VulkanRHI's VulkanGpuAllocator) and reachable
	// from the graphics backend through IGraphics::GetGpuAllocator(), so the
	// rest of the engine can ask about, and carve memory out of, the device
	// without including a backend header.
	//
	// No function throws; a failure is reported by the return value
	// (k_nInvalidGpuAllocation / false) after the backend logged the reason.
	// -------------------------------------------------------------------------
	class RUNTIME_API IGpuAllocator
	{
	public:
		virtual ~IGpuAllocator() = default;

		// Reserves one range of backend memory. Returns k_nInvalidGpuAllocation
		// when the request is invalid or the device refused the allocation.
		virtual GpuAllocationHandle Allocate(const GpuAllocationDescriptor& descriptor) = 0;

		// Releases a range. An unknown (or already freed) handle is ignored.
		virtual void Free(GpuAllocationHandle uAllocation) = 0;

		// True when the handle addresses a live allocation.
		virtual bool IsValid(GpuAllocationHandle uAllocation) const = 0;

		// Fills the allocation's placement/type; false for an unknown handle
		// (the output is left untouched).
		virtual bool GetAllocationInfo(GpuAllocationHandle uAllocation, GpuAllocationInfo& outInfo) const = 0;

		// Snapshot of the allocator's bookkeeping. Always succeeds.
		virtual void GetStats(GpuAllocatorStats& outStats) const = 0;

		// Size a new block is requested with when the allocator has to grow.
		// 0 restores the implementation's default. Existing blocks are kept.
		virtual void SetBlockByteSize(uint64 uBlockByteSize) = 0;
		virtual uint64 GetBlockByteSize() const = 0;
	};
}
