#pragma once

#include "Core/Core.h"
#include "Core/Math/Vector3.h"
#include "Resource/Scene/PhysicsTypes.h"
#include "Physics/PhysicsSystem.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// Physics
	// -------------------------------------------------------------------------
	// THE SCENE-FACING PHYSICS API: the one place a game, a script or the
	// script backend exports ask the simulation to do something.
	//
	// PhysicsWorld is the SIMULATION - it owns the bodies, the broadphase, the
	// solver and the step. This class owns the VOCABULARY a caller speaks: gravity,
	// the fixed step, the ray a game casts, and what the last steps produced. The
	// two are deliberately different things, and keeping the exports on THIS side
	// of the line is what stops a translation unit that converts arguments for C#
	// from also being a place that reaches into the solver.
	//
	// Everything here forwards, which is the point: one call to change, one place
	// to document, and a caller that never includes Physics/PhysicsWorld.h.
	//
	// Nothing here throws; a query that cannot be answered (a contact index that
	// does not exist) reports false and leaves the out value alone.
	// -------------------------------------------------------------------------
	class RUNTIME_API Physics
	{
	public:
		// -------- Gravity --------
		static Vector3 GetGravity();
		static void SetGravity(const Vector3& Gravity);

		// -------- The fixed step --------
		// The step the AUTOMATIC simulation advances by, and what the last frame did
		// with it. A script that integrates motion in OnPhysicsUpdate integrates at
		// THIS rate, so it is the number that script has to know.
		static float GetFixedTimeStepSeconds();
		static void SetFixedTimeStepSeconds(float fFixedTimeStepSeconds);
		static bool IsAutoSimulationEnabled();
		static void SetAutoSimulationEnabled(bool bEnabled);
		static uint32 GetLastFrameStepCount();
		static uint32 GetDroppedStepCount();
		static float GetAccumulatedTimeSeconds();

		// -------- The solver --------
		static uint32 GetSolverIterationCount();
		static void SetSolverIterationCount(uint32 uSolverIterationCount);

		// -------- Running the simulation --------
		// Advances the world by the given frame time, in whole fixed steps. A game
		// that took the step over (AutoSimulation off) calls this itself.
		static void Step(float fDeltaSeconds);

		// -------- What the last step produced --------
		static uint32 GetContactCount();

		// Fills the contact at the given index; false (leaving outContact alone) when
		// there is no such contact, so a caller never has to bounds-check twice.
		static bool GetContact(uint32 uContactIndex, PhysicsContact& outContact);

		static const PhysicsStepStats& GetStats();

		// -------- Queries --------
		// The nearest collider along the ray, ignoring the game object the caller
		// names (k_nInvalidObjectHandle ignores none). False when nothing was hit.
		static bool Raycast(
			const Vector3& Origin,
			const Vector3& Direction,
			float fMaximumDistance,
			PhysicsRaycastHit& outHit,
			uint32 uIgnoredGameObjectHandle);
	};
}
