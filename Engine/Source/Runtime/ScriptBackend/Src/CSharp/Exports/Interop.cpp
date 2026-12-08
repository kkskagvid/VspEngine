#include "Core/RuntimePCH.h"

#include "Core/Logging/Log.h"
#include "ScriptBackend/Interop.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Interop";

	void Interop::Initialize()
	{
		LOG_INFO(kLogTag, "C ABI exports registered (Engine.Native.dll P/Invoke surface).");
	}

	void Interop::Shutdown()
	{
		LOG_INFO(kLogTag, "C ABI exports released.");
	}
}
