#pragma once

#include "Core/Core.h"
#include "Physics/SoftBodySolver.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// SoftBody
	// -------------------------------------------------------------------------
	// THE SOFT BODIES THE ENGINE HANDS OUT, and the handles that name them.
	//
	// The simulation is Physics/SoftBodySolver - a standalone Verlet/XPBD body that
	// knows nothing about the scene. What THIS class adds is OWNERSHIP: a table of
	// live bodies, a 1-based handle per slot (0 means "no body"), and the
	// validation every operation goes through, so a handle that was never created
	// or was destroyed is REFUSED with the reason in the engine log instead of
	// being dereferenced.
	//
	// The table is FIXED: a request beyond it is refused rather than grown, because
	// a leaked body should be visible instead of silently costing memory. Nothing
	// here throws; a refusal is a return value and a log line.
	// -------------------------------------------------------------------------
	class RUNTIME_API SoftBody
	{
	public:
		// Bodies the engine may hold at once.
		static constexpr uint32 k_nMaxCount = 64u;

		// Creates a body and returns its handle, or 0 when every slot is in use.
		static uint32 Create();

		// Destroys the body behind the handle. False when there is none.
		static bool Destroy(uint32 uSoftBodyHandle);

		// The body behind a handle, or nullptr with the reason logged.
		static SoftBodySolver* Resolve(uint32 uSoftBodyHandle, const char* pCallerName);

		// Bodies currently alive.
		static uint32 GetLiveCount();
	};
}
