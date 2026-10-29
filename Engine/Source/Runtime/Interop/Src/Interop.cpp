#include "Core/RuntimePCH.h"

#include "Core/Logging/Log.h"
#include "Interop/Interop.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Interop";

	void Interop::Initialize()
	{
		LOG_INFO(kLogTag, "C ABI exports registered (EngineHost.dll P/Invoke surface).");
	}

	void Interop::Shutdown()
	{
		LOG_INFO(kLogTag, "C ABI exports released.");
	}
}
