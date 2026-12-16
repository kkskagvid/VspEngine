#pragma once

#include <cstdint>

#include "Core/Core.h"

// ---------------------------------------------------------------------------
// ENGINE_ENABLE_PROFILER
// ---------------------------------------------------------------------------
// The build option of the profiler. The build's property sheet
// (MSBuild/VspEngine.props, imported by every native project) turns the option
// into this compile definition (Engine.Native PUBLIC, so every module sees the
// same value); when the macro is not defined at all - a translation unit that
// was compiled outside the project - the header assumes ON, so a build outside
// the solution still gets a real profiler instead of a silently empty one.
//
// VSP_PROFILE_ENABLED is the ONE spelling the engine code uses: it is 1 when
// the profiler is compiled in and 0 when it is not. Both paths expose the same
// API and link, so a caller never needs an #if of its own.
// ---------------------------------------------------------------------------
#ifndef ENGINE_ENABLE_PROFILER
	#define ENGINE_ENABLE_PROFILER 1
#endif

#if ENGINE_ENABLE_PROFILER
	#define VSP_PROFILE_ENABLED 1
#else
	#define VSP_PROFILE_ENABLED 0
#endif

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Profile zone snapshot data
	// -------------------------------------------------------------------------
	// The profiler measures CPU time per named ZONE (a scope a frame runs) and
	// publishes the last completed frame as a flat, C-ABI-friendly POD: no
	// pointers, no standard containers, no strings - names live inline in the
	// struct, so any interop layer can blit it without owning lifetime.
	// -------------------------------------------------------------------------
	static constexpr uint32 k_nMaxProfiledZoneCount = 64;
	static constexpr uint32 k_nProfileNameCapacity = 48;

	// One zone of the last completed frame.
	struct ProfileZoneStats
	{
		// UTF-8 name the zone was begun with, NUL-terminated (truncated to
		// k_nProfileNameCapacity - 1 bytes).
		char Name[k_nProfileNameCapacity] = {};

		// How many times the zone was entered in the frame (zones may nest, so
		// this is the call count, not the depth).
		uint64 uCallCount = 0;

		// Inclusive wall time the zone's scopes took in the frame.
		double fTotalMilliseconds = 0.0;

		// Longest and shortest single scope of the frame. A zone entered once
		// has min == max == total.
		double fMinMilliseconds = 0.0;
		double fMaxMilliseconds = 0.0;

		// fTotalMilliseconds / uCallCount (0 when the zone was not entered).
		double fAverageMilliseconds = 0.0;
	};

	// The profiler's published frame. It is a value, not a pointer into live
	// state: CaptureSnapshot() copies, so a caller can hold it while the engine
	// runs on.
	struct ProfilerFrameSnapshot
	{
		// Monotonic frame counter (incremented by Profiler::BeginFrame).
		uint64 uFrameIndex = 0;

		// Wall time between BeginFrame and EndFrame of the published frame.
		double fFrameMilliseconds = 0.0;

		// Sum of every zone's total (zones may overlap/nest, so this is a
		// "profiled time" number, not a wall-clock budget).
		double fTotalProfiledMilliseconds = 0.0;

		// Zones written into Zones[].
		uint32 uZoneCount = 0;

		// Bit 0: the snapshot is a COMPLETE frame (BeginFrame..EndFrame was
		// published). 0 means it was captured from the frame currently running.
		uint32 uSnapshotFlags = 0;

		ProfileZoneStats Zones[k_nMaxProfiledZoneCount];
	};

	static constexpr uint32 k_nProfilerSnapshotCompleteFrameFlag = 1u;

	// -------------------------------------------------------------------------
	// Profiler
	// -------------------------------------------------------------------------
	// CPU profiler facade. One instance per process (owned by
	// Core/EngineServices.h); a frame calls BeginFrame once, marks the scopes it
	// cares about with ProfileScope / BeginZone+EndZone, and calls EndFrame,
	// which publishes the measurements as a ProfilerFrameSnapshot.
	//
	// Measurements are per thread while a zone is OPEN (a thread-local stack of
	// zone handles, so nesting needs no lock) and per frame once a zone CLOSES
	// (one short lock around the accumulation). The published snapshot is taken
	// under the same lock, so it is always a consistent frame - never half of
	// one.
	//
	// When ENGINE_ENABLE_PROFILER is 0 the class still exists and its functions
	// are cheap no-ops: BeginZone returns 0, EndZone(0) does nothing, and
	// CaptureSnapshot reports {"not enabled"} - so a build without the profiler
	// links and runs unchanged.
	//
	// Nothing here throws and nothing allocates after Initialize().
	// -------------------------------------------------------------------------
	class RUNTIME_API Profiler
	{
	public:
		// The process-wide profiler (owned by Core/EngineServices.h).
		static Profiler& Get();

		// -------- Lifetime --------
		// Allocates the fixed measurement tables. Idempotent.
		void Initialize();

		// Releases the tables; a later Initialize() starts a fresh session.
		void Shutdown();

		bool IsInitialized() const;

		// True when this build compiled the profiler in (VSP_PROFILE_ENABLED).
		// A caller that checks it can skip building its own instrumentation.
		bool IsEnabled() const;

		// -------- Frame boundary --------
		// Opens a frame: resets the frame's zone accumulators and starts the
		// frame timer. Called once per engine frame, on the frame thread.
		void BeginFrame();

		// Closes the frame: publishes the accumulators as the snapshot
		// CaptureSnapshot() hands out, and resets the timer.
		void EndFrame();

		// -------- Zones --------
		// Enters a named zone and returns its handle (0 when the profiler is
		// disabled or the tables are full). The handle is what EndZone needs;
		// the name is copied once, the first time a zone is seen.
		uint32 BeginZone(const char* pNameUtf8);

		// Leaves the matching zone. Must be called on the same thread, in LIFO
		// order; a mismatched call is ignored (the stack is unchanged), so a
		// broken instrumentation path cannot corrupt the tables.
		void EndZone(uint32 uZoneHandle);

		// -------- Snapshot --------
		// Copies the last published frame (or the frame being measured when
		// none has completed yet) into outSnapshot. Returns false when the
		// profiler is not initialized (the output is still zeroed).
		bool CaptureSnapshot(ProfilerFrameSnapshot& outSnapshot) const;

		// Drops every measurement and the zone-name table; the next zone begins
		// a fresh session.
		void Reset();

		// Number of distinct zone names registered so far (diagnostics).
		uint32 GetZoneCount() const;

	private:
		// The registry in Core/EngineServices.h owns this service's storage and
		// lifetime, so it has to be able to construct and destroy it.
		friend class EngineServices;

		Profiler();
		~Profiler();

		Profiler(const Profiler&) = delete;
		Profiler& operator=(const Profiler&) = delete;

		struct Impl;
		Impl* m_pImpl = nullptr;
	};

	// -------------------------------------------------------------------------
	// ProfileScope
	// -------------------------------------------------------------------------
	// RAII zone: begins the named zone in its constructor and ends it in its
	// destructor, so an early return still closes the measurement. The usual
	// way to use it is the VSP_PROFILE_SCOPE macro, which also names the local.
	// -------------------------------------------------------------------------
	class RUNTIME_API ProfileScope
	{
	public:
		explicit ProfileScope(const char* pNameUtf8);
		~ProfileScope();

		ProfileScope(const ProfileScope&) = delete;
		ProfileScope& operator=(const ProfileScope&) = delete;

	private:
		uint32 m_uZoneHandle = 0;
	};
}

// Measurements: VSP_PROFILE_SCOPE("Name") for a named scope,
// VSP_PROFILE_FUNCTION() to name it after the enclosing function. Both compile
// to nothing but a ProfileScope in a profiler-disabled build (BeginZone is a
// no-op that returns 0), so instrumentation needs no #if.
#define VSP_PROFILE_SCOPE(Name) ::Vsp::ProfileScope VspProfileScope_(Name)
#define VSP_PROFILE_FUNCTION()  VSP_PROFILE_SCOPE(__FUNCTION__)
