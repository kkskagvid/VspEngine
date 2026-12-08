#include "Core/RuntimePCH.h"

#include "Resource/VspPaths.h"
#include "ScriptBackend/InteropExport.h"

// -------------------------------------------------------------------------
// Path-configuration exports consumed by managed code (C# -> C++ direction).
// The managed module VspEngine/Impl/PlatformImpl.cs P/Invokes these exact names
// from Engine.Native.dll.
//
// The engine reads WHERE IT LOOKS from a YAML configuration
// (Common/VspPaths.h); the managed half of the engine asks the same
// configuration through here instead of building a path out of its own
// literals, so one file describes the layout of both halves.
//
// Everything is plain data in/out - no exceptions cross the boundary.
// -------------------------------------------------------------------------

namespace
{
	// Copies UTF-8 text into the caller's buffer and returns the byte count
	// written (0 when there is nothing to write or the buffer is too small).
	int32 CopyUtf8TextToBuffer(const Vsp::String& sText, char* pBufferUtf8, int32 nBufferCapacityBytes)
	{
		if (pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0 || sText.IsEmpty())
		{
			return 0;
		}

		const size_t nTextByteCount = sText.GetByteLength();
		if (nTextByteCount + 1u > static_cast<size_t>(nBufferCapacityBytes))
		{
			return 0;   // The caller's buffer cannot hold it; nothing is truncated.
		}

		memcpy(pBufferUtf8, sText.GetData(), nTextByteCount);
		pBufferUtf8[nTextByteCount] = '\0';
		return static_cast<int32>(nTextByteCount);
	}
}

// Path the configuration was read from (empty when none was found).
CSHARP_EXPORT int32 VspPaths_GetConfigurationFilePathUtf8(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	return CopyUtf8TextToBuffer(
		Vsp::VspPaths::Get().GetConfigurationFilePath(), pBufferUtf8, nBufferCapacityBytes);
}

// One configured path by name; the names are documented in Common/VspPaths.h.
CSHARP_EXPORT int32 VspPaths_GetPathUtf8(const char* pPathNameUtf8, char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pPathNameUtf8 == nullptr)
	{
		return 0;
	}
	return CopyUtf8TextToBuffer(
		Vsp::VspPaths::Get().GetNamedPath(pPathNameUtf8), pBufferUtf8, nBufferCapacityBytes);
}
