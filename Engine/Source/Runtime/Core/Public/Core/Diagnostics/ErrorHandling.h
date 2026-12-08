#pragma once

#include "Core/Core.h"
#include "Core/Logging/Log.h"
#include "Core/String/String.h"
#include "Core/String/StringFormat.h"

// -------------------------------------------------------------------------
// The engine's error handling rule
// -------------------------------------------------------------------------
// THE BUILD HAS EXCEPTIONS ENABLED (/EHsc). That is the policy: the C++
// runtime, the standard library and the compiler's own runtime turn allocation
// failures and library errors into exceptions, and the shared props file builds
// every project with /EHsc rather than pretending otherwise. What this header
// rules is the BOUNDARY, not the language:
//
//   * an exception must NEVER cross a C ABI boundary the engine exports or
//     imports - EngineHost_*, the managed bridge's [UnmanagedCallersOnly]
//     entries, the Interop CSHARP_EXPORT surface. Those callers have no
//     contract for unwinding a C++ frame;
//   * the managed bridge contains a managed script's exception at the hook that
//     called it (NativeBridge's lifecycle hooks log it and keep going, or
//     request an orderly exit under scripting.exceptionPolicy = "stop");
//   * a C++ failure the engine can REPORT still travels through a return value
//     or a logged reason. Two kinds of failure exist, and each has exactly ONE
//     prescribed reaction:
//
//   NON-FATAL - the operation failed, the engine can keep running.
//       * function returns a value  -> log the reason, then return the EMPTY
//         value: nullptr, 0, false, an invalid handle, an empty String.
//       * function returns nothing  -> log the reason, then return.
//     Use VSP_RETURN_EMPTY / VSP_RETURN_VOID (or write the two steps out by
//     hand; the macros only exist so the rule stays enforceable by reading).
//
//   FATAL - the engine cannot continue (no window, no graphics device, no
//     managed runtime, a corrupt shader container, an allocation the engine
//     needs to make progress).
//     -> log the reason, then call ProcessFailedExit(), which reports the
//        collected log history, runs the ORDERED TEARDOWN (managed AppExit
//        notification, script destruction, log flush, runtime close) and only
//        then terminates the process with a non-zero exit code. A fatal path
//        never returns. A fatal error raised DURING that teardown does not
//        recurse: it is reported and the process terminates.
//     Use VSP_FATAL_ERROR.
//
// Logging convenience wrappers for the non-fatal case live here too, so a
// failure path reads the same everywhere:
//
//     if (!CreateDevice())
//     {
//         VSP_RETURN_EMPTY(false, kLogTag, "the device could not be created");
//     }
//
//     if (pBuffer == nullptr)
//     {
//         VSP_RETURN_VOID(kLogTag, "the buffer was null");
//     }
// -------------------------------------------------------------------------

namespace Vsp
{
	// -------------------------------------------------------------------------
	// ProcessFailedExit
	// -------------------------------------------------------------------------
	// The engine's fatal-error exit path. A fatal error is one the engine cannot
	// continue from; it is reported by
	//
	//   1. writing a Fatal entry into the log (which collects the recent log
	//      history into a crash report),
	//   2. flushing every backend, so the message has reached the log file
	//      before the process goes away,
	//   3. saving a RELEASE build's in-memory log,
	//   4. showing the crash prompt when prompts are enabled,
	//   5. asking the host for the ORDERED TEARDOWN
	//      (Application::RequestExit(ExitReason::FatalError)), which runs the
	//      managed AppExit notification, the script destruction, the log flush
	//      and the runtime close exactly as a normal exit does, and returns only
	//      once the teardown has finished,
	//   6. terminating the process with a non-zero exit code.
	//
	// The function never returns; every call site can be read as "the engine
	// stops here". It is declared [[noreturn]] so the compiler agrees. The
	// teardown is guarded against re-entrancy: a second fatal error raised while
	// the first one is tearing down is reported and the process terminates
	// without running the teardown again.
	// -------------------------------------------------------------------------
	//
	// It is EXPORTED because the host's own fatal path is one of its callers: a
	// run that cannot initialize the engine has nothing left to return to.
	[[noreturn]] RUNTIME_API void ProcessFailedExit(const char* pTag, const String& sReason);

	// Convenience overload so a literal reason needs no String around it.
	[[noreturn]] RUNTIME_API void ProcessFailedExit(const char* pTag, const char* pReasonUtf8);

	// Where a RELEASE run's in-memory log is saved when the fatal path is taken.
	// The setting lives in Core (the error/exit mechanism is here), while the
	// path itself is configuration owned by the host; EngineHost sets it from
	// the Resource module's path service during startup. Empty keeps the
	// executable directory.
	RUNTIME_API void SetCrashLogDirectory(const String& sDirectoryPath);
}

// Logs at Error level. Used for a non-fatal failure that the caller reports
// and then handles itself (a retry, a fallback, a degraded mode).
#define VSP_LOG_ERROR(Tag, ...) \
	::Vsp::Log::Write(::Vsp::LogLevel::Error, Tag, ::Vsp::VspFormat::Format(__VA_ARGS__))

// Logs the reason and terminates the process. Fatal errors only.
#define VSP_FATAL_ERROR(Tag, ...) \
	::Vsp::ProcessFailedExit(Tag, ::Vsp::VspFormat::Format(__VA_ARGS__))

// Logs the reason and returns EmptyValue from the enclosing function.
#define VSP_RETURN_EMPTY(EmptyValue, Tag, ...) \
	do { VSP_LOG_ERROR(Tag, __VA_ARGS__); return (EmptyValue); } while (false)

// Logs the reason and returns from the enclosing void function.
#define VSP_RETURN_VOID(Tag, ...) \
	do { VSP_LOG_ERROR(Tag, __VA_ARGS__); return; } while (false)
