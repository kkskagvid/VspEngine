#pragma once

#include "Core/Core.h"
#include "Physics/ParticleSystem.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Particles
	// -------------------------------------------------------------------------
	// THE PARTICLE SYSTEMS THE ENGINE HANDS OUT, and the handles that name them.
	//
	// The simulation is Physics/ParticleSystem - a standalone emitter that knows
	// nothing about the scene. What THIS class adds is OWNERSHIP: a table of live
	// systems, a 1-based handle per slot (0 means "no system"), and the validation
	// every operation goes through, so a handle that was never created or was
	// destroyed is REFUSED with the reason in the engine log instead of being
	// dereferenced.
	//
	// The table is FIXED, for the same reason the soft-body table is: a leaked
	// system should be visible instead of silently costing memory. Nothing here
	// throws; a refusal is a return value and a log line.
	// -------------------------------------------------------------------------
	class RUNTIME_API Particles
	{
	public:
		// Systems the engine may hold at once.
		static constexpr uint32 k_nMaxCount = 64u;

		// Creates a system and returns its handle, or 0 when every slot is in use.
		static uint32 Create();

		// Destroys the system behind the handle. False when there is none.
		static bool Destroy(uint32 uParticleSystemHandle);

		// The system behind a handle, or nullptr with the reason logged.
		static ParticleSystem* Resolve(uint32 uParticleSystemHandle, const char* pCallerName);

		// Systems currently alive.
		static uint32 GetLiveCount();
	};
}
