#pragma once

#include "Core/Memory/MemoryBackend.h"

namespace Vsp
{
	namespace MemoryBackendDetail
	{
		// Implemented by exactly one backend translation unit, selected by the
		// VspMemoryBackend build property. Returns the process-lifetime default.
		IMemoryBackend& GetDefaultMemoryBackend();
	}
}
