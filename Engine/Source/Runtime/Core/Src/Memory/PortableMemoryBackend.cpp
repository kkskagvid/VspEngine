#include "Core/RuntimePCH.h"

#include "Core/Memory/MemoryBackend.h"
#include "Memory/MemoryBackendFactory.h"

#include <cstdint>
#include <cstdlib>

namespace Vsp
{
	namespace
	{
		// Standard-library fallback for builds or platforms without tbbmalloc: a
		// std::malloc block padded for the requested alignment, with the original
		// pointer stored immediately before the aligned address. It uses no
		// platform allocator or third-party API, so it proves the allocator
		// front-end works with a different backend unchanged.
		class PortableMemoryBackend final : public IMemoryBackend
		{
		public:
			void* Allocate(size_t nSizeInBytes, size_t nAlignment) override
			{
				size_t nEffectiveAlignment = nAlignment < sizeof(void*) ? sizeof(void*) : nAlignment;
				if ((nEffectiveAlignment & (nEffectiveAlignment - 1)) != 0)
				{
					return nullptr;
				}
				if (nSizeInBytes > static_cast<size_t>(-1) - nEffectiveAlignment - sizeof(void*))
				{
					return nullptr;
				}

				void* pRaw = std::malloc(nSizeInBytes + nEffectiveAlignment + sizeof(void*));
				if (pRaw == nullptr)
				{
					return nullptr;
				}

				uintptr_t uAligned = (reinterpret_cast<uintptr_t>(pRaw) + sizeof(void*) + nEffectiveAlignment - 1) &
					~static_cast<uintptr_t>(nEffectiveAlignment - 1);
				reinterpret_cast<void**>(uAligned)[-1] = pRaw;
				return reinterpret_cast<void*>(uAligned);
			}

			void Free(void* pMemory) override
			{
				if (pMemory != nullptr)
				{
					std::free(reinterpret_cast<void**>(pMemory)[-1]);
				}
			}

			const char* GetName() const override { return "portable"; }
		};
	}

	namespace MemoryBackendDetail
	{
		IMemoryBackend& GetDefaultMemoryBackend()
		{
			static PortableMemoryBackend s_PortableMemoryBackend;
			return s_PortableMemoryBackend;
		}
	}
}
