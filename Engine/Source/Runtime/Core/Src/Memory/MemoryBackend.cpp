#include "Core/RuntimePCH.h"

#include "Core/Memory/MemoryBackend.h"
#include "Memory/MemoryBackendFactory.h"

#include <atomic>

namespace
{
	std::atomic<Vsp::IMemoryBackend*> g_pInstalledMemoryBackend{ nullptr };
}

namespace Vsp
{
	IMemoryBackend& GetMemoryBackend()
	{
		IMemoryBackend* pInstalled = g_pInstalledMemoryBackend.load(std::memory_order_acquire);
		return pInstalled != nullptr ? *pInstalled : MemoryBackendDetail::GetDefaultMemoryBackend();
	}

	IMemoryBackend* SetMemoryBackend(IMemoryBackend* pBackend)
	{
		return g_pInstalledMemoryBackend.exchange(pBackend, std::memory_order_acq_rel);
	}
}
