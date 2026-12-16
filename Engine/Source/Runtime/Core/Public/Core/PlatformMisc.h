#pragma once

#include <cstdio>

#include "Core/Core.h"
#include "Core/String/String.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// PlatformMisc
	// -------------------------------------------------------------------------
	// Platform service facade. ALL Windows-only code is encapsulated here and
	// dispatched with #if VSP_PLATFORM_WINDOWS inside the implementation - the
	// rest of the engine never includes platform headers. Every function logs
	// its own errors through the Log module, reports failure through return
	// values and never throws.
	// -------------------------------------------------------------------------
	class RUNTIME_API PlatformMisc
	{
	public:
		// Returns the directory containing the current executable, without a
		// trailing separator. Empty when it cannot be determined.
		static String GetExecutableDirectoryPath();

		// Returns the current executable's file name, including its extension.
		static String GetExecutableFileName();

		// The executable module's own handle (used e.g. for icon resources
		// and the Vulkan window surface).
		static void* GetProcessModuleHandle();

		// -------- Process environment variables --------
		static void SetEnvironmentVariableValue(const String& sName, const String& sValue);

		// Reads a narrow environment variable. Returns the number of
		// characters copied (excluding the null terminator); 0 means the
		// variable is unset or empty.
		static uint32 GetEnvironmentVariableValue(const char* pName, char* pBuffer, uint32 uBufferSize);

		// -------- File system --------
		// True when the path addresses an existing file. Used for the startup
		// probes that locate the shipped .NET runtime.
		static bool DoesFileExist(const String& sFilePath);

		// True when the path addresses an existing directory. Used by the search
		// that walks up from the executable looking for its configuration file.
		static bool DoesDirectoryExist(const String& sDirectoryPath);

		// The directory that contains the given path ("C:\a\b.txt" -> "C:\a");
		// empty when the path has no directory part to walk up to. It is a plain
		// text operation on purpose: it is what lets a search walk up from the
		// executable without asking the file system whether each step exists.
		static String GetParentDirectoryPath(const String& sPath);

		// Opens a file for BINARY READING, or returns nullptr (with a log line
		// when the path is unusable). The spelling of the call is the platform's
		// business - fopen_s is MSVC/Annex K only - so every reader in the engine
		// opens its file through here instead of naming one itself.
		static FILE* OpenFileForReading(const String& sFilePath);

		// Size of the file in bytes, or 0 when it cannot be read. A ZERO IS NOT
		// "EMPTY": the caller that cares about the difference asks DoesFileExist
		// first, and the reader that only needs the bytes does not have to.
		static uint64 GetFileByteSize(const String& sFilePath);

		// Removes a file. False when it was not there or the platform refused.
		static bool DeleteFilePath(const String& sFilePath);

		// Creates ONE directory. A path whose parent does not exist fails, which is
		// the honest answer: creating the whole chain is the caller's decision, and
		// Common/FileSystem is where that loop lives.
		static bool CreateDirectoryPath(const String& sDirectoryPath);

		// -------- Dynamic library loading (DLL / shared object) --------
		static void* LoadDynamicLibrary(const String& sFilePath);
		static void UnloadDynamicLibrary(void* pLibraryHandle);
		static void* GetDynamicLibraryFunction(void* pLibraryHandle, const char* pFunctionName);

		// -------- Window message injection (acceptance tests) --------
		// Posts a synthetic key-down (bKeyDown = true) or key-up message into
		// the given native window handle.
		static void PostWindowKeyMessage(void* pWindowHandle, uint32 uVirtualKeyCode, bool bKeyDown);

		// Posts a synthetic mouse-move message that puts the pointer at the
		// given CLIENT coordinate. The engine's mouse delta follows from
		// successive positions, so posting a series of these moves a camera
		// exactly as a physical mouse does.
		static void PostWindowMouseMoveMessage(void* pWindowHandle, int32 nClientX, int32 nClientY);

		// RESIZES a window's CLIENT area, through the platform's own call, so the
		// platform then reports it the way it reports a user's drag: a resize
		// MESSAGE the engine's window layer turns into a resize event.
		//
		// It is the only way to test what a window resize does to the frame - the
		// swapchain has to be rebuilt and the frame after it has to draw into the
		// new one - without a person dragging the frame, and it goes through the
		// real message path rather than reaching into the renderer.
		static void ResizeWindow(void* pWindowHandle, uint32 uClientWidth, uint32 uClientHeight);

		// -------- Raw input (device-relative input) --------
		// Whether this platform can report the movement of the INPUT DEVICE itself
		// - the mouse's own delta, in device units, with the cursor, its screen
		// edges and the pointer acceleration left out. Checked once per window; a
		// platform (or a build) without it answers false and the caller falls back
		// to the cursor-derived delta.
		static bool IsRawInputAvailable();

		// Starts or stops raw-input reporting for the given window. Returns false
		// (with a log line) when the platform refused - the request is a capability
		// question, not a fatal error: the caller keeps working without it.
		static bool SetRawInputEnabled(void* pWindowHandle, bool bIsEnabled);

		// -------- Cursor (the pointer a window shows) --------
		// Hides or shows the mouse pointer. A game hides it while the pointer
		// turns a camera and shows it again when a menu opens. Idempotent: asking
		// for a state it is already in changes nothing. Best effort on a platform
		// that has no such notion; never an error.
		static void SetCursorVisible(bool bIsVisible);

		// Keeps the pointer inside the window's client area, or lets it go again.
		// A confined pointer cannot leave the game to click something behind it.
		static void ConfineCursorToWindow(void* pWindowHandle);
		static void ReleaseCursorConfinement();

		// True while the given window is the one the user's input goes to. A window
		// in the background does not own the pointer, so the engine gives it back.
		static bool IsWindowFocused(void* pWindowHandle);

		// Puts the pointer at the centre of the window's client area and reports
		// where it landed, in client coordinates. Returns false when there is no
		// window, when it could not be moved, or when the window is not the one
		// the user is working in - a window in the background does not own the
		// pointer and must not move it.
		static bool CentreCursorInWindow(void* pWindowHandle, int32& outClientX, int32& outClientY);

		// -------- Debugger / user prompts --------
		static void WriteToDebugOutput(const char* pMessageUtf8);

		// Shows a modal error prompt (crash report). The process is expected
		// to terminate right after.
		static void ShowErrorPrompt(const char* pTitleUtf8, const char* pMessageUtf8);

		// -------- Process lifetime --------
		// Ends the current process immediately with the given exit code. Only
		// the fatal-error path (ProcessFailedExit) calls this: every other
		// failure returns an empty value instead of killing the engine.
		static void TerminateProcess(int32 nExitCode);

		// -------- Time --------
		// Milliseconds since the system started (used for log timestamps).
		static uint64 GetElapsedMilliseconds();

		// -------- Threads --------
		// Identifier of the CALLING thread, as the platform names it. The engine
		// uses it to say which thread created a service and to report a service
		// used from any other one (Core/EngineServices.h). Returns 0 when the
		// platform cannot name a thread, which the callers treat as "unknown" and
		// do not report on.
		static uint64 GetCurrentThreadId();

		// Identifier of THIS PROCESS, as the platform names it. The HOST uses it to
		// name the log file it writes: a name built from the second a run started in
		// is not unique - two runs started in the same second would APPEND to one
		// file, and every reader of "the newest log" would then be reading both - so
		// the process id is what makes a run's log its own. Returns 0 when the
		// platform cannot name a process.
		static uint64 GetCurrentProcessId();
	};

	// -------------------------------------------------------------------------
	// HighResolutionTimer
	// -------------------------------------------------------------------------
	// Frame timer based on the platform's highest-resolution clock. Tick()
	// returns the seconds since the previous tick (0.0 on the first call) and
	// clamps huge jumps (long stalls / debugging breaks) to
	// k_fMaximumDeltaSeconds so simulation never explodes.
	// -------------------------------------------------------------------------
	class RUNTIME_API HighResolutionTimer
	{
	public:
		static constexpr float k_fMaximumDeltaSeconds = 0.1f;

		float Tick();

	private:
		int64 m_nTimerFrequency = 0;
		int64 m_nLastTickCounter = 0;
		bool m_bHasLastTick = false;
	};
}
