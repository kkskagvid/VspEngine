#pragma once

#include <cstddef>

namespace Vsp
{
	// -------------------------------------------------------------------------
	// IMemoryBackend
	// -------------------------------------------------------------------------
	// Portability seam for the allocator's raw memory supply. PoolAllocator,
	// LinearAllocator and SystemAllocator never call a platform or third-party
	// allocator directly: they ask the IMemoryBackend they captured at
	// construction for a block and hand that block back to the same backend in
	// Free(). Swapping the backend therefore needs no change to the allocator
	// front-end or to its public API.
	//
	// A backend can be supplied in two ways without touching the allocator:
	//   - at build time: select the default backend with the VspMemoryBackend
	//     property (see MSBuild/VspEngine.props and README's allocator backend
	//     section),
	//   - at run time: implement this interface and install an instance with
	//     SetMemoryBackend() before creating allocators.
	//
	// An allocator keeps the backend it was constructed with, so installing a
	// different backend later only affects allocators constructed afterwards;
	// allocations already handed out remain valid and are freed through their
	// original backend. A runtime-installed backend must outlive every allocator
	// that captured it, and its Allocate/Free must not throw.
	// -------------------------------------------------------------------------
	class IMemoryBackend
	{
	public:
		virtual ~IMemoryBackend() = default;

		// Returns a block of at least nSizeInBytes bytes whose address is aligned
		// to nAlignment (a power of two; the allocator uses 16). Returns nullptr
		// when the request cannot be satisfied.
		virtual void* Allocate(size_t nSizeInBytes, size_t nAlignment) = 0;

		// Releases a block previously returned by Allocate() on this backend.
		// nullptr is ignored.
		virtual void Free(void* pMemory) = 0;

		// Short diagnostic name; optional for a custom backend.
		virtual const char* GetName() const { return "custom"; }
	};

	// The backend that allocators constructed now will capture: the currently
	// installed runtime override when one is set, otherwise the built-in
	// default selected by the build.
	IMemoryBackend& GetMemoryBackend();

	// Installs a backend for allocators constructed afterwards and returns the
	// previously installed runtime override (nullptr when the built-in default
	// was in use). Passing nullptr restores the built-in default. Existing
	// allocators keep the backend they captured.
	IMemoryBackend* SetMemoryBackend(IMemoryBackend* pBackend);
}
