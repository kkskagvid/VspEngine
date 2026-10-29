#include "Core/RuntimePCH.h"

#include <cmath>

#include "Core/Diagnostics/ErrorHandling.h"
#include "Core/Logging/Log.h"
#include "Physics/ParticleSystem.h"

namespace Vsp
{
	static constexpr const char* kLogTag = "ParticleSystem";

	namespace
	{
		// One turn, in radians: the emitter draws an angle around the polar axis.
		constexpr float k_fTwoPi = 6.283185307179586f;

		bool IsFiniteFloat(float fValue)
		{
			return std::isfinite(fValue);
		}

		bool IsFiniteVector3(const Vector3& Value)
		{
			return std::isfinite(Value.fX) && std::isfinite(Value.fY) && std::isfinite(Value.fZ);
		}

		bool IsFiniteVector4(const Vector4& Value)
		{
			return std::isfinite(Value.fX) && std::isfinite(Value.fY) &&
				std::isfinite(Value.fZ) && std::isfinite(Value.fW);
		}

		// Linear interpolation between two plain floats (Vector3/Vector4 have
		// their own; a size is a single number).
		float LerpFloat(float fFrom, float fTo, float fFactor)
		{
			return fFrom + ((fTo - fFrom) * fFactor);
		}
	}

	// =========================================================================
	// Lifetime
	// =========================================================================

	ParticleSystem::ParticleSystem()
	{
		// A system starts with a usable pool: it does nothing until it is asked to
		// emit, but a caller that only sets a rate does not have to think about the
		// capacity as well.
		SetCapacity(k_nDefaultCapacity);
	}

	void ParticleSystem::SetCapacity(uint32 uCapacity)
	{
		if (uCapacity == 0u || uCapacity > k_nMaxCapacity)
		{
			VSP_LOG_ERROR(kLogTag, "SetCapacity: {} is outside the supported range [1, {}]; the capacity is unchanged.",
				uCapacity, k_nMaxCapacity);
			return;
		}

		if (uCapacity < m_uAliveCount)
		{
			// The pool is the cap: the particles that no longer fit are dropped,
			// and a drop the caller asked for is still worth a line in the log.
			LOG_WARNING(kLogTag, "SetCapacity: shrinking to {} slot(s) drops {} live particle(s).",
				uCapacity, m_uAliveCount - uCapacity);
			m_uAliveCount = uCapacity;
		}

		m_Particles.Reserve(uCapacity);

		// The pool is grown to EXACTLY the requested capacity. The loop watches the
		// size it actually got, because a growth the allocator refuses must leave
		// the capacity where it is rather than loop forever (ArrayList::Add leaves
		// the array unchanged when it cannot grow).
		while (m_Particles.GetSize() < uCapacity)
		{
			const size_t nSizeBefore = m_Particles.GetSize();
			m_Particles.Add(Particle());
			if (m_Particles.GetSize() == nSizeBefore)
			{
				VSP_LOG_ERROR(kLogTag, "SetCapacity: the pool could not grow beyond {} slot(s); the capacity stays there.",
					static_cast<uint32>(nSizeBefore));
				break;
			}
		}

		while (m_Particles.GetSize() > uCapacity)
		{
			m_Particles.PopBack();
		}

		m_uCapacity = static_cast<uint32>(m_Particles.GetSize());
	}

	void ParticleSystem::Reset()
	{
		for (size_t nParticleIndex = 0; nParticleIndex < m_Particles.GetSize(); ++nParticleIndex)
		{
			m_Particles[nParticleIndex] = Particle();
		}

		m_uAliveCount = 0;
		m_uEmittedCount = 0;
		m_uDroppedCount = 0;
		m_bHasReportedDroppedEmissions = false;
		m_dEmissionAccumulator = 0.0;
		m_dElapsedSeconds = 0.0;

		// The generator goes back to the seed, which is what makes a system that
		// is reset and stepped again replay exactly the same particles.
		m_uRandomState = m_uSeed;
	}

	// =========================================================================
	// Emitter settings
	// =========================================================================

	void ParticleSystem::SetEmissionRate(float fEmissionRate)
	{
		if (!IsFiniteFloat(fEmissionRate) || fEmissionRate < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetEmissionRate: {} is not a rate (a value >= 0 per second); the rate is unchanged.", fEmissionRate);
			return;
		}
		m_fEmissionRate = fEmissionRate;
	}

	void ParticleSystem::SetEmitterPosition(const Vector3& EmitterPosition)
	{
		if (!IsFiniteVector3(EmitterPosition))
		{
			VSP_LOG_ERROR(kLogTag, "SetEmitterPosition: the position is not a finite point; the emitter is unchanged.");
			return;
		}
		m_EmitterPosition = EmitterPosition;
	}

	void ParticleSystem::SetEmitterShape(ParticleEmitterShape eEmitterShape)
	{
		if (eEmitterShape != ParticleEmitterShape::Point &&
			eEmitterShape != ParticleEmitterShape::Sphere &&
			eEmitterShape != ParticleEmitterShape::Box)
		{
			VSP_LOG_ERROR(kLogTag, "SetEmitterShape: {} is not a known emitter shape; the shape is unchanged.",
				static_cast<uint32>(eEmitterShape));
			return;
		}
		m_eEmitterShape = eEmitterShape;
	}

	void ParticleSystem::SetEmitterRadius(float fEmitterRadius)
	{
		if (!IsFiniteFloat(fEmitterRadius) || fEmitterRadius < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetEmitterRadius: {} is not a radius (a value >= 0); the radius is unchanged.", fEmitterRadius);
			return;
		}
		m_fEmitterRadius = fEmitterRadius;
	}

	void ParticleSystem::SetEmitterExtents(const Vector3& EmitterExtents)
	{
		if (!IsFiniteVector3(EmitterExtents) ||
			EmitterExtents.fX < 0.0f || EmitterExtents.fY < 0.0f || EmitterExtents.fZ < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetEmitterExtents: the extents are not three non-negative half sizes; the box is unchanged.");
			return;
		}
		m_EmitterExtents = EmitterExtents;
	}

	void ParticleSystem::SetInitialSpeedRange(float fMinimumSpeed, float fMaximumSpeed)
	{
		if (!IsFiniteFloat(fMinimumSpeed) || !IsFiniteFloat(fMaximumSpeed) || fMinimumSpeed > fMaximumSpeed)
		{
			VSP_LOG_ERROR(kLogTag, "SetInitialSpeedRange: [{}, {}] is not a range of speeds; the range is unchanged.",
				fMinimumSpeed, fMaximumSpeed);
			return;
		}
		m_fMinimumInitialSpeed = fMinimumSpeed;
		m_fMaximumInitialSpeed = fMaximumSpeed;
	}

	void ParticleSystem::SetLifetimeRange(float fMinimumSeconds, float fMaximumSeconds)
	{
		if (!IsFiniteFloat(fMinimumSeconds) || !IsFiniteFloat(fMaximumSeconds) ||
			fMinimumSeconds < 0.0f || fMinimumSeconds > fMaximumSeconds)
		{
			VSP_LOG_ERROR(kLogTag, "SetLifetimeRange: [{}, {}] is not a range of lifetimes; the range is unchanged.",
				fMinimumSeconds, fMaximumSeconds);
			return;
		}
		m_fMinimumLifetimeSeconds = fMinimumSeconds;
		m_fMaximumLifetimeSeconds = fMaximumSeconds;
	}

	// =========================================================================
	// Motion and look
	// =========================================================================

	void ParticleSystem::SetGravity(const Vector3& Gravity)
	{
		if (!IsFiniteVector3(Gravity))
		{
			VSP_LOG_ERROR(kLogTag, "SetGravity: the vector is not a finite acceleration; the gravity is unchanged.");
			return;
		}
		m_Gravity = Gravity;
	}

	void ParticleSystem::SetDrag(float fDrag)
	{
		if (!IsFiniteFloat(fDrag) || fDrag < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetDrag: {} is not a drag (a value >= 0); the drag is unchanged.", fDrag);
			return;
		}
		m_fDrag = fDrag;
	}

	void ParticleSystem::SetStartColor(const Vector4& StartColor)
	{
		if (!IsFiniteVector4(StartColor))
		{
			VSP_LOG_ERROR(kLogTag, "SetStartColor: the colour is not four finite components; the colour is unchanged.");
			return;
		}
		m_StartColor = StartColor;
	}

	void ParticleSystem::SetEndColor(const Vector4& EndColor)
	{
		if (!IsFiniteVector4(EndColor))
		{
			VSP_LOG_ERROR(kLogTag, "SetEndColor: the colour is not four finite components; the colour is unchanged.");
			return;
		}
		m_EndColor = EndColor;
	}

	void ParticleSystem::SetStartSize(float fStartSize)
	{
		if (!IsFiniteFloat(fStartSize) || fStartSize < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetStartSize: {} is not a size (a value >= 0); the size is unchanged.", fStartSize);
			return;
		}
		m_fStartSize = fStartSize;
	}

	void ParticleSystem::SetEndSize(float fEndSize)
	{
		if (!IsFiniteFloat(fEndSize) || fEndSize < 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "SetEndSize: {} is not a size (a value >= 0); the size is unchanged.", fEndSize);
			return;
		}
		m_fEndSize = fEndSize;
	}

	void ParticleSystem::SetSeed(uint32 uSeed)
	{
		m_uSeed = uSeed;

		// The generator restarts from the seed, so setting the same seed twice is
		// the same as setting it once.
		m_uRandomState = uSeed;
	}

	// =========================================================================
	// Simulation
	// =========================================================================

	void ParticleSystem::Step(float fDeltaSeconds)
	{
		if (!IsFiniteFloat(fDeltaSeconds) || fDeltaSeconds <= 0.0f)
		{
			VSP_LOG_ERROR(kLogTag, "Step: the delta time {} is not a positive number of seconds; the step is refused.", fDeltaSeconds);
			return;
		}

		m_dElapsedSeconds += static_cast<double>(fDeltaSeconds);

		IntegrateAliveParticles(fDeltaSeconds);
		UpdateParticleAppearance();
		RetireExpiredParticles();

		// The emission is last, so a particle born in this step starts at the
		// emitter and is integrated for the first time in the NEXT step.
		EmitParticles(fDeltaSeconds);
	}

	void ParticleSystem::IntegrateAliveParticles(float fDeltaSeconds)
	{
		// The drag is written as a division so a large drag or a long step can
		// never reverse a velocity (see PhysicsWorld for the same reasoning).
		const float fDragFactor = 1.0f / (1.0f + (m_fDrag * fDeltaSeconds));

		for (uint32 uParticleIndex = 0; uParticleIndex < m_uAliveCount; ++uParticleIndex)
		{
			Particle& particle = m_Particles[uParticleIndex];

			// Semi-implicit Euler: the velocity is updated first, and the position
			// then moves with the NEW velocity.
			particle.Velocity += m_Gravity * fDeltaSeconds;
			particle.Velocity *= fDragFactor;
			particle.Position += particle.Velocity * fDeltaSeconds;

			particle.fAgeSeconds += fDeltaSeconds;
		}
	}

	void ParticleSystem::UpdateParticleAppearance()
	{
		for (uint32 uParticleIndex = 0; uParticleIndex < m_uAliveCount; ++uParticleIndex)
		{
			Particle& particle = m_Particles[uParticleIndex];

			const float fLifetimeSeconds = (particle.fLifetimeSeconds > 0.0f) ? particle.fLifetimeSeconds : 1.0f;
			float fAgeFactor = particle.fAgeSeconds / fLifetimeSeconds;
			if (fAgeFactor > 1.0f)
			{
				fAgeFactor = 1.0f;
			}

			particle.Color = Vector4::Lerp(m_StartColor, m_EndColor, fAgeFactor);
			particle.fSize = LerpFloat(m_fStartSize, m_fEndSize, fAgeFactor);
		}
	}

	void ParticleSystem::RetireExpiredParticles()
	{
		// Walking BACKWARDS is what makes the swap safe: the slot the last live
		// particle is moved into has already been visited, so nothing is skipped
		// and nothing is processed twice.
		for (uint32 uParticleIndex = m_uAliveCount; uParticleIndex > 0u; --uParticleIndex)
		{
			const uint32 uSlotIndex = uParticleIndex - 1u;
			if (m_Particles[uSlotIndex].fAgeSeconds < m_Particles[uSlotIndex].fLifetimeSeconds)
			{
				continue;
			}

			// The particle outlived its lifetime: the slot goes back to the pool by
			// moving the last live particle into it, which keeps the live range
			// compact and the retirement O(1).
			--m_uAliveCount;
			if (uSlotIndex != m_uAliveCount)
			{
				m_Particles[uSlotIndex] = m_Particles[m_uAliveCount];
			}
			m_Particles[m_uAliveCount] = Particle();
		}
	}

	void ParticleSystem::EmitParticles(float fDeltaSeconds)
	{
		if (!(m_fEmissionRate > 0.0f) || m_uCapacity == 0u)
		{
			return;   // nothing is asked for, or there is nowhere to put it
		}

		// The emission is integrated in DOUBLE with the fraction carried into the
		// next step, so the total over a run is exactly floor(rate * elapsed time)
		// however the time was divided into steps.
		m_dEmissionAccumulator += static_cast<double>(m_fEmissionRate) * static_cast<double>(fDeltaSeconds);

		uint32 uEmissionCount = 0u;
		if (m_dEmissionAccumulator >= static_cast<double>(k_nMaxEmissionPerStep))
		{
			// A count that does not fit the 32-bit counter is refused rather than
			// cast (which would be undefined), and the backlog is not carried: an
			// emitter this far past its own cap is a mistake.
			VSP_LOG_ERROR(kLogTag, "Step: the rate {} wants {} particle(s) in one step, more than the {} supported; the excess is refused.",
				m_fEmissionRate, m_dEmissionAccumulator, k_nMaxEmissionPerStep);
			uEmissionCount = k_nMaxEmissionPerStep;
			m_dEmissionAccumulator = 0.0;
		}
		else
		{
			uEmissionCount = static_cast<uint32>(m_dEmissionAccumulator);
			m_dEmissionAccumulator -= static_cast<double>(uEmissionCount);
		}

		for (uint32 uEmissionIndex = 0; uEmissionIndex < uEmissionCount; ++uEmissionIndex)
		{
			if (m_uAliveCount >= m_uCapacity)
			{
				// The cap refused the particle. It is counted here and reported
				// below, because a silent drop would make the rate a lie.
				++m_uDroppedCount;
				continue;
			}

			SpawnParticle(m_Particles[m_uAliveCount]);
			++m_uAliveCount;
			++m_uEmittedCount;
		}

		if (m_uDroppedCount > 0u && !m_bHasReportedDroppedEmissions)
		{
			// Reported ONCE per system, and at Debug level on purpose: a cap that
			// refuses emissions is a normal state for a burst (and something a
			// self-test exercises on purpose), while the COUNT in
			// GetDroppedCount() is the report a game and a test actually assert
			// on. It is still written to the log, so it is never silent.
			m_bHasReportedDroppedEmissions = true;
			LOG_DEBUG(kLogTag, "The {} particle cap refused an emission; {} particle(s) dropped so far.",
				m_uCapacity, m_uDroppedCount);
		}
	}

	void ParticleSystem::SpawnParticle(Particle& outParticle)
	{
		Vector3 SpawnPosition = m_EmitterPosition;

		switch (m_eEmitterShape)
		{
		case ParticleEmitterShape::Sphere:
		{
			// A uniform point inside a ball: a uniform direction, times a radius
			// scaled by the cube root of a uniform number - which is what fills
			// the volume evenly instead of clustering around the centre.
			const Vector3 Direction = GetRandomUnitVector();
			SpawnPosition += Direction * (m_fEmitterRadius * std::cbrt(NextFloat01()));
			break;
		}

		case ParticleEmitterShape::Box:
		{
			SpawnPosition += Vector3(
				((NextFloat01() * 2.0f) - 1.0f) * m_EmitterExtents.fX,
				((NextFloat01() * 2.0f) - 1.0f) * m_EmitterExtents.fY,
				((NextFloat01() * 2.0f) - 1.0f) * m_EmitterExtents.fZ);
			break;
		}

		case ParticleEmitterShape::Point:
		default:
			break;
		}

		const Vector3 Direction = GetRandomUnitVector();
		const float fSpeed = LerpFloat(m_fMinimumInitialSpeed, m_fMaximumInitialSpeed, NextFloat01());
		const float fLifetimeSeconds = LerpFloat(m_fMinimumLifetimeSeconds, m_fMaximumLifetimeSeconds, NextFloat01());

		outParticle = Particle();
		outParticle.Position = SpawnPosition;
		outParticle.Velocity = Direction * fSpeed;
		outParticle.Color = m_StartColor;
		outParticle.fSize = m_fStartSize;
		outParticle.fAgeSeconds = 0.0f;
		outParticle.fLifetimeSeconds = fLifetimeSeconds;
		outParticle.bIsAlive = true;
	}

	// =========================================================================
	// Deterministic randomness
	// =========================================================================

	float ParticleSystem::NextFloat01()
	{
		// A 32-bit LCG with the constants of Numerical Recipes. It is the ENGINE'S
		// generator on purpose: rand() is allowed to differ between C runtimes and
		// between two runs of the same one, and a particle system that has to be
		// reproducible cannot depend on that.
		m_uRandomState = (m_uRandomState * 1664525u) + 1013904223u;

		// The HIGH bits of an LCG are the well-mixed ones: the top 24 of them,
		// scaled by 2^-24, give a float in [0, 1).
		return static_cast<float>(m_uRandomState >> 8) * (1.0f / 16777216.0f);
	}

	Vector3 ParticleSystem::GetRandomUnitVector()
	{
		// Uniform on the unit sphere: the polar component is uniform in [-1, 1]
		// and the angle around it uniform in [0, 2*pi), which is the standard way
		// of avoiding the clustering at the poles a naive (theta, phi) pair has.
		const float fPolar = (NextFloat01() * 2.0f) - 1.0f;
		const float fAngle = NextFloat01() * k_fTwoPi;
		float fPlanar = 1.0f - (fPolar * fPolar);
		if (fPlanar < 0.0f)
		{
			fPlanar = 0.0f;
		}

		const float fPlanarRadius = std::sqrt(fPlanar);
		return Vector3(fPlanarRadius * std::cos(fAngle), fPolar, fPlanarRadius * std::sin(fAngle));
	}

	// =========================================================================
	// Queries
	// =========================================================================

	const Particle& ParticleSystem::GetParticle(uint32 uParticleIndex) const
	{
		static const Particle s_EmptyParticle;

		if (uParticleIndex >= m_uAliveCount)
		{
			VSP_LOG_ERROR(kLogTag, "GetParticle: the index {} is outside the {}-particle live range.",
				uParticleIndex, m_uAliveCount);
			return s_EmptyParticle;
		}
		return m_Particles[uParticleIndex];
	}

	bool ParticleSystem::TryGetParticle(uint32 uParticleIndex, Particle& outParticle) const
	{
		if (uParticleIndex >= m_uAliveCount)
		{
			return false;
		}
		outParticle = m_Particles[uParticleIndex];
		return true;
	}

	uint32 ParticleSystem::CopyAliveParticles(float* pOutValues, uint32 uMaxParticleCount) const
	{
		if (pOutValues == nullptr)
		{
			VSP_LOG_ERROR(kLogTag, "CopyAliveParticles: the destination buffer is null.");
			return 0;
		}

		const uint32 uCopyCount = (m_uAliveCount < uMaxParticleCount) ? m_uAliveCount : uMaxParticleCount;

		for (uint32 uParticleIndex = 0; uParticleIndex < uCopyCount; ++uParticleIndex)
		{
			const Particle& particle = m_Particles[uParticleIndex];
			float* pOutParticle = pOutValues + (uParticleIndex * k_nParticleFloatStride);

			pOutParticle[0] = particle.Position.fX;
			pOutParticle[1] = particle.Position.fY;
			pOutParticle[2] = particle.Position.fZ;
			pOutParticle[3] = particle.Velocity.fX;
			pOutParticle[4] = particle.Velocity.fY;
			pOutParticle[5] = particle.Velocity.fZ;
			pOutParticle[6] = particle.Color.fX;
			pOutParticle[7] = particle.Color.fY;
			pOutParticle[8] = particle.Color.fZ;
			pOutParticle[9] = particle.Color.fW;
			pOutParticle[10] = particle.fSize;
			pOutParticle[11] = particle.fAgeSeconds;
			pOutParticle[12] = particle.fLifetimeSeconds;
		}
		return uCopyCount;
	}
}
