#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Platforms
	// -------------------------------------------------------------------------
	// The platform implementation registers itself with Core's platform API at
	// startup. Core declares the abstractions (Window, PlatformMisc functions,
	// file/dynamic-library/environment services); this module supplies the one
	// implementation the build targets.
	//
	// EngineRuntime calls Register() as the FIRST step after Core comes up, before
	// any window, file or dynamic-library service is used.
	// -------------------------------------------------------------------------
	class RUNTIME_API Platforms
	{
	public:
		static void Register();
		static void Unregister();
	};
}
