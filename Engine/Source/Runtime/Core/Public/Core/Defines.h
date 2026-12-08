#pragma once

// ---------------------------------------------------------------------------
// RUNTIME_API
// ---------------------------------------------------------------------------
// The runtime is built as a set of STATIC libraries that are aggregated into
// the one dynamic library of the project, Engine.Native.dll. A class that lives
// in a static library therefore needs no import/export decoration: the linker
// resolves it inside the same final image. The macro is kept because every
// public class of the runtime names it, and because a platform that does need
// visibility annotations can define it here without touching a class.
//
// Only the EngineHost C ABI (EngineHost_* in Host/Engine/Public/EngineHost) is
// exported from the DLL boundary; see ENGINEHOST_API.
// ---------------------------------------------------------------------------
#define RUNTIME_API

#if VSP_ENGINE_DEBUG
	#if VSP_PLATFORM_WINDOWS
		#define DEBUG_BREAK() __debugbreak()
	#else
		#include <signal.h>
		#define DEBUG_BREAK() raise(SIGTRAP)
	#endif
#else
	#define DEBUG_BREAK()
#endif

#if VSP_COMPILER_MSVC
	#define INLINE              inline
	#define FORCEINLINE        __forceinline
	#define NOINLINE           __declspec(noinline)
#else
	#define INLINE              inline
	#define FORCEINLINE        __attribute__((always_inline))
	#define NOINLINE           __attribute__((noinline))
#endif

#define BIT(x) (1 << x)
