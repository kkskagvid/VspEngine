#pragma once

// ---------------------------------------------------------------------------
// EngineHost C ABI - the ONLY surface the Launch executables see.
// ---------------------------------------------------------------------------
// Engine.Native.dll is the one dynamic library of the project. It aggregates every
// runtime static module, owns the subsystem lifecycle and exposes exactly this
// C ABI:
//
//     EngineHostHandle EngineHost_Create(const EngineHostConfig* cfg);
//     bool             EngineHost_LoadAssembly(EngineHostHandle, const char* path);
//     bool             EngineHost_Initialize(EngineHostHandle);
//     bool             EngineHost_Tick(EngineHostHandle);     // false = exit
//     bool             EngineHost_RequestExit(EngineHostHandle, EngineHostExitReason);
//     void             EngineHost_SimulateFatalError(EngineHostHandle, const char* reason);
//     void             EngineHost_Shutdown(EngineHostHandle);
//     void             EngineHost_Destroy(EngineHostHandle);
//
// ACROSS THIS BOUNDARY ONLY C ABI + POD. No STL, no C++ classes, no exceptions,
// no ownership transfer hidden behind a pointer: every string is a UTF-8
// NUL-terminated array the CALLER owns and this library only reads during the
// call (EngineHost_Create copies what it needs).
//
// The Launch executables are completely isomorphic: they load this DLL, read a
// manifest (game.manifest or editor.manifest), call LoadAssembly for each entry
// in order, initialize, tick until the host says to stop, and shut down. They
// do not interpret assembly semantics and do not know any assembly name.
// ---------------------------------------------------------------------------

#include <stdbool.h>
#include <stdint.h>

#if defined(_WIN32)
	#if defined(ENGINE_HOST_EXPORTS)
		#define ENGINEHOST_API __declspec(dllexport)
	#else
		#define ENGINEHOST_API __declspec(dllimport)
	#endif
#else
	#if defined(ENGINE_HOST_EXPORTS)
		#define ENGINEHOST_API __attribute__((visibility("default")))
	#else
		#define ENGINEHOST_API
	#endif
#endif

#ifdef __cplusplus
extern "C" {
#endif

// Opaque host instance. Created by EngineHost_Create, destroyed by
// EngineHost_Destroy; every other call takes it as its first argument.
typedef struct EngineHostInstance* EngineHostHandle;

// One scheduled automation step (an acceptance run's synthetic input or a
// window resize). It is plain POD: the array is owned by the CALLER and only
// read during EngineHost_Create.
//
//   Type 0 (key):    A = virtual-key code, B = hold milliseconds
//   Type 1 (mouse):  A = client X (int32), B = client Y (int32)
//   Type 2 (resize): A = client width, B = client height
//
// StartMilliseconds is the engine-clock offset the step fires at.
typedef struct EngineHostInputStep
{
	uint32_t type;
	uint32_t valueA;
	uint32_t valueB;
	uint32_t startMilliseconds;
} EngineHostInputStep;

// One framebuffer capture request: save the presented frame after frameIndex.
typedef struct EngineHostFrameCapture
{
	uint32_t frameIndex;
	const char* filePathUtf8;
} EngineHostFrameCapture;

// Pod configuration. Zero-initialize it, then set structSize = sizeof(struct).
// Every pointer is a UTF-8 string the caller owns; passing NULL means "not
// configured" and the runtime default is used.
typedef struct EngineHostConfig
{
	uint32_t structSize;                  // sizeof(EngineHostConfig); version/size guard.
	uint32_t windowWidth;                 // 0 = engine default.
	uint32_t windowHeight;                // 0 = engine default.
	uint32_t maxFrameCount;               // 0 = run until the window closes.
	uint32_t allowCursorLock;             // 0/1; the engine may hide and lock the pointer.
	uint32_t showErrorDialog;             // 0/1; fatal error prompt.
	float    fixedDeltaSeconds;           // 0 = wall clock; > 0 = deterministic step.
	const char* windowTitleUtf8;          // NULL = engine default.
	const char* runtimeConfigPathUtf8;    // runtimeconfig.json used by hostfxr.
	const char* dotNetRootPathUtf8;       // directory containing host\ and shared\.
	const char* pathConfigurationPathUtf8;// optional explicit VspPaths.yaml.
	const char* logDirectoryUtf8;         // optional log directory override.

	// Optional automation schedule (acceptance runs). Both arrays are borrowed
	// for the duration of EngineHost_Create.
	const EngineHostInputStep* inputSteps;
	uint32_t inputStepCount;
	const EngineHostFrameCapture* frameCaptures;
	uint32_t frameCaptureCount;
} EngineHostConfig;

// WHY a run is ending. The values are part of the ABI: the managed bridge
// receives the same number in its AppExit notification, and the engine's own
// Application::ExitReason mirrors them one for one.
typedef enum EngineHostExitReason
{
	ENGINEHOST_EXIT_REASON_UNKNOWN = 0,               // stopped without a recorded reason
	ENGINEHOST_EXIT_REASON_WINDOW_CLOSED = 1,         // the window's close event
	ENGINEHOST_EXIT_REASON_APPLICATION_REQUEST = 2,   // a game called Application::RequestExit
	ENGINEHOST_EXIT_REASON_FRAME_BUDGET = 3,          // maxFrameCount reached
	ENGINEHOST_EXIT_REASON_FATAL_ERROR = 4,           // ProcessFailedExit / VSP_FATAL_ERROR
	ENGINEHOST_EXIT_REASON_EXTERNAL = 5               // the embedder asked through this header
} EngineHostExitReason;

// Creates a host instance. Never returns NULL for a NULL cfg (it applies
// defaults), but can return NULL when the allocation itself fails.
//
// structSize is READ AND CHECKED: a config smaller than this build's struct is
// refused (one log line names both sizes), and a larger one is accepted with a
// line saying the extra bytes are ignored - so a launcher and a library built
// from different revisions fail loudly instead of reading past the caller's
// object.
ENGINEHOST_API EngineHostHandle EngineHost_Create(const EngineHostConfig* cfg);

// Records/loads one managed assembly. The manifest defines the list and its
// order; EngineHost does not interpret the names. Calls made before
// EngineHost_Initialize are recorded and loaded (in order) once the managed
// runtime exists; calls made afterwards load immediately. Returns false on an
// unusable path or a failed load (the reason is logged).
ENGINEHOST_API bool EngineHost_LoadAssembly(EngineHostHandle handle, const char* pathUtf8);

// Initializes the runtime in dependency order:
//   Core -> Platforms -> Jobs -> Event -> Profiler -> RHI -> Resource -> World
//   -> Physics -> Render -> ScriptBackend -> Interop -> managed assemblies
// Returns false when a subsystem could not start; the reason is logged.
ENGINEHOST_API bool EngineHost_Initialize(EngineHostHandle handle);

// Runs exactly ONE frame. Returns false when the run ended, and only AFTER the
// ordered teardown has run: the managed AppExit notification, the script
// destruction, the log flush and the managed runtime close all happen inside
// this call on the frame that ends the run. A caller that stops at the first
// false therefore cannot skip teardown; EngineHost_Shutdown afterwards is an
// idempotent no-op.
ENGINEHOST_API bool EngineHost_Tick(EngineHostHandle handle);

// THE ONE SHUTDOWN ENTRY. Every exit path funnels through this:
//   * the window's close event (WM_CLOSE-driven),
//   * a game calling Application::RequestExit,
//   * the frame budget (maxFrameCount),
//   * a fatal error,
//   * an embedder asking directly.
// It records the reason (the first one wins) and asks the engine to end the run
// after the frame in flight. For ENGINEHOST_EXIT_REASON_FATAL_ERROR it runs the
// ordered teardown SYNCHRONOUSLY before returning, which is what lets
// ProcessFailedExit log, tear down and only then terminate the process.
// Returns false when the handle is null or the host was already shut down.
ENGINEHOST_API bool EngineHost_RequestExit(EngineHostHandle handle, EngineHostExitReason reason);

// DIAGNOSTIC: takes the fatal-error path as if the engine had called
// VSP_FATAL_ERROR. The process reports the reason, runs the ordered teardown and
// exits with code 1; it never returns. Used by the launch shell's --fatal-exit
// switch so the fatal teardown is testable end to end.
ENGINEHOST_API void EngineHost_SimulateFatalError(EngineHostHandle handle, const char* reasonUtf8);

// Destroys the subsystems in reverse order. Safe to call once; a destroyed
// host cannot be ticked again.
ENGINEHOST_API void EngineHost_Shutdown(EngineHostHandle handle);

// Releases the host instance. Calls Shutdown first when it was not called.
ENGINEHOST_API void EngineHost_Destroy(EngineHostHandle handle);

#ifdef __cplusplus
}
#endif