#include "Core/RuntimePCH.h"

#include "Core/Application.h"
#include "ScriptBackend/InteropExport.h"

// Preserve the two entry points imported by Managed. There is no path file.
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

CSHARP_EXPORT int32 VspPaths_GetConfigurationFilePathUtf8(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pBufferUtf8 && nBufferCapacityBytes > 0) pBufferUtf8[0] = 0;
	return 0;
}

CSHARP_EXPORT int32 VspPaths_GetPathUtf8(const char* pPathNameUtf8, char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pPathNameUtf8 == nullptr)
	{
		return 0;
	}
	return CopyUtf8TextToBuffer(
		Vsp::Application::GetPath(pPathNameUtf8), pBufferUtf8, nBufferCapacityBytes);
}
