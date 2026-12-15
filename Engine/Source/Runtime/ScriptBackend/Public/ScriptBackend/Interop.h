#pragma once

#include "Core/Core.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Interop
	// -------------------------------------------------------------------------
	// The C ABI surface managed code P/Invokes. Its exports (VspScene_*,
	// VspRhi_*, VspText_*, ...) are translation units of the Interop static
	// library; Engine.Native.dll whole-archives that library so every export is
	// present in the DLL, and managed code binds to it through the single
	// P/Invoke exit in Engine.Managed.dll.
	//
	// Initialize() is the lifecycle hook: it runs AFTER the script backend has
	// started the managed runtime and BEFORE any manifest assembly that uses the
	// exports is loaded, so "the C ABI exists" is an explicit step rather than a
	// property of static linking.
	// -------------------------------------------------------------------------
	class RUNTIME_API Interop
	{
	public:
		static void Initialize();
		static void Shutdown();
	};
}
