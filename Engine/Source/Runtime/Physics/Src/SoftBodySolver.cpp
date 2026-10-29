#include "Core/RuntimePCH.h"

#include <cmath>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Physics/SoftBodySolver.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "SoftBodySolver";

	namespace
	{
		// Two particles closer than this have no direction between them to push
		// along, and a rest length that small would be a division by zero in
		// every ratio that reads it.
		constexpr float k_fMinimumConstraintLength = 1.0e-6f;

		// Speed no particle may exceed. A body pushed past this is diverging (a
		// mass or a compliance that is not physical), and letting it run would
		// turn every particle it touches into infinity within a few steps.
		constexpr float k_fMaximumParticleSpeed = 1.0e4f;

		bool IsFiniteFloat(float fValue)
		{
			return std::isfinite(fValue);
		}

		bool IsFiniteVector(const Vector3& Value)
		{
			return std::isfinite(Value.fX) && std::isfinite(Value.fY) && std::isfinite(Value.fZ);
		}
	}

	// =========================================================================
	// Building
	// =========================================================================

	void SoftBodySolver::Clear()
	{
		m_Particles.Clear();
		m_Constraints.Clear();
	}

	uint32 SoftBodySolver::AddParticle(const Vector3& Position, float fMass, bool bIsPinned)
	{
		if (!IsFiniteVector(Position))
		{
			VSP_LOG_ERROR(kLogTag, "AddParticle: the position is not a finite point; the particle is refused.");
			return k_nInvalidIndex;
		}
		if (!bIsPinned && !(fMass > 0.0f))
		{
			// A mass of zero (or a negative one) has no inverse; such a particle
			// would be an anchor, which is what pinning is for.
			VSP_LOG_ERROR(kLogTag, "AddParticle: the mass {} is not positive for an unpinned particle; the particle is refused.", fMass);
			return k_nInvalidIndex;
		}
		if (m_Particles.GetSize() >= k_nMaxParticleCount)
		{
			VSP_LOG_ERROR(kLogTag, "AddParticle: the body already holds its limit of {} particle(s); the particle is refused.",
				k_nMaxParticleCount);
			return k_nInvalidIndex;
		}

		SoftBodyParticle particle;
		particle.Position = Position;
		particle.PreviousPosition = Position;
		particle.Velocity = Vector3::Zero;
		particle.bIsPinned = bIsPinned;
		particle.fInverseMass = bIsPinned ? 0.0f : (1.0f / fMass);

		const size_t nCountBefore = m_Particles.GetSize();
		m_Particles.Add(particle);
		if (m_Particles.GetSize() == nCountBefore)
		{
			// The array refused to grow (see ArrayList::Add): reporting it here is
			// what keeps a caller from being handed an index that does not exist.
			VSP_LOG_ERROR(kLogTag, "AddParticle: the particle array could not grow beyond {} particle(s); the particle is refused.",
				static_cast<uint32>(nCountBefore));
			return k_nInvalidIndex;
		}
		return static_cast<uint32>(nCountBefore);
	}

	uint32 SoftBodySolver::AddConstraint(uint32 uParticleIndexA, uint32 uParticleIndexB, float fCompliance)
	{
		if (!IsValidParticleIndex(uParticleIndexA) || !IsValidParticleIndex(uParticleIndexB))
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: the pair ({}, {}) does not resolve to two of the {} particle(s) of this body.",
				uParticleIndexA, uParticleIndexB, GetParticleCount());
			return k_nInvalidIndex;
		}
		if (uParticleIndexA == uParticleIndexB)
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: particle {} cannot be constrained to itself.", uParticleIndexA);
			return k_nInvalidIndex;
		}
		if (!IsFiniteFloat(fCompliance) || fCompliance < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: the compliance {} is not a distance per newton (>= 0); the constraint is refused.", fCompliance);
			return k_nInvalidIndex;
		}

		// The rest length is what the two particles are apart RIGHT NOW, so a body
		// built from a shape keeps that shape.
		const Vector3 Difference = m_Particles[uParticleIndexB].Position - m_Particles[uParticleIndexA].Position;
		const float fRestLength = Difference.GetLength();
		if (fRestLength < k_fMinimumConstraintLength)
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: particles {} and {} sit on top of each other, so there is no distance to keep.",
				uParticleIndexA, uParticleIndexB);
			return k_nInvalidIndex;
		}
		if (m_Constraints.GetSize() >= k_nMaxConstraintCount)
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: the body already holds its limit of {} constraint(s); the constraint is refused.",
				k_nMaxConstraintCount);
			return k_nInvalidIndex;
		}

		SoftBodyConstraint constraint;
		constraint.uParticleA = uParticleIndexA;
		constraint.uParticleB = uParticleIndexB;
		constraint.fRestLength = fRestLength;
		constraint.fCompliance = fCompliance;
		constraint.fLambda = 0.0f;

		const size_t nCountBefore = m_Constraints.GetSize();
		m_Constraints.Add(constraint);
		if (m_Constraints.GetSize() == nCountBefore)
		{
			VSP_LOG_ERROR(kLogTag, "AddConstraint: the constraint array could not grow beyond {} constraint(s); the constraint is refused.",
				static_cast<uint32>(nCountBefore));
			return k_nInvalidIndex;
		}
		return static_cast<uint32>(nCountBefore);
	}

	bool SoftBodySolver::BuildRope(const Vector3& Start, const Vector3& End, uint32 uSegmentCount, float fTotalMass, float fCompliance)
	{
		// ---- Validate before anything is cleared: a build that cannot be done
		// ---- leaves the body exactly as it was.
		if (uSegmentCount == 0u)
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: a rope needs at least one segment; the build is refused.");
			return false;
		}
		if (static_cast<uint64>(uSegmentCount) + 1ull > static_cast<uint64>(k_nMaxParticleCount))
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: {} segment(s) need {} particle(s), more than the {} this body holds.",
				uSegmentCount, uSegmentCount + 1u, k_nMaxParticleCount);
			return false;
		}
		if (!IsFiniteFloat(fTotalMass) || !(fTotalMass > 0.0f))
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: the total mass {} is not positive; the build is refused.", fTotalMass);
			return false;
		}
		if (!IsFiniteFloat(fCompliance) || fCompliance < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: the compliance {} is not a distance per newton (>= 0); the build is refused.", fCompliance);
			return false;
		}
		if (!IsFiniteVector(Start) || !IsFiniteVector(End))
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: the two ends are not finite points; the build is refused.");
			return false;
		}
		if ((End - Start).GetLength() < k_fMinimumConstraintLength)
		{
			VSP_LOG_ERROR(kLogTag, "BuildRope: the two ends are the same point, so the rope would have no length.");
			return false;
		}

		Clear();

		const uint32 uParticleCount = uSegmentCount + 1u;
		m_Particles.Reserve(uParticleCount);
		m_Constraints.Reserve(uSegmentCount);

		// Every particle carries the same share of the rope's mass, so a heavier
		// rope is heavier everywhere rather than only at one end.
		const float fParticleMass = fTotalMass / static_cast<float>(uParticleCount);
		const Vector3 Span = End - Start;

		for (uint32 uParticleIndex = 0; uParticleIndex < uParticleCount; ++uParticleIndex)
		{
			const float fFactor = static_cast<float>(uParticleIndex) / static_cast<float>(uSegmentCount);
			const Vector3 Position = Start + (Span * fFactor);

			// The first particle is the anchor: a rope that is not held at one end
			// is a rope that falls, which the caller can build by unpinning it.
			const bool bIsPinned = (uParticleIndex == 0u);
			if (AddParticle(Position, fParticleMass, bIsPinned) == k_nInvalidIndex)
			{
				VSP_LOG_ERROR(kLogTag, "BuildRope: particle {} of {} could not be added; the rope is incomplete.",
					uParticleIndex, uParticleCount);
				return false;
			}
		}

		for (uint32 uSegmentIndex = 0; uSegmentIndex < uSegmentCount; ++uSegmentIndex)
		{
			if (AddConstraint(uSegmentIndex, uSegmentIndex + 1u, fCompliance) == k_nInvalidIndex)
			{
				VSP_LOG_ERROR(kLogTag, "BuildRope: segment {} of {} could not be constrained; the rope is incomplete.",
					uSegmentIndex, uSegmentCount);
				return false;
			}
		}
		return true;
	}

	bool SoftBodySolver::BuildCloth(const Vector3& Origin, float fWidth, float fHeight, uint32 uResolutionX, uint32 uResolutionY, float fTotalMass, float fCompliance)
	{
		// ---- Validate before anything is cleared (see BuildRope).
		if (uResolutionX == 0u || uResolutionY == 0u)
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: a resolution of {} by {} cell(s) cannot hold a patch; the build is refused.",
				uResolutionX, uResolutionY);
			return false;
		}
		if (!IsFiniteFloat(fWidth) || !(fWidth > 0.0f) || !IsFiniteFloat(fHeight) || !(fHeight > 0.0f))
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: the size {} by {} is not a positive width and height; the build is refused.",
				fWidth, fHeight);
			return false;
		}
		if (!IsFiniteFloat(fTotalMass) || !(fTotalMass > 0.0f))
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: the total mass {} is not positive; the build is refused.", fTotalMass);
			return false;
		}
		if (!IsFiniteFloat(fCompliance) || fCompliance < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: the compliance {} is not a distance per newton (>= 0); the build is refused.", fCompliance);
			return false;
		}
		if (!IsFiniteVector(Origin))
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: the origin is not a finite point; the build is refused.");
			return false;
		}

		// The counts are computed in 64 bits: a resolution of a few million cells
		// must be REFUSED, not wrapped around into a small number of particles.
		const uint64 uParticleCount64 =
			(static_cast<uint64>(uResolutionX) + 1ull) * (static_cast<uint64>(uResolutionY) + 1ull);

		// Four constraints per cell: the two structural edges and the two
		// diagonals that keep the patch from shearing itself flat.
		const uint64 uConstraintCount64 =
			4ull * static_cast<uint64>(uResolutionX) * static_cast<uint64>(uResolutionY);

		if (uParticleCount64 > static_cast<uint64>(k_nMaxParticleCount))
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: {} by {} cell(s) need {} particle(s), more than the {} this body holds.",
				uResolutionX, uResolutionY, static_cast<uint32>(uParticleCount64), k_nMaxParticleCount);
			return false;
		}
		if (uConstraintCount64 > static_cast<uint64>(k_nMaxConstraintCount))
		{
			VSP_LOG_ERROR(kLogTag, "BuildCloth: {} by {} cell(s) need {} constraint(s), more than the {} this body holds.",
				uResolutionX, uResolutionY, static_cast<uint32>(uConstraintCount64), k_nMaxConstraintCount);
			return false;
		}

		Clear();

		const uint32 uParticleCount = static_cast<uint32>(uParticleCount64);
		const uint32 uConstraintCount = static_cast<uint32>(uConstraintCount64);
		const uint32 uRowStride = uResolutionX + 1u;
		const float fParticleMass = fTotalMass / static_cast<float>(uParticleCount);

		m_Particles.Reserve(uParticleCount);
		m_Constraints.Reserve(uConstraintCount);

		for (uint32 uRowIndex = 0; uRowIndex <= uResolutionY; ++uRowIndex)
		{
			const float fRowFactor = static_cast<float>(uRowIndex) / static_cast<float>(uResolutionY);

			for (uint32 uColumnIndex = 0; uColumnIndex <= uResolutionX; ++uColumnIndex)
			{
				const float fColumnFactor = static_cast<float>(uColumnIndex) / static_cast<float>(uResolutionX);
				const Vector3 Position(
					Origin.fX + (fWidth * fColumnFactor),
					Origin.fY - (fHeight * fRowFactor),
					Origin.fZ);

				// The patch hangs from its top row: everything below it is held by
				// the constraints, which is what a cloth is.
				const bool bIsPinned = (uRowIndex == 0u);
				if (AddParticle(Position, fParticleMass, bIsPinned) == k_nInvalidIndex)
				{
					VSP_LOG_ERROR(kLogTag, "BuildCloth: particle ({}, {}) could not be added; the patch is incomplete.",
						uColumnIndex, uRowIndex);
					return false;
				}
			}
		}

		for (uint32 uRowIndex = 0; uRowIndex < uResolutionY; ++uRowIndex)
		{
			for (uint32 uColumnIndex = 0; uColumnIndex < uResolutionX; ++uColumnIndex)
			{
				const uint32 uTopLeft = (uRowIndex * uRowStride) + uColumnIndex;
				const uint32 uTopRight = uTopLeft + 1u;
				const uint32 uBottomLeft = ((uRowIndex + 1u) * uRowStride) + uColumnIndex;
				const uint32 uBottomRight = uBottomLeft + 1u;

				if (AddConstraint(uTopLeft, uTopRight, fCompliance) == k_nInvalidIndex ||
					AddConstraint(uTopLeft, uBottomLeft, fCompliance) == k_nInvalidIndex ||
					AddConstraint(uTopLeft, uBottomRight, fCompliance) == k_nInvalidIndex ||
					AddConstraint(uTopRight, uBottomLeft, fCompliance) == k_nInvalidIndex)
				{
					VSP_LOG_ERROR(kLogTag, "BuildCloth: the cell ({}, {}) could not be constrained; the patch is incomplete.",
						uColumnIndex, uRowIndex);
					return false;
				}
			}
		}
		return true;
	}

	// =========================================================================
	// Pinning
	// =========================================================================

	bool SoftBodySolver::PinParticle(uint32 uParticleIndex)
	{
		if (!IsValidParticleIndex(uParticleIndex))
		{
			VSP_LOG_ERROR(kLogTag, "PinParticle: the index {} is out of the {}-particle range.",
				uParticleIndex, GetParticleCount());
			return false;
		}

		SoftBodyParticle& particle = m_Particles[uParticleIndex];
		particle.bIsPinned = true;

		// Pinning IS the inverse mass: at 0 the prediction, the constraint
		// projection and the ground clamp all leave the particle alone.
		particle.fInverseMass = 0.0f;
		particle.Velocity = Vector3::Zero;
		return true;
	}

	bool SoftBodySolver::IsParticlePinned(uint32 uParticleIndex) const
	{
		if (!IsValidParticleIndex(uParticleIndex))
		{
			VSP_LOG_ERROR(kLogTag, "IsParticlePinned: the index {} is out of the {}-particle range.",
				uParticleIndex, GetParticleCount());
			return false;
		}
		return m_Particles[uParticleIndex].bIsPinned;
	}

	// =========================================================================
	// Settings
	// =========================================================================

	void SoftBodySolver::SetGravity(const Vector3& Gravity)
	{
		if (!IsFiniteVector(Gravity))
		{
			VSP_LOG_ERROR(kLogTag, "SetGravity: the vector is not a finite direction; the gravity is unchanged.");
			return;
		}
		m_Gravity = Gravity;
	}

	void SoftBodySolver::SetDamping(float fDamping)
	{
		if (!IsFiniteFloat(fDamping) || fDamping < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetDamping: {} is not a damping (a value >= 0); the damping is unchanged.", fDamping);
			return;
		}
		m_fDamping = fDamping;
	}

	void SoftBodySolver::SetSubstepCount(uint32 uSubstepCount)
	{
		if (uSubstepCount == 0u || uSubstepCount > k_nMaxSubstepCount)
		{
			VSP_LOG_ERROR(kLogTag, "SetSubstepCount: {} is outside the supported range [1, {}]; the count is unchanged.",
				uSubstepCount, k_nMaxSubstepCount);
			return;
		}
		m_uSubstepCount = uSubstepCount;
	}

	void SoftBodySolver::SetGroundPlaneHeight(float fGroundPlaneHeight)
	{
		if (!IsFiniteFloat(fGroundPlaneHeight))
		{
			VSP_LOG_ERROR(kLogTag, "SetGroundPlaneHeight: the height is not a finite value; the plane is unchanged.");
			return;
		}
		m_fGroundPlaneHeight = fGroundPlaneHeight;
	}

	void SoftBodySolver::SetGroundFriction(float fGroundFriction)
	{
		if (!IsFiniteFloat(fGroundFriction) || fGroundFriction < 0.0f || fGroundFriction > 1.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetGroundFriction: {} is outside [0, 1]; the friction is unchanged.", fGroundFriction);
			return;
		}
		m_fGroundFriction = fGroundFriction;
	}

	// =========================================================================
	// Simulation
	// =========================================================================

	void SoftBodySolver::Step(float fDeltaSeconds)
	{
		if (!IsFiniteFloat(fDeltaSeconds) || fDeltaSeconds <= 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "Step: the delta time {} is not a positive number of seconds; the step is refused.", fDeltaSeconds);
			return;
		}
		if (m_Particles.GetSize() == 0)
		{
			// Nothing was built: there is nothing to simulate, and that is not a
			// failure - it is a body waiting to be built.
			return;
		}

		// XPBD accumulates a constraint's multiplier over the passes of ONE step
		// and starts every step from zero, so the solver state is cleared here.
		ResetConstraintMultipliers();

		IntegrateParticles(fDeltaSeconds);

		for (uint32 uPassIndex = 0; uPassIndex < m_uSubstepCount; ++uPassIndex)
		{
			ProjectConstraints(fDeltaSeconds);
		}

		ReadBackVelocities(fDeltaSeconds);
		ResolveGroundPlane(fDeltaSeconds);
	}

	void SoftBodySolver::ResetConstraintMultipliers()
	{
		for (size_t nConstraintIndex = 0; nConstraintIndex < m_Constraints.GetSize(); ++nConstraintIndex)
		{
			m_Constraints[nConstraintIndex].fLambda = 0.0f;
		}
	}

	void SoftBodySolver::IntegrateParticles(float fDeltaSeconds)
	{
		// Gravity and damping go into the VELOCITY first, then the new position is
		// predicted from it while the old one is kept - that is the Verlet half of
		// the step, and the positions the constraints are projected against.
		//
		// The damping is written as a division (1 / (1 + damping * dt)) rather than
		// as (1 - damping * dt) so that a large damping or a long step can never
		// turn into a negative - i.e. reversed - velocity.
		const float fDampingFactor = 1.0f / (1.0f + (m_fDamping * fDeltaSeconds));

		for (size_t nParticleIndex = 0; nParticleIndex < m_Particles.GetSize(); ++nParticleIndex)
		{
			SoftBodyParticle& particle = m_Particles[nParticleIndex];
			if (particle.fInverseMass <= 0.0f)
			{
				// An anchor: it stays where it is and has no velocity to carry.
				particle.PreviousPosition = particle.Position;
				particle.Velocity = Vector3::Zero;
				continue;
			}

			particle.Velocity += m_Gravity * fDeltaSeconds;
			particle.Velocity *= fDampingFactor;

			// A body that is diverging is stopped here rather than turned into
			// infinities that would poison every constraint it touches.
			const float fSpeed = particle.Velocity.GetLength();
			if (fSpeed > k_fMaximumParticleSpeed)
			{
				particle.Velocity *= (k_fMaximumParticleSpeed / fSpeed);
			}

			particle.PreviousPosition = particle.Position;
			particle.Position += particle.Velocity * fDeltaSeconds;
		}
	}

	void SoftBodySolver::ProjectConstraints(float fDeltaSeconds)
	{
		// The compliance scaled to the step: alpha = compliance / dt^2. A compliance
		// of 0 makes it 0, and the projection then restores the rest length exactly
		// whatever the step is - which is what an inextensible rope is made of.
		const float fDeltaSquared = fDeltaSeconds * fDeltaSeconds;

		for (size_t nConstraintIndex = 0; nConstraintIndex < m_Constraints.GetSize(); ++nConstraintIndex)
		{
			SoftBodyConstraint& constraint = m_Constraints[nConstraintIndex];

			SoftBodyParticle& particleA = m_Particles[constraint.uParticleA];
			SoftBodyParticle& particleB = m_Particles[constraint.uParticleB];

			const float fInverseMassSum = particleA.fInverseMass + particleB.fInverseMass;
			if (fInverseMassSum <= 0.0f)
			{
				// Both ends are anchors: there is nothing for the constraint to
				// move, so it is already satisfied as far as it can be.
				continue;
			}

			const Vector3 Difference = particleB.Position - particleA.Position;
			const float fLength = Difference.GetLength();
			if (fLength < k_fMinimumConstraintLength)
			{
				// Coincident particles have no line to be pushed apart along.
				continue;
			}
			const Vector3 Direction = Difference / fLength;

			const float fAlpha = (fDeltaSquared > 0.0f) ? (constraint.fCompliance / fDeltaSquared) : 0.0f;

			// XPBD: the multiplier accumulates over the passes of this step, so a
			// constraint that was already corrected is not corrected again.
			const float fError = fLength - constraint.fRestLength;
			const float fDeltaLambda = (-fError - (fAlpha * constraint.fLambda)) / (fInverseMassSum + fAlpha);
			constraint.fLambda += fDeltaLambda;

			// A stretched constraint (error > 0) gives a negative multiplier, which
			// pulls the two particles together: each moves along the line by its own
			// inverse mass, so the heavy end moves less and a pinned end not at all.
			const Vector3 Correction = Direction * fDeltaLambda;
			particleA.Position -= Correction * particleA.fInverseMass;
			particleB.Position += Correction * particleB.fInverseMass;
		}
	}

	void SoftBodySolver::ReadBackVelocities(float fDeltaSeconds)
	{
		// The velocity is not integrated but READ OUT of the step: how far the
		// particle moved, over the step it moved in. After the projection that is
		// the motion the body actually performed.
		const float fInverseDeltaSeconds = 1.0f / fDeltaSeconds;

		for (size_t nParticleIndex = 0; nParticleIndex < m_Particles.GetSize(); ++nParticleIndex)
		{
			SoftBodyParticle& particle = m_Particles[nParticleIndex];
			if (particle.fInverseMass <= 0.0f)
			{
				particle.Velocity = Vector3::Zero;
				continue;
			}
			particle.Velocity = (particle.Position - particle.PreviousPosition) * fInverseDeltaSeconds;
		}
	}

	void SoftBodySolver::ResolveGroundPlane(float fDeltaSeconds)
	{
		if (m_fGroundPlaneHeight <= k_fNoGroundPlaneHeight)
		{
			return;   // no ground plane was configured for this body
		}

		const float fInverseDeltaSeconds = 1.0f / fDeltaSeconds;
		const float fTangentialFactor = 1.0f - m_fGroundFriction;

		for (size_t nParticleIndex = 0; nParticleIndex < m_Particles.GetSize(); ++nParticleIndex)
		{
			SoftBodyParticle& particle = m_Particles[nParticleIndex];
			if (particle.fInverseMass <= 0.0f || particle.Position.fY >= m_fGroundPlaneHeight)
			{
				continue;
			}

			particle.Position.fY = m_fGroundPlaneHeight;

			// The contact is expressed through the PREVIOUS position, because that
			// is the only thing the velocity of a Verlet body is derived from: the
			// vertical motion stops (the ground does not bounce, it clamps) and the
			// tangential motion left in the step is damped by the friction.
			const float fTangentialDisplacementX = particle.Position.fX - particle.PreviousPosition.fX;
			const float fTangentialDisplacementZ = particle.Position.fZ - particle.PreviousPosition.fZ;

			particle.PreviousPosition.fY = particle.Position.fY;
			particle.PreviousPosition.fX = particle.Position.fX - (fTangentialDisplacementX * fTangentialFactor);
			particle.PreviousPosition.fZ = particle.Position.fZ - (fTangentialDisplacementZ * fTangentialFactor);

			particle.Velocity = (particle.Position - particle.PreviousPosition) * fInverseDeltaSeconds;
		}
	}

	// =========================================================================
	// Queries
	// =========================================================================

	const SoftBodyParticle& SoftBodySolver::GetParticle(uint32 uParticleIndex) const
	{
		static const SoftBodyParticle s_EmptyParticle;

		if (!IsValidParticleIndex(uParticleIndex))
		{
			VSP_LOG_ERROR(kLogTag, "GetParticle: the index {} is out of the {}-particle range.",
				uParticleIndex, GetParticleCount());
			return s_EmptyParticle;
		}
		return m_Particles[uParticleIndex];
	}

	bool SoftBodySolver::TryGetParticle(uint32 uParticleIndex, SoftBodyParticle& outParticle) const
	{
		if (!IsValidParticleIndex(uParticleIndex))
		{
			return false;
		}
		outParticle = m_Particles[uParticleIndex];
		return true;
	}

	const SoftBodyConstraint& SoftBodySolver::GetConstraint(uint32 uConstraintIndex) const
	{
		static const SoftBodyConstraint s_EmptyConstraint;

		if (!IsValidConstraintIndex(uConstraintIndex))
		{
			VSP_LOG_ERROR(kLogTag, "GetConstraint: the index {} is out of the {}-constraint range.",
				uConstraintIndex, GetConstraintCount());
			return s_EmptyConstraint;
		}
		return m_Constraints[uConstraintIndex];
	}

	bool SoftBodySolver::TryGetConstraint(uint32 uConstraintIndex, SoftBodyConstraint& outConstraint) const
	{
		if (!IsValidConstraintIndex(uConstraintIndex))
		{
			return false;
		}
		outConstraint = m_Constraints[uConstraintIndex];
		return true;
	}

	float SoftBodySolver::GetConstraintLength(uint32 uConstraintIndex) const
	{
		if (!IsValidConstraintIndex(uConstraintIndex))
		{
			VSP_LOG_ERROR(kLogTag, "GetConstraintLength: the index {} is out of the {}-constraint range.",
				uConstraintIndex, GetConstraintCount());
			return 0.0f;
		}

		const SoftBodyConstraint& constraint = m_Constraints[uConstraintIndex];
		return (m_Particles[constraint.uParticleB].Position - m_Particles[constraint.uParticleA].Position).GetLength();
	}

	float SoftBodySolver::GetMaximumStretchRatio() const
	{
		// A body without constraints is not stretched: there is nothing that could
		// hold it to a length.
		float fMaximumRatio = 1.0f;

		for (size_t nConstraintIndex = 0; nConstraintIndex < m_Constraints.GetSize(); ++nConstraintIndex)
		{
			const SoftBodyConstraint& constraint = m_Constraints[nConstraintIndex];
			if (constraint.fRestLength < k_fMinimumConstraintLength)
			{
				continue;
			}

			const float fLength =
				(m_Particles[constraint.uParticleB].Position - m_Particles[constraint.uParticleA].Position).GetLength();
			const float fRatio = fLength / constraint.fRestLength;
			if (fRatio > fMaximumRatio)
			{
				fMaximumRatio = fRatio;
			}
		}
		return fMaximumRatio;
	}

	uint32 SoftBodySolver::CopyParticlePositions(float* pOutXyz, uint32 uMaxParticleCount) const
	{
		if (pOutXyz == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "CopyParticlePositions: the destination buffer is null.");
			return 0;
		}

		const uint32 uParticleCount = GetParticleCount();
		const uint32 uCopyCount = (uParticleCount < uMaxParticleCount) ? uParticleCount : uMaxParticleCount;

		for (uint32 uParticleIndex = 0; uParticleIndex < uCopyCount; ++uParticleIndex)
		{
			const Vector3& Position = m_Particles[uParticleIndex].Position;
			pOutXyz[(uParticleIndex * 3u) + 0u] = Position.fX;
			pOutXyz[(uParticleIndex * 3u) + 1u] = Position.fY;
			pOutXyz[(uParticleIndex * 3u) + 2u] = Position.fZ;
		}
		return uCopyCount;
	}

	uint32 SoftBodySolver::CopyParticleVelocities(float* pOutXyz, uint32 uMaxParticleCount) const
	{
		if (pOutXyz == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "CopyParticleVelocities: the destination buffer is null.");
			return 0;
		}

		const uint32 uParticleCount = GetParticleCount();
		const uint32 uCopyCount = (uParticleCount < uMaxParticleCount) ? uParticleCount : uMaxParticleCount;

		for (uint32 uParticleIndex = 0; uParticleIndex < uCopyCount; ++uParticleIndex)
		{
			const Vector3& Velocity = m_Particles[uParticleIndex].Velocity;
			pOutXyz[(uParticleIndex * 3u) + 0u] = Velocity.fX;
			pOutXyz[(uParticleIndex * 3u) + 1u] = Velocity.fY;
			pOutXyz[(uParticleIndex * 3u) + 2u] = Velocity.fZ;
		}
		return uCopyCount;
	}

	uint32 SoftBodySolver::CopyParticleStates(float* pOutValues, uint32 uMaxParticleCount) const
	{
		if (pOutValues == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "CopyParticleStates: the destination buffer is null.");
			return 0;
		}

		const uint32 uParticleCount = GetParticleCount();
		const uint32 uCopyCount = (uParticleCount < uMaxParticleCount) ? uParticleCount : uMaxParticleCount;

		for (uint32 uParticleIndex = 0; uParticleIndex < uCopyCount; ++uParticleIndex)
		{
			const SoftBodyParticle& particle = m_Particles[uParticleIndex];
			float* pOutParticle = pOutValues + (uParticleIndex * k_nParticleStateFloatStride);

			pOutParticle[0] = particle.Position.fX;
			pOutParticle[1] = particle.Position.fY;
			pOutParticle[2] = particle.Position.fZ;
			pOutParticle[3] = particle.Velocity.fX;
			pOutParticle[4] = particle.Velocity.fY;
			pOutParticle[5] = particle.Velocity.fZ;
			pOutParticle[6] = particle.fInverseMass;
			pOutParticle[7] = particle.bIsPinned ? 1.0f : 0.0f;
		}
		return uCopyCount;
	}

	uint32 SoftBodySolver::CopyConstraintLengths(float* pOutLengths, uint32 uMaxConstraintCount) const
	{
		if (pOutLengths == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "CopyConstraintLengths: the destination buffer is null.");
			return 0;
		}

		const uint32 uConstraintCount = GetConstraintCount();
		const uint32 uCopyCount = (uConstraintCount < uMaxConstraintCount) ? uConstraintCount : uMaxConstraintCount;

		for (uint32 uConstraintIndex = 0; uConstraintIndex < uCopyCount; ++uConstraintIndex)
		{
			const SoftBodyConstraint& constraint = m_Constraints[uConstraintIndex];
			pOutLengths[uConstraintIndex] =
				(m_Particles[constraint.uParticleB].Position - m_Particles[constraint.uParticleA].Position).GetLength();
		}
		return uCopyCount;
	}
}
