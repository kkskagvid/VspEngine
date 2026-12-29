#include "Core/RuntimePCH.h"

#include <cstring>

#include "Core/Config.h"
#include "ScriptBackend/InteropExport.h"

namespace
{
	int32 CopyConfigString(const Vsp::String& sValue, char* pOutUtf8, int32 nCapacity)
	{
		if (pOutUtf8 == nullptr || nCapacity <= 0)
		{
			return -1;
		}
		const int32 nByteCount = static_cast<int32>(sValue.GetByteLength());
		const int32 nCopyCount = (nByteCount < (nCapacity - 1)) ? nByteCount : (nCapacity - 1);
		std::memcpy(pOutUtf8, sValue.GetData(), static_cast<size_t>(nCopyCount));
		pOutUtf8[nCopyCount] = '\0';
		return nCopyCount;
	}
}

CSHARP_EXPORT int32 VspConfig_GetString(const char* pFileName, const char* pKey, char* pOutUtf8, int32 nCapacity)
{
	if (pFileName == nullptr || pKey == nullptr)
	{
		return -1;
	}
	Vsp::Config& config = Vsp::Config::Get();
	if (!config.Has(pFileName, pKey))
	{
		return -1;
	}
	return CopyConfigString(config.GetString(pFileName, pKey), pOutUtf8, nCapacity);
}

CSHARP_EXPORT float VspConfig_GetFloat(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr) ? Vsp::Config::Get().GetFloat(pFileName, pKey) : 0.0f;
}

CSHARP_EXPORT int32 VspConfig_GetInt(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr) ? Vsp::Config::Get().GetInt(pFileName, pKey) : 0;
}

CSHARP_EXPORT int32 VspConfig_GetBool(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr && Vsp::Config::Get().GetBool(pFileName, pKey)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspConfig_Has(const char* pFileName, const char* pKey)
{
	return (pFileName != nullptr && pKey != nullptr && Vsp::Config::Get().Has(pFileName, pKey)) ? 1 : 0;
}

CSHARP_EXPORT int32 VspConfig_GetDirectory(char* pOutUtf8, int32 nCapacity)
{
	return CopyConfigString(Vsp::Config::Get().GetDirectory(), pOutUtf8, nCapacity);
}

// Loads a configuration file on demand (a managed module that owns its own
// document, e.g. ui.yaml). Returns 1 on success; the reason is logged by Core.
CSHARP_EXPORT int32 VspConfig_LoadFile(const char* pFileName, const char* directory)
{
	if (pFileName == nullptr || directory == nullptr)
	{
		return 0;
	}

	auto& config = Vsp::Config::Get();
	const Vsp::String name(pFileName);
	if (config.IsFileLoaded(name)) return 1;
	if (config.GetDirectory().IsEmpty())
		config.SetDirectory(directory);
	Vsp::String sErrorText;
	return config.LoadFile(name, sErrorText) ? 1 : 0;
}
