#include "Core/RuntimePCH.h"

#include <cstring>

#include "Resource/Resource.h"
#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/String/VspString.h"
#include "Interop/InteropExport.h"

// -------------------------------------------------------------------------
// Resource exports consumed by managed code (C# -> C++).
// VspEngine.Resource P/Invokes these exact names from EngineHost.dll.
//
// What lives here is only the interop surface: argument conversion and a
// caller-owned buffer for the text a resource holds. Everything else - the root
// a relative name resolves against, whether an absolute name is left alone, what
// "create" means for a document that is already there - is Classes/Resource's
// business, and this file holds no state.
//
// Nothing throws. An operation that cannot be done reports the empty value (0,
// false, an empty string) and logs the reason wherever it was detected.
// -------------------------------------------------------------------------

// The buffer is filled with the resource's text and terminated. Returns the
// number of BYTES written (without the terminator), or -1 when the resource
// could not be read OR its text does not fit the buffer - in which case the
// reason is in the engine log. A caller that needs to tell those apart asks
// VspResource_Exists and VspResource_GetByteSize first.
CSHARP_EXPORT int32 VspResource_LoadText(const char* pResourceNameUtf8, char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	if (pResourceNameUtf8 == nullptr || pBufferUtf8 == nullptr || nBufferCapacityBytes <= 0)
	{
		VSP_LOG_ERROR("ResourceExports", "VspResource_LoadText: a name and a buffer of at least one byte are required.");
		return -1;
	}

	Vsp::VspString sText;
	if (!Vsp::Resource::LoadText(Vsp::VspString(pResourceNameUtf8), sText))
	{
		return -1;
	}

	const size_t nByteCount = sText.GetByteLength();
	if (nByteCount + 1u > static_cast<size_t>(nBufferCapacityBytes))
	{
		VSP_LOG_ERROR("ResourceExports", "VspResource_LoadText: '{}' holds {} byte(s); the buffer holds {}.",
			pResourceNameUtf8, nByteCount, nBufferCapacityBytes);
		return -1;
	}

	std::memcpy(pBufferUtf8, sText.GetData(), nByteCount);
	pBufferUtf8[nByteCount] = '\0';
	return static_cast<int32>(nByteCount);
}

CSHARP_EXPORT int32 VspResource_SaveText(const char* pResourceNameUtf8, const char* pTextUtf8)
{
	if (pResourceNameUtf8 == nullptr || pTextUtf8 == nullptr)
	{
		VSP_LOG_ERROR("ResourceExports", "VspResource_SaveText: a name and text are required.");
		return 0;
	}

	return Vsp::Resource::SaveText(Vsp::VspString(pResourceNameUtf8), Vsp::VspString(pTextUtf8)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspResource_Exists(const char* pResourceNameUtf8)
{
	if (pResourceNameUtf8 == nullptr)
	{
		return 0;
	}
	return Vsp::Resource::Exists(Vsp::VspString(pResourceNameUtf8)) ? 1 : 0;
}

CSHARP_EXPORT uint64 VspResource_GetByteSize(const char* pResourceNameUtf8)
{
	if (pResourceNameUtf8 == nullptr)
	{
		return 0u;
	}
	return Vsp::Resource::GetByteSize(Vsp::VspString(pResourceNameUtf8));
}

CSHARP_EXPORT int32 VspResource_Delete(const char* pResourceNameUtf8)
{
	if (pResourceNameUtf8 == nullptr)
	{
		return 0;
	}
	return Vsp::Resource::Delete(Vsp::VspString(pResourceNameUtf8)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspResource_CreateDirectory(const char* pResourceNameUtf8)
{
	if (pResourceNameUtf8 == nullptr)
	{
		return 0;
	}
	return Vsp::Resource::CreateDirectory(Vsp::VspString(pResourceNameUtf8)) ? 1 : 0;
}

CSHARP_EXPORT void VspResource_SetRoot(const char* pRootUtf8)
{
	Vsp::Resource::SetRoot(pRootUtf8 != nullptr ? Vsp::VspString(pRootUtf8) : Vsp::VspString());
}

// Runs Classes/Resource's self-test (write a document, read it back, compare) and
// fills the caller's buffer with its report. Returns the number of checks that
// FAILED (0 = everything passed), or -1 when the report did not fit.
CSHARP_EXPORT int32 VspResource_RunSelfTest(char* pBufferUtf8, int32 nBufferCapacityBytes)
{
	return Vsp::Resource::RunSelfTest(pBufferUtf8, nBufferCapacityBytes);
}
