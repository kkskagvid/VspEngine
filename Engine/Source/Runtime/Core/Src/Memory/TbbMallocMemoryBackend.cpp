#include "Core/RuntimePCH.h"

#include "Core/Memory/MemoryBackend.h"
#include "Memory/MemoryBackendFactory.h"

// The ONLY translation unit that names tbbmalloc. oneTBB's scalable allocator
// supplies every block the allocator front-end hands out; keeping the include
// and the scalable_* calls here is what lets the backend be replaced without
// touching the allocator or any public header.
//
// The oneTBB header would otherwise auto-link the full tbb12 library through a
// #pragma comment(lib). Only the scalable allocator is used, whose tbbmalloc
// import library VspEngine.props links explicitly, so implicit linkage is
// turned off here before the include.
#define __TBB_NO_IMPLICIT_LINKAGE 1
#include <oneapi/tbb/scalable_allocator.h>

namespace Vsp
{
	namespace
	{
		class TbbMallocMemoryBackend final : public IMemoryBackend
		{
		public:
			void* Allocate(size_t nSizeInBytes, size_t nAlignment) override
			{
				// scalable_malloc is not 16-byte aligned for the smallest size
				// classes; the aligned entry point honours the allocator's
				// alignment contract for every request.
				return scalable_aligned_malloc(nSizeInBytes, nAlignment);
			}

			void Free(void* pMemory) override
			{
				scalable_aligned_free(pMemory);
			}

			const char* GetName() const override { return "tbbmalloc"; }
		};
	}

	namespace MemoryBackendDetail
	{
		IMemoryBackend& GetDefaultMemoryBackend()
		{
			static TbbMallocMemoryBackend s_TbbMallocMemoryBackend;
			return s_TbbMallocMemoryBackend;
		}
	}
}
