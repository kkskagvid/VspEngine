#pragma once

#include "Core/Core.h"
#include "Core/Templates/ArrayList.h"
#include "Core/Math/Vector3.h"

namespace Vsp
{
	// -------------------------------------------------------------------------
	// SoftBodyParticle
	// -------------------------------------------------------------------------
	// One point mass of a soft body: where it is, where it was, how fast it moves
	// and whether anything may move it at all.
	//
	// The PREVIOUS position is what makes the integration Verlet: a step predicts
	// the new position from the old one, the constraints push the particles
	// around, and the velocity is read back out of the difference between the two
	// positions at the end. Nothing integrates a velocity into a position here -
	// the positions ARE the state, and the velocity is derived from them.
	// -------------------------------------------------------------------------
	struct SoftBodyParticle
	{
		// Where the particle is, in the soft body's own space.
		Vector3 Position = Vector3::Zero;

		// Where it was when the current step started. The Verlet prediction and
		// the velocity update at the end of the step both read it.
		Vector3 PreviousPosition = Vector3::Zero;

		// Velocity, derived from the position change of the last step.
		Vector3 Velocity = Vector3::Zero;

		// 1 / mass, in 1/kg. ZERO MEANS INFINITELY HEAVY: a constraint can never
		// move such a particle, which is exactly what "pinned" means here.
		float fInverseMass = 0.0f;

		// True while the particle is an anchor nothing may move.
		bool bIsPinned = false;
	};

	// -------------------------------------------------------------------------
	// SoftBodyConstraint
	// -------------------------------------------------------------------------
	// One distance constraint between two particles: keep them fRestLength apart.
	//
	// fCompliance says how far the constraint may give: 0 is an inextensible
	// rope, a larger value is a spring that stretches under load (the unit is
	// metres per newton, so it is a stiffness given as its inverse). fLambda is
	// the Lagrange multiplier the XPBD solver accumulates while it projects the
	// constraint, and it is cleared at the start of every step - it is solver
	// state, not a setting.
	// -------------------------------------------------------------------------
	struct SoftBodyConstraint
	{
		uint32 uParticleA = 0;
		uint32 uParticleB = 0;

		// Distance the constraint tries to keep, in world units. Measured from
		// the positions the two particles had when the constraint was added.
		float fRestLength = 0.0f;

		// How far the constraint may stretch: 0 is rigid.
		float fCompliance = 0.0f;

		// Accumulated Lagrange multiplier of the CURRENT step.
		float fLambda = 0.0f;
	};

	// -------------------------------------------------------------------------
	// SoftBodySolver
	// -------------------------------------------------------------------------
	// A particle-based soft body: cloth, hair, a rope, a jelly - anything that
	// bends but does not break. It is STANDALONE: it owns its particles and its
	// constraints, knows nothing about the scene, the renderer or the rigid-body
	// simulation, and a caller drives it by calling Step().
	//
	// The model is Verlet integration with XPBD distance constraints:
	//
	//   iterate    gravity and damping go into the velocity, the new position is
	//              predicted from the velocity (and the previous position is kept)
	//   project    every constraint is projected uSubstepCount times, each pass
	//              accumulating its Lagrange multiplier with the compliance
	//              (alpha = compliance / dt^2), moving both particles by their
	//              INVERSE MASS - which is why a pinned particle (inverse mass 0)
	//              never moves and an infinitely heavy one acts as an anchor
	//   read back  the velocity is derived from the position change of the step,
	//              v = (x - xPrevious) / dt
	//   resolve    a particle below the ground plane is put on it, its vertical
	//              motion is stopped and its tangential motion is damped by the
	//              ground friction - all expressed through the previous position,
	//              so the derived velocity agrees with the corrected position
	//
	// Pinning is the inverse mass: a pinned particle has fInverseMass 0 and the
	// prediction, the projection and the ground clamp all skip it, so its
	// position is whatever the caller last wrote.
	//
	// DETERMINISM. Nothing here reads a clock and nothing draws a random number:
	// the same particles, the same settings and the same delta times produce the
	// same positions on every machine, in every build. A step allocates NOTHING:
	// the two arrays are grown when the body is BUILT (BuildRope/BuildCloth
	// reserve exactly what they need) and only read and written afterwards.
	//
	// Every function reports a failure through its return value and logs the
	// reason inside itself; nothing throws and nothing fails silently.
	// -------------------------------------------------------------------------
#pragma warning(push)
#pragma warning(disable : 4251)   // ArrayList members: header-only templates.
	class RUNTIME_API SoftBodySolver
	{
	public:
		// Longest body this class builds. Beyond it an add is REFUSED (with the
		// reason in the log) instead of growing without bound.
		static constexpr uint32 k_nMaxParticleCount = 4096;
		static constexpr uint32 k_nMaxConstraintCount = 16384;

		// Most XPBD projection passes one step may run. More passes make a cloth
		// stiffer and cost linearly more.
		static constexpr uint32 k_nMaxSubstepCount = 64;
		static constexpr uint32 k_nDefaultSubstepCount = 8;

		// Returned by AddParticle/AddConstraint when the operation was refused.
		static constexpr uint32 k_nInvalidIndex = 0xFFFFFFFFu;

		// Gravity the body starts with: Earth's, down the engine's -Y.
		static constexpr float k_fEarthGravity = -9.81f;

		// Velocity damping per second the body starts with, and the friction its
		// ground plane starts with. A damping of 0 keeps every bit of energy
		// (a swinging rope never stops); the friction is a fraction of the
		// tangential velocity a particle loses on contact.
		static constexpr float k_fDefaultDamping = 0.05f;
		static constexpr float k_fDefaultGroundFriction = 0.4f;

		// A ground plane at this height means "there is no ground plane": it sits
		// far below anything a scene places, so it never clamps a particle.
		static constexpr float k_fNoGroundPlaneHeight = -1.0e30f;

		// Floats CopyParticleStates writes per particle:
		//   [0..2] position, [3..5] velocity, [6] inverse mass, [7] pinned (1/0)
		static constexpr uint32 k_nParticleStateFloatStride = 8;

		SoftBodySolver() = default;

		// -------- Building --------

		// Removes every particle and every constraint. The reserved capacity is
		// kept, so a body that is rebuilt does not allocate again.
		void Clear();

		// Adds one point mass and returns its index, or k_nInvalidIndex when the
		// request was refused (a body at its particle limit, a mass that is not
		// positive for an unpinned particle). A PINNED particle may carry any
		// mass: it never moves, so its mass never matters.
		uint32 AddParticle(const Vector3& Position, float fMass, bool bIsPinned);

		// Adds a distance constraint between two particles and returns its index.
		// The rest length is MEASURED from the positions the two particles have
		// right now, which is what makes a body built from a shape keep that
		// shape. Refused (k_nInvalidIndex, with the reason logged) for an index
		// that does not resolve, for a particle paired with itself, for two
		// particles at the same place (the rest length would be zero and the
		// direction undefined) and for a negative compliance.
		uint32 AddConstraint(uint32 uParticleIndexA, uint32 uParticleIndexB, float fCompliance);

		// Replaces the body with a straight rope of uSegmentCount links running
		// from Start to End, pinned at Start. uTotalMass is shared equally by the
		// particles. The rest length of every link is the distance between the two
		// ends divided by the segment count, so a rope that hangs from its pinned
		// end is exactly as long as the line it was built from.
		bool BuildRope(const Vector3& Start, const Vector3& End, uint32 uSegmentCount, float fTotalMass, float fCompliance);

		// Replaces the body with a cloth patch of uResolutionX by uResolutionY
		// CELLS in the X/Y plane at Origin's depth: particle (i, j) sits at
		// Origin + (i / uResolutionX * fWidth, -(j / uResolutionY * fHeight), 0),
		// so the patch hangs from the row at Origin's height. The TOP ROW is
		// pinned. Every cell contributes its two structural edges and its two
		// diagonals, which is what keeps the patch from shearing itself flat.
		bool BuildCloth(const Vector3& Origin, float fWidth, float fHeight, uint32 uResolutionX, uint32 uResolutionY, float fTotalMass, float fCompliance);

		// -------- Pinning --------

		// Pins a particle: it becomes infinitely heavy and nothing can move it.
		// Returns false (with the reason logged) for an index that does not
		// resolve. Pinning a particle that is already pinned changes nothing.
		bool PinParticle(uint32 uParticleIndex);

		bool IsParticlePinned(uint32 uParticleIndex) const;

		// -------- Settings --------

		void SetGravity(const Vector3& Gravity);
		const Vector3& GetGravity() const { return m_Gravity; }

		// Velocity damping per second. 0 keeps the body's energy; larger values
		// bleed it away. A negative value is refused (and logged).
		void SetDamping(float fDamping);
		float GetDamping() const { return m_fDamping; }

		// How many XPBD projection passes one Step runs over the constraints.
		// 0 or more than k_nMaxSubstepCount is refused (and logged).
		void SetSubstepCount(uint32 uSubstepCount);
		uint32 GetSubstepCount() const { return m_uSubstepCount; }

		// Height of the ground plane the particles are clamped against, in the
		// same space as the particles. k_fNoGroundPlaneHeight (the default) means
		// there is no plane at all.
		void SetGroundPlaneHeight(float fGroundPlaneHeight);
		float GetGroundPlaneHeight() const { return m_fGroundPlaneHeight; }

		// Fraction of the tangential velocity a particle touching the ground
		// loses. Must be in [0, 1]; anything else is refused (and logged).
		void SetGroundFriction(float fGroundFriction);
		float GetGroundFriction() const { return m_fGroundFriction; }

		// -------- Simulation --------

		// Advances the body by one FIXED step. The caller decides the step (the
		// engine's frame does not have to be it): a body stepped with a constant
		// delta time is reproducible, which is what a test asserts on.
		//
		// A delta time that is not positive is refused (and logged); a body with
		// no particles has nothing to do and returns quietly.
		void Step(float fDeltaSeconds);

		// -------- Queries --------

		uint32 GetParticleCount() const { return static_cast<uint32>(m_Particles.GetSize()); }
		uint32 GetConstraintCount() const { return static_cast<uint32>(m_Constraints.GetSize()); }

		// The particle at an index, or the empty particle (with the reason
		// logged). TryGetParticle is the quiet form a query loop uses.
		const SoftBodyParticle& GetParticle(uint32 uParticleIndex) const;
		bool TryGetParticle(uint32 uParticleIndex, SoftBodyParticle& outParticle) const;

		const SoftBodyConstraint& GetConstraint(uint32 uConstraintIndex) const;
		bool TryGetConstraint(uint32 uConstraintIndex, SoftBodyConstraint& outConstraint) const;

		// Current distance between the two particles of a constraint: the length
		// the solver is keeping, which is what a test and a debug overlay read.
		// 0 for an index that does not resolve (with the reason logged).
		float GetConstraintLength(uint32 uConstraintIndex) const;

		// Longest current length divided by the rest length of the same
		// constraint: 1 is a body that is exactly as long as it was built, 1.5 a
		// cloth stretched by half. Returns 1 before anything was built. This is
		// the diagnostic that says whether a solver is stiff enough.
		float GetMaximumStretchRatio() const;

		// Bulk copies for an interop boundary and for a test: each writes at most
		// uMaxParticleCount/uMaxConstraintCount entries and returns how many it
		// wrote, so a caller can never overrun a buffer it sized itself.
		uint32 CopyParticlePositions(float* pOutXyz, uint32 uMaxParticleCount) const;
		uint32 CopyParticleVelocities(float* pOutXyz, uint32 uMaxParticleCount) const;
		uint32 CopyParticleStates(float* pOutValues, uint32 uMaxParticleCount) const;
		uint32 CopyConstraintLengths(float* pOutLengths, uint32 uMaxConstraintCount) const;

	private:
		// ---- The three stages of a step, each over the whole body ----

		// Gravity and damping into the velocity, then the Verlet prediction of
		// every unpinned particle (its previous position is kept for the read
		// back at the end of the step).
		void IntegrateParticles(float fDeltaSeconds);

		// One XPBD pass over every constraint: each one accumulates its Lagrange
		// multiplier and moves its two particles apart (or together) by their
		// inverse masses.
		void ProjectConstraints(float fDeltaSeconds);

		// Velocity = (position - previous position) / dt for every unpinned
		// particle, then the ground plane: clamp, kill the vertical motion and
		// damp the tangential one.
		void ReadBackVelocities(float fDeltaSeconds);
		void ResolveGroundPlane(float fDeltaSeconds);

		// The solver state of one step: every constraint's multiplier starts the
		// step at zero (XPBD accumulates it across the passes of ONE step only).
		void ResetConstraintMultipliers();

		// Index checks shared by every accessor: an index is valid when it is
		// below the count of what it addresses.
		bool IsValidParticleIndex(uint32 uParticleIndex) const { return uParticleIndex < m_Particles.GetSize(); }
		bool IsValidConstraintIndex(uint32 uConstraintIndex) const { return uConstraintIndex < m_Constraints.GetSize(); }

		ArrayList<SoftBodyParticle> m_Particles;
		ArrayList<SoftBodyConstraint> m_Constraints;

		Vector3 m_Gravity = Vector3(0.0f, k_fEarthGravity, 0.0f);
		float m_fDamping = k_fDefaultDamping;
		uint32 m_uSubstepCount = k_nDefaultSubstepCount;
		float m_fGroundPlaneHeight = k_fNoGroundPlaneHeight;
		float m_fGroundFriction = k_fDefaultGroundFriction;
	};
#pragma warning(pop)
}
