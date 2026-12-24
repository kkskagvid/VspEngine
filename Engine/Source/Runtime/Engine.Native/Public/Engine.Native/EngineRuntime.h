#pragma once

// Launcher-facing C API of Engine.Native.
// Launch parses the Windows command line and passes the UTF-8 arguments to
// EngineMain. The engine lifecycle is internal to Engine.Native.
// Use the frame thread. Engine services support one run per process.

#include <stddef.h>

#if defined(_WIN32)
	#if defined(ENGINE_RUNTIME_EXPORTS)
		#define ENGINE_API __declspec(dllexport)
	#else
		#define ENGINE_API __declspec(dllimport)
	#endif
#else
	#if defined(ENGINE_RUNTIME_EXPORTS)
		#define ENGINE_API __attribute__((visibility("default")))
	#else
		#define ENGINE_API
	#endif
#endif

#ifdef __cplusplus
extern "C" {
#endif

// Run the engine for a launcher. cmdline is the UTF-8 command line without
// the executable name; a leading executable token is also accepted and ignored.
// EngineMain creates, initializes, ticks and destroys the runtime, and returns
// the process exit code.
ENGINE_API int EngineMain(const char* cmdline);

#ifdef __cplusplus
}
#endif
