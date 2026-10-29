#include "Core/RuntimePCH.h"

#include <chrono>
#include <cstring>
#include <mutex>
#include <new>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/EngineServices.h"
#include "Core/Logging/Log.h"
#include "Core/Profiler.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "Profiler";

	// -------------------------------------------------------------------------
	// Time
	// -------------------------------------------------------------------------
	// Every measurement is a steady-clock nanosecond count; the snapshot is
	// milliseconds because that is the unit a frame budget is read in.
	// -------------------------------------------------------------------------
	static uint64 QueryNanoseconds()
	{
		return static_cast<uint64>(
			std::chrono::duration_cast<std::chrono::nanoseconds>(
				std::chrono::steady_clock::now().time_since_epoch()).count());
	}

	static double NanosecondsToMilliseconds(uint64 uNanoseconds)
	{
		return static_cast<double>(uNanoseconds) / 1000000.0;
	}

#if VSP_PROFILE_ENABLED

	// -------------------------------------------------------------------------
	// Profiler::Impl
	// -------------------------------------------------------------------------
	struct Profiler::Impl
	{
		// A zone name registered for the session. The handle of a zone is
		// (index + 1), so it stays valid for the life of the session even when
		// the frame accumulators are reset between frames.
		struct ZoneDefinition
		{
			char Name[k_nProfileNameCapacity] = {};
			bool bIsRegistered = false;
		};

		// One zone's measurements of the frame being measured.
		struct ZoneFrameStats
		{
			uint64 uCallCount = 0;
			uint64 uTotalNanoseconds = 0;
			uint64 uMinNanoseconds = UINT64_MAX;
			uint64 uMaxNanoseconds = 0;
		};

		static constexpr uint32 k_nMaxZoneCount = k_nMaxProfiledZoneCount;

		std::mutex Mutex;

		// Permanent zone registry and the frame's running accumulators.
		ZoneDefinition Definitions[k_nMaxZoneCount];
		ZoneFrameStats CurrentFrameStats[k_nMaxZoneCount];
		uint32 nZoneCount = 0;

		// The last completed frame, published by EndFrame().
		ProfilerFrameSnapshot LastSnapshot;
		bool bHasPublishedFrame = false;

		// Frame boundary state.
		uint64 uFrameIndex = 0;
		uint64 uFrameStartNanoseconds = 0;
		bool bFrameOpen = false;

		// One-shot reports, so a long frame cannot flood the log.
		bool bHasReportedFullZoneTable = false;
		bool bHasReportedDeepStack = false;

		// Registers a zone name (or finds the existing one) and returns its
		// handle. Caller holds the mutex. Returns 0 when the table is full.
		uint32 FindOrRegisterZone(const char* pNameUtf8)
		{
			if (pNameUtf8 == nullptr)
			{
				return 0;
			}

			for (uint32 uZoneIndex = 0; uZoneIndex < nZoneCount; ++uZoneIndex)
			{
				if (strncmp(Definitions[uZoneIndex].Name, pNameUtf8, k_nProfileNameCapacity) == 0)
				{
					return uZoneIndex + 1;
				}
			}

			if (nZoneCount >= k_nMaxZoneCount)
			{
				if (!bHasReportedFullZoneTable)
				{
					bHasReportedFullZoneTable = true;
					LOG_WARNING(kLogTag,
						"All {} profiled zone slots are in use; zone '{}' is not measured.",
						k_nMaxZoneCount, pNameUtf8);
				}
				return 0;
			}

			ZoneDefinition& definition = Definitions[nZoneCount];
			strncpy_s(definition.Name, sizeof(definition.Name), pNameUtf8, _TRUNCATE);
			definition.bIsRegistered = true;
			++nZoneCount;
			return nZoneCount;
		}

		// Clears the frame accumulators but keeps the zone registry.
		void ResetFrameStats()
		{
			for (uint32 uZoneIndex = 0; uZoneIndex < k_nMaxZoneCount; ++uZoneIndex)
			{
				CurrentFrameStats[uZoneIndex] = ZoneFrameStats{};
			}
		}

		// Fills outSnapshot from the given accumulators. Caller holds the mutex.
		void FillSnapshot(ProfilerFrameSnapshot& outSnapshot, const ZoneFrameStats* pStats, double fFrameMilliseconds, uint32 uSnapshotFlags) const
		{
			outSnapshot = ProfilerFrameSnapshot{};
			outSnapshot.uFrameIndex = uFrameIndex;
			outSnapshot.fFrameMilliseconds = fFrameMilliseconds;
			outSnapshot.uSnapshotFlags = uSnapshotFlags;

			double fTotalMilliseconds = 0.0;
			for (uint32 uZoneIndex = 0; uZoneIndex < nZoneCount; ++uZoneIndex)
			{
				const ZoneFrameStats& stats = pStats[uZoneIndex];
				if (stats.uCallCount == 0)
				{
					continue;
				}

				ProfileZoneStats& outZone = outSnapshot.Zones[outSnapshot.uZoneCount];
				strncpy_s(outZone.Name, sizeof(outZone.Name), Definitions[uZoneIndex].Name, _TRUNCATE);
				outZone.uCallCount = stats.uCallCount;
				outZone.fTotalMilliseconds = NanosecondsToMilliseconds(stats.uTotalNanoseconds);
				outZone.fMinMilliseconds = NanosecondsToMilliseconds(stats.uMinNanoseconds);
				outZone.fMaxMilliseconds = NanosecondsToMilliseconds(stats.uMaxNanoseconds);
				outZone.fAverageMilliseconds = outZone.fTotalMilliseconds / static_cast<double>(stats.uCallCount);
				fTotalMilliseconds += outZone.fTotalMilliseconds;
				++outSnapshot.uZoneCount;
			}
			outSnapshot.fTotalProfiledMilliseconds = fTotalMilliseconds;
		}
	};

	// -------------------------------------------------------------------------
	// Per-thread zone stack
	// -------------------------------------------------------------------------
	// A thread-local stack of open zones. Nesting therefore needs no lock, and a
	// zone opened on one thread can only be ended by the same thread - which is
	// exactly the contract of a scope.
	static constexpr uint32 k_nMaxZoneStackDepth = 64;
	thread_local uint32 t_ZoneHandleStack[k_nMaxZoneStackDepth] = {};
	thread_local uint64 t_ZoneStartNanosecondStack[k_nMaxZoneStackDepth] = {};
	thread_local uint32 t_nZoneStackDepth = 0;

	// -------------------------------------------------------------------------
	// Lifetime
	// -------------------------------------------------------------------------

	Profiler::Profiler() = default;

	Profiler::~Profiler()
	{
		Shutdown();
	}

	Profiler& Profiler::Get()
	{
		return EngineServices::GetService<Profiler>("Profiler");
	}

	void Profiler::Initialize()
	{
		if (m_pImpl != nullptr)
		{
			return;
		}

		// nothrow: the API never lets an exception escape, so an allocation that
		// fails is logged and leaves the profiler disabled instead.
		m_pImpl = new (std::nothrow) Impl();
		if (m_pImpl == nullptr)
		{
			LOG_ERROR(kLogTag, "Initialize: the profiler state could not be allocated; profiling is off.");
			return;
		}

		LOG_INFO(kLogTag, "Profiler ready: up to {} zone(s), {} open zone(s) per thread.",
			k_nMaxProfiledZoneCount, k_nMaxZoneStackDepth);
	}

	void Profiler::Shutdown()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}
		delete m_pImpl;
		m_pImpl = nullptr;
	}

	bool Profiler::IsInitialized() const
	{
		return m_pImpl != nullptr;
	}

	bool Profiler::IsEnabled() const
	{
		return true;
	}

	// -------------------------------------------------------------------------
	// Frame boundary
	// -------------------------------------------------------------------------

	void Profiler::BeginFrame()
	{
		if (m_pImpl == nullptr)
		{
			Initialize();
		}
		if (m_pImpl == nullptr)
		{
			return;
		}

		Impl* pImpl = m_pImpl;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		++pImpl->uFrameIndex;
		pImpl->uFrameStartNanoseconds = QueryNanoseconds();
		pImpl->bFrameOpen = true;
		pImpl->ResetFrameStats();
	}

	void Profiler::EndFrame()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}

		Impl* pImpl = m_pImpl;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		if (!pImpl->bFrameOpen)
		{
			return;
		}

		const uint64 uFrameEndNanoseconds = QueryNanoseconds();
		const uint64 uFrameNanoseconds =
			(uFrameEndNanoseconds > pImpl->uFrameStartNanoseconds)
				? (uFrameEndNanoseconds - pImpl->uFrameStartNanoseconds)
				: 0;
		const double fFrameMilliseconds = NanosecondsToMilliseconds(uFrameNanoseconds);

		// Publish the frame and carry the accumulator slots over to the next one
		// (the registry - and therefore every handle - stays put).
		pImpl->FillSnapshot(
			pImpl->LastSnapshot,
			pImpl->CurrentFrameStats,
			fFrameMilliseconds,
			k_nProfilerSnapshotCompleteFrameFlag);
		pImpl->bHasPublishedFrame = true;
		pImpl->bFrameOpen = false;
		pImpl->ResetFrameStats();
	}

	// -------------------------------------------------------------------------
	// Zones
	// -------------------------------------------------------------------------

	uint32 Profiler::BeginZone(const char* pNameUtf8)
	{
		if (m_pImpl == nullptr)
		{
			Initialize();
		}
		if (m_pImpl == nullptr || pNameUtf8 == nullptr)
		{
			return 0;
		}

		const uint32 uZoneHandle = [this, pNameUtf8]()
		{
			std::lock_guard<std::mutex> lock(m_pImpl->Mutex);
			return m_pImpl->FindOrRegisterZone(pNameUtf8);
		}();

		if (uZoneHandle == 0)
		{
			return 0;
		}

		if (t_nZoneStackDepth >= k_nMaxZoneStackDepth)
		{
			if (!m_pImpl->bHasReportedDeepStack)
			{
				m_pImpl->bHasReportedDeepStack = true;
				LOG_WARNING(kLogTag,
					"More than {} zone(s) are open on one thread; the deeper scope is not measured.",
					k_nMaxZoneStackDepth);
			}
			return 0;
		}

		t_ZoneHandleStack[t_nZoneStackDepth] = uZoneHandle;
		t_ZoneStartNanosecondStack[t_nZoneStackDepth] = QueryNanoseconds();
		++t_nZoneStackDepth;
		return uZoneHandle;
	}

	void Profiler::EndZone(uint32 uZoneHandle)
	{
		if (m_pImpl == nullptr || uZoneHandle == 0 || t_nZoneStackDepth == 0)
		{
			return;
		}

		// LIFO contract: only the top of the thread's stack may be ended. A
		// mismatched call leaves the stack untouched, so the measurements stay
		// as consistent as they were.
		if (t_ZoneHandleStack[t_nZoneStackDepth - 1] != uZoneHandle)
		{
			return;
		}

		--t_nZoneStackDepth;
		const uint64 uStartNanoseconds = t_ZoneStartNanosecondStack[t_nZoneStackDepth];
		const uint64 uEndNanoseconds = QueryNanoseconds();
		const uint64 uElapsedNanoseconds =
			(uEndNanoseconds > uStartNanoseconds) ? (uEndNanoseconds - uStartNanoseconds) : 0;

		Impl* pImpl = m_pImpl;
		const uint32 uZoneIndex = uZoneHandle - 1;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		if (uZoneIndex >= pImpl->nZoneCount)
		{
			return;
		}

		Impl::ZoneFrameStats& stats = pImpl->CurrentFrameStats[uZoneIndex];
		++stats.uCallCount;
		stats.uTotalNanoseconds += uElapsedNanoseconds;
		if (uElapsedNanoseconds < stats.uMinNanoseconds)
		{
			stats.uMinNanoseconds = uElapsedNanoseconds;
		}
		if (uElapsedNanoseconds > stats.uMaxNanoseconds)
		{
			stats.uMaxNanoseconds = uElapsedNanoseconds;
		}
	}

	// -------------------------------------------------------------------------
	// Snapshot
	// -------------------------------------------------------------------------

	bool Profiler::CaptureSnapshot(ProfilerFrameSnapshot& outSnapshot) const
	{
		outSnapshot = ProfilerFrameSnapshot{};
		if (m_pImpl == nullptr)
		{
			return false;
		}

		Impl* pImpl = m_pImpl;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		if (pImpl->bHasPublishedFrame)
		{
			outSnapshot = pImpl->LastSnapshot;
			return true;
		}

		// No frame has completed yet: hand out the frame that is running, marked
		// as incomplete so a caller cannot mistake a partial measurement for a
		// budget.
		const uint64 uNowNanoseconds = QueryNanoseconds();
		const uint64 uFrameNanoseconds =
			(pImpl->bFrameOpen && uNowNanoseconds > pImpl->uFrameStartNanoseconds)
				? (uNowNanoseconds - pImpl->uFrameStartNanoseconds)
				: 0;
		pImpl->FillSnapshot(
			outSnapshot,
			pImpl->CurrentFrameStats,
			NanosecondsToMilliseconds(uFrameNanoseconds),
			0u);
		return true;
	}

	void Profiler::Reset()
	{
		if (m_pImpl == nullptr)
		{
			return;
		}

		Impl* pImpl = m_pImpl;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		pImpl->nZoneCount = 0;
		pImpl->ResetFrameStats();
		pImpl->LastSnapshot = ProfilerFrameSnapshot{};
		pImpl->bHasPublishedFrame = false;
		pImpl->uFrameIndex = 0;
		pImpl->uFrameStartNanoseconds = 0;
		pImpl->bFrameOpen = false;
	}

	uint32 Profiler::GetZoneCount() const
	{
		if (m_pImpl == nullptr)
		{
			return 0;
		}
		Impl* pImpl = m_pImpl;
		std::lock_guard<std::mutex> lock(pImpl->Mutex);
		return pImpl->nZoneCount;
	}

#else // VSP_PROFILE_ENABLED == 0
	// -------------------------------------------------------------------------
	// The compiled-out profiler
	// -------------------------------------------------------------------------
	// Same API, same link surface, no state: every call is a no-op and the
	// snapshot reports "not captured". A build with ENGINE_ENABLE_PROFILER=0
	// therefore needs no #if of its own.
	// -------------------------------------------------------------------------

	Profiler::Profiler() = default;
	Profiler::~Profiler() = default;

	Profiler& Profiler::Get()
	{
		return EngineServices::GetService<Profiler>("Profiler");
	}

	void Profiler::Initialize()
	{
		// The one line that tells the log WHY there are no measurements.
		static bool s_bHasLoggedDisabled = false;
		if (!s_bHasLoggedDisabled)
		{
			s_bHasLoggedDisabled = true;
			LOG_INFO(kLogTag, "Profiler support is compiled out (ENGINE_ENABLE_PROFILER=0).");
		}
	}

	void Profiler::Shutdown() {}
	bool Profiler::IsInitialized() const { return false; }
	bool Profiler::IsEnabled() const { return false; }
	void Profiler::BeginFrame() {}
	void Profiler::EndFrame() {}
	uint32 Profiler::BeginZone(const char*) { return 0; }
	void Profiler::EndZone(uint32) {}
	bool Profiler::CaptureSnapshot(ProfilerFrameSnapshot& outSnapshot) const
	{
		outSnapshot = ProfilerFrameSnapshot{};
		return false;
	}
	void Profiler::Reset() {}
	uint32 Profiler::GetZoneCount() const { return 0; }

#endif // VSP_PROFILE_ENABLED

	// -------------------------------------------------------------------------
	// ProfileScope
	// -------------------------------------------------------------------------
	// RAII zone shared by both builds: with the profiler compiled in the handle
	// names a real zone; without it BeginZone returns 0 and both calls are no-ops.
	// -------------------------------------------------------------------------
	ProfileScope::ProfileScope(const char* pNameUtf8)
		: m_uZoneHandle(Profiler::Get().BeginZone(pNameUtf8))
	{
	}

	ProfileScope::~ProfileScope()
	{
		Profiler::Get().EndZone(m_uZoneHandle);
	}
}
