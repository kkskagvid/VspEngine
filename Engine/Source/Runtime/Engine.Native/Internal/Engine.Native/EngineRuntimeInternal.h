#pragma once

// Internal lifecycle API of Engine.Native. EngineMain drives the runtime through
// these functions; they are not exported from the DLL.
// Use the frame thread. Engine services support one run per process.
// The caller owns all input buffers.

#include <stdbool.h>
#include <stdint.h>
#include <stddef.h>

#ifdef __cplusplus
extern "C" {
#endif

// Opaque runtime owned by the caller between Engine_Create and Engine_Destroy.
typedef struct EngineRuntime* EngineHandle;

// Scheduled input or window resize, copied by Engine_Create.
//   Type 0 (key):    A = virtual-key code, B = hold milliseconds
//   Type 1 (mouse):  A = client X (int32), B = client Y (int32)
//   Type 2 (resize): A = client width, B = client height
//
// startMilliseconds is the engine-clock offset. UINT32_MAX selects automatic timing.
typedef struct EngineInputStep
{
	uint32_t type;
	uint32_t valueA;
	uint32_t valueB;
	uint32_t startMilliseconds;
} EngineInputStep;

// Save the presented frame at the zero-based frameIndex.
typedef struct EngineFrameCapture
{
	uint32_t frameIndex;
	const char* filePathUtf8;
} EngineFrameCapture;

// Zero-initialize and set structSize to sizeof(EngineConfig).
// Optional strings are UTF-8. Engine_Create copies all strings and arrays.
typedef struct EngineConfig
{
	uint32_t structSize;                  // sizeof(EngineConfig); version/size guard.
	uint32_t windowWidth;                 // 0 = engine default.
	uint32_t windowHeight;                // 0 = engine default.
	uint32_t maxFrameCount;               // 0 = run until the window closes.
	uint32_t allowCursorLock;             // 0/1; the engine may hide and lock the pointer.
	uint32_t showErrorDialog;             // 0/1; fatal error prompt.
	float    fixedDeltaSeconds;           // 0 = wall clock; > 0 = deterministic step.
	const char* windowTitleUtf8;          // NULL = engine default.
	const char* runtimeConfigPathUtf8;    // runtimeconfig.json used by hostfxr.
	const char* dotNetRootPathUtf8;       // directory containing host\ and shared\.
	const char* reserved;                 // Ignored. Preserves the existing ABI layout.
	const char* logDirectoryUtf8;         // optional log directory override.

	// Optional automation schedule (acceptance runs). Both arrays are borrowed
	// for the duration of Engine_Create.
	const EngineInputStep* inputSteps;
	uint32_t inputStepCount;
	const EngineFrameCapture* frameCaptures;
	uint32_t frameCaptureCount;
} EngineConfig;

// These numbers also identify the exit reason in managed AppExit notifications.
typedef enum EngineExitReason
{
	ENGINE_EXIT_REASON_UNKNOWN = 0,               // stopped without a recorded reason
	ENGINE_EXIT_REASON_WINDOW_CLOSED = 1,         // the window's close event
	ENGINE_EXIT_REASON_APPLICATION_REQUEST = 2,   // a game called Application::RequestExit
	ENGINE_EXIT_REASON_FRAME_BUDGET = 3,          // maxFrameCount reached
	ENGINE_EXIT_REASON_FATAL_ERROR = 4,           // ProcessFailedExit / VSP_FATAL_ERROR
	ENGINE_EXIT_REASON_EXTERNAL = 5               // the embedder asked through this header
} EngineExitReason;

// Pass NULL for defaults. A short config is rejected and extra bytes are ignored.
// Returns NULL on allocation failure or invalid config size.
EngineHandle Engine_Create(const EngineConfig* config);

// Queue assemblies in order before initialization. The first supplies the managed
// bridge. While running, load the assembly immediately.
bool Engine_LoadAssembly(EngineHandle handle, const char* pathUtf8);

// Start services, window, graphics and scripts. On failure, destroy the handle.
bool Engine_Initialize(EngineHandle handle);

// Advance one frame. A running engine completes shutdown before returning false.
bool Engine_Tick(EngineHandle handle);

// The first reason wins. Normal requests finish the current frame.
// A fatal request runs shutdown immediately.
bool Engine_RequestExit(EngineHandle handle, EngineExitReason reason);

// Diagnostic only. Reports a fatal error, shuts down and exits the process with code 1.
void Engine_SimulateFatalError(EngineHandle handle, const char* reasonUtf8);

// Stop the runtime. Repeated calls are safe.
void Engine_Shutdown(EngineHandle handle);

// Stop if necessary and release the handle. Call exactly once per successful create.
void Engine_Destroy(EngineHandle handle);

#ifdef __cplusplus
}
#endif
