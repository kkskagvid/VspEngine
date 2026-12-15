#include "Core/RuntimePCH.h"
#include "ScriptBackend/UI/NativeTextSettings.h"

namespace Vsp
{
	const NativeTextSettings& GetNativeTextSettings()
	{
		static constexpr NativeTextSettings settings;
		return settings;
	}
}
